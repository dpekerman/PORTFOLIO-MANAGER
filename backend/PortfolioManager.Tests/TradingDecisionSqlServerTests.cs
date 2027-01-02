using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionSqlServerFactAttribute : FactAttribute
{
    public TradingDecisionSqlServerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("PM_TRADING_DECISION_SQL_TESTS") != "1")
            Skip = "Set PM_TRADING_DECISION_SQL_TESTS=1 to run isolated SQL Server LocalDB integration tests.";
    }
}

/// <summary>
/// Relational guarantees that the in-memory provider cannot show. Each test builds a throwaway LocalDB database from the
/// real migrations and drops it afterwards; no operational database is touched.
/// </summary>
public sealed class TradingDecisionSqlServerTests : IAsyncLifetime
{
    private const string Owner = TradingDecisionPlanServiceTests.Owner;
    private const string Previous = "20261231120444_AddPersonalLevelDirections";

    private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Database=PmTradingDecisionTest_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True")
        .Options;
    private bool _created;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (!_created) return;
        await using var db = new AppDbContext(_options);
        await db.Database.EnsureDeletedAsync();
    }

    // The migration chain cannot build an empty database (the base tables come from database\SCRIPTS), so this creates
    // the current schema and records every migration as applied. Rolling back and forward then runs the real SQL.
    private async Task<AppDbContext> MigratedAsync()
    {
        _created = true;
        var db = new AppDbContext(_options);
        await db.Database.EnsureCreatedAsync();
        var history = db.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateScript());
        foreach (var migration in db.Database.GetMigrations())
            await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(migration, "10.0.0")));
        return db;
    }

    private static TradingDecisionPlan Plan(string symbol, string user = Owner, bool active = true, string action = "Sell on strength") =>
        new()
        {
            UserId = user, Symbol = symbol, CompanyName = symbol, Role = "Swing", Intent = "SELL", ManualAction = action,
            Currency = "CAD", TargetPrice = 25m, TargetDirection = "Up", IsActive = active,
        };

    private static CreateTradingDecisionPlanRequest StopRequest(string symbol, decimal price = 100m) =>
        TradingDecisionPlanServiceTests.Request(symbol, "Non-Swing", "SELL", "Sell on weakness")
            with { TargetPrice = price, TargetDirection = TradingDecisionTriggerDirections.Down };

    [TradingDecisionSqlServerFact]
    public async Task Database_AllowsOneActivePlanPerUserAndListing()
    {
        await using var db = await MigratedAsync();
        db.TradingDecisionPlans.AddRange(
            Plan("NVDA.TO"), Plan("NVDA"), Plan("NVDA.TO", "other-user"),      // listing and user are part of the key
            Plan("NVDA.TO", active: false, action: "Trim on strength"));      // history is not constrained
        await db.SaveChangesAsync();

        db.TradingDecisionPlans.Add(Plan("nvda.to", action: "Trim on strength"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [TradingDecisionSqlServerFact]
    public async Task ConcurrentCreates_LeaveOneActivePlan()
    {
        await using var db = await MigratedAsync();
        await using var other = new AppDbContext(_options);

        var creates = new[]
        {
            TradingDecisionPlanServiceTests.Service(db).CreateAsync(Owner, StopRequest("RACE.TO"), default),
            TradingDecisionPlanServiceTests.Service(other).CreateAsync(Owner, StopRequest("RACE.TO", 99m), default),
        };

        await Assert.ThrowsAsync<TradingDecisionPlanConflictException>(() => Task.WhenAll(creates));
        Assert.Equal(1, await new AppDbContext(_options).TradingDecisionPlans.CountAsync(p => p.IsActive));
    }

    [TradingDecisionSqlServerFact]
    public async Task ReplaceArchiveAndRestore_RespectTheIndex()
    {
        await using var db = await MigratedAsync();
        var service = TradingDecisionPlanServiceTests.Service(db);
        var original = await service.CreateAsync(Owner, StopRequest("SWAP.TO"), default);

        // Replace deactivates and inserts in one save: the order must satisfy the filtered index.
        var replacement = await service.ReplaceAsync(
            Owner, original.Id,
            new ReplaceTradingDecisionPlanRequest(original.RowVersion, "Replaced for test", StopRequest("SWAP.TO", 90m)), default);
        var archived = Assert.Single(await service.GetArchivedAsync(Owner, default));

        await Assert.ThrowsAsync<TradingDecisionPlanConflictException>(() => service.RestoreAsync(
            Owner, archived.Id, new RestoreTradingDecisionPlanRequest(archived.RowVersion), default));
        await service.ArchiveAsync(Owner, replacement.Id,
            new ArchiveTradingDecisionPlanRequest("Archived for test", replacement.RowVersion), default);
        await service.RestoreAsync(Owner, archived.Id, new RestoreTradingDecisionPlanRequest(archived.RowVersion), default);

        Assert.Equal(original.Id, Assert.Single(await service.GetActiveAsync(Owner, default)).Id);
    }

    [TradingDecisionSqlServerFact]
    public async Task ReconcileApproved_IsRepeatable_AndNeverAddsASecondActivePlan()
    {
        await using var db = await MigratedAsync();
        var service = TradingDecisionPlanServiceTests.Service(db);
        await service.CreateAsync(Owner, StopRequest("CP.TO"), default);

        var first = await service.ReconcileApprovedAsync(Owner, default);
        await service.ReconcileApprovedAsync(Owner, default);

        Assert.Contains(first.Issues, i => i.Symbol == "CP.TO");
        var active = await db.TradingDecisionPlans.AsNoTracking().Where(p => p.IsActive).ToListAsync();
        Assert.Equal(active.Count, active.Select(p => p.Symbol).Distinct().Count());
    }

    [TradingDecisionSqlServerFact]
    public async Task FailedSave_LeavesTheOriginalPlanActive()
    {
        await using var db = await MigratedAsync();
        db.TradingDecisionPlans.Add(Plan("ATOM.TO"));
        await db.SaveChangesAsync();
        var original = await db.TradingDecisionPlans.SingleAsync();

        original.IsActive = false;
        db.TradingDecisionPlans.AddRange(Plan("ATOM.TO", action: "Trim on strength"), Plan("ATOM.TO", action: "Watch price rise"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        await using var fresh = new AppDbContext(_options);
        Assert.True(Assert.Single(await fresh.TradingDecisionPlans.ToListAsync()).IsActive);
    }

    [TradingDecisionSqlServerFact]
    public async Task MonitoringState_SurvivesRestart_AndARestoredPlanRecordsANewCrossing()
    {
        await using var setup = await MigratedAsync();
        var plan = await TradingDecisionPlanServiceTests.Service(setup).CreateAsync(Owner, StopRequest("PMX.TO"), default);
        var start = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
        var minute = 0;

        // A new context and service per observation, as after a restart.
        async Task<int> Observe(TradingDecisionPlanDto current, decimal price)
        {
            await using var db = new AppDbContext(_options);
            var service = TradingDecisionMonitorServiceTests.Service(
                db,
                new TradingDecisionMonitorServiceTests.FakeDecisions(TradingDecisionMonitorServiceTests.Board(
                    current, TradingDecisionMonitorServiceTests.PersonalTarget(current))),
                new TradingDecisionMonitorServiceTests.FakeOutbox());
            var result = await service.RunIntradayAsync(Owner,
                TradingDecisionMonitorServiceTests.Quote(price, start.AddMinutes(minute += 5)), default);
            Assert.DoesNotContain(result.Warnings, w => w.Contains("error", StringComparison.OrdinalIgnoreCase));
            return result.EventsCreated;
        }

        Assert.Equal(0, await Observe(plan, 105m));
        Assert.Equal(1, await Observe(plan, 95m));

        var plans = TradingDecisionPlanServiceTests.Service(setup);
        setup.ChangeTracker.Clear();
        var active = Assert.Single(await plans.GetActiveAsync(Owner, default));
        await plans.ArchiveAsync(Owner, active.Id, new ArchiveTradingDecisionPlanRequest("Pause", active.RowVersion), default);
        setup.ChangeTracker.Clear();
        var paused = Assert.Single(await plans.GetArchivedAsync(Owner, default));
        var restored = await plans.RestoreAsync(Owner, paused.Id, new RestoreTradingDecisionPlanRequest(paused.RowVersion), default);

        Assert.Equal(0, await Observe(restored, 105m));
        Assert.Equal(1, await Observe(restored, 95m));
        Assert.Equal(2, await setup.TradingDecisionMonitorEvents.CountAsync());
    }

    [TradingDecisionSqlServerFact]
    public async Task EventIdempotencyKey_IsUnique()
    {
        await using var db = await MigratedAsync();
        TradingDecisionMonitorEvent Event(string key) => new()
        {
            EventKey = key, IdempotencyKey = "same", UserId = Owner, Symbol = "PMX.TO", CompanyName = "PMX",
            Exchange = "Tsx", Currency = "CAD", SourceType = "ManualPlan", LevelKey = "l", LevelKind = "PersonalTarget",
            Classification = "UserEnteredPersonal", Label = "x", PriceBasis = "Listing", TriggerDirection = "Down",
            PolicyVersion = "v", EpisodeKey = "e", PreviousState = "WAIT", CurrentState = "ZONE_TOUCHED",
            EventType = "MANUAL PLAN REVIEW", Severity = "REVIEW", ObservedReason = "r",
        };
        db.TradingDecisionMonitorEvents.Add(Event("first"));
        await db.SaveChangesAsync();
        db.TradingDecisionMonitorEvents.Add(Event("second"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [TradingDecisionSqlServerFact]
    public async Task Migration_RefusesDuplicates_ChangesNothing_AndRollsBack()
    {
        await using var db = await MigratedAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous);                          // rollback to the previous index
        db.TradingDecisionPlans.AddRange(Plan("DUP.TO"), Plan("DUP.TO", action: "Trim on strength"));
        await db.SaveChangesAsync();                                    // the old index still allowed this

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => migrator.MigrateAsync());
        Assert.Contains("more than one active personal plan", refused.ToString());
        Assert.Equal(2, await db.TradingDecisionPlans.CountAsync(p => p.IsActive));

        var extra = await db.TradingDecisionPlans.OrderBy(p => p.Id).LastAsync();
        extra.IsActive = false;
        await db.SaveChangesAsync();
        await migrator.MigrateAsync();
        db.TradingDecisionPlans.Add(Plan("DUP.TO", action: "Watch price rise"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [TradingDecisionSqlServerFact]
    public async Task ReviewedSqlScripts_ApplyRefuseRollBackAndRepeatSafely()
    {
        await using var db = await MigratedAsync();
        await RunScriptAsync(db, "29_Rollback_OneActivePlanPerTicker.sql");
        await RunScriptAsync(db, "29_Rollback_OneActivePlanPerTicker.sql");
        db.TradingDecisionPlans.AddRange(Plan("DUP.TO"), Plan("DUP.TO", action: "Trim on strength"));
        await db.SaveChangesAsync();

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => RunScriptAsync(db, "29_OneActivePlanPerTicker.sql"));
        Assert.Contains("more than one active personal plan", refused.Message);
        await db.Database.CloseConnectionAsync();
        Assert.Equal(StartupMigrations.RequireApproval, await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(1, await IndexCountAsync(db, "IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction"));

        var extra = await db.TradingDecisionPlans.OrderBy(p => p.Id).LastAsync();
        extra.IsActive = false;
        await db.SaveChangesAsync();
        await RunScriptAsync(db, "29_OneActivePlanPerTicker.sql");
        await RunScriptAsync(db, "29_OneActivePlanPerTicker.sql");
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(1, await IndexCountAsync(db, "IX_TradingDecisionPlans_UserId_Symbol"));
        Assert.Equal(2, await db.TradingDecisionPlans.CountAsync());        // no row was removed
    }

    private static Task<int> IndexCountAsync(AppDbContext db, string index) => db.Database
        .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.indexes WHERE name = {index}").SingleAsync();

    private static async Task RunScriptAsync(AppDbContext db, string file)
    {
        var path = Path.Combine(SourceRoot(), "database", "SQL", file);

        await db.Database.OpenConnectionAsync();
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(await File.ReadAllTextAsync(path), @"^\s*GO\s*$",
            System.Text.RegularExpressions.RegexOptions.Multiline))
            if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
    }

    private static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [TradingDecisionSqlServerFact]
    public async Task Startup_DoesNotApplyTheApprovalGatedMigrationToAnExistingDatabase()
    {
        await using var db = await MigratedAsync();
        await db.GetService<IMigrator>().MigrateAsync(Previous);

        await StartupMigrations.ApplyAsync(db, NullLogger.Instance);
        Assert.Equal(StartupMigrations.RequireApproval, await db.Database.GetPendingMigrationsAsync());

        // Applying it explicitly (dotnet ef database update) clears it, and startup then behaves as before.
        await db.Database.MigrateAsync();
        await StartupMigrations.ApplyAsync(db, NullLogger.Instance);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }
}
