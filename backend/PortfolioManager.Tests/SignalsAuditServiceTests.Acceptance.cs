using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>
/// #28 manual-acceptance support. Both facts do NOTHING unless PM028_ACCEPTANCE_CONNECTION points at an isolated LocalDB database named PM028*
/// (so they never touch a real database and are inert in normal and CI runs).
///   PM028_ACCEPTANCE_COUNTS=1  -> asserts the documented KPI/filter counts of database\SQL\acceptance\PM028_AcceptanceSeed.sql
///   PM028_REPLAY_SESSION=1..5  -> feeds ONE deterministic EOD session for ACCZ.TO through the real Technical Event producer
/// </summary>
public sealed partial class SignalsAuditServiceTests
{
    private static AppDbContext? AcceptanceDb()
    {
        var cs = Environment.GetEnvironmentVariable("PM028_ACCEPTANCE_CONNECTION");
        if (string.IsNullOrWhiteSpace(cs)) return null;
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
        if (!b.DataSource.StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase) || !b.InitialCatalog.StartsWith("PM028", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("PM028_ACCEPTANCE_CONNECTION must target a (localdb) database named PM028*.");
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs).Options);
    }

    private static string AcceptanceOwner(AppDbContext db) =>
        db.SignalAuditEvents.Where(e => e.Source == SignalSources.TechnicalAnalysis).Select(e => e.UserId).First();

    [Fact]
    public async Task Acceptance_DatasetCounts_MatchTheDocumentedExpectations()
    {
        if (Environment.GetEnvironmentVariable("PM028_ACCEPTANCE_COUNTS") != "1") return;
        await using var db = AcceptanceDb() ?? throw new InvalidOperationException("PM028_ACCEPTANCE_CONNECTION is not set.");
        var owner = AcceptanceOwner(db);
        var scores = new FakeScores();
        var service = new SignalsAuditService(db, scores, new FakeFinalActions(scores), new FakeResolver(), new FakeMarket(),
            new MemoryCache(new MemoryCacheOptions()), new FakeAudit(), NullLogger<SignalsAuditService>.Instance);

        async Task<int> Total(SignalsAuditQuery q) => (await service.QueryAsync(owner, q with { PageSize = 100 })).Total;
        var overview = await service.GetSummaryAsync(owner, new SignalsAuditQuery(Status: "All", IncludeEffectiveness: false));
        var lines = new List<string>
        {
            $"KPI Total Signals = {overview.Total}",
            $"KPI Technical Events (confirmed-current) = {overview.OpenTechnicalEvents}",
            $"KPI Priority Candidate = {overview.PriorityCandidate}",
            $"KPI Entry / Add = {overview.EntryAdd}",
            $"KPI Trim / Exit = {overview.TrimExit}",
            $"KPI Actioned = {overview.Actioned}",
            $"KPI Pending Review = {overview.PendingReview}",
            $"Default view (Status Active, Category All) = {await Total(new SignalsAuditQuery(Status: "Active"))}",
            $"Category Technical Events, Status All = {await Total(new SignalsAuditQuery(Status: "All", RecordKind: "TechnicalEvent"))}",
            $"Category Technical Events, Status Active = {await Total(new SignalsAuditQuery(Status: "Active", RecordKind: "TechnicalEvent"))}",
            $"Category Technical Events, Status Revalidation Required = {await Total(new SignalsAuditQuery(Status: "RevalidationRequired", RecordKind: "TechnicalEvent"))}",
            $"Category Technical Events, Status Invalidated = {await Total(new SignalsAuditQuery(Status: "Invalidated", RecordKind: "TechnicalEvent"))}",
            $"Category Investment Recommendations, Status All = {await Total(new SignalsAuditQuery(Status: "All", RecordKind: "Recommendation"))}",
            $"Category Legacy, Status All = {await Total(new SignalsAuditQuery(Status: "All", RecordKind: "Legacy"))}",
            $"Category All, Status All = {await Total(new SignalsAuditQuery(Status: "All"))}",
        };
        var dump = Environment.GetEnvironmentVariable("PM028_ACCEPTANCE_DUMP");
        if (!string.IsNullOrEmpty(dump)) await File.WriteAllLinesAsync(dump, lines);

        Assert.Equal(AcceptanceExpected, lines);
    }

    // Filled from the first verified run against the seeded acceptance database (see PM028_AcceptanceSeed.sql).
    private static readonly string[] AcceptanceExpected =
    [
        "KPI Total Signals = 12",
        "KPI Technical Events (confirmed-current) = 4",
        "KPI Priority Candidate = 1",
        "KPI Entry / Add = 2",
        "KPI Trim / Exit = 0",
        "KPI Actioned = 2",
        "KPI Pending Review = 2",
        "Default view (Status Active, Category All) = 6",
        "Category Technical Events, Status All = 7",
        "Category Technical Events, Status Active = 4",
        "Category Technical Events, Status Revalidation Required = 1",
        "Category Technical Events, Status Invalidated = 2",
        "Category Investment Recommendations, Status All = 2",
        "Category Legacy, Status All = 3",
        "Category All, Status All = 12",
    ];

    private static readonly DateOnly ReplayBase = new(2026, 11, 22);
    private static readonly string[] ReplayStatuses =
    [
        TechnicalStatuses.NeutralConsolidating,
        TechnicalStatuses.BearishTrendDamage,
        TechnicalStatuses.BearishTrendDamage,
        TechnicalStatuses.NeutralConsolidating,
        TechnicalStatuses.BearishTrendDamage,
    ];

    [Fact]
    public async Task Acceptance_ReplayOneEodSession()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("PM028_REPLAY_SESSION"), out var n)) return;
        await using var db = AcceptanceDb() ?? throw new InvalidOperationException("PM028_ACCEPTANCE_CONNECTION is not set.");
        Assert.InRange(n, 1, 5);
        var owner = AcceptanceOwner(db);
        var session = ReplayBase.AddDays(n);                                // 2026-11-23 .. 2026-11-27 (Mon-Fri)
        var snapshot = Snap([Watch("ACCZ.TO", ReplayStatuses[n - 1], session)]);

        var result = await new TechnicalEventProducer(db, NullLogger<TechnicalEventProducer>.Instance)
            .CaptureAsync(owner, snapshot, new CaptureOptions(IsEodPass: true), CancellationToken.None);

        Console.WriteLine($"[PM028 replay] session {n} ({session:yyyy-MM-dd}) = {ReplayStatuses[n - 1]}: observed {result.Observed}, created {result.Created}, closed {result.Closed}, validated {result.Validated}, skipped {result.Skipped}");
        var expectCreated = n is 2 or 5 ? 1 : 0;
        var expectClosed = n == 4 ? 1 : 0;
        // Re-running the same session is a no-op (idempotent): only the first execution of a session creates or closes.
        Assert.True(result.Created is 0 || result.Created == expectCreated);
        Assert.True(result.Closed is 0 || result.Closed == expectClosed);
    }
}
