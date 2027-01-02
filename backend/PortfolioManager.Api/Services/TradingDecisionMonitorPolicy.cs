using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public static class TradingDecisionMonitorPolicy
{
    public const string PolicyVersion = "pm009-monitor-v2";
    public const string PersonalPolicyVersion = "pm009-personal-v3";
    public const string MonitoringResumedPrefix = "Detected after monitoring resumed:";
    public const int RequiredConfirmationObservations = 3;
    public const int RequiredConfirmationElapsedMinutes = 10;
    public static readonly TimeSpan ExpectedObservationInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaximumObservationGap = TimeSpan.FromMinutes(10);

    public static string? ResolveDirection(TradingDecisionMonitorTarget target)
    {
        if (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
            return target.TriggerDirection is TradingDecisionTriggerDirections.Up or TradingDecisionTriggerDirections.Down
                ? target.TriggerDirection
                : null;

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
        TradingDecisionMonitorOptions options,
        DateTime? providerTimestampUtc = null)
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

        var technicalConfirmation = IsTechnicalConfirmationEligible(target);
        var providerAt = providerTimestampUtc;
        if ((technicalConfirmation || target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
            && state?.LastQuoteTimestampUtc is { } lastQuote
            && providerAt is { } currentQuote
            && currentQuote <= lastQuote)
        {
            return new(previous, previous, null, null,
                "Repeated or non-advancing provider timestamp cannot advance confirmation.",
                false);
        }

        if (technicalConfirmation
            && IsTriggeredState(previous)
            && previous is not TradingDecisionMonitorStates.SetupFailed
                and not TradingDecisionMonitorStates.Invalidated
            && IsInvalidationBreach(direction, currentPrice, trigger, confirm))
        {
            return new(previous, TradingDecisionMonitorStates.SetupFailed,
                TradingDecisionMonitorEventTypes.TechnicalInvalidation,
                TradingDecisionEventSeverities.Review,
                "A valid observation breached the existing technical invalidation boundary.",
                true, ResetConfirmation: true);
        }

        if (IsTriggeredState(previous)
            && (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? IsOutsidePersonalCondition(direction, currentPrice, trigger, options.PersonalRearmBufferPercent)
                : IsRearmed(direction, currentPrice, trigger, rearm)))
            return new(previous, TradingDecisionMonitorStates.Wait, null, null,
                "Rearmed after a valid move away from the level.", false, true,
                ResetConfirmation: true);

        if (technicalConfirmation && IsConfirmationActive(previous))
        {
            var gapInterrupted = state?.LastQuoteTimestampUtc is { } last
                && providerAt is { } current
                && current - last >= MaximumObservationGap;
            var qualifying = IsHolding(
                direction, currentPrice, trigger, confirm);
            var count = gapInterrupted ? 0 : ConfirmationObservationCount(state, previous);

            if (!qualifying)
                return new(previous,
                    TestingState(direction), null, null,
                    "The observation did not qualify for the sustained sequence; confirmation progress restarted.",
                    false, ResetConfirmation: true);

            var first = gapInterrupted ? null : state?.FirstTouchedAtUtc;
            var nextCount = Math.Min(RequiredConfirmationObservations, count + 1);
            var elapsed = first is not null && providerAt is not null
                ? providerAt.Value - first.Value
                : TimeSpan.Zero;

            if (nextCount >= RequiredConfirmationObservations
                && elapsed >= TimeSpan.FromMinutes(RequiredConfirmationElapsedMinutes))
            {
                var held = direction == TradingDecisionTriggerDirections.Down
                    ? TradingDecisionMonitorStates.SupportHeld
                    : TradingDecisionMonitorStates.BreakoutHeld;
                var description = direction == TradingDecisionTriggerDirections.Down
                    ? "Support held across three distinct valid observations over at least ten minutes."
                    : "Breakout remained beyond the existing confirmation boundary across three distinct valid observations over at least ten minutes.";
                return new(previous, held, TradingDecisionMonitorEventTypes.TechnicalConfirmation,
                    TradingDecisionEventSeverities.Review, description, true,
                    IsQualifyingObservation: true, ResetConfirmation: gapInterrupted);
            }

            if (nextCount >= 2)
                return new(previous, TradingDecisionMonitorStates.ConfirmationPending, null, null,
                    "Two qualifying observations were recorded; further valid evidence is required.",
                    false, IsQualifyingObservation: true, ResetConfirmation: gapInterrupted);

            return new(previous, TestingState(direction), null, null,
                gapInterrupted
                    ? "An observation gap interrupted confirmation; a new qualifying sequence started."
                    : "The first qualifying observation was recorded.",
                false, IsQualifyingObservation: true, ResetConfirmation: gapInterrupted);
        }

        if (previous is TradingDecisionMonitorStates.SupportHeld
            or TradingDecisionMonitorStates.BreakoutHeld)
            return new(previous, previous, null, null,
                "The technical condition remains held unless the existing invalidation boundary is breached.",
                false);

        var touched = IsTouched(direction, currentPrice, trigger);
        var crossedWithBuffer = IsBeyond(direction, currentPrice, trigger, confirm);
        var requiresObservedBreakout = technicalConfirmation
            && direction == TradingDecisionTriggerDirections.Up;
        var requiresObservedPersonalCrossing = target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan;
        // A personal crossing may be proven by an earlier observation of this session (recovery after a monitoring
        // interruption) or of the previous one (gap). Older evidence is never used.
        var acrossSessions = requiresObservedPersonalCrossing
            && state?.LastQuoteTimestampUtc is { } priorQuote
            && providerAt is { } thisQuote
            && IsPreviousSession(priorQuote, thisQuote, target.Symbol);
        var sameSession = state?.LastQuoteTimestampUtc is { } sessionQuote
            && providerAt is { } sessionNow
            && TradingCalendar.TorontoDate(sessionQuote) == TradingCalendar.TorontoDate(sessionNow);
        if (requiresObservedPersonalCrossing && touched && !IsTriggeredState(previous))
        {
            if (state?.LastObservedPrice is null || state.LastQuoteTimestampUtc is null)
                return new(previous, TradingDecisionMonitorStates.ConditionSatisfied, null, null,
                    "The initial observation already satisfies the condition; no crossing was observed.",
                    false);
            // Never leave a met condition shown as waiting when no crossing can be proven for it.
            if (IsTouched(direction, state.LastObservedPrice.Value, trigger))
                return new(previous, TradingDecisionMonitorStates.ConditionSatisfied, null, null,
                    "The condition is already satisfied; no crossing was observed.",
                    false);
        }

        var shouldTrigger = touched
            && (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                || target.LevelKind is not "BreakoutReclaim"
                || crossedWithBuffer)
            && (!requiresObservedBreakout
                || (state?.LastObservedPrice is { } observedBefore
                    && observedBefore < trigger + confirm))
            && (!requiresObservedPersonalCrossing
                || (state?.LastObservedPrice is { } previousPrice
                    && state.LastQuoteTimestampUtc is { } previousAt
                    && providerAt is { } observedAt
                    && observedAt > previousAt
                    && (sameSession || acrossSessions)
                    && (direction == TradingDecisionTriggerDirections.Up
                        ? previousPrice < trigger
                        : previousPrice > trigger)));

        if (shouldTrigger && !IsTriggeredState(previous))
        {
            var (nextState, eventType, severity) = TriggeredState(target);
            DateTime? resumedAfter = requiresObservedPersonalCrossing && sameSession
                && providerAt - state!.LastQuoteTimestampUtc > MaximumObservationGap
                    ? state.LastQuoteTimestampUtc
                    : null;
            var reason = target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? ManualConditionReason(target, state?.LastObservedPrice, currentPrice, trigger, direction,
                    acrossSessions, resumedAfter)
                : GapReason(direction, state?.LastObservedPrice, currentPrice, trigger);
            return new(previous, nextState, eventType, severity, reason, true,
                IsQualifyingObservation: technicalConfirmation
                    && IsHolding(direction, currentPrice, trigger, confirm)
                    && (direction == TradingDecisionTriggerDirections.Down
                        || state?.LastObservedPrice is not null));
        }

        if (requiresObservedPersonalCrossing
            && !IsTriggeredState(previous)
            && state?.LastObservedPrice is { } priorPersonalPrice
            && IsMovingToward(direction, priorPersonalPrice, currentPrice, trigger))
            return new(previous, TradingDecisionMonitorStates.Approaching, null, null,
                    "Price moved toward the confirmed personal condition without reaching it.",
                    false);

        if (requiresObservedPersonalCrossing
            && previous == TradingDecisionMonitorStates.Approaching
            && !touched)
            return new(previous, TradingDecisionMonitorStates.Wait, null, null,
                    "Price moved away from the personal condition approach.",
                    false);

        var approaching = IsApproaching(direction, currentPrice, trigger, approach);
        if (!IsTriggeredState(previous) && approaching && previous != TradingDecisionMonitorStates.Approaching)
            return new(previous, TradingDecisionMonitorStates.Approaching, null, null,
                "Price entered the configured approach window.", false);

        return new(previous, previous, null, null, "No monitoring transition.", false);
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
            or TradingDecisionMonitorStates.ConditionSatisfied
            or TradingDecisionMonitorStates.SupportTest
            or TradingDecisionMonitorStates.BreakoutTest
            or TradingDecisionMonitorStates.ConfirmationPending
            or TradingDecisionMonitorStates.SupportHeld
            or TradingDecisionMonitorStates.BreakoutHeld
            or TradingDecisionMonitorStates.SetupFailed
            or TradingDecisionMonitorStates.Invalidated;

    private static bool IsConfirmationActive(string state) =>
        state is TradingDecisionMonitorStates.SupportTest
            or TradingDecisionMonitorStates.BreakoutTest
            or TradingDecisionMonitorStates.ConfirmationPending;

    public static bool IsTechnicalConfirmationEligible(TradingDecisionMonitorTarget target) =>
        target.SourceType == TradingDecisionMonitorSourceTypes.Technical
        && target.LevelKind is "Support" or "RetestZone" or "BreakoutReclaim" or "ResistanceTarget";

    private static int ConfirmationObservationCount(
        TradingDecisionMonitorState? state, string previousState)
    {
        if (state?.FirstTouchedAtUtc is null) return 0;
        return previousState == TradingDecisionMonitorStates.ConfirmationPending
            ? state.FirstCrossedAtUtc is null
                ? 1
                : state.LastQuoteTimestampUtc > state.FirstCrossedAtUtc ? 3 : 2
            : 1;
    }

    private static string TestingState(string direction) =>
        direction == TradingDecisionTriggerDirections.Down
            ? TradingDecisionMonitorStates.SupportTest
            : TradingDecisionMonitorStates.BreakoutTest;

    private static bool IsHolding(
        string direction, decimal current, decimal threshold, decimal confirmationBuffer) =>
        direction == TradingDecisionTriggerDirections.Up
            ? current >= threshold + confirmationBuffer
            : current >= threshold;

    private static bool IsInvalidationBreach(
        string direction, decimal current, decimal threshold, decimal confirmationBuffer) =>
        direction == TradingDecisionTriggerDirections.Up
            ? current <= threshold - confirmationBuffer
            : current <= threshold - confirmationBuffer;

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

    // A personal level re-arms only after a real recovery, so a price flapping around it raises one event.
    private static bool IsOutsidePersonalCondition(
        string direction, decimal current, decimal threshold, decimal recoveryPercent) =>
        direction == TradingDecisionTriggerDirections.Up
            ? current < threshold && current <= threshold * (1m - recoveryPercent / 100m)
            : current > threshold && current >= threshold * (1m + recoveryPercent / 100m);

    /// <summary>True when the earlier observation belongs to the listing's trading session just before the later one.</summary>
    public static bool IsPreviousSession(DateTime earlierUtc, DateTime laterUtc, string symbol) =>
        TradingCalendar.TorontoDate(earlierUtc) == TradingCalendar.PreviousTradingDay(
            TradingCalendar.TorontoDate(laterUtc), TradingCalendar.ExchangeFor(symbol));

    private static bool IsMovingToward(
        string direction, decimal previous, decimal current, decimal threshold) =>
        direction == TradingDecisionTriggerDirections.Up
            ? previous < threshold && current < threshold && current > previous
            : previous > threshold && current > threshold && current < previous;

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
        decimal threshold, string direction, bool acrossSessions, DateTime? resumedAfter)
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
        if (crossed && resumedAfter is { } lastSeen)
            return $"{MonitoringResumedPrefix} {level} {threshold:0.####} condition is now met. The last observation before the interruption was at {lastSeen:HH:mm} UTC; the time and price of the crossing are unknown.";
        if (crossed)
            return acrossSessions
                ? $"{level} crossed the {threshold:0.####} condition between trading sessions; the price and time of the crossing are unavailable."
                : $"{level} crossed the {threshold:0.####} condition; the exact intervening touch is unavailable.";
        return $"{level} is {comparison} {threshold:0.####} at the validated observation.";
    }
}

public static class TradingDecisionMonitorSourceTypes
{
    public const string Technical = "Technical";
    public const string ManualPlan = "ManualPlan";
}
