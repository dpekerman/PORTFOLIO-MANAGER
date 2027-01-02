using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionNotificationOutbox
{
    Task<TradingDecisionNotificationDelivery?> QueueAsync(
        TradingDecisionMonitorEvent monitorEvent, CancellationToken ct);
    Task<int> DispatchPendingAsync(CancellationToken ct);
    Task<TradingDecisionAlertTestResult> SendSampleAlertsAsync(CancellationToken ct);
}

public interface ITradingDecisionEmailSender
{
    Task<EmailDispatchResult> SendAsync(
        string subject, string htmlBody, CancellationToken ct);
}

public sealed class TradingDecisionEmailSender(EmailNotificationService email)
    : ITradingDecisionEmailSender
{
    public Task<EmailDispatchResult> SendAsync(
        string subject, string htmlBody, CancellationToken ct) =>
        email.SendAutomationSummaryPreparedAsync(subject, htmlBody, ct);
}

public sealed class TradingDecisionNotificationOutbox(
    AppDbContext db,
    TradingDecisionMonitorOptions options,
    ITradingDecisionEmailSender email,
    TimeProvider clock,
    ILogger<TradingDecisionNotificationOutbox> logger) : ITradingDecisionNotificationOutbox
{
    public async Task<TradingDecisionNotificationDelivery?> QueueAsync(
        TradingDecisionMonitorEvent monitorEvent, CancellationToken ct)
    {
        var mode = options.LiveDeliveryEnabled && options.DeliveryMode == TradingDecisionNotificationModes.Live
            ? TradingDecisionNotificationModes.Live
            : TradingDecisionNotificationModes.Shadow;
        var key = EconomicDeliveryKey(monitorEvent, mode);
        var existing = db.TradingDecisionNotificationDeliveries.Local
            .FirstOrDefault(d => d.DeliveryKey == key)
            ?? await db.TradingDecisionNotificationDeliveries
                .Include(d => d.Event)
                .FirstOrDefaultAsync(d => d.DeliveryKey == key, ct);
        if (existing is not null)
        {
            AppendConsolidatedEvidence(existing, monitorEvent);
            existing.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
            return existing;
        }
        var (subject, html) = Render(monitorEvent);
        var covered = await CoveredBySwingAsync(monitorEvent, ct);
        var status = covered is not null
            ? TradingDecisionDeliveryStates.Suppressed
            : mode == TradingDecisionNotificationModes.Shadow
                ? TradingDecisionDeliveryStates.Previewed
                : TradingDecisionDeliveryStates.Pending;

        var delivery = new TradingDecisionNotificationDelivery
        {
            Event = monitorEvent,
            EventId = monitorEvent.Id,
            DeliveryKey = key,
            Mode = mode,
            EventType = monitorEvent.EventType,
            Severity = monitorEvent.Severity,
            Status = status,
            Subject = subject,
            PreviewHtml = html,
            BodyHash = Hash(html),
            CoveredBySwingAlert = covered,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime,
        };
        db.TradingDecisionNotificationDeliveries.Add(delivery);
        return delivery;
    }

    internal static string EconomicIdentity(TradingDecisionMonitorEvent monitorEvent)
    {
        if (monitorEvent.EventType == TradingDecisionMonitorEventTypes.ConfirmedEntry)
            return string.Join('|',
                monitorEvent.UserId,
                monitorEvent.Symbol.ToUpperInvariant(),
                monitorEvent.Currency,
                monitorEvent.EventType,
                monitorEvent.ApplicationFinalActionId ?? monitorEvent.ApplicationFinalAction ?? "",
                monitorEvent.EvidenceSession.ToString("yyyy-MM-dd"),
                monitorEvent.EpisodeSequence);

        if (monitorEvent.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
            return string.Join('|',
                monitorEvent.UserId,
                monitorEvent.Symbol.ToUpperInvariant(),
                monitorEvent.Currency,
                monitorEvent.EventType,
                monitorEvent.ManualPlanId,
                monitorEvent.ManualIntent,
                monitorEvent.ManualAction,
                monitorEvent.TriggerDirection,
                Math.Round(monitorEvent.AnchorPrice, 4)
                    .ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture),
                // A level set back to an earlier value starts a new state, whose sequence repeats; the key does not.
                monitorEvent.EpisodeKey);

        return string.Join('|',
            monitorEvent.UserId,
            monitorEvent.Symbol.ToUpperInvariant(),
            monitorEvent.Currency,
            monitorEvent.EventType,
            EconomicTechnicalKind(monitorEvent.LevelKind),
            monitorEvent.TriggerDirection,
            Math.Round(monitorEvent.AnchorPrice, 4)
                .ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture),
            monitorEvent.EvidenceSession.ToString("yyyy-MM-dd"),
            monitorEvent.EpisodeSequence);
    }

    private static string EconomicDeliveryKey(
        TradingDecisionMonitorEvent monitorEvent, string mode) =>
        Hash(string.Join('|', EconomicIdentity(monitorEvent), mode));

    private static string EconomicTechnicalKind(string levelKind) =>
        levelKind is "Support" or "RetestZone"
            ? "SupportTest"
            : levelKind;

    private static void AppendConsolidatedEvidence(
        TradingDecisionNotificationDelivery delivery,
        TradingDecisionMonitorEvent monitorEvent)
    {
        if (ReferenceEquals(delivery.Event, monitorEvent)
            || string.Equals(delivery.Event.EventKey, monitorEvent.EventKey, StringComparison.Ordinal))
            return;
        var marker = $"Consolidated evidence: {monitorEvent.LevelKind} / {monitorEvent.AnchorPrice:F4}";
        if (delivery.PreviewHtml.Contains(marker, StringComparison.Ordinal))
            return;
        var evidence = WebUtility.HtmlEncode(
            $"Consolidated evidence: {monitorEvent.Label} · {monitorEvent.LevelKind} / {monitorEvent.AnchorPrice:F4} {monitorEvent.Currency} · {monitorEvent.Classification}");
        delivery.PreviewHtml = delivery.PreviewHtml.Replace(
            "</body></html>",
            $"<p style=\"color:#546e7a\"><strong>{evidence}</strong></p></body></html>",
            StringComparison.Ordinal);
        delivery.BodyHash = Hash(delivery.PreviewHtml);
    }

    public async Task<int> DispatchPendingAsync(CancellationToken ct)
    {
        if (!options.LiveDeliveryEnabled || options.DeliveryMode != TradingDecisionNotificationModes.Live)
            return 0;

        var now = clock.GetUtcNow().UtcDateTime;
        var rows = await db.TradingDecisionNotificationDeliveries
            .Where(d => d.Mode == TradingDecisionNotificationModes.Live
                && (d.Status == TradingDecisionDeliveryStates.Pending
                    || (d.Status == TradingDecisionDeliveryStates.Failed && d.AttemptCount < options.MaxDeliveryAttempts
                        && (d.NextAttemptAtUtc == null || d.NextAttemptAtUtc <= now))
                    || (d.Status == TradingDecisionDeliveryStates.Claimed
                        && d.LeaseUntilUtc <= now)))
            .OrderBy(d => d.CreatedAtUtc)
            .Take(20)
            .ToListAsync(ct);

        var completed = 0;
        foreach (var row in rows)
        {
            // The process stopped while sending. The email may have left, so it is reported instead of sent again.
            var interrupted = row.Status == TradingDecisionDeliveryStates.Claimed;
            if (!await ClaimAsync(row, now, ct))
                continue;
            if (interrupted)
            {
                row.Status = TradingDecisionDeliveryStates.Uncertain;
                row.LastError = "Interrupted while sending; not resent. Check the mailbox before acting.";
                row.LeaseUntilUtc = null;
                await db.SaveChangesAsync(ct);
                continue;
            }
            completed += await SendAsync(row, ct) ? 1 : 0;
        }
        return completed;
    }

    public async Task<TradingDecisionAlertTestResult> SendSampleAlertsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var samples = new[]
        {
            SampleEvent(TradingDecisionMonitorEventTypes.TechnicalReview, TradingDecisionEventSeverities.Review,
                TradingDecisionMonitorSourceTypes.Technical, 20m, false, now),
            SampleEvent(TradingDecisionMonitorEventTypes.ManualPlanReview, TradingDecisionEventSeverities.Review,
                TradingDecisionMonitorSourceTypes.ManualPlan, 48m, true, now),
            SampleEvent(TradingDecisionMonitorEventTypes.ConfirmedEntry, TradingDecisionEventSeverities.Confirmed,
                TradingDecisionMonitorSourceTypes.Technical, 21m, false, now),
        };
        var sent = 0;
        var failed = 0;
        var recipients = 0;
        string? error = null;
        foreach (var sample in samples)
        {
            var (subject, html) = Render(sample, isTest: true);
            var result = await email.SendAsync(subject, html, ct);
            recipients = Math.Max(recipients, result.RecipientCount);
            if (result.Outcome == EmailDispatchOutcomes.Sent)
                sent++;
            else
            {
                failed++;
                error ??= result.Message;
            }
        }
        return new(sent, failed, recipients, error);
    }

    private async Task<bool> ClaimAsync(TradingDecisionNotificationDelivery delivery, DateTime now, CancellationToken ct)
    {
        delivery.Status = TradingDecisionDeliveryStates.Claimed;
        delivery.LastAttemptAtUtc = now;
        delivery.LeaseUntilUtc = now.AddMinutes(5);
        delivery.AttemptCount++;
        delivery.UpdatedAtUtc = now;
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.Entry(delivery).State = EntityState.Detached;
            return false;
        }
    }

    private async Task<bool> SendAsync(TradingDecisionNotificationDelivery delivery, CancellationToken ct)
    {
        try
        {
            var result = await email.SendAsync(
                delivery.Subject, delivery.PreviewHtml, ct);
            delivery.Status = result.Outcome switch
            {
                EmailDispatchOutcomes.Sent => TradingDecisionDeliveryStates.Sent,
                EmailDispatchOutcomes.Uncertain => TradingDecisionDeliveryStates.Uncertain,
                _ => TradingDecisionDeliveryStates.Failed,
            };
            delivery.LastError = result.Message;
            delivery.ProviderMessageId = result.ProviderMessageId;
            delivery.SentAtUtc = result.Outcome == EmailDispatchOutcomes.Sent
                ? clock.GetUtcNow().UtcDateTime
                : null;
            delivery.NextAttemptAtUtc = delivery.Status == TradingDecisionDeliveryStates.Failed
                ? clock.GetUtcNow().UtcDateTime.AddMinutes(options.RetryDelayMinutes * delivery.AttemptCount)
                : null;
            delivery.LeaseUntilUtc = null;
            delivery.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(CancellationToken.None);
            return result.Outcome == EmailDispatchOutcomes.Sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            delivery.Status = TradingDecisionDeliveryStates.Uncertain;
            delivery.LastError = $"Uncertain provider outcome: {ex.Message}";
            delivery.LeaseUntilUtc = null;
            delivery.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
            try { await db.SaveChangesAsync(CancellationToken.None); }
            catch (Exception saveEx) { logger.LogError(saveEx, "Could not persist PM-009 uncertain delivery state."); }
            return false;
        }
    }

    private async Task<string?> CoveredBySwingAsync(
        TradingDecisionMonitorEvent monitorEvent, CancellationToken ct)
    {
        if (monitorEvent.EventType is TradingDecisionMonitorEventTypes.ConfirmedEntry
            or TradingDecisionMonitorEventTypes.TechnicalInvalidation)
            return null;

        var price = Math.Round(monitorEvent.AnchorPrice, 4);
        var kind = monitorEvent.TriggerDirection == TradingDecisionTriggerDirections.Down
            ? SwingAlertKinds.Stop
            : SwingAlertKinds.Target;
        var swing = await db.SwingPriceAlerts.AsNoTracking()
            .Where(a => a.OwnerUserId == monitorEvent.UserId
                && a.Symbol == monitorEvent.Symbol
                && a.Currency == monitorEvent.Currency
                && a.LevelPrice == price
                && a.Kind == kind
                && a.Status == SwingAlertStatuses.Active
                && (a.SessionDate == monitorEvent.QuoteTimestampUtc.Date
                    || a.SessionDate == monitorEvent.QuoteTimestampUtc.AddDays(-1).Date))
            .OrderByDescending(a => a.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        return swing is null ? null : $"CoveredBySwingAlert:{swing.Id}";
    }

    private (string Subject, string Html) Render(
        TradingDecisionMonitorEvent e, bool isTest = false)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
        var eastern = TradingCalendar.TorontoNow(e.QuoteTimestampUtc);
        var evidence = TradingCalendar.TorontoNow(e.CreatedAtUtc);
        var personal = e.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan;
        var prefix = isTest
            ? "[TEST] "
            : options.DeliveryMode == TradingDecisionNotificationModes.Shadow ? "[SHADOW] " : "";
        var illustrative = e.IsIllustrative ? " — ILLUSTRATIVE / UNVALIDATED PERSONAL LEVEL" : string.Empty;
        var subject = $"{prefix}Portfolio Manager — {e.EventType} — {e.Symbol} [{e.Severity}]{illustrative}";
        var linkRoot = options.FrontendBaseUrl?.TrimEnd('/') ?? string.Empty;
        var link = $"{linkRoot}/trading-decisions?symbol={Uri.EscapeDataString(e.Symbol)}";
        var disclaimer = personal
            ? "MANUAL PLAN REVIEW is not an authoritative BUY/SELL confirmation and is not an executed order."
            : "This REVIEW is not a confirmed BUY and is not an executed order.";
        var html = $"""
            <!DOCTYPE html>
            <html><body style="font-family:Segoe UI,Arial,sans-serif;color:#263238">
            <h2>{E(e.EventType)} — {E(e.Symbol)}</h2>
            <p><strong>{E(e.CompanyName)}</strong><br>
            <strong>Role/source:</strong> {E(e.SourceType)} · {E(e.Exchange)} · {E(e.Currency)}<br>
            <strong>Severity:</strong> {E(e.Severity)}<br>
            <strong>Observed price:</strong> {e.ObservedPrice:F4} {E(e.Currency)}<br>
            <strong>Observed at (ET):</strong> {eastern:yyyy-MM-dd HH:mm:ss}<br>
            <strong>Technical evidence session:</strong> {e.EvidenceSession:yyyy-MM-dd}<br>
            <strong>Level:</strong> {E(e.Label)} {e.LowerPrice:F4}-{e.UpperPrice:F4} {E(e.Currency)} · {E(e.PriceBasis)}<br>
            <strong>Direction/state:</strong> {E(e.TriggerDirection)} · {E(e.PreviousState)} → {E(e.CurrentState)}</p>
            <p><strong>Authoritative FINAL ACTION:</strong> {E(e.ApplicationFinalAction ?? "No app recommendation")} ({E(e.ApplicationFinalActionId ?? "-")})</p>
            <p><strong>Manual wording:</strong> {E(e.ManualAction ?? "-")}{E( e.IsIllustrative ? " [Illustrative / unvalidated]" : "")}<br>
            <strong>Manual next condition:</strong> {E(e.ManualNextCondition ?? "-")}<br>
            <strong>Manual notes:</strong> {E(e.ManualNotes ?? "-")}</p>
            <p><strong>Why this event:</strong> {E(e.ObservedReason)}<br>
            <strong>Source policy:</strong> {E(e.PolicyVersion)} · classification {E(e.Classification)}</p>
            <p>Monitoring uses periodic five-minute quote snapshots. A brief intraday touch can be missed, and a gap-through does not prove an intermediate touch was observed.</p>
            <p><strong>{E(disclaimer)}</strong></p>
            <p><a href="{E(link)}">Open Trading Decisions detail</a></p>
            <p style="color:#607d8b">Event created at {evidence:yyyy-MM-dd HH:mm:ss} ET.</p>
            </body></html>
            """;
        return (subject, html);
    }

    private static TradingDecisionMonitorEvent SampleEvent(
        string eventType, string severity, string sourceType, decimal level,
        bool illustrative, DateTime now) =>
        new()
        {
            EventKey = $"TEST-{Guid.NewGuid():N}",
            IdempotencyKey = $"TEST-{Guid.NewGuid():N}",
            UserId = "configuration-test",
            Symbol = "TEST.TO",
            CompanyName = "Trading Decisions sample — no production event",
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = sourceType,
            LevelKey = $"TEST:{eventType}",
            LevelKind = sourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? "PersonalTarget"
                : eventType == TradingDecisionMonitorEventTypes.ConfirmedEntry
                    ? "BreakoutReclaim"
                    : "Support",
            Classification = sourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? "UserEnteredPersonal"
                : "VerifiedStructural",
            Label = "Synthetic test level",
            LowerPrice = level,
            UpperPrice = level,
            AnchorPrice = level,
            PriceBasis = "Listing",
            Atr = 0.75m,
            TriggerDirection = TradingDecisionTriggerDirections.Up,
            EvidenceSession = TradingCalendar.LastCompletedSession(now, MarketExchange.Tsx),
            PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
            EpisodeKey = "TEST-EPISODE",
            EpisodeSequence = 1,
            PreviousState = TradingDecisionMonitorStates.Wait,
            CurrentState = eventType == TradingDecisionMonitorEventTypes.ConfirmedEntry
                ? TradingDecisionMonitorStates.ConfirmationPending
                : TradingDecisionMonitorStates.ZoneTouched,
            EventType = eventType,
            Severity = severity,
            ObservedPrice = level,
            QuoteTimestampUtc = now.AddMinutes(-5),
            QuoteFetchedAtUtc = now,
            ObservedReason = "Synthetic configuration-page test. No production observation or monitor state was written.",
            ReasonsJson = "[]",
            ApplicationFinalAction = eventType == TradingDecisionMonitorEventTypes.ConfirmedEntry
                ? "STARTER ENTRY"
                : "No app recommendation",
            ApplicationFinalActionId = eventType == TradingDecisionMonitorEventTypes.ConfirmedEntry
                ? "STARTER ENTRY"
                : null,
            ManualAction = sourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? "TRIM 25% — synthetic test"
                : null,
            ManualNextCondition = sourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? "Review the sample target."
                : null,
            ManualNotes = sourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                ? "Configuration test only."
                : null,
            IsIllustrative = illustrative,
            CreatedAtUtc = now,
        };

    private static string Hash(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
}
