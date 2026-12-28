using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Reclassifies abandoned EOD runs after a backend restart. It never creates a successful publication:
/// the authoritative evaluation remains whatever was last persisted by the normal orchestrator.
/// </summary>
public sealed class AutomationRunOrphanRecoveryService(
    IServiceScopeFactory scopeFactory,
    ILogger<AutomationRunOrphanRecoveryService> logger) : BackgroundService
{
    internal static readonly TimeSpan StaleHeartbeat = TimeSpan.FromMinutes(45);

    internal static bool IsOrphanCandidate(AutomationRunLog run, DateTime utcNow) =>
        run.OverallStatus == AutomationStatuses.Running
        && run.CompletedAtUtc is null
        && (run.LastHeartbeatAtUtc ?? run.ActualStartUtc) <= utcNow - StaleHeartbeat;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var now = DateTime.UtcNow;
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stale = await db.AutomationRunLogs
                .Where(run => run.OverallStatus == AutomationStatuses.Running
                              && run.CompletedAtUtc == null)
                .ToListAsync(stoppingToken);
            var recovered = stale.Where(run => IsOrphanCandidate(run, now)).ToList();
            foreach (var run in recovered)
            {
                run.OverallStatus = AutomationStatuses.Failed;
                run.CompletedAtUtc = now;
                run.ErrorStep = "OrphanedExecution";
                run.ErrorMessage = "Recovered after backend restart: the run heartbeat was stale; "
                    + "no successful EOD completion was fabricated.";
            }
            if (recovered.Count == 0) return;

            db.AuditLogs.AddRange(recovered.Select(run => new AuditLog
            {
                Source = AuditSources.System,
                Category = AuditCategories.Automation,
                Action = AuditActions.Other,
                EntityType = nameof(AutomationRunLog),
                EntityId = run.RunId.ToString(),
                Summary = $"EOD automation {run.RunId} recovered as orphaned after stale heartbeat.",
                CorrelationId = run.TriggerCorrelationId,
            }));
            await db.SaveChangesAsync(stoppingToken);
            logger.LogWarning(
                "[AutomationRecovery] Marked {Count} stale Running EOD execution(s) as Failed/OrphanedExecution.",
                recovered.Count);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "[AutomationRecovery] Could not recover stale EOD execution records.");
        }
    }
}
