using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public static class HistoricalEvidenceEnrichment
{
    /// <summary>
    /// Fetches history once per symbol (throttled) and attaches it to every quote instance of that symbol.
    /// Symbols whose evidence already covers the last completed session are not downloaded again.
    /// </summary>
    public static async Task PopulateAsync(
        IMarketDataProvider marketData, IEnumerable<StockQuote> quotes, CancellationToken ct, DateTime? utcNow = null)
    {
        const int batchSize = 5;
        var now = utcNow ?? DateTime.UtcNow;
        var groups = quotes
            .GroupBy(quote => quote.Symbol, StringComparer.OrdinalIgnoreCase)
            .Where(group => !group.All(quote => IsCurrent(quote.HistoricalRange, group.Key, now)))
            .ToArray();
        for (var index = 0; index < groups.Length; index += batchSize)
        {
            var batch = groups.Skip(index).Take(batchSize).ToArray();
            await Task.WhenAll(batch.Select(async group =>
            {
                var evidence = await marketData.GetHistoricalExtremaAsync(group.Key, ct);
                foreach (var quote in group)
                    quote.HistoricalRange = Comparable(evidence, quote.Currency);
            }));
            if (index + batchSize < groups.Length)
                await Task.Delay(300, ct);
        }
    }

    /// <summary>A refresh that does not load history keeps the last evidence for the same listing and currency.</summary>
    public static void CarryForward(IEnumerable<StockQuote?> previous, IEnumerable<StockQuote?> current)
    {
        var known = previous
            .Where(quote => quote?.HistoricalRange is not null)
            .GroupBy(quote => quote!.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First()!.HistoricalRange!, StringComparer.OrdinalIgnoreCase);
        foreach (var quote in current)
        {
            if (quote is null || quote.HistoricalRange is not null) continue;
            if (known.TryGetValue(quote.Symbol, out var evidence)
                && (evidence.Coverage == "Unavailable"
                    || string.Equals(evidence.Currency, quote.Currency, StringComparison.OrdinalIgnoreCase)))
                quote.HistoricalRange = evidence;
        }
    }

    private static bool IsCurrent(HistoricalPriceEvidence? evidence, string symbol, DateTime utcNow) =>
        evidence is { LastDate: { } last } && evidence.Coverage != "Unavailable"
        && last >= TradingCalendar.LastCompletedSession(utcNow, TradingCalendar.ExchangeFor(symbol));

    private static HistoricalPriceEvidence Comparable(HistoricalPriceEvidence evidence, string? quoteCurrency)
    {
        if (evidence.Coverage == "Unavailable"
            || string.Equals(evidence.Currency, quoteCurrency, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(evidence.Currency))
            return evidence;
        return evidence with
        {
            Coverage = "Unavailable",
            HighPrice = null,
            HighDate = null,
            DistanceFromHighPct = null,
            LowPrice = null,
            LowDate = null,
            DistanceFromLowPct = null,
            IsNewHigh = false,
            IsNewLow = false,
            Limitation =
                $"Historical evidence currency {(string.IsNullOrWhiteSpace(evidence.Currency) ? "unknown" : evidence.Currency)} is not comparable with listing quote currency {quoteCurrency ?? "unknown"}.",
        };
    }
}
