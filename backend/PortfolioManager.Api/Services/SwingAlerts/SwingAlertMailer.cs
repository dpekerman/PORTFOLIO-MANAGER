using Microsoft.AspNetCore.Identity;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.SwingAlerts;

/// <summary>Delivers one short alert email. Success means the SMTP server accepted the message.</summary>
public interface ISwingAlertMailer
{
    Task<(bool Success, string Message)> SendAsync(string subject, string textBody, CancellationToken ct = default);
}

public sealed class SwingAlertMailer(EmailNotificationService email) : ISwingAlertMailer
{
    public Task<(bool Success, string Message)> SendAsync(string subject, string textBody, CancellationToken ct = default) =>
        email.SendPlainTextAlertAsync(subject, textBody, ct);
}

/// <summary>Resolves the single automation owner for unattended runs (same rule as the EOD automation: first Admin).</summary>
public interface IAutomationOwnerResolver
{
    Task<string?> ResolveOwnerIdAsync(CancellationToken ct = default);
}

public sealed class AutomationOwnerResolver(UserManager<ApplicationUser> userManager, ILogger<AutomationOwnerResolver> logger) : IAutomationOwnerResolver
{
    public async Task<string?> ResolveOwnerIdAsync(CancellationToken ct = default)
    {
        var admins = await userManager.GetUsersInRoleAsync("Admin");
        if (admins.Count > 1)
            logger.LogWarning("[SwingAlerts] {Count} Admin users found; using the first as the single automation owner.", admins.Count);
        return admins.FirstOrDefault()?.Id;
    }
}
