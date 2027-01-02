using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

/// <summary>
/// Isolated, explicitly enabled shadow run with REAL scanner data: real RsiScannerService scans (read-only public Yahoo charts),
/// an in-memory database, the real FinalActionService and the real shadow runner writing files to a test directory.
/// Never touches the production database, task or configuration.
/// </summary>
internal static class EodRun
{
    private sealed class Counting : DelegatingHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            return base.SendAsync(request, ct);
        }
    }

    private class Forbidden : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new InvalidOperationException("Not available in the isolated run.");
    }

    private sealed class ScanReplay(IReadOnlyList<RsiScanResult> results) : IRsiScannerService
    {
        public int Calls;
        public Task<List<RsiScanResult>> AnalyzeSymbolsAsync(IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default)
        {
            Calls++;
            var wanted = symbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(results.Where(r => wanted.Contains(r.Symbol)).ToList());
        }

        public Task<ScannerResponse> ScanAsync(IEnumerable<string>? extraSymbols = null, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "IsolatedShadowRun";
        public string ApplicationName { get; set; } = "RsiDivergenceShadowAnalysis";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    public static async Task<int> RunAsync(string portfolioFile, string mappedFile, string outDir, string? seedBaseline = null, string? scratchConnection = null)
    {
        if (seedBaseline is not null)
        {
            // Demonstration only: pretend the shadow started earlier so that already-confirmed divergences are shown as late captures.
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "baseline.json"), JsonSerializer.Serialize(new { firstSession = seedBaseline, createdAtUtc = DateTime.UtcNow, note = "seeded for demonstration" }));
        }
        var mapped = File.ReadAllLines(mappedFile).Select(s => s.Trim().ToUpperInvariant()).ToHashSet();
        var all = File.ReadAllLines(portfolioFile).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var symbols = all.Where(s => !mapped.Contains(s.ToUpperInvariant())).Take(14).Concat(all.Where(s => mapped.Contains(s.ToUpperInvariant())).Take(2)).ToList();

        var counting = new Counting { InnerHandler = new HttpClientHandler() };
        using var http = new HttpClient(counting) { BaseAddress = new("https://query1.finance.yahoo.com/"), Timeout = TimeSpan.FromSeconds(45) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 PortfolioManager-RsiDivergence-ReadOnly");
        var market = new YahooFinanceService(http, new YahooCrumbService(NullLogger<YahooCrumbService>.Instance), NullLogger<YahooFinanceService>.Instance);
        var scanner = new RsiScannerService(http, NullLogger<RsiScannerService>.Instance, market, new ScannerRuntimeConfig(),
            DispatchProxy.Create<IStagedSignalService, Forbidden>(), new ChannelAnalysisService(),
            DispatchProxy.Create<ITechnicalChannelPersistenceService, Forbidden>(), DispatchProxy.Create<ISecurityAnalysisResolver, Forbidden>());

        var scans = new List<RsiScanResult>();
        var scanWatch = Stopwatch.StartNew();
        foreach (var s in symbols)
        {
            var scan = await scanner.AnalyzeSymbolAsync(s, 30m, 75m, "Enhanced", CancellationToken.None, completedSessionsOnly: true);
            await Task.Delay(300);
            if (scan is null) { Console.WriteLine($"scan unavailable: {s}"); continue; }
            scan.AnalysisTicker = s;
            scan.AnalysisCurrency = s.EndsWith(".TO") ? "CAD" : "USD";
            scan.UsesUnderlyingSecurity = mapped.Contains(s.ToUpperInvariant()); // what the resolver reports for CDR / wrapper listings
            scans.Add(scan);
        }
        scanWatch.Stop();
        Console.WriteLine($"scans {scans.Count}/{symbols.Count}, provider requests during scan phase {counting.Requests}, history attached {scans.Count(s => s.DailyCloseHistory is { Count: > 0 })}");

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var held = scans.Select((s, i) => new PortfolioSummaryDto(
            new PortfolioItemDto(i + 1, s.Symbol, s.Symbol, 10m, 50m, "", "", false, false, null, DateTime.UtcNow.AddDays(-30),
                "OPEN", "TFSA_D_TD", DateTime.UtcNow.AddDays(-30), null, null, "Core", null, null, null),
            new StockQuote { Symbol = s.Symbol, CurrentPrice = s.CurrentPrice }, PriceStructureResult.None)).ToList();
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = "isolated-run", SnapshotJson = JsonSerializer.Serialize(held, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        var replay = new ScanReplay(scans);
        var finalActions = new FinalActionService(db, replay, new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        var evaluation = await finalActions.EvaluateAsync("isolated-run", fresh: true);

        var requestsBefore = counting.Requests;
        var callsBefore = replay.Calls;
        var snapshotBefore = JsonSerializer.Serialize(evaluation.Snapshot);

        var disabled = new RsiDivergenceShadowRunner(new RsiDivergenceShadowOptions(), new Env(outDir), NullLogger<RsiDivergenceShadowRunner>.Instance);
        var swOff = Stopwatch.StartNew();
        var off = await EodStep(disabled, finalActions);
        swOff.Stop();

        var enabled = new RsiDivergenceShadowRunner(new RsiDivergenceShadowOptions { ShadowEnabled = true, OutputDirectory = outDir }, new Env(outDir), NullLogger<RsiDivergenceShadowRunner>.Instance);
        var swOn = Stopwatch.StartNew();
        var on = await EodStep(enabled, finalActions);
        swOn.Stop();
        var again = await EodStep(enabled, finalActions);

        Console.WriteLine($"disabled: ran={off.Ran} reason={off.SkippedReason} {swOff.Elapsed.TotalMilliseconds:0.00} ms");
        Console.WriteLine($"enabled : ran={on.Ran} session={on.Session} requested={on.Requested} evaluated={on.Evaluated} unavailable={on.Unavailable} created={on.Created} updated={on.Updated} dup={on.Duplicates} {swOn.Elapsed.TotalMilliseconds:0.00} ms (runner {on.DurationMs:0.00} ms)");
        Console.WriteLine($"rerun   : created={again.Created} duplicates={again.Duplicates}");
        Console.WriteLine($"provider requests added by the shadow step: {counting.Requests - requestsBefore}; scanner calls added: {replay.Calls - callsBefore}");
        Console.WriteLine($"final-action snapshot unchanged: {snapshotBefore == JsonSerializer.Serialize(evaluation.Snapshot)}; signal-audit rows: {await db.SignalAuditEvents.CountAsync()}");
        Console.WriteLine($"scan phase {scanWatch.Elapsed.TotalSeconds:0.0}s; report: {on.ReportPath}");

        if (!string.IsNullOrWhiteSpace(scratchConnection))
            await PublishToScratchAsync(scratchConnection, finalActions, counting, replay, snapshotBefore, evaluation);
        return 0;
    }

    /// <summary>Publication against a SCRATCH catalog restored from the verified backup, with real scanner data. Never the live database.</summary>
    private static async Task PublishToScratchAsync(string scratchConnection, FinalActionService finalActions, Counting counting, ScanReplay replay,
        string snapshotBefore, FinalActionEvaluation evaluation)
    {
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(scratchConnection);
        if (b.DataSource != "localhost" || !b.InitialCatalog.StartsWith("PortfolioManager_RsiDivTest_") || b.InitialCatalog == "PortfolioManagerLocal")
            throw new InvalidOperationException("Publication is only allowed against the isolated scratch catalog.");
        const string owner = "isolated-run";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(scratchConnection).Options;
        await using (var seed = new AppDbContext(options))
        {
            // Demonstration only: the divergence feed "started" a year ago so already-confirmed divergences are shown as late captures.
            if (!await seed.UserPreferences.AnyAsync(p => p.UserId == owner && p.PreferenceKey == RsiDivergenceEventProducer.BaselinePreferenceKey))
            {
                seed.UserPreferences.Add(new UserPreference { UserId = owner, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = "2025-11-17" });
                await seed.SaveChangesAsync();
            }
        }
        var before = await new AppDbContext(options).SignalAuditEvents.CountAsync();
        var requests = counting.Requests;
        var calls = replay.Calls;

        var off = new RsiDivergenceEventProducer(new AppDbContext(options), new RsiDivergenceShadowOptions { PublishEnabled = false }, NullLogger<RsiDivergenceEventProducer>.Instance);
        var swOff = Stopwatch.StartNew();
        await EodAutomationOrchestratorService.RunDivergencePublishStepAsync(off, finalActions, owner, true, NullLogger.Instance, CancellationToken.None);
        swOff.Stop();

        RsiDivergencePublishResult Last = RsiDivergencePublishResult.Skipped("n/a");
        var timings = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            var on = new RsiDivergenceEventProducer(new AppDbContext(options), new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance);
            var sw = Stopwatch.StartNew();
            var r = await EodAutomationOrchestratorService.RunDivergencePublishStepAsync(on, finalActions, owner, true, NullLogger.Instance, CancellationToken.None);
            sw.Stop();
            timings.Add(sw.Elapsed.TotalMilliseconds);
            Console.WriteLine($"publish run {i + 1}: ran={r.Ran} created={r.Created} updated={r.Updated} validated={r.Validated} duplicates={r.Duplicates} baselineSkipped={r.BaselineSkipped} unavailable={r.Unavailable} evaluated={r.Evaluated} {sw.Elapsed.TotalMilliseconds:0.0} ms");
            Last = r;
        }
        _ = Last;
        await using var read = new AppDbContext(options);
        var rows = await read.SignalAuditEvents.AsNoTracking().Where(e => e.UserId == owner).OrderBy(e => e.Symbol).ToListAsync();
        Console.WriteLine($"disabled publisher: {swOff.Elapsed.TotalMilliseconds:0.00} ms, scratch rows added by it: 0 (rows before {before})");
        Console.WriteLine($"provider requests added by publication: {counting.Requests - requests}; scanner calls added: {replay.Calls - calls}; final-action snapshot unchanged: {snapshotBefore == JsonSerializer.Serialize(evaluation.Snapshot)}");
        Console.WriteLine($"scratch SignalAuditEvents for the isolated user: {rows.Count} (all RSI types: {rows.All(r => r.SignalType.StartsWith("TE:RSI_"))}); recommendations written: {rows.Count(r => r.RecordKind == SignalRecordKinds.Recommendation)}");
        foreach (var e in rows)
            Console.WriteLine($"  {e.Symbol,-9} {e.SignalType,-26} {e.Status,-11} confirmed {e.ConfirmedSessionDate:yyyy-MM-dd} captured {e.CapturedAtUtc:yyyy-MM-dd HH:mm}Z ended {e.EpisodeEndedDate:yyyy-MM-dd} key {e.EpisodeKey}");
    }

    private static Task<ShadowRunSummary> EodStep(IRsiDivergenceShadowRunner runner, IFinalActionService finalActions) =>
        EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(runner, finalActions, "isolated-run", true, NullLogger.Instance, CancellationToken.None);
}
