using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionMonitorServiceTests
{
    [Fact]
    public async Task MonitoringTargets_IgnoreTheUiVisibilityResponse()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var decisions = new FakeDecisions(
            new TradingDecisionsResponse(
                new TradingDecisionSummaryDto(0, 0, 1, 0, 0),
                [], new DateOnly(2026, 12, 24), DateTime.UtcNow, false, "Validated"))
        {
            MonitoringResponse = Board(plan, PersonalTarget(plan)),
        };
        var service = Service(db, decisions, new FakeOutbox());

        var targets = await service.GetTargetsAsync("owner", default);

        Assert.Single(targets);
        Assert.Equal("PMX.TO", targets[0].Symbol);
    }

    [Fact]
    public async Task CurrentDiscoveredTechnicalLevel_IsAdmittedToMonitoringTargets()
    {
        await using var db = Db();
        var plan = Plan("BUY", illustrative: false);
        var session = new DateOnly(2026, 12, 24);
        var technical = PersonalTarget(plan) with
        {
            LevelKey = "discovered-support",
            Kind = "Support",
            Classification = "VerifiedStructural",
            Label = "Confirmed support",
            Source = "PM-009 technical snapshot",
            AnchorPrice = 46m,
            LowerPrice = 46m,
            UpperPrice = 46m,
            PriceBasis = "ListingComparable",
            EvidenceSession = session,
        };
        var service = Service(db, new FakeDecisions(Board(plan, technical)), new FakeOutbox());

        var target = Assert.Single(await service.GetTargetsAsync("owner", default));

        Assert.Equal(TradingDecisionMonitorSourceTypes.Technical, target.SourceType);
        Assert.Equal(session, target.EvidenceSession);
        Assert.Equal("discovered-support", target.LevelKey);
    }

    [Fact]
    public async Task ManualIllustrativeTarget_PersistsOneReviewAndDoesNotDuplicate()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: true);
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var outbox = new FakeOutbox();
        var service = Service(db, decisions, outbox);
        var quote = Quote(48m);

        var first = await service.RunIntradayAsync("owner", quote, default);
        var second = await service.RunIntradayAsync("owner", quote, default);

        Assert.Equal(1, first.EventsCreated);
        Assert.Equal(0, second.EventsCreated);
        var monitorEvent = Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Equal(TradingDecisionMonitorEventTypes.ManualPlanReview, monitorEvent.EventType);
        Assert.Equal("TRIM ON STRENGTH", monitorEvent.ManualAction);
        Assert.True(monitorEvent.IsIllustrative);
        Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Single(outbox.Events);
    }

    [Fact]
    public async Task AmbiguousWatchLevel_IsSuppressedWithExplicitReason()
    {
        await using var db = Db();
        var plan = Plan("WATCH", illustrative: false);
        var service = Service(db, new FakeDecisions(Board(plan, PersonalTarget(plan))), new FakeOutbox());

        var result = await service.RunIntradayAsync("owner", Quote(48m), default);

        Assert.Equal(1, result.AmbiguousDirections);
        Assert.Contains(result.Warnings, warning => warning.Contains("ManualTriggerDirectionUnresolved"));
        Assert.Empty(db.TradingDecisionMonitorStates);
        Assert.Empty(db.TradingDecisionMonitorEvents);
    }

    [Fact]
    public async Task ClosedSessionExclusions_DoNotDegradeAnOtherwiseHealthyRun()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var service = Service(
            db, new FakeDecisions(Board(plan, PersonalTarget(plan))), new FakeOutbox(),
            validator: new ClosedSessionValidator(),
            clock: new FixedClock(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero)));

        var result = await service.RunIntradayAsync("owner", Quote(48m), default);

        var run = Assert.Single(db.TradingDecisionMonitorRuns);
        Assert.Equal(TradingDecisionMonitorRunStatuses.Healthy, run.Status);
        Assert.Contains("Expected closed-session exclusions", run.Detail);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task ClosedQuoteDuringOpenUsSession_IsARealQuoteFailure()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false) with
        {
            Symbol = "CABA",
            CompanyName = "CABA",
            Currency = "USD",
            AnalysisSymbol = "CABA",
            AnalysisMarket = "US",
            AnalysisCurrency = "USD",
        };
        var service = Service(
            db, new FakeDecisions(Board(plan, PersonalTarget(plan))), new FakeOutbox(),
            validator: new ClosedSessionValidator(),
            clock: new FixedClock(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero)));

        var result = await service.RunIntradayAsync(
            "owner", new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase)
            {
                ["CABA"] = new()
                {
                    Symbol = "CABA",
                    CurrentPrice = 48m,
                    Currency = "USD",
                    MarketState = "REGULAR",
                    SourcePriceTimestamp = new DateTimeOffset(2026, 12, 28, 14, 59, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
                },
            },
            default);

        var run = Assert.Single(db.TradingDecisionMonitorRuns);
        Assert.Equal(TradingDecisionMonitorRunStatuses.QuotesUnavailable, run.Status);
        Assert.Contains(result.Warnings, warning => warning.StartsWith("CABA:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SameDayManualLevelChange_CreatesANewMonitorIdentity()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var service = Service(db, decisions, new FakeOutbox());
        await service.RunIntradayAsync("owner", Quote(46m), default);
        var changed = plan with { TargetPrice = 49m };
        decisions.Response = Board(changed, PersonalTarget(changed));

        await service.RunIntradayAsync("owner", Quote(46m), default);

        Assert.Equal(2, await db.TradingDecisionMonitorStates.CountAsync());
    }

    [Fact]
    public async Task DeliveryFailure_DoesNotRollBackMonitoringStateOrEvent()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var outbox = new FakeOutbox { ThrowOnDispatch = true };
        var service = Service(db, new FakeDecisions(Board(plan, PersonalTarget(plan))), outbox,
            new TradingDecisionMonitorOptions
            {
                Enabled = true,
                DeliveryMode = TradingDecisionNotificationModes.Live,
                LiveDeliveryEnabled = true,
            });

        var result = await service.RunIntradayAsync("owner", Quote(48m), default);

        Assert.Equal(1, result.EventsCreated);
        Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Contains(result.Warnings, warning => warning.Contains("outbox dispatch failed"));
        Assert.Equal(1, outbox.DispatchCalls);
    }

    [Fact]
    public async Task PrecedenceFailure_DoesNotRollBackMonitoringStateOrEvent()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var outbox = new FakeOutbox { ThrowOnQueue = true };
        var service = Service(db, new FakeDecisions(Board(plan, PersonalTarget(plan))), outbox);

        var result = await service.RunIntradayAsync("owner", Quote(48m), default);

        Assert.Equal(1, result.EventsCreated);
        Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Contains(result.Warnings, warning => warning.Contains("precedence deferred"));
    }

    [Fact]
    public async Task EodConfirmation_IsProducedFromAuthoritativeSnapshotWithoutAnotherIntradayCycle()
    {
        await using var db = Db();
        var state = State();
        db.TradingDecisionMonitorStates.Add(state);
        await db.SaveChangesAsync();
        var outbox = new FakeOutbox();
        var service = Service(db, new FakeDecisions(Board(null, null)), outbox,
            new TradingDecisionMonitorOptions
            {
                Enabled = true,
                DeliveryMode = TradingDecisionNotificationModes.Live,
                LiveDeliveryEnabled = true,
            });

        var created = await service.ProcessEodConfirmationAsync(
            "owner", Snapshot(), default);

        Assert.Equal(1, created);
        var monitorEvent = Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Equal(TradingDecisionMonitorEventTypes.ConfirmedEntry, monitorEvent.EventType);
        Assert.Equal(TradingDecisionEventSeverities.Confirmed, monitorEvent.Severity);
        Assert.Equal("BUY / START", monitorEvent.ApplicationFinalAction);
        Assert.Single(outbox.Events);
        Assert.Equal(1, outbox.DispatchCalls);
    }

    [Fact]
    public async Task EodAutomationStep_IsIndependentOfIntradayCycleAndFailureIsNonBlocking()
    {
        var monitor = new FakeMonitor();
        var snapshot = Snapshot();

        var skipped = await EodAutomationOrchestratorService.RunTradingDecisionConfirmationStepAsync(
            monitor, "owner", snapshot, false, NullLogger.Instance, default);
        var confirmed = await EodAutomationOrchestratorService.RunTradingDecisionConfirmationStepAsync(
            monitor, "owner", snapshot, true, NullLogger.Instance, default);
        monitor.Fail = true;
        var failed = await EodAutomationOrchestratorService.RunTradingDecisionConfirmationStepAsync(
            monitor, "owner", snapshot, true, NullLogger.Instance, default);

        Assert.Equal(0, skipped);
        Assert.Equal(1, confirmed);
        Assert.Equal(0, failed);
        Assert.Equal(2, monitor.Calls);
    }

    private static TradingDecisionMonitorService Service(
        AppDbContext db, FakeDecisions decisions, FakeOutbox outbox,
        TradingDecisionMonitorOptions? options = null,
        ITradingDecisionIntradayQuoteValidator? validator = null,
        TimeProvider? clock = null) =>
        new(
            db, decisions, validator ?? new UsableValidator(), outbox,
            options ?? new TradingDecisionMonitorOptions { Enabled = true },
            clock ?? new FixedClock(new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero)),
            NullLogger<TradingDecisionMonitorService>.Instance);

    private static TradingDecisionPlanDto Plan(string intent, bool illustrative) =>
        new(
            1, "PMX.TO", "PMX Company", "Swing", intent, intent == "WATCH" ? "WATCH TARGET" : "TRIM ON STRENGTH",
            null, 48m, null, "CAD", null, null, "Review at target", "Manual notes", illustrative, true,
            null, null, "PMX.TO", "TSX", "CAD", "Verified", null, 47m, 0.5m, "CAD", "REGULAR",
            new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20), new DateTime(2026, 12, 24), null, null, "AQ==");

    private static TradingDecisionsResponse Board(
        TradingDecisionPlanDto? plan, TradingDecisionTechnicalLevelDto? level)
    {
        var levels = level is null ? [] : new[] { level };
        var plans = plan is null ? null : new[] { plan };
        var row = new TradingDecisionRowDto(
            plan is null ? "signal:1" : $"manual:{plan.Id}", plan is null ? "signal:1" : $"manual:{plan.Id}",
            plan is null ? "SignalTracker" : "ManualPlan", "Manual",
            plan?.Symbol ?? "PMX.TO", plan?.CompanyName ?? "PMX Company",
            plan?.AnalysisSymbol ?? "PMX.TO", false, "Swing", false, "Sell", "No app recommendation", null, "ManualPlan",
            null, null, null, false, new TradingDecisionManagementDto("ManualPlan", "TRIM ON STRENGTH", "Notes", null),
            new TradingDecisionQuoteDto(47m, 0m, plan?.Currency ?? "CAD", "REGULAR", DateTime.UtcNow, DateTime.UtcNow, "Stored", "Test"),
            new TradingDecisionLevelsDto(null, null, null, null, 48m, 1m, null, plan?.Currency ?? "CAD", null, "Not set", null, null, []),
            plan?.NextCondition, null, null, null, DateTime.UtcNow, new DateOnly(2026, 12, 24),
            "Manual", 2, new TradingDecisionDetailsDto(null, null, [], [], [], "Test"),
            plan is not null, null, plans, null, plan?.NextCondition,
            levels, levels.FirstOrDefault(), levels.FirstOrDefault()?.NextCondition, "Personal");
        return new TradingDecisionsResponse(
            new TradingDecisionSummaryDto(0, 0, plan is null ? 0 : 1, 0, 1),
            [row], new DateOnly(2026, 12, 24), DateTime.UtcNow, false, "Validated");
    }

    private static TradingDecisionTechnicalLevelDto PersonalTarget(TradingDecisionPlanDto plan) =>
        new(
            $"manual:{plan.Id}:PersonalTarget", "PersonalTarget", "UserEnteredPersonal",
            "My target level", plan.TargetPrice, plan.TargetPrice, plan.TargetPrice,
            plan.Currency, plan.Symbol, "Listing", -1m, -2m, null, null, true, null,
            "ManualPlan", null, null, plan.UpdatedAtUtc, null, [],
            plan.NextCondition ?? "User-entered level.");

    private static Dictionary<string, StockQuote> Quote(decimal price) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["PMX.TO"] = new()
            {
                Symbol = "PMX.TO",
                CurrentPrice = price,
                Currency = "CAD",
                MarketState = "REGULAR",
                SourcePriceTimestamp = new DateTimeOffset(2026, 12, 29, 14, 59, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            },
        };

    private static TradingDecisionMonitorState State() => new()
    {
        MonitorKey = "state-key",
        UserId = "owner",
        Symbol = "PMX.TO",
        CompanyName = "PMX Company",
        Exchange = "Tsx",
        Currency = "CAD",
        SourceType = TradingDecisionMonitorSourceTypes.Technical,
        LevelKey = "level-key",
        LevelKind = "BreakoutReclaim",
        Classification = "VerifiedStructural",
        Label = "Breakout",
        LowerPrice = 46m,
        UpperPrice = 46m,
        AnchorPrice = 46m,
        PriceBasis = "ListingComparable",
        Atr = 1m,
        TriggerDirection = TradingDecisionTriggerDirections.Up,
        EvidenceSession = new DateOnly(2026, 12, 24),
        PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
        EpisodeKey = "episode",
        EpisodeSequence = 1,
        PreviousState = TradingDecisionMonitorStates.BreakoutTest,
        CurrentState = TradingDecisionMonitorStates.ConfirmationPending,
        LastObservedPrice = 46.2m,
        LastQuoteTimestampUtc = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc),
        UpdatedAtUtc = DateTime.UtcNow,
    };

    private static FinalActionSnapshotDto Snapshot()
    {
        var result = new FinalActionResultDto(
            "PMX.TO", "Watchlist", 1, "Swing", "BUY / START", "BUY/START", "Entry", "Buy",
            "buy", "DEVELOPING", "ma-confirmed-buy", "Uptrend", "Bull Turn", "Starter", "Normal",
            "Starter entry", null, false, 46.2m, "PMX.TO", "CAD",
            IsActionable: true, EvaluationState: "CurrentValid", EvidenceHealth: "Fresh",
            DataAsOfDate: new DateOnly(2026, 12, 24), ExpectedSession: new DateOnly(2026, 12, 24),
            QuoteTimestampUtc: new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc));
        return new FinalActionSnapshotDto([], [result], DateTime.UtcNow);
    }

    private static AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FixedClock(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }

    private sealed class FakeDecisions(TradingDecisionsResponse response) : ITradingDecisionsService
    {
        public TradingDecisionsResponse Response { get; set; } = response;
        public TradingDecisionsResponse? MonitoringResponse { get; set; }
        public Task<TradingDecisionsResponse> GetAsync(string userId, CancellationToken ct) =>
            Task.FromResult(Response);
        public Task<TradingDecisionsResponse> GetForMonitoringAsync(string userId, CancellationToken ct) =>
            Task.FromResult(MonitoringResponse ?? Response);
        public Task<TradingDecisionsResponse> RefreshQuotesAsync(string userId, CancellationToken ct) =>
            Task.FromResult(Response);
        public Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildTechnicalEvidenceAsync(
            string userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureTechnicalEvidenceAsync(
            string userId, string symbol, CancellationToken ct) => throw new NotSupportedException();
        public Task HideAsync(string userId, string rowKey, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private sealed class UsableValidator : ITradingDecisionIntradayQuoteValidator
    {
        public Task<TradingDecisionQuoteValidation> ValidateAsync(
            TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
            CancellationToken ct) =>
            Task.FromResult(new TradingDecisionQuoteValidation(
                true, null, quote!.CurrentPrice, target.Currency,
                DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp!.Value).UtcDateTime, 60));
    }

    private sealed class ClosedSessionValidator : ITradingDecisionIntradayQuoteValidator
    {
        public Task<TradingDecisionQuoteValidation> ValidateAsync(
            TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
            CancellationToken ct) =>
            Task.FromResult(new TradingDecisionQuoteValidation(
                false, "ClosedSession: provider market state is CLOSED.", 0m,
                target.Currency, default, 0));
    }

    private sealed class FakeOutbox : ITradingDecisionNotificationOutbox
    {
        public List<TradingDecisionMonitorEvent> Events { get; } = [];
        public int DispatchCalls { get; private set; }
        public bool ThrowOnQueue { get; set; }
        public bool ThrowOnDispatch { get; set; }
        public Task<TradingDecisionNotificationDelivery?> QueueAsync(
            TradingDecisionMonitorEvent monitorEvent, CancellationToken ct)
        {
            if (ThrowOnQueue)
                throw new InvalidOperationException("precedence lookup unavailable");
            Events.Add(monitorEvent);
            return Task.FromResult<TradingDecisionNotificationDelivery?>(null);
        }
        public Task<int> DispatchPendingAsync(CancellationToken ct)
        {
            DispatchCalls++;
            if (ThrowOnDispatch)
                throw new InvalidOperationException("smtp unavailable");
            return Task.FromResult(0);
        }
        public Task<TradingDecisionAlertTestResult> SendSampleAlertsAsync(CancellationToken ct) =>
            Task.FromResult(new TradingDecisionAlertTestResult(3, 0, 2));
    }

    private sealed class FakeMonitor : ITradingDecisionMonitorService
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public Task<IReadOnlyList<TradingDecisionMonitorTarget>> GetTargetsAsync(
            string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionMonitorTarget>>([]);
        public Task<TradingDecisionMonitorRunResult> RunIntradayAsync(
            string userId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<int> ProcessEodConfirmationAsync(
            string userId, FinalActionSnapshotDto snapshot, CancellationToken ct)
        {
            Calls++;
            if (Fail) throw new InvalidOperationException("outbox unavailable");
            return Task.FromResult(1);
        }
    }
}
