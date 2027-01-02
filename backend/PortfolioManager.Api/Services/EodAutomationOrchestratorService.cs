using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Orchestrates one EOD automation run: acquires a system-awake lease, resolves the single
/// owner/admin account, guards against non-trading days, calls the EXISTING
/// DataRefreshService.RefreshAllAsync (never duplicated), then observes — without ever calling —
/// the three independent, pre-existing background services (RSI/EOD signals, portfolio snapshot,
/// Value Screener) to report an honest per-step status. "Run Automation Now" and "Test Wake" use
/// the same coordinator but a Run Now uses this exact path (no bypass of business-time gates);
/// Test Wake is a separate, non-destructive path (see TestWakeAsync) that never reaches here.
/// </summary>
public interface IEodAutomationOrchestratorService
{
    Task RunAsync(Guid runId, string triggerType, string? triggerCorrelationId, CancellationToken ct);

    /// <summary>Non-destructive infra check: keep-awake + DB connectivity + one cheap read-only quote
    /// call. Never calls RefreshAllAsync, never touches RSI/signals/snapshot/cash/transactions.</summary>
    Task RunTestWakeAsync(Guid runId, string? triggerCorrelationId, CancellationToken ct);
}

public sealed class EodAutomationOrchestratorService(
    AppDbContext db,
    IDataRefreshService dataRefresh,
    ISystemAwakeService systemAwake,
    ITradingSessionGuard tradingSessionGuard,
    IMarketDataProvider marketData,
    UserManager<ApplicationUser> userManager,
    AutomationRuntimeConfig automationConfig,
    ScannerRuntimeConfig scannerConfig,
    ValueScreenerPersistenceService valueScreenerPersistence,
    IHostApplicationLifetime appLifetime,
    ISignalsAuditService signalsAudit,
    ITechnicalEventProducer technicalEvents,
    ISymbolDataIssueService symbolIssues,
    PortfolioManager.Api.Services.SwingAlerts.ISwingAlertCheckRunner swingAlerts,
    PortfolioManager.Api.Services.FinalAction.IFinalActionService finalActions,
    ILogger<EodAutomationOrchestratorService> logger,
    IRsiDivergenceShadowRunner? divergenceShadow = null,
    IRsiDivergenceEventProducer? divergencePublisher = null,
    ITradingDecisionMonitorService? tradingDecisionMonitor = null) : IEodAutomationOrchestratorService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SnapshotWindowStart = new(16, 30, 0); // matches PortfolioValueEodBackgroundService

    public async Task RunAsync(Guid runId, string triggerType, string? triggerCorrelationId, CancellationToken ct)
    {
        var tz = MarketHoursGate.GetEasternTimeZone();
        var startUtc = DateTime.UtcNow;
        var nowEt = tz is null ? DateTime.UtcNow : TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);

        var log = new AutomationRunLog
        {
            RunId = runId,
            TradingDate = nowEt.ToString("yyyy-MM-dd"),
            TriggerType = triggerType,
            TriggerCorrelationId = triggerCorrelationId,
            ActualStartUtc = startUtc,
            OverallStatus = AutomationStatuses.Running,
            RefreshStatus = "",
            RsiStatus = "",
            SnapshotStatus = "",
            ValueScreenerStatus = "",
            MachineName = Environment.MachineName,
        };
        db.AutomationRunLogs.Add(log);
        await db.SaveChangesAsync(ct);
        await RecordHeartbeatAsync(log, "RunLogPersisted", ct);

        await using var lease = await systemAwake.AcquireAsync(CancellationToken.None);
        log.PowerRequestAcquiredAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await RecordHeartbeatAsync(log, "PowerRequestAcquired", ct);

        try
        {
            if (tz is null)
            {
                await FailAsync(log, "TimeZone", "Eastern time zone unavailable on this machine.", ct);
                return;
            }

            if (!await tradingSessionGuard.IsTodayATradingDayAsync(ct))
            {
                log.OverallStatus = AutomationStatuses.SkippedNonTradingDay;
                log.CompletedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                logger.LogInformation("[EodAutomation] Run {RunId} skipped — not a trading day ({Date}).", runId, log.TradingDate);
                return;
            }
            await RecordHeartbeatAsync(log, "TradingDayValidated", ct);

            var admins = await userManager.GetUsersInRoleAsync("Admin");
            var owner = admins.FirstOrDefault();
            if (owner is null)
            {
                await FailAsync(log, "ResolveOwner", "No user found in role 'Admin'.", ct);
                return;
            }
            if (admins.Count > 1)
                logger.LogWarning(
                    "[EodAutomation] {Count} users found in role 'Admin'; using the first ({UserId}) as the single automation owner.",
                    admins.Count, owner.Id);
            log.OwnerUserId = owner.Id;
            await db.SaveChangesAsync(ct);
            await RecordHeartbeatAsync(log, "OwnerResolved", ct);

            await RecordHeartbeatAsync(log, "RefreshStarting", ct);
            await RunRefreshAsync(log, owner.Id, ct);
            await RecordHeartbeatAsync(log, "RefreshCompleted", ct);

            var pollDeadlineUtc = ComputePollDeadlineUtc(startUtc, tz);
            await PollForCompletionAsync(log, tz, pollDeadlineUtc, ct);
            await RecordHeartbeatAsync(log, "CompletionObserved", ct);

            await CaptureSignalsAsync(owner.Id, log, ct);
            await RecordHeartbeatAsync(log, "SignalsAuditCaptured", ct);
            await SendSwingReminderStepAsync(owner.Id, log, ct);
            log.CompletedAtUtc = DateTime.UtcNow;
            log.OverallStatus = DeriveOverallStatus(log);
            db.AuditLogs.Add(new AuditLog
            {
                Source = AuditSources.System,
                Category = AuditCategories.Automation,
                Action = AuditActions.Other,
                EntityType = nameof(AutomationRunLog),
                EntityId = runId.ToString(),
                Summary = $"EOD automation ({triggerType}) {log.TradingDate}: {log.OverallStatus}; refresh {log.RefreshStatus}, RSI {log.RsiStatus}, snapshot {log.SnapshotStatus}",
                CorrelationId = triggerCorrelationId,
            });
            await db.SaveChangesAsync(ct);
            logger.LogInformation("[EodAutomation] Run {RunId} finished with status {Status}.", runId, log.OverallStatus);
        }
        catch (OperationCanceledException)
        {
            await CancelAsync(log, ct);
        }
        catch (Exception ex)
        {
            await FailAsync(log, log.ErrorStep ?? "Unknown", Truncate(ex.Message, 2000), ct, ex);
        }
        finally
        {
            log.PowerRequestReleasedAtUtc = DateTime.UtcNow;
            try { await db.SaveChangesAsync(CancellationToken.None); } catch { /* best effort */ }
        }
    }

    public async Task RunTestWakeAsync(Guid runId, string? triggerCorrelationId, CancellationToken ct)
    {
        var tz = MarketHoursGate.GetEasternTimeZone();
        var startUtc = DateTime.UtcNow;
        var nowEt = tz is null ? DateTime.UtcNow : TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);

        var log = new AutomationRunLog
        {
            RunId = runId,
            TradingDate = nowEt.ToString("yyyy-MM-dd"),
            TriggerType = "TestWake",
            TriggerCorrelationId = triggerCorrelationId,
            ActualStartUtc = startUtc,
            OverallStatus = AutomationStatuses.Running,
            RefreshStatus = "",
            RsiStatus = "",
            SnapshotStatus = "",
            ValueScreenerStatus = "",
            MachineName = Environment.MachineName,
        };
        db.AutomationRunLogs.Add(log);
        await db.SaveChangesAsync(ct);
        await RecordHeartbeatAsync(log, "RunLogPersisted", ct);

        await using var lease = await systemAwake.AcquireAsync(CancellationToken.None);
        log.PowerRequestAcquiredAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await RecordHeartbeatAsync(log, "PowerRequestAcquired", ct);

        try
        {
            var admins = await userManager.GetUsersInRoleAsync("Admin");
            log.OwnerUserId = admins.FirstOrDefault()?.Id ?? "";

            var canConnect = await db.Database.CanConnectAsync(ct);
            if (!canConnect)
            {
                await FailAsync(log, "DbConnectivity", "db.Database.CanConnectAsync() returned false.", ct);
                return;
            }
            await RecordHeartbeatAsync(log, "DatabaseConnected", ct);

            // Cheap, read-only reachability check — reuses the same reference symbol as the
            // trading-day guard; never writes anything market-data-related.
            var quote = await marketData.GetQuoteAsync("^GSPC", ct);
            if (quote is null)
            {
                await FailAsync(log, "MarketDataConnectivity", "GetQuoteAsync(^GSPC) returned null.", ct);
                return;
            }
            await RecordHeartbeatAsync(log, "MarketDataConnected", ct);

            log.RefreshStatus = AutomationStatuses.Succeeded; // repurposed here as "infra checks passed"
            log.OverallStatus = AutomationStatuses.Success;
            log.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException)
        {
            await CancelAsync(log, ct);
        }
        catch (Exception ex)
        {
            await FailAsync(log, log.ErrorStep ?? "TestWake", Truncate(ex.Message, 2000), ct, ex);
        }
        finally
        {
            log.PowerRequestReleasedAtUtc = DateTime.UtcNow;
            try { await db.SaveChangesAsync(CancellationToken.None); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// A run may drive recommendation lifecycle changes (confirm / invalidate / expire) only if the refresh really
    /// succeeded and the EOD window was observed. "Window reached" alone is not proof that data was refreshed.
    /// </summary>
    public static bool IsEvaluationComplete(AutomationRunLog log) =>
        log.RefreshStatus == AutomationStatuses.Succeeded && log.RsiStatus == AutomationStatuses.Succeeded;

    /// <summary>
    /// Swing STOP/TARGET EOD reminders. Auxiliary and independent of RSI: they need only a successful data refresh; the service
    /// itself validates the EOD close, open position and unresolved/no-action conditions. A failure here is logged and never fails the EOD run.
    /// </summary>
    public static bool ShouldSendSwingReminders(AutomationRunLog log) => log.RefreshStatus == AutomationStatuses.Succeeded;

    private async Task SendSwingReminderStepAsync(string ownerId, AutomationRunLog log, CancellationToken ct)
    {
        if (!ShouldSendSwingReminders(log)) return;
        try
        {
            await swingAlerts.RunEodAsync(ownerId, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[EodAutomation] Swing alert EOD step failed; EOD run continues.");
        }
    }

    /// <summary>
    /// Final Action evaluation, Action Center publication and Signals Audit capture are auxiliary to the EOD run:
    /// a failure is logged and never fails it. ONE evaluation pass feeds both publication and capture.
    /// </summary>
    private async Task CaptureSignalsAsync(string ownerId, AutomationRunLog log, CancellationToken ct)
    {
        try
        {
            var snapshot = await finalActions.ComputeAsync(ownerId, fresh: true, ct);
            var published = await finalActions.PublishPortfolioActionsAsync(ownerId, snapshot, ct);
            var awaiting = AwaitingDataRetryService.AwaitingSymbols(snapshot);
            var muted = await RecordSymbolIssuesAsync(ownerId, snapshot, ct);
            if (awaiting.Any(s => !muted.Contains(s)))
            {
                // Independently valid symbols were published; the rest keep their previous record and timestamp. The run is
                // reported as PartialSuccess with the affected symbols, never as a clean success. Symbols the user chose to
                // stop being warned about stay in the issue log but do not make the run partial.
                log.ErrorStep = PartialEvaluationStep;
                log.ErrorMessage = AwaitingDataRetryService.BuildPartialMessage(snapshot, published, muted);
                logger.LogWarning("[EodAutomation] Partial evaluation: {Count} symbol(s) awaiting data: {Symbols}.", awaiting.Count, log.ErrorMessage);
            }
            logger.LogInformation("[EodAutomation] Final Action: {Watchlist} watchlist and {Portfolio} portfolio decisions; {Published} published to Action Center.",
                snapshot.Watchlist.Count, snapshot.Portfolio.Count, published);

            var complete = IsEvaluationComplete(log);
            if (!complete)
                logger.LogWarning("[EodAutomation] Evaluation incomplete (refresh {Refresh}, RSI {Rsi}); existing recommendations are preserved, none will be closed.",
                    log.RefreshStatus, log.RsiStatus);
            await RunTradingDecisionConfirmationStepAsync(
                tradingDecisionMonitor, ownerId, snapshot, complete, logger, ct);
            var outcome = await new SignalCaptureCoordinator(signalsAudit, technicalEvents, db, logger).RunAsync(ownerId, snapshot,
                new CaptureOptions(IsEodPass: true, EvaluationComplete: complete, RunStartedUtc: log.ActualStartUtc), ct);
            if (outcome.Failed)
            {
                // Reported on the run (PartialSuccess), never as a clean success. The partial-evaluation step keeps its
                // retry meaning; otherwise the failure gets its own step.
                log.ErrorStep ??= CaptureFailedStep;
                log.ErrorMessage = Truncate(string.IsNullOrEmpty(log.ErrorMessage)
                    ? outcome.FailureSummary! : $"{log.ErrorMessage} | {outcome.FailureSummary}", 2000);
            }
            await RunDivergenceShadowStepAsync(divergenceShadow, finalActions, ownerId, complete, logger, ct);
            await RunDivergencePublishStepAsync(divergencePublisher, finalActions, ownerId, complete, logger, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[EodAutomation] Signals Audit capture failed; EOD run continues.");
            try { await signalsAudit.RecordEvaluationFailureAsync(ownerId, CancellationToken.None); }
            catch (Exception markEx) { logger.LogWarning(markEx, "[EodAutomation] Could not record the failed evaluation."); }
        }
    }


    /// <summary>
    /// Backlog #6 read-only RSI divergence shadow step. Runs only when <c>RsiDivergence:ShadowEnabled</c> is true, reuses the evaluation
    /// the EOD run just computed (no scan, no provider call), writes local files only and can never fail or alter the EOD run.
    /// </summary>
    internal static async Task<ShadowRunSummary> RunDivergenceShadowStepAsync(
        IRsiDivergenceShadowRunner? runner, PortfolioManager.Api.Services.FinalAction.IFinalActionService finalActions,
        string ownerId, bool evaluationComplete, ILogger logger, CancellationToken ct)
    {
        if (runner is null || !runner.Enabled) return ShadowRunSummary.Skipped("Disabled");
        try
        {
            var evaluation = finalActions.TryGetCachedEvaluation(ownerId);
            if (evaluation is null)
            {
                logger.LogInformation("[RsiDivergenceShadow] No cached evaluation available; shadow step skipped without rescanning.");
                return ShadowRunSummary.Skipped("NoCachedEvaluation");
            }
            return await runner.RunAsync(evaluation, evaluationComplete, DateTime.UtcNow, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[RsiDivergenceShadow] Shadow step failed; the EOD run is unaffected.");
            return ShadowRunSummary.Skipped("Failed");
        }
    }

    internal static async Task<int> RunTradingDecisionConfirmationStepAsync(
        ITradingDecisionMonitorService? monitor, string ownerId, FinalActionSnapshotDto snapshot,
        bool evaluationComplete, ILogger logger, CancellationToken ct)
    {
        if (monitor is null || !evaluationComplete)
            return 0;
        try
        {
            var count = await monitor.ProcessEodConfirmationAsync(ownerId, snapshot, ct);
            logger.LogInformation(
                "[EodAutomation] PM-009 authoritative confirmation step created {Count} event(s).", count);
            return count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                "[EodAutomation] PM-009 authoritative confirmation failed; the completed EOD evaluation continues.");
            return 0;
        }
    }

    /// <summary>
    /// Backlog #6 RSI divergence Technical Event publication. Runs only when <c>RsiDivergence:PublishEnabled</c> is true (default false);
    /// otherwise it returns before touching the cache or database. It reuses the cached evaluation (no scan, no provider call), writes only
    /// RSI divergence Technical Events, sends no notification, and a failure can never fail or alter the EOD run.
    /// </summary>
    internal static async Task<RsiDivergencePublishResult> RunDivergencePublishStepAsync(
        IRsiDivergenceEventProducer? producer, PortfolioManager.Api.Services.FinalAction.IFinalActionService finalActions,
        string ownerId, bool evaluationComplete, ILogger logger, CancellationToken ct, DateTime? nowUtc = null)
    {
        if (producer is null || !producer.Enabled) return RsiDivergencePublishResult.Skipped("Disabled");
        try
        {
            var evaluation = finalActions.TryGetCachedEvaluation(ownerId);
            if (evaluation is null)
            {
                logger.LogInformation("[RsiDivergence] No cached evaluation available; publication skipped without rescanning.");
                return RsiDivergencePublishResult.Skipped("NoCachedEvaluation");
            }
            // The EOD run normally finishes before the session has settled; publishing then would evaluate stale scans and could set the baseline.
            // The post-settle pass publishes it later; this step only publishes when the cached evaluation is already current.
            var now = nowUtc ?? DateTime.UtcNow;
            var window = RsiDivergencePostSettle.Window(now);
            if (!window.Open)
            {
                logger.LogInformation("[RsiDivergence] Session {Session} has not settled; publication deferred to the post-settle pass.", window.TargetSession);
                return RsiDivergencePublishResult.Skipped("BeforeSettleWindow");
            }
            var freshness = RsiDivergencePostSettle.Assess(evaluation, now, window);
            if (!freshness.Fresh)
            {
                logger.LogInformation("[RsiDivergence] Cached evaluation is not current ({Reason}); publication deferred to the post-settle pass.", freshness.Reason);
                return RsiDivergencePublishResult.Skipped(freshness.Reason!);
            }
            return await producer.PublishAsync(ownerId, evaluation, evaluationComplete, now, ct, requireVerifiedBaseline: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[RsiDivergence] Publication step failed; the EOD run is unaffected.");
            return RsiDivergencePublishResult.Skipped("Failed");
        }
    }

    private async Task<IReadOnlySet<string>> RecordSymbolIssuesAsync(string ownerId, PortfolioManager.Api.Services.FinalAction.FinalActionSnapshotDto snapshot, CancellationToken ct)
    {
        try
        {
            return await symbolIssues.SyncAsync(ownerId, "FinalAction", AwaitingDataRetryService.BuildIssueInputs(snapshot), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "[EodAutomation] Could not record symbol data issues; continuing.");
            return new HashSet<string>();
        }
    }

    private async Task RunRefreshAsync(AutomationRunLog log, string ownerId, CancellationToken ct)
    {
        log.RefreshStartedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        try
        {
            var result = await dataRefresh.RefreshAllAsync(ownerId, ct);
            log.RefreshStatus = AutomationStatuses.Succeeded;
            log.RefreshCompletedAtUtc = DateTime.UtcNow;
            log.PortfolioSymbolCount = result.PortfolioSymbolCount;
            log.WatchlistSymbolCount = result.WatchlistSymbolCount;
        }
        catch (OperationCanceledException)
        {
            // Let the caller record a distinct Cancelled status rather than a misleading Refresh failure.
            throw;
        }
        catch (Exception ex)
        {
            log.RefreshStatus = AutomationStatuses.Failed;
            log.ErrorStep = "Refresh";
            log.ErrorMessage = Truncate(ex.Message, 2000);
            logger.LogError(ex, "[EodAutomation] RefreshAllAsync failed for run {RunId}.", log.RunId);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task RecordHeartbeatAsync(AutomationRunLog log, string step, CancellationToken ct)
    {
        log.LastHeartbeatAtUtc = DateTime.UtcNow;
        log.LastHeartbeatStep = step;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Bounded by both AutomationKeepAwakeUntil (business-time driven) and MaxPollMinutes
    /// (safety cap) so a manual run fired hours before the business windows finalizes quickly with
    /// NotEligible rather than blocking for the rest of the trading day.</summary>
    private DateTime ComputePollDeadlineUtc(DateTime startUtc, TimeZoneInfo tz)
    {
        var keepAwakeUntilEt = automationConfig.ComputeKeepAwakeUntilEt(scannerConfig.EodWindowEnd, GetValueScreenerTimeEtSafe());
        var nowEt = TimeZoneInfo.ConvertTimeFromUtc(startUtc, tz);
        var keepAwakeUntilTimeOfDay = TimeSpan.TryParse(keepAwakeUntilEt, out var t) ? t : new TimeSpan(16, 45, 0);
        var keepAwakeUntilEtDateTime = nowEt.Date.Add(keepAwakeUntilTimeOfDay);
        if (keepAwakeUntilEtDateTime < nowEt) keepAwakeUntilEtDateTime = nowEt; // already past — don't poll into the past

        var keepAwakeUntilUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(keepAwakeUntilEtDateTime, DateTimeKind.Unspecified), tz);
        var maxCapUtc = startUtc.AddMinutes(automationConfig.MaxPollMinutes);
        return keepAwakeUntilUtc < maxCapUtc ? keepAwakeUntilUtc : maxCapUtc;
    }

    private string GetValueScreenerTimeEtSafe()
    {
        try
        {
            var cfg = valueScreenerPersistence.GetOrCreateScheduleConfigAsync().GetAwaiter().GetResult();
            return cfg.ScheduledTimeEt;
        }
        catch { return "17:00"; }
    }

    private async Task PollForCompletionAsync(AutomationRunLog log, TimeZoneInfo tz, DateTime pollDeadlineUtc, CancellationToken ct)
    {
        while (true)
        {
            var nowEt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);

            await EvaluateRsiAsync(log, nowEt, ct);
            await EvaluateSnapshotAsync(log, nowEt, ct);
            await EvaluateValueScreenerAsync(log, nowEt, tz, ct);
            await db.SaveChangesAsync(ct);
            await RecordHeartbeatAsync(log, "CompletionPolling", ct);

            if (log.SnapshotStatus == AutomationStatuses.Succeeded && log.RsiStatus == AutomationStatuses.Succeeded)
                break; // both fully observed as good outcomes — release the awake lease early

            if (DateTime.UtcNow >= pollDeadlineUtc) break;

            try { await Task.Delay(PollInterval, ct); }
            catch (OperationCanceledException)
            {
                // App shutting down or user-cancelled mid-run: mark NotObserved (not NotEligible) if
                // the window had already been reached, since our observation was genuinely cut short.
                // Rethrow so the caller records a distinct Cancelled status rather than silently
                // reporting whatever partial Success/PartialSuccess DeriveOverallStatus would compute.
                var cutoffEt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
                if (log.RsiStatus == AutomationStatuses.NotEligible && HasReachedEodWindow(cutoffEt))
                    log.RsiStatus = AutomationStatuses.NotObserved;
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private bool HasReachedEodWindow(DateTime nowEt) =>
        TimeSpan.TryParse(scannerConfig.EodWindowStart, out var start) && nowEt.TimeOfDay >= start;

    private Task EvaluateRsiAsync(AutomationRunLog log, DateTime nowEt, CancellationToken ct)
    {
        if (!HasReachedEodWindow(nowEt))
        {
            log.RsiStatus = AutomationStatuses.NotEligible;
            return Task.CompletedTask;
        }

        log.RsiStatus = AutomationStatuses.Succeeded; // window reached; zero new signals today is a valid outcome
        log.RsiCompletedAtUtc = DateTime.UtcNow;
        return CountTodaysEodSignalsAsync(log, ct);
    }

    private async Task CountTodaysEodSignalsAsync(AutomationRunLog log, CancellationToken ct)
    {
        log.EodSignalsPersistedCount = await db.DailySignals
            .Where(s => (s.TradingDate ?? s.SignalDate) == log.TradingDate)
            .CountAsync(ct);
    }

    private async Task EvaluateSnapshotAsync(AutomationRunLog log, DateTime nowEt, CancellationToken ct)
    {
        if (nowEt.TimeOfDay < SnapshotWindowStart)
        {
            log.SnapshotStatus = AutomationStatuses.NotEligible;
            return;
        }

        var row = await db.PortfolioValueHistories
            .Where(h => h.RecordedDate == log.TradingDate)
            .OrderByDescending(h => h.RecordedAt)
            .FirstOrDefaultAsync(ct);

        if (row is not null)
        {
            log.SnapshotStatus = AutomationStatuses.Succeeded;
            log.SnapshotCompletedAtUtc = DateTime.UtcNow;
            log.SnapshotSource = row.Source.ToString();
        }
        else
        {
            // Window reached but no row yet — pending, distinct from NotEligible (never reached).
            // Only becomes a real Failed if this is still true once the poll loop's deadline is
            // reached (see DeriveOverallStatus) — RSI's NotObserved stays informational (zero
            // signals is valid) but Snapshot's does not, since exactly one row/day is expected.
            log.SnapshotStatus = AutomationStatuses.NotObserved;
        }
    }

    private async Task EvaluateValueScreenerAsync(AutomationRunLog log, DateTime nowEt, TimeZoneInfo tz, CancellationToken ct)
    {
        var cfg = await valueScreenerPersistence.GetOrCreateScheduleConfigAsync(ct);
        if (!cfg.Enabled)
        {
            log.ValueScreenerStatus = AutomationStatuses.NotScheduled;
            return;
        }

        var lastRun = new[] { cfg.LastPortfolioRunAt, cfg.LastWatchlistRunAt }
            .Where(d => d.HasValue)
            .Select(d => d!.Value)
            .DefaultIfEmpty()
            .Max();

        // LastPortfolioRunAt/LastWatchlistRunAt are stored as UTC (matches ValueScreenerSchedulerService's
        // own comparison) — convert to ET before comparing dates, not raw UTC date.
        if (lastRun != default && TimeZoneInfo.ConvertTimeFromUtc(lastRun, tz).Date == nowEt.Date)
        {
            log.ValueScreenerStatus = AutomationStatuses.Succeeded;
            log.ValueScreenerLastRunAtUtc = lastRun;
        }
        else
        {
            log.ValueScreenerStatus = AutomationStatuses.NotObserved;
        }
    }

    /// <summary>Applied once, after the poll loop exits. Snapshot's NotObserved (window reached, no row
    /// by deadline) becomes a real Failed — unlike RSI's NotObserved, which stays informational because
    /// zero confirmed signals is a valid outcome, exactly one PortfolioValueHistory row/day is expected
    /// by design, so its absence after the window fully closed is a genuine problem.
    /// Internal (not private) so PortfolioManager.Tests can exercise it directly — see InternalsVisibleTo
    /// in PortfolioManager.Api.csproj (same pattern already used elsewhere in this project).</summary>
    /// <summary>Marks a run where some symbols could not be evaluated: the run is PartialSuccess, not Success.</summary>
    internal const string PartialEvaluationStep = "FinalActionPartial";
    /// <summary>One of the two EOD capture producers (recommendations / technical events) failed; the run is PartialSuccess.</summary>
    internal const string CaptureFailedStep = "SignalCaptureFailed";

    internal static string DeriveOverallStatus(AutomationRunLog log)
    {
        if (log.SnapshotStatus == AutomationStatuses.NotObserved)
            log.SnapshotStatus = AutomationStatuses.Failed;

        if (log.RefreshStatus == AutomationStatuses.Failed || log.SnapshotStatus == AutomationStatuses.Failed)
            return AutomationStatuses.Failed;
        if (log.RsiStatus == AutomationStatuses.NotObserved || log.ErrorStep is PartialEvaluationStep or CaptureFailedStep)
            return AutomationStatuses.PartialSuccess;
        return AutomationStatuses.Success;
    }

    private async Task CancelAsync(AutomationRunLog log, CancellationToken ct)
    {
        log.OverallStatus = AutomationStatuses.Cancelled;
        log.ErrorStep = null;
        log.ErrorMessage = appLifetime.ApplicationStopping.IsCancellationRequested
            ? "Interrupted: the API was stopped or restarted while the run was in progress."
            : "Cancelled by admin.";
        log.CompletedAtUtc = DateTime.UtcNow;
        logger.LogInformation("[EodAutomation] Run {RunId} was cancelled.", log.RunId);
        try { await db.SaveChangesAsync(CancellationToken.None); } catch { /* best effort */ }
    }

    private async Task FailAsync(AutomationRunLog log, string step, string message, CancellationToken ct, Exception? ex = null)
    {
        log.OverallStatus = AutomationStatuses.Failed;
        log.ErrorStep = step;
        log.ErrorMessage = message;
        log.CompletedAtUtc = DateTime.UtcNow;
        if (ex is not null) logger.LogError(ex, "[EodAutomation] Run {RunId} failed at step {Step}.", log.RunId, step);
        else logger.LogError("[EodAutomation] Run {RunId} failed at step {Step}: {Message}", log.RunId, step, message);
        try { await db.SaveChangesAsync(CancellationToken.None); } catch { /* best effort */ }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
