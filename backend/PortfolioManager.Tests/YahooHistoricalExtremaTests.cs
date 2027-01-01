using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class YahooHistoricalExtremaTests
{
    [Fact]
    public async Task FullDailyHistory_ReturnsAdjustedCloseExtremaAndIsCached()
    {
        var handler = new StubHandler(
            MetaResponse,
            HistoryResponse);
        using var client = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var provider = new YahooFinanceService(
            client, null!, NullLogger<YahooFinanceService>.Instance, cache, Clock);

        var first = await provider.GetHistoricalExtremaAsync("PMX.TO", default);
        var second = await provider.GetHistoricalExtremaAsync("pmx.to", default);

        Assert.Equal("CAD", first.Currency);
        Assert.Equal("FullProviderListingHistory", first.Coverage);
        Assert.Equal("SplitDividendAdjustedDailyClose", first.Basis);
        Assert.Equal(30m, first.HighPrice);
        Assert.Equal(new DateOnly(2024, 1, 2), first.HighDate);
        Assert.Equal(10m, first.LowPrice);
        Assert.Equal(new DateOnly(2024, 1, 1), first.LowDate);
        Assert.Equal(-33.3333m, Math.Round(first.DistanceFromHighPct!.Value, 4));
        Assert.Equal(100m, first.DistanceFromLowPct);
        Assert.Equal(3, first.ObservationCount);
        Assert.Equal(first, second);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task PartialOrMonthlyHistory_IsNeverLabeledFull()
    {
        var handler = new StubHandler(
            MetaResponse,
            HistoryResponse.Replace("\"dataGranularity\": \"1d\"", "\"dataGranularity\": \"1mo\""));
        using var client = new HttpClient(handler);
        var provider = new YahooFinanceService(
            client, null!, NullLogger<YahooFinanceService>.Instance);

        var result = await provider.GetHistoricalExtremaAsync("PMX.TO", default);

        Assert.Equal("PartialProviderHistory", result.Coverage);
        Assert.Contains("granularity", result.Limitation, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(result.HighPrice);
    }

    [Theory]
    [InlineData("2024-01-03T15:00:00Z", 2, "FullProviderListingHistory")] // session of 01-03 still open
    [InlineData("2024-02-01T22:00:00Z", 3, "PartialProviderHistory")]     // stale tail
    public async Task UnfinishedSessionIsExcludedAndStaleHistoryIsPartial(string now, int observations, string coverage)
    {
        using var client = new HttpClient(new StubHandler(MetaResponse, HistoryResponse));
        var provider = new YahooFinanceService(
            client, null!, NullLogger<YahooFinanceService>.Instance, clock: new FixedClock(now));

        var result = await provider.GetHistoricalExtremaAsync("PMX.TO", default);

        Assert.Equal(observations, result.ObservationCount);
        Assert.Equal(coverage, result.Coverage);
    }

    [Fact]
    public void CarryForwardKeepsEvidenceOnlyForTheSameListingCurrency()
    {
        var evidence = new HistoricalPriceEvidence("PMX.TO", "CAD", "SplitDividendAdjustedDailyClose",
            "FullProviderListingHistory", 30m, null, null, 10m, null, null, null, null, 3, false, false);
        var cad = new PortfolioManager.Api.Models.StockQuote { Symbol = "PMX.TO", Currency = "CAD" };
        var usd = new PortfolioManager.Api.Models.StockQuote { Symbol = "PMX.TO", Currency = "USD" };
        var previous = new PortfolioManager.Api.Models.StockQuote { Symbol = "PMX.TO", Currency = "CAD", HistoricalRange = evidence };

        HistoricalEvidenceEnrichment.CarryForward([previous], [cad, usd]);

        Assert.Equal(evidence, cad.HistoricalRange);
        Assert.Null(usd.HistoricalRange);
    }

    [Fact]
    public async Task PopulateSkipsDownloadWhenPersistedHistoryCoversTheLastSession()
    {
        var handler = new StubHandler(MetaResponse, HistoryResponse);
        using var client = new HttpClient(handler);
        var provider = new YahooFinanceService(
            client, null!, NullLogger<YahooFinanceService>.Instance, clock: Clock);
        var quote = new PortfolioManager.Api.Models.StockQuote { Symbol = "PMX.TO", Currency = "CAD" };

        await HistoricalEvidenceEnrichment.PopulateAsync(provider, [quote], default, Clock.GetUtcNow().UtcDateTime);
        await HistoricalEvidenceEnrichment.PopulateAsync(
            provider, [quote], default, new DateTime(2024, 1, 3, 22, 0, 0, DateTimeKind.Utc));

        Assert.Equal("FullProviderListingHistory", quote.HistoricalRange?.Coverage);
        Assert.Equal(2, handler.Calls);
    }

    private static readonly TimeProvider Clock = new FixedClock("2024-01-04T22:00:00Z");

    private sealed class FixedClock(string now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            DateTimeOffset.Parse(now, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task MissingFirstTradeDate_ReturnsExplicitUnavailableEvidence()
    {
        var handler = new StubHandler(
            MetaResponse.Replace("\"firstTradeDate\":1704067200", "\"firstTradeDate\":null"));
        using var client = new HttpClient(handler);
        var provider = new YahooFinanceService(
            client, null!, NullLogger<YahooFinanceService>.Instance);

        var result = await provider.GetHistoricalExtremaAsync("PMX.TO", default);

        Assert.Equal("Unavailable", result.Coverage);
        Assert.Null(result.HighPrice);
        Assert.Contains("first-trade", result.Limitation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.Calls);
    }

    private const string MetaResponse = """
        {"chart":{"result":[{"meta":{"currency":"CAD","symbol":"PMX.TO","firstTradeDate":1704067200,"dataGranularity":"1d"}}],"error":null}}
        """;

    private const string HistoryResponse = """
        {
          "chart": {
            "result": [{
              "meta": {
                "currency": "CAD",
                "symbol": "PMX.TO",
                "firstTradeDate": 1704067200,
                "dataGranularity": "1d"
              },
              "timestamp": [1704067200, 1704153600, 1704240000],
              "indicators": {
                "quote": [{
                  "open": [10, 20, 30],
                  "high": [11, 21, 31],
                  "low": [9, 19, 29],
                  "close": [10, 20, 20],
                  "volume": [100, 100, 100]
                }],
                "adjclose": [{
                  "adjclose": [10, 30, 20]
                }]
              }
            }],
            "error": null
          }
        }
        """;

    private sealed class StubHandler(params string[] responses) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = responses[Math.Min(Calls, responses.Length - 1)];
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json"),
            });
        }
    }
}
