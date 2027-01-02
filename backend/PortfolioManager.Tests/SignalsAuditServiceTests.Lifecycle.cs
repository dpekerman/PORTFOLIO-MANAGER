using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

/// <summary>Signal Tracker simplified lifecycle: Active is rebuilt from each complete EOD, nothing expires by the calendar.</summary>
public sealed partial class SignalsAuditServiceTests
{
    private static async Task<Harness> LifecycleHarnessAsync()
    {
        var h = new Harness([Score("BASE", 10m)]);
        await h.Service.CaptureAsync(User);
        return h;
    }

    private static void Hold(Harness h, string symbol)
    {
        h.Db.PortfolioItems.Add(new PortfolioItem { UserId = User, Symbol = symbol, CompanyName = symbol, Shares = 10, AverageCostBasis = 10m, TransactionType = "OPEN", AccountType = "TFSA" });
        h.Db.SaveChanges();
    }

    [Fact]
    public async Task Lifecycle_SameRecommendationOnConsecutiveEods_IsOneActiveEpisode_WithOriginalDate()
    {
        var h = await LifecycleHarnessAsync();
        h.FinalActions.ExtraWatchlist.Add(Result("FOO", "STARTER ENTRY", SignalSources.Watchlist, 50m));
        var first = await h.EodAsync();
        var original = h.Db.SignalAuditEvents.Single();
        var date = original.SignalDate;
        var validated = original.LastValidatedAtUtc;

        await Task.Delay(5);
        var second = await h.EodAsync();
        var third = await h.EodAsync();

        var ev = h.Db.SignalAuditEvents.Single();
        Assert.Equal(1, first.Reconciliation!.NewlyActive);
        Assert.Equal(0, second.Created + third.Created);
        Assert.Equal(1, second.Reconciliation!.StillActive);
        Assert.Equal(SignalStatuses.Active, ev.Status);
        Assert.Equal(date, ev.SignalDate);
        Assert.True(ev.LastValidatedAtUtc > validated);
    }

    [Theory]
    [InlineData("AVOID", SignalSources.Watchlist, "STARTER ENTRY")]
    [InlineData("HOLD/REVIEW", SignalSources.Portfolio, "ADD/STAGED ENTRY")]
    [InlineData("WAIT FOR PULLBACK", SignalSources.Watchlist, "STARTER ENTRY")]
    public async Task Lifecycle_ActionChangesToANonActionableOne_InvalidatesAndPreservesTheOriginal(string next, string source, string original)
    {
        var h = await LifecycleHarnessAsync();
        if (source == SignalSources.Portfolio) Hold(h, "FOO");
        h.FinalActions.ExtraWatchlist.Add(Result("FOO", original, source, 50m));
        await h.EodAsync();
        var before = h.Db.SignalAuditEvents.Single();
        var context = before.ContextJson;

        h.FinalActions.ExtraWatchlist[0] = Result("FOO", next, source, 47m);
        var r = await h.EodAsync();

        var ev = h.Db.SignalAuditEvents.Single();
        Assert.Equal(SignalStatuses.Invalidated, ev.Status);
        Assert.StartsWith("FINAL ACTION changed to", ev.StatusReason);
        Assert.NotNull(ev.EpisodeEndedDate);
        Assert.Equal(50m, ev.SignalPrice);
        Assert.Equal(context, ev.ContextJson);
        Assert.Equal(1, r.Reconciliation!.Invalidated);
        Assert.Equal(0, r.Reconciliation.NewlyActive);
    }

    [Fact]
    public async Task Lifecycle_BuyBecomesSell_OldBuyInvalidated_NewSellActive_WithReplacementLink()
    {
        var h = await LifecycleHarnessAsync();
        Hold(h, "HLD");
        h.FinalActions.ExtraWatchlist.Add(Result("HLD", "Small Add", SignalSources.Portfolio, 30m));
        await h.EodAsync();
        h.FinalActions.ExtraWatchlist[0] = Result("HLD", "Cut Loss / Exit", SignalSources.Portfolio, 25m);
        var r = await h.EodAsync();

        var all = h.Db.SignalAuditEvents.OrderBy(e => e.Id).ToList();
        Assert.Equal(SignalStatuses.Invalidated, all[0].Status);
        Assert.Contains("Replaced by", all[0].StatusReason);
        Assert.Equal(all[1].Id, all[0].SupersededByEventId);
        Assert.Equal(SignalStatuses.Active, all[1].Status);
        Assert.Equal(SignalDirections.Sell, all[1].Direction);
        Assert.Equal((1, 1, 1), (r.Reconciliation!.ActiveBefore, r.Reconciliation.NewlyActive, r.Reconciliation.Invalidated));
    }

    [Fact]
    public async Task Lifecycle_ActedRecommendation_StaysActed_AndIsNeverRecreatedAsActive()
    {
        var (h, ev) = await OpenRecommendationAsync();
        await h.Service.SaveActionAsync(User, ev.Id, new SaveSignalActionRequest(SignalMyActions.Actioned, null, null));

        var r1 = await h.EodAsync();
        var r2 = await h.EodAsync();

        var only = h.Db.SignalAuditEvents.Single();
        Assert.Equal(SignalStatuses.Acted, only.Status);
        Assert.Equal(0, r1.Created + r2.Created);
        Assert.Equal(1, r2.Reconciliation!.ActedPreserved);

        h.FinalActions.ExtraWatchlist[0] = Result("FOO", "WAIT FOR PULLBACK", SignalSources.Watchlist, 50m);
        await h.EodAsync();
        Assert.Equal(SignalStatuses.Acted, h.Db.SignalAuditEvents.Single().Status);            // preserved when it later ends
    }

    [Fact]
    public async Task Lifecycle_UserDoingNothing_NeverInvalidates_WhileTheRecommendationIsReconfirmed()
    {
        var (h, _) = await OpenRecommendationAsync();
        await h.EodAsync();
        await h.EodAsync();
        var ev = h.Db.SignalAuditEvents.Single();
        Assert.Equal(SignalStatuses.Active, ev.Status);
        Assert.Equal(SignalMyActions.Pending, ev.MyAction);
        var active = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "Active" });
        Assert.Equal("FOO", Assert.Single(active.Items).Symbol);
    }

    [Fact]
    public async Task Lifecycle_ClosedHolding_StillOnWatchlist_InvalidatesThePortfolioSignal_ButKeepsTheWatchlistOne()
    {
        var h = await LifecycleHarnessAsync();
        h.FinalActions.ExtraWatchlist.Add(Result("EFR", "ADD TO TRADE", SignalSources.Portfolio, 11m));
        h.FinalActions.ExtraWatchlist.Add(Result("EFR", "STARTER ENTRY", SignalSources.Watchlist, 11m));
        Hold(h, "EFR");
        h.Db.WatchlistItems.Add(new WatchlistItem { UserId = User, Symbol = "EFR" });
        await h.Db.SaveChangesAsync();
        await h.EodAsync();
        Assert.Equal(2, h.Db.SignalAuditEvents.Count(e => e.Status == SignalStatuses.Active));

        // The lot is sold; the symbol stays on the Watchlist, so only the Watchlist decision is produced.
        h.Db.PortfolioItems.Single().TransactionType = "CLOSE";
        await h.Db.SaveChangesAsync();
        h.FinalActions.ExtraWatchlist.RemoveAll(x => x.Source == SignalSources.Portfolio);
        await h.EodAsync();

        var portfolio = h.Db.SignalAuditEvents.Single(e => e.Source == SignalSources.Portfolio);
        Assert.Equal(SignalStatuses.Invalidated, portfolio.Status);
        Assert.Equal("Holding closed", portfolio.StatusReason);
        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single(e => e.Source == SignalSources.Watchlist).Status);
    }

    [Fact]
    public async Task Lifecycle_OneTickerFails_OthersAreStillConfirmed_AndTheFailedOneNeedsRevalidation()
    {
        var h = await LifecycleHarnessAsync();
        h.FinalActions.ExtraWatchlist.Add(Result("AAA", "STARTER ENTRY", SignalSources.Watchlist, 10m));
        h.FinalActions.ExtraWatchlist.Add(Result("BBB", "STARTER ENTRY", SignalSources.Watchlist, 20m));
        await h.EodAsync();
        // AAA was last confirmed by an earlier session's EOD.
        h.Db.SignalAuditEvents.Single(e => e.Symbol == "AAA").LastValidatedAtUtc = DateTime.UtcNow.AddDays(-3);
        await h.Db.SaveChangesAsync();
        var aStamp = h.Db.SignalAuditEvents.Single(e => e.Symbol == "AAA").LastValidatedAtUtc;
        await Task.Delay(5);

        h.FinalActions.ExtraWatchlist.RemoveAll(x => x.Symbol == "AAA");
        h.FinalActions.Unknown.Add("AAA");
        var r = await h.EodAsync();

        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single(e => e.Symbol == "AAA").Status);
        Assert.Equal(aStamp, h.Db.SignalAuditEvents.Single(e => e.Symbol == "AAA").LastValidatedAtUtc);   // not renewed
        Assert.True(h.Db.SignalAuditEvents.Single(e => e.Symbol == "BBB").LastValidatedAtUtc > aStamp);
        Assert.Equal((1, 1, 0), (r.Reconciliation!.StillActive, r.Reconciliation.RevalidationRequired, r.Reconciliation.Invalidated));

        var active = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "Active" });
        Assert.Equal(["BBB"], active.Items.Select(i => i.Symbol));
        var reval = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "RevalidationRequired" });
        var row = Assert.Single(reval.Items);
        Assert.Equal("AAA", row.Symbol);
        Assert.False(row.IsActionable);
    }

    [Fact]
    public async Task Lifecycle_FailedEod_ChangesNothing_AndPriorSameSessionConfirmationRemainsValid()
    {
        var (h, _) = await OpenRecommendationAsync();
        h.FinalActions.ExtraWatchlist[0] = Result("FOO", "WAIT FOR PULLBACK", SignalSources.Watchlist, 50m);   // would invalidate if trusted
        var r = await h.EodAsync(complete: false);

        Assert.Equal(0, r.Closed);
        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single().Status);
        var row = Assert.Single((await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "Active" })).Items);
        Assert.True(row.IsActionable);
        Assert.Empty((await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "RevalidationRequired" })).Items);
    }

    [Fact]
    public async Task Lifecycle_HoldingsWithDifferentRoles_AreSeparateRecommendations()
    {
        var h = await LifecycleHarnessAsync();
        Hold(h, "BOFA");
        h.FinalActions.ExtraWatchlist.Add(Result("BOFA", "ADD/STAGED ENTRY", SignalSources.Portfolio, 25m) with { Role = "Strategic" });
        h.FinalActions.ExtraWatchlist.Add(Result("BOFA", "ADD/STAGED ENTRY", SignalSources.Portfolio, 25m) with { Role = "Strategic-Income" });
        await h.EodAsync();
        await h.EodAsync();
        Assert.Equal(2, h.Db.SignalAuditEvents.Count());

        h.FinalActions.ExtraWatchlist.RemoveAll(x => x.Role == "Strategic-Income");
        await h.EodAsync();
        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single(e => e.Role == "Strategic").Status);
        Assert.Equal(SignalStatuses.Invalidated, h.Db.SignalAuditEvents.Single(e => e.Role == "Strategic-Income").Status);
    }

    [Fact]
    public async Task Lifecycle_LegacyClosedStatuses_StayInHistory_AndSupersededShowsAsInvalidated()
    {
        var h = await LifecycleHarnessAsync();
        foreach (var status in new[] { SignalStatuses.Expired, SignalStatuses.Dismissed, SignalStatuses.Superseded, SignalStatuses.Invalidated })
        {
            var ev = Eff(h, "LEG" + status[..3], Day(10), status: status, save: false);
            ev.EpisodeEndedDate = Day(9);
        }
        await h.Db.SaveChangesAsync();

        var invalidated = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "Invalidated" });
        Assert.Equal([SignalStatuses.Invalidated, SignalStatuses.Superseded], invalidated.Items.Select(i => i.Status).Order());
        var all = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "All" });
        Assert.Equal(4, all.Total);
        await h.EodAsync();
        Assert.Equal(4, h.Db.SignalAuditEvents.Count(e => e.Status != SignalStatuses.Active));                 // untouched by EOD
    }

    [Fact]
    public async Task Lifecycle_CardsRowsAndFiltersAgree_AndStatusSortGroupsByTheDisplayedLabel()
    {
        var h = await LifecycleHarnessAsync();
        h.FinalActions.ExtraWatchlist.Add(Result("AAA", "STARTER ENTRY", SignalSources.Watchlist, 10m));
        h.FinalActions.ExtraWatchlist.Add(Result("BBB", "STARTER ENTRY", SignalSources.Watchlist, 20m));
        await h.EodAsync();
        h.Db.SignalAuditEvents.Single(e => e.Symbol == "BBB").LastValidatedAtUtc = DateTime.UtcNow.AddDays(-3);
        var legacy = Eff(h, "OLD", Day(5), status: SignalStatuses.Superseded, save: false);
        legacy.EpisodeEndedDate = Day(4);
        await h.Db.SaveChangesAsync();

        var summary = await h.Service.GetSummaryAsync(User, new SignalsAuditQuery { Status = "All" });
        var active = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "Active" });
        Assert.Equal(1, summary.EntryAdd);                       // only the confirmed recommendation is counted
        Assert.Equal(1, summary.PendingReview);
        Assert.Equal(summary.EntryAdd, active.Total);
        Assert.False((await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "RevalidationRequired" })).Items.Single().IsActionable);

        var asc = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "All", SortBy = "lifecycleStatus", SortDir = "asc" });
        Assert.Equal(["AAA", "OLD", "BBB"], asc.Items.Select(i => i.Symbol));            // Active, Invalidated (legacy Superseded), Revalidation Required
        var desc = await h.Service.QueryAsync(User, new SignalsAuditQuery { Status = "All", SortBy = "lifecycleStatus", SortDir = "desc" });
        Assert.Equal(["BBB", "OLD", "AAA"], desc.Items.Select(i => i.Symbol));
    }

    [Fact]
    public void Calendar_SessionsFollowEachExchange_IncludingEarlyCloseAndUsHoliday()
    {
        // Fri 2026-11-27: NYSE closes early at 13:00, TSX at 16:00.
        var afternoon = new DateTime(2026, 11, 27, 19, 0, 0, DateTimeKind.Utc);                  // 14:00 ET
        Assert.Equal(new DateOnly(2026, 11, 27), TradingCalendar.LastClosedSession(afternoon, MarketExchange.Nyse));
        Assert.Equal(new DateOnly(2026, 11, 26), TradingCalendar.LastClosedSession(afternoon, MarketExchange.Tsx));
        // Thu 2026-11-26 is a US holiday: the NYSE has no new session while the TSX does.
        var evening = new DateTime(2026, 11, 26, 22, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateOnly(2026, 11, 25), TradingCalendar.LastClosedSession(evening, MarketExchange.Nyse));
        Assert.Equal(new DateOnly(2026, 11, 26), TradingCalendar.LastClosedSession(evening, MarketExchange.Tsx));
    }
}
