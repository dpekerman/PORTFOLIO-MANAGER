using System.Globalization;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.FinalAction;

public static class TechnicalStatuses
{
    public const string DataUnavailable = "DataUnavailable";
    public const string BearishTrendDamage = "BearishTrendDamage";
    public const string ExtendedPullback = "ExtendedPullback";
    public const string BullishConfirmation = "BullishConfirmation";
    public const string ReversalDeveloping = "ReversalDeveloping";
    public const string NeutralConsolidating = "NeutralConsolidating";

    public static string Label(string status) => status switch
    {
        DataUnavailable => "Data Unavailable",
        BearishTrendDamage => "Bearish / Trend Damage",
        ExtendedPullback => "Extended / Pullback",
        BullishConfirmation => "Bullish Confirmation",
        ReversalDeveloping => "Reversal Developing",
        _ => "Neutral / Consolidating",
    };
}

/// <summary>Role-neutral technical read of one symbol (#27). Never a trade recommendation.</summary>
public sealed record TechnicalStatusDto(
    string Status,
    string Label,
    /// <summary>1 (Data Unavailable) … 6 (Neutral): the precedence rank that decided the status.</summary>
    int Priority,
    string Reason,
    IReadOnlyList<string> Indicators,
    /// <summary>Completed EOD session the technical evidence belongs to.</summary>
    DateOnly? DataSession,
    /// <summary>Fresh | Stale | Missing | Invalid | Failed.</summary>
    string Freshness,
    IReadOnlyList<string> Conflicts);

/// <summary>
/// Maps existing technical evidence to one of six statuses. It reads the same predicates the watchlist entry rule uses
/// (hard-negative structure, confirmed structure, Fibonacci Trend Damage, chase risk, overextension, reversal triggers)
/// and takes no role, ownership, account or allocation input, so identical evidence always yields the identical status.
/// </summary>
public static class TechnicalStatusClassifier
{
    public static TechnicalStatusDto Classify(RsiScanResult? scan, EvidenceAssessment assessment)
    {
        var freshness = assessment.Health.ToString();
        var session = assessment.DataAsOf;
        var missing = scan is null ? null : FinalActionStatusResolver.MissingRequired(scan, "Entry");
        if (scan is null || assessment.Health != EvidenceHealth.Fresh || missing is not null)
        {
            var why = assessment.Health != EvidenceHealth.Fresh
                ? $"Technical evidence is {freshness.ToLowerInvariant()}"
                : $"Required indicator {missing} is unavailable";
            return Build(TechnicalStatuses.DataUnavailable, 1, $"{why}; no technical read is made.", [], session, freshness, []);
        }

        var input = FinalActionService.ToInput(scan);
        var read = FinalActionEngine.TranslateForRsiScanner(input);
        var ts = read.TrendSetup;
        var ms = read.MomentumShift;
        var ps = input.PriceStructure;
        var level = ps?.KeyLevelState ?? "NONE";
        var pattern = ps?.PrimaryPatternState ?? "NONE";
        var patternType = ps?.PrimaryPatternType ?? "NONE";

        var hardNegative = FinalActionEngine.IsHardNegative(ps);
        var trendDamage = input.FibZone == "Trend Damage";
        var bearishMaStack = FinalActionEngine.DeriveMaStructure(input) == "200 > 50 > P";
        var fallingKnife = ts == "Waterfall / Falling Knife";
        var extended = input.ChaseRisk || ts is "Constructive Extended" or "Overbought-Weak" or "Overbought-Resetting"
            || ms == "Warning — Overbought Run";
        // A key-level event is confirmed on its own; a bare BREAKOUT pattern also needs a close above its verified trigger.
        var levelConfirmed = level is "BREAKOUT_CONFIRMED" or "SUPPORT_RECLAIM" or "BOUNCE_CONFIRMED";
        var patternConfirmed = pattern == "BREAKOUT" && scan.PriceStructure?.BreakoutTriggerPrice is { } trigger
            && trigger > 0m && scan.CurrentPrice > trigger;
        var confirmed = levelConfirmed || patternConfirmed;
        var unconfirmedBreakout = pattern == "BREAKOUT" && !confirmed;
        var supportTest = ps?.KeyLevelRole == "SUPPORT" && level is "SUPPORT_TEST" or "APPROACHING_SUPPORT";
        var compression = patternType.Contains("FALLING_WEDGE", StringComparison.Ordinal)
            && pattern is "DEVELOPING" or "TIGHTENING" or "NEAR_APEX";
        var reversal = ts is "Oversold Reversal Watch" or "Early Reversal"
            || ms is "Bullish Shift" or "Active Buy Trigger" or "Consolidation / Dip-Buy"
            || supportTest || compression;

        var indicators = new List<string>
        {
            $"RSI {input.Rsi.ToString("0.0", CultureInfo.InvariantCulture)}",
            $"Trend: {ts}",
            $"Momentum: {ms}",
            $"Structure: {(level != "NONE" ? level : $"{patternType}_{pattern}")}",
        };
        if (!string.IsNullOrEmpty(input.FibZone)) indicators.Add($"Fib zone: {input.FibZone}");

        var conflicts = new List<string>();
        if (ms == "Active Buy Trigger" && (hardNegative || trendDamage || fallingKnife))
            conflicts.Add("Active Buy Trigger is overridden by structural damage.");
        if (input.Rsi <= 35 && (hardNegative || trendDamage || fallingKnife))
            conflicts.Add("Oversold RSI does not offset structural damage.");
        if (extended && confirmed)
            conflicts.Add("Confirmed structure, but price is extended.");
        if (reversal && extended)
            conflicts.Add("Reversal signal present while price is extended.");

        if (unconfirmedBreakout)
            conflicts.Add("Breakout pattern detected, but no close above its verified trigger.");

        if (hardNegative || trendDamage || fallingKnife || bearishMaStack)
        {
            var reason = fallingKnife ? "Waterfall / Falling Knife: selling is still active."
                : trendDamage ? "Fibonacci Trend Damage: price is below the damage level."
                : hardNegative ? $"Structural breakdown ({(level != "NONE" ? level : $"{patternType}_{pattern}")}) is active."
                : "Bearish moving-average stack (200 > 50 > Price): price is below both long-term averages.";
            return Build(TechnicalStatuses.BearishTrendDamage, 2, reason, indicators, session, freshness, conflicts);
        }
        if (extended)
            return Build(TechnicalStatuses.ExtendedPullback, 3,
                input.ChaseRisk ? "Chase risk: price is extended above its recent range." : "Overextended; wait for a pullback.",
                indicators, session, freshness, conflicts);
        if (confirmed)
            return Build(TechnicalStatuses.BullishConfirmation, 4,
                level is "BREAKOUT_CONFIRMED" or "SUPPORT_RECLAIM" or "BOUNCE_CONFIRMED"
                    ? $"Confirmed {level.Replace('_', ' ').ToLowerInvariant()} with no active breakdown."
                    : "Confirmed breakout pattern with no active breakdown.",
                indicators, session, freshness, conflicts);
        if (reversal)
            return Build(TechnicalStatuses.ReversalDeveloping, 5,
                supportTest ? "Constructive support test; reversal is not yet confirmed."
                    : "Momentum is improving from weakness; breakout not confirmed.",
                indicators, session, freshness, conflicts);
        return Build(TechnicalStatuses.NeutralConsolidating, 6, "Reliable indicators show no stronger technical condition.",
            indicators, session, freshness, conflicts);
    }

    private static TechnicalStatusDto Build(
        string status, int priority, string reason, List<string> indicators, DateOnly? session, string freshness, List<string> conflicts) =>
        new(status, TechnicalStatuses.Label(status), priority, reason, indicators, session, freshness, conflicts);
}
