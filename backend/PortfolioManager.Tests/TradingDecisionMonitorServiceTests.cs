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
        var plan = Plan("TRIM", illustrative: false) with { TargetDirection = null };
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

    [Theory]
    [InlineData(false, 1)] // advisory visibility alone adds no technical target
    [InlineData(true, 2)]  // a manual plan merged into the advisory row keeps its technical monitoring
    public async Task AdvisoryProjection_NeitherExpandsNorRemovesTechnicalMonitoring(bool hasManualPlan, int expected)
    {
        await using var db = Db();
        var plan = Plan("BUY", illustrative: false);
        var personal = PersonalTarget(plan);
        var technical = TechnicalLevel("Support", 50m);
        var board = Board(plan, technical, "Watch", "Profit Protection Watch");
        board = board with
        {
            Rows =
            [
                board.Rows[0] with
                {
                    ActionProvenance = "AppAdvisory",
                    TechnicalMonitoringEligible = false,
                    HasManualPlan = hasManualPlan,
                    TechnicalLevels = [technical, personal],
                },
            ],
        };
        var service = Service(db, new FakeDecisions(board), new FakeOutbox());

        var targets = await service.GetTargetsAsync("owner", default);

        Assert.Equal(expected, targets.Count);
        Assert.Contains(targets, t => t.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan && t.LevelKind == "PersonalTarget");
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
    public async Task Phase7TechnicalIdentity_DoesNotInheritLegacyTimestampProgress()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var legacy = new TradingDecisionMonitorState
        {
            MonitorKey = "legacy-monitor-v1",
            UserId = "owner",
            Symbol = "PMX.TO",
            CompanyName = "PMX Company",
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKey = level.LevelKey,
            LevelKind = level.Kind,
            Classification = level.Classification,
            Label = level.Label,
            LowerPrice = 50m,
            UpperPrice = 50m,
            AnchorPrice = 50m,
            PriceBasis = level.PriceBasis,
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = level.EvidenceSession!.Value,
            PolicyVersion = level.PolicyVersion!,
            EpisodeKey = "legacy-episode",
            CurrentState = TradingDecisionMonitorStates.ConfirmationPending,
            FirstTouchedAtUtc = new DateTime(2026, 12, 29, 14, 40, 0, DateTimeKind.Utc),
            FirstCrossedAtUtc = new DateTime(2026, 12, 29, 14, 45, 0, DateTimeKind.Utc),
            LastQuoteTimestampUtc = new DateTime(2026, 12, 29, 14, 45, 0, DateTimeKind.Utc),
            LastObservedPrice = 50.10m,
            UpdatedAtUtc = new DateTime(2026, 12, 29, 14, 45, 0, DateTimeKind.Utc),
        };
        db.TradingDecisionMonitorStates.Add(legacy);
        await db.SaveChangesAsync();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox());

        await service.RunIntradayAsync(
            "owner", Quote(50m, new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc)),
            default);

        Assert.Equal(2, await db.TradingDecisionMonitorStates.CountAsync());
        var replacement = db.TradingDecisionMonitorStates.Local.Single(
            state => state.MonitorKey != legacy.MonitorKey);
        Assert.StartsWith(
            TradingDecisionMonitorPolicy.PolicyVersion, replacement.PolicyVersion);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, replacement.CurrentState);
        Assert.NotNull(replacement.FirstTouchedAtUtc);
        Assert.Null(replacement.FirstCrossedAtUtc);
        Assert.Equal(TradingDecisionMonitorStates.ConfirmationPending, legacy.CurrentState);
    }

    [Fact]
    public async Task PersonalPlanWithoutDirection_IsNotGivenAnInferredMonitorIdentity()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false) with { TargetDirection = null };
        var level = PersonalTarget(plan);
        var service = Service(db, new FakeDecisions(Board(plan, level)), new FakeOutbox());
        var target = Assert.Single(await service.GetTargetsAsync("owner", default));

        await service.RunIntradayAsync("owner", Quote(48m), default);

        Assert.Equal(TradingDecisionMonitorPolicy.PersonalPolicyVersion, target.PolicyVersion);
        Assert.Empty(db.TradingDecisionMonitorStates);
    }

    [Fact]
    public async Task AmbiguousIllustrativeTarget_DoesNotProduceEventsOnRefresh()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: true) with { TargetDirection = null };
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var outbox = new FakeOutbox();
        var service = Service(db, decisions, outbox);
        var quote = Quote(48m);

        var first = await service.RunIntradayAsync("owner", quote, default);
        var restarted = Service(db, decisions, outbox);
        var second = await restarted.RunIntradayAsync("owner", quote, default);

        Assert.Equal(0, first.EventsCreated);
        Assert.Equal(0, second.EventsCreated);
        Assert.Equal(1, first.AmbiguousDirections);
        Assert.Empty(db.TradingDecisionMonitorEvents);
        Assert.Empty(db.TradingDecisionMonitorStates);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task AmbiguousWatchLevel_IsSuppressedWithExplicitReason()
    {
        await using var db = Db();
        var plan = Plan("WATCH", illustrative: false) with { TargetDirection = null };
        var service = Service(db, new FakeDecisions(Board(plan, PersonalTarget(plan))), new FakeOutbox());

        var result = await service.RunIntradayAsync("owner", Quote(48m), default);

        Assert.Equal(1, result.AmbiguousDirections);
        Assert.Contains(result.Warnings, warning => warning.Contains("ManualTriggerDirectionUnresolved"));
        Assert.Empty(db.TradingDecisionMonitorStates);
        Assert.Empty(db.TradingDecisionMonitorEvents);
    }

    [Fact]
    public async Task QuoteValidation_IsNotReusedAcrossDifferentLevelCurrencies()
    {
        await using var db = Db();
        var cad = TechnicalLevel("Support", 50m);
        var usd = cad with { LevelKey = "usd-support", Currency = "USD" };
        var board = Board(null, cad, "Buy", "BUY / START");
        board = board with { Rows = [board.Rows.Single() with { TechnicalLevels = [cad, usd] }] };
        var validator = new CurrencyValidator();
        var service = Service(db, new FakeDecisions(board), new FakeOutbox(), validator: validator);

        var result = await service.RunIntradayAsync("owner", Quote(50m), default);

        Assert.Equal(2, validator.Calls);
        Assert.Contains(result.Warnings, warning => warning.Contains("currency mismatch"));
        Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Single(db.TradingDecisionMonitorEvents);
    }

    [Fact]
    public async Task AmbiguousPersonalLevel_DoesNotBlockIndependentTechnicalMonitoring()
    {
        await using var db = Db();
        var plan = Plan("BUY", illustrative: false) with { TargetDirection = null };
        var support = TechnicalLevel("Support", 50m);
        var board = Board(plan, support, "Buy", "BUY / START");
        board = board with
        {
            Rows = [board.Rows.Single() with { TechnicalLevels = [support, PersonalTarget(plan)] }],
        };
        var service = Service(db, new FakeDecisions(board), new FakeOutbox());

        var result = await service.RunIntradayAsync("owner", Quote(50m), default);

        Assert.Equal(1, result.AmbiguousDirections);
        var monitorEvent = Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Equal(TradingDecisionMonitorSourceTypes.Technical, monitorEvent.SourceType);
        Assert.Equal("BUY / START", monitorEvent.ApplicationFinalAction);
    }

    [Fact]
    public async Task ClosedSessionExclusions_DoNotDegradeAnOtherwiseHealthyRun()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false) with { TargetDirection = null };
        var service = Service(
            db, new FakeDecisions(Board(plan, TechnicalLevel("Support", 50m))), new FakeOutbox(),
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
        var level = TechnicalLevel("Support", 50m) with { Currency = "USD", SecuritySymbol = "CABA" };
        var service = Service(
            db, new FakeDecisions(Board(plan, level)), new FakeOutbox(),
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
    public async Task SameDayAmbiguousManualLevelChange_DoesNotGenerateEvents()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false) with { TargetDirection = null };
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var service = Service(db, decisions, new FakeOutbox());
        await service.RunIntradayAsync("owner", Quote(46m), default);
        var changed = plan with { TargetPrice = 49m };
        decisions.Response = Board(changed, PersonalTarget(changed));

        await service.RunIntradayAsync("owner", Quote(46m), default);

        Assert.Empty(db.TradingDecisionMonitorStates);
        Assert.Empty(db.TradingDecisionMonitorEvents);
    }

    [Fact]
    public async Task InitialSatisfiedPersonalCondition_PersistsWithoutEvent_ThenCrossesAfterRearm()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var service = Service(db, decisions, new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        var initial = await service.RunIntradayAsync("owner", Quote(48m, first), default);
        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(0, initial.EventsCreated);
        Assert.Equal(TradingDecisionMonitorStates.ConditionSatisfied, state.CurrentState);

        var restarted = Service(db, decisions, new FakeOutbox());
        await restarted.RunIntradayAsync("owner", Quote(47m, first.AddMinutes(5)), default);
        var crossing = await restarted.RunIntradayAsync("owner", Quote(48.1m, first.AddMinutes(10)), default);

        Assert.Equal(1, crossing.EventsCreated);
        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, state.CurrentState);
    }

    [Fact]
    public async Task PriceOrDirectionChange_CreatesANewMonitorIdentity()
    {
        await using var db = Db();
        var plan = Plan("TRIM", illustrative: false);
        var decisions = new FakeDecisions(Board(plan, PersonalTarget(plan)));
        var service = Service(db, decisions, new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(47m, first), default);
        await service.RunIntradayAsync("owner", Quote(48m, first.AddMinutes(5)), default);
        var changed = plan with { TargetDirection = TradingDecisionTriggerDirections.Down };
        decisions.Response = Board(changed, PersonalTarget(changed));
        await service.RunIntradayAsync("owner", Quote(49m, first.AddMinutes(10)), default);

        Assert.Equal(2, await db.TradingDecisionMonitorStates.CountAsync());
        var states = db.TradingDecisionMonitorStates.OrderBy(s => s.Id).ToArray();
        Assert.NotEqual(states[0].MonitorKey, states[1].MonitorKey);
        Assert.Equal(TradingDecisionTriggerDirections.Up, states[0].TriggerDirection);
        Assert.Equal(TradingDecisionTriggerDirections.Down, states[1].TriggerDirection);

        var changedPrice = changed with { TargetPrice = 50m };
        decisions.Response = Board(changedPrice, PersonalTarget(changedPrice));
        await service.RunIntradayAsync("owner", Quote(51m, first.AddMinutes(15)), default);

        Assert.Equal(3, await db.TradingDecisionMonitorStates.CountAsync());
        Assert.Contains(db.TradingDecisionMonitorStates, state => state.AnchorPrice == 50m);
    }

    [Fact]
    public async Task SupportHold_RequiresThreeDistinctObservationsAndTenMinutes()
    {
        await using var db = Db();
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero));
        var level = TechnicalLevel("Support", 50m);
        var outbox = new FakeOutbox();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), outbox, clock: clock);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);
        var result = await service.RunIntradayAsync(
            "owner", Quote(50.20m, first.AddMinutes(10)), default);
        var duplicate = await service.RunIntradayAsync(
            "owner", Quote(50.25m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportHeld, state.CurrentState);
        Assert.Equal(first, state.FirstTouchedAtUtc);
        Assert.Equal(first.AddMinutes(5), state.FirstCrossedAtUtc);
        Assert.Equal(first.AddMinutes(10), state.StateEnteredAtUtc);
        Assert.Equal("BUY / START", state.ApplicationFinalAction);
        Assert.Equal(1, result.TransitionsCreated);
        Assert.Equal(1, result.EventsCreated);
        Assert.Equal(0, duplicate.EventsCreated);
        Assert.Equal(
            [TradingDecisionMonitorEventTypes.TechnicalReview,
             TradingDecisionMonitorEventTypes.TechnicalConfirmation],
            db.TradingDecisionMonitorEvents.OrderBy(e => e.Id).Select(e => e.EventType));
        Assert.Equal(2, outbox.Events.Count);
        Assert.DoesNotContain(outbox.Events,
            e => e.EventType == TradingDecisionMonitorEventTypes.ConfirmedEntry);
    }

    [Fact]
    public async Task ThreeObservationsBeforeTenMinutes_RemainPendingUntilElapsedTimeIsMet()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var service = Service(db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(4)), default);
        await service.RunIntradayAsync("owner", Quote(50.20m, first.AddMinutes(8)), default);

        var pending = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.ConfirmationPending, pending.CurrentState);
        Assert.Equal(first.AddMinutes(4), pending.FirstCrossedAtUtc);
        Assert.Equal(first.AddMinutes(8), pending.LastQuoteTimestampUtc);

        await service.RunIntradayAsync("owner", Quote(50.21m, first.AddMinutes(10)), default);

        Assert.Equal(
            TradingDecisionMonitorStates.SupportHeld,
            Assert.Single(db.TradingDecisionMonitorStates).CurrentState);
    }

    [Fact]
    public async Task BreakoutHold_FailsInsteadOfConfirmingAfterTemporaryBreakout()
    {
        await using var db = Db();
        var level = TechnicalLevel("BreakoutReclaim", 50m);
        var outbox = new FakeOutbox();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Watch", "WATCH")), outbox);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(49.50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.11m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(49.95m, first.AddMinutes(10)), default);
        await service.RunIntradayAsync("owner", Quote(49.80m, first.AddMinutes(15)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SetupFailed, state.CurrentState);
        Assert.Null(state.FirstTouchedAtUtc);
        Assert.DoesNotContain(db.TradingDecisionMonitorEvents,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalConfirmation);
        Assert.Contains(outbox.Events,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalInvalidation);
        Assert.Equal("WATCH", state.ApplicationFinalAction);
    }

    [Fact]
    public async Task BreakoutHold_RequiresThreeValidBeyondBoundaryObservations()
    {
        await using var db = Db();
        var level = TechnicalLevel("BreakoutReclaim", 50m);
        var service = Service(db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(49.50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.11m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(50.15m, first.AddMinutes(10)), default);
        await service.RunIntradayAsync("owner", Quote(50.20m, first.AddMinutes(15)), default);

        Assert.Equal(
            TradingDecisionMonitorStates.BreakoutHeld,
            Assert.Single(db.TradingDecisionMonitorStates).CurrentState);
    }

    [Fact]
    public async Task AlreadyAboveResistance_DoesNotInventABreakoutEpisode()
    {
        await using var db = Db();
        var level = TechnicalLevel("BreakoutReclaim", 50m);
        var outbox = new FakeOutbox();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Watch", "WATCH")), outbox);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50.20m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.30m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(50.40m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.Wait, state.CurrentState);
        Assert.Empty(outbox.Events);
        Assert.DoesNotContain(db.TradingDecisionMonitorEvents,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalConfirmation);
    }

    [Fact]
    public async Task HeldSupport_SubsequentlyBreachingInvalidation_BecomesFailed()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var service = Service(db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(50.20m, first.AddMinutes(10)), default);
        await service.RunIntradayAsync("owner", Quote(49.89m, first.AddMinutes(15)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SetupFailed, state.CurrentState);
        Assert.Equal("BUY / START", state.ApplicationFinalAction);
    }

    [Fact]
    public async Task DuplicateOrBackwardsProviderTimestamp_DoesNotAdvanceConfirmationOrCreateEvents()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var outbox = new FakeOutbox();
        var service = Service(db, new FakeDecisions(Board(null, level, "Manual", null)), outbox);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        var duplicate = await service.RunIntradayAsync("owner", Quote(50.5m, first), default);
        var backwards = await service.RunIntradayAsync(
            "owner", Quote(50.4m, first.AddMinutes(-1)), default);
        var state = Assert.Single(db.TradingDecisionMonitorStates);

        Assert.Equal(0, duplicate.EventsCreated);
        Assert.Equal(0, backwards.EventsCreated);
        Assert.Single(outbox.Events);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, state.CurrentState);
        Assert.Null(state.FirstCrossedAtUtc);
        Assert.Equal(first, state.LastQuoteTimestampUtc);
        Assert.Null(state.ApplicationFinalAction);
    }

    [Fact]
    public async Task MissingObservationGap_InterruptsProgressAndStartsANewSequence()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var service = Service(db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox());
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, state.CurrentState);
        Assert.Equal(first.AddMinutes(10), state.FirstTouchedAtUtc);
        Assert.Null(state.FirstCrossedAtUtc);
    }

    [Fact]
    public async Task StaleObservation_DoesNotAdvanceConfirmationProgress()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var validator = new MutableValidator();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox(),
            validator: validator);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        validator.IsUsable = false;
        var rejected = await service.RunIntradayAsync(
            "owner", Quote(50.10m, first.AddMinutes(5)), default);
        var interrupted = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Null(interrupted.FirstTouchedAtUtc);
        Assert.Null(interrupted.FirstCrossedAtUtc);
        validator.IsUsable = true;
        await service.RunIntradayAsync(
            "owner", Quote(50.10m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(0, rejected.EventsCreated);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, state.CurrentState);
        Assert.Equal(first.AddMinutes(10), state.FirstTouchedAtUtc);
        Assert.Null(state.FirstCrossedAtUtc);
        Assert.DoesNotContain(db.TradingDecisionMonitorEvents,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalConfirmation);
    }

    [Fact]
    public async Task MissingScheduledQuote_InterruptsPendingConfirmation()
    {
        await using var db = Db();
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero));
        var level = TechnicalLevel("Support", 50m);
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox(),
            clock: clock);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);
        clock.Set(new DateTimeOffset(2026, 12, 29, 15, 10, 0, TimeSpan.Zero));
        await service.RunIntradayAsync(
            "owner", new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, state.CurrentState);
        Assert.Null(state.FirstTouchedAtUtc);
        Assert.Null(state.FirstCrossedAtUtc);
        Assert.DoesNotContain(db.TradingDecisionMonitorEvents,
            e => e.EventType == TradingDecisionMonitorEventTypes.TechnicalConfirmation);
    }

    [Fact]
    public async Task HeldSupport_RemainsHistoricalDuringUnavailableQuoteAndRecoversSafely()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var validator = new MutableValidator();
        var service = Service(
            db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), new FakeOutbox(),
            validator: validator);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(50.20m, first.AddMinutes(10)), default);
        validator.IsUsable = false;
        await service.RunIntradayAsync("owner", Quote(50.21m, first.AddMinutes(15)), default);

        var stale = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportHeld, stale.CurrentState);
        Assert.Equal(first.AddMinutes(10), stale.LastQuoteTimestampUtc);

        validator.IsUsable = true;
        await service.RunIntradayAsync("owner", Quote(50.21m, first.AddMinutes(15)), default);

        var recovered = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportHeld, recovered.CurrentState);
        Assert.Equal(first.AddMinutes(15), recovered.LastQuoteTimestampUtc);
        Assert.Equal(first, recovered.FirstTouchedAtUtc);
        Assert.Equal(first.AddMinutes(5), recovered.FirstCrossedAtUtc);
        Assert.Equal(first.AddMinutes(10), recovered.StateEnteredAtUtc);
    }

    [Fact]
    public async Task NewTradingSessionAndEvidenceIdentity_StartFresh()
    {
        await using var db = Db();
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero));
        var firstLevel = TechnicalLevel("Support", 50m, new DateOnly(2026, 12, 24));
        var decisions = new FakeDecisions(Board(null, firstLevel, "Buy", "BUY / START"));
        var service = Service(db, decisions, new FakeOutbox(), clock: clock);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);

        clock.Set(new DateTimeOffset(2026, 12, 30, 15, 0, 0, TimeSpan.Zero));
        decisions.Response = Board(
            null, TechnicalLevel("Support", 50m, new DateOnly(2026, 12, 29)),
            "Buy", "BUY / START");
        await service.RunIntradayAsync(
            "owner", Quote(50m, new DateTime(2026, 12, 30, 15, 0, 0, DateTimeKind.Utc)),
            default);

        var states = await db.TradingDecisionMonitorStates
            .OrderBy(s => s.EpisodeKey)
            .ToListAsync();
        Assert.Equal(2, states.Count);
        Assert.Contains(states, s => s.CurrentState == TradingDecisionMonitorStates.ConfirmationPending);
        var fresh = Assert.Single(states, s =>
            s.EvidenceSession == new DateOnly(2026, 12, 29));
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, fresh.CurrentState);
        Assert.NotNull(fresh.FirstTouchedAtUtc);
        Assert.Null(fresh.FirstCrossedAtUtc);
    }

    [Fact]
    public async Task ValidRearm_PermitsANewTechnicalEpisode()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var outbox = new FakeOutbox();
        var service = Service(db, new FakeDecisions(Board(null, level, "Buy", "BUY / START")), outbox);
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);

        await service.RunIntradayAsync("owner", Quote(50m, first), default);
        await service.RunIntradayAsync("owner", Quote(50.30m, first.AddMinutes(5)), default);
        await service.RunIntradayAsync("owner", Quote(50m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportTest, state.CurrentState);
        Assert.Equal(2, state.EpisodeSequence);
        Assert.Equal(2, outbox.Events.Count);
    }

    [Fact]
    public async Task Restart_PreservesConfirmationProgressWithoutDuplicatingEvents()
    {
        await using var db = Db();
        var level = TechnicalLevel("Support", 50m);
        var decisions = new FakeDecisions(Board(null, level, "Manual", null));
        var outbox = new FakeOutbox();
        var first = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
        var firstService = Service(db, decisions, outbox);

        await firstService.RunIntradayAsync("owner", Quote(50m, first), default);
        await firstService.RunIntradayAsync("owner", Quote(50.10m, first.AddMinutes(5)), default);
        var restartedService = Service(db, decisions, outbox);
        await restartedService.RunIntradayAsync("owner", Quote(50.20m, first.AddMinutes(10)), default);

        var state = Assert.Single(db.TradingDecisionMonitorStates);
        Assert.Equal(TradingDecisionMonitorStates.SupportHeld, state.CurrentState);
        Assert.Equal(2, outbox.Events.Count);
        Assert.Equal("No app recommendation", decisions.Response.Rows.Single().AppAction);
    }

    [Fact]
    public async Task DeliveryFailure_DoesNotRollBackMonitoringStateOrEvent()
    {
        await using var db = Db();
        var outbox = new FakeOutbox { ThrowOnDispatch = true };
        var service = Service(db, new FakeDecisions(Board(null, TechnicalLevel("Support", 50m))), outbox,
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
        var outbox = new FakeOutbox { ThrowOnQueue = true };
        var service = Service(db, new FakeDecisions(Board(null, TechnicalLevel("Support", 50m))), outbox);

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
        new TradingDecisionPlanDto(
            1, "PMX.TO", "PMX Company", "Swing", intent, intent == "WATCH" ? "WATCH TARGET" : "TRIM ON STRENGTH",
            null, 48m, null, "CAD", null, null, "Review at target", "Manual notes", illustrative, true,
            null, null, "PMX.TO", "TSX", "CAD", "Verified", null, 47m, 0.5m, "CAD", "REGULAR",
            new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20), new DateTime(2026, 12, 24), null, null, "AQ==")
        with
        {
            TargetDirection = TradingDecisionTriggerDirections.Up,
        };

    private static TradingDecisionsResponse Board(
        TradingDecisionPlanDto? plan, TradingDecisionTechnicalLevelDto? level,
        string category = "Manual", string? appAction = "No app recommendation")
    {
        var levels = level is null ? [] : new[] { level };
        var plans = plan is null ? null : new[] { plan };
        var row = new TradingDecisionRowDto(
            plan is null ? "signal:1" : $"manual:{plan.Id}", plan is null ? "signal:1" : $"manual:{plan.Id}",
            plan is null ? "SignalTracker" : "ManualPlan", category,
            plan?.Symbol ?? "PMX.TO", plan?.CompanyName ?? "PMX Company",
            plan?.AnalysisSymbol ?? "PMX.TO", false, "Swing", false, "Sell",
            appAction ?? "No app recommendation", null, "ManualPlan",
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
            plan.NextCondition ?? "User-entered level.", plan.TargetDirection);

    private static Dictionary<string, StockQuote> Quote(decimal price) =>
        Quote(price, new DateTime(2026, 12, 29, 14, 59, 0, DateTimeKind.Utc));

    private static Dictionary<string, StockQuote> Quote(decimal price, DateTime providerAt) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["PMX.TO"] = new()
            {
                Symbol = "PMX.TO",
                CurrentPrice = price,
                Currency = "CAD",
                MarketState = "REGULAR",
                SourcePriceTimestamp = new DateTimeOffset(providerAt).ToUnixTimeSeconds(),
            },
        };

    private static TradingDecisionTechnicalLevelDto TechnicalLevel(
        string kind, decimal price, DateOnly? evidenceSession = null) =>
        new(
            $"technical:{kind}", kind, "VerifiedStructural", kind,
            price, price, price, "CAD", "PMX.TO", "ListingComparable",
            0m, 0m, 0m, 1m, true, null, "PM-009 technical evidence",
            "pm009-technical-levels-v1", evidenceSession ?? new DateOnly(2026, 12, 24),
            DateTime.UtcNow, 1m, [], "Monitor verified technical levels.");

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

    private sealed class MutableClock(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;

        public void Set(DateTimeOffset value) => utc = value;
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

    private sealed class MutableValidator : ITradingDecisionIntradayQuoteValidator
    {
        public bool IsUsable { get; set; } = true;

        public Task<TradingDecisionQuoteValidation> ValidateAsync(
            TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
            CancellationToken ct) =>
            Task.FromResult(IsUsable
                ? new TradingDecisionQuoteValidation(
                    true, null, quote!.CurrentPrice, target.Currency,
                    DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp!.Value).UtcDateTime, 60)
                : new TradingDecisionQuoteValidation(
                    false, "Stale: synthetic unavailable observation.", quote!.CurrentPrice,
                    target.Currency, default, 600));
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

    private sealed class CurrencyValidator : ITradingDecisionIntradayQuoteValidator
    {
        public int Calls { get; private set; }

        public Task<TradingDecisionQuoteValidation> ValidateAsync(
            TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
            CancellationToken ct)
        {
            Calls++;
            var matches = target.Currency == quote!.Currency;
            return Task.FromResult(new TradingDecisionQuoteValidation(
                matches, matches ? null : "currency mismatch", quote.CurrentPrice,
                target.Currency, DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp!.Value).UtcDateTime, 60));
        }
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
