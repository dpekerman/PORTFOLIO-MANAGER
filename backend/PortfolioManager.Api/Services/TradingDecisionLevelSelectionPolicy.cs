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
                && level.Classification != "ProvisionalHypothesis")
            .ToArray();

        if (category == "Manual")
            return comparable.FirstOrDefault(level =>
                       level.Kind is "PersonalTarget" or "PersonalEntry" or "PersonalInvalidation")
                   ?? comparable.FirstOrDefault();

        if (category is "Exit" or "RiskReview")
            return comparable.FirstOrDefault(level => level.Kind == "PersonalInvalidation")
                   ?? comparable.FirstOrDefault(level => level.Kind == "Invalidation")
                   ?? comparable.FirstOrDefault(level => level.Kind == "Support");

        if (category is "Buy" or "Watch")
        {
            if (!evidenceStale)
            {
                var captured = comparable.FirstOrDefault(level =>
                    level.Classification == "CapturedThesis");
                if (captured is not null) return captured;
            }
            return comparable.FirstOrDefault(level => level.Kind == "RetestZone")
                   ?? comparable.FirstOrDefault(level => level.Kind == "Support")
                   ?? comparable.FirstOrDefault(level => level.Kind == "BreakoutReclaim")
                   ?? comparable.FirstOrDefault(level => level.Kind == "PersonalEntry");
        }

        return comparable.FirstOrDefault();
    }

    public static TradingDecisionTechnicalLevelDto? SelectTarget(
        string category, IReadOnlyList<TradingDecisionTechnicalLevelDto> levels)
    {
        var riskTarget = levels.FirstOrDefault(level =>
            level.Source == "Risk Plan" && level.Kind == "RiskPlanTarget");
        if (riskTarget is not null) return riskTarget;

        if (category == "Manual")
        {
            var personal = levels.FirstOrDefault(level =>
                level.IsDistanceComparable
                && level.Kind == "PersonalTarget"
                && level.Classification == "UserEnteredPersonal");
            if (personal is not null) return personal;
        }

        return levels.FirstOrDefault(level =>
            level.IsDistanceComparable
            && level.Source == "Trade Setup"
            && level.Classification == "VerifiedStructural"
            && level.AnchorPrice is > 0m);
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
        var condition = status switch
        {
            "DATA ISSUE" => usesUnderlying && !string.Equals(quoteCurrency, trigger?.Currency, StringComparison.OrdinalIgnoreCase)
                ? "Validate CAD basis"
                : "Validate evidence",
            "REVALIDATE" => "Revalidate support",
            "TESTING" => "Confirm hold",
            "PENDING" => "Await confirmation",
            "FAILED" => "Review invalidation",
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
        bool hasConfirmedEodEvent)
    {
        if (hasConfirmedEodEvent) return "CONFIRMED";
        var manualDataIssue = row.Category == "Manual" && HasManualDataIssue(row);
        if (manualDataIssue) return "DATA ISSUE";
        if (state is not null)
            return state.CurrentState switch
            {
                TradingDecisionMonitorStates.ZoneTouched or
                    TradingDecisionMonitorStates.SupportTest or
                    TradingDecisionMonitorStates.BreakoutTest => "TESTING",
                TradingDecisionMonitorStates.ConfirmationPending => "PENDING",
                TradingDecisionMonitorStates.Invalidated or
                    TradingDecisionMonitorStates.SetupFailed => "FAILED",
                _ => row.Category == "Manual" ? "MANUAL" : "WAIT",
            };

        if (row.Category == "Manual") return "MANUAL";
        if (row.TechnicalEvidenceState == "Stale") return "REVALIDATE";
        if (row.PrimaryTechnicalLevel is null
            && (row.UsesUnderlying || row.TechnicalEvidenceState is "Unavailable"))
            return "DATA ISSUE";
        return "WAIT";
    }

    internal static bool HasManualDataIssue(TradingDecisionRowDto row) =>
        row.Details.ExecutionGaps?.Any(reason =>
            reason.Contains("Identity", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("currency", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("quote", StringComparison.OrdinalIgnoreCase)) == true;
}
