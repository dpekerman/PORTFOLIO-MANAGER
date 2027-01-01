using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Abstraction for a market-data provider. The default implementation is Yahoo Finance.
/// A different provider (e.g. Alpha Vantage, Polygon.io) can be registered in Program.cs
/// by swapping the concrete class while keeping this interface.
/// </summary>
public interface IMarketDataProvider
{
    Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default);
    Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default);
    Task<HistoricalPriceEvidence> GetHistoricalExtremaAsync(string symbol, CancellationToken ct = default) =>
        Task.FromResult(new HistoricalPriceEvidence(
            symbol, "", "SplitDividendAdjustedDailyClose", "Unavailable",
            null, null, null, null, null, null, null, null, 0, false, false,
            "Historical price evidence is not implemented by this market-data provider."));
    Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default);
    Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default);
    Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default);
    /// <summary>Fetch analyst consensus 1-year target prices via quoteSummary/financialData module.</summary>
    Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default);
    /// <summary>
    /// Fetch deep fundamental snapshot for a single symbol via v10/finance/quoteSummary
    /// with modules: defaultKeyStatistics, financialData, cashflowStatementHistory,
    /// incomeStatementHistory, balanceSheetHistory, summaryDetail.
    /// Returns null if the symbol is not found or quoteSummary returns an error.
    /// </summary>
    Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default);
    Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default);

    /// <summary>
    /// Returns the historical closing price for each symbol on the given trading date ("yyyy-MM-dd").
    /// Symbols with no data for that date (market closed, delisted, etc.) are omitted from the result.
    /// </summary>
    Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default);
}

/// <summary>
/// Yahoo Finance implementation of <see cref="IMarketDataProvider"/>.
///
/// Endpoint strategy:
///   - Live quotes (batch):  query2 /v7/finance/quote + crumb  (returns price, change, sector, industry)
///   - Sector/industry:      query2 /v10/finance/quoteSummary?modules=assetProfile + crumb
///   - Fallback price only:  query1 /v8/finance/chart  (no crumb needed)
///   - Symbol search:        query1 /v1/finance/search  (no crumb needed)
/// </summary>
public sealed class YahooFinanceService : IMarketDataProvider
{
    private readonly HttpClient          _http;   // query1 â€” no crumb needed (v8 chart, search)
    private readonly YahooCrumbService   _crumb;
    private readonly ILogger<YahooFinanceService> _logger;
    private readonly IMemoryCache? _cache;
    private readonly TimeProvider _clock;

    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    // Maps Yahoo quoteType â†’ sector label when Yahoo doesn't return one
    private static readonly Dictionary<string, string> QuoteTypeSectorMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ETF"]            = "ETFs & Funds",
        ["MUTUALFUND"]     = "ETFs & Funds",
        ["CURRENCY"]       = "Currencies & Forex",
        ["CRYPTOCURRENCY"] = "Crypto",
        ["INDEX"]          = "Indices",
        ["FUTURE"]         = "Futures & Commodities",
    };
    // Quote types excluded from symbol search results.
    // OPTION is intentionally kept so users can add options contracts to their watchlist.
    private static readonly HashSet<string> ExcludedSearchQuoteTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "FUTURE", "CURRENCY", "CRYPTOCURRENCY"
    };
    public YahooFinanceService(
        HttpClient http, YahooCrumbService crumb, ILogger<YahooFinanceService> logger,
        IMemoryCache? cache = null, TimeProvider? clock = null)
    {
        _http   = http;
        _crumb  = crumb;
        _logger = logger;
        _cache  = cache;
        _clock  = clock ?? TimeProvider.System;
    }

    // â”€â”€ Helpers â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    /// <summary>Build a request to query2.finance.yahoo.com with crumb+cookie headers.</summary>
    private async Task<HttpRequestMessage> CrumbRequestAsync(string relativeUrl, CancellationToken ct)
    {
        var (crumb, cookieHeader) = await _crumb.GetAsync(ct);
        var separator = relativeUrl.Contains('?') ? "&" : "?";
        var url       = $"https://query2.finance.yahoo.com/{relativeUrl}{separator}crumb={Uri.EscapeDataString(crumb)}";
        var req       = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("Cookie", cookieHeader);
        return req;
    }

    /// <summary>
    /// Sends a crumb-authenticated request to query2. If Yahoo returns 401 (crumb expired),
    /// invalidates the crumb, refreshes it, and retries once.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithCrumbAsync(string relativeUrl, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var req  = await CrumbRequestAsync(relativeUrl, ct);
            var resp = await _http.SendAsync(req, ct);

            if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _logger.LogWarning("Yahoo Finance crumb expired â€” refreshing and retrying");
                _crumb.Invalidate();
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Yahoo Finance crumb retry exhausted");
    }

    // â”€â”€ IMarketDataProvider â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    public async Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default)
    {
        // Use v8/chart (no crumb needed) for single-symbol fallback
        try
        {
            var resp = await _http.GetAsync(
                $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&range=1d", ct);
            if (!resp.IsSuccessStatusCode) return null;

            var json   = await resp.Content.ReadAsStringAsync(ct);
            var data   = JsonSerializer.Deserialize<YahooChartResponse>(json, _json);
            var result = data?.Chart?.Result?.FirstOrDefault();
            if (result?.Meta is null) return null;

            var m         = result.Meta;
            decimal price = m.RegularMarketPrice;
            decimal prev  = m.ChartPreviousClose != 0 ? m.ChartPreviousClose : m.RegularMarketPreviousClose;
            decimal change    = price - prev;
            decimal changePct = prev > 0 ? (change / prev) * 100m : 0m;

            return new StockQuote
            {
                Symbol        = symbol.ToUpperInvariant(),
                CompanyName   = m.LongName ?? m.ShortName ?? symbol,
                InstrumentType = m.InstrumentType,
                Currency = m.Currency,
                CurrentPrice  = price,
                Change        = Math.Round(change, 2),
                ChangePercent = Math.Round(changePct, 2),
                HighPrice     = m.RegularMarketDayHigh,
                LowPrice      = m.RegularMarketDayLow,
                OpenPrice     = m.RegularMarketOpen,
                PreviousClose = prev,
                Timestamp     = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                SourcePriceTimestamp = m.RegularMarketTime
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yahoo Finance GetQuoteAsync failed for {Symbol}", symbol);
            return null;
        }
    }

    public async Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync(
                $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&range=2y", ct);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync(ct);
            var chart = JsonSerializer.Deserialize<YahooChartResponse>(json, _json)
                ?.Chart?.Result?.FirstOrDefault();
            var quote = chart?.Indicators?.Quote?.FirstOrDefault();
            if (quote is null || chart?.Timestamp is null
                || !string.Equals(chart.Meta?.Symbol, symbol, StringComparison.OrdinalIgnoreCase)) return null;

            return quote.Close
                .Select((close, index) => new { Close = close, Index = index })
                .Where(item => item.Close is > 0m && item.Index < chart.Timestamp.Count
                    && item.Index < quote.Open.Count && item.Index < quote.High.Count && item.Index < quote.Low.Count)
                .Select(item => new MarketDailyClose(
                    DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(chart.Timestamp[item.Index]).UtcDateTime),
                    item.Close!.Value,
                    quote.Open[item.Index] ?? item.Close.Value,
                    quote.High[item.Index] ?? item.Close.Value,
                    quote.Low[item.Index] ?? item.Close.Value,
                    item.Index < quote.Volume.Count ? quote.Volume[item.Index] ?? 0L : 0L,
                    quote.Open[item.Index].HasValue && quote.High[item.Index].HasValue && quote.Low[item.Index].HasValue,
                    chart.Meta?.Currency))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yahoo Finance GetDailyClosesAsync failed for {Symbol}", symbol);
            return null;
        }
    }

    public async Task<HistoricalPriceEvidence> GetHistoricalExtremaAsync(
        string symbol, CancellationToken ct = default)
    {
        var normalized = symbol.Trim().ToUpperInvariant();
        if (_cache is null)
            return await LoadHistoricalExtremaAsync(normalized, ct);

        return await _cache.GetOrCreateAsync(
            $"yahoo:historical-extrema:{normalized}",
            async entry =>
            {
                var evidence = await LoadHistoricalExtremaAsync(normalized, ct);
                entry.AbsoluteExpirationRelativeToNow = evidence.Coverage == "Unavailable"
                    ? TimeSpan.FromMinutes(15)
                    : TimeSpan.FromHours(24);
                return evidence;
            }) ?? HistoricalUnavailable(normalized, "Provider history unavailable.");
    }

    private async Task<HistoricalPriceEvidence> LoadHistoricalExtremaAsync(
        string symbol, CancellationToken ct)
    {
        try
        {
            var metaUrl =
                $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&range=1d";
            var metaResponse = await _http.GetAsync(metaUrl, ct);
            if (!metaResponse.IsSuccessStatusCode)
                return HistoricalUnavailable(symbol, $"Yahoo chart metadata returned {(int)metaResponse.StatusCode}.");

            var metaJson = await metaResponse.Content.ReadAsStringAsync(ct);
            var meta = JsonSerializer.Deserialize<YahooChartResponse>(metaJson, _json)
                ?.Chart?.Result?.FirstOrDefault()?.Meta;
            if (meta is null
                || !string.Equals(meta.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                // Listings older than 1970 have a negative Unix first-trade time.
                || meta.FirstTradeDate is null)
                return HistoricalUnavailable(symbol, "Yahoo did not provide a verified first-trade date.");

            var period2 = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
            var historyUrl =
                $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}"
                + $"?period1={meta.FirstTradeDate.Value}&period2={period2}"
                + "&interval=1d&events=history&includeAdjustedClose=true";
            var response = await _http.GetAsync(historyUrl, ct);
            if (!response.IsSuccessStatusCode)
                return HistoricalUnavailable(symbol, $"Yahoo full-history chart returned {(int)response.StatusCode}.");

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<YahooChartResponse>(json, _json)
                ?.Chart?.Result?.FirstOrDefault();
            var timestamps = result?.Timestamp;
            var adjusted = result?.Indicators?.AdjustedClose?.FirstOrDefault()?.AdjustedClose;
            if (result?.Meta is null
                || timestamps is null
                || adjusted is null
                || timestamps.Count == 0
                || adjusted.Count == 0)
                return HistoricalUnavailable(symbol, "Yahoo full-history response did not contain adjusted closes.");

            // An unfinished session is not a daily close.
            var lastCompleted = TradingCalendar.LastCompletedSession(
                _clock.GetUtcNow().UtcDateTime, TradingCalendar.ExchangeFor(symbol));
            var observations = timestamps
                .Select((timestamp, index) => index < adjusted.Count
                    ? new
                    {
                        Date = DateOnly.FromDateTime(
                            DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime),
                        Price = adjusted[index],
                    }
                    : null)
                .Where(observation => observation?.Price is > 0m && observation.Date <= lastCompleted)
                .Select(observation => (observation!.Date, Price: observation.Price!.Value))
                .OrderBy(observation => observation.Date)
                .ToArray();
            if (observations.Length == 0)
                return HistoricalUnavailable(symbol, "Yahoo full-history response contained no usable adjusted closes.");

            var firstDate = observations[0].Date;
            var lastDate = observations[^1].Date;
            var providerFirstDate = DateOnly.FromDateTime(
                DateTimeOffset.FromUnixTimeSeconds(meta.FirstTradeDate.Value).UtcDateTime);
            var firstTradeCovered = firstDate <= providerFirstDate.AddDays(7);
            var dailyCoverage = string.Equals(
                result.Meta.DataGranularity, "1d", StringComparison.OrdinalIgnoreCase);
            var gap = observations
                .Zip(observations.Skip(1))
                .FirstOrDefault(pair => pair.Second.Date.DayNumber - pair.First.Date.DayNumber > 14);
            var stale = lastCompleted.DayNumber - lastDate.DayNumber > 7;
            var limitation = !dailyCoverage
                ? $"Provider history was returned as {result.Meta.DataGranularity ?? "unknown"} granularity rather than daily observations."
                : !firstTradeCovered
                    ? $"Provider history begins {firstDate:yyyy-MM-dd}, after the reported first trade date {providerFirstDate:yyyy-MM-dd}."
                    : gap != default
                        ? $"Provider history has no observations between {gap.First.Date:yyyy-MM-dd} and {gap.Second.Date:yyyy-MM-dd}."
                        : stale
                            ? $"Provider history ends {lastDate:yyyy-MM-dd}, before the last completed session {lastCompleted:yyyy-MM-dd}."
                            : null;
            var coverage = limitation is null ? "FullProviderListingHistory" : "PartialProviderHistory";

            var high = observations.MaxBy(observation => observation.Price)!;
            var low = observations.MinBy(observation => observation.Price)!;
            var latest = observations[^1];
            var prior = observations.Take(observations.Length - 1).ToArray();
            var isNewHigh = prior.Length > 0 && latest.Price > prior.Max(observation => observation.Price);
            var isNewLow = prior.Length > 0 && latest.Price < prior.Min(observation => observation.Price);
            var distanceHigh = (latest.Price - high.Price) / high.Price * 100m;
            var distanceLow = (latest.Price - low.Price) / low.Price * 100m;

            return new HistoricalPriceEvidence(
                symbol,
                result.Meta.Currency?.Trim().ToUpperInvariant() ?? meta.Currency?.Trim().ToUpperInvariant() ?? "",
                "SplitDividendAdjustedDailyClose",
                coverage,
                high.Price,
                high.Date,
                distanceHigh,
                low.Price,
                low.Date,
                distanceLow,
                firstDate,
                lastDate,
                observations.Length,
                isNewHigh,
                isNewLow,
                limitation);
        }
        // An HttpClient timeout also surfaces as OperationCanceledException; only a caller cancellation may fail the refresh.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "[Yahoo] Historical high/low unavailable for {Symbol}", symbol);
            return HistoricalUnavailable(symbol, "Yahoo historical evidence could not be loaded.");
        }
    }

    private static HistoricalPriceEvidence HistoricalUnavailable(
        string symbol, string limitation) =>
        new(symbol, "", "SplitDividendAdjustedDailyClose", "Unavailable",
            null, null, null, null, null, null, null, null, 0, false, false, limitation);

    public async Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(
        IEnumerable<string> symbols, CancellationToken ct = default)
    {
        var result     = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
        var symbolList = symbols.ToList();
        if (symbolList.Count == 0) return result;

        const int batchSize = 50;
        for (int i = 0; i < symbolList.Count; i += batchSize)
        {
            var batch  = symbolList.Skip(i).Take(batchSize).ToList();
            var joined = string.Join(",", batch.Select(Uri.EscapeDataString));
            try
            {
                var url  = $"v7/finance/quote?symbols={joined}" +
                           "&fields=regularMarketPrice,regularMarketChange,regularMarketChangePercent," +
                           "regularMarketDayHigh,regularMarketDayLow,regularMarketOpen," +
                           "regularMarketPreviousClose,regularMarketVolume,regularMarketTime," +
                           "longName,shortName,sector,industry,quoteType,marketState,currency,marketCap," +
                           "fiftyTwoWeekHigh,fiftyTwoWeekLow,targetMeanPrice,trailingPE,forwardPE,priceToBook,trailingAnnualDividendYield," +
                           "dividendRate,dividendYield,dividendDate";

                var resp = await SendWithCrumbAsync(url, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Yahoo Finance v7 batch returned {Status} for batch {i}", resp.StatusCode, i);
                    continue;
                }

                var json = await resp.Content.ReadAsStringAsync(ct);
                var data = JsonSerializer.Deserialize<YahooBatchQuoteResponse>(json, _json);

                foreach (var q in data?.QuoteResponse?.Result ?? [])
                    result[q.Symbol] = MapQuoteItem(q);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Yahoo Finance GetBatchQuotesAsync failed at batch {i}", i);
            }
        }

        // TSX fallback: symbols that returned no data are retried with ".TO"
        await FillMissingWithTsxFallbackAsync(symbolList, result, ct);

        return result;
    }

    public async Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default)
    {
        // Try both bare symbol and .TO variant via quoteSummary (most reliable source)
        var candidates = symbol.Contains('.') ? new[] { symbol } : new[] { symbol, symbol + ".TO" };

        foreach (var candidate in candidates)
        {
            try
            {
                var resp = await SendWithCrumbAsync(
                    $"v10/finance/quoteSummary/{Uri.EscapeDataString(candidate)}?modules=assetProfile", ct);

                if (!resp.IsSuccessStatusCode) continue;

                var json    = await resp.Content.ReadAsStringAsync(ct);
                var data    = JsonSerializer.Deserialize<YahooQuoteSummaryResponse>(json, _json);
                var profile = data?.QuoteSummary?.Result?.FirstOrDefault()?.AssetProfile;

                if (profile is not null && !string.IsNullOrWhiteSpace(profile.Sector))
                {
                    _logger.LogDebug("Sector for {Symbol} ({Candidate}): {Sector} / {Industry}",
                        symbol, candidate, profile.Sector, profile.Industry);
                    return (profile.Sector, profile.Industry ?? "");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Yahoo Finance quoteSummary failed for {Candidate}", candidate);
            }
        }

        // Fallback: extract sector from the v7 batch result (includes quoteType-based labels for ETFs)
        try
        {
            var batch = await GetBatchQuotesAsync(new[] { symbol }, ct);
            if (batch.TryGetValue(symbol, out var q) && !string.IsNullOrWhiteSpace(q.Sector))
                return (q.Sector, q.Industry);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yahoo Finance GetSectorAsync batch fallback failed for {Symbol}", symbol);
        }

        return ("", "");
    }

    public async Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default)
    {
        try
        {
            // Fetch more results than we need (20) so filtering still returns enough.
            // region=CA + lang=en-CA biases Yahoo towards TSX/TSX-V results first.
            var resp = await _http.GetAsync(
                $"https://query1.finance.yahoo.com/v1/finance/search" +
                $"?q={Uri.EscapeDataString(query)}&quotesCount=20&newsCount=0" +
                $"&listsCount=0&region=CA&lang=en-CA", ct);
            if (!resp.IsSuccessStatusCode) return [];

            var json = await resp.Content.ReadAsStringAsync(ct);
            var data = JsonSerializer.Deserialize<YahooSearchResponse>(json, _json);

            var results = (data?.Quotes ?? [])
                .Where(q => !string.IsNullOrWhiteSpace(q.Symbol))
                // Filter out futures, currencies — not tradeable in portfolio context
                .Where(q => string.IsNullOrWhiteSpace(q.QuoteType) || !ExcludedSearchQuoteTypes.Contains(q.QuoteType))
                .Select(q => new SymbolSearchResult
                {
                    Symbol        = q.Symbol,
                    Description   = q.Longname ?? q.Shortname ?? q.Symbol,
                    Type          = q.TypeDisp ?? (q.QuoteType ?? "Equity"),
                    DisplaySymbol = q.Symbol,
                    Exchange      = q.ExchDisp ?? ""
                })
                // Sort: Canadian equities first, then other equities, then options/warrants/rights last
                .OrderBy(r => IsOptionOrDerivative(r.Type) ? 2 : IsCanadianSymbol(r.Symbol) ? 0 : 1)
                .ThenBy(r => r.Symbol.Length)
                .Take(10)
                .ToList();

            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Yahoo Finance SearchSymbolAsync failed for query {Query}", query);
            return [];
        }
    }

    private static bool IsCanadianSymbol(string symbol) =>
        symbol.EndsWith(".TO", StringComparison.OrdinalIgnoreCase) ||
        symbol.EndsWith(".V", StringComparison.OrdinalIgnoreCase) ||
        symbol.EndsWith(".CN", StringComparison.OrdinalIgnoreCase) ||
        symbol.EndsWith(".NE", StringComparison.OrdinalIgnoreCase);

    private static bool IsOptionOrDerivative(string type) =>
        type.Equals("Option", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("Warrant", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("Rights", StringComparison.OrdinalIgnoreCase);

    // â”€â”€ Private helpers â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    private StockQuote MapQuoteItem(YahooQuoteItem q)
    {
        decimal price     = q.RegularMarketPrice != 0 ? q.RegularMarketPrice : q.RegularMarketPreviousClose;
        decimal prevClose = q.RegularMarketPreviousClose;
        decimal change    = q.RegularMarketChange != 0 ? q.RegularMarketChange : price - prevClose;
        decimal changePct = q.RegularMarketChangePercent != 0
            ? q.RegularMarketChangePercent
            : (prevClose > 0 ? change / prevClose * 100m : 0m);

        string sector = q.Sector ?? "";
        if (string.IsNullOrWhiteSpace(sector) && q.QuoteType is not null)
            QuoteTypeSectorMap.TryGetValue(q.QuoteType, out sector!);

        var currency = string.IsNullOrWhiteSpace(q.Currency) ? null : q.Currency.Trim().ToUpperInvariant();
        // Only a live regular-market price can be compared with the yield; a previous-close fallback may be stale.
        var forward = ForwardDividendCalculator.Evaluate(q.DividendRate, q.DividendYieldPct, q.RegularMarketPrice, q.DividendDate,
            DateTime.UtcNow, currency);

        return new StockQuote
        {
            Symbol        = q.Symbol,
            CompanyName   = q.LongName ?? q.ShortName ?? q.Symbol,
            InstrumentType = q.QuoteType,
            CurrentPrice  = price,
            Change        = Math.Round(change, 2),
            ChangePercent = Math.Round(changePct, 2),
            HighPrice     = q.RegularMarketDayHigh,
            LowPrice      = q.RegularMarketDayLow,
            OpenPrice     = q.RegularMarketOpen,
            PreviousClose = prevClose,
            Sector        = sector ?? "",
            Industry      = q.Industry ?? "",
            MarketState   = q.MarketState ?? "",
            Currency      = string.IsNullOrWhiteSpace(q.Currency) ? null : q.Currency.Trim().ToUpperInvariant(),
            Timestamp     = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            SourcePriceTimestamp = q.RegularMarketTime,
            Week52High    = q.FiftyTwoWeekHigh,
            Week52Low     = q.FiftyTwoWeekLow,
            TargetMeanPrice = q.TargetMeanPrice,
            TrailingPE    = q.TrailingPE,
            ForwardPE     = q.ForwardPE,
            PriceToBook   = q.PriceToBook,
            DividendYield = q.TrailingAnnualDividendYield,
            MarketCap     = q.MarketCap ?? 0L,
            ForwardDividendPerShare = forward.PerShare,
            ForwardYieldPct         = forward.YieldPct,
            DividendStatus          = forward.Status,
            DividendDateUtc         = forward.DividendDateUtc,
            DividendSource          = forward.Status == DividendStatuses.Missing ? null : forward.Source,
        };
    }

    private async Task FillMissingWithTsxFallbackAsync(
        List<string> originalSymbols,
        Dictionary<string, StockQuote> result,
        CancellationToken ct)
    {
        var missing = originalSymbols
            .Where(s => !result.ContainsKey(s) && !s.Contains('.'))
            .ToList();
        if (missing.Count == 0) return;

        var toSymbols = missing.Select(s => s + ".TO").ToList();
        var toResult  = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);

        const int batchSize = 50;
        for (int i = 0; i < toSymbols.Count; i += batchSize)
        {
            var batch  = toSymbols.Skip(i).Take(batchSize).ToList();
            var joined = string.Join(",", batch.Select(Uri.EscapeDataString));
            try
            {
                var url  = $"v7/finance/quote?symbols={joined}" +
                           "&fields=regularMarketPrice,regularMarketChange,regularMarketChangePercent," +
                           "regularMarketDayHigh,regularMarketDayLow,regularMarketOpen," +
                           "regularMarketPreviousClose,regularMarketVolume," +
                           "longName,shortName,sector,industry,quoteType,marketState,currency,marketCap," +
                           "trailingPE,forwardPE,priceToBook,dividendRate,dividendYield,dividendDate";
                var resp = await SendWithCrumbAsync(url, ct);
                if (!resp.IsSuccessStatusCode) continue;

                var json = await resp.Content.ReadAsStringAsync(ct);
                var data = JsonSerializer.Deserialize<YahooBatchQuoteResponse>(json, _json);
                foreach (var q in data?.QuoteResponse?.Result ?? [])
                    toResult[q.Symbol] = MapQuoteItem(q);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Yahoo Finance TSX fallback failed at index {i}", i);
            }
        }

        foreach (var orig in missing)
        {
            if (toResult.TryGetValue(orig + ".TO", out var quote))
            {
                quote.Symbol = orig;
                result[orig] = quote;
            }
        }
    }

    /// <summary>
    /// Fetch analyst 1-year mean target prices via v10/finance/quoteSummary?modules=financialData.
    /// This is more reliable than the targetMeanPrice field in v7/finance/quote which is often 0
    /// for TSX-listed stocks because the field requires a paid Yahoo Finance data subscription.
    /// Returns a dictionary of symbol → targetMeanPrice (0 if unavailable).
    /// </summary>
    public async Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(
        IEnumerable<string> symbols, CancellationToken ct = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in symbols.Distinct())
        {
            // Try the exact symbol first; if it fails and symbol has no '.', also try with ".TO"
            var candidates = symbol.Contains('.')
                ? new[] { symbol }
                : new[] { symbol, symbol + ".TO" };

            decimal target = 0m;
            foreach (var candidate in candidates)
            {
                try
                {
                    var resp = await SendWithCrumbAsync(
                        $"v10/finance/quoteSummary/{Uri.EscapeDataString(candidate)}?modules=financialData", ct);

                    if (!resp.IsSuccessStatusCode) continue;

                    var json = await resp.Content.ReadAsStringAsync(ct);
                    // Parse the response — use a local record to avoid polluting the model namespace
                    using var doc  = System.Text.Json.JsonDocument.Parse(json);
                    var root       = doc.RootElement;
                    if (!root.TryGetProperty("quoteSummary", out var qs)) continue;
                    if (!qs.TryGetProperty("result", out var resArr) || resArr.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    if (resArr.GetArrayLength() == 0) continue;

                    var first = resArr[0];
                    if (!first.TryGetProperty("financialData", out var fd)) continue;
                    if (!fd.TryGetProperty("targetMeanPrice", out var tmp)) continue;
                    if (tmp.TryGetProperty("raw", out var rawProp))
                    {
                        target = rawProp.GetDecimal();
                        if (target > 0)
                        {
                            _logger.LogDebug("Analyst target for {Symbol} ({Candidate}): {Target}", symbol, candidate, target);
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "GetAnalystTargetsAsync failed for {Candidate}", candidate);
                }
                // Brief courtesy delay between individual symbol lookups
                await Task.Delay(300, ct);
            }
            result[symbol] = target;
        }
        return result;
    }

    /// <summary>
    /// Fetches a deep fundamental snapshot via v10/quoteSummary with 6 modules.
    /// Tries the exact symbol first; if that fails and there's no '.' suffix, retries with ".TO".
    /// </summary>
    public async Task<FundamentalsSnapshot?> GetFundamentalsAsync(
        string symbol, CancellationToken ct = default)
    {
        const string modules = "defaultKeyStatistics,financialData,cashflowStatementHistory," +
                               "incomeStatementHistory,balanceSheetHistory,summaryDetail,assetProfile";

        var candidates = symbol.Contains('.')
            ? new[] { symbol }
            : new[] { symbol, symbol + ".TO" };

        foreach (var candidate in candidates)
        {
            try
            {
                var resp = await SendWithCrumbAsync(
                    $"v10/finance/quoteSummary/{Uri.EscapeDataString(candidate)}?modules={Uri.EscapeDataString(modules)}", ct);
                if (!resp.IsSuccessStatusCode) continue;

                var json = await resp.Content.ReadAsStringAsync(ct);
                var data = JsonSerializer.Deserialize<YahooQuoteSummaryMultiResponse>(json, _json);
                var r    = data?.QuoteSummary?.Result?.FirstOrDefault();
                if (r is null) continue;

                return MapFundamentalsSnapshot(symbol, r);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "GetFundamentalsAsync failed for {Candidate}", candidate);
            }
            await Task.Delay(250, ct);
        }
        return null;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime? Date, DateTime ExpiresUtc)> EarningsCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan EarningsHitTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan EarningsMissTtl = TimeSpan.FromHours(1);

    public async Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default)
    {
        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (EarningsCache.TryGetValue(symbol, out var cached) && cached.ExpiresUtc > DateTime.UtcNow)
            {
                if (cached.Date.HasValue) result[symbol] = cached.Date.Value;
                continue;
            }

            DateTime? fetched = null;
            var cacheable = false;
            try
            {
                var response = await SendWithCrumbAsync(
                    $"v10/finance/quoteSummary/{Uri.EscapeDataString(symbol)}?modules=calendarEvents", ct);
                if (response.IsSuccessStatusCode)
                {
                    using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
                    var dates = document.RootElement
                        .GetProperty("quoteSummary").GetProperty("result")[0]
                        .GetProperty("calendarEvents").GetProperty("earnings").GetProperty("earningsDate");
                    fetched = dates.EnumerateArray()
                        .Select(x => x.TryGetProperty("raw", out var raw) && raw.TryGetInt64(out var unix)
                            ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime.Date
                            : (DateTime?)null)
                        .FirstOrDefault(x => x.HasValue);
                    cacheable = true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Earnings date unavailable for {Symbol}", symbol);
            }

            if (fetched.HasValue) result[symbol] = fetched.Value;
            if (cacheable)
                EarningsCache[symbol] = (fetched, DateTime.UtcNow + (fetched.HasValue ? EarningsHitTtl : EarningsMissTtl));
            await Task.Delay(300, ct);
        }
        return result;
    }

    private static FundamentalsSnapshot MapFundamentalsSnapshot(string symbol, YahooQuoteSummaryModules r)
    {
        var ks  = r.DefaultKeyStatistics;
        var fd  = r.FinancialData;
        var sd  = r.SummaryDetail;
        var cf  = r.CashflowStatementHistory?.CashflowStatements?.FirstOrDefault();
        var inc = r.IncomeStatementHistory?.IncomeStatements?.FirstOrDefault();
        var bs  = r.BalanceSheetHistory?.BalanceSheetStatements?.FirstOrDefault();
        var ap  = r.CashflowStatementHistory; // will use assetProfile via YahooAssetProfileWrapper below

        // Helper
        static decimal Raw(YahooRawValue? v) => v?.Raw ?? 0m;
        static long RawL(YahooRawValue? v) => (long)(v?.Raw ?? 0m);

        // FCF: prefer financialData.freeCashflow (most reliable); fallback to OCF - |CapEx|
        long ocf  = RawL(cf?.OperatingCashFlow);
        long capex = Math.Abs(RawL(cf?.CapitalExpenditures));  // Yahoo reports CapEx as negative
        long fcf  = RawL(fd?.FreeCashflow);
        if (fcf == 0 && ocf != 0) fcf = ocf - capex;

        long marketCap = RawL(sd?.MarketCap);
        long ev        = RawL(ks?.EnterpriseValue);

        // Sector/Industry live in assetProfile which we parse from the raw JSON separately;
        // not mapped here since the model doesn't have a typed assetProfile on YahooQuoteSummaryModules.
        // Set it to empty string; caller can enrich via GetSectorAsync if needed.

        return new FundamentalsSnapshot
        {
            Symbol             = symbol,
            Sector             = "",
            Industry           = "",
            MarketCap          = marketCap,
            EnterpriseValue    = ev,
            Week52High         = Raw(sd?.FiftyTwoWeekHigh),
            Week52Low          = Raw(sd?.FiftyTwoWeekLow),
            TrailingPE         = Raw(sd?.TrailingPE != null ? sd.TrailingPE : ks?.TrailingPE),
            ForwardPE          = Raw(sd?.ForwardPE  != null ? sd.ForwardPE  : ks?.ForwardPE),
            PriceToBook        = Raw(sd?.PriceToBook != null ? sd.PriceToBook : ks?.PriceToBook),
            TrailingEps        = Raw(ks?.TrailingEps),
            ForwardEps         = Raw(ks?.ForwardEps),
            BookValuePerShare  = Raw(ks?.BookValue),
            ReturnOnAssets     = Raw(fd?.ReturnOnAssets != null ? fd.ReturnOnAssets : ks?.ReturnOnAssets),
            ReturnOnEquity     = Raw(fd?.ReturnOnEquity != null ? fd.ReturnOnEquity : ks?.ReturnOnEquity),
            DebtToEquity       = Raw(fd?.DebtToEquity),
            CurrentRatio       = Raw(fd?.CurrentRatio),
            ProfitMargins      = Raw(fd?.GrossProfits) > 0 && Raw(fd?.TotalRevenue) > 0
                                    ? Raw(fd?.GrossProfits) / Raw(fd?.TotalRevenue) : Raw(ks?.ProfitMargins),
            RevenueGrowth      = Raw(fd?.RevenueGrowth),
            DividendYield      = Raw(sd?.DividendYield) > 0 ? Raw(sd?.DividendYield)
                                   : Raw(sd?.TrailingAnnualDividendYield),
            TrailingAnnualDividendYield = Raw(sd?.TrailingAnnualDividendYield),
            TargetMeanPrice    = Raw(fd?.TargetMeanPrice),
            AnalystCount       = (int)(fd?.NumberOfAnalystOpinions?.Raw ?? 0m),
            OperatingCashFlow  = ocf,
            CapitalExpenditures = capex,
            FreeCashFlow       = fcf,
            TotalRevenue       = RawL(inc?.TotalRevenue) > 0 ? RawL(inc?.TotalRevenue) : RawL(fd?.TotalRevenue),
            NetIncome          = RawL(inc?.NetIncome),
            Ebit               = RawL(inc?.Ebit),
            TotalAssets        = RawL(bs?.TotalAssets),
            TotalLiabilities   = RawL(bs?.TotalLiabilities),
            StockholdersEquity = RawL(bs?.StockholdersEquity),
            LongTermDebt       = RawL(bs?.LongTermDebt),
            ShortTermDebt      = RawL(bs?.ShortTermDebt),
            TotalCurrentAssets = RawL(bs?.TotalCurrentAssets),
            TotalCurrentLiabilities = RawL(bs?.TotalCurrentLiabilities),
            Cash               = RawL(bs?.Cash),
            NetReceivables     = RawL(bs?.NetReceivables),
            Beta               = Raw(sd?.Beta),
            DataAvailable      = true
        };
    }

    public async Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(
        string dateStr, IEnumerable<string> symbols, CancellationToken ct = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var symbolList = symbols.ToList();
        if (symbolList.Count == 0) return result;

        if (!DateTime.TryParseExact(dateStr, "yyyy-MM-dd", null,
                System.Globalization.DateTimeStyles.None, out var targetDate))
            return result;

        // Bracket the target date so Yahoo returns at least one candle for the day
        var period1 = new DateTimeOffset(targetDate.AddDays(-1), TimeSpan.Zero).ToUnixTimeSeconds();
        var period2 = new DateTimeOffset(targetDate.AddDays(2),  TimeSpan.Zero).ToUnixTimeSeconds();

        async Task<decimal?> FetchCloseAsync(string sym)
        {
            try
            {
                var resp = await _http.GetAsync(
                    $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(sym)}"
                    + $"?interval=1d&period1={period1}&period2={period2}", ct);
                if (!resp.IsSuccessStatusCode) return null;

                var json        = await resp.Content.ReadAsStringAsync(ct);
                var data        = JsonSerializer.Deserialize<YahooChartResponse>(json, _json);
                var chartResult = data?.Chart?.Result?.FirstOrDefault();
                var quotes      = chartResult?.Indicators?.Quote?.FirstOrDefault();
                var timestamps  = chartResult?.Timestamp;
                if (quotes?.Close is null || timestamps is null) return null;

                for (int i = 0; i < Math.Min(timestamps.Count, quotes.Close.Count); i++)
                {
                    var dt = DateTimeOffset.FromUnixTimeSeconds(timestamps[i]).UtcDateTime.Date;
                    if (dt == targetDate.Date && quotes.Close[i].HasValue)
                        return quotes.Close[i]!.Value;
                }
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "GetHistoricalClosingPricesAsync failed for {Sym} on {Date}", sym, dateStr);
                return null;
            }
        }

        foreach (var symbol in symbolList)
        {
            var price = await FetchCloseAsync(symbol);
            if (price.HasValue)
            {
                result[symbol] = price.Value;
            }
            else if (!symbol.Contains('.'))
            {
                // TSX fallback
                var tsxPrice = await FetchCloseAsync(symbol + ".TO");
                if (tsxPrice.HasValue) result[symbol] = tsxPrice.Value;
            }
            await Task.Delay(150, ct);
        }

        return result;
    }
}
