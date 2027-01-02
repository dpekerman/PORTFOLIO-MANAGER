using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>
/// One Strategic STARTER ENTRY from the engine's candidate to its removal: EOD capture, Trading Decisions, intraday
/// invalidation, EOD reassessment and the next rebuild. A personal plan on the same ticker stays independent.
/// </summary>
public sealed class StrategicStarterEntryLifecycleTests
{
    private const string Symbol = "PMX.TO";
    private const string User = SignalsAuditServiceTests.User;

    [Fact]
    public async Task StarterEntry_IsCaptured_Invalidated_Reassessed_AndRemoved_WithoutTouchingMyPlan()
    {
        var candidate = FinalActionEngine.TranslateForWatchlist(
            Pm024Stage2WatchlistPrecedenceTests.BipLike(), "Strategic");
        Assert.Equal("STARTER ENTRY", candidate.FinalAction);

        var audit = new SignalsAuditServiceTests.Harness([]);
        var board = TradingDecisionsServiceTests.Create(audit.Db, new OpenDecisionsService(audit.Db));
        var myPlan = TradingDecisionsServiceTests.ManualPlan(90, Symbol, "Non-Swing", "BUY", "Buy on weakness") with
        {
            EntryPrice = 45m,
            EntryDirection = TradingDecisionTriggerDirections.Down,
        };
        board.Plans.Items.Add(myPlan);

        // A candidate alone is not a confirmed entry.
        Assert.DoesNotContain(await Rows(board.Service), row => row.Category == "Buy" && row.Symbol == Symbol);

        audit.FinalActions.ExtraWatchlist.Add(Watchlist(candidate.FinalAction));
        Assert.Equal(1, (await audit.EodAsync()).Created);
        var entry = Assert.Single(await Rows(board.Service), row => row.Symbol == Symbol && row.Category == "Buy");
        Assert.Equal("STARTER ENTRY", entry.AppActionId);

        // Intraday: the support test fails. The monitor records it; the authoritative action is not changed.
        var monitor = TradingDecisionMonitorServiceTests.Service(
            audit.Db,
            new TradingDecisionMonitorServiceTests.FakeDecisions(TradingDecisionMonitorServiceTests.Board(
                null, TradingDecisionMonitorServiceTests.TechnicalLevel("Support", 50m), "Buy", "STARTER ENTRY")),
            new TradingDecisionMonitorServiceTests.FakeOutbox());
        var at = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
        await monitor.RunIntradayAsync(User, TradingDecisionMonitorServiceTests.Quote(50m, at), default);
        await monitor.RunIntradayAsync(User, TradingDecisionMonitorServiceTests.Quote(49.8m, at.AddMinutes(5)), default);

        var state = Assert.Single(audit.Db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SetupFailed, state.CurrentState);
        Assert.Contains(audit.Db.TradingDecisionMonitorEvents,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalInvalidation);
        Assert.Single(await Rows(board.Service), row => row.Symbol == Symbol && row.Category == "Buy");

        // EOD reassessment on damaged evidence downgrades the candidate and closes the recommendation.
        var downgraded = FinalActionEngine.TranslateForWatchlist(
            Pm024Stage2WatchlistPrecedenceTests.BipLike(i => i with
            {
                Rsi = 38, RsiSignal = 40, CurrentPrice = 45, OpenPrice = 45.2, PreviousClose = 45.1,
                DayHigh = 45.8, DayLow = 44.5, MacdHistDelta = -0.2, FibZone = "Trend Damage", FibStatus = "Below 78.6",
                PriceStructure = new FinalActionPriceStructure(false, "TRANSITION", "NONE", "NONE", "NONE"),
            }), "Strategic");
        Assert.NotEqual("STARTER ENTRY", downgraded.FinalAction);
        var reassessed = Watchlist(downgraded.FinalAction);
        audit.FinalActions.ExtraWatchlist[0] = reassessed;
        await audit.EodAsync();

        Assert.Equal(SignalStatuses.Invalidated, Assert.Single(audit.Db.SignalAuditEvents).Status);
        Assert.Equal(0, await monitor.ProcessEodConfirmationAsync(
            User, new FinalActionSnapshotDto([reassessed], [], DateTime.UtcNow), default));

        // The next build no longer offers the entry; the personal plan is exactly as saved.
        var rebuilt = await Rows(board.Service);
        Assert.DoesNotContain(rebuilt, row => row.Symbol == Symbol && row.Category == "Buy");
        var planRow = Assert.Single(rebuilt, row => row.Symbol == Symbol);
        Assert.Equal(myPlan, Assert.Single(planRow.ManualPlans!));
    }

    private static async Task<IReadOnlyList<TradingDecisionRowDto>> Rows(TradingDecisionsService service) =>
        (await service.GetAsync(User, CancellationToken.None)).Rows;

    private static FinalActionResultDto Watchlist(string action)
    {
        var definition = FinalActionCatalog.Describe(action);
        return new FinalActionResultDto(
            Symbol, SignalSources.Watchlist, null, "Strategic", action, definition.Id, definition.Category,
            definition.Direction, "buy", "DEVELOPING", "ma-confirmed-buy", "Quality Trend Entry", "Uptrend",
            "Hold Longs", "No Gap", "hover", "reason", false, 53.19m, Symbol, "CAD");
    }
}
