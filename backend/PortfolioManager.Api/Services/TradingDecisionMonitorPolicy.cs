using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public static class TradingDecisionMonitorPolicy
{
    public const string PolicyVersion = "pm009-monitor-v1";

    public static string? ResolveDirection(TradingDecisionMonitorTarget target)
    {
        if (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
            return ResolveManualDirection(target.ManualIntent, target.LevelKind);

        return target.LevelKind switch
        {
            "Support" or "RetestZone" or "Invalidation" => TradingDecisionTriggerDirections.Down,
            "BreakoutReclaim" or "ResistanceTarget" => TradingDecisionTriggerDirections.Up,
            _ => null,
        };
    }

    public static TradingDecisionTransitionResult Evaluate(
        TradingDecisionMonitorTarget target,
        TradingDecisionMonitorState? state,
        decimal currentPrice,
        TradingDecisionMonitorOptions options)
    {
        var direction = ResolveDirection(target);
        if (direction is null)
            return new(state?.CurrentState ?? TradingDecisionMonitorStates.Wait,
                state?.CurrentState ?? TradingDecisionMonitorStates.Wait, null, null,
                "ManualTriggerDirectionUnresolved", false);

        var previous = state?.CurrentState ?? TradingDecisionMonitorStates.Wait;
        var trigger = direction == TradingDecisionTriggerDirections.Up
            ? target.LowerPrice > 0 ? target.LowerPrice : target.AnchorPrice
            : target.UpperPrice > 0 ? target.UpperPrice : target.AnchorPrice;
        var atr = target.Atr is > 0m ? target.Atr.Value : 0m;
        var approach = atr * options.ApproachAtrMultiple;
        var confirm = atr * options.ConfirmationAtrMultiple;
        var rearm = atr * options.RearmAtrMultiple;

        if (IsTriggeredState(previous) && IsRearmed(direction, currentPrice, trigger, rearm))
            return new(previous, TradingDecisionMonitorStates.Wait, null, null,
                "Rearmed after a valid move away from the level.", false, true);

        if (previous == TradingDecisionMonitorStates.BreakoutTest
            && IsBeyond(direction, currentPrice, trigger, confirm))
            return new(previous, TradingDecisionMonitorStates.ConfirmationPending, null, null,
                "Completed-session confirmation remains pending.", false);

        var touched = IsTouched(direction, currentPrice, trigger);
        var crossedWithBuffer = IsBeyond(direction, currentPrice, trigger, confirm);
        var shouldTrigger = touched && (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
            || target.LevelKind is not "BreakoutReclaim"
            || crossedWithBuffer);

        if (shouldTrigger && !IsTriggeredState(previous))
        {
            var (nextState, eventType, severity) = TriggeredState(target);
            var reason = target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? ManualConditionReason(target, state?.LastObservedPrice, currentPrice, trigger, direction)
                : GapReason(direction, state?.LastObservedPrice, currentPrice, trigger);
            return new(previous, nextState, eventType, severity, reason, true);
        }

        var approaching = IsApproaching(direction, currentPrice, trigger, approach);
        if (!IsTriggeredState(previous) && approaching && previous != TradingDecisionMonitorStates.Approaching)
            return new(previous, TradingDecisionMonitorStates.Approaching, null, null,
                "Price entered the configured approach window.", false);

        return new(previous, previous, null, null, "No monitoring transition.", false);
    }

    private static string? ResolveManualDirection(string? intent, string levelKind)
    {
        if (levelKind == "PersonalInvalidation" && intent != TradingDecisionPlanIntents.Watch)
            return TradingDecisionTriggerDirections.Down;

        return (intent, levelKind) switch
        {
            (TradingDecisionPlanIntents.Buy, "PersonalEntry") => TradingDecisionTriggerDirections.Down,
            (TradingDecisionPlanIntents.Add, "PersonalEntry") => TradingDecisionTriggerDirections.Down,
            (TradingDecisionPlanIntents.Sell, "PersonalEntry") => TradingDecisionTriggerDirections.Up,
            (TradingDecisionPlanIntents.Trim, "PersonalEntry") => TradingDecisionTriggerDirections.Up,
            (TradingDecisionPlanIntents.Buy, "PersonalTarget") => TradingDecisionTriggerDirections.Up,
            (TradingDecisionPlanIntents.Add, "PersonalTarget") => TradingDecisionTriggerDirections.Up,
            (TradingDecisionPlanIntents.Sell, "PersonalTarget") => TradingDecisionTriggerDirections.Up,
            (TradingDecisionPlanIntents.Trim, "PersonalTarget") => TradingDecisionTriggerDirections.Up,
            _ => null,
        };
    }

    private static (string State, string EventType, string Severity) TriggeredState(
        TradingDecisionMonitorTarget target)
    {
        if (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
            return (TradingDecisionMonitorStates.ZoneTouched, TradingDecisionMonitorEventTypes.ManualPlanReview,
                TradingDecisionEventSeverities.Review);
        if (target.LevelKind == "Invalidation")
            return (TradingDecisionMonitorStates.Invalidated, TradingDecisionMonitorEventTypes.TechnicalInvalidation,
                TradingDecisionEventSeverities.Review);
        if (target.LevelKind is "BreakoutReclaim" or "ResistanceTarget")
            return (TradingDecisionMonitorStates.BreakoutTest, TradingDecisionMonitorEventTypes.TechnicalReview,
                TradingDecisionEventSeverities.Review);
        return (TradingDecisionMonitorStates.SupportTest, TradingDecisionMonitorEventTypes.TechnicalReview,
            TradingDecisionEventSeverities.Review);
    }

    private static bool IsTriggeredState(string state) =>
        state is TradingDecisionMonitorStates.ZoneTouched
            or TradingDecisionMonitorStates.SupportTest
            or TradingDecisionMonitorStates.BreakoutTest
            or TradingDecisionMonitorStates.ConfirmationPending
            or TradingDecisionMonitorStates.SetupFailed
            or TradingDecisionMonitorStates.Invalidated;

    private static bool IsTouched(string direction, decimal current, decimal threshold) =>
        direction == TradingDecisionTriggerDirections.Up ? current >= threshold : current <= threshold;

    private static bool IsBeyond(string direction, decimal current, decimal threshold, decimal buffer) =>
        direction == TradingDecisionTriggerDirections.Up
            ? current >= threshold + buffer
            : current <= threshold - buffer;

    private static bool IsApproaching(string direction, decimal current, decimal threshold, decimal band) =>
        band <= 0m
            ? false
            : direction == TradingDecisionTriggerDirections.Up
                ? current < threshold && threshold - current <= band
                : current > threshold && current - threshold <= band;

    private static bool IsRearmed(string direction, decimal current, decimal threshold, decimal clearance) =>
        direction == TradingDecisionTriggerDirections.Up
            ? current <= threshold - clearance
            : current >= threshold + clearance;

    private static string GapReason(string direction, decimal? previous, decimal current, decimal threshold)
    {
        if (previous is null)
            return "Initial valid five-minute observation was already at or beyond the level; no prior touch is claimed.";
        var skipped = direction == TradingDecisionTriggerDirections.Up
            ? previous < threshold && current > threshold
            : previous > threshold && current < threshold;
        return skipped
            ? "Five-minute observation crossed the level without an intermediate sample; exact touch time is unavailable."
            : "The validated price entered the monitored level.";
    }

    private static string ManualConditionReason(
        TradingDecisionMonitorTarget target, decimal? previous, decimal current,
        decimal threshold, string direction)
    {
        var level = target.LevelKind == "PersonalTarget"
            ? "Personal target"
            : target.LevelKind == "PersonalInvalidation" ? "Personal invalidation"
                : "Personal entry condition";
        var comparison = direction == TradingDecisionTriggerDirections.Up
            ? "at or above"
            : "at or below";
        if (previous is null)
            return $"{level} was already {comparison} {threshold:0.####} on the first valid observation; "
                + "no prior crossing is claimed.";
        var crossed = direction == TradingDecisionTriggerDirections.Up
            ? previous < threshold && current >= threshold
            : previous > threshold && current <= threshold;
        if (crossed)
            return $"{level} crossed the {threshold:0.####} condition; the exact intervening touch is unavailable.";
        return $"{level} is {comparison} {threshold:0.####} at the validated observation.";
    }
}

public static class TradingDecisionMonitorSourceTypes
{
    public const string Technical = "Technical";
    public const string ManualPlan = "ManualPlan";
}
