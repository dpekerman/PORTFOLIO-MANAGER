using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public static class TradingDecisionLevelSelectionPolicy
{
    public static TradingDecisionTechnicalLevelDto? SelectTrigger(
        string category,
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels,
        bool evidenceStale)
    {
        var comparable = levels.Where(level =>
                level.IsDistanceComparable && level.AnchorPrice is > 0m
                && level.Classification != "Unavailable"
                && level.Classification != "ProvisionalHypothesis"
                && level.Classification != "UserEnteredPersonal"
                && level.Classification != "RiskPlan")
            .ToArray();

        if (category is "Exit" or "RiskReview")
            return comparable.FirstOrDefault(level => level.Kind == "Invalidation")
                   ?? comparable.FirstOrDefault(level => level.Kind == "Support");

        if (category is "Buy" or "Watch")
        {
            if (!evidenceStale)
            {
                var captured = comparable.FirstOrDefault(level =>
                    level.Classification == "CapturedThesis"
                    && level.Kind is "RetestZone" or "Support" or "BreakoutReclaim");
                if (captured is not null) return captured;
            }
            return comparable.FirstOrDefault(level => level.Kind == "RetestZone")
                   ?? comparable.FirstOrDefault(level => level.Kind == "Support")
                   ?? comparable.FirstOrDefault(level => level.Kind == "BreakoutReclaim");
        }

        return comparable.FirstOrDefault(level => level.Kind == "RetestZone")
               ?? comparable.FirstOrDefault(level => level.Kind == "Support")
               ?? comparable.FirstOrDefault(level => level.Kind == "BreakoutReclaim")
               ?? comparable.FirstOrDefault(level => level.Kind == "Invalidation");
    }

    public static TradingDecisionTechnicalLevelDto? SelectMyLevel(
        string category, IReadOnlyList<TradingDecisionTechnicalLevelDto> levels)
    {
        var personalEntry = levels.FirstOrDefault(level =>
            level.AnchorPrice is > 0m
            && level.Kind == "PersonalEntry"
            && level.Classification == "UserEnteredPersonal");
        if (personalEntry is not null) return personalEntry;

        var personalTarget = levels.FirstOrDefault(level =>
            level.AnchorPrice is > 0m
            && level.Kind == "PersonalTarget"
            && level.Classification == "UserEnteredPersonal");
        if (personalTarget is not null) return personalTarget;

        var personalStop = levels.FirstOrDefault(level =>
            level.AnchorPrice is > 0m
            && level.Kind == "PersonalInvalidation"
            && level.Classification == "UserEnteredPersonal");
        if (personalStop is not null) return personalStop;

        return levels.FirstOrDefault(level =>
            level.AnchorPrice is > 0m
            && level.Source == "Risk Plan"
            && level.Kind == "RiskPlanTarget"
            && level.Classification == "RiskPlan");
    }

    public static TradingDecisionTechnicalLevelDto? SelectResistance(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels)
    {
        return levels
            .Where(level =>
                level.IsDistanceComparable
                && level.AnchorPrice is > 0m
                && level.Kind == "ResistanceTarget"
                && level.Classification is "VerifiedStructural" or "CapturedThesis")
            .OrderBy(level => level.DistanceAbs is >= 0m ? 0 : 1)
            .ThenBy(level => Math.Abs(level.DistanceAbs ?? decimal.MaxValue))
            .ThenByDescending(level => level.Source == "Current Decision Level")
            .FirstOrDefault();
    }

    public static string ShortNextCondition(
        string status,
        TradingDecisionTechnicalLevelDto? trigger,
        string category,
        bool usesUnderlying,
        string? quoteCurrency,
        string? appAction = null)
    {
        if (category == "Exit" && status is "APPROACHING" or "TESTING"
                or "CONFIRMATION PENDING" or "SUPPORT HELD" or "BREAKOUT HELD"
                or "CONDITION FAILED")
        {
            var monitoring = status switch
            {
                "APPROACHING" => "watch technical level",
                "TESTING" => "technical level is testing",
                "CONFIRMATION PENDING" => "await hold confirmation",
                "SUPPORT HELD" => "support held",
                "BREAKOUT HELD" => "breakout held",
                "CONDITION FAILED" => "technical condition failed",
                _ => "review technical condition",
            };
            return $"EXIT remains active; {monitoring}";
        }
        var condition = status switch
        {
            "DATA ISSUE" => usesUnderlying && !string.Equals(quoteCurrency, trigger?.Currency, StringComparison.OrdinalIgnoreCase)
                ? "Validate CAD basis"
                : "Await fresh comparable quote",
            "APPROACHING" => "Watch technical level",
            "REVALIDATE" => "Revalidate support",
            "TESTING" => "Confirm hold",
            "CONFIRMATION PENDING" => "Await further valid observations",
            "SUPPORT HELD" => "Support held; review entry",
            "BREAKOUT HELD" => "Breakout held; review setup",
            "PERSONAL LEVEL REACHED" => "My price condition reached; review plan",
            "PERSONAL CONDITION SATISFIED" => "Personal condition already satisfied; no crossing claimed",
            "RE-ARMED" => "Monitoring re-armed; watching the personal condition",
            "CONDITION FAILED" => "Reassess setup",
            "CONFIRMED" => "Review confirmed action",
            "MANUAL" => "Review my plan",
            _ => category == "Buy"
                ? "Review starter"
                : category == "Exit"
                    ? appAction?.Contains("TAKE PROFIT", StringComparison.OrdinalIgnoreCase) == true
                        ? "EXIT remains active"
                        : "Protect position"
                    : trigger?.Kind == "PersonalTarget" ? "Review target" : "Await setup",
        };
        return condition;
    }

    public static string InitialStatus(
        string category,
        bool hasManualPlan,
        bool usesUnderlying,
        string evidenceState,
        TradingDecisionTechnicalLevelDto? trigger,
        bool manualDataIssue = false)
    {
        if (category == "Manual" && !manualDataIssue) return "MANUAL";
        if (manualDataIssue) return "DATA ISSUE";
        if (evidenceState == "Stale") return "REVALIDATE";
        if (trigger is null && (usesUnderlying || evidenceState == "Unavailable"))
            return "DATA ISSUE";
        return "WAIT";
    }

    public static string StatusFromState(
        TradingDecisionRowDto row,
        TradingDecisionMonitorState? state,
        bool hasConfirmedEodEvent,
        bool currentQuoteAvailable = true)
    {
        if (hasConfirmedEodEvent) return "CONFIRMED";
        var manualDataIssue = row.Category == "Manual" && HasManualDataIssue(row);
        if (manualDataIssue) return "DATA ISSUE";
        if (!currentQuoteAvailable
            && state is not null
            && state.CurrentState is not TradingDecisionMonitorStates.Wait)
            return "DATA ISSUE";
        if (state is not null)
            return state.CurrentState switch
            {
                TradingDecisionMonitorStates.Approaching => "APPROACHING",
                TradingDecisionMonitorStates.SupportTest or
                    TradingDecisionMonitorStates.BreakoutTest => "TESTING",
                TradingDecisionMonitorStates.ZoneTouched when
                    state.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan =>
                        "PERSONAL LEVEL REACHED",
                TradingDecisionMonitorStates.ConditionSatisfied when
                    state.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan =>
                        "PERSONAL CONDITION SATISFIED",
                TradingDecisionMonitorStates.Wait when
                    state.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                    && IsTriggeredPersonalState(state.PreviousState) =>
                        "RE-ARMED",
                TradingDecisionMonitorStates.ConfirmationPending => "CONFIRMATION PENDING",
                TradingDecisionMonitorStates.SupportHeld => "SUPPORT HELD",
                TradingDecisionMonitorStates.BreakoutHeld => "BREAKOUT HELD",
                TradingDecisionMonitorStates.Invalidated or
                    TradingDecisionMonitorStates.SetupFailed => "CONDITION FAILED",
                _ => row.Category == "Manual" ? "MANUAL" : "WAIT",
            };

        if (row.Category == "Manual") return "MANUAL";
        if (row.TechnicalEvidenceState == "Stale") return "REVALIDATE";
        if (row.PrimaryTechnicalLevel is null
            && (row.UsesUnderlying || row.TechnicalEvidenceState is "Unavailable"))
            return "DATA ISSUE";
        return "WAIT";
    }

    private static bool IsTriggeredPersonalState(string state) =>
        state is TradingDecisionMonitorStates.ZoneTouched
            or TradingDecisionMonitorStates.ConditionSatisfied;

    internal static bool HasManualDataIssue(TradingDecisionRowDto row) =>
        row.Details.ExecutionGaps?.Any(reason =>
            reason.Contains("Identity", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("currency", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("quote", StringComparison.OrdinalIgnoreCase)) == true;
}
