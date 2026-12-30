using System.Net;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.SwingAlerts;

public static class SwingAlertRunOutcomes
{
    public const string Completed = "Completed";
    public const string Disabled = "Disabled";
    public const string NotTradingSession = "NotTradingSession";
    public const string AlreadyRunning = "AlreadyRunning";
    public const string NoOwner = "NoOwner";
    public const string Failed = "Failed";
}

public sealed record SwingAlertRunResult(
    string Outcome,
    string? Status,
    int PositionsMonitored,
    int UsableQuotes,
    int AlertsRaised,
    int DeliveryFailures,
    int Pm009SymbolsMonitored = 0,
    int Pm009UsableQuotes = 0,
    int Pm009EventsCreated = 0,
    int Pm009DeliveriesCreated = 0);

public interface ISwingAlertCheckRunner
{
    /// <summary>Scheduled-task entry point: guards (enabled, trading session, single run), owner scope, one bounded check, health record.</summary>
    Task<SwingAlertRunResult> RunIntradayAsync(CancellationToken ct = default);

    /// <summary>Auxiliary EOD step: reminders plus a coverage check ("was monitoring actually executed today?").</summary>
    Task RunEodAsync(string ownerId, CancellationToken ct = default);
}

public sealed class SwingAlertCheckRunner(
    AppDbContext db,
    ISwingPriceAlertService alerts,
    ITradingSessionGuard sessionGuard,
    IAutomationOwnerResolver ownerResolver,
    IAutomationRunNotificationService operationalNotifications,
    IConfiguration config,
    TimeProvider clock,
    ILogger<SwingAlertCheckRunner> logger,
    IMarketDataProvider? marketData = null,
    ITradingDecisionMonitorService? tradingDecisions = null,
    TradingDecisionMonitorOptions? monitorOptions = null) : ISwingAlertCheckRunner
{
    public const string EnabledConfigKey = "SwingAlerts:Enabled";
    public const int ConsecutiveDegradedBeforeWarning = 3;

    // One check at a time per process; overlapping scheduler invocations are rejected, not queued.
    private static readonly SemaphoreSlim RunLock = new(1, 1);

    private bool Enabled => config.GetValue(EnabledConfigKey, false);

    private (DateTime EasternNow, string TradingDate) EasternNow()
    {
        var tz = MarketHoursGate.GetEasternTimeZone();
        var utc = clock.GetUtcNow().UtcDateTime;
        var et = tz is null ? utc : TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        return (et, et.ToString("yyyy-MM-dd"));
    }

    public async Task<SwingAlertRunResult> RunIntradayAsync(CancellationToken ct = default)
    {
        var monitorEnabled = tradingDecisions is not null && monitorOptions?.Enabled == true;
        if (!Enabled && !monitorEnabled)
            return new(SwingAlertRunOutcomes.Disabled, null, 0, 0, 0, 0);

        var (et, tradingDate) = EasternNow();
        var sessionDate = DateOnly.FromDateTime(et);
        var anyRelevantExchangeOpen = TradingCalendar.IsTradingDay(sessionDate, MarketExchange.Tsx)
            || TradingCalendar.IsTradingDay(sessionDate, MarketExchange.Nyse);
        if (!MarketHoursGate.IsMarketHours(et)
            || (monitorEnabled ? !anyRelevantExchangeOpen
                : !await sessionGuard.IsTodayATradingDayAsync(ct)))
            return new(SwingAlertRunOutcomes.NotTradingSession, null, 0, 0, 0, 0);

        if (!await RunLock.WaitAsync(0, ct)) return new(SwingAlertRunOutcomes.AlreadyRunning, null, 0, 0, 0, 0);
        try
        {
            var owner = await ownerResolver.ResolveOwnerIdAsync(ct);
            if (owner is null)
            {
                await RecordAsync(tradingDate, SwingCheckStatuses.Failed, 0, 0, 0, 0, "No automation owner could be resolved.", ct);
                return new(SwingAlertRunOutcomes.NoOwner, SwingCheckStatuses.Failed, 0, 0, 0, 0);
            }

            try
            {
                SwingAlertCheckResult r;
                TradingDecisionMonitorRunResult? monitorResult = null;
                if (marketData is not null && monitorEnabled)
                {
                    var swingSymbols = Enabled
                        ? await alerts.GetMonitoredSymbolsAsync(owner, ct)
                        : [];
                    var monitorTargets = await tradingDecisions!.GetTargetsAsync(owner, ct);
                    var symbols = swingSymbols
                        .Concat(monitorTargets.Select(t => t.Symbol))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    Dictionary<string, StockQuote> quotes;
                    try
                    {
                        quotes = await marketData.GetBatchQuotesAsync(symbols, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "[IntradayMonitor] Shared quote acquisition failed.");
                        quotes = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
                    }
                    r = Enabled
                        ? await alerts.RunIntradayAsync(owner, quotes, ct)
                        : new(0, 0, 0, 0, []);
                    monitorResult = await tradingDecisions.RunIntradayAsync(owner, quotes, ct);
                }
                else
                {
                    r = Enabled
                        ? await alerts.RunIntradayAsync(owner, ct)
                        : new(0, 0, 0, 0, []);
                }

                var parts = new List<string>();
                if (r.Unusable.Count > 0) parts.Add(string.Join("; ", r.Unusable));
                if (r.QuoteAges is { Count: > 0 }) parts.Add("quote age: " + string.Join(", ", r.QuoteAges));
                if (monitorResult is { Warnings.Count: > 0 })
                    parts.Add("PM-009: " + string.Join("; ", monitorResult.Warnings));
                var detail = parts.Count == 0 ? null : string.Join(" | ", parts);
                var status = monitorResult is not null
                    && (monitorResult.SymbolsRequested > monitorResult.UsableQuotes
                        || monitorResult.Warnings.Count > 0)
                    ? (r.Status == SwingCheckStatuses.Healthy || !Enabled
                        ? SwingCheckStatuses.Degraded
                        : r.Status)
                    : r.DeliveryFailures > 0 && r.Status == SwingCheckStatuses.Healthy
                        ? SwingCheckStatuses.Degraded
                        : r.Status;
                if (!Enabled && monitorEnabled)
                    status = monitorResult!.UsableQuotes == 0 && monitorResult.SymbolsRequested > 0
                        ? SwingCheckStatuses.QuotesUnavailable
                        : monitorResult.Warnings.Count == 0
                            ? SwingCheckStatuses.Healthy
                            : SwingCheckStatuses.Degraded;
                await RecordAsync(tradingDate, status, r.PositionsMonitored, r.UsableQuotes, r.AlertsRaised, r.DeliveryFailures, detail, ct);
                await WarnIfSustainedAsync(tradingDate, r, ct);
                return new(
                    SwingAlertRunOutcomes.Completed, status, r.PositionsMonitored, r.UsableQuotes,
                    r.AlertsRaised, r.DeliveryFailures,
                    monitorResult?.SymbolsRequested ?? 0, monitorResult?.UsableQuotes ?? 0,
                    monitorResult?.EventsCreated ?? 0, monitorResult?.DeliveriesCreated ?? 0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "[SwingAlerts] Intraday check failed.");
                await RecordAsync(tradingDate, SwingCheckStatuses.Failed, 0, 0, 0, 0, ex.Message, CancellationToken.None);
                await WarnIfSustainedAsync(tradingDate, null, ct);
                return new(SwingAlertRunOutcomes.Failed, SwingCheckStatuses.Failed, 0, 0, 0, 0);
            }
        }
        finally
        {
            RunLock.Release();
        }
    }

    public async Task RunEodAsync(string ownerId, CancellationToken ct = default)
    {
        if (!Enabled) return;
        var (_, tradingDate) = EasternNow();
        var r = await alerts.RunEodRemindersAsync(ownerId, ct);
        logger.LogInformation("[SwingAlerts] EOD: {Monitored} monitored, {Usable} usable, {Sent} reminder(s) sent, {Failed} failed.",
            r.PositionsMonitored, r.UsableQuotes, r.RemindersSent, r.DeliveryFailures);

        // Silence must never read as healthy: once monitoring has been activated, a session with open levels
        // and no healthy check is reported once.
        if (r.PositionsMonitored > 0 && await db.SwingAlertCheckRuns.AnyAsync(ct)
            && !await db.SwingAlertCheckRuns.AnyAsync(x => x.TradingDate == tradingDate && x.Status == SwingCheckStatuses.Healthy, ct))
        {
            await WarnAsync($"swing-monitor-missed:{tradingDate}", "Swing alert monitoring did not complete a healthy check today",
                $"No healthy Swing STOP/TARGET monitoring check was recorded on {tradingDate} although open positions have stop or target levels. " +
                "STOP/TARGET breaches during the session may not have been detected. Check the scheduled task, the backend and market-data availability.", ct);
        }
    }

    private async Task RecordAsync(string tradingDate, string status, int monitored, int usable, int raised, int failures, string? detail, CancellationToken ct)
    {
        db.SwingAlertCheckRuns.Add(new SwingAlertCheckRun
        {
            StartedAtUtc = clock.GetUtcNow().UtcDateTime,
            TradingDate = tradingDate,
            Status = status,
            PositionsMonitored = monitored,
            UsableQuotes = usable,
            AlertsRaised = raised,
            DeliveryFailures = failures,
            Detail = detail is null ? null : detail.Length <= 500 ? detail : detail[..500],
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task WarnIfSustainedAsync(string tradingDate, SwingAlertCheckResult? current, CancellationToken ct)
    {
        var recent = await db.SwingAlertCheckRuns.AsNoTracking().Where(x => x.TradingDate == tradingDate)
            .OrderByDescending(x => x.StartedAtUtc).ThenByDescending(x => x.Id).Take(ConsecutiveDegradedBeforeWarning).ToListAsync(ct);
        if (recent.Count == ConsecutiveDegradedBeforeWarning && recent.All(x => x.Status != SwingCheckStatuses.Healthy))
            await WarnAsync($"swing-monitor-degraded:{tradingDate}", "Swing alert monitoring is degraded",
                $"The last {ConsecutiveDegradedBeforeWarning} Swing STOP/TARGET checks on {tradingDate} could not fully evaluate prices " +
                $"(latest: {recent[0].Status}; {recent[0].Detail ?? "no detail"}). Breaches may be undetected until quotes recover.", ct);

        if (current is { DeliveryFailures: > 0 }
            && await db.SwingPriceAlerts.AnyAsync(a => a.Status == SwingAlertStatuses.Active
                && a.DeliveryState != SwingAlertDeliveryStates.Sent && a.AttemptCount >= SwingPriceAlertService.MaxDeliveryAttempts, ct))
            await WarnAsync($"swing-delivery-failed:{tradingDate}", "Swing alert emails could not be delivered",
                "At least one STOP/TARGET alert exhausted its delivery attempts. Check the email (SMTP) settings and the Risk Monitor.", ct);
    }

    private async Task WarnAsync(string key, string subject, string message, CancellationToken ct)
    {
        try
        {
            await operationalNotifications.SendOperationSummaryAsync(key, "SwingAlertMonitoring", $"Portfolio Manager - {subject}",
                $"<html><body style=\"font-family:Segoe UI,Arial,sans-serif\"><h3>{WebUtility.HtmlEncode(subject)}</h3><p>{WebUtility.HtmlEncode(message)}</p></body></html>", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "[SwingAlerts] Could not send operational warning {Key}.", key);
        }
    }
}
