using System.Text;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services.Opportunities;

public sealed record TradingTechnicalProjectionInput(
    string Symbol,
    string? AnalysisSymbol,
    bool UsesUnderlying,
    string? AnalysisCurrency,
    decimal? ReferencePrice,
    DateOnly? EvidenceSession,
    DateTime? EvaluatedAtUtc,
    OpportunityRowDto? Opportunity,
    OpportunityDetailDto? Detail,
    RsiScanResult? Scan,
    bool AuthoritativeEntry,
    bool CandidateEntry,
    bool ManualEntry);

public static class TradingTechnicalEvidenceProjector
{
    public const string PolicyVersion = "pm009-technical-levels-v1";

    public static IReadOnlyList<TradingDecisionTechnicalLevelDto> Project(TradingTechnicalProjectionInput input)
    {
        var levels = new List<TradingDecisionTechnicalLevelDto>();
        var row = input.Opportunity;
        var quality = row?.SetupQuality ?? row?.StrategicSetupQuality;
        var setup = row?.Setup;
        var structure = input.Detail is null
            ? input.Scan?.PriceStructure
            : input.Detail.Decisions
                .Select(d => d.Technicals?.PriceStructure)
                .FirstOrDefault(p => p is not null);

        if (structure?.KeyLevelPrice is > 0m)
        {
            var state = structure.KeyLevelState ?? "NONE";
            var role = (structure.KeyLevelRole ?? string.Empty).ToUpperInvariant();
            var kind = state switch
            {
                "BREAKOUT_CONFIRMED" or "SUPPORT_RECLAIM" => "BreakoutReclaim",
                "RESISTANCE_TEST" or "APPROACHING_RESISTANCE" => "ResistanceTarget",
                "SUPPORT_BROKEN" or "BREAKDOWN_CONFIRMED" or "FAILED_BREAKOUT" => "Invalidation",
                "SUPPORT_TEST" or "APPROACHING_SUPPORT" => role == "SUPPORT" && AllowsRetest(input)
                    ? "RetestZone"
                    : "Support",
                _ => role switch
                {
                    "SUPPORT" => "Support",
                    "RESISTANCE" => "ResistanceTarget",
                    _ => null,
                },
            };
            if (kind is not null)
            {
                var lower = structure.KeyLevelLow is > 0m ? structure.KeyLevelLow : structure.KeyLevelPrice;
                var upper = structure.KeyLevelHigh is > 0m ? structure.KeyLevelHigh : structure.KeyLevelPrice;
                var verified = structure.KeyLevelQuality >= 3
                    && input.EvidenceSession is not null
                    && row?.Freshness.IsStale != true;
                levels.Add(Level(
                    input, $"key-level:{state}:{structure.KeyLevelPrice}", kind,
                    kind == "RetestZone" ? "Pullback / retest evidence" : $"{structure.KeyLevelType ?? "Key level"}",
                    lower, upper, structure.KeyLevelPrice,
                    verified ? "VerifiedStructural" : "ProvisionalHypothesis",
                    "Current Decision Level",
                    quality?.PolicyVersion ?? PolicyVersion,
                    structure.Atr,
                    structure.KeyLevelSources ?? [],
                    NextCondition(kind, state)));
            }
        }

        if (quality?.Support is > 0m)
        {
            var verified = quality.SupportSession is not null
                && !quality.ReasonCodes.Contains("ConfirmedSupportUnavailable", StringComparer.Ordinal)
                && row?.Freshness.IsStale != true;
            levels.Add(Level(
                input, $"support:{quality.SupportSession}:{quality.Support}", "Support",
                "Confirmed support", quality.Support, quality.Support, quality.Support,
                verified ? "VerifiedStructural" : "Unavailable",
                "Setup Quality / confirmed structure", quality.PolicyVersion, quality.Atr,
                quality.ReasonCodes, "Wait for the support area to hold, or mark invalidation if it fails."));
        }

        if (quality?.Resistance is > 0m)
        {
            var verified = quality.ResistanceSession is not null
                && !quality.ReasonCodes.Contains("ConfirmedResistanceUnavailable", StringComparer.Ordinal)
                && row?.Freshness.IsStale != true;
            levels.Add(Level(
                input, $"resistance:{quality.ResistanceSession}:{quality.Resistance}", "ResistanceTarget",
                "Confirmed resistance", quality.Resistance, quality.Resistance, quality.Resistance,
                verified ? "VerifiedStructural" : "Unavailable",
                "Setup Quality / confirmed structure", quality.PolicyVersion, quality.Atr,
                quality.ReasonCodes, "Watch for a completed session reclaim or rejection at resistance."));
        }

        if (quality?.ProposedStop is > 0m || setup?.Stop is > 0m)
        {
            var stop = quality?.ProposedStop ?? setup!.Stop;
            var stopVerified = stop is > 0m
                && (quality is null || quality.ReasonCodes.All(r => !r.Contains("Stop", StringComparison.OrdinalIgnoreCase)))
                && row?.Freshness.IsStale != true;
            levels.Add(Level(
                input, $"stop:{stop}", "Invalidation",
                "Proposed technical invalidation", stop, stop, stop,
                stopVerified ? "VerifiedStructural" : "Unavailable",
                quality is null ? "Trade Setup" : "Setup Quality",
                quality?.PolicyVersion ?? setup?.PolicyVersion, quality?.Atr,
                setup?.ReasonCodes ?? quality?.ReasonCodes ?? [],
                "A close through this level invalidates the supporting setup; no broker order is implied."));
        }

        if (quality?.CredibleTarget is > 0m || setup?.Target is > 0m)
        {
            var target = quality?.CredibleTarget ?? setup!.Target;
            var verified = target is > 0m && row?.Freshness.IsStale != true
                && (setup is null || setup.ReasonCodes.Count == 0);
            levels.Add(Level(
                input, $"target:{target}", "ResistanceTarget",
                setup?.TargetSource ?? "Credible target", target, target, target,
                verified ? "VerifiedStructural" : "ProvisionalHypothesis",
                "Trade Setup", setup?.PolicyVersion ?? quality?.PolicyVersion, quality?.Atr,
                setup?.ReasonCodes ?? quality?.ReasonCodes ?? [],
                "Monitor progress toward this target after confirmation; it is not an order instruction."));
        }

        return levels
            .GroupBy(l => l.LevelKey, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(l => l.Kind == "Invalidation" ? 2 : (l.Kind is "Support" or "RetestZone") ? 0 : 1)
            .ThenBy(l => l.Label, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<TradingDecisionTechnicalLevelDto> ProjectManual(
        string symbol, RsiScanResult scan, DateOnly evidenceSession, DateTime evaluatedAtUtc, bool manualEntry)
    {
        var input = new TradingTechnicalProjectionInput(
            symbol, scan.AnalysisTicker, !string.Equals(symbol, scan.AnalysisTicker, StringComparison.OrdinalIgnoreCase),
            scan.AnalysisCurrency, scan.CurrentPrice, evidenceSession, evaluatedAtUtc, null, null, scan,
            false, false, manualEntry);
        return Project(input);
    }

    public static TradingDecisionTechnicalLevelDto? Primary(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels, string appCategory, bool manualEntry)
    {
        if (levels.Count == 0) return null;
        if (appCategory == "Exit" || appCategory == "RiskReview")
            return levels.FirstOrDefault(l => l.Kind is "Invalidation" or "Support")
                ?? levels.First();
        if (appCategory is "Buy" or "EntryAdd" || manualEntry)
            return levels.FirstOrDefault(l => l.Kind is "RetestZone" or "Support")
                ?? levels.FirstOrDefault(l => l.Kind is "BreakoutReclaim")
                ?? levels.First();
        return levels.FirstOrDefault(l => l.Kind is "RetestZone" or "BreakoutReclaim" or "ResistanceTarget")
            ?? levels.First();
    }

    public static string TechnicalNextCondition(IReadOnlyList<TradingDecisionTechnicalLevelDto> levels)
    {
        var primary = levels.FirstOrDefault(l => l.Classification != "Unavailable");
        return primary?.NextCondition ?? "No validated technical watch level is currently available.";
    }

    private static bool AllowsRetest(TradingTechnicalProjectionInput input) =>
        input.AuthoritativeEntry || input.CandidateEntry || input.ManualEntry;

    private static string NextCondition(string kind, string state) => kind switch
    {
        "RetestZone" => "Wait for a supported retest or completed session reclaim; price at the level alone does not create an entry.",
        "BreakoutReclaim" => "Require a completed session reclaim/breakout to hold before treating the condition as confirmed.",
        "Invalidation" => "A completed session break below the level invalidates the supporting setup.",
        "ResistanceTarget" => "Monitor this resistance/target without treating a touch as an automatic exit or entry.",
        _ when state == "SUPPORT_TEST" => "Confirm that support holds in a completed session.",
        _ => "Monitor the level with completed session evidence and preserve the authoritative action.",
    };

    private static TradingDecisionTechnicalLevelDto Level(
        TradingTechnicalProjectionInput input,
        string suffix,
        string kind,
        string label,
        decimal? lower,
        decimal? upper,
        decimal? anchor,
        string classification,
        string source,
        string? policyVersion,
        decimal? atr,
        IReadOnlyList<string> reasons,
        string nextCondition)
    {
        var analysisSymbol = input.AnalysisSymbol ?? input.Opportunity?.AnalysisTicker ?? input.Symbol;
        var price = input.ReferencePrice;
        var comparable = !input.UsesUnderlying && price is > 0m && input.AnalysisCurrency is "CAD" or "USD";
        decimal? distanceAbs = null, distancePct = null, distanceAtr = null;
        var reason = comparable ? null : input.UsesUnderlying
            ? "Distance unavailable — CDR listing and underlying analysis basis differ."
            : "Distance unavailable — quote basis or currency is unverified.";
        if (comparable && anchor is > 0m)
        {
            distanceAbs = anchor.Value - price!.Value;
            distancePct = distanceAbs / price.Value * 100m;
            if (atr is > 0m) distanceAtr = distanceAbs / atr.Value;
        }
        var key = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    $"{input.Symbol}|{analysisSymbol}|{input.EvidenceSession}|{kind}|{suffix}|{policyVersion}"))).ToLowerInvariant();
        return new TradingDecisionTechnicalLevelDto(
            key, kind, classification, label, lower, upper, anchor,
            input.AnalysisCurrency, analysisSymbol, input.UsesUnderlying ? "Analysis" : "ListingComparable",
            distanceAbs, distancePct, distanceAtr, atr, comparable, reason, source, policyVersion,
            input.EvidenceSession, input.EvaluatedAtUtc, qualityFromReasons(reasons), reasons, nextCondition);
    }

    private static decimal? qualityFromReasons(IReadOnlyList<string> reasons) =>
        reasons.Count == 0 ? 1m : null;
}
