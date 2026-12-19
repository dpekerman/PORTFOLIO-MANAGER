using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.Opportunities;

public sealed record SetupQualityResult(
    string Status, string PolicyVersion, bool PolicyApproved, string? Currency,
    decimal? Entry, decimal? ProposedStop, decimal? Support, DateOnly? SupportSession,
    decimal? Atr, decimal? ProposedTarget, string? TargetSource,
    decimal? CredibleTarget, decimal? Resistance, DateOnly? ResistanceSession,
    decimal? MarketRewardRisk, decimal? ConservativeRewardRisk,
    DateOnly ExpectedSession, DateTime? EvidenceAsOfUtc,
    IReadOnlyList<string> ReasonCodes,
    string? StopSource = null,
    decimal? StructuralLevel = null);

/// <summary>Advisory only: the classification policy is owner-approved (2026-11-15) and is activated by the opportunity refresh; it never alters scores, FINAL ACTION or stops.</summary>
public static class SetupQualityCalculator
{
    public const string PolicyVersion = "pm029-setup-proposal-v1";
    public const string StrategicPolicyVersion = "pm029-strategic-structure-v1";
    public const decimal GoodRewardRisk = 2m;
    public const decimal AdequateStopAtr = 1m;

    /// <summary>Reasons that only describe the Swing staged-signal stop/target; they do not apply to the Strategic structure setup.</summary>
    private static readonly HashSet<string> SignalStopReasons = new(StringComparer.Ordinal)
    {
        "NoValidStop", "DynamicStopMissing", "StopAtOrAboveEntry", "StopOutsideVolatilityBand", "NoStructuralTarget", "MarketSetupUnavailable",
    };

    /// <summary>
    /// Strategic setup: no staged-signal stop. The invalidation level is the nearest confirmed, unbroken swing support below price and the
    /// target is the nearest confirmed, unbroken resistance above it (both from the verified structural history). Nothing is invented: without
    /// both confirmed levels the result is Unavailable. Grading reuses the Swing reward/risk thresholds.
    /// </summary>
    public static SetupQualityResult EvaluateStrategic(
        RsiScanResult? scan, IReadOnlyList<MarketDailyClose>? history, DateOnly expectedSession, DateTime asOfUtc,
        ConfirmedStructure? structure = null)
    {
        var basis = Evaluate(scan, history, expectedSession, asOfUtc, true, structure: structure);
        var reasons = basis.ReasonCodes.Where(code => !SignalStopReasons.Contains(code)).ToList();
        decimal? entry = scan is { CurrentPrice: > 0m } && scan.TradingDate == expectedSession ? scan.CurrentPrice : null;
        var status = "Unavailable";
        decimal? ratio = null;
        if (reasons.Count == 0)
        {
            if (entry is { } price && basis.Support is { } support && basis.Resistance is { } resistance
                && support < price && resistance > price && scan!.DailyAtr > 0m)
            {
                ratio = (resistance - price) / (price - support);
                var stopDistanceAtr = (price - support) / scan.DailyAtr;
                status = ratio < OpportunityScoringConfig.ActionableRewardRisk ? "Poor"
                    : stopDistanceAtr < AdequateStopAtr || ratio < GoodRewardRisk ? "Caution" : "Good";
            }
            else reasons.Add("StrategicStructureUnavailable");
        }
        return new(status, StrategicPolicyVersion, true, scan?.AnalysisCurrency, entry, basis.Support, basis.Support, basis.SupportSession,
            basis.Atr, basis.Resistance, "Confirmed resistance", basis.Resistance, basis.Resistance, basis.ResistanceSession,
            ratio, ratio, expectedSession, basis.EvidenceAsOfUtc, reasons.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Confirmed structure of one evaluation, computed once and shared by the Swing setup, Strategic setup and the stop-source explanation.</summary>
    public sealed record ConfirmedStructure(
        IReadOnlyList<string> ReasonCodes, decimal? Support, DateOnly? SupportSession, decimal? Resistance, DateOnly? ResistanceSession)
    {
        public bool Verified => ReasonCodes.Count == 0;
    }

    /// <summary>
    /// Verified structural history → nearest confirmed, unbroken swing low below price and swing high above it (the existing
    /// <see cref="ChannelAnalysisService.ConfirmedSwingLevels"/>). Uses only bars up to the expected session, so no future bar can confirm a level.
    /// </summary>
    public static ConfirmedStructure ConfirmStructure(
        RsiScanResult? scan, IReadOnlyList<MarketDailyClose>? history, DateOnly expectedSession, DateTime asOfUtc)
    {
        if (asOfUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Setup evaluation requires a UTC cutoff.", nameof(asOfUtc));
        var reasons = new List<string>();
        decimal? support = null, resistance = null;
        DateOnly? supportSession = null, resistanceSession = null;
        if (scan is null || scan.TradingDate != expectedSession)
            reasons.Add(scan is null ? "NoScan" : "StaleScan");
        if (scan is not null && scan.AnalysisCurrency is not ("CAD" or "USD"))
            reasons.Add("SetupCurrencyUnverified");
        if (scan is not null && scan.TradingDate == expectedSession && (scan.ScannedAt.Kind != DateTimeKind.Utc
            || !TradingCalendar.IsTradingDay(expectedSession, TradingCalendar.ExchangeFor(scan.AnalysisTicker, scan.AnalysisMarket))
            || scan.ScannedAt > asOfUtc || scan.ScannedAt < TradingCalendar.SessionCloseUtc(expectedSession,
                TradingCalendar.ExchangeFor(scan.AnalysisTicker, scan.AnalysisMarket))))
            reasons.Add("SetupTimestampUnverified");
        if (history is null || history.Count < 5 || history.Any(bar => bar.Date > expectedSession)
            || history.GroupBy(bar => bar.Date).Any(group => group.Count() != 1)
            || history.Any(bar => bar.Open <= 0m || bar.High <= 0m || bar.Low <= 0m
                || bar.Close <= 0m || bar.High < Math.Max(bar.Open, bar.Close)
                || bar.Low > Math.Min(bar.Open, bar.Close))
            || history.Max(bar => bar.Date) != expectedSession)
            reasons.Add("StructuralHistoryUnavailable");
        if (scan?.DailyAtr is not > 0m) reasons.Add("AtrUnavailable");
        if (history is not null && history.Any(bar => bar.OriginalOhlcAvailable != true))
            reasons.Add("OriginalOhlcUnverified");
        if (scan is not null && history is not null && history.Any(bar => bar.PriceCurrency != scan.AnalysisCurrency))
            reasons.Add("StructuralCurrencyMismatch");
        if (reasons.Count == 0 && scan is not null && history is not null)
        {
            var ordered = history.OrderBy(bar => bar.Date).ToArray();
            var exchange = TradingCalendar.ExchangeFor(scan.AnalysisTicker, scan.AnalysisMarket);
            if (ordered.Zip(ordered.Skip(1), (a, b) => TradingCalendar.PreviousTradingDay(b.Date, exchange) != a.Date).Any(gap => gap))
                reasons.Add("StructuralSessionGap");
            else
            {
                var levels = ChannelAnalysisService.ConfirmedSwingLevels(ordered.Select(bar =>
                    new ChannelCandle(bar.Date.ToDateTime(TimeOnly.MinValue), bar.Open, bar.High, bar.Low, bar.Close)).ToArray(), scan.DailyAtr);
                var low = levels.Where(level => level.Role == "Support" && level.Price < scan.CurrentPrice
                    && ordered.Where(bar => bar.Date > DateOnly.FromDateTime(level.Date)).All(bar => bar.Close >= level.Price))
                    .OrderByDescending(level => level.Price).ThenByDescending(level => level.Date).FirstOrDefault();
                var high = levels.Where(level => level.Role == "Resistance" && level.Price > scan.CurrentPrice
                    && ordered.Where(bar => bar.Date > DateOnly.FromDateTime(level.Date)).All(bar => bar.Close <= level.Price))
                    .OrderBy(level => level.Price).ThenByDescending(level => level.Date).FirstOrDefault();
                if (low.Price > 0m) { support = low.Price; supportSession = DateOnly.FromDateTime(low.Date); }
                if (high.Price > 0m) { resistance = high.Price; resistanceSession = DateOnly.FromDateTime(high.Date); }
            }
        }
        if (support is null) reasons.Add("ConfirmedSupportUnavailable");
        if (resistance is null) reasons.Add("ConfirmedResistanceUnavailable");
        return new ConfirmedStructure(reasons, support, supportSession, resistance, resistanceSession);
    }

    /// <summary>
    /// Swing grading. <paramref name="stop"/> is the observed stop (staged RSI, or the structural swing low when that policy applies); it is
    /// graded Poor when it is outside the existing direction / volatility / risk limits, and otherwise by the existing reward/risk thresholds.
    /// </summary>
    internal static (string Status, decimal? Conservative) GradeSwing(
        RsiScanResult? scan, TradeSetupResult setup, decimal stop, decimal? support, decimal? resistance,
        bool structureVerified, bool noReasons)
    {
        decimal? conservative = null;
        if (noReasons && setup.Entry is { } entry && setup.Stop is { } setupStop && setup.Target is { } target && resistance is { } cap)
            conservative = (Math.Min(target, cap) - entry) / (entry - setupStop);
        var status = "Unavailable";
        if (structureVerified && scan is not null
            && scan.CurrentPrice > 0m && stop > 0m
            && (stop >= scan.CurrentPrice
                || (scan.CurrentPrice - stop) / scan.DailyAtr < OpportunityScoringConfig.MinStopAtr
                || (scan.CurrentPrice - stop) / scan.DailyAtr > OpportunityScoringConfig.MaxStopAtr
                || (scan.CurrentPrice - stop) / scan.CurrentPrice * 100m > OpportunityScoringConfig.MaxRiskPct))
            status = "Poor";
        if (noReasons && conservative is { } ratio)
        {
            var distance = (setup.Entry!.Value - setup.Stop!.Value) / scan!.DailyAtr;
            if (ratio < OpportunityScoringConfig.ActionableRewardRisk)
                status = "Poor";
            else if (distance < AdequateStopAtr || setup.Stop > support || setup.Target > resistance || ratio < GoodRewardRisk)
                status = "Caution";
            else status = "Good";
        }
        return (status, conservative);
    }

    /// <param name="structuralStopPolicy">
    /// Enables policy <see cref="SwingStopSources.PolicyVersion"/>: when the scan has no staged RSI stop, the confirmed swing low is proposed as the stop.
    /// Off by default, which keeps the original behaviour exactly.
    /// </param>
    /// <param name="structure">The already computed <see cref="ConfirmStructure"/> result for this evaluation (computed here when omitted).</param>
    public static SetupQualityResult Evaluate(
        RsiScanResult? scan, IReadOnlyList<MarketDailyClose>? history,
        DateOnly expectedSession, DateTime asOfUtc, bool classificationApproved = false,
        bool structuralStopPolicy = false, ConfirmedStructure? structure = null)
    {
        structure ??= ConfirmStructure(scan, history, expectedSession, asOfUtc);
        var evidence = structuralStopPolicy
            ? new StructuralStopEvidence(structure.Support, structure.SupportSession, scan?.AnalysisCurrency) : null;
        var setup = TradeSetupResolver.Resolve(scan, expectedSession, evidence);
        var reasons = structure.ReasonCodes.ToList();
        var structureVerified = reasons.Count == 0;
        // The stop under evaluation: a staged RSI stop always wins; only when it is missing may the structural swing low stand in.
        var observedStop = scan?.DynamicStopLoss > 0m ? scan.DynamicStopLoss
            : setup.StopSource == SwingStopSources.StructuralSwingLow && setup.StructuralLevel is { } level ? level : 0m;
        if (setup.Entry is null || observedStop <= 0m || setup.Target is null)
            reasons.AddRange(setup.ReasonCodes.Count > 0 ? setup.ReasonCodes : ["MarketSetupUnavailable"]);
        var (status, conservative) = GradeSwing(scan, setup, observedStop, structure.Support, structure.Resistance, structureVerified, reasons.Count == 0);
        if (!classificationApproved) { status = "Unavailable"; reasons.Add("SetupPolicyApprovalRequired"); }
        return new(status, setup.PolicyVersion ?? PolicyVersion, classificationApproved, setup.Currency, setup.Entry, observedStop > 0m ? observedStop : null,
            structure.Support, structure.SupportSession, scan?.DailyAtr > 0m ? scan.DailyAtr : null, setup.Target, setup.TargetSource,
            structure.Resistance is { } credible && setup.Target is { } proposed ? Math.Min(credible, proposed) : null,
            structure.Resistance, structure.ResistanceSession, setup.RewardRisk, conservative, expectedSession, scan is null ? null : asOfUtc,
            reasons.Distinct(StringComparer.Ordinal).ToArray(), setup.StopSource, setup.StructuralLevel);
    }
}
