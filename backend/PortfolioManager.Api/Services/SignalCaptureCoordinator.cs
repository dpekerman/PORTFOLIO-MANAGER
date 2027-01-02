using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

/// <summary>Outcome of one EOD capture. A failure is reported, never hidden, and never stops the other producer.</summary>
public sealed record SignalCaptureOutcome(
    SignalCaptureResultDto? Recommendations,
    TechnicalEventCaptureResult? TechnicalEvents,
    Exception? RecommendationFailure,
    Exception? TechnicalFailure)
{
    public bool Failed => RecommendationFailure is not null || TechnicalFailure is not null;

    public string? FailureSummary => (RecommendationFailure, TechnicalFailure) switch
    {
        (null, null) => null,
        ({ } r, null) => $"Recommendation capture failed: {r.Message}",
        (null, { } t) => $"Technical Event capture failed: {t.Message}",
        ({ } r, { } t) => $"Recommendation capture failed: {r.Message}; Technical Event capture failed: {t.Message}",
    };
}

/// <summary>
/// Runs the two EOD producers independently over the same evaluation. Each has its own try block and its own retry
/// semantics (both re-derive from the next complete pass), so one failing cannot skip or corrupt the other. The shared scoped
/// DbContext is cleaned of the failed producer's pending entries before the other runs.
/// </summary>
public sealed class SignalCaptureCoordinator(
    ISignalsAuditService signalsAudit, ITechnicalEventProducer technicalEvents, AppDbContext db, ILogger logger)
{
    public async Task<SignalCaptureOutcome> RunAsync(
        string ownerId, FinalActionSnapshotDto snapshot, CaptureOptions options, CancellationToken ct)
    {
        SignalCaptureResultDto? recs = null;
        TechnicalEventCaptureResult? tech = null;
        Exception? recFailure = null, techFailure = null;

        try
        {
            recs = await signalsAudit.CaptureAsync(ownerId, snapshot, options, ct);
            logger.LogInformation("[SignalCapture] Recommendations: {Created} new, {Closed} closed{Skipped}.",
                recs.Created, recs.Closed, recs.Skipped ? $" (skipped: {recs.Reason})" : "");
            // A skipped pass (no evaluation / no data) must not leave an old "complete" marker standing as an all-clear.
            if (recs.Skipped && recs.Reason?.StartsWith("Duplicate", StringComparison.Ordinal) != true)
                await signalsAudit.RecordEvaluationFailureAsync(ownerId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            recFailure = ex;
            logger.LogError(ex, "[SignalCapture] Recommendation capture failed; Technical Events still run.");
            DetachPending(technical: false);
            try { await signalsAudit.RecordEvaluationFailureAsync(ownerId, CancellationToken.None); }
            catch (Exception markEx) { logger.LogWarning(markEx, "[SignalCapture] Could not record the failed evaluation."); }
        }

        try
        {
            tech = await technicalEvents.CaptureAsync(ownerId, snapshot, options, ct);
            logger.LogInformation("[SignalCapture] Technical Events: {Observed} observed, {Created} new, {Closed} closed{Skipped}.",
                tech.Observed, tech.Created, tech.Closed, tech.Skipped ? $" (skipped: {tech.Reason})" : "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            techFailure = ex;
            logger.LogError(ex, "[SignalCapture] Technical Event capture failed; it is re-derived on the next complete pass.");
            DetachPending(technical: true);
        }

        return new SignalCaptureOutcome(recs, tech, recFailure, techFailure);
    }

    /// <summary>Drops one producer's unsaved entities so its failed SaveChanges cannot be replayed by the other producer.</summary>
    private void DetachPending(bool technical)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            var own = entry.Entity switch
            {
                TechnicalStatusHistory => technical,
                SignalAuditEvent e => SignalRecordKinds.IsTechnical(e.RecordKind) == technical,
                UserPreference => !technical,
                _ => false,
            };
            if (own) entry.State = EntityState.Detached;
        }
    }
}
