using System.Globalization;
using System.Text;
using System.Text.Json;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

/// <summary>
/// Opt-in, file-only: compares Swing target evidence "52-week high only" (what the stored snapshots allowed) with the full target model
/// (upper channel rail, nearest open gap above, 52-week high) rebuilt point-in-time from Yahoo daily history with the application's own
/// ChannelAnalysisService.Analyze and TradeSetupResolver. Needs PM029_SHADOW_SNAPSHOTS (snap*.json), PM029_BARS (bars.json) and PM029_EXPANDED_OUT.
/// </summary>
public sealed class SwingStructuralStopExpandedShadowTests
{
    private sealed record Row(string Symbol, string Ticker, DateOnly Session, bool Staged, string Reconstruction,
        bool Rail, bool Gap, string? TargetSourceBefore, string? TargetSourceAfter,
        string KindBefore, string KindAfter, string QualityBefore, string QualityAfter,
        decimal? MarketRBefore, decimal? MarketRAfter, decimal? ConsRBefore, decimal? ConsRAfter,
        decimal? StopBefore, decimal? StopAfter, string ReasonsBefore, string ReasonsAfter,
        bool StoredSetupMatches, string StoredSetupDiff);

    [Fact]
    public void ExpandedTargetModel_ComparedWithFiftyTwoWeekHighOnly()
    {
        var folder = Environment.GetEnvironmentVariable("PM029_SHADOW_SNAPSHOTS");
        var barsFile = Environment.GetEnvironmentVariable("PM029_BARS");
        var output = Environment.GetEnvironmentVariable("PM029_EXPANDED_OUT");
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(barsFile) || string.IsNullOrWhiteSpace(output)
            || !Directory.Exists(folder) || !File.Exists(barsFile)) return;

        using var doc = JsonDocument.Parse(File.ReadAllText(barsFile));
        var failed = doc.RootElement.GetProperty("failed").EnumerateArray().Select(e => e.GetString()!).ToList();
        var bars = new Dictionary<string, List<MarketDailyClose>>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.GetProperty("bars").EnumerateObject())
            bars[p.Name] = JsonSerializer.Deserialize<List<MarketDailyClose>>(p.Value.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        var channel = new ChannelAnalysisService();
        var rows = new List<Row>();
        var files = Directory.GetFiles(folder, "snap*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (var file in files)
        {
            var payload = JsonSerializer.Deserialize<OpportunitySnapshotPayload>(File.ReadAllText(file), OpportunityService.Json)!;
            foreach (var record in payload.Records.Where(r => r.Row.RowStatus == "Ok"))
            {
                var row = record.Row;
                var ind = row.Indicators;
                if (ind.Price is not > 0m || row.SetupQuality is null) continue;
                var session = row.Freshness.ExpectedSession;
                var ticker = (row.AnalysisTicker ?? row.Symbol).Trim().ToUpperInvariant();
                var scannedAt = DateTime.SpecifyKind(row.Freshness.ScannedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
                var stored = row.SetupQuality;
                var structure = new SetupQualityCalculator.ConfirmedStructure(
                    stored.ReasonCodes.Where(c => !SetupReasons.Contains(c) && c != "SetupPolicyApprovalRequired").ToList(),
                    stored.Support, stored.SupportSession, stored.Resistance, stored.ResistanceSession);
                RsiScanResult Scan(string direction, decimal rail, decimal? gap) => new()
                {
                    Symbol = row.Symbol, AnalysisTicker = ticker, AnalysisMarket = row.Exchange, AnalysisCurrency = row.Currency ?? "",
                    TradingDate = session, ScannedAt = scannedAt, CurrentPrice = ind.Price!.Value, DailyAtr = ind.Atr ?? 0m,
                    DynamicStopLoss = ind.DynamicStopLoss ?? 0m, Week52High = ind.Week52High ?? 0m,
                    ChannelDirection = direction, UpperRailToday = rail, NearestOpenGapAbove = gap,
                };

                var before = Scan("NONE", 0m, null);
                var reconstruction = "Reconstructed";
                var after = before;
                bool rail = false, gap = false;
                if (!bars.TryGetValue(ticker, out var series)) reconstruction = failed.Contains(ticker) ? "YahooFailed" : "NoHistory";
                else
                {
                    var pit = series.Where(b => b.Date <= session).OrderBy(b => b.Date).ToList();
                    var last = pit.LastOrDefault();
                    if (pit.Count < 30) reconstruction = "InsufficientHistory";
                    else if (last is null || last.Date != session) reconstruction = "NoBarForSession";
                    else if (Math.Abs(last.Close - ind.Price.Value) / ind.Price.Value > 0.005m) reconstruction = "ClosePriceMismatch";
                    else if (pit.Any(b => b.Open <= 0m || b.High <= 0m || b.Low <= 0m)) reconstruction = "IncompleteOhlc";
                    else
                    {
                        var candles = pit.Select(b => new ChannelCandle(b.Date.ToDateTime(TimeOnly.MinValue), b.Open, b.High, b.Low, b.Close)).ToList();
                        var result = channel.Analyze(candles, ind.Atr ?? 0m, ind.Price.Value);
                        rail = result.Direction == ChannelDirection.RISING && result.UpperRailCurrent > 0m;
                        gap = result.NearestOpenGapAbove is > 0m;
                        after = Scan(rail ? "RISING" : "NONE", rail ? result.UpperRailCurrent : 0m, result.NearestOpenGapAbove);
                    }
                }

                var evidence = new StructuralStopEvidence(structure.Support, structure.SupportSession, before.AnalysisCurrency);
                var setupBefore = TradeSetupResolver.Resolve(before, session, evidence);
                var setupAfter = TradeSetupResolver.Resolve(after, session, evidence);
                var qualityBefore = SetupQualityCalculator.Evaluate(before, null, session, scannedAt, true, true, structure);
                var qualityAfter = SetupQualityCalculator.Evaluate(after, null, session, scannedAt, true, true, structure);

                var staged = (ind.DynamicStopLoss ?? 0m) > 0m;
                var matches = true;
                var diff = "";
                if (staged)
                {
                    // Production truth: the stored setup was produced with the real rail/gap. The reconstruction must reproduce it.
                    var s = row.Setup;
                    matches = reconstruction == "Reconstructed" && s.Kind == setupAfter.Kind.ToString() && s.Stop == setupAfter.Stop
                        && s.Target == setupAfter.Target && Close(s.RewardRisk, setupAfter.RewardRisk) && s.TargetSource == setupAfter.TargetSource;
                    if (!matches) diff = $"stored {s.Kind}/{s.Target}/{s.TargetSource} vs rebuilt {setupAfter.Kind}/{setupAfter.Target}/{setupAfter.TargetSource}";
                }
                rows.Add(new Row(row.Symbol, ticker, session, staged, reconstruction, rail, gap, setupBefore.TargetSource, setupAfter.TargetSource,
                    setupBefore.Kind.ToString(), setupAfter.Kind.ToString(), qualityBefore.Status, qualityAfter.Status,
                    setupBefore.RewardRisk, setupAfter.RewardRisk, qualityBefore.ConservativeRewardRisk, qualityAfter.ConservativeRewardRisk,
                    setupBefore.Stop, setupAfter.Stop, string.Join(";", setupBefore.ReasonCodes), string.Join(";", setupAfter.ReasonCodes), matches, diff));
            }
        }

        var sb = new StringBuilder();
        Report(sb, rows, files.Count);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, sb.ToString());
        File.WriteAllLines(Path.ChangeExtension(output, ".csv"), new[] { "symbol,session,staged,reconstruction,rail,gap,targetBefore,targetAfter,kindBefore,kindAfter,qualityBefore,qualityAfter,marketRBefore,marketRAfter,consRBefore,consRAfter" }
            .Concat(rows.Select(r => string.Join(",", r.Symbol, r.Session.ToString("yyyy-MM-dd"), r.Staged, r.Reconstruction, r.Rail, r.Gap, r.TargetSourceBefore, r.TargetSourceAfter,
                r.KindBefore, r.KindAfter, r.QualityBefore, r.QualityAfter, F(r.MarketRBefore), F(r.MarketRAfter), F(r.ConsRBefore), F(r.ConsRAfter)))));

        // Production setups with a staged stop must be reproduced and must not be altered by the structural policy.
        Assert.All(rows.Where(r => r.Staged && r.Reconstruction == "Reconstructed"), r => Assert.True(r.StoredSetupMatches, $"{r.Symbol} {r.Session}: {r.StoredSetupDiff}"));
    }

    private static readonly string[] SetupReasons =
        ["NoValidStop", "DynamicStopMissing", "StopAtOrAboveEntry", "StopOutsideVolatilityBand", "NoStructuralTarget", "MarketSetupUnavailable",
         OpportunityReasons.StructuralStopUnavailable];

    private static bool Close(decimal? a, decimal? b) => a is null || b is null ? a == b : Math.Abs(a.Value - b.Value) < 0.011m;
    private static string F(decimal? v) => v is null ? "" : Math.Round(v.Value, 2).ToString(CultureInfo.InvariantCulture);
    private static string Dist(IEnumerable<string> v) => string.Join(", ", v.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}"));
    private static string Pct(int n, int d) => d == 0 ? "n/a" : $"{n} ({100.0 * n / d:0.#}%)";
    private static string Med(IEnumerable<decimal?> v)
    {
        var l = v.Where(x => x is not null).Select(x => x!.Value).Order().ToList();
        return l.Count == 0 ? "n/a" : F(l[l.Count / 2]);
    }

    private static void Report(StringBuilder sb, List<Row> all, int snapshotFiles)
    {
        var sessions = all.Select(r => r.Session).Distinct().OrderBy(s => s).ToList();
        // snap61 and snap62 are two refreshes of the same 14 Dec session: keep one evaluation per symbol per session.
        var pooled = all.GroupBy(r => (r.Symbol, r.Session)).Select(g => g.Last()).ToList();
        sb.AppendLine("# Swing structural stop - expanded target-model shadow comparison");
        sb.AppendLine();
        sb.AppendLine($"Snapshots read: {snapshotFiles}; distinct sessions: {string.Join(", ", sessions.Select(s => s.ToString("yyyy-MM-dd")))}; evaluations after removing the duplicate 14 Dec refresh: {pooled.Count}.");
        sb.AppendLine("Before = 52-week high only (no rail/gap), After = full model (upper channel rail, nearest open gap above, 52-week high) rebuilt from Yahoo daily bars truncated at each session. Policy pm029-swing-structural-stop-v1 is applied to both.");
        sb.AppendLine();

        sb.AppendLine("## 1. Data reliability");
        sb.AppendLine();
        sb.AppendLine($"- Reconstruction status: {Dist(pooled.Select(r => r.Reconstruction))}");
        var ok = pooled.Where(r => r.Reconstruction == "Reconstructed").ToList();
        sb.AppendLine($"- Reconstructed: {Pct(ok.Count, pooled.Count)}. Rows that are not reconstructed keep the 52-week-high-only result and are excluded from the after-comparison.");
        sb.AppendLine($"- Symbols failing Yahoo after retry: {Pct(pooled.Count(r => r.Reconstruction == "YahooFailed"), pooled.Count)}");
        sb.AppendLine($"- Reconstructed rows with an upper channel rail: {ok.Count(r => r.Rail)}; with an open gap above: {ok.Count(r => r.Gap)}; either: {ok.Count(r => r.Rail || r.Gap)}.");
        sb.AppendLine("- Caveat: Yahoo returns today's revised history, so bars may differ slightly from those the scanner saw; every row is accepted only when the session bar's close is within 0.5 % of the stored price.");
        sb.AppendLine();

        var staged = pooled.Where(r => r.Staged).ToList();
        sb.AppendLine("## 2. Staged RSI setups (must be unchanged)");
        sb.AppendLine();
        var stagedOk = staged.Where(r => r.Reconstruction == "Reconstructed").ToList();
        sb.AppendLine($"- Staged RSI setups: {staged.Count}; reconstructable: {stagedOk.Count}.");
        sb.AppendLine($"- Rebuilt setup equals the stored production setup (kind, stop, target, target source, Market R): {stagedOk.Count(r => r.StoredSetupMatches)} of {stagedOk.Count}. This validates the rail/gap reconstruction against production.");
        foreach (var r in stagedOk.Where(r => !r.StoredSetupMatches)) sb.AppendLine($"  - MISMATCH {r.Symbol} {r.Session:yyyy-MM-dd}: {r.StoredSetupDiff}");
        sb.AppendLine($"- Stop identical before/after the structural policy: {staged.Count(r => r.StopBefore == r.StopAfter)} of {staged.Count}; stop source never replaced: {staged.Count(r => r.StopAfter is null || r.StopAfter > 0m)} (all staged stops are the scanner stops).");
        sb.AppendLine($"- Staged setups whose Setup Quality changes because of the richer target: {staged.Count(r => r.QualityBefore != r.QualityAfter)}.");
        sb.AppendLine();

        var cand = ok.Where(r => !r.Staged).ToList();
        sb.AppendLine("## 3. Structural-stop candidates (no staged stop), reconstructed rows only");
        sb.AppendLine();
        sb.AppendLine($"- Evaluations: {cand.Count}; distinct symbols: {cand.Select(r => r.Symbol).Distinct().Count()}.");
        sb.AppendLine($"- Resolver target source before: {Dist(cand.Select(r => r.TargetSourceBefore ?? "(none)"))}");
        sb.AppendLine($"- Resolver target source after:  {Dist(cand.Select(r => r.TargetSourceAfter ?? "(none)"))}");
        sb.AppendLine($"- Setup kind before: {Dist(cand.Select(r => r.KindBefore))}");
        sb.AppendLine($"- Setup kind after:  {Dist(cand.Select(r => r.KindAfter))}");
        sb.AppendLine($"- Setup Quality before: {Dist(cand.Select(r => r.QualityBefore))}");
        sb.AppendLine($"- Setup Quality after:  {Dist(cand.Select(r => r.QualityAfter))}");
        sb.AppendLine($"- Stop validity: the stop is the confirmed swing low and does not depend on the target; stops identical before/after in {cand.Count(r => r.StopBefore == r.StopAfter)} of {cand.Count}; rejected for the stop band {cand.Count(r => r.ReasonsAfter.Contains("StopOutsideVolatilityBand"))} both before and after {cand.Count(r => r.ReasonsBefore.Contains("StopOutsideVolatilityBand"))}.");
        sb.AppendLine($"- NoStructuralTarget rejections before/after: {cand.Count(r => r.ReasonsBefore.Contains("NoStructuralTarget"))} / {cand.Count(r => r.ReasonsAfter.Contains("NoStructuralTarget"))}.");
        sb.AppendLine($"- Median Market R before/after: {Med(cand.Select(r => r.MarketRBefore))} / {Med(cand.Select(r => r.MarketRAfter))}; median Conservative R before/after: {Med(cand.Select(r => r.ConsRBefore))} / {Med(cand.Select(r => r.ConsRAfter))}.");
        var moved = cand.Where(r => r.TargetSourceBefore != r.TargetSourceAfter || r.MarketRBefore != r.MarketRAfter).ToList();
        sb.AppendLine($"- Rows where the richer model changes the target: {Pct(moved.Count, cand.Count)}; Market R lower: {moved.Count(r => r.MarketRAfter < r.MarketRBefore)}; Conservative R lower: {cand.Count(r => r.ConsRAfter < r.ConsRBefore)}; Conservative R unchanged: {cand.Count(r => r.ConsRAfter == r.ConsRBefore)}.");
        sb.AppendLine($"- Valid setups (Market R >= 1.5) that stop being valid with the richer target: {cand.Count(r => r.KindBefore == "ValidCandidate" && r.KindAfter != "ValidCandidate")}; the reverse: {cand.Count(r => r.KindBefore != "ValidCandidate" && r.KindAfter == "ValidCandidate")}.");
        sb.AppendLine();
        sb.AppendLine("Quality transitions (before -> after): " + string.Join("; ", cand.Where(r => r.QualityBefore != r.QualityAfter).GroupBy(r => $"{r.QualityBefore}->{r.QualityAfter}").OrderByDescending(g => g.Count()).Select(g => $"{g.Key}={g.Count()}")));
        sb.AppendLine();
        sb.AppendLine("Conservative R is capped by confirmed resistance, so it only changes when the richer target falls below that cap.");
        sb.AppendLine();

        sb.AppendLine("## 4. Per session");
        sb.AppendLine();
        sb.AppendLine("| Session | Candidates | Quality before | Quality after | Median Market R before/after | Median Cons. R before/after |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var g in cand.GroupBy(r => r.Session).OrderBy(g => g.Key))
            sb.AppendLine($"| {g.Key:yyyy-MM-dd} | {g.Count()} | {Dist(g.Select(r => r.QualityBefore))} | {Dist(g.Select(r => r.QualityAfter))} | {Med(g.Select(r => r.MarketRBefore))} / {Med(g.Select(r => r.MarketRAfter))} | {Med(g.Select(r => r.ConsRBefore))} / {Med(g.Select(r => r.ConsRAfter))} |");
        sb.AppendLine();

        sb.AppendLine("## 5. Distinct symbols (latest session per symbol)");
        sb.AppendLine();
        var latest = cand.GroupBy(r => r.Symbol).Select(g => g.OrderBy(r => r.Session).Last()).ToList();
        sb.AppendLine($"- Symbols: {latest.Count}; Quality before: {Dist(latest.Select(r => r.QualityBefore))}; after: {Dist(latest.Select(r => r.QualityAfter))}.");
        sb.AppendLine($"- Median Conservative R before/after: {Med(latest.Select(r => r.ConsRBefore))} / {Med(latest.Select(r => r.ConsRAfter))}; Conservative R >= 1.5 before/after: {latest.Count(r => r.ConsRBefore >= 1.5m)} / {latest.Count(r => r.ConsRAfter >= 1.5m)}.");
        sb.AppendLine($"- Symbols whose quality changes in at least one session: {cand.GroupBy(r => r.Symbol).Count(g => g.Any(r => r.QualityBefore != r.QualityAfter))}; in every session: {cand.GroupBy(r => r.Symbol).Count(g => g.All(r => r.QualityBefore != r.QualityAfter))}.");
        sb.AppendLine();
        sb.AppendLine("Repeated sessions: " + string.Join("; ", cand.GroupBy(r => r.Symbol).GroupBy(g => g.Count()).OrderBy(g => g.Key).Select(g => $"{g.Count()} symbols seen in {g.Key} session(s)")));
        sb.AppendLine();

        sb.AppendLine("## 6. AVGO, WDC, ROL");
        sb.AppendLine();
        foreach (var s in new[] { "AVGO", "WDC", "ROL" })
            foreach (var r in pooled.Where(r => r.Symbol == s).OrderBy(r => r.Session))
                sb.AppendLine($"- {s} {r.Session:yyyy-MM-dd}: {r.Reconstruction}; target {r.TargetSourceBefore ?? "none"} -> {r.TargetSourceAfter ?? "none"}; Market R {F(r.MarketRBefore)} -> {F(r.MarketRAfter)}; Cons. R {F(r.ConsRBefore)} -> {F(r.ConsRAfter)}; quality {r.QualityBefore} -> {r.QualityAfter}");
    }
}
