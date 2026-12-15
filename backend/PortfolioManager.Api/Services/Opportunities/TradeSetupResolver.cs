using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.Opportunities;

/// <summary>
/// Market-derived "Calculated candidate" long setup (docs/pm-029-trading-opportunities.md §5). Uses only the scanner's completed
/// session in the analysis security's price basis — never ownership, saved risk plans or a fabricated fallback level (U2).
/// The result is analysis only: it never says Buy/Enter; FINAL ACTION remains the only action.
/// </summary>
public static class TradeSetupResolver
{
    public static TradeSetupResult Resolve(RsiScanResult? scan, DateOnly expectedSession, StructuralStopEvidence? structural = null)
    {
        if (scan is null) return Unavailable(null, OpportunityReasons.NoScan);
        var currency = string.IsNullOrWhiteSpace(scan.AnalysisCurrency) ? null : scan.AnalysisCurrency;
        if (scan.TradingDate != expectedSession) return Unavailable(currency, OpportunityReasons.StaleScan);

        var entry = scan.CurrentPrice;
        if (entry <= 0m) return Unavailable(currency, OpportunityReasons.NoEntryPrice);

        // Policy pm029-swing-structural-stop-v1 is active only when structural evidence is supplied; without it this is the original behaviour.
        var provenance = structural is null ? default : new StopProvenance(SwingStopSources.StagedRsi, null, SwingStopSources.PolicyVersion);
        var stop = scan.DynamicStopLoss;
        if (stop <= 0m)
        {
            // Only a missing RSI stop may fall back; an existing stop that is later rejected is never replaced.
            if (structural is null)
                return UnavailableWithReasons(currency, entry, OpportunityReasons.NoValidStop, OpportunityReasons.DynamicStopMissing);
            var usable = structural.SupportLevel is > 0m && structural.SupportSession is { } session && session <= expectedSession
                && currency is not null && string.Equals(structural.Currency, currency, StringComparison.OrdinalIgnoreCase);
            if (!usable)
                return Rejected(currency, entry, provenance with { Source = null },
                    OpportunityReasons.NoValidStop, OpportunityReasons.DynamicStopMissing, OpportunityReasons.StructuralStopUnavailable);
            stop = structural.SupportLevel!.Value;
            provenance = provenance with { Source = SwingStopSources.StructuralSwingLow, Level = stop };
        }
        if (stop >= entry)
            return Rejected(currency, entry, provenance, OpportunityReasons.NoValidStop, OpportunityReasons.StopAtOrAboveEntry);

        var atr = scan.DailyAtr;
        var risk = entry - stop;
        var riskPct = risk / entry * 100m;
        if (atr <= 0m) return Rejected(currency, entry, provenance, OpportunityReasons.StopOutsideVolatilityBand);
        var stopAtr = risk / atr;
        if (stopAtr < OpportunityScoringConfig.MinStopAtr || stopAtr > OpportunityScoringConfig.MaxStopAtr || riskPct > OpportunityScoringConfig.MaxRiskPct)
            return Rejected(currency, entry, provenance, OpportunityReasons.StopOutsideVolatilityBand);

        var floor = entry + OpportunityScoringConfig.MinTargetAtr * atr;
        var candidates = new List<(decimal Level, string Source)>();
        if (!string.Equals(scan.ChannelDirection, "NONE", StringComparison.OrdinalIgnoreCase) && scan.UpperRailToday > 0m)
            candidates.Add((scan.UpperRailToday, "Upper channel rail"));
        if (scan.NearestOpenGapAbove is > 0m and var gap) candidates.Add((gap, "Open gap above"));
        if (scan.Week52High > 0m) candidates.Add((scan.Week52High, "52-week high"));
        var eligible = candidates.Where(c => c.Level > floor).OrderBy(c => c.Level).ThenBy(c => c.Source, StringComparer.Ordinal).ToList();
        if (eligible.Count == 0) return Rejected(currency, entry, provenance, OpportunityReasons.NoStructuralTarget);

        var (target, source) = eligible[0];
        var rr = (target - entry) / risk;
        var kind = rr >= OpportunityScoringConfig.ActionableRewardRisk ? SetupKind.ValidCandidate : SetupKind.NotActionable;
        return new TradeSetupResult(kind, entry, stop, target, source, rr, riskPct, (target - entry) / entry * 100m, stopAtr, currency, [],
            provenance.Source, provenance.Level, provenance.PolicyVersion);
    }

    private readonly record struct StopProvenance(string? Source, decimal? Level, string? PolicyVersion);

    /// <summary>Unavailable result keeping the legacy shape (null stop); the stop source, evaluated structural level and policy are added only under the structural policy.</summary>
    private static TradeSetupResult Rejected(string? currency, decimal entry, StopProvenance provenance, params string[] reasons) =>
        new(SetupKind.Unavailable, entry, null, null, null, null, null, null, null, currency, reasons,
            provenance.Source, provenance.Level, provenance.PolicyVersion);

    /// <summary>Worse of risk-to-stop % and ATR % of price; a hard structural negative is High; nothing measurable ⇒ Unavailable.</summary>
    public static RiskAssessment AssessRisk(RsiScanResult? scan, TradeSetupResult setup, DateOnly expectedSession)
    {
        var fresh = scan is not null && scan.TradingDate == expectedSession && scan.CurrentPrice > 0m;
        var hardNegative = fresh && scan!.PriceStructure?.HasHardStructuralNegative == true;
        decimal? atrPct = fresh && scan!.DailyAtr > 0m ? scan.DailyAtr / scan.CurrentPrice * 100m : null;
        var riskPct = setup.IsScorable ? setup.RiskPct : null;

        if (riskPct is null && atrPct is null)
            return new RiskAssessment(hardNegative ? RiskCategory.High : RiskCategory.Unavailable, null, null, hardNegative,
                hardNegative ? "Hard structural negative" : "No setup and no ATR");

        var byRisk = riskPct is { } r ? Band(r, OpportunityScoringConfig.RiskLowMaxPct, OpportunityScoringConfig.RiskMediumMaxPct) : RiskCategory.Unavailable;
        var byAtr = atrPct is { } a ? Band(a, OpportunityScoringConfig.AtrLowMaxPct, OpportunityScoringConfig.AtrMediumMaxPct) : RiskCategory.Unavailable;
        var worst = (RiskCategory)Math.Max((int)byRisk, (int)byAtr);
        if (hardNegative) worst = RiskCategory.High;
        var basis = hardNegative ? "Hard structural negative"
            : riskPct is not null && atrPct is not null ? "Risk to stop and ATR %"
            : riskPct is not null ? "Risk to stop" : "ATR % (no valid setup)";
        return new RiskAssessment(worst, riskPct, atrPct, hardNegative, basis);
    }

    private static RiskCategory Band(decimal pct, decimal lowMax, decimal mediumMax) =>
        pct <= lowMax ? RiskCategory.Low : pct <= mediumMax ? RiskCategory.Medium : RiskCategory.High;

    private static TradeSetupResult UnavailableWithReasons(string? currency, decimal? entry, params string[] reasons) =>
        new(SetupKind.Unavailable, entry, null, null, null, null, null, null, null, currency, reasons);

    private static TradeSetupResult Unavailable(string? currency, string reason, decimal? entry = null, decimal? stop = null) =>
        new(SetupKind.Unavailable, entry, stop, null, null, null, null, null, null, currency, [reason]);
}
