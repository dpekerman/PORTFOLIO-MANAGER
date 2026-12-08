using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>#27 role-neutral Technical Status: six statuses, precedence, and independence from the Watchlist role. Synthetic scans only.</summary>
public sealed class Pm027TechnicalStatusTests
{
    private static readonly DateTime Stamp = new(2026, 10, 20, 21, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Session = new(2026, 10, 20);

    private static EvidenceAssessment Fresh() => new(EvidenceHealth.Fresh, [], Session, Session);

    /// <summary>Uptrend-intact, mid-RSI scan with no structure: Neutral / Consolidating.</summary>
    private static RsiScanResult Neutral(string symbol = "AAA", Action<RsiScanResult>? tweak = null)
    {
        var scan = new RsiScanResult
        {
            Symbol = symbol, AnalysisTicker = symbol, AnalysisCurrency = "USD",
            Rsi = 50m, RsiSignal = 50m, RsiSignalAvailable = true, CurrentPrice = 100m, DayHigh = 101m, DayLow = 99m,
            OpenPrice = 100m, PreviousClose = 100m, VolumeRatio = 1.0m, MacdHistogram = 0.1m, MacdHistDelta = -0.1m,
            Ema9Price = 99m, Ema10Price = 98m, Ema20Price = 96m, Sma20Price = 95m, Sma50Price = 90m, Sma200 = 80m, Has200Dma = true,
            Status = SignalStatus.Neutral, ScanType = ScanType.Neutral, FibZone = "Neutral",
            TradingDate = Session, ScannedAt = Stamp, PriceStructure = PriceStructureResult.None,
        };
        tweak?.Invoke(scan);
        return scan;
    }

    private static PriceStructureResult Structure(string role, string state) =>
        PriceStructureResult.None with { KeyLevelRole = role, KeyLevelState = state };

    private static string Classify(RsiScanResult scan) => TechnicalStatusClassifier.Classify(scan, Fresh()).Status;

    [Fact]
    public void Neutral_WhenReliableEvidenceShowsNothingStronger() =>
        Assert.Equal(TechnicalStatuses.NeutralConsolidating, Classify(Neutral()));

    [Fact]
    public void ActiveBuyTrigger_WithFallingKnife_IsBearish_AndReportsTheConflict()
    {
        var scan = Neutral(tweak: s =>
        {
            s.Rsi = 22m; s.RsiSignal = 26m; s.CurrentPrice = 80m; s.DayHigh = 82m; s.DayLow = 74m;
            s.VolumeRatio = 1.4m; s.MacdHistDelta = 0.05m; s.Ema9Price = 79m; s.Ema10Price = 84m; s.Ema20Price = 90m; s.Sma50Price = 100m;
        });
        var status = TechnicalStatusClassifier.Classify(scan, Fresh());
        Assert.Equal(TechnicalStatuses.BearishTrendDamage, status.Status);
        Assert.Contains(status.Conflicts, c => c.Contains("Active Buy Trigger"));
    }

    [Fact]
    public void FibonacciTrendDamage_And_HardNegativeStructure_AreBearish()
    {
        Assert.Equal(TechnicalStatuses.BearishTrendDamage, Classify(Neutral(tweak: s => s.FibZone = "Trend Damage")));
        Assert.Equal(TechnicalStatuses.BearishTrendDamage,
            Classify(Neutral(tweak: s => s.PriceStructure = Structure("SUPPORT", "BREAKDOWN_CONFIRMED"))));
    }

    [Fact]
    public void ConfirmedBreakout_WithoutHardNegatives_IsBullishConfirmation()
    {
        Assert.Equal(TechnicalStatuses.BullishConfirmation,
            Classify(Neutral(tweak: s => s.PriceStructure = Structure("RESISTANCE", "BREAKOUT_CONFIRMED"))));
        Assert.Equal(TechnicalStatuses.BullishConfirmation,
            Classify(Neutral(tweak: s => s.PriceStructure = Structure("SUPPORT", "SUPPORT_RECLAIM"))));
    }

    [Fact]
    public void OversoldWithSupportTest_ButNoConfirmation_IsReversalDeveloping()
    {
        var scan = Neutral(tweak: s =>
        {
            s.Rsi = 28m; s.RsiSignal = 25m; s.CurrentPrice = 80m; s.Ema10Price = 84m; s.Ema20Price = 90m; s.Sma50Price = 100m;
            s.PriceStructure = Structure("SUPPORT", "SUPPORT_TEST");
        });
        Assert.Equal(TechnicalStatuses.ReversalDeveloping, Classify(scan));
    }

    [Fact]
    public void OversoldRsiAlone_WithoutSupport_IsNotConfirmation()
    {
        var scan = Neutral(tweak: s => { s.Rsi = 28m; s.RsiSignal = 25m; s.CurrentPrice = 95m; s.Sma50Price = 100m; });
        Assert.NotEqual(TechnicalStatuses.BullishConfirmation, Classify(scan));
    }

    [Fact]
    public void ExtensionOutranksBullishConfirmation_ButNotStructuralDamage()
    {
        void Extend(RsiScanResult s) { s.Rsi = 76m; s.RsiSignal = 72m; }
        var confirmedAndExtended = Neutral(tweak: s => { Extend(s); s.PriceStructure = Structure("RESISTANCE", "BREAKOUT_CONFIRMED"); });
        var status = TechnicalStatusClassifier.Classify(confirmedAndExtended, Fresh());
        Assert.Equal(TechnicalStatuses.ExtendedPullback, status.Status);
        Assert.Contains(status.Conflicts, c => c.Contains("extended"));

        Assert.Equal(TechnicalStatuses.BearishTrendDamage, Classify(Neutral(tweak: s => { Extend(s); s.FibZone = "Trend Damage"; })));
    }

    [Fact]
    public void ElvaLike_WedgeBreakoutWithoutConfirmedClose_BelowBearishMaStack_IsBearish()
    {
        var scan = Neutral("ELVA.TO", s =>
        {
            s.Rsi = 45.69m; s.RsiSignal = 44m; s.CurrentPrice = 5.89m; s.DayHigh = 5.97m; s.DayLow = 5.66m;
            s.Ema9Price = 5.59m; s.Ema10Price = 5.7m; s.Ema20Price = 5.93m; s.Sma50Price = 7.22m; s.Sma200 = 10.89m;
            s.FibZone = "Deep Pullback";
            s.PriceStructure = PriceStructureResult.None with
            {
                PrimaryPatternType = "FALLING_WEDGE", PrimaryPatternState = "BREAKOUT",
                KeyLevelRole = "RESISTANCE", KeyLevelState = "RESISTANCE_TEST", BreakoutTriggerPrice = 6.0516m,
            };
        });
        var status = TechnicalStatusClassifier.Classify(scan, Fresh());
        Assert.Equal(TechnicalStatuses.BearishTrendDamage, status.Status);
        Assert.Contains("200 > 50 > Price", status.Reason);
        Assert.Contains(status.Conflicts, c => c.Contains("verified trigger"));
    }

    [Fact]
    public void WedgeBreakoutPattern_NeedsACloseAboveItsVerifiedTrigger_AndNeverAssumesOne()
    {
        RsiScanResult Wedge(decimal? trigger, decimal close) => Neutral(tweak: s =>
        {
            s.CurrentPrice = close;
            s.PriceStructure = PriceStructureResult.None with
            {
                PrimaryPatternType = "FALLING_WEDGE", PrimaryPatternState = "BREAKOUT", BreakoutTriggerPrice = trigger,
            };
        });
        Assert.Equal(TechnicalStatuses.BullishConfirmation, Classify(Wedge(100m, 101m)));
        Assert.NotEqual(TechnicalStatuses.BullishConfirmation, Classify(Wedge(100m, 99m)));
        Assert.NotEqual(TechnicalStatuses.BullishConfirmation, Classify(Wedge(null, 101m)));
        Assert.NotEqual(TechnicalStatuses.BullishConfirmation, Classify(Wedge(0m, 101m)));
    }

    [Fact]
    public void BearishMaStack_OutranksExtension_ButNotMissingData()
    {
        void Stack(RsiScanResult s) { s.CurrentPrice = 50m; s.Sma50Price = 60m; s.Sma200 = 90m; s.Ema20Price = 55m; s.ChaseRisk = "Chase risk"; }
        Assert.Equal(TechnicalStatuses.BearishTrendDamage, Classify(Neutral(tweak: Stack)));
        var stale = new EvidenceAssessment(EvidenceHealth.Stale, [FinalActionStatusResolver.AwaitingStaleData], Session, Session.AddDays(-3));
        Assert.Equal(TechnicalStatuses.DataUnavailable, TechnicalStatusClassifier.Classify(Neutral(tweak: Stack), stale).Status);
    }

    [Fact]
    public void ChaseRisk_IsExtended() =>
        Assert.Equal(TechnicalStatuses.ExtendedPullback, Classify(Neutral(tweak: s => s.ChaseRisk = "Chase risk")));

    [Fact]
    public void StaleMissingOrAbsentEvidence_IsDataUnavailable_NeverNeutral()
    {
        var stale = new EvidenceAssessment(EvidenceHealth.Stale, [FinalActionStatusResolver.AwaitingStaleData], Session, Session.AddDays(-3));
        Assert.Equal(TechnicalStatuses.DataUnavailable, TechnicalStatusClassifier.Classify(Neutral(), stale).Status);
        Assert.Equal(TechnicalStatuses.DataUnavailable, TechnicalStatusClassifier.Classify(null, stale).Status);
        // A fresh quote does not rescue a scan whose essential indicators are missing.
        Assert.Equal(TechnicalStatuses.DataUnavailable, Classify(Neutral(tweak: s => s.Rsi = 0m)));
        Assert.Equal(TechnicalStatuses.DataUnavailable, Classify(Neutral(tweak: s => s.Sma50Price = 0m)));
    }

    [Fact]
    public void Explanation_CarriesReason_Indicators_Session_AndFreshness()
    {
        var status = TechnicalStatusClassifier.Classify(Neutral(), Fresh());
        Assert.False(string.IsNullOrWhiteSpace(status.Reason));
        Assert.Contains(status.Indicators, i => i.StartsWith("RSI "));
        Assert.Equal(Session, status.DataSession);
        Assert.Equal("Fresh", status.Freshness);
        Assert.Equal("Neutral / Consolidating", status.Label);
    }

    private sealed class FakeScanner(params RsiScanResult[] results) : IRsiScannerService
    {
        public Task<List<RsiScanResult>> AnalyzeSymbolsAsync(IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default)
        {
            var wanted = symbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(results.Where(r => wanted.Contains(r.Symbol)).ToList());
        }

        public Task<ScannerResponse> ScanAsync(IEnumerable<string>? extraSymbols = null, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task WatchlistRows_ShowTheSameTechnicalStatus_ForAnyStoredRole_WhileFinalActionStaysRoleAware()
    {
        var expected = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor("CORE.TO", null));
        RsiScanResult Scan(string symbol) => Neutral(symbol, s =>
        {
            s.TradingDate = expected;
            s.PriceStructure = Structure("RESISTANCE", "BREAKOUT_CONFIRMED");
        });
        var roles = new Dictionary<string, string> { ["CORE.TO"] = "Core", ["SWING.TO"] = "Swing", ["SPEC.TO"] = "Speculative" };

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var (symbol, role) in roles) db.WatchlistItems.Add(new WatchlistItem { UserId = "u", Symbol = symbol, Role = role });
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = "u", SnapshotJson = JsonSerializer.Serialize(new List<PortfolioSummaryDto>()) });
        await db.SaveChangesAsync();
        var service = new FinalActionService(db, new FakeScanner(roles.Keys.Select(Scan).ToArray()),
            new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);

        var rows = (await service.EvaluateAsync("u", fresh: true)).Snapshot.Watchlist;

        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(TechnicalStatuses.BullishConfirmation, r.TechnicalStatus?.Status));
        Assert.Single(rows.Select(r => r.TechnicalStatus!.Reason).Distinct());
        Assert.Equal(roles["SWING.TO"], rows.Single(r => r.Symbol == "SWING.TO").Role);
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.FinalAction)));
    }

    [Fact]
    public async Task PortfolioRows_CarryTheSameRoleNeutralTechnicalStatus_AsTheWatchlist_ForAnyHoldingRole()
    {
        var expected = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor("HELDA.TO", null));
        RsiScanResult Scan(string symbol) => Neutral(symbol, s =>
        {
            s.TradingDate = expected;
            s.PriceStructure = Structure("RESISTANCE", "BREAKOUT_CONFIRMED");
        });
        PortfolioSummaryDto Held(int id, string symbol, string role) => new(
            new PortfolioItemDto(id, symbol, symbol, 10m, 50m, "", "", false, false, null, DateTime.UtcNow.AddDays(-30),
                "OPEN", "TFSA_D_TD", DateTime.UtcNow.AddDays(-30), null, null, role, null, null, null),
            new StockQuote { Symbol = symbol, CurrentPrice = 100m },
            PriceStructureResult.None);

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.WatchlistItems.Add(new WatchlistItem { UserId = "u", Symbol = "WATCH.TO", Role = "Core" });
        var held = new[] { Held(1, "HELDA.TO", "Core"), Held(2, "HELDB.TO", "Speculative") };
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = "u", SnapshotJson = JsonSerializer.Serialize(held, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        var service = new FinalActionService(db, new FakeScanner(new[] { "WATCH.TO", "HELDA.TO", "HELDB.TO" }.Select(Scan).ToArray()),
            new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);

        var snapshot = (await service.EvaluateAsync("u", fresh: true)).Snapshot;

        Assert.Equal(2, snapshot.Portfolio.Count);
        var watch = snapshot.Watchlist.Single().TechnicalStatus!;
        Assert.All(snapshot.Portfolio, r =>
        {
            Assert.Equal(watch.Status, r.TechnicalStatus?.Status);
            Assert.Equal(watch.Reason, r.TechnicalStatus!.Reason);
            Assert.Equal(watch.DataSession, r.TechnicalStatus.DataSession);
        });
    }
}
