// Read-only, point-in-time validation of RSI-DIV-1 against the legacy RsiScannerService.DetectRsiDivergence.
// Uses public Yahoo daily charts only; writes nothing to any database. No future returns are evaluated.
// Usage: dotnet run -c Release -- <symbols.txt> <output.json>
using System.Globalization;
using System.Text.Json;
using PortfolioManager.Api.Services;

var symbols = File.ReadAllLines(args[0]).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
var outPath = args[1];
const int Window = 252;

using var http = new HttpClient { BaseAddress = new("https://query1.finance.yahoo.com/"), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 PortfolioManager-RsiDivergence-ReadOnly");

var variants = new Dictionary<string, RsiDivergenceOptions>
{
    ["baseline"] = new(),
    ["zone-filter 40/60"] = new() { RequireZone = true },
    ["no min price diff"] = new() { MinPriceDiffPct = 0m },
    ["no min RSI diff"] = new() { MinRsiDiff = 0m },
    ["separation 1-250"] = new() { MinSeparation = 1, MaxSeparation = 250 },
    ["width 2"] = new() { PivotWidth = 2 },
    ["width 4"] = new() { PivotWidth = 4 },
    ["pair all pivots in window"] = new() { PairAllInWindow = true },
};

var fetchFail = new List<string>();
var insufficient = new List<string>();
var invalid = new List<string>();
var perSymbol = new List<SymbolRow>();
var variantTotals = variants.Keys.ToDictionary(k => k, _ => new Counts());
var examples = new List<object>();
var delays = new List<int>();
var calendarDelays = new List<int>();
var lookAheadViolations = 0;
var replayChecks = 0;

foreach (var symbol in symbols)
{
    var data = await FetchAsync(symbol);
    await Task.Delay(300);
    if (data is null) { fetchFail.Add(symbol); continue; }
    var (bars, highs, lows, meta) = data.Value;
    var results = variants.ToDictionary(v => v.Key, v => RsiDivergenceDetector.Detect(bars, v.Value));
    var baseRes = results["baseline"];
    if (!baseRes.Available)
    {
        (baseRes.Reason == "InsufficientHistory" ? insufficient : invalid).Add($"{symbol}:{baseRes.Reason}");
        continue;
    }

    var start = bars.Count - Window;
    bool InWindow(RsiDivergenceSignal s) => s.ConfirmationDate is { } d && d >= bars[Math.Max(0, start)].Date;
    foreach (var (name, res) in results)
    {
        if (!res.Available) continue;
        var c = variantTotals[name];
        foreach (var s in res.Signals.Where(InWindow)) c.Add(s);
        foreach (var s in res.Signals.Where(x => x.State == RsiDivergenceState.Pending)) c.Pending++;
    }

    var confirmedInWindow = baseRes.Signals.Where(InWindow).ToList();
    foreach (var s in confirmedInWindow)
    {
        var pi = bars.ToList().FindIndex(b => b.Date == s.Pivot2Date);
        var ci = bars.ToList().FindIndex(b => b.Date == s.ConfirmationDate);
        delays.Add(ci - pi);
        calendarDelays.Add(s.ConfirmationDate!.Value.DayNumber - s.Pivot2Date.DayNumber);
    }

    // Point-in-time replay on the most recent sessions: prefix results must equal the full-series results known by that date.
    for (var k = bars.Count - 120; k < bars.Count; k += 4)
    {
        if (k < 60) continue;
        var prefix = RsiDivergenceDetector.Detect(bars.Take(k + 1).ToList());
        if (!prefix.Available) continue;
        var asOf = bars[k].Date;
        var a = prefix.Signals.Where(s => s.ConfirmationDate is not null).Select(s => s.Id).OrderBy(x => x).ToList();
        var b2 = baseRes.Signals.Where(s => s.ConfirmationDate is { } d && d <= asOf).Select(s => s.Id).OrderBy(x => x).ToList();
        replayChecks++;
        if (!a.SequenceEqual(b2)) lookAheadViolations++;
    }

    // Legacy detector replayed point-in-time on the same window.
    var closes = bars.Select(b => b.Close).ToList();
    var legacy = new List<string>();
    for (var k = Math.Max(60, start); k < bars.Count; k++)
    {
        var c = closes.Take(k + 1).ToList();
        var r = RsiScannerService.CalculateRsiSeries(c, 14);
        legacy.Add(r.Count < 3 ? "None" : RsiScannerService.DetectRsiDivergence(c, r, highs.Take(k + 1).ToList(), lows.Take(k + 1).ToList()));
    }
    var legacyEpisodes = new List<(string Dir, DateOnly Start)>();
    for (var i = 0; i < legacy.Count; i++)
        if (legacy[i] != "None" && (i == 0 || legacy[i - 1] != legacy[i]))
            legacyEpisodes.Add((legacy[i], bars[Math.Max(60, start) + i].Date));
    var legacyDates = legacy.Select((v, i) => (v, d: bars[Math.Max(60, start) + i].Date)).Where(x => x.v != "None").ToList();
    var matched = confirmedInWindow.Count(s => legacyDates.Any(l => l.v == s.Direction.ToString()
        && l.d >= s.Pivot2Date && l.d <= s.ConfirmationDate!.Value.AddDays(7)));

    var market = symbol.EndsWith(".NE") ? "CDR" : symbol.EndsWith(".TO") || symbol.EndsWith(".V") || symbol.EndsWith(".CN") ? "CA" : "US";
    perSymbol.Add(new(symbol, market, meta, bars.Count, confirmedInWindow.Count(s => s.Direction == RsiDivergenceDirection.Bullish),
        confirmedInWindow.Count(s => s.Direction == RsiDivergenceDirection.Bearish),
        baseRes.Signals.Count(s => s.State == RsiDivergenceState.Pending), legacyEpisodes.Count, legacyDates.Count, matched,
        confirmedInWindow.Count - matched));
    foreach (var s in confirmedInWindow.OrderByDescending(x => x.ConfirmationDate).Take(1))
        examples.Add(new { symbol, market, meta, s.Direction, s.State, s.Pivot1Date, s.Pivot1Close, s.Pivot1Rsi, s.Pivot2Date, s.Pivot2Close, s.Pivot2Rsi,
            s.ConfirmationDate, s.Separation, PriceDiffPct = Math.Round(s.PriceDiffPct * 100, 2), RsiDiff = Math.Round(s.RsiDiff, 1), s.InZone });
}

static double Median(List<int> v) => v.Count == 0 ? 0 : v.OrderBy(x => x).ElementAt(v.Count / 2);
var n = perSymbol.Count;
var summary = new
{
    symbolsRequested = symbols.Count,
    analysed = n,
    fetchFailures = fetchFail,
    insufficientHistory = insufficient,
    invalidBars = invalid,
    windowSessions = Window,
    variants = variantTotals.ToDictionary(k => k.Key, k => new { bullish = k.Value.Bull, bearish = k.Value.Bear, total = k.Value.Bull + k.Value.Bear,
        confirmed = k.Value.Confirmed, invalidated = k.Value.Invalidated, expired = k.Value.Expired, inZone = k.Value.InZone, pendingNow = k.Value.Pending }),
    legacy = new { episodes = perSymbol.Sum(p => p.LegacyEpisodes), activeSymbolDays = perSymbol.Sum(p => p.LegacyDays),
        symbolsWithAny = perSymbol.Count(p => p.LegacyEpisodes > 0) },
    newConfirmedMatchedByLegacy = perSymbol.Sum(p => p.Matched),
    newConfirmedNotInLegacy = perSymbol.Sum(p => p.NewOnly),
    symbolsWithBaselineSignal = perSymbol.Count(p => p.Bull + p.Bear > 0),
    maxBaselineSignalsOneSymbol = perSymbol.Count == 0 ? 0 : perSymbol.Max(p => p.Bull + p.Bear),
    signalsPerSymbolYear = n == 0 ? 0 : Math.Round(perSymbol.Sum(p => p.Bull + p.Bear) / (double)n, 2),
    delaySessionsMedian = Median(delays), delaySessionsMax = delays.Count == 0 ? 0 : delays.Max(),
    delayCalendarDaysMedian = Median(calendarDelays), delayCalendarDaysMax = calendarDelays.Count == 0 ? 0 : calendarDelays.Max(),
    pointInTimeReplayChecks = replayChecks,
    lookAheadViolations,
    byMarket = perSymbol.GroupBy(p => p.Market).ToDictionary(g => g.Key, g => new { symbols = g.Count(), bull = g.Sum(x => x.Bull), bear = g.Sum(x => x.Bear) }),
    cdrResults = perSymbol.Where(p => p.Market == "CDR").ToList(),
    examples = examples.Take(14),
    perSymbol,
};
File.WriteAllText(outPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"analysed {n}/{symbols.Count}; fetch failures {fetchFail.Count}; insufficient {insufficient.Count}; invalid {invalid.Count}; lookAheadViolations {lookAheadViolations}/{replayChecks}");
return;

async Task<(List<DivergenceBar>, List<decimal>, List<decimal>, string)?> FetchAsync(string symbol)
{
    try
    {
        using var resp = await http.GetAsync($"v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&range=2y");
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var res = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
        var m = res.GetProperty("meta");
        var metaText = $"{m.GetProperty("currency").GetString()}/{m.GetProperty("exchangeName").GetString()}/{m.GetProperty("instrumentType").GetString()}";
        var ts = res.GetProperty("timestamp");
        var q = res.GetProperty("indicators").GetProperty("quote")[0];
        var cl = q.GetProperty("close"); var hi = q.GetProperty("high"); var lo = q.GetProperty("low");
        var lastCompleted = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor(symbol));
        var bars = new List<DivergenceBar>(); var hs = new List<decimal>(); var ls = new List<decimal>();
        for (var i = 0; i < ts.GetArrayLength(); i++)
        {
            if (cl[i].ValueKind != JsonValueKind.Number || hi[i].ValueKind != JsonValueKind.Number || lo[i].ValueKind != JsonValueKind.Number) continue;
            var d = TradingCalendar.TorontoDate(DateTimeOffset.FromUnixTimeSeconds(ts[i].GetInt64()).UtcDateTime);
            if (d > lastCompleted) continue;
            bars.Add(new(d, cl[i].GetDecimal())); hs.Add(hi[i].GetDecimal()); ls.Add(lo[i].GetDecimal());
        }
        return (bars, hs, ls, metaText);
    }
    catch { return null; }
}

sealed class Counts
{
    public int Bull, Bear, Confirmed, Invalidated, Expired, InZone, Pending;
    public void Add(RsiDivergenceSignal s)
    {
        if (s.Direction == RsiDivergenceDirection.Bullish) Bull++; else Bear++;
        if (s.State == RsiDivergenceState.Confirmed) Confirmed++;
        if (s.State == RsiDivergenceState.Invalidated) Invalidated++;
        if (s.State == RsiDivergenceState.Expired) Expired++;
        if (s.InZone) InZone++;
    }
}

sealed record SymbolRow(string Symbol, string Market, string Meta, int Bars, int Bull, int Bear, int Pending, int LegacyEpisodes, int LegacyDays, int Matched, int NewOnly);
