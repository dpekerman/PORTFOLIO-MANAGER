using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

/// <summary>PM-024 final correction: every sector-vs-target comparison reads one sector vocabulary (the configured target names).</summary>
public sealed class Pm024SectorNormalizationRegressionTests
{
    private static PortfolioSummaryDto Holding(int id, string symbol, string sector, decimal shares) => new(
        new PortfolioItemDto(id, symbol, symbol, shares, 100m, sector, "", false, false, null, DateTime.UtcNow, null, null, null, null, null,
            "Strategic"),
        new StockQuote { Symbol = symbol, CurrentPrice = 100m },
        PriceStructureResult.None);

    private static AllocationSectorTarget[] Targets() =>
    [
        new() { Sector = "Materials", TargetPct = 10m },
        new() { Sector = "Healthcare", TargetPct = 40m },
    ];

    [Fact]
    public void Dashboard_MergesEquivalentLabelsIntoOneRowUnderTheTargetName_CountingEachHoldingOnce()
    {
        var rows = DashboardService.BuildSectorAllocation(
        [
            Holding(1, "A", "Basic Materials", 25m),
            Holding(2, "B", "Materials", 25m),
            Holding(3, "C", "Healthcare", 50m),
        ], Targets());

        var materials = Assert.Single(rows, r => r.Label == "Materials");
        Assert.DoesNotContain(rows, r => r.Label == "Basic Materials");
        Assert.Equal(5000m, materials.Value);          // 25 + 25 shares at 100, each counted once
        Assert.Equal(50m, materials.Percent);
        Assert.Equal(10m, materials.TargetPercent);
        Assert.Equal("over", materials.Status);
        Assert.Equal(100m, rows.Sum(r => r.Percent));  // nothing double counted or dropped
    }

    [Theory]
    [InlineData("Materials")]
    [InlineData("Basic Materials")]
    [InlineData("materials")]
    public void Dashboard_EquivalentLabelsProduceTheSameRow(string label)
    {
        var rows = DashboardService.BuildSectorAllocation(
            [Holding(1, "A", label, 50m), Holding(2, "C", "Healthcare", 50m)], Targets());

        var materials = Assert.Single(rows, r => r.Label == "Materials");
        Assert.Equal((5000m, 50m, 10m, "over"), (materials.Value, materials.Percent, materials.TargetPercent, materials.Status));
    }

    [Fact]
    public void Dashboard_KeepsAnUnmatchedSectorAsItsOwnRow_WithNoTarget_AndUnclassifiedForBlank()
    {
        var rows = DashboardService.BuildSectorAllocation(
            [Holding(1, "A", "Real Estate", 50m), Holding(2, "B", "", 50m)], Targets());

        var realEstate = Assert.Single(rows, r => r.Label == "Real Estate");
        Assert.Equal(0m, realEstate.TargetPercent);
        Assert.Equal("no-target", realEstate.Status);
        Assert.Single(rows, r => r.Label == "Unclassified");
    }

    private static async Task<AppDbContext> TransactionDbAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.AllocationSectorTargets.AddRange(Targets());
        db.PortfolioItems.AddRange(
            new PortfolioItem { Symbol = "A", Sector = "Basic Materials", Shares = 25m, AverageCostBasis = 100m },
            new PortfolioItem { Symbol = "B", Sector = "Materials", Shares = 25m, AverageCostBasis = 100m },
            new PortfolioItem { Symbol = "C", Sector = "Healthcare", Shares = 50m, AverageCostBasis = 100m },
            new PortfolioItem { Symbol = "Z", Sector = "Materials", Shares = 500m, AverageCostBasis = 100m, TransactionType = "CLOSE" });
        await db.SaveChangesAsync();
        return db;
    }

    [Theory]
    [InlineData("Materials")]
    [InlineData("Basic Materials")]
    [InlineData("materials")]
    public async Task TransactionContext_EquivalentSectorLabels_GiveTheSameAllocationStatus_ClosedLotsExcluded(string label)
    {
        await using var db = await TransactionDbAsync();
        var service = new TransactionContextCaptureService(db);

        await service.TryCaptureAsync(1, "NEW", "Strategic", label);
        var snapshot = await service.GetSnapshotAsync(1);

        // Open materials are 50 % of cost against a 10 % target, whichever label the new transaction carries.
        Assert.Equal("over", snapshot!.SectorAllocationStatusAtEntry);
    }

    [Fact]
    public async Task TransactionContext_SectorWithoutATarget_RecordsNoAllocationStatus_AndDoesNotInventARestriction()
    {
        await using var db = await TransactionDbAsync();
        var service = new TransactionContextCaptureService(db);

        await service.TryCaptureAsync(2, "NEW", "Strategic", "Real Estate");
        await service.TryCaptureAsync(3, "NEW", "Strategic", "Healthcare");

        Assert.Null((await service.GetSnapshotAsync(2))!.SectorAllocationStatusAtEntry);
        Assert.Equal("over", (await service.GetSnapshotAsync(3))!.SectorAllocationStatusAtEntry); // Healthcare 50 % vs a 40 % target
    }
}
