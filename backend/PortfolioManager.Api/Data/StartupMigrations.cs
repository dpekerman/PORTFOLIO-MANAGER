using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PortfolioManager.Api.Data;

/// <summary>
/// Applies pending migrations at startup, except those that need the owner's explicit approval on an existing database.
/// The application keeps running without them; they are applied with <c>dotnet ef database update</c>.
/// </summary>
public static class StartupMigrations
{
    public static readonly string[] RequireApproval = ["20270102021323_OneActivePlanPerTicker"];

    public static async Task ApplyAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        var gate = pending.FindIndex(RequireApproval.Contains);
        // A new, empty database has nothing to protect and gets every migration.
        if (gate < 0 || !(await db.Database.GetAppliedMigrationsAsync(ct)).Any())
        {
            await db.Database.MigrateAsync(ct);
            return;
        }

        logger.LogWarning(
            "Migration {Migration} is waiting for explicit approval and was not applied. Apply it with: dotnet ef database update",
            pending[gate]);
        if (gate > 0)
            await db.GetService<IMigrator>().MigrateAsync(pending[gate - 1], ct);
    }
}
