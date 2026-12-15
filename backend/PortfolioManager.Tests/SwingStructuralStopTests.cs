using System.Text.Json;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

/// <summary>Policy pm029-swing-structural-stop-v1: a confirmed swing low may stand in only for a MISSING staged RSI stop; every existing control still applies.</summary>
public sealed class SwingStructuralStopTests
{
    private static readonly DateOnly Session = new(2026, 11, 13);
    private static readonly DateTime Now = new(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);

    private static RsiScanResult Scan(decimal stop = 0m, decimal week52High = 110m, decimal price = 100m, decimal atr = 2m) => new()
    {
        Symbol = "TEST", AnalysisTicker = "TEST", AnalysisMarket = "US", AnalysisCurrency = "USD", TradingDate = Session,
        ScannedAt = Now.AddHours(-1), CurrentPrice = price, DailyAtr = atr, DynamicStopLoss = stop, Week52High = week52High,
    };

    private static StructuralStopEvidence Support(decimal level, string currency = "USD", DateOnly? session = null) =>
        new(level, session ?? Session.AddDays(-5), currency);

    private static MarketDailyClose[] History()
    {
        var days = new List<DateOnly> { Session };
        while (days.Count < 12) days.Insert(0, TradingCalendar.PreviousTradingDay(days[0], MarketExchange.Nyse));
        decimal[] lows = [98, 97, 95, 97, 98, 99, 100, 100, 99, 98, 98, 99];
        decimal[] highs = [102, 102, 103, 103, 105, 108, 111, 108, 105, 103, 102, 102];
        return days.Select((day, index) => new MarketDailyClose(day, 100m, 100m, highs[index], lows[index], 1000, true, "USD")).ToArray();
    }

    // Dec 14 2026 stored snapshot: Neutral RSI (50-56), confirmed support, no staged stop.
    [Theory]
    [InlineData("AVGO", 348.12, 19.1995, 300.75, 495.0, 369.26)]
    [InlineData("WDC", 315.35, 24.4253, 288.91, 799.87, 344.80)]
    [InlineData("ROL", 37.79, 1.0927, 35.47, 66.14, 38.29)]
    public void NeutralRsiCandidatesGetAStructuralStopAndAreGradedNotHidden(
        string symbol, double entry, double atr, double support, double high52, double resistance)
    {
        var scan = Scan(0m, (decimal)high52, (decimal)entry, (decimal)atr);
        scan.Symbol = symbol;

        var legacy = TradeSetupResolver.Resolve(scan, Session);
        Assert.Equal(SetupKind.Unavailable, legacy.Kind);
        Assert.Equal([OpportunityReasons.NoValidStop, OpportunityReasons.DynamicStopMissing], legacy.ReasonCodes);
        Assert.Null(legacy.StopSource);

        var setup = TradeSetupResolver.Resolve(scan, Session, Support((decimal)support));

        Assert.Equal(SetupKind.ValidCandidate, setup.Kind);
        Assert.Equal((decimal)support, setup.Stop);
        Assert.Equal(SwingStopSources.StructuralSwingLow, setup.StopSource);
        Assert.Equal((decimal)support, setup.StructuralLevel);
        Assert.Equal(SwingStopSources.PolicyVersion, setup.PolicyVersion);
        Assert.Empty(setup.ReasonCodes);
        Assert.Equal(((decimal)entry - (decimal)support) / (decimal)atr, setup.StopDistanceAtr);
        Assert.InRange(setup.StopDistanceAtr!.Value, 0.5m, 4m);

        // A valid calculated setup is not an entry recommendation: nearby confirmed resistance keeps its quality Poor, never Unavailable.
        var (status, conservative) = SetupQualityCalculator.GradeSwing(scan, setup, setup.Stop!.Value, (decimal)support, (decimal)resistance,
            structureVerified: true, noReasons: true);
        Assert.Equal("Poor", status);
        Assert.True(conservative < OpportunityScoringConfig.ActionableRewardRisk);
    }

    [Fact]
    public void ExistingValidRsiStopIsPreservedUnchanged()
    {
        var scan = Scan(96m);
        var legacy = TradeSetupResolver.Resolve(scan, Session);
        var withPolicy = TradeSetupResolver.Resolve(scan, Session, Support(95m));

        Assert.Equal(legacy with { }, withPolicy with { StopSource = null, StructuralLevel = null, PolicyVersion = null });
        Assert.Equal(96m, withPolicy.Stop);
        Assert.Equal(SwingStopSources.StagedRsi, withPolicy.StopSource);
        Assert.Null(withPolicy.StructuralLevel);
    }

    [Theory]
    [InlineData(100.5, OpportunityReasons.StopAtOrAboveEntry)]   // directionally invalid
    [InlineData(99.9, OpportunityReasons.StopOutsideVolatilityBand)] // too tight
    [InlineData(80, OpportunityReasons.StopOutsideVolatilityBand)]   // too wide
    public void ExistingRejectedRsiStopIsNeverReplacedByTheStructuralStop(double stop, string reason)
    {
        var scan = Scan((decimal)stop);
        var legacy = TradeSetupResolver.Resolve(scan, Session);
        var withPolicy = TradeSetupResolver.Resolve(scan, Session, Support(95m));

        Assert.Equal(SetupKind.Unavailable, withPolicy.Kind);
        Assert.Null(withPolicy.Stop);
        Assert.Contains(reason, withPolicy.ReasonCodes);
        Assert.Equal(legacy.ReasonCodes, withPolicy.ReasonCodes);
        Assert.Equal(SwingStopSources.StagedRsi, withPolicy.StopSource);
        Assert.Null(withPolicy.StructuralLevel);

        var quality = SetupQualityCalculator.Evaluate(scan, History(), Session, Now, true, structuralStopPolicy: true);
        Assert.Equal((decimal)stop, quality.ProposedStop);
        Assert.Equal(SwingStopSources.StagedRsi, quality.StopSource);
    }

    [Fact]
    public void MissingBrokenOrAboveEntrySupportKeepsUnavailableWithMeaningfulReasons()
    {
        var none = TradeSetupResolver.Resolve(Scan(), Session, new StructuralStopEvidence(null, null, "USD"));
        Assert.Equal(SetupKind.Unavailable, none.Kind);
        Assert.Equal([OpportunityReasons.NoValidStop, OpportunityReasons.DynamicStopMissing, OpportunityReasons.StructuralStopUnavailable], none.ReasonCodes);
        Assert.Null(none.StopSource);

        // Price below every confirmed swing low: nothing below entry.
        var below = SetupQualityCalculator.Evaluate(Scan(price: 94m), History(), Session, Now, true, structuralStopPolicy: true);
        Assert.Equal("Unavailable", below.Status);
        Assert.Null(below.ProposedStop);
        Assert.Contains("ConfirmedSupportUnavailable", below.ReasonCodes);
        Assert.Contains(OpportunityReasons.StructuralStopUnavailable, below.ReasonCodes);

        // A later close below the pivot breaks it: no longer eligible.
        var broken = History();
        broken[^1] = broken[^1] with { Close = 94m, Low = 93m };
        var brokenResult = SetupQualityCalculator.Evaluate(Scan(), broken, Session, Now, true, structuralStopPolicy: true);
        Assert.Null(brokenResult.Support);
        Assert.Equal("Unavailable", brokenResult.Status);
        Assert.Contains(OpportunityReasons.StructuralStopUnavailable, brokenResult.ReasonCodes);

        var above = TradeSetupResolver.Resolve(Scan(), Session, Support(101m));
        Assert.Equal([OpportunityReasons.NoValidStop, OpportunityReasons.StopAtOrAboveEntry], above.ReasonCodes);
        Assert.Equal(SwingStopSources.StructuralSwingLow, above.StopSource);
        Assert.Null(above.Stop);
    }

    [Theory]
    [InlineData(99.5, 2, 110)]   // 0.25 ATR: unrealistically tight
    [InlineData(90, 2, 110)]     // 5 ATR: too wide
    [InlineData(80, 10, 150)]    // 2 ATR but 20 % risk
    public void StructuralStopMustPassTheExistingVolatilityAndRiskLimits(double level, double atr, double high52)
    {
        var setup = TradeSetupResolver.Resolve(Scan(0m, (decimal)high52, 100m, (decimal)atr), Session, Support((decimal)level));

        Assert.Equal(SetupKind.Unavailable, setup.Kind);
        Assert.Equal([OpportunityReasons.StopOutsideVolatilityBand], setup.ReasonCodes);
        Assert.Null(setup.Stop);
        Assert.Equal((decimal)level, setup.StructuralLevel);
        Assert.Equal(SwingStopSources.StructuralSwingLow, setup.StopSource);
    }

    [Fact]
    public void ValidStopWithInsufficientRewardRiskKeepsItsClassification()
    {
        var scan = Scan(0m, week52High: 103m);
        var setup = TradeSetupResolver.Resolve(scan, Session, Support(95m));
        Assert.Equal(SetupKind.NotActionable, setup.Kind);
        Assert.Equal(95m, setup.Stop);

        var quality = SetupQualityCalculator.Evaluate(scan, History(), Session, Now, true, structuralStopPolicy: true);
        Assert.Equal("Poor", quality.Status);
        Assert.Equal(95m, quality.ProposedStop);
    }

    [Fact]
    public void StaleMissingFutureOrCrossCurrencyEvidenceIsRejected()
    {
        var stale = Scan();
        stale.TradingDate = Session.AddDays(-1);
        Assert.Equal([OpportunityReasons.StaleScan], TradeSetupResolver.Resolve(stale, Session, Support(95m)).ReasonCodes);
        Assert.Equal([OpportunityReasons.NoScan], TradeSetupResolver.Resolve(null, Session, Support(95m)).ReasonCodes);

        Assert.Contains(OpportunityReasons.StructuralStopUnavailable, TradeSetupResolver.Resolve(Scan(), Session, Support(95m, "CAD")).ReasonCodes);
        Assert.Contains(OpportunityReasons.StructuralStopUnavailable,
            TradeSetupResolver.Resolve(Scan(), Session, Support(95m, session: Session.AddDays(1))).ReasonCodes);

        var futureBar = History().Append(new MarketDailyClose(Session.AddDays(1), 100, 100, 101, 99, 1)).ToArray();
        var structure = SetupQualityCalculator.ConfirmStructure(Scan(), futureBar, Session, Now);
        Assert.Contains("StructuralHistoryUnavailable", structure.ReasonCodes);
        Assert.Null(structure.Support);
    }

    [Fact]
    public void MissingStructuralTargetKeepsTheStopSourceButStaysUnavailable()
    {
        var setup = TradeSetupResolver.Resolve(Scan(0m, week52High: 100.5m), Session, Support(95m));
        Assert.Equal(SetupKind.Unavailable, setup.Kind);
        Assert.Equal([OpportunityReasons.NoStructuralTarget], setup.ReasonCodes);
        Assert.Equal(SwingStopSources.StructuralSwingLow, setup.StopSource);
    }

    [Fact]
    public void PivotsAreConfirmedOnlyByBarsAvailableAtTheEvaluationSession()
    {
        var all = History();
        var evaluationDay = all[5].Date;
        var asOfThatDay = SetupQualityCalculator.ConfirmStructure(ScanOn(evaluationDay), all.Take(6).ToArray(), evaluationDay, Now);
        Assert.Equal(95m, asOfThatDay.Support);
        Assert.Equal(all[2].Date, asOfThatDay.SupportSession);

        // Handing the evaluation bars from after its session is rejected rather than silently used to confirm a level.
        var leaked = SetupQualityCalculator.ConfirmStructure(ScanOn(evaluationDay), all, evaluationDay, Now);
        Assert.Null(leaked.Support);
        Assert.Contains("StructuralHistoryUnavailable", leaked.ReasonCodes);
    }

    private static RsiScanResult ScanOn(DateOnly day) { var scan = Scan(); scan.TradingDate = day; return scan; }

    [Fact]
    public void PolicyIsOffByDefaultAndSwingGradingUsesTheStructuralStopOnlyWhenEnabled()
    {
        var scan = Scan(0m);
        var off = SetupQualityCalculator.Evaluate(scan, History(), Session, Now, true);
        Assert.Equal("Unavailable", off.Status);
        Assert.Null(off.ProposedStop);
        Assert.Null(off.StopSource);
        Assert.Equal(SetupQualityCalculator.PolicyVersion, off.PolicyVersion);
        Assert.Contains("NoValidStop", off.ReasonCodes);

        var on = SetupQualityCalculator.Evaluate(scan, History(), Session, Now, true, structuralStopPolicy: true);
        Assert.Equal("Good", on.Status);
        Assert.Equal(95m, on.ProposedStop);
        Assert.Equal(95m, on.Support);
        Assert.Equal(SwingStopSources.StructuralSwingLow, on.StopSource);
        Assert.Equal(95m, on.StructuralLevel);
        Assert.Equal(SwingStopSources.PolicyVersion, on.PolicyVersion);
        Assert.DoesNotContain("NoValidStop", on.ReasonCodes);
        Assert.Equal(0m, scan.DynamicStopLoss);
    }

    [Fact]
    public void StrategicSetupIsIdenticalWhateverTheSwingPolicy()
    {
        var scan = Scan(0m);
        var baseline = SetupQualityCalculator.EvaluateStrategic(scan, History(), Session, Now);
        var shared = SetupQualityCalculator.EvaluateStrategic(scan, History(), Session, Now,
            SetupQualityCalculator.ConfirmStructure(scan, History(), Session, Now));
        Assert.Equal(JsonSerializer.Serialize(baseline), JsonSerializer.Serialize(shared));
        Assert.Equal(SetupQualityCalculator.StrategicPolicyVersion, baseline.PolicyVersion);
        Assert.Null(baseline.StopSource);
    }

    [Fact]
    public void ContractsStayBackwardCompatibleWithSnapshotsStoredBeforeThePolicy()
    {
        const string oldSetup = """{"kind":"Unavailable","entry":348.12,"stop":null,"target":null,"targetSource":null,"rewardRisk":null,"riskPct":null,"rewardPct":null,"stopDistanceAtr":null,"currency":"USD","reasonCodes":["NoValidStop","DynamicStopMissing"],"isScorable":false}""";
        var result = JsonSerializer.Deserialize<TradeSetupResult>(oldSetup, OpportunityService.Json)!;
        Assert.Equal(SetupKind.Unavailable, result.Kind);
        Assert.Null(result.StopSource);
        Assert.Null(result.PolicyVersion);

        const string oldDto = """{"kind":"Unavailable","entry":1,"stop":null,"target":null,"targetSource":null,"rewardRisk":null,"riskPct":null,"rewardPct":null,"stopDistanceAtr":null,"currency":"USD","reasonCodes":[]}""";
        var dto = JsonSerializer.Deserialize<OpportunitySetupDto>(oldDto, OpportunityService.Json)!;
        Assert.Null(dto.StopSource);
        Assert.Null(dto.StructuralLevel);

        var fresh = TradeSetupResolver.Resolve(Scan(), Session, Support(95m));
        var round = JsonSerializer.Deserialize<TradeSetupResult>(JsonSerializer.Serialize(fresh, OpportunityService.Json), OpportunityService.Json)!;
        Assert.Equal(SwingStopSources.StructuralSwingLow, round.StopSource);
        Assert.Equal(95m, round.StructuralLevel);
    }
}
