using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

public sealed class TradingTechnicalEvidenceProjectorTests
{
    [Fact]
    public void OrdinarySupport_IsNeverPromotedToBuyOrRetestZone()
    {
        var levels = TradingTechnicalEvidenceProjector.Project(Input(manualEntry: false));

        Assert.Contains(levels, level => level.Kind == "Support");
        Assert.DoesNotContain(levels, level => level.Kind is "BuyZone" or "RetestZone");
    }

    [Fact]
    public void SupportedManualBuyRetest_CanBeDescribedAsRetestWithoutBecomingActionable()
    {
        var levels = TradingTechnicalEvidenceProjector.Project(Input(manualEntry: true));

        var retest = Assert.Single(levels, level => level.Kind == "RetestZone");
        Assert.Equal("VerifiedStructural", retest.Classification);
        Assert.Contains("does not create an entry", retest.NextCondition);
    }

    [Fact]
    public void UnderlyingCdrLevel_KeepsDistanceUnavailable()
    {
        var levels = TradingTechnicalEvidenceProjector.Project(Input(manualEntry: true) with
        {
            UsesUnderlying = true,
            AnalysisCurrency = "USD",
        });

        var retest = Assert.Single(levels, level => level.Kind == "RetestZone");
        Assert.False(retest.IsDistanceComparable);
        Assert.Null(retest.DistancePct);
        Assert.Contains("CDR", retest.DistanceUnavailableReason);
    }

    [Fact]
    public void TransitionLevel_WithoutSupportResistanceOrBreakState_IsNotInvented()
    {
        var input = Input(manualEntry: true);
        var transition = input.Scan!.PriceStructure with
        {
            KeyLevelType = "CONFLUENCE_ZONE",
            KeyLevelRole = "TRANSITION",
            KeyLevelState = "NONE",
        };
        var scan = input.Scan!;
        scan.PriceStructure = transition;

        var levels = TradingTechnicalEvidenceProjector.Project(input with { Scan = scan });

        Assert.Empty(levels);
    }

    private static TradingTechnicalProjectionInput Input(bool manualEntry)
    {
        var structure = PriceStructureResult.None with
        {
            Atr = 0.75m,
            KeyLevelPrice = 19.50m,
            KeyLevelLow = 19.40m,
            KeyLevelHigh = 19.60m,
            KeyLevelType = "Confirmed swing low",
            KeyLevelRole = "SUPPORT",
            KeyLevelState = "SUPPORT_TEST",
            KeyLevelQuality = 5,
            KeyLevelSources = ["SwingLow", "EMA20"],
        };
        var scan = new RsiScanResult
        {
            Symbol = "PMX.TO",
            AnalysisTicker = "PMX.TO",
            AnalysisMarket = "CA",
            AnalysisCurrency = "CAD",
            CurrentPrice = 20m,
            TradingDate = new DateOnly(2026, 12, 24),
            ScannedAt = new DateTime(2026, 12, 24, 21, 10, 0, DateTimeKind.Utc),
            DailyAtr = 0.75m,
            PriceStructure = structure,
        };
        return new TradingTechnicalProjectionInput(
            scan.Symbol, scan.AnalysisTicker, false, scan.AnalysisCurrency, scan.CurrentPrice,
            scan.TradingDate, scan.ScannedAt, null, null, scan, false, false, manualEntry);
    }
}
