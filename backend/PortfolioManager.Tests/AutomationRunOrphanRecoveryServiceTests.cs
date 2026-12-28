using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class AutomationRunOrphanRecoveryServiceTests
{
    [Fact]
    public void RunningRun_WithRecentHeartbeat_IsNotOrphaned()
    {
        var now = new DateTime(2026, 12, 28, 22, 30, 0, DateTimeKind.Utc);
        var run = new AutomationRunLog
        {
            OverallStatus = AutomationStatuses.Running,
            ActualStartUtc = now.AddMinutes(-60),
            LastHeartbeatAtUtc = now.AddMinutes(-10),
        };

        Assert.False(AutomationRunOrphanRecoveryService.IsOrphanCandidate(run, now));
    }

    [Fact]
    public void RunningRun_WithStaleHeartbeat_IsRecoverable()
    {
        var now = new DateTime(2026, 12, 28, 22, 30, 0, DateTimeKind.Utc);
        var run = new AutomationRunLog
        {
            OverallStatus = AutomationStatuses.Running,
            ActualStartUtc = now.AddHours(-2),
            LastHeartbeatAtUtc = now - AutomationRunOrphanRecoveryService.StaleHeartbeat,
        };

        Assert.True(AutomationRunOrphanRecoveryService.IsOrphanCandidate(run, now));
    }

    [Fact]
    public void CompletedRun_IsNeverRecovered()
    {
        var now = new DateTime(2026, 12, 28, 22, 30, 0, DateTimeKind.Utc);
        var run = new AutomationRunLog
        {
            OverallStatus = AutomationStatuses.Running,
            ActualStartUtc = now.AddHours(-2),
            LastHeartbeatAtUtc = now.AddHours(-2),
            CompletedAtUtc = now.AddMinutes(-10),
        };

        Assert.False(AutomationRunOrphanRecoveryService.IsOrphanCandidate(run, now));
    }
}
