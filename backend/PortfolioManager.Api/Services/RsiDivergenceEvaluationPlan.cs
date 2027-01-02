using PortfolioManager.Api.Services.FinalAction;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Turns the EOD Final Action evaluation (rows + the scans they were made from) into per-symbol divergence listings.
/// No provider call: it only reads <see cref="Models.RsiScanResult.DailyCloseHistory"/>. Shared by the persistent producer and the
/// evidence service so every consumer sees the same symbol, session and availability rules.
/// </summary>
public static class RsiDivergenceEvaluationPlan
{
    public sealed record Item(string Symbol, ShadowListing? Listing, DateOnly Expected, string? UnavailableReason, string? EvidenceHealth);

    public static List<Item> Build(FinalActionEvaluation evaluation, DateTime nowUtc, bool includeWatchlist = true)
    {
        var rows = evaluation.Snapshot.Portfolio.AsEnumerable();
        if (includeWatchlist) rows = rows.Concat(evaluation.Snapshot.Watchlist);
        var health = rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Symbol))
            .GroupBy(r => r.Symbol.ToUpperInvariant(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().EvidenceHealth, StringComparer.OrdinalIgnoreCase);

        var plan = new List<Item>();
        foreach (var (symbol, evidenceHealth) in health.OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase))
        {
            var expected = TradingCalendar.LastCompletedSession(nowUtc, TradingCalendar.ExchangeFor(symbol, null));
            if (!evaluation.Scans.TryGetValue(symbol, out var scan)) { plan.Add(new(symbol, null, expected, "NoScan", evidenceHealth)); continue; }
            if (scan.DailyCloseHistory is not { Count: > 0 } bars) { plan.Add(new(symbol, null, expected, "NoHistory", evidenceHealth)); continue; }
            if (scan.TradingDate != expected) { plan.Add(new(symbol, null, expected, "ScanNotForLastCompletedSession", evidenceHealth)); continue; }
            var analysis = string.IsNullOrWhiteSpace(scan.AnalysisTicker) ? scan.Symbol : scan.AnalysisTicker;
            var currency = string.IsNullOrWhiteSpace(scan.AnalysisCurrency) ? null : scan.AnalysisCurrency;
            plan.Add(new(symbol, new ShadowListing(scan.Symbol, analysis, currency, scan.UsesUnderlyingSecurity, bars), expected, null, evidenceHealth));
        }
        return plan;
    }
}
