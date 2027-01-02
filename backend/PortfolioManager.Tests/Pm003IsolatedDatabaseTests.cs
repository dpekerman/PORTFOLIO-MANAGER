using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

// Backlog #3 isolated-copy verification. Runs only when PM003_VERIFY_CONN points at a RESTORED COPY of the portfolio
// database that already has the forward migration applied; it is skipped everywhere else (CI, developer machines).
// It never targets the live database: the connection must name a database containing "Pm003Verify".
public sealed class Pm003IsolatedFactAttribute : FactAttribute
{
    public Pm003IsolatedFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PM003_VERIFY_CONN")))
            Skip = "Requires PM003_VERIFY_CONN pointing at an isolated restored copy.";
    }
}

public class Pm003IsolatedDatabaseTests
{
    private const string EnvVar = "PM003_VERIFY_CONN";

    [Pm003IsolatedFact]
    public async Task Backfill_on_restored_copy_is_idempotent_and_leaves_financial_rows_unchanged()
    {
        var cs = Environment.GetEnvironmentVariable(EnvVar)!;
        cs.Should().Contain("Pm003Verify", "this test must only ever run against the isolated restored copy");

        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs).Options);
        var before = await Fingerprint(db);
        var svc = new FinalActionAtTradeBackfillService(db);

        var dry = await svc.RunAsync(true);
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(0);

        var real = await svc.RunAsync(false);
        real.Linked.Should().Be(dry.Linked);
        real.Unavailable.Should().Be(dry.Unavailable);
        (await db.TransactionFinalActionSnapshots.CountAsync()).Should().Be(real.Linked + real.Unavailable);

        var again = await svc.RunAsync(false);
        again.Linked.Should().Be(0);
        again.Unavailable.Should().Be(0);
        again.AlreadyCaptured.Should().Be(real.ClosingTransactions);

        (await Fingerprint(db)).Should().Be(before, "transactions, quantities, prices and dates must be untouched");

        // Every attributed snapshot must come from an evaluation recorded strictly before its execution date.
        var attributed = await db.TransactionFinalActionSnapshots.AsNoTracking()
            .Where(s => s.Status == "Captured").ToListAsync();
        attributed.Should().OnlyContain(s => s.EvaluationSession!.Value < s.ExecutionDate && s.RoleAtTrade != null);

        var report = $"closes={real.ClosingTransactions} linked={real.Linked} unavailable={real.Unavailable} " +
                     $"reasons={string.Join(",", real.UnavailableReasons.Select(kv => $"{kv.Key}:{kv.Value}"))}";
        var path = Environment.GetEnvironmentVariable("PM003_VERIFY_REPORT");
        if (!string.IsNullOrWhiteSpace(path)) await File.WriteAllTextAsync(path, report);
    }

    [Pm003IsolatedFact]
    public async Task Price_basis_classification_of_existing_closes_against_real_provider_history()
    {
        if (Environment.GetEnvironmentVariable("PM003_VERIFY_PRICES") != "1") return; // opt-in: makes read-only public chart requests
        var cs = Environment.GetEnvironmentVariable(EnvVar)!;
        cs.Should().Contain("Pm003Verify");

        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs).Options);
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36");
        var provider = new YahooFinanceService(http,
            new YahooCrumbService(Microsoft.Extensions.Logging.Abstractions.NullLogger<YahooCrumbService>.Instance),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<YahooFinanceService>.Instance);
        var admin = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Admin")], "test")),
        };
        var svc = new CloseDecisionEffectivenessService(db, provider,
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = admin });

        var lines = new List<string>();
        foreach (var period in new[] { "5D", "30D", "6M" })
        {
            var r = await svc.GetAsync(new CloseDecisionQuery(Period: period));
            var reasons = r.Rows.Where(x => x.Status == "Unavailable").GroupBy(x => x.Reason ?? "?").Select(g => $"{g.Key}:{g.Count()}");
            lines.Add($"{period}: total={r.Summary.TotalCloses} eligible={r.Summary.EligibleCount} pending={r.Summary.PendingCount} " +
                      $"unavailable={r.Summary.UnavailableCount} [{string.Join(", ", reasons)}]");
        }
        var path = Environment.GetEnvironmentVariable("PM003_VERIFY_PRICES_REPORT");
        if (!string.IsNullOrWhiteSpace(path)) await File.WriteAllLinesAsync(path, lines);
    }

    private static async Task<string> Fingerprint(AppDbContext db)
    {
        var rows = await db.PortfolioItems.AsNoTracking().OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Symbol, p.Shares, p.AverageCostBasis, p.ClosingPrice, p.CloseDate, p.OpenDate, p.HoldingRole, p.TransactionType })
            .ToListAsync();
        return $"{rows.Count}:{string.Join("|", rows.Select(r => $"{r.Id},{r.Symbol},{r.Shares},{r.AverageCostBasis},{r.ClosingPrice},{r.CloseDate:O},{r.OpenDate:O},{r.HoldingRole},{r.TransactionType}")).GetHashCode()}";
    }
}
