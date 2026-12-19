using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

/// <summary>
/// Opt-in, read-only: downloads the same 2-year Yahoo daily history the scanner uses (YahooFinanceService.GetDailyClosesAsync) for every
/// symbol in the stored snapshots and writes it to a local JSON file for the offline shadow comparison. No database access, no writes
/// outside PM029_FETCH_OUT. Uses the application's own history throttle (5 symbols per batch, 300 ms between batches).
/// Set PM029_SHADOW_SNAPSHOTS (folder with snap*.json) and PM029_FETCH_OUT (target file) to run.
/// </summary>
public sealed class SwingStructuralStopHistoryFetch
{
    [Fact]
    public async Task FetchDailyHistoryForSnapshotSymbols()
    {
        var folder = Environment.GetEnvironmentVariable("PM029_SHADOW_SNAPSHOTS");
        var output = Environment.GetEnvironmentVariable("PM029_FETCH_OUT");
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(output) || !Directory.Exists(folder)) return;

        var tickers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(folder, "snap*.json"))
        {
            var payload = JsonSerializer.Deserialize<OpportunitySnapshotPayload>(File.ReadAllText(file), OpportunityService.Json)!;
            foreach (var record in payload.Records.Where(r => r.Row.RowStatus == "Ok"))
                tickers.Add((record.Row.AnalysisTicker ?? record.Row.Symbol).Trim().ToUpperInvariant());
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        http.DefaultRequestHeaders.Add("Accept", "*/*");
        var provider = new YahooFinanceService(http, null!, NullLogger<YahooFinanceService>.Instance);

        var bars = new Dictionary<string, IReadOnlyList<MarketDailyClose>>(StringComparer.Ordinal);
        var failed = new List<string>();
        var list = tickers.ToList();
        for (var i = 0; i < list.Count; i += 5)
        {
            var batch = list.Skip(i).Take(5).ToList();
            var results = await Task.WhenAll(batch.Select(async t => (Ticker: t, Bars: await provider.GetDailyClosesAsync(t))));
            foreach (var (ticker, series) in results)
            {
                if (series is { Count: > 0 }) bars[ticker] = series; else failed.Add(ticker);
            }
            await Task.Delay(300);
        }
        // One retry pass for transient failures.
        foreach (var ticker in failed.ToList())
        {
            await Task.Delay(1000);
            var series = await provider.GetDailyClosesAsync(ticker);
            if (series is { Count: > 0 }) { bars[ticker] = series; failed.Remove(ticker); }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, JsonSerializer.Serialize(new { fetchedAtUtc = DateTime.UtcNow, requested = list.Count, failed, bars }));
        Assert.True(bars.Count > 0);
    }
}
