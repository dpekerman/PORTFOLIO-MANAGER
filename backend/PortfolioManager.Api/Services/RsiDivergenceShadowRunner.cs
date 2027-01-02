using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using PortfolioManager.Api.Services.FinalAction;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Config section <c>RsiDivergence</c>. <see cref="ShadowEnabled"/> defaults to FALSE and must only be switched on for an
/// isolated, explicitly configured test run (e.g. environment variable <c>RsiDivergence__ShadowEnabled=true</c>).
/// </summary>
public sealed class RsiDivergenceShadowOptions
{
    public bool ShadowEnabled { get; set; }
    /// <summary>
    /// <c>RsiDivergence:PublishEnabled</c> (default FALSE): lets the EOD run persist RSI-DIV-1 Technical Events to SignalAuditEvents and
    /// lets the evidence endpoint expose them. Independent of <see cref="ShadowEnabled"/>. With false there are no RSI divergence database writes.
    /// </summary>
    public bool PublishEnabled { get; set; }
    /// <summary>Output directory; default is <c>artifacts\rsi-divergence-shadow</c> at the repository root (two levels above the API content root).</summary>
    public string? OutputDirectory { get; set; }
    /// <summary>Session report files kept (oldest deleted).</summary>
    public int RetentionFiles { get; set; } = 40;
    public int MaxReportBytes { get; set; } = 512 * 1024;
    public int MaxLedgerEvents { get; set; } = 5000;
    /// <summary>Terminal episodes older than this many days are dropped from the file ledger.</summary>
    public int TerminalRetentionDays { get; set; } = 120;
}

public sealed record ShadowRunSummary(
    bool Ran, string? SkippedReason, DateOnly? Session, int Requested, int Evaluated, int Unavailable,
    int Created, int Updated, int Duplicates, double DurationMs, string? ReportPath)
{
    public static ShadowRunSummary Skipped(string reason) => new(false, reason, null, 0, 0, 0, 0, 0, 0, 0, null);
}

public interface IRsiDivergenceShadowRunner
{
    bool Enabled { get; }
    Task<ShadowRunSummary> RunAsync(FinalActionEvaluation evaluation, bool evaluationComplete, DateTime nowUtc, CancellationToken ct = default);
}

/// <summary>
/// Read-only, non-publishing EOD shadow step. It reuses the scans of the Final Action evaluation that the EOD run already
/// performed (<see cref="Models.RsiScanResult.DailyCloseHistory"/>), so it makes no provider request, and it writes only local
/// files: it never touches the database, Signal Tracker, notifications or any trading decision.
/// Scope: open portfolio holdings. Output never contains account identifiers, credentials or position values.
/// </summary>
public sealed class RsiDivergenceShadowRunner(RsiDivergenceShadowOptions options, IHostEnvironment environment, ILogger<RsiDivergenceShadowRunner> logger)
    : IRsiDivergenceShadowRunner
{
    public const string Schema = "rsi-div-shadow-1";
    private const string ReportPrefix = "rsi-divergence-shadow-";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public bool Enabled => options.ShadowEnabled;

    public async Task<ShadowRunSummary> RunAsync(FinalActionEvaluation evaluation, bool evaluationComplete, DateTime nowUtc, CancellationToken ct = default)
    {
        if (!Enabled) return ShadowRunSummary.Skipped("Disabled");
        if (!evaluationComplete) return ShadowRunSummary.Skipped("EvaluationIncomplete");
        var sw = Stopwatch.StartNew();

        var dir = ResolveDirectory();
        Directory.CreateDirectory(dir);

        var health = evaluation.Snapshot.Portfolio
            .Where(r => !string.IsNullOrWhiteSpace(r.Symbol))
            .GroupBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().EvidenceHealth, StringComparer.OrdinalIgnoreCase);

        var plan = new List<(string Symbol, ShadowListing? Listing, DateOnly Expected, string? Reason)>();
        foreach (var symbol in health.Keys.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            var expected = TradingCalendar.LastCompletedSession(nowUtc, TradingCalendar.ExchangeFor(symbol, null));
            if (!evaluation.Scans.TryGetValue(symbol, out var scan)) { plan.Add((symbol, null, expected, "NoScan")); continue; }
            if (scan.DailyCloseHistory is not { Count: > 0 } bars) { plan.Add((symbol, null, expected, "NoHistory")); continue; }
            if (scan.TradingDate != expected) { plan.Add((symbol, null, expected, "ScanNotForLastCompletedSession")); continue; }
            var analysis = string.IsNullOrWhiteSpace(scan.AnalysisTicker) ? scan.Symbol : scan.AnalysisTicker;
            var currency = string.IsNullOrWhiteSpace(scan.AnalysisCurrency) ? null : scan.AnalysisCurrency;
            plan.Add((symbol, new ShadowListing(scan.Symbol, analysis, currency, scan.UsesUnderlyingSecurity, bars), expected, null));
        }
        var evaluable = plan.Where(p => p.Listing is not null).ToList();
        if (evaluable.Count == 0) return ShadowRunSummary.Skipped("NothingToEvaluate");
        var session = evaluable.Max(p => p.Expected);

        var baseline = LoadOrCreateBaseline(dir, evaluable.Min(p => p.Expected), nowUtc);
        var ledger = new RsiDivergenceShadowLedger(baseline);
        var statePath = Path.Combine(dir, "ledger.json");
        if (File.Exists(statePath))
        {
            try { ledger.Restore(JsonSerializer.Deserialize<ShadowLedgerState>(await File.ReadAllTextAsync(statePath, ct), Json)!); }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                logger.LogWarning(ex, "[RsiDivergenceShadow] Ledger file unreadable; it is kept as .corrupt and a new one started.");
                File.Move(statePath, statePath + ".corrupt", overwrite: true);
            }
        }

        int created = 0, updated = 0, duplicates = 0, ignored = 0;
        var createdKeys = new HashSet<string>();
        var listings = new List<ListingRow>();
        var perListingMs = new List<double>();
        var evaluationEvents = new List<ProposedTechnicalEvent>();
        foreach (var p in plan)
        {
            if (p.Listing is null)
            {
                listings.Add(new ListingRow(p.Symbol, null, null, "Unavailable", p.Reason, health[p.Symbol], p.Expected, null));
                continue;
            }
            var t = Stopwatch.StartNew();
            var eval = Evaluate(p.Listing, p.Expected, null, nowUtc);
            t.Stop();
            perListingMs.Add(t.Elapsed.TotalMilliseconds);
            listings.Add(new ListingRow(p.Listing.Symbol, p.Listing.AnalysisSymbol, p.Listing.Currency, eval.Available ? "Evaluated" : "Unavailable",
                eval.Reason, health[p.Symbol], p.Expected, p.Listing.Bars.Count));
            var r = ledger.Apply(eval);
            created += r.Created; updated += r.LifecycleUpdated; duplicates += r.Duplicates; ignored += r.Ignored;
            foreach (var k in r.CreatedKeys) createdKeys.Add(k);
            evaluationEvents.AddRange(eval.Events);
        }

        ledger.Prune(session.AddDays(-options.TerminalRetentionDays), options.MaxLedgerEvents);
        WriteAtomic(statePath, JsonSerializer.Serialize(ledger.ExportState(), Json));

        var reportPath = Path.Combine(dir, $"{ReportPrefix}{session:yyyy-MM-dd}.json");
        var (firstEvaluated, runCount) = ReadPreviousRun(reportPath, nowUtc);
        var recentCutoff = session.AddDays(-30);
        var events = ledger.Events
            .Where(e => e.Status == "Active" || (e.EpisodeEndedDate ?? e.ConfirmedSessionDate) >= recentCutoff)
            .OrderBy(e => e.Symbol).ThenBy(e => e.ConfirmedSessionDate).ThenBy(e => e.TechnicalDirection).ToList();
        sw.Stop();


        var report = BuildReport(session, nowUtc, firstEvaluated, runCount + 1, baseline, plan.Count, listings, events, createdKeys,
            evaluationEvents, ledger, created, updated, duplicates, ignored, sw.Elapsed.TotalMilliseconds, perListingMs);
        var text = JsonSerializer.Serialize(report, Json);
        if (Utf8Bytes(text) > options.MaxReportBytes)
        {
            var kept = events.Where(e => e.Status == "Active").Concat(events.Where(e => e.Status != "Active").OrderByDescending(e => e.ConfirmedSessionDate)).ToList();
            while (kept.Count > 0 && Utf8Bytes(text) > options.MaxReportBytes)
            {
                kept = kept.Take(kept.Count / 2).ToList();
                text = JsonSerializer.Serialize(BuildReport(session, nowUtc, firstEvaluated, runCount + 1, baseline, plan.Count, listings, kept, createdKeys,
                    evaluationEvents, ledger, created, updated, duplicates, ignored, sw.Elapsed.TotalMilliseconds, perListingMs, truncated: true), Json);
            }
        }
        WriteAtomic(reportPath, text);
        ApplyRetention(dir);

        var unavailableCount = listings.Count(l => l.State == "Unavailable");
        logger.LogInformation("[RsiDivergenceShadow] Session {Session}: {Evaluated}/{Requested} listings evaluated, {Created} new, {Updated} lifecycle updates, {Duplicates} duplicates ignored, {Ms:0.0} ms (file-only; nothing published).",
            session, plan.Count - unavailableCount, plan.Count, created, updated, duplicates, sw.Elapsed.TotalMilliseconds);
        return new ShadowRunSummary(true, null, session, plan.Count, plan.Count - unavailableCount, unavailableCount, created, updated, duplicates,
            sw.Elapsed.TotalMilliseconds, reportPath);
    }

    private sealed record ListingRow(string Symbol, string? AnalysisSymbol, string? Currency, string State, string? Reason, string? EvidenceHealth, DateOnly? AsOfSession, int? Bars);

    private object BuildReport(DateOnly session, DateTime nowUtc, DateTime firstEvaluated, int runCount, DateOnly baseline, int requested,
        List<ListingRow> listings, IReadOnlyCollection<ProposedTechnicalEvent> events, HashSet<string> createdKeys,
        List<ProposedTechnicalEvent> evaluationEvents, RsiDivergenceShadowLedger ledger,
        int created, int updated, int duplicates, int ignored, double durationMs, List<double> perListingMs, bool truncated = false) => new
    {
        schema = Schema,
        policy = RsiDivergenceDetector.PolicyVersion,
        mode = "SHADOW_FILE_ONLY",
        published = false,
        scope = "Portfolio",
        session,
        evaluatedAtUtc = nowUtc,
        firstEvaluatedAtUtc = firstEvaluated,
        runCount,
        baselineSession = baseline,
        durationMs = Math.Round(durationMs, 2),
        meanListingMs = Math.Round(perListingMs.DefaultIfEmpty().Average(), 3),
        providerRequests = 0,
        databaseWrites = 0,
        listingsRequested = requested,
        listings,
        diagnostics = new
        {
            createdThisRun = created,
            lifecycleUpdatesThisRun = updated,
            duplicatesIgnored = duplicates,
            baselineSkipped = ignored,
            duplicateEpisodeKeysInRun = evaluationEvents.GroupBy(e => e.EpisodeKey).Count(g => g.Select(x => x.Symbol).Distinct().Count() > 1),
            supersededEpisodes = ledger.Events.Count(e => e.SupersededByEpisodeKey is not null),
            openIdentityViolations = ledger.OpenIdentityViolations(),
            lateCaptures = ledger.Events.Count(e => e.CaptureLagSessions > 0),
            newOnThisSession = ledger.Events.Count(e => e.ConfirmedSessionDate == session),
            truncated,
        },
        events = events.Select(e => new
        {
            e.Symbol, e.AnalysisSymbol, e.Currency, e.RecordKind, e.TechnicalDirection, e.IsActionable,
            e.SignalType, e.Direction, e.SignalDate, e.ConfirmedSessionDate, e.Pivot1Date, e.Pivot2Date,
            e.CapturedAtUtc, e.CaptureLagSessions, e.Origin, e.RuleVersion, e.EpisodeKey,
            e.Status, e.StatusReason, e.EpisodeEndedDate, e.SupersededByEpisodeKey, e.SignalPrice,
            newThisRun = createdKeys.Contains(e.EpisodeKey), context = JsonSerializer.Deserialize<JsonElement>(e.ContextJson),
        }).ToList(),
    };

    private string ResolveDirectory()
    {
        if (!string.IsNullOrWhiteSpace(options.OutputDirectory)) return Path.GetFullPath(options.OutputDirectory);
        return Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", "artifacts", "rsi-divergence-shadow"));
    }

    private static DateOnly LoadOrCreateBaseline(string dir, DateOnly firstSession, DateTime nowUtc)
    {
        var path = Path.Combine(dir, "baseline.json");
        if (File.Exists(path))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return DateOnly.Parse(doc.RootElement.GetProperty("firstSession").GetString()!);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or IOException) { /* recreated below */ }
        }
        WriteAtomic(path, JsonSerializer.Serialize(new { firstSession = firstSession.ToString("yyyy-MM-dd"), createdAtUtc = nowUtc,
            note = "Divergences confirmed before this session are baseline history and are never proposed as events." }, Json));
        return firstSession;
    }

    private static (DateTime First, int Runs) ReadPreviousRun(string reportPath, DateTime nowUtc)
    {
        if (!File.Exists(reportPath)) return (nowUtc, 0);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(reportPath));
            return (doc.RootElement.GetProperty("firstEvaluatedAtUtc").GetDateTime(), doc.RootElement.GetProperty("runCount").GetInt32());
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or IOException) { return (nowUtc, 0); }
    }

    private void ApplyRetention(string dir)
    {
        var files = Directory.GetFiles(dir, ReportPrefix + "*.json").OrderByDescending(f => f, StringComparer.Ordinal).ToList();
        foreach (var old in files.Skip(Math.Max(1, options.RetentionFiles)))
            try { File.Delete(old); } catch (IOException) { /* best effort */ }
    }

    private static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    private static int Utf8Bytes(string s) => System.Text.Encoding.UTF8.GetByteCount(s);
}
