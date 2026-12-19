using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Tests;

// Backlog #3: immutable FINAL ACTION AT TRADE and post-close Close Decision Effectiveness.
// Synthetic data only; EF InMemory/SQLite and a fake market-data provider. No live database or provider.
public class Pm003CloseDecisionTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 20, 0, 0, DateTimeKind.Utc); // Tuesday after the close

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    // ── Fixtures ─────────────────────────────────────────────────────────────

    private sealed class TestAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private static TestAccessor Trader(string userId = "u1") => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Role, "Trader")], "test")),
        },
    };

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Pm033RiskTests.SimulateRowVersions(db);
        db.AccountTypes.Add(new AccountType { Name = "A", NormalizedName = "A" });
        db.SaveChanges();
        return db;
    }

    private static SignalAuditEvent Fa(string id, DateOnly session, string role = "Swing", string symbol = "SYNTH.TO",
        string origin = SignalOrigins.Live, string eligibility = SignalEligibility.Verified, DateTime? capturedUtc = null,
        string userId = "u1", DateOnly? ended = null, string status = SignalStatuses.Active, DateTime? statusChanged = null) => new()
    {
        UserId = userId,
        Symbol = symbol,
        AnalysisSymbol = symbol,
        SignalType = SignalTypeCatalog.FinalActionKey(id),
        SignalCategory = SignalCategories.TrimExit,
        Direction = SignalDirections.Sell,
        SignalDate = session,
        CapturedAtUtc = capturedUtc ?? session.ToDateTime(new TimeOnly(22, 0), DateTimeKind.Utc),
        SignalPrice = 10m,
        Role = role,
        Source = SignalSources.Portfolio,
        Origin = origin,
        EpisodeKey = $"{id}|{symbol}|{session:yyyyMMdd}|{Guid.NewGuid():N}",
        EligibilityStatus = eligibility,
        EpisodeEndedDate = ended,
        Status = status,
        StatusChangedAtUtc = statusChanged,
    };

    private static FinalActionTradeContext Tx(DateOnly exec, string role = "Swing", string symbol = "SYNTH.TO") =>
        new("u1", symbol, role, exec);

    // ── FINAL ACTION AT TRADE: resolver ──────────────────────────────────────

    [Fact]
    public void Evaluation_available_before_execution_is_attributed()
    {
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("TRIM", D(2026, 3, 9))]);
        r.IsCaptured.Should().BeTrue();
        r.Source!.SignalType.Should().Be("FA:TRIM");
    }

    [Fact]
    public void Latest_in_effect_evaluation_before_execution_wins()
    {
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)),
            [Fa("HOLD", D(2026, 3, 2)), Fa("EXIT", D(2026, 3, 6)), Fa("TRIM", D(2026, 3, 11))]);
        r.Source!.SignalType.Should().Be("FA:EXIT");
    }

    [Fact]
    public void Same_day_evaluation_is_never_used_when_execution_time_is_unknown()
    {
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("EXIT", D(2026, 3, 10))]);
        r.IsCaptured.Should().BeFalse();
        r.Reason.Should().Be("EvaluatedAfterTrade");
    }

    [Fact]
    public void Evaluation_persisted_after_execution_is_rejected_even_when_dated_earlier()
    {
        var lateCapture = new DateTime(2026, 3, 20, 14, 0, 0, DateTimeKind.Utc);
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("EXIT", D(2026, 3, 9), capturedUtc: lateCapture)]);
        r.IsCaptured.Should().BeFalse();
        r.Reason.Should().Be("EvaluatedAfterTrade");
    }

    [Fact]
    public void Role_mismatch_is_unavailable()
    {
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10), role: "Core"), [Fa("EXIT", D(2026, 3, 9), role: "Swing")]);
        r.IsCaptured.Should().BeFalse();
        r.Reason.Should().Be("RoleMismatch");
    }

    [Fact]
    public void Different_listing_or_user_is_ignored()
    {
        FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("EXIT", D(2026, 3, 9), symbol: "SYNTH")])
            .Reason.Should().Be("NoPersistedEvaluation");
        FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("EXIT", D(2026, 3, 9), userId: "other")])
            .Reason.Should().Be("NoPersistedEvaluation");
    }

    [Fact]
    public void Missing_history_unverified_backfilled_and_lapsed_evaluations_are_unavailable()
    {
        var exec = D(2026, 3, 10);
        FinalActionAtTradeResolver.Resolve(Tx(exec), []).Reason.Should().Be("NoPersistedEvaluation");
        FinalActionAtTradeResolver.Resolve(Tx(exec), [Fa("EXIT", D(2026, 3, 9), eligibility: SignalEligibility.Unverified)])
            .Reason.Should().Be("UnverifiedEvaluation");
        FinalActionAtTradeResolver.Resolve(Tx(exec), [Fa("EXIT", D(2026, 3, 9), origin: SignalOrigins.Backfill)])
            .Reason.Should().Be("UnsupportedOrigin");
        FinalActionAtTradeResolver.Resolve(Tx(exec), [Fa("EXIT", D(2026, 3, 2), ended: D(2026, 3, 5))])
            .Reason.Should().Be("NotInEffect");
        FinalActionAtTradeResolver.Resolve(Tx(exec), [Fa("EXIT", D(2026, 3, 2), status: SignalStatuses.Invalidated,
            statusChanged: new DateTime(2026, 3, 6, 15, 0, 0, DateTimeKind.Utc))])
            .Reason.Should().Be("NotInEffect");
    }

    [Fact]
    public void Conflicting_evaluations_on_the_same_session_are_ambiguous()
    {
        var r = FinalActionAtTradeResolver.Resolve(Tx(D(2026, 3, 10)), [Fa("EXIT", D(2026, 3, 9)), Fa("TRIM", D(2026, 3, 9))]);
        r.Reason.Should().Be("Ambiguous");
    }

    // ── FINAL ACTION AT TRADE: capture through the real transaction flow ─────

    private static AddPortfolioItemRequest Close(DateTime close, string role = "Swing") =>
        new("SYNTH.TO", "Synthetic", 100, 10, "CLOSE", "A", new DateTime(2026, 1, 5), close, 12m, "Manual", role, "Risk Control");

    [Fact]
    public async Task New_close_captures_an_immutable_snapshot_that_later_evaluations_cannot_change()
    {
        await using var db = NewDb();
        db.SignalAuditEvents.Add(Fa("EXIT", D(2026, 3, 9)));
        await db.SaveChangesAsync();
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader());

        var dto = await svc.AddAsync(Close(new DateTime(2026, 3, 10)));
        dto.FinalActionAtTrade!.Status.Should().Be("Captured");
        dto.FinalActionAtTrade.Id.Should().Be("EXIT");

        db.SignalAuditEvents.Add(Fa("HOLD", D(2026, 3, 20)));
        await db.SaveChangesAsync();
        var again = (await svc.GetAllAsync()).Single();
        again.FinalActionAtTrade!.Id.Should().Be("EXIT");
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Capture_is_idempotent_and_corrections_are_flagged_not_rewritten()
    {
        await using var db = NewDb();
        db.SignalAuditEvents.Add(Fa("EXIT", D(2026, 3, 9)));
        await db.SaveChangesAsync();
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader());
        var dto = await svc.AddAsync(Close(new DateTime(2026, 3, 10)));
        var item = await db.PortfolioItems.SingleAsync();

        (await FinalActionAtTradeCapture.StageAsync(db, item, TransactionFinalActionSnapshot.AtRecording, Now, default)).Should().BeNull();

        await svc.UpdateAsync(dto.Id, new UpdatePortfolioItemRequest("Synthetic", 100, 10, TransactionType: "CLOSE", AccountType: "A",
            OpenDate: new DateTime(2026, 1, 5), CloseDate: new DateTime(2026, 3, 12), ClosingPrice: 12m, HoldingRole: "Swing"));
        var after = (await svc.GetAllAsync()).Single();
        after.FinalActionAtTrade!.Id.Should().Be("EXIT");
        after.FinalActionAtTrade.CorrectedSinceCapture.Should().BeTrue();
        (await db.TransactionFinalActionSnapshots.AsNoTracking().SingleAsync()).ExecutionDate.Should().Be(D(2026, 3, 10));
    }

    [Fact]
    public async Task Open_to_close_edit_captures_and_partial_close_attributes_only_the_closed_lot()
    {
        await using var db = NewDb();
        db.SignalAuditEvents.Add(Fa("TRIM", D(2026, 3, 9)));
        await db.SaveChangesAsync();
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader());
        var open = await svc.AddAsync(new("SYNTH.TO", "Synthetic", 100, 10, "OPEN", "A", new DateTime(2026, 1, 5), null, null, "Manual", "Swing", null));
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(0);

        var result = await svc.UpdateAsync(open.Id, new UpdatePortfolioItemRequest("Synthetic", 40, 10, TransactionType: "CLOSE",
            AccountType: "A", OpenDate: new DateTime(2026, 1, 5), CloseDate: new DateTime(2026, 3, 10), ClosingPrice: 12m, HoldingRole: "Swing"));

        result!.Updated.FinalActionAtTrade!.Id.Should().Be("TRIM");
        result.NewOpenItem!.FinalActionAtTrade.Should().BeNull();
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Open_to_close_captures_the_published_portfolio_badge_without_an_audit_event()
    {
        await using var db = NewDb();
        var snapshots = new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance);
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader(), snapshots);
        var open = await svc.AddAsync(new(
            "SYNTH.TO", "Synthetic", 100, 10, "OPEN", "A",
            new DateTime(2026, 1, 5), null, null, "Manual", "Swing", null));
        await snapshots.SaveAsync("u1",
            [new PortfolioSummaryDto(open with
            {
                FinalAction = "Trim / Review",
                FinalActionUpdatedAt = new DateTime(2026, 3, 9, 21, 0, 0, DateTimeKind.Utc),
                FinalActionSession = "2026-03-09",
            }, null)]);

        var result = await svc.UpdateAsync(open.Id, new UpdatePortfolioItemRequest(
            "Synthetic", 100, 10, TransactionType: "CLOSE", AccountType: "A",
            OpenDate: new DateTime(2026, 1, 5), CloseDate: new DateTime(2026, 3, 10),
            ClosingPrice: 12m, HoldingRole: "Swing"));

        result!.Updated.FinalActionAtTrade.Should().Match<FinalActionAtTradeDto>(fa =>
            fa.Status == "Captured" && fa.Id == "TRIM/REVIEW" && fa.Label == "Trim / Review");
        var stored = await db.TransactionFinalActionSnapshots.SingleAsync();
        stored.SourceOrigin.Should().Be("PortfolioBadge");
        stored.SourceEventId.Should().BeNull();
    }

    [Fact]
    public async Task Legacy_null_user_close_uses_authenticated_user_for_signal_attribution()
    {
        await using var db = NewDb();
        db.SignalAuditEvents.Add(Fa("EXIT", D(2026, 3, 9)));
        db.PortfolioItems.Add(new PortfolioItem
        {
            Symbol = "SYNTH.TO",
            CompanyName = "Synthetic",
            Shares = 100,
            AverageCostBasis = 10,
            TransactionType = "OPEN",
            AccountType = "A",
            OpenDate = new DateTime(2026, 1, 5),
            HoldingRole = "Swing",
            UserId = null,
        });
        await db.SaveChangesAsync();
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader());
        var item = await db.PortfolioItems.SingleAsync();

        var result = await svc.UpdateAsync(item.Id, new UpdatePortfolioItemRequest(
            "Synthetic", 100, 10, TransactionType: "CLOSE", AccountType: "A",
            OpenDate: new DateTime(2026, 1, 5), CloseDate: new DateTime(2026, 3, 10),
            ClosingPrice: 12m, HoldingRole: "Swing"));

        result!.Updated.FinalActionAtTrade.Should().Match<FinalActionAtTradeDto>(fa =>
            fa.Status == "Captured" && fa.Id == "EXIT");
        (await db.TransactionFinalActionSnapshots.SingleAsync()).UserId.Should().Be("u1");
    }

    [Fact]
    public async Task Close_without_earlier_persisted_evidence_shows_unavailable_and_never_invents_a_value()
    {
        await using var db = NewDb();
        var svc = new PortfolioService(db, null!, new MutationClock(), Trader());
        var dto = await svc.AddAsync(Close(new DateTime(2026, 3, 10)));
        dto.FinalActionAtTrade!.Status.Should().Be("Unavailable");
        dto.FinalActionAtTrade.Id.Should().BeNull();
        dto.FinalActionAtTrade.Reason.Should().Be("NoPersistedEvaluation");
    }

    [Fact]
    public async Task Backfill_links_only_genuine_history_and_never_overwrites()
    {
        await using var db = NewDb();
        db.PortfolioItems.AddRange(
            new PortfolioItem { UserId = "u1", Symbol = "SYNTH.TO", Shares = 10, AverageCostBasis = 10, TransactionType = "CLOSE", AccountType = "A", HoldingRole = "Swing", OpenDate = new DateTime(2026, 1, 5), CloseDate = new DateTime(2026, 3, 10), ClosingPrice = 12 },
            new PortfolioItem { UserId = "u1", Symbol = "SYNTH.TO", Shares = 10, AverageCostBasis = 10, TransactionType = "CLOSE", AccountType = "A", HoldingRole = "Swing", OpenDate = new DateTime(2026, 1, 5), CloseDate = new DateTime(2026, 2, 3), ClosingPrice = 12 });
        db.SignalAuditEvents.Add(Fa("EXIT", D(2026, 3, 9)));
        await db.SaveChangesAsync();
        var svc = new FinalActionAtTradeBackfillService(db);

        var dry = await svc.RunAsync(true);
        dry.Linked.Should().Be(1);
        dry.Unavailable.Should().Be(1);
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(0);

        var real = await svc.RunAsync(false);
        real.Linked.Should().Be(1);
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(2);

        var second = await svc.RunAsync(false);
        second.AlreadyCaptured.Should().Be(2);
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Sqlite_unique_index_prevents_duplicate_snapshots_for_one_transaction()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.TransactionFinalActionSnapshots.Add(new TransactionFinalActionSnapshot { TransactionId = 7, Symbol = "X.TO", ExecutionDate = D(2026, 3, 10) });
        await db.SaveChangesAsync();
        db.TransactionFinalActionSnapshots.Add(new TransactionFinalActionSnapshot { TransactionId = 7, Symbol = "X.TO", ExecutionDate = D(2026, 3, 10) });
        var act = () => db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    // ── Price-only outcome calculation ───────────────────────────────────────

    private static List<MarketDailyClose> Series(string symbol, DateOnly from, DateOnly to, Func<DateOnly, decimal> price, string? currency = null)
    {
        var ex = TradingCalendar.ExchangeFor(symbol);
        var bars = new List<MarketDailyClose>();
        for (var d = from; d <= to; d = d.AddDays(1))
            if (TradingCalendar.IsTradingDay(d, ex))
            {
                var p = price(d);
                bars.Add(new MarketDailyClose(d, p, p, p * 1.01m, p * 0.99m, 1_000, true, currency ?? TradingCurrency.Resolve(symbol, null).Code));
            }
        return bars;
    }

    private static CloseOutcome Eval(string symbol, DateOnly close, decimal exec, decimal qty, IReadOnlyList<MarketDailyClose>? bars,
        string period = "5D", DateOnly? custom = null, DateOnly? toDate = null, DateTime? now = null)
    {
        var plan = CloseOutcomeCalculator.Plan(symbol, close, period, custom, now ?? Now, toDate);
        return CloseOutcomeCalculator.Finish(plan, symbol, close, exec, qty, bars);
    }

    [Fact]
    public void Five_sessions_skip_weekends_and_the_Good_Friday_holiday()
    {
        // Mon 2026-03-30 + 5 completed sessions: 3/31, 4/1, 4/2, (4/3 Good Friday closed), 4/6, 4/7.
        var plan = CloseOutcomeCalculator.Plan("SYNTH.TO", D(2026, 3, 30), "5D", null, Now, null);
        plan.Target.Should().Be(D(2026, 4, 7));
    }

    [Theory]
    [InlineData("5D", 5)]
    [InlineData("10D", 10)]
    [InlineData("30D", 30)]
    [InlineData("3M", 63)]
    [InlineData("6M", 126)]
    public void Fixed_horizons_are_exact_trading_session_counts(string period, int sessions)
    {
        var close = D(2026, 1, 5);
        var plan = CloseOutcomeCalculator.Plan("SYNTH.TO", close, period, null, Now.AddYears(1), null);
        TradingCalendar.TradingDaysBetween(close, plan.Target!.Value, MarketExchange.Tsx).Should().Be(sessions);
    }

    [Fact]
    public void Favorable_close_reports_decline_and_avoided_dollars_for_the_quantity_sold()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), d => d <= D(2026, 3, 10) ? 50m : 45m);
        var o = Eval("SYNTH.TO", D(2026, 3, 10), 50m, 100m, bars);
        o.Status.Should().Be("Favorable");
        o.PostClosePct.Should().Be(-10m);
        o.AvoidedValue.Should().Be(500m);
    }

    [Fact]
    public void Unfavorable_close_reports_missed_upside_and_negative_avoided_value()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), d => d <= D(2026, 3, 10) ? 50m : 55m);
        var o = Eval("SYNTH.TO", D(2026, 3, 10), 50m, 100m, bars);
        o.Status.Should().Be("Unfavorable");
        o.PostClosePct.Should().Be(10m);
        o.AvoidedValue.Should().Be(-500m);
    }

    [Fact]
    public void Partial_sale_uses_only_the_quantity_actually_sold()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), d => d <= D(2026, 3, 10) ? 50m : 45m);
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 30m, bars).AvoidedValue.Should().Be(150m);
    }

    [Fact]
    public void Equal_price_is_flat_not_unfavorable()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => 50m);
        var o = Eval("SYNTH.TO", D(2026, 3, 10), 50m, 100m, bars);
        o.Status.Should().Be("Flat");
        o.AvoidedValue.Should().Be(0m);
    }

    [Fact]
    public void Incomplete_horizon_is_pending_and_to_date_is_a_strict_cutoff()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 6, 30), d => d <= D(2026, 3, 10) ? 50m : 45m);
        Eval("SYNTH.TO", D(2026, 6, 25), 50m, 10m, bars).Status.Should().Be("Pending");
        // 5D from 3/10 completes 3/17; a To Date of 3/16 must not see that bar.
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, bars, toDate: D(2026, 3, 16)).Status.Should().Be("Pending");
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, bars, toDate: D(2026, 3, 17)).Status.Should().Be("Favorable");
    }

    [Fact]
    public void Custom_date_values_every_close_at_that_session_and_excludes_closes_on_or_after_it()
    {
        var bars = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 6, 30), d => d <= D(2026, 3, 10) ? 50m : d <= D(2026, 4, 15) ? 44m : 60m);
        // A Saturday custom date uses the latest session on or before it (Fri 4/10).
        var o = Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, bars, "Custom", D(2026, 4, 11));
        o.EvaluationSession.Should().Be(D(2026, 4, 10));
        o.FuturePrice.Should().Be(44m);
        Eval("SYNTH.TO", D(2026, 4, 10), 50m, 10m, bars, "Custom", D(2026, 4, 10)).Status.Should().Be("Excluded");
        Eval("SYNTH.TO", D(2026, 4, 20), 50m, 10m, bars, "Custom", D(2026, 4, 10)).Status.Should().Be("Excluded");
        // The To Date cutoff wins over a later custom date.
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, bars, "Custom", D(2026, 6, 1), D(2026, 4, 10)).EvaluationSession.Should().Be(D(2026, 4, 10));
    }

    [Fact]
    public void Missing_or_incomparable_evidence_is_unavailable_never_estimated()
    {
        var good = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => 50m);
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, null).Reason.Should().Be("NoPriceHistory");
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, good.Where(b => b.Date != D(2026, 3, 17)).ToList()).Reason.Should().Be("MissingTargetBar");
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, good.Where(b => b.Date != D(2026, 3, 10)).ToList()).Reason.Should().Be("NoReferenceBar");
        Eval("SYNTH.TO", D(2026, 3, 14), 50m, 10m, good).Reason.Should().Be("CloseDateNotTradingSession");
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 10m, Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => 50m, "USD")).Reason.Should().Be("CurrencyMismatch");
    }

    [Fact]
    public void Split_adjusted_history_that_no_longer_matches_the_unadjusted_execution_is_unavailable()
    {
        // A 2:1 split after the sale re-bases the provider history to ~25 while the recorded execution stays 50.
        var rebased = Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => 25m);
        Eval("SYNTH.TO", D(2026, 3, 10), 50m, 100m, rebased).Reason.Should().Be("PriceBasisMismatch");
        // A 1-for-10 consolidation re-bases the other way.
        Eval("SYNTH.TO", D(2026, 3, 10), 5m, 100m, Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => 50m)).Reason.Should().Be("PriceBasisMismatch");
    }

    private static List<MarketDailyClose> WideRangeSeries(decimal close, decimal low, decimal high, string? currency = null) =>
        Series("SYNTH.TO", D(2026, 3, 1), D(2026, 4, 30), _ => close)
            .Select(b => b with { Low = low, High = high, Open = close }).ToList();

    [Fact]
    public void Large_legitimate_intraday_move_inside_the_session_range_is_still_comparable()
    {
        // The stock fell 25% during the session; the sale printed at 50 (near the high) and the day closed at 38.
        var bars = WideRangeSeries(close: 38m, low: 36m, high: 52m);
        var o = Eval("SYNTH.TO", D(2026, 3, 10), 50m, 100m, bars);
        o.Status.Should().NotBe("Unavailable");
        BasisOk(50m, bars[0]).Should().BeNull();
    }

    private static string? BasisOk(decimal exec, MarketDailyClose bar) => CloseOutcomeCalculator.AssessBasis(exec, bar);

    [Fact]
    public void Price_outside_the_session_range_that_is_not_split_like_is_uncertain_not_adjusted()
    {
        var bar = new MarketDailyClose(D(2026, 3, 10), 40m, 40m, 41m, 39m, 1, true, "CAD");
        BasisOk(50m, bar).Should().Be("PriceBasisUncertain");   // 25% off, but no common split ratio
        BasisOk(36m, bar).Should().Be("PriceBasisUncertain");   // 10% below the low, no common split ratio
    }

    [Fact]
    public void Missing_ohlc_range_cannot_confirm_comparability()
    {
        var noRange = new MarketDailyClose(D(2026, 3, 10), 50m, 50m, 0m, 0m, 1, false, "CAD");
        BasisOk(50m, noRange).Should().Be("PriceBasisUncertain");
        BasisOk(100m, noRange).Should().Be("PriceBasisMismatch"); // same close, but a 2:1 ratio is split-like
    }

    [Fact]
    public void Execution_just_outside_the_range_within_rounding_slack_is_comparable()
    {
        var bar = new MarketDailyClose(D(2026, 3, 10), 50m, 50m, 51m, 49m, 1, true, "CAD");
        BasisOk(51.4m, bar).Should().BeNull();
        BasisOk(52m, bar).Should().Be("PriceBasisUncertain");
    }

    [Fact]
    public void Listing_identity_and_currency_follow_the_traded_symbol()
    {
        var tsx = Series("NVDA.TO", D(2026, 3, 1), D(2026, 4, 30), d => d <= D(2026, 3, 10) ? 200m : 190m);
        var us = Series("NVDA", D(2026, 3, 1), D(2026, 4, 30), d => d <= D(2026, 3, 10) ? 130m : 125m);
        Eval("NVDA.TO", D(2026, 3, 10), 200m, 10m, tsx).Status.Should().Be("Favorable");
        // Underlying USD prices must never be compared with a CDR execution.
        Eval("NVDA.TO", D(2026, 3, 10), 200m, 10m, us).Reason.Should().Be("CurrencyMismatch");
    }

    // ── Service: filters, grouping, currency ─────────────────────────────────

    private sealed class FakeMarket(Dictionary<string, List<MarketDailyClose>> series) : IMarketDataProvider
    {
        public int Calls;
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<MarketDailyClose>?>(series.GetValueOrDefault(symbol));
        }
        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) => Task.FromResult<StockQuote?>(null);
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, StockQuote>());
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => Task.FromResult(("", ""));
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SymbolSearchResult>>([]);
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => Task.FromResult<FundamentalsSnapshot?>(null);
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, DateTime>());
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
    }

    private static PortfolioItem Sale(string symbol, string role, string? source, DateTime close, decimal price, decimal qty = 100m, string? user = "u1") => new()
    {
        UserId = user, Symbol = symbol, Shares = qty, AverageCostBasis = 10, TransactionType = "CLOSE", AccountType = "A",
        HoldingRole = role, DecisionSourceClosed = source, OpenDate = new DateTime(2026, 1, 5), CloseDate = close, ClosingPrice = price,
    };

    private static (CloseDecisionEffectivenessService Svc, FakeMarket Market, AppDbContext Db) Service(params PortfolioItem[] items)
    {
        var db = NewDb();
        db.PortfolioItems.AddRange(items);
        db.SaveChanges();
        var market = new FakeMarket(new(StringComparer.OrdinalIgnoreCase)
        {
            // Falls after 3/10: favorable; rises after 3/10: unfavorable.
            ["DOWN.TO"] = Series("DOWN.TO", D(2026, 1, 1), D(2026, 6, 30), d => d <= D(2026, 3, 10) ? 50m : 45m),
            ["UP.TO"] = Series("UP.TO", D(2026, 1, 1), D(2026, 6, 30), d => d <= D(2026, 3, 10) ? 50m : 55m),
            ["DOWNUS"] = Series("DOWNUS", D(2026, 1, 1), D(2026, 6, 30), d => d <= D(2026, 3, 10) ? 50m : 40m),
        });
        var svc = new CloseDecisionEffectivenessService(db, market, new MemoryCache(new MemoryCacheOptions()), Trader())
        { UtcNow = () => Now };
        return (svc, market, db);
    }

    private static readonly DateTime Mar10 = new(2026, 3, 10);

    [Fact]
    public async Task Summary_counts_eligibility_and_excludes_pending_and_unavailable_from_percentages()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Risk Control", Mar10, 50m),
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m),
            Sale("UP.TO", "Swing", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "Swing", "Manual", new DateTime(2026, 6, 26), 45m),   // 5D not complete
            Sale("MISSING.TO", "Swing", "Manual", Mar10, 50m));                    // no provider data
        await using var _ = db;

        var r = await svc.GetAsync(new CloseDecisionQuery());
        r.Summary.EligibleCount.Should().Be(3);
        r.Summary.FavorableCount.Should().Be(2);
        r.Summary.UnfavorableCount.Should().Be(1);
        r.Summary.PendingCount.Should().Be(1);
        r.Summary.UnavailableCount.Should().Be(1);
        r.Summary.FavorablePct.Should().Be(66.7m);
        r.Summary.UnfavorablePct.Should().Be(33.3m);
        // Declines of 10%, 10% and a 10% rise: average avoided decline = (10 + 10 - 10) / 3.
        r.Summary.AverageAvoidedDeclinePct.Should().Be(3.33m);
    }

    [Fact]
    public async Task Zero_eligible_observations_report_na_not_zero_percent()
    {
        var (svc, _, db) = Service(Sale("MISSING.TO", "Swing", "Manual", Mar10, 50m));
        await using var _ = db;
        var r = await svc.GetAsync(new CloseDecisionQuery());
        r.Summary.EligibleCount.Should().Be(0);
        r.Summary.FavorablePct.Should().BeNull();
        r.Summary.AverageAvoidedDeclinePct.Should().BeNull();
        r.Breakdown.Single().FavorablePct.Should().BeNull();
    }

    [Fact]
    public async Task Role_filter_uses_the_historical_transaction_role_and_breakdown_groups_by_source_or_role()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Risk Control", Mar10, 50m),
            Sale("UP.TO", "Strategic", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "Core", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "", "Manual", Mar10, 50m));
        await using var _ = db;

        (await svc.GetAsync(new CloseDecisionQuery(Role: "Swing"))).Summary.TotalCloses.Should().Be(1);
        (await svc.GetAsync(new CloseDecisionQuery(Role: "Non-Swing"))).Summary.TotalCloses.Should().Be(2); // roleless is never guessed
        (await svc.GetAsync(new CloseDecisionQuery(Role: "All"))).Summary.TotalCloses.Should().Be(4);

        var bySource = (await svc.GetAsync(new CloseDecisionQuery(GroupBy: "Source"))).Breakdown;
        bySource.Single(b => b.Key == "Manual").EligibleCount.Should().Be(3);
        bySource.Single(b => b.Key == "Risk Control").FavorablePct.Should().Be(100m);

        var byRole = (await svc.GetAsync(new CloseDecisionQuery(GroupBy: "Role"))).Breakdown;
        byRole.Select(b => b.Key).Should().BeEquivalentTo("Swing", "Strategic", "Core", "Unspecified");
    }

    [Fact]
    public async Task Cad_and_usd_dollar_impact_are_never_added_together()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m, 100m),
            Sale("DOWNUS", "Swing", "Manual", Mar10, 50m, 10m));
        await using var _ = db;
        var r = await svc.GetAsync(new CloseDecisionQuery());
        r.Summary.AvoidedValueByCurrency.Should().BeEquivalentTo(
            [new CurrencyAmountDto("CAD", 500m, 1), new CurrencyAmountDto("USD", 100m, 1)]);
    }

    [Fact]
    public async Task Closed_date_range_filters_the_population_and_rows_default_to_worst_outcome_first()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m),
            Sale("UP.TO", "Swing", "Manual", Mar10, 50m),
            Sale("UP.TO", "Swing", "Manual", new DateTime(2026, 2, 3), 50m));
        await using var _ = db;

        var all = await svc.GetAsync(new CloseDecisionQuery());
        all.Rows[0].PostClosePct.Should().BeGreaterThan(all.Rows[^1].PostClosePct!.Value);

        var ranged = await svc.GetAsync(new CloseDecisionQuery(ClosedFrom: D(2026, 3, 1), ClosedTo: D(2026, 3, 31)));
        ranged.Summary.TotalCloses.Should().Be(2);
    }

    [Fact]
    public async Task Custom_period_excludes_closes_that_cannot_be_observed_and_requires_a_date()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "Swing", "Manual", new DateTime(2026, 5, 20), 45m));
        await using var _ = db;
        var r = await svc.GetAsync(new CloseDecisionQuery(Period: "Custom", CustomDate: D(2026, 4, 30)));
        r.Summary.TotalCloses.Should().Be(1);
        r.Summary.ExcludedCount.Should().Be(1);
        await svc.Invoking(s => s.GetAsync(new CloseDecisionQuery(Period: "Custom"))).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Price_history_is_fetched_once_per_symbol_and_cached_across_requests()
    {
        var (svc, market, db) = Service(
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "Swing", "Risk Control", Mar10, 50m));
        await using var _ = db;
        await svc.GetAsync(new CloseDecisionQuery(Period: "5D"));
        await svc.GetAsync(new CloseDecisionQuery(Period: "10D"));
        market.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Other_users_closes_are_not_visible()
    {
        var (svc, _, db) = Service(
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m),
            Sale("DOWN.TO", "Swing", "Manual", Mar10, 50m, user: "someone-else"));
        await using var _ = db;
        (await svc.GetAsync(new CloseDecisionQuery())).Summary.TotalCloses.Should().Be(1);
    }
}
