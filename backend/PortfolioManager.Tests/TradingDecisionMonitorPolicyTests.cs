using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionMonitorPolicyTests
{
    [Theory]
    [InlineData("BUY", "PersonalEntry")]
    [InlineData("ADD", "PersonalTarget")]
    [InlineData("SELL", "PersonalTarget")]
    [InlineData("PROTECT", "PersonalInvalidation")]
    public void LegacyManualDirection_IsNotInferredFromIntentOrLevel(
        string intent, string kind)
    {
        var target = Target("ManualPlan", kind, "UserEnteredPersonal") with { ManualIntent = intent };

        Assert.Null(TradingDecisionMonitorPolicy.ResolveDirection(target));
    }

    [Theory]
    [InlineData("WATCH", "PersonalEntry")]
    [InlineData("WATCH", "PersonalInvalidation")]
    [InlineData("PROTECT", "PersonalTarget")]
    [InlineData("BUY", "Unknown")]
    public void AmbiguousManualDirection_IsSuppressed(string intent, string kind)
    {
        var target = Target("ManualPlan", kind, "UserEnteredPersonal") with { ManualIntent = intent };
        var result = TradingDecisionMonitorPolicy.Evaluate(
            target, null, 49m, Options());

        Assert.Equal("ManualTriggerDirectionUnresolved", result.Reason);
        Assert.False(result.ShouldPersistEvent);
    }

    [Fact]
    public void ExplicitManualTarget_ObservedCrossingProducesReview()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "BUY",
            TriggerDirection = TradingDecisionTriggerDirections.Up,
        };
        var state = State();
        state.LastObservedPrice = 49m;

        var result = TradingDecisionMonitorPolicy.Evaluate(target, state, 50.8m, Options(),
            state.LastQuoteTimestampUtc!.Value.AddMinutes(5));

        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, result.CurrentState);
        Assert.Equal(TradingDecisionMonitorEventTypes.ManualPlanReview, result.EventType);
        Assert.True(result.ShouldPersistEvent);
        Assert.Contains("Personal target crossed", result.Reason);
        Assert.Contains("50", result.Reason);
    }

    [Fact]
    public void RepeatedTouch_IsNotAnotherEvent_UntilRearmed()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "TRIM",
            TriggerDirection = TradingDecisionTriggerDirections.Up,
        };
        var touched = State();
        touched.CurrentState = TradingDecisionMonitorStates.ZoneTouched;

        var repeated = TradingDecisionMonitorPolicy.Evaluate(target, touched, 50.1m, Options());
        var rearmed = TradingDecisionMonitorPolicy.Evaluate(target, touched, 49.6m, Options());

        Assert.False(repeated.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, repeated.CurrentState);
        Assert.True(rearmed.Rearmed);
        Assert.Equal(TradingDecisionMonitorStates.Wait, rearmed.CurrentState);
    }

    [Fact]
    public void RearmedPersonalCondition_CanCrossAgainWithoutNewThreshold()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "TRIM",
            TriggerDirection = TradingDecisionTriggerDirections.Up,
        };
        var touched = State();
        touched.CurrentState = TradingDecisionMonitorStates.ZoneTouched;
        touched.LastObservedPrice = 50.1m;
        var away = TradingDecisionMonitorPolicy.Evaluate(
            target, touched, 49.7m, Options(),
            touched.LastQuoteTimestampUtc!.Value.AddMinutes(5));
        Assert.True(away.Rearmed);
        Assert.Equal(TradingDecisionMonitorStates.Wait, away.CurrentState);
        var waiting = State();
        waiting.PreviousState = away.PreviousState;
        waiting.CurrentState = away.CurrentState;
        waiting.LastObservedPrice = 49.7m;
        waiting.LastQuoteTimestampUtc = touched.LastQuoteTimestampUtc.Value.AddMinutes(5);
        var second = TradingDecisionMonitorPolicy.Evaluate(
            target, waiting, 50.01m, Options(),
            waiting.LastQuoteTimestampUtc.Value.AddMinutes(5));

        Assert.True(second.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, second.CurrentState);
    }

    // Level 50 with the default 0.5% recovery buffer: boundaries are 49.75 (Up) and 50.25 (Down).
    [Theory]
    [InlineData("Up", 49.9, false)]
    [InlineData("Up", 49.76, false)]
    [InlineData("Up", 49.75, true)]
    [InlineData("Down", 50.1, false)]
    [InlineData("Down", 50.24, false)]
    [InlineData("Down", 50.25, true)]
    public void PersonalLevel_RearmsOnlyAfterTheRecoveryBuffer(string direction, double price, bool rearmed)
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            TriggerDirection = direction,
        };
        var touched = State();
        touched.CurrentState = TradingDecisionMonitorStates.ZoneTouched;

        var result = TradingDecisionMonitorPolicy.Evaluate(target, touched, (decimal)price, Options());

        Assert.Equal(rearmed, result.Rearmed);
    }

    [Fact]
    public void ManualInitialTargetObservation_DoesNotGenerateCrossing()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "BUY",
            TriggerDirection = TradingDecisionTriggerDirections.Down,
        };

        var result = TradingDecisionMonitorPolicy.Evaluate(target, null, 49.9m, Options(),
            new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc));

        Assert.False(result.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.ConditionSatisfied, result.CurrentState);
        Assert.Contains("already satisfies", result.Reason);
        Assert.Contains("no crossing", result.Reason);
    }

    [Theory]
    [InlineData("Down", 51, 49)]
    [InlineData("Up", 49, 51)]
    public void ExplicitDirection_RequiresDistinctProviderObservationsFromThisOrThePreviousSession(
        string direction, decimal before, decimal after)
    {
        var target = Target("ManualPlan", "PersonalEntry", "UserEnteredPersonal") with
        {
            TriggerDirection = direction,
        };
        var state = State();
        state.LastObservedPrice = before;
        var previousAt = state.LastQuoteTimestampUtc!.Value;

        Assert.False(TradingDecisionMonitorPolicy.Evaluate(
            target, state, after, Options(), previousAt).ShouldPersistEvent);
        Assert.False(TradingDecisionMonitorPolicy.Evaluate(
            target, state, after, Options(), previousAt.AddDays(6)).ShouldPersistEvent); // two sessions later
        Assert.False(TradingDecisionMonitorPolicy.Evaluate(
            target, state, after, Options(), null).ShouldPersistEvent);
        Assert.True(TradingDecisionMonitorPolicy.Evaluate(
            target, state, after, Options(), previousAt.AddMinutes(5)).ShouldPersistEvent);
    }

    [Theory]
    [InlineData("PersonalEntry", "Up")]
    [InlineData("PersonalTarget", "Down")]
    [InlineData("PersonalInvalidation", "Down")]
    public void ExplicitPersonalLevels_UsePersistedDirection(
        string kind, string direction)
    {
        var target = Target("ManualPlan", kind, "UserEnteredPersonal") with
        {
            TriggerDirection = direction,
        };

        Assert.Equal(direction, TradingDecisionMonitorPolicy.ResolveDirection(target));
    }

    [Fact]
    public void ManualApproachCrossingAndInitialSatisfied_AreDistinct()
    {
        var target = Target("ManualPlan", "PersonalEntry", "UserEnteredPersonal") with
        {
            TriggerDirection = TradingDecisionTriggerDirections.Up,
        };
        var baseline = State();
        baseline.LastObservedPrice = 49m;
        var at = baseline.LastQuoteTimestampUtc!.Value;

        var approaching = TradingDecisionMonitorPolicy.Evaluate(
            target, baseline, 49.5m, Options(), at.AddMinutes(5));
        var initialSatisfied = TradingDecisionMonitorPolicy.Evaluate(
            target, null, 50m, Options(), at.AddMinutes(5));
        baseline.LastObservedPrice = 49.5m;
        var crossed = TradingDecisionMonitorPolicy.Evaluate(
            target, baseline, 50m, Options(), at.AddMinutes(10));

        Assert.Equal(TradingDecisionMonitorStates.Approaching, approaching.CurrentState);
        Assert.False(approaching.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.ConditionSatisfied, initialSatisfied.CurrentState);
        Assert.False(initialSatisfied.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, crossed.CurrentState);
        Assert.True(crossed.ShouldPersistEvent);
    }

    [Fact]
    public void PersonalApproach_ReturnsToWaitWhenPriceMovesAway()
    {
        var target = Target("ManualPlan", "PersonalEntry", "UserEnteredPersonal") with
        {
            TriggerDirection = TradingDecisionTriggerDirections.Up,
        };
        var approaching = State();
        approaching.CurrentState = TradingDecisionMonitorStates.Approaching;
        approaching.LastObservedPrice = 49.5m;

        var result = TradingDecisionMonitorPolicy.Evaluate(
            target, approaching, 49m, Options(),
            approaching.LastQuoteTimestampUtc!.Value.AddMinutes(5));

        Assert.Equal(TradingDecisionMonitorStates.Wait, result.CurrentState);
        Assert.False(result.ShouldPersistEvent);
    }

    [Fact]
    public void InitialSatisfiedStop_IsVisibleWithoutAClaimedCrossing()
    {
        var stop = Target("ManualPlan", "PersonalInvalidation", "UserEnteredPersonal") with
        {
            TriggerDirection = TradingDecisionTriggerDirections.Down,
        };

        var result = TradingDecisionMonitorPolicy.Evaluate(
            stop, null, 49m, Options(),
            new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc));

        Assert.Equal(TradingDecisionMonitorStates.ConditionSatisfied, result.CurrentState);
        Assert.False(result.ShouldPersistEvent);
        Assert.Contains("initial observation", result.Reason);
        Assert.Contains("no crossing", result.Reason);
    }

    [Theory]
    [InlineData("ALAB", 190, "Down")]
    [InlineData("ASTS", 23, "Down")]
    [InlineData("CAT", 542, "Down")]
    [InlineData("CNR.TO", 170, "Down")]
    [InlineData("CP.TO", 137, "Up")]
    public void ConfirmedUatDirection_CrossesFromTheOppositeSide(
        string symbol, decimal price, string direction)
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            Symbol = symbol,
            LowerPrice = price,
            UpperPrice = price,
            AnchorPrice = price,
            TriggerDirection = direction,
        };
        var state = State();
        var step = Math.Max(price * 0.001m, 0.01m);
        state.LastObservedPrice = direction == TradingDecisionTriggerDirections.Down
            ? price + step
            : price - step;
        var observedAt = state.LastQuoteTimestampUtc!.Value.AddMinutes(5);
        var current = direction == TradingDecisionTriggerDirections.Down
            ? price - 0.001m
            : price + 0.001m;

        var result = TradingDecisionMonitorPolicy.Evaluate(
            target, state, current, Options(), observedAt);

        Assert.Equal(TradingDecisionMonitorStates.ZoneTouched, result.CurrentState);
        Assert.True(result.ShouldPersistEvent);
    }

    [Fact]
    public void ApproachBand_ChangesWithAtrButRemainsVersionedPolicy()
    {
        var lowAtr = Target("Technical", "BreakoutReclaim", "VerifiedStructural") with { Atr = 0.10m };
        var highAtr = lowAtr with { Atr = 1.00m };

        var low = TradingDecisionMonitorPolicy.Evaluate(lowAtr, null, 49.6m, Options());
        var high = TradingDecisionMonitorPolicy.Evaluate(highAtr, null, 49.6m, Options());

        Assert.Equal(TradingDecisionMonitorStates.Wait, low.CurrentState);
        Assert.Equal(TradingDecisionMonitorStates.Approaching, high.CurrentState);
    }

    [Fact]
    public void Support_IsNeverPromotedToBuy_AndUsesSupportTestReview()
    {
        var target = Target("Technical", "Support", "VerifiedStructural");

        var result = TradingDecisionMonitorPolicy.Evaluate(target, null, 49.9m, Options());

        Assert.Equal(TradingDecisionMonitorStates.SupportTest, result.CurrentState);
        Assert.Equal(TradingDecisionMonitorEventTypes.TechnicalReview, result.EventType);
        Assert.DoesNotContain("BUY", result.EventType, StringComparison.Ordinal);
    }

    [Fact]
    public void BreakoutTouch_RequiresTheConfiguredConfirmationBuffer()
    {
        var target = Target("Technical", "BreakoutReclaim", "VerifiedStructural") with
        {
            Atr = 1m,
        };

        var merelyTouched = TradingDecisionMonitorPolicy.Evaluate(target, null, 50.05m, Options());
        var initiallyAbove = TradingDecisionMonitorPolicy.Evaluate(target, null, 50.11m, Options());
        var priorBelow = State();
        priorBelow.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        priorBelow.CurrentState = TradingDecisionMonitorStates.Wait;
        priorBelow.LastObservedPrice = 49.90m;
        priorBelow.LastQuoteTimestampUtc = new DateTime(
            2026, 12, 24, 17, 55, 0, DateTimeKind.Utc);
        var confirmedBuffer = TradingDecisionMonitorPolicy.Evaluate(
            target, priorBelow, 50.11m, Options(),
            new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc));

        Assert.False(merelyTouched.ShouldPersistEvent);
        Assert.Equal(TradingDecisionMonitorStates.Wait, initiallyAbove.CurrentState);
        Assert.Equal(TradingDecisionMonitorStates.BreakoutTest, confirmedBuffer.CurrentState);
        Assert.True(confirmedBuffer.ShouldPersistEvent);
    }

    [Fact]
    public void WcnHeldBreakout_FailsOnlyAfterBelowInvalidationBoundary()
    {
        var target = Target("Technical", "BreakoutReclaim", "VerifiedStructural") with
        {
            LowerPrice = 251.8908m,
            UpperPrice = 251.8908m,
            AnchorPrice = 251.8908m,
            Atr = 4.9739m,
        };
        var held = State();
        held.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        held.CurrentState = TradingDecisionMonitorStates.BreakoutHeld;
        held.LastQuoteTimestampUtc = new DateTime(2026, 12, 30, 14, 44, 58, DateTimeKind.Utc);
        var invalidationBoundary =
            target.AnchorPrice - target.Atr!.Value * Options().ConfirmationAtrMultiple;

        var expected = TradingDecisionMonitorPolicy.Evaluate(
            target, held, 251.17m, Options(),
            new DateTime(2026, 12, 30, 18, 35, 0, DateTimeKind.Utc));

        Assert.True(251.17m < invalidationBoundary);
        Assert.Equal(TradingDecisionMonitorStates.SetupFailed, expected.CurrentState);
        Assert.Equal(TradingDecisionMonitorEventTypes.TechnicalInvalidation, expected.EventType);
    }

    private static TradingDecisionMonitorTarget Target(
        string sourceType, string kind, string classification) =>
        new(
            "owner", "PMX.TO", "PMX", "Tsx", "CAD", sourceType,
            $"level:{sourceType}:{kind}", kind, classification, kind,
            50m, 50m, 50m, "ListingComparable", 1m, null,
            new DateOnly(2026, 12, 24), TradingDecisionMonitorPolicy.PolicyVersion,
            "Hold", "HOLD", 1, "BUY", "Manual wording", "Wait", "Notes", true);

    private static TradingDecisionMonitorState State() =>
        new()
        {
            MonitorKey = "key",
            UserId = "owner",
            Symbol = "PMX.TO",
            CompanyName = "PMX",
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = "ManualPlan",
            LevelKey = "level",
            LevelKind = "PersonalTarget",
            Classification = "UserEnteredPersonal",
            Label = "Target",
            LowerPrice = 50m,
            UpperPrice = 50m,
            AnchorPrice = 50m,
            PriceBasis = "Listing",
            TriggerDirection = TradingDecisionTriggerDirections.Up,
            EvidenceSession = new DateOnly(2026, 12, 24),
            PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
            EpisodeKey = "episode",
            EpisodeSequence = 1,
            PreviousState = TradingDecisionMonitorStates.Wait,
            CurrentState = TradingDecisionMonitorStates.Wait,
            LastQuoteTimestampUtc = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc),
            UpdatedAtUtc = DateTime.UtcNow,
        };

    private static TradingDecisionMonitorOptions Options() => new()
    {
        ApproachAtrMultiple = 0.50m,
        ConfirmationAtrMultiple = 0.10m,
        RearmAtrMultiple = 0.25m,
    };
}
