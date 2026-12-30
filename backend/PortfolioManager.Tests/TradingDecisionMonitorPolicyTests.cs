using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionMonitorPolicyTests
{
    [Theory]
    [InlineData("BUY", "PersonalEntry", "Down")]
    [InlineData("ADD", "PersonalEntry", "Down")]
    [InlineData("BUY", "PersonalTarget", "Up")]
    [InlineData("ADD", "PersonalTarget", "Up")]
    [InlineData("TRIM", "PersonalEntry", "Up")]
    [InlineData("SELL", "PersonalTarget", "Up")]
    [InlineData("PROTECT", "PersonalInvalidation", "Down")]
    public void ManualDirection_UsesOnlyApprovedIntentAndLevelRules(
        string intent, string kind, string expected)
    {
        var target = Target("ManualPlan", kind, "UserEnteredPersonal") with { ManualIntent = intent };

        Assert.Equal(expected, TradingDecisionMonitorPolicy.ResolveDirection(target));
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
    public void ManualTarget_FirstValidGapThrough_ProducesReviewWithoutClaimingTouch()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "BUY",
        };
        var state = State();
        state.LastObservedPrice = 49m;

        var result = TradingDecisionMonitorPolicy.Evaluate(target, state, 50.8m, Options());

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
    public void ManualInitialTargetObservation_DoesNotClaimTargetWasAchievedByCrossing()
    {
        var target = Target("ManualPlan", "PersonalTarget", "UserEnteredPersonal") with
        {
            ManualIntent = "BUY",
        };

        var result = TradingDecisionMonitorPolicy.Evaluate(target, null, 50.1m, Options());

        Assert.True(result.ShouldPersistEvent);
        Assert.Contains("already at or above", result.Reason);
        Assert.Contains("no prior crossing", result.Reason);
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
