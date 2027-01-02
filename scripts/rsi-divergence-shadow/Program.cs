// Backlog #6 Phases A-C (read-only): invalidation analysis, legacy comparison and portfolio shadow replay.
// Public Yahoo daily charts only. No database writes, no notifications, no event persistence.
// Usage: dotnet run -c Release -- <watchlist.txt> <portfolio.txt> <mapped.txt> <output.json>
using System.Diagnostics;
using System.Text.Json;
using PortfolioManager.Api.Services;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

if (args.Length > 0 && args[0] == "eod-run") return await EodRun.RunAsync(args[1], args[2], args[3], args.Length > 4 && args[4] != "-" ? args[4] : null, args.Length > 5 ? args[5] : null);

var watch = File.ReadAllLines(args[0]).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
var portfolio = File.ReadAllLines(args[1]).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
var mapped = File.ReadAllLines(args[2]).Select(s => s.Trim().ToUpperInvariant()).ToHashSet();
var outPath = args[3];
const int Window = 252;
string[] wrapper = ["CAD HEDGED", "CANADIAN DEPOSITARY RECEIPT", "CDR"];

using var http = new HttpClient { BaseAddress = new("https://query1.finance.yahoo.com/"), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 PortfolioManager-RsiDivergence-ReadOnly");

var universe = watch.Where(s => !s.EndsWith(".NE")).Concat(portfolio).Distinct().ToList();
var data = new Dictionary<string, SymData>();
var fetchFailures = new List<string>();
foreach (var s in universe)
{
    var d = await FetchAsync(s);
    await Task.Delay(300);
    if (d is null) fetchFailures.Add(s); else data[s] = d;
}

// ---------------------------------------------------------------- Phase A + B on the watchlist sample (same 165-symbol basis)
var sample = data.Values.Where(d => watch.Contains(d.Symbol) && RsiDivergenceDetector.Detect(d.Bars).Available).ToList();
var aRows = new List<ARow>();
var legacyRows = new List<LRow>();
var newRows = new List<NRow>();
var legacyMismatch = 0;
var legacyChecks = 0;

foreach (var d in sample)
{
    var bars = d.Bars; var n = bars.Count; var start = Math.Max(0, n - Window);
    var closes = bars.Select(b => b.Close).ToList();
    var rsiFull = RsiScannerService.CalculateRsiSeries(closes, 14);
    var offset = n - rsiFull.Count;
    var res = RsiDivergenceDetector.Detect(bars);
    int Idx(DateOnly dt) => bars.FindIndex(b => b.Date == dt);
    var signals = res.Signals.Where(s => s.ConfirmationDate is not null).ToList();

    // ---- Phase A
    foreach (var s in signals.Where(s => Idx(s.ConfirmationDate!.Value) >= start))
    {
        var conf = Idx(s.ConfirmationDate!.Value);
        var bull = s.Direction == RsiDivergenceDirection.Bullish;
        var end = s.EndDate is { } e ? Idx(e) : -1;
        var lastObs = end > 0 ? end - 1 : Math.Min(n - 1, conf + 20);
        decimal Fav(int j) => bull ? (closes[j] - s.Pivot2Close) / s.Pivot2Close : (s.Pivot2Close - closes[j]) / s.Pivot2Close;
        decimal maxFav = 0m;
        for (var j = conf + 1; j <= lastObs; j++) maxFav = Math.Max(maxFav, Fav(j));
        decimal deepest = 0m;
        for (var j = conf + 1; j <= Math.Min(n - 1, conf + 20); j++) deepest = Math.Max(deepest, -Fav(j));
        aRows.Add(new(d.Symbol, s.Direction.ToString(), s.State.ToString(), conf, end, end > 0 ? end - conf : (int?)null,
            end > 0 && s.State == RsiDivergenceState.Invalidated ? -Fav(end) : null, maxFav, deepest, n - 1 - conf));
    }

    // ---- Phase B: legacy replay (diagnostic copy of the legacy peak logic, verified against the real method)
    var episodes = new Dictionary<(string, int, int), int>();
    var activeDays = 0;
    for (var k = Math.Max(60, start); k < n; k++)
    {
        var rs = rsiFull.GetRange(0, k + 1 - offset);
        var cp = closes.GetRange(0, k + 1);
        var hp = d.Highs.GetRange(0, k + 1);
        var lp = d.Lows.GetRange(0, k + 1);
        var real = RsiScannerService.DetectRsiDivergence(cp, rs, hp, lp);
        var copy = LegacyPair(cp, rs, hp, lp);
        legacyChecks++;
        if ((copy?.Dir ?? "None") != real) legacyMismatch++;
        if (copy is { } c)
        {
            activeDays++;
            episodes.TryAdd((c.Dir, c.First, c.Second), k);
        }
    }
    foreach (var ((dir, f, sIdx), seen) in episodes)
    {
        var bullD = dir == "Bullish";
        var matches = signals.Where(x => (x.Direction == RsiDivergenceDirection.Bullish) == bullD).ToList();
        var exactPair = matches.Any(x => Idx(x.Pivot1Date) == f && Idx(x.Pivot2Date) == sIdx);
        var pivot2Same = matches.Any(x => Idx(x.Pivot2Date) == sIdx);
        var tol = matches.Any(x => Math.Abs(Idx(x.Pivot2Date) - sIdx) <= 3);
        legacyRows.Add(new(d.Symbol, dir, f, sIdx, seen, seen >= start, exactPair, pivot2Same, tol,
            tol ? "matched" : ClassifyLegacy(closes, rsiFull, offset, f, sIdx, bullD), bars[f].Date, bars[sIdx].Date, bars[seen].Date,
            closes[f], closes[sIdx], Rsi(rsiFull, offset, f), Rsi(rsiFull, offset, sIdx)));
    }
    foreach (var s in signals.Where(s => Idx(s.ConfirmationDate!.Value) >= start))
    {
        var bullD = s.Direction == RsiDivergenceDirection.Bullish;
        var p2 = Idx(s.Pivot2Date);
        var matched = episodes.Keys.Any(k => (k.Item1 == "Bullish") == bullD && Math.Abs(k.Item3 - p2) <= 3);
        var legacyZone = bullD ? s.Pivot1Rsi <= 30m && s.Pivot2Rsi <= 30m : s.Pivot1Rsi >= 70m && s.Pivot2Rsi >= 70m;
        newRows.Add(new(d.Symbol, s.Direction.ToString(), matched, s.Separation < 20, !legacyZone, s.Pivot1Date, s.Pivot1Close, s.Pivot1Rsi,
            s.Pivot2Date, s.Pivot2Close, s.Pivot2Rsi, s.ConfirmationDate!.Value, s.State.ToString()));
    }
}

// ---------------------------------------------------------------- Phase C: portfolio shadow replay
var pfRows = new List<object>();
var unavailable = new List<object>();
var allEvents = new List<ProposedTechnicalEvent>();
var evalMs = new List<double>();
var latestMs = new List<double>();
int created = 0, updated = 0, dupFirst = 0, ignoredBaseline = 0, dupSecond = 0, createdSecond = 0, violations = 0;
var pfCovered = new List<string>();
foreach (var sym in portfolio)
{
    if (!data.TryGetValue(sym, out var d)) { unavailable.Add(new { symbol = sym, reason = "FetchFailed" }); continue; }
    var listing = new ShadowListing(sym, sym, d.Currency, mapped.Contains(sym.ToUpperInvariant()) || wrapper.Any(w => d.Name.Contains(w, StringComparison.OrdinalIgnoreCase)), d.Bars);
    var first = Evaluate(listing, d.Bars[^1].Date);
    if (!first.Available) { unavailable.Add(new { symbol = sym, reason = first.Reason }); continue; }
    pfCovered.Add(sym);
    var from = Math.Max(0, d.Bars.Count - Window);
    var ledger = new RsiDivergenceShadowLedger(d.Bars[from].Date);
    for (var k = from; k < d.Bars.Count; k++)
    {
        var sw = Stopwatch.StartNew();
        var ev = Evaluate(listing, d.Bars[k].Date);
        sw.Stop(); evalMs.Add(sw.Elapsed.TotalMilliseconds);
        var r = ledger.Apply(ev);
        created += r.Created; updated += r.LifecycleUpdated; dupFirst += r.Duplicates; ignoredBaseline += r.Ignored;
        ledger.Apply(ev); // duplicate EOD delivery of the same evaluation
    }
    var before = ledger.Events.Count;
    for (var k = from; k < d.Bars.Count; k++)
    {
        var r = ledger.Apply(Evaluate(listing, d.Bars[k].Date)); // second full replay must be a no-op
        createdSecond += r.Created; dupSecond += r.Duplicates;
    }
    violations += ledger.OpenIdentityViolations();
    var sw2 = Stopwatch.StartNew(); Evaluate(listing, d.Bars[^1].Date); sw2.Stop(); latestMs.Add(sw2.Elapsed.TotalMilliseconds);
    allEvents.AddRange(ledger.Events);
    pfRows.Add(new { symbol = sym, events = ledger.Events.Count, afterSecondReplay = ledger.Events.Count - before });
}

// ---------------------------------------------------------------- Summaries
static double Pct(int a, int b) => b == 0 ? 0 : Math.Round(100.0 * a / b, 1);
int Cnt(IEnumerable<ARow> r, Func<ARow, bool> p) => r.Count(p);
var inv = aRows.Where(r => r.State == "Invalidated").ToList();
var exp = aRows.Where(r => r.State == "Expired").ToList();
var act = aRows.Where(r => r.State == "Confirmed").ToList();
var observable = aRows.Where(r => r.SessionsSinceConfirmation >= 20).ToList();
var phaseA = new
{
    rule = "Close-based: after confirmation, the first close strictly beyond the second pivot's close (below for bullish, above for bearish) within 20 sessions invalidates. No tolerance, no intraday extremes.",
    total = aRows.Count, invalidated = inv.Count, expired = exp.Count, stillActive = act.Count,
    fullyObservableSignals = observable.Count,
    invalidatedOfObservablePct = Pct(observable.Count(r => r.State == "Invalidated"), observable.Count),
    byDirection = aRows.GroupBy(r => r.Dir).ToDictionary(g => g.Key, g => new { total = g.Count(), invalidated = g.Count(r => r.State == "Invalidated"), expired = g.Count(r => r.State == "Expired") }),
    sessionsToInvalidation = new
    {
        d1 = Cnt(inv, r => r.SessionsToEnd == 1), d2 = Cnt(inv, r => r.SessionsToEnd == 2), d3 = Cnt(inv, r => r.SessionsToEnd == 3),
        d4to5 = Cnt(inv, r => r.SessionsToEnd is >= 4 and <= 5), d6to10 = Cnt(inv, r => r.SessionsToEnd is >= 6 and <= 10), d11to20 = Cnt(inv, r => r.SessionsToEnd is >= 11 and <= 20),
        median = inv.Count == 0 ? 0 : inv.Select(r => r.SessionsToEnd ?? 0).OrderBy(x => x).ElementAt(inv.Count / 2),
    },
    favourableExcursionBeforeInvalidation = new
    {
        noneOrBelow1pct = Cnt(inv, r => r.MaxFav < 0.01m), from1to3pct = Cnt(inv, r => r.MaxFav is >= 0.01m and < 0.03m),
        from3to5pct = Cnt(inv, r => r.MaxFav is >= 0.03m and < 0.05m), atLeast5pct = Cnt(inv, r => r.MaxFav >= 0.05m),
        expiredAtLeast5pct = Cnt(exp, r => r.MaxFav >= 0.05m), expiredBelow1pct = Cnt(exp, r => r.MaxFav < 0.01m),
    },
    breachDepthAtInvalidationClose = new
    {
        below0_5pct = Cnt(inv, r => (r.BreachAtEnd ?? 0) < 0.005m), from0_5to1pct = Cnt(inv, r => (r.BreachAtEnd ?? 0) is >= 0.005m and < 0.01m),
        from1to2pct = Cnt(inv, r => (r.BreachAtEnd ?? 0) is >= 0.01m and < 0.02m), atLeast2pct = Cnt(inv, r => (r.BreachAtEnd ?? 0) >= 0.02m),
    },
    descriptiveOnly_deepestCloseBeyondPivotWithin20 = new { atLeast1pct = Cnt(aRows, r => r.Deepest >= 0.01m), atLeast2pct = Cnt(aRows, r => r.Deepest >= 0.02m), atLeast3pct = Cnt(aRows, r => r.Deepest >= 0.03m) },
    integrity = new
    {
        invalidatedAtOrBeforeConfirmation = Cnt(inv, r => r.EndIdx <= r.ConfIdx),
        expiredNotExactly20 = Cnt(exp, r => r.SessionsToEnd != 20),
        activeWithTwentyOrMoreSessions = Cnt(act, r => r.SessionsSinceConfirmation >= 20),
    },
};

var lw = legacyRows.Where(r => r.InWindow).ToList();
var nw = newRows;
var phaseB = new
{
    sampleSymbols = sample.Count, windowSessions = Window,
    legacy = new { total = lw.Count, bullish = lw.Count(r => r.Dir == "Bullish"), bearish = lw.Count(r => r.Dir == "Bearish"), activeSymbolDaysNote = "legacy output stays active while its peak pair stays within the last 60 RSI bars" },
    rsiDiv1 = new { total = nw.Count, bullish = nw.Count(r => r.Dir == "Bullish"), bearish = nw.Count(r => r.Dir == "Bearish") },
    legacyCopyMatchesRealMethod = new { checks = legacyChecks, mismatches = legacyMismatch },
    legacyEpisodesMatched = new { exactPivotPair = lw.Count(r => r.ExactPair), samePivot2Bar = lw.Count(r => r.Pivot2Same), within3Bars = lw.Count(r => r.Tolerance) },
    legacyOnly = lw.Count(r => !r.Tolerance),
    rsiDiv1Only = nw.Count(r => !r.Matched),
    rsiDiv1Matched = nw.Count(r => r.Matched),
    legacyOnlyReasons = lw.Where(r => !r.Tolerance).GroupBy(r => r.Reason).ToDictionary(g => g.Key, g => g.Count()),
    rsiDiv1OnlyReasons = new
    {
        spacingBelow20Bars = nw.Count(r => !r.Matched && r.SpacingBelow20),
        pivotRsiOutsideLegacy30_70Zone = nw.Count(r => !r.Matched && r.OutsideLegacyZone),
        both = nw.Count(r => !r.Matched && r.SpacingBelow20 && r.OutsideLegacyZone),
        neither = nw.Count(r => !r.Matched && !r.SpacingBelow20 && !r.OutsideLegacyZone),
    },
    legacyKnownLagBars = 1,
    rsiDiv1KnownLagBars = 3,
    matchedPairs = lw.Where(r => r.Tolerance).Select(r => new { r.Symbol, r.Dir, first = r.FirstDate, second = r.SecondDate, known = r.KnownDate }),
    legacyOnlyExamples = lw.Where(r => !r.Tolerance).GroupBy(r => r.Reason).SelectMany(g => g.Take(2)).Take(8)
        .Select(r => new { r.Symbol, r.Dir, r.Reason, first = r.FirstDate, firstClose = r.FirstClose, firstRsi = Math.Round(r.FirstRsi, 1), second = r.SecondDate, secondClose = r.SecondClose, secondRsi = Math.Round(r.SecondRsi, 1), legacyKnownDate = r.KnownDate }),
    rsiDiv1OnlyExamples = nw.Where(r => !r.Matched).Take(6)
        .Select(r => new { r.Symbol, r.Dir, pivot1 = r.P1Date, p1Close = r.P1Close, p1Rsi = Math.Round(r.P1Rsi, 1), pivot2 = r.P2Date, p2Close = r.P2Close, p2Rsi = Math.Round(r.P2Rsi, 1), confirmed = r.Confirmed, state = r.State }),
};

var perDir = allEvents.GroupBy(e => e.SignalType).ToDictionary(g => g.Key, g => g.Count());
var phaseC = new
{
    portfolioSymbols = portfolio.Count, covered = pfCovered.Count, coveredList = pfCovered, unavailable,
    fetchFailures = fetchFailures.Where(portfolio.Contains).ToList(),
    shadowWindowSessions = Window,
    proposedEvents = allEvents.Count, byType = perDir,
    byStatus = allEvents.GroupBy(e => e.Status).ToDictionary(g => g.Key, g => g.Count()),
    symbolsWithEvents = allEvents.Select(e => e.Symbol).Distinct().Count(),
    supersededEpisodes = allEvents.Count(e => e.SupersededByEpisodeKey is not null),
    createdOnFirstReplay = created, lifecycleUpdates = updated, duplicatesOnFirstReplay = dupFirst, baselineIgnored = ignoredBaseline,
    secondFullReplay = new { created = createdSecond, duplicates = dupSecond },
    openIdentityViolations = violations,
    runtime = new
    {
        evaluations = evalMs.Count, meanMs = Math.Round(evalMs.DefaultIfEmpty().Average(), 3), maxMs = Math.Round(evalMs.DefaultIfEmpty().Max(), 3),
        latestSessionTotalMsForPortfolio = Math.Round(latestMs.Sum(), 2), extraProviderCalls = 0, databaseWrites = 0,
    },
    sampleEvents = allEvents.OrderByDescending(e => e.ConfirmedSessionDate).Take(5),
    perSymbol = pfRows,
};
var report = new { generated = DateTime.UtcNow, universe = universe.Count, fetchFailuresAll = fetchFailures, phaseA, phaseB, phaseC };
File.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
File.WriteAllText(Path.ChangeExtension(outPath, ".events.json"), JsonSerializer.Serialize(allEvents, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"universe {universe.Count}, sample {sample.Count}, A {aRows.Count} signals, legacy {lw.Count}, new {nw.Count}, shadow events {allEvents.Count}, legacy mismatches {legacyMismatch}/{legacyChecks}");
return 0;

static decimal Rsi(List<decimal> r, int offset, int i) => i - offset >= 0 ? r[i - offset] : 0m;

// Diagnostic copy of RsiScannerService.DetectRsiDivergence that also returns the peak pair (checked against the real method above).
static (string Dir, int First, int Second)? LegacyPair(List<decimal> closes, List<decimal> rsi, List<decimal> highs, List<decimal> lows)
{
    const int minBars = 20, maxBars = 60;
    var start = Math.Max(1, rsi.Count - maxBars);
    var count = rsi.Count - start - 1;
    if (count <= 0) return null;
    var peaks = Enumerable.Range(start, count).Where(i => rsi[i] >= 70m && rsi[i] >= rsi[i - 1] && rsi[i] >= rsi[i + 1]).ToList();
    var troughs = Enumerable.Range(start, count).Where(i => rsi[i] <= 30m && rsi[i] <= rsi[i - 1] && rsi[i] <= rsi[i + 1]).ToList();
    var offset = closes.Count - rsi.Count;
    if (peaks.Count >= 2 && peaks[^1] - peaks[^2] >= minBars)
    {
        var f = peaks[^2]; var s = peaks[^1];
        if (highs[s + offset] > highs[f + offset] && rsi[s] < rsi[f]) return ("Bearish", f + offset, s + offset);
    }
    if (troughs.Count >= 2 && troughs[^1] - troughs[^2] >= minBars)
    {
        var f = troughs[^2]; var s = troughs[^1];
        if (lows[s + offset] < lows[f + offset] && rsi[s] > rsi[f]) return ("Bullish", f + offset, s + offset);
    }
    return null;
}

static string ClassifyLegacy(List<decimal> c, List<decimal> rsiFull, int offset, int f, int s, bool bull)
{
    var n = c.Count;
    bool Pivot(int i) { if (i < 3 || i + 3 >= n) return false; for (var k = 1; k <= 3; k++) if (bull ? !(c[i] < c[i - k] && c[i] < c[i + k]) : !(c[i] > c[i - k] && c[i] > c[i + k])) return false; return true; }
    decimal Ext(int i) { var v = Rsi(rsiFull, offset, i - 1); for (var k = i; k <= i + 1; k++) v = bull ? Math.Min(v, Rsi(rsiFull, offset, k)) : Math.Max(v, Rsi(rsiFull, offset, k)); return v; }
    if (s + 3 >= n) return "second peak not yet confirmable (fewer than 3 later bars)";
    if (!Pivot(s)) return "second RSI-peak bar is not a 3-bar close pivot (price/RSI pivot misalignment)";
    if (!Pivot(f)) return "first RSI-peak bar is not a 3-bar close pivot (price/RSI pivot misalignment)";
    if (Enumerable.Range(f + 1, Math.Max(0, s - f - 1)).Any(Pivot)) return "another confirmed pivot lies between the pair (not consecutive)";
    var dirOk = bull ? c[s] < c[f] && Ext(s) > Ext(f) : c[s] > c[f] && Ext(s) < Ext(f);
    if (!dirOk) return "close-based price/RSI divergence not present";
    var priceDiff = Math.Abs(c[s] - c[f]) / c[f]; var rsiDiff = Math.Abs(Ext(s) - Ext(f));
    if (priceDiff < 0.01m || rsiDiff < 3m) return "below minimum magnitude (1% price / 3 RSI points)";
    if (s - f < 5 || s - f > 60) return "pivot spacing outside 5-60";
    return "other";
}

async Task<SymData?> FetchAsync(string symbol)
{
    try
    {
        using var resp = await http.GetAsync($"v8/finance/chart/{Uri.EscapeDataString(symbol)}?interval=1d&range=2y");
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var res = doc.RootElement.GetProperty("chart").GetProperty("result")[0];
        var m = res.GetProperty("meta");
        var name = m.TryGetProperty("longName", out var ln) ? ln.GetString() ?? "" : m.TryGetProperty("shortName", out var sn) ? sn.GetString() ?? "" : "";
        var cur = m.TryGetProperty("currency", out var cu) ? cu.GetString() : null;
        var ts = res.GetProperty("timestamp");
        var q = res.GetProperty("indicators").GetProperty("quote")[0];
        var cl = q.GetProperty("close"); var hi = q.GetProperty("high"); var lo = q.GetProperty("low");
        var lastCompleted = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor(symbol));
        var bars = new List<DivergenceBar>(); var hs = new List<decimal>(); var ls = new List<decimal>();
        for (var i = 0; i < ts.GetArrayLength(); i++)
        {
            if (cl[i].ValueKind != JsonValueKind.Number || hi[i].ValueKind != JsonValueKind.Number || lo[i].ValueKind != JsonValueKind.Number) continue;
            var dt = TradingCalendar.TorontoDate(DateTimeOffset.FromUnixTimeSeconds(ts[i].GetInt64()).UtcDateTime);
            if (dt > lastCompleted) continue;
            bars.Add(new(dt, cl[i].GetDecimal())); hs.Add(hi[i].GetDecimal()); ls.Add(lo[i].GetDecimal());
        }
        return new SymData(symbol, bars, hs, ls, cur, name);
    }
    catch { return null; }
}

sealed record SymData(string Symbol, List<DivergenceBar> Bars, List<decimal> Highs, List<decimal> Lows, string? Currency, string Name);
sealed record ARow(string Symbol, string Dir, string State, int ConfIdx, int EndIdx, int? SessionsToEnd, decimal? BreachAtEnd, decimal MaxFav, decimal Deepest, int SessionsSinceConfirmation);
sealed record LRow(string Symbol, string Dir, int First, int Second, int SeenIdx, bool InWindow, bool ExactPair, bool Pivot2Same, bool Tolerance, string Reason,
    DateOnly FirstDate, DateOnly SecondDate, DateOnly KnownDate, decimal FirstClose, decimal SecondClose, decimal FirstRsi, decimal SecondRsi);
sealed record NRow(string Symbol, string Dir, bool Matched, bool SpacingBelow20, bool OutsideLegacyZone, DateOnly P1Date, decimal P1Close, decimal P1Rsi,
    DateOnly P2Date, decimal P2Close, decimal P2Rsi, DateOnly Confirmed, string State);
