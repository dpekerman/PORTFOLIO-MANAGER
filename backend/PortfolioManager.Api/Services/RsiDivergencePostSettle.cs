using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

/// <summary>
/// The post-settle window of a completed session, using the existing <see cref="TradingCalendar"/> rules only
/// (close + <see cref="TradingCalendar.EvidenceGrace"/> + <see cref="AwaitingDataRetryService.SettleBuffer"/>; early closes, holidays and DST included).
/// </summary>
public sealed record PostSettleWindow(bool Open, DateOnly TargetSession, DateTime SettledAtUtc);

/// <summary>Why a candidate evaluation is, or is not, current enough to publish RSI-DIV-1 Technical Events from.</summary>
public sealed record PostSettleFreshness(
    bool Fresh, string? Reason, DateOnly TargetSession, DateOnly? ActualSession, DateTime ComputedAtUtc,
    int Symbols, int Evaluable, int StaleSession, bool PassComplete)
{
    /// <summary>Up to 12 "SYMBOL:scanSession/expectedSession" pairs, so a stale pass can be explained from the log.</summary>
    public string StaleSample { get; init; } = "";
}

public static class RsiDivergencePostSettle
{
    public const string PublishedSessionPreferenceKey = "rsiDivergence.postSettleSession";

    /// <summary>Largest share of listings whose scan is not for the completed session before the pass is considered stale.</summary>
    public const double MaxStaleFraction = 0.10;

    /// <summary>
    /// Open once the target session (the last completed one) has settled. Before today's session settles the target is still the previous
    /// session, so a restart or a missed pass recovers it, including after the next trading day has begun.
    /// </summary>
    public static PostSettleWindow Window(DateTime utcNow)
    {
        var target = Max(TradingCalendar.LastCompletedSession(utcNow, MarketExchange.Nyse), TradingCalendar.LastCompletedSession(utcNow, MarketExchange.Tsx));
        var settled = SettledAtUtc(target);
        return new PostSettleWindow(utcNow >= settled, target, settled);
    }

    /// <summary>The earliest instant the target session counts as settled on every exchange that traded it.</summary>
    public static DateTime SettledAtUtc(DateOnly session) =>
        new[] { MarketExchange.Nyse, MarketExchange.Tsx }
            .Where(ex => TradingCalendar.IsTradingDay(session, ex))
            .Select(ex => TradingCalendar.SessionCloseUtc(session, ex) + TradingCalendar.EvidenceGrace + AwaitingDataRetryService.SettleBuffer)
            .DefaultIfEmpty(DateTime.MinValue)
            .Max();

    public static bool IsDue(DateTime utcNow, DateOnly? lastPublishedSession)
    {
        var w = Window(utcNow);
        return w.Open && (lastPublishedSession is null || lastPublishedSession < w.TargetSession);
    }

    public static PostSettleFreshness Assess(FinalActionEvaluation evaluation, DateTime utcNow, PostSettleWindow window)
    {
        var plan = RsiDivergenceEvaluationPlan.Build(evaluation, utcNow);
        var evaluable = plan.Count(p => p.Listing is not null);
        var stale = plan.Count(p => p.UnavailableReason == "ScanNotForLastCompletedSession");
        DateOnly? actual = evaluation.Scans.Count == 0 ? null : evaluation.Scans.Values.Max(s => s.TradingDate);
        var passComplete = evaluation.Snapshot.Meta?.PassComplete == true;
        var computedAt = evaluation.Snapshot.ComputedAtUtc;

        string? reason = null;
        if (!passComplete) reason = "EvaluationIncomplete";
        else if (computedAt < window.SettledAtUtc) reason = "EvaluatedBeforeSettle";
        else if (plan.Count == 0 || evaluable == 0) reason = "NoCurrentSessionData";
        else if ((double)stale / plan.Count > MaxStaleFraction) reason = "StaleProviderData";

        var sample = string.Join(",", plan.Where(p => p.UnavailableReason == "ScanNotForLastCompletedSession").Take(12)
            .Select(p => $"{p.Symbol}:{evaluation.Scans[p.Symbol].TradingDate:MM-dd}/{p.Expected:MM-dd}"));
        return new PostSettleFreshness(reason is null, reason, window.TargetSession, actual, computedAt, plan.Count, evaluable, stale, passComplete) { StaleSample = sample };
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a >= b ? a : b;
}

public sealed record PostSettleOutcome(
    string Status, string? Reason, DateOnly TargetSession, bool UsedFreshEvaluation, int SymbolsRequested,
    PostSettleFreshness? Freshness, RsiDivergencePublishResult? Publish, double DurationMs)
{
    public static PostSettleOutcome Skip(string reason, DateOnly target) => new("Skipped", reason, target, false, 0, null, null, 0);
}

public interface IRsiDivergencePostSettlePublisher
{
    bool Enabled { get; }

    /// <summary>The last session a post-settle pass completed, or null.</summary>
    Task<DateOnly?> LastPublishedSessionAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// One post-settle pass. Reuses the cached evaluation only when it passes <see cref="RsiDivergencePostSettle.Assess"/>; otherwise it asks the
    /// Final Action service for one fresh evaluation, and only when <paramref name="allowFreshEvaluation"/> is true.
    /// </summary>
    Task<PostSettleOutcome> RunAsync(string userId, DateTime nowUtc, bool allowFreshEvaluation, CancellationToken ct = default);

    /// <summary>Rebuilds the Automation summary from persisted evidence when a published session has none (for example after a restart). Never scans.</summary>
    Task RecoverSummaryAsync(string userId, DateTime nowUtc, CancellationToken ct = default);
}

public sealed class RsiDivergencePostSettlePublisher(
    AppDbContext db, IFinalActionService finalActions, IRsiDivergenceEventProducer producer, ILogger<RsiDivergencePostSettlePublisher> logger,
    Func<DateTime>? utcClock = null)
    : IRsiDivergencePostSettlePublisher
{
    private readonly Func<DateTime> _clock = utcClock ?? (() => DateTime.UtcNow);
    public bool Enabled => producer.Enabled;

    public async Task<DateOnly?> LastPublishedSessionAsync(string userId, CancellationToken ct = default)
    {
        var value = await db.UserPreferences.AsNoTracking()
            .Where(p => p.UserId == userId && p.PreferenceKey == RsiDivergencePostSettle.PublishedSessionPreferenceKey)
            .Select(p => p.PreferenceValue).FirstOrDefaultAsync(ct);
        return DateOnly.TryParse(value, out var d) ? d : null;
    }

    public async Task RecoverSummaryAsync(string userId, DateTime nowUtc, CancellationToken ct = default)
    {
        if (!producer.Enabled) return;
        if (await LastPublishedSessionAsync(userId, ct) is { } marker)
            await EnsureSummaryAsync(userId, marker, RsiDivergencePostSettle.Window(nowUtc), nowUtc, ct);
    }

    public async Task<PostSettleOutcome> RunAsync(string userId, DateTime nowUtc, bool allowFreshEvaluation, CancellationToken ct = default)
    {
        var window = RsiDivergencePostSettle.Window(nowUtc);
        if (!producer.Enabled) return Done(PostSettleOutcome.Skip("Disabled", window.TargetSession), window);
        if (!window.Open) return Done(PostSettleOutcome.Skip("BeforeSettleWindow", window.TargetSession), window);
        if (await LastPublishedSessionAsync(userId, ct) is { } last && last >= window.TargetSession)
        {
            await EnsureSummaryAsync(userId, last, window, nowUtc, ct);
            return Done(PostSettleOutcome.Skip("AlreadyPublished", window.TargetSession), window);
        }

        var started = System.Diagnostics.Stopwatch.StartNew();
        var evaluation = finalActions.TryGetCachedEvaluation(userId);
        var freshness = evaluation is null ? null : RsiDivergencePostSettle.Assess(evaluation, nowUtc, window);
        var usedFresh = false;
        var requested = 0;

        if (freshness is not { Fresh: true })
        {
            if (!allowFreshEvaluation)
                return Done(PostSettleOutcome.Skip(evaluation is null ? "NoCachedEvaluation" : freshness!.Reason!, window.TargetSession) with { Status = "NeedsFreshEvaluation", Freshness = freshness }, window);
            try
            {
                // Read-only preview evaluation: completed sessions only, no EOD persistence and no change to the Final Action cache.
                evaluation = await finalActions.EvaluatePreviewAsync(userId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "[RsiDivergencePostSettle] Fresh evaluation failed; the next retry window will try again.");
                var failed = PostSettleOutcome.Skip("EvaluationFailed", window.TargetSession) with { UsedFreshEvaluation = true };
                await SaveSummaryAsync(userId, failed, nowUtc, ct);
                return Done(failed, window);
            }
            usedFresh = true;
            requested = evaluation.Scans.Count;
            freshness = RsiDivergencePostSettle.Assess(evaluation, nowUtc, window);
            if (!freshness.Fresh)
            {
                var stale = new PostSettleOutcome("Skipped", freshness.Reason, window.TargetSession, true, requested, freshness, null, started.Elapsed.TotalMilliseconds);
                await SaveSummaryAsync(userId, stale, nowUtc, ct);
                return Done(stale, window);
            }
        }

        // Captured-at is taken once the evaluation has finished, immediately before persistence (a fresh scan can take minutes).
        var persistAtUtc = usedFresh ? _clock() : nowUtc;
        var publish = await producer.PublishAsync(userId, evaluation!, true, persistAtUtc, ct, requireVerifiedBaseline: true);
        var outcome = publish.Ran
            ? new PostSettleOutcome("Published", null, window.TargetSession, usedFresh, requested, freshness, publish, started.Elapsed.TotalMilliseconds)
            : new PostSettleOutcome("Skipped", publish.SkippedReason, window.TargetSession, usedFresh, requested, freshness, publish, started.Elapsed.TotalMilliseconds);
        if (publish.Ran) await RecordSessionAsync(userId, window.TargetSession, persistAtUtc, ct);
        await SaveSummaryAsync(userId, outcome, persistAtUtc, ct);
        return Done(outcome, window);
    }

    /// <summary>
    /// After a restart the session marker says a pass completed, but the Automation card needs the pass's results. The marker alone proves nothing
    /// about the evaluation, so the summary is rebuilt only from evidence the pass itself persisted: recorded divergence events validated after the
    /// session settled. With no such event the summary says so (Unverified) rather than claiming a fresh evaluation. A real summary is never overwritten.
    /// </summary>
    private async Task EnsureSummaryAsync(string userId, DateOnly markerSession, PostSettleWindow window, DateTime nowUtc, CancellationToken ct)
    {
        var pref = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == RsiDivergenceRunSummary.PreferenceKey, ct);
        if (pref is not null)
        {
            try
            {
                var existing = System.Text.Json.JsonSerializer.Deserialize<RsiDivergenceRunSummary>(pref.PreferenceValue, RsiDivergenceEvidenceService.SummaryJson);
                if (existing is not null && existing.TargetSession >= markerSession) return;
            }
            catch (System.Text.Json.JsonException) { /* unreadable: rebuilt below */ }
        }

        var events = await db.SignalAuditEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.RecordKind == SignalRecordKinds.TechnicalEvent
                && (e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey || e.SignalType == SignalTypeCatalog.RsiBearishDivergenceKey))
            .Select(e => new { e.SignalType, e.Status, e.LastValidatedAtUtc })
            .ToListAsync(ct);
        var settledAt = RsiDivergencePostSettle.SettledAtUtc(markerSession);
        var proof = events.Where(e => e.LastValidatedAtUtc is { } v && v >= settledAt).Select(e => e.LastValidatedAtUtc!.Value).ToList();
        var proven = proof.Count > 0;
        var active = events.Where(e => e.Status == SignalStatuses.Active).ToList();

        var summary = new RsiDivergenceRunSummary(
            "Published", proven ? "RecoveredFromEvents" : "RecoveredFromMarker", markerSession, proven ? markerSession : null, nowUtc,
            proven ? proof.Max() : null,
            !proven ? "Unverified" : markerSession >= window.TargetSession ? "Fresh" : "Stale",
            active.Count(e => e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey),
            active.Count(e => e.SignalType == SignalTypeCatalog.RsiBearishDivergenceKey),
            0, 0, 0, 0, [], Reconstructed: true);
        var json = System.Text.Json.JsonSerializer.Serialize(summary, RsiDivergenceEvidenceService.SummaryJson);
        if (pref is null)
            db.UserPreferences.Add(new UserPreference { UserId = userId, PreferenceKey = RsiDivergenceRunSummary.PreferenceKey, PreferenceValue = json, UpdatedAt = nowUtc });
        else { pref.PreferenceValue = json; pref.UpdatedAt = nowUtc; }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Keeps the last pass (what the Automation tab shows) and the detector's current evidence in the existing UserPreferences table.
    /// A skipped pass keeps the previous evidence and last successful refresh: only fresh, complete data replaces them.
    /// </summary>
    private async Task SaveSummaryAsync(string userId, PostSettleOutcome o, DateTime nowUtc, CancellationToken ct)
    {
        var pref = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == RsiDivergenceRunSummary.PreferenceKey, ct);
        RsiDivergenceRunSummary? previous = null;
        if (pref is not null)
            try { previous = System.Text.Json.JsonSerializer.Deserialize<RsiDivergenceRunSummary>(pref.PreferenceValue, RsiDivergenceEvidenceService.SummaryJson); }
            catch (System.Text.Json.JsonException) { /* an unreadable previous summary is simply replaced */ }

        var f = o.Freshness;
        var fresh = f is { Fresh: true };
        var replace = fresh && o.Publish is { Evaluated: > 0 };
        var evidence = replace ? o.Publish!.Evidence.ToList() : previous?.Evidence ?? [];
        var summary = new RsiDivergenceRunSummary(
            o.Status, o.Reason, o.TargetSession, replace ? f!.ActualSession : previous?.EvaluatedSession, nowUtc,
            replace ? f!.ComputedAtUtc : previous?.LastSuccessfulRefreshUtc,
            fresh ? "Fresh" : f is null ? previous?.DataFreshness ?? "Unknown" : f.Reason == "EvaluationIncomplete" ? "Incomplete" : "Stale",
            evidence.Count(e => e.Status == RsiDivergenceStatuses.BullishDivergence),
            evidence.Count(e => e.Status == RsiDivergenceStatuses.BearishDivergence),
            f?.Symbols ?? previous?.Symbols ?? 0, f?.Evaluable ?? previous?.Evaluable ?? 0, f?.StaleSession ?? previous?.StaleSession ?? 0,
            (previous is not null && previous.TargetSession == o.TargetSession ? previous.Attempts : 0) + (o.UsedFreshEvaluation ? 1 : 0),
            evidence);
        var json = System.Text.Json.JsonSerializer.Serialize(summary, RsiDivergenceEvidenceService.SummaryJson);
        if (pref is null)
            db.UserPreferences.Add(new UserPreference { UserId = userId, PreferenceKey = RsiDivergenceRunSummary.PreferenceKey, PreferenceValue = json, UpdatedAt = nowUtc });
        else { pref.PreferenceValue = json; pref.UpdatedAt = nowUtc; }
        await db.SaveChangesAsync(ct);
    }

    private async Task RecordSessionAsync(string userId, DateOnly session, DateTime nowUtc, CancellationToken ct)
    {
        var pref = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == RsiDivergencePostSettle.PublishedSessionPreferenceKey, ct);
        var value = session.ToString("yyyy-MM-dd");
        if (pref is null)
            db.UserPreferences.Add(new UserPreference { UserId = userId, PreferenceKey = RsiDivergencePostSettle.PublishedSessionPreferenceKey, PreferenceValue = value, UpdatedAt = nowUtc });
        else { pref.PreferenceValue = value; pref.UpdatedAt = nowUtc; }
        await db.SaveChangesAsync(ct);
    }

    private PostSettleOutcome Done(PostSettleOutcome o, PostSettleWindow window)
    {
        // "BeforeSettleWindow"/"AlreadyPublished" repeat every tick the pass is not due, so they stay out of the Information log.
        var level = o.Reason is "BeforeSettleWindow" or "AlreadyPublished" or "Disabled" || o.Status == "NeedsFreshEvaluation" ? LogLevel.Debug : LogLevel.Information;
        logger.Log(level,
            "[RsiDivergencePostSettle] {Status} reason={Reason} expectedSession={Expected} actualSession={Actual} computedAtUtc={ComputedAt:o} settledAtUtc={Settled:o} " +
            "symbols={Symbols} evaluable={Evaluable} staleSession={Stale} passComplete={PassComplete} freshEvaluation={Fresh} scansRequested={Requested} " +
            "staleSample={StaleSample} created={Created} validated={Validated} updated={Updated} duplicates={Duplicates} baselineSkipped={BaselineSkipped} baseline={Baseline} durationMs={Ms:0.0}",
            o.Status, o.Reason, o.TargetSession, o.Freshness?.ActualSession, o.Freshness?.ComputedAtUtc, window.SettledAtUtc,
            o.Freshness?.Symbols, o.Freshness?.Evaluable, o.Freshness?.StaleSession,             o.Freshness?.PassComplete, o.UsedFreshEvaluation, o.SymbolsRequested, o.Freshness?.StaleSample,
            o.Publish?.Created, o.Publish?.Validated, o.Publish?.Updated, o.Publish?.Duplicates, o.Publish?.BaselineSkipped, o.Publish?.BaselineStatus, o.DurationMs);
        return o;
    }
}

/// <summary>Throttle for fresh evaluations: bounded attempts per session, spaced apart, so a stale provider cannot cause repeated scans.</summary>
public sealed class RsiDivergencePostSettleState
{
    public const int MaxFreshAttemptsPerSession = 6;
    public static readonly TimeSpan MinAttemptSpacing = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<DateOnly, (int Attempts, DateTime LastUtc)> _attempts = new();
    private readonly ConcurrentDictionary<string, DateOnly> _published = new(StringComparer.Ordinal);

    public bool CanScan(DateOnly session, DateTime nowUtc) =>
        !_attempts.TryGetValue(session, out var a) || (a.Attempts < MaxFreshAttemptsPerSession && nowUtc - a.LastUtc >= MinAttemptSpacing);

    public void RecordScan(DateOnly session, DateTime nowUtc) =>
        _attempts.AddOrUpdate(session, (1, nowUtc), (_, a) => (a.Attempts + 1, nowUtc));

    public DateOnly? Published(string userId) => _published.TryGetValue(userId, out var d) ? d : null;
    public bool StatusRecovered { get; set; }
    public void RecordPublished(string userId, DateOnly session) => _published[userId] = session;
}

/// <summary>
/// Post-settle RSI-DIV-1 publication. The EOD run (3:15–4:50 PM ET) finishes before a session counts as completed (6:00 PM ET plus the settle
/// buffer), so this in-process scheduler runs one more pass once the session has settled. A minute tick with a catch-up check: after a sleep
/// or restart the missed session is published as soon as it is seen missed. It creates no OS scheduled task.
/// </summary>
public sealed class RsiDivergencePostSettleSchedulerService(
    IServiceScopeFactory scopeFactory, RsiDivergencePostSettleState state, RsiDivergenceShadowOptions options,
    ILogger<RsiDivergencePostSettleSchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.PublishEnabled) return;
        await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunIfDueAsync(DateTime.UtcNow, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "[RsiDivergencePostSettle] Schedule check failed."); }
            await Task.Delay(Tick, stoppingToken);
        }
    }

    internal async Task RunIfDueAsync(DateTime utcNow, CancellationToken ct)
    {
        var window = RsiDivergencePostSettle.Window(utcNow);
        if (!window.Open) return;

        using var scope = scopeFactory.CreateScope();
        var sp = scope.ServiceProvider;
        var admins = await sp.GetRequiredService<UserManager<ApplicationUser>>().GetUsersInRoleAsync("Admin");
        var ownerId = admins.FirstOrDefault()?.Id;
        if (ownerId is null) return;

        var publisher = sp.GetRequiredService<IRsiDivergencePostSettlePublisher>();
        var known = state.Published(ownerId) ?? await publisher.LastPublishedSessionAsync(ownerId, ct);
        if (!state.StatusRecovered)
        {
            // Once per process: a restart must not leave the Automation card empty for a session that is already published.
            await publisher.RecoverSummaryAsync(ownerId, utcNow, ct);
            state.StatusRecovered = true;
        }
        if (!RsiDivergencePostSettle.IsDue(utcNow, known)) { if (known is { } k) state.RecordPublished(ownerId, k); return; }

        // Never overlap an EOD run that is still in progress.
        var db = sp.GetRequiredService<AppDbContext>();
        if (await db.AutomationRunLogs.AsNoTracking().AnyAsync(r => r.CompletedAtUtc == null && r.TriggerType != "TestWake" && r.ActualStartUtc > utcNow.AddHours(-3), ct))
            return;

        var outcome = await publisher.RunAsync(ownerId, utcNow, state.CanScan(window.TargetSession, utcNow), ct);
        if (outcome.UsedFreshEvaluation) state.RecordScan(window.TargetSession, utcNow);
        if (outcome.Status == "Published") state.RecordPublished(ownerId, outcome.TargetSession);
    }
}
