using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

/// <summary>
/// #25 Candidate Action: the Swing / Strategic entry decision for a potential separate position, independent of the Watchlist role and
/// of the roles of any existing holding. Synthetic in-memory rows only; no market data.
/// </summary>
public sealed class Pm025CandidateActionTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTime Stamp = new(2026, 10, 20, 21, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = DateTime.UtcNow;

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

    private static DateOnly Expected(string symbol) => TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor(symbol, null));

    /// <summary>Confirmed support bounce with accelerating momentum: an entry for Swing and for Strategic (same shape as the Strategic add tests).</summary>
    private static RsiScanResult Entry(string symbol, string currency = "CAD", Action<RsiScanResult>? tweak = null)
    {
        var scan = new RsiScanResult
        {
            Symbol = symbol, AnalysisTicker = symbol, AnalysisCurrency = currency,
            Rsi = 22m, RsiSignal = 26m, RsiSignalAvailable = true, CurrentPrice = 80m, ChangePercent = 0.4m, DayHigh = 82m, DayLow = 74m,
            OpenPrice = 79m, PreviousClose = 79.7m, VolumeRatio = 1.4m, MacdHistogram = -0.3m, MacdHistDelta = 0.05m,
            Ema9Price = 79m, Ema10Price = 84m, Ema20Price = 90m, Sma20Price = 92m, Sma50Price = 100m, Sma200 = 70m, Has200Dma = true,
            Status = SignalStatus.Neutral, ScanType = ScanType.Neutral, Week52High = 140m, FibZone = "Deep Pullback",
            TradingDate = Expected(symbol), ScannedAt = Stamp,
            PriceStructure = PriceStructureResult.None with { KeyLevelRole = "SUPPORT", KeyLevelState = "BOUNCE_CONFIRMED" },
        };
        tweak?.Invoke(scan);
        return scan;
    }

    private static PortfolioSummaryDto Lot(int id, string symbol, string role, string account, decimal shares, decimal price = 100m,
        string sector = "Tech", string currency = "CAD", bool quoted = true) => new(
        new PortfolioItemDto(id, symbol, symbol, shares, price, sector, "", false, false, null, Stamp, "OPEN", account, Stamp.AddDays(-30), null, null,
            role, null, null, null, "Hold", "hold", "INFORMATIONAL", Stamp),
        quoted ? new StockQuote { Symbol = symbol, CurrentPrice = price, Currency = currency } : null,
        PriceStructureResult.None);

    private static PortfolioSummaryDto Other() => Lot(99, "OTHER.TO", "Strategic", "TFSA", 100m, sector: "Health");

    private sealed record Setup(FinalActionService Service, FinalActionEvaluation Evaluation);

    private static async Task<Setup> SetUpAsync(
        IEnumerable<PortfolioSummaryDto> lots, string[] watchlist, RsiScanResult[] scans, decimal swingLimit = 10m, decimal strategicLimit = 70m,
        decimal? sectorTarget = null, Dictionary<string, string>? watchlistRoles = null, Dictionary<string, string>? watchlistQuoteSectors = null,
        string sectorTargetName = "Tech")
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var w in watchlist) db.WatchlistItems.Add(new WatchlistItem { UserId = "u", Symbol = w, Role = watchlistRoles?.GetValueOrDefault(w) ?? "Strategic" });
        if (watchlistQuoteSectors is not null)
            db.WatchlistSnapshots.Add(new WatchlistSnapshot
            {
                UserId = "u",
                SnapshotJson = JsonSerializer.Serialize(watchlistQuoteSectors.Select(kv => new WatchlistSummaryDto(
                    new WatchlistItemDto(1, kv.Key, "", Stamp), new StockQuote { Symbol = kv.Key, Sector = kv.Value })).ToList(), Json),
            });
        db.SinglePositionLimits.AddRange(
            new SinglePositionLimit { Role = "Swing", TargetPct = swingLimit },
            new SinglePositionLimit { Role = "Strategic", TargetPct = strategicLimit },
            new SinglePositionLimit { Role = "Core", TargetPct = strategicLimit });
        if (sectorTarget is { } t) db.AllocationSectorTargets.Add(new AllocationSectorTarget { Sector = sectorTargetName, TargetPct = t });
        foreach (var n in new[] { "MARGIN", "TFSA" }) db.AccountTypes.Add(new AccountType { Name = n, NormalizedName = n });
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = "u", SnapshotJson = JsonSerializer.Serialize(lots.ToList(), Json) });
        await db.SaveChangesAsync();
        var service = new FinalActionService(db, new FakeScanner(scans), new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        return new Setup(service, await service.EvaluateAsync("u", fresh: true));
    }

    private static FinalActionResultDto Candidate(Setup s, string symbol, string role, RsiScanResult? scan = null) =>
        FinalActionService.EvaluateCandidate(symbol, role, scan ?? s.Evaluation.Scans.GetValueOrDefault(symbol),
            new Dictionary<string, ValueScreenerResult>(), s.Evaluation.Portfolio, Now);

    [Fact]
    public async Task UnownedSymbol_IsEvaluatedPerRole_WithTheWatchlistEntryRulesOfThatRole()
    {
        var swingWatch = Entry("SW.TO");
        var strategicWatch = Entry("ST.TO");
        var s = await SetUpAsync([Other()], ["SW.TO", "ST.TO"], [swingWatch, strategicWatch, Entry("OTHER.TO")],
            watchlistRoles: new() { ["SW.TO"] = "Swing", ["ST.TO"] = "Strategic" });
        var watchSwing = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "SW.TO");
        var watchStrategic = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");

        // The same symbol, regardless of its Watchlist role, gets the decision of the role being evaluated.
        var asSwing = Candidate(s, "ST.TO", "Swing");
        var asStrategic = Candidate(s, "SW.TO", "Strategic");
        Assert.Equal("Swing", asSwing.Role);
        Assert.Equal("Strategic", asStrategic.Role);
        Assert.Equal(watchSwing.FinalAction, Candidate(s, "SW.TO", "Swing").FinalAction);
        Assert.Equal(watchStrategic.FinalAction, Candidate(s, "ST.TO", "Strategic").FinalAction);
        Assert.Equal(FinalActionService.CandidateSource, asSwing.Source);
    }

    [Fact]
    public async Task CoreHolding_IsEvaluatedAsASeparateSwingCandidate_AgainstTheSwingLimit_WithoutTouchingTheHolding()
    {
        // 60 % of the portfolio is held as Core; a Swing position is limited to 10 %.
        var s = await SetUpAsync([Lot(1, "MIX.TO", "Core", "TFSA", 60m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 40m, sector: "Health")], [], [Entry("MIX.TO")]);
        var before = JsonSerializer.Serialize(s.Evaluation.Snapshot.Portfolio, Json);

        var swing = Candidate(s, "MIX.TO", "Swing");
        var strategic = Candidate(s, "MIX.TO", "Strategic");

        Assert.Equal("Hold / No Add", swing.FinalAction);
        Assert.Contains("ADD_BLOCKED_POSITION_LIMIT", swing.ReasonCodes!);
        Assert.False(swing.IsActionable);
        Assert.Contains("CANDIDATE_SEPARATE_POSITION", swing.ReasonCodes!);
        Assert.Equal("Core", s.Evaluation.Portfolio.OpenHoldings.Single(h => h.Item.Symbol == "MIX.TO").Item.HoldingRole);
        Assert.Equal(before, JsonSerializer.Serialize(s.Evaluation.Snapshot.Portfolio, Json));

        // The Strategic limit (70 %) leaves room, so the entry stands.
        Assert.NotEqual("Hold / No Add", strategic.FinalAction);
        Assert.DoesNotContain("ADD_BLOCKED_POSITION_LIMIT", strategic.ReasonCodes!);
    }

    [Fact]
    public async Task StrategicHolding_AsSwingCandidate_IsBlockedByTheSwingLimit()
    {
        var s = await SetUpAsync([Lot(1, "MIX.TO", "Strategic", "TFSA", 30m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 70m, sector: "Health")], [], [Entry("MIX.TO")]);

        var swing = Candidate(s, "MIX.TO", "Swing");

        Assert.Equal("Hold / No Add", swing.FinalAction);
        Assert.Contains("ADD_BLOCKED_POSITION_LIMIT", swing.ReasonCodes!);
    }

    [Fact]
    public async Task SwingHolding_AsStrategicCandidate_UsesTheStrategicLimit()
    {
        // 8 % exposure is under the 10 % Swing limit and the 70 % Strategic limit: Strategic candidate stands, evidence is the Strategic role's.
        var s = await SetUpAsync([Lot(1, "MIX.TO", "Swing", "MARGIN", 8m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 92m, sector: "Health")], [], [Entry("MIX.TO")]);

        var strategic = Candidate(s, "MIX.TO", "Strategic");
        var exposure = FinalActionService.CandidateExposureFor("MIX.TO", "Strategic", null, s.Evaluation.Portfolio);

        Assert.DoesNotContain("ADD_BLOCKED_POSITION_LIMIT", strategic.ReasonCodes!);
        Assert.Equal(70d, exposure.PositionLimitPct);
        Assert.False(exposure.RolePolicyAmbiguous);
        Assert.Equal(10d, FinalActionService.CandidateExposureFor("MIX.TO", "Swing", null, s.Evaluation.Portfolio).PositionLimitPct);
    }

    [Fact]
    public async Task MultipleAccountsAndRoles_CountAsOneCombinedExposureAgainstTheCandidateRoleLimit()
    {
        var s = await SetUpAsync(
            [Lot(1, "MIX.TO", "Core", "TFSA", 25m), Lot(2, "MIX.TO", "Swing", "MARGIN", 25m), Lot(3, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            [], [Entry("MIX.TO")], strategicLimit: 40m);

        var strategic = Candidate(s, "MIX.TO", "Strategic");
        var exposure = FinalActionService.CandidateExposureFor("MIX.TO", "Strategic", null, s.Evaluation.Portfolio);

        Assert.Equal(50d, exposure.PositionSizePct!.Value, 1);
        Assert.Equal("Hold / No Add", strategic.FinalAction);
        Assert.Contains("ADD_BLOCKED_POSITION_LIMIT", strategic.ReasonCodes!);
        Assert.Equal(new[] { "Core", "Swing" }, strategic.Ownership!.Roles);
    }

    [Fact]
    public async Task SectorOverTarget_BlocksTheCandidateInEitherRole()
    {
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            [], [Entry("MIX.TO")], sectorTarget: 10m);

        foreach (var role in new[] { "Swing", "Strategic" })
        {
            var c = FinalActionService.EvaluateCandidate("MIX.TO", role, Entry("MIX.TO", tweak: x => x.Sector = "Tech"),
                new Dictionary<string, ValueScreenerResult>(), s.Evaluation.Portfolio, Now);
            Assert.Equal("Hold / No Add", c.FinalAction);
            Assert.Contains("ADD_BLOCKED_SECTOR_OVER", c.ReasonCodes!);
        }
    }

    [Fact]
    public async Task MissingOrStaleEvidence_IsAwaitingData_NeverAnActionableEntry()
    {
        var s = await SetUpAsync([Other()], [], [Entry("OTHER.TO")]);

        var missing = FinalActionService.EvaluateCandidate("NONE.TO", "Swing", null, new Dictionary<string, ValueScreenerResult>(), s.Evaluation.Portfolio, Now);
        var stale = FinalActionService.EvaluateCandidate("OLD.TO", "Strategic", Entry("OLD.TO", tweak: x => x.TradingDate = Expected("OLD.TO").AddDays(-10)),
            new Dictionary<string, ValueScreenerResult>(), s.Evaluation.Portfolio, Now);

        foreach (var r in new[] { missing, stale })
        {
            Assert.Equal("Awaiting Data", r.FinalAction);
            Assert.False(r.IsActionable);
        }
    }

    // PM-024: the scanner never fills RsiScanResult.Sector for live scans, so the sector gate must use the classified sector.
    [Fact]
    public async Task SectorOverTarget_BlocksTheCandidate_WhenTheScanHasNoSector_UsingTheSectorPortfolioFitUses()
    {
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            [], [Entry("MIX.TO")], sectorTarget: 10m);
        var scan = Entry("MIX.TO");
        Assert.True(string.IsNullOrEmpty(scan.Sector));

        foreach (var role in new[] { "Swing", "Strategic" })
        {
            var c = FinalActionService.EvaluateCandidate("MIX.TO", role, scan, new Dictionary<string, ValueScreenerResult>(), s.Evaluation.Portfolio, Now, "Tech");
            var exposure = FinalActionService.CandidateExposureFor("MIX.TO", role, "Tech", s.Evaluation.Portfolio);
            var fit = PortfolioFitCalculator.Evaluate(new FitInput(exposure.Owned, exposure.AllocationReliable, exposure.PositionSizePct,
                exposure.PositionLimitPct, exposure.RolePolicyAmbiguous, exposure.SectorKnown, exposure.SectorPct, exposure.SectorTargetPct));

            Assert.Equal(FitStatus.NoAdd, fit.Status);
            Assert.Equal("Hold / No Add", c.FinalAction);
            Assert.Contains("ADD_BLOCKED_SECTOR_OVER", c.ReasonCodes!);
            Assert.False(c.IsActionable);
            Assert.NotEqual("Entry", c.Category);
        }
    }

    [Fact]
    public async Task SectorOverTarget_BlocksAnUnownedWatchlistEntry_WhenTheWatchlistQuoteCarriesTheSector()
    {
        var scan = Entry("ST.TO");
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            ["ST.TO"], [scan], sectorTarget: 10m, watchlistQuoteSectors: new() { ["ST.TO"] = "Tech" });

        var row = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");

        Assert.Equal("Hold / No Add", row.FinalAction);
        Assert.Contains("ADD_BLOCKED_SECTOR_OVER", row.ReasonCodes!);
        Assert.False(row.IsActionable);
    }

    [Fact]
    public async Task UnownedWatchlistEntry_IsUnchanged_WhenTheSectorIsWithinItsTarget()
    {
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 5m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 95m, sector: "Health")],
            ["ST.TO"], [Entry("ST.TO")], sectorTarget: 40m, watchlistQuoteSectors: new() { ["ST.TO"] = "Tech" });

        var row = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");

        Assert.DoesNotContain("ADD_BLOCKED_SECTOR_OVER", row.ReasonCodes!);
        Assert.DoesNotContain("ADD_NEEDS_REVIEW_SECTOR_EVIDENCE", row.ReasonCodes!);
        Assert.Equal("Entry", row.Category);
    }

    [Theory]
    [InlineData(null, "ADD_NEEDS_REVIEW_SECTOR_EVIDENCE")]            // no sector evidence at all
    [InlineData("Space Mining", "ADD_NEEDS_REVIEW_SECTOR_EVIDENCE")]  // neither a configured target nor a known sector name
    [InlineData("N/A", "ADD_NEEDS_REVIEW_SECTOR_EVIDENCE")]           // provider placeholder, not a sector
    public async Task UnownedEntry_WithUnknownOrUnrecognizedSector_NeedsReview_NeverAnActionableEntry(string? providerSector, string code)
    {
        var quotes = providerSector is null ? null : new Dictionary<string, string> { ["ST.TO"] = providerSector };
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 5m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 95m, sector: "Health")],
            ["ST.TO"], [Entry("ST.TO")], sectorTarget: 40m, watchlistQuoteSectors: quotes);

        var row = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");
        var candidate = FinalActionService.EvaluateCandidate("ST.TO", "Strategic", Entry("ST.TO"), new Dictionary<string, ValueScreenerResult>(),
            s.Evaluation.Portfolio, Now, providerSector);

        foreach (var r in new[] { row, candidate })
        {
            Assert.Equal("Add / Needs Review", r.FinalAction);
            Assert.Contains(code, r.ReasonCodes!);
            Assert.False(r.IsActionable);
        }
    }

    [Theory]
    [InlineData("Technology")]
    [InlineData("Information Technology")]
    [InlineData("Tech")]
    public async Task ProviderSectorAliases_AreMatchedToTheConfiguredTarget_SoTheOverTargetGateStillApplies(string providerSector)
    {
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            ["ST.TO"], [Entry("ST.TO")], sectorTarget: 10m, watchlistQuoteSectors: new() { ["ST.TO"] = providerSector });
        var targets = s.Evaluation.Portfolio.SectorTargets;
        var tech = targets.Single(t => t.Sector == "Tech");

        // Fixture target is named "Tech": "Tech" matches exactly; the GICS/Yahoo names map to it only through the synonym group.
        var resolved = AllocationSectorEvidence.ForNewPosition(providerSector, targets);

        Assert.Equal(tech.Sector, resolved.Sector);
        Assert.Null(resolved.Gap);
        Assert.Contains("ADD_BLOCKED_SECTOR_OVER", s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO").ReasonCodes!);
    }

    [Fact]
    public void SectorEvidence_MapsBasicMaterialsAndHealthCare_ExemptsFunds_AndDoesNotGuessUnknownSectors()
    {
        var targets = new[] { "Materials", "Healthcare", "Financial Services" }
            .Select(n => new AllocationSectorTarget { Sector = n, TargetPct = 10m }).ToList();

        Assert.Equal(("Materials", (string?)null), AllocationSectorEvidence.ForNewPosition("Basic Materials", targets));
        Assert.Equal(("Healthcare", (string?)null), AllocationSectorEvidence.ForNewPosition("Health Care", targets));
        Assert.Equal(("Financial Services", (string?)null), AllocationSectorEvidence.ForNewPosition("Financials", targets));
        Assert.Equal(("ETFs & Funds", (string?)null), AllocationSectorEvidence.ForNewPosition("ETFs & Funds", targets));
        Assert.Equal(("Real Estate", AllocationSectorEvidence.NoTarget), AllocationSectorEvidence.ForNewPosition("Real Estate", targets));
        Assert.Equal(("Space Mining", AllocationSectorEvidence.Unrecognized), AllocationSectorEvidence.ForNewPosition("Space Mining", targets));
        Assert.Equal(("", AllocationSectorEvidence.Unknown), AllocationSectorEvidence.ForNewPosition(null, targets));
        Assert.Equal(("", AllocationSectorEvidence.Unknown), AllocationSectorEvidence.ForNewPosition(" ", targets));
        Assert.Equal(("", (string?)null), AllocationSectorEvidence.ForNewPosition("", []));   // no sector policy configured
    }

    // The 2026-12-09 SU.TO case: Energy at 19.6 % of stock against a 15 % target, a Strategic STARTER ENTRY that Portfolio Fit called NoAdd.
    [Fact]
    public async Task SuTo_OverTargetEnergy_IsNeverAnActionableEntry_OnTheWatchlistOrAsACandidate_ForEitherRole()
    {
        var held = Lot(1, "HELD.TO", "Strategic", "TFSA", 19.62m, sector: "Energy");
        var other = Lot(2, "OTHER.TO", "Strategic", "TFSA", 80.38m, sector: "Health");
        var s = await SetUpAsync([held, other], ["SU.TO"], [Entry("SU.TO")], sectorTarget: 15m,
            watchlistQuoteSectors: new() { ["SU.TO"] = "Energy" }, sectorTargetName: "Energy");

        var watchlist = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "SU.TO");
        Assert.Equal("Hold / No Add", watchlist.FinalAction);
        Assert.Contains("ADD_BLOCKED_SECTOR_OVER", watchlist.ReasonCodes!);
        Assert.False(watchlist.IsActionable);

        foreach (var role in new[] { "Swing", "Strategic" })
        {
            var candidate = FinalActionService.EvaluateCandidate("SU.TO", role, Entry("SU.TO"), new Dictionary<string, ValueScreenerResult>(),
                s.Evaluation.Portfolio, Now, "Energy");
            var exposure = FinalActionService.CandidateExposureFor("SU.TO", role, "Energy", s.Evaluation.Portfolio);
            var fit = PortfolioFitCalculator.Evaluate(new FitInput(exposure.Owned, exposure.AllocationReliable, exposure.PositionSizePct,
                exposure.PositionLimitPct, exposure.RolePolicyAmbiguous, exposure.SectorKnown, exposure.SectorPct, exposure.SectorTargetPct));

            Assert.Equal(FitStatus.NoAdd, fit.Status);
            Assert.Equal("Hold / No Add", candidate.FinalAction);
            Assert.False(candidate.IsActionable);
            Assert.NotEqual("Entry", candidate.Category);
        }
    }

    // PM-024: the sector-over-target gate and an unheld Watchlist/Candidate must read the same evidence.
    [Fact]
    public async Task UnownedWatchlistEntry_AndCandidate_AgreeForEverySectorEvidenceState()
    {
        foreach (var provider in new string?[] { "Tech", "Technology", "Real Estate", null })
        {
            var quotes = provider is null ? null : new Dictionary<string, string> { ["ST.TO"] = provider };
            var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
                ["ST.TO"], [Entry("ST.TO")], sectorTarget: 10m, watchlistQuoteSectors: quotes);
            var watch = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");
            var candidate = FinalActionService.EvaluateCandidate("ST.TO", "Strategic", Entry("ST.TO"), new Dictionary<string, ValueScreenerResult>(),
                s.Evaluation.Portfolio, Now, provider);

            Assert.Equal(watch.FinalAction, candidate.FinalAction);
            Assert.Equal(watch.IsActionable, candidate.IsActionable);
        }
    }

    [Fact]
    public async Task EquivalentSectorLabels_GiveIdenticalWeights_GateDecisions_AndWatchlistAndCandidateResults_WithoutDoubleCounting()
    {
        // 25 % "Basic Materials" + 25 % "Materials" held; the configured target is named "Materials" (10 %).
        var holdings = new[]
        {
            Lot(1, "HELD1.TO", "Strategic", "TFSA", 25m, sector: "Basic Materials"),
            Lot(2, "HELD2.TO", "Strategic", "TFSA", 25m, sector: "Materials"),
            Lot(3, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health"),
        };
        var snapshots = new List<(double? Pct, string Action, bool Actionable, string? WatchAction)>();
        foreach (var label in new[] { "Materials", "Basic Materials", "materials" })
        {
            var s = await SetUpAsync(holdings, ["ST.TO"], [Entry("ST.TO")], sectorTarget: 10m,
                watchlistQuoteSectors: new() { ["ST.TO"] = label }, sectorTargetName: "Materials");
            var exposure = FinalActionService.CandidateExposureFor("ST.TO", "Strategic", AllocationSectorEvidence.Canonical(label, s.Evaluation.Portfolio.SectorTargets), s.Evaluation.Portfolio);
            var candidate = FinalActionService.EvaluateCandidate("ST.TO", "Strategic", Entry("ST.TO"), new Dictionary<string, ValueScreenerResult>(),
                s.Evaluation.Portfolio, Now, label);
            var watch = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");

            Assert.Contains("ADD_BLOCKED_SECTOR_OVER", candidate.ReasonCodes!);
            Assert.Contains("ADD_BLOCKED_SECTOR_OVER", watch.ReasonCodes!);
            snapshots.Add((exposure.SectorPct, candidate.FinalAction, candidate.IsActionable, watch.FinalAction));
        }

        // Each holding counts once: 25 + 25 = 50 % whichever label the proposed security carries.
        Assert.All(snapshots, x => Assert.Equal(50d, x.Pct!.Value, 1));
        Assert.Single(snapshots.Distinct());
        Assert.Equal("Hold / No Add", snapshots[0].Action);
        Assert.Equal(snapshots[0].Action, snapshots[0].WatchAction);
    }

    [Fact]
    public async Task OwnedBasicMaterialsHolding_CountsTowardTheMaterialsTarget_ForAnAddToIt()
    {
        var s = await SetUpAsync([Lot(1, "MIX.TO", "Strategic", "TFSA", 50m, sector: "Basic Materials"), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            [], [Entry("MIX.TO")], sectorTarget: 10m, sectorTargetName: "Materials");

        var candidate = Candidate(s, "MIX.TO", "Strategic");

        Assert.Equal("Hold / No Add", candidate.FinalAction);
        Assert.Contains("ADD_BLOCKED_SECTOR_OVER", candidate.ReasonCodes!);
    }

    [Fact]
    public async Task RecognizedSectorWithoutATarget_IsNotRestricted_AndIsFlaggedInformationally()
    {
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 50m, sector: "Real Estate"), Lot(2, "OTHER.TO", "Strategic", "TFSA", 50m, sector: "Health")],
            ["ST.TO"], [Entry("ST.TO")], sectorTarget: 10m, watchlistQuoteSectors: new() { ["ST.TO"] = "Real Estate" }, sectorTargetName: "Materials");

        var row = s.Evaluation.Snapshot.Watchlist.Single(w => w.Symbol == "ST.TO");
        var candidate = FinalActionService.EvaluateCandidate("ST.TO", "Strategic", Entry("ST.TO"), new Dictionary<string, ValueScreenerResult>(),
            s.Evaluation.Portfolio, Now, "Real Estate");

        foreach (var r in new[] { row, candidate })
        {
            Assert.Equal("Entry", r.Category);
            Assert.Contains("SECTOR_HAS_NO_TARGET", r.ReasonCodes!);
            Assert.DoesNotContain("ADD_BLOCKED_SECTOR_OVER", r.ReasonCodes!);
            Assert.DoesNotContain("ADD_NEEDS_REVIEW_SECTOR_EVIDENCE", r.ReasonCodes!);
        }
    }

    [Fact]
    public async Task UnreliableAllocation_NeverProducesAnActionableEntry_AndFitIsUnavailable()
    {
        // A holding without a valid trading-listing quote makes the CAD valuation unverifiable.
        var s = await SetUpAsync([Lot(1, "HELD.TO", "Strategic", "TFSA", 10m, quoted: false)], [], [Entry("MIX.TO")]);

        var c = Candidate(s, "MIX.TO", "Swing", Entry("MIX.TO"));
        var exposure = FinalActionService.CandidateExposureFor("MIX.TO", "Swing", null, s.Evaluation.Portfolio);

        Assert.False(s.Evaluation.Portfolio.Valuation.Reliable);
        Assert.Equal("Add / Needs Review", c.FinalAction);
        Assert.False(c.IsActionable);
        Assert.False(exposure.AllocationReliable);
        Assert.Equal(FitStatus.Unavailable, PortfolioFitCalculator.Evaluate(new FitInput(exposure.Owned, exposure.AllocationReliable, exposure.PositionSizePct,
            exposure.PositionLimitPct, exposure.RolePolicyAmbiguous, exposure.SectorKnown, exposure.SectorPct, exposure.SectorTargetPct)).Status);
    }

    [Fact]
    public async Task CanadianCdr_KeepsUnderlyingUsdTechnicals_ButValuesThePositionWithItsCadListingPrice()
    {
        // NVDA.TO trades at 25 CAD; its technicals are the USD underlying at 130. 400 CDR shares = 10 000 CAD of a 20 000 CAD portfolio.
        var scan = Entry("NVDA.TO", "USD", x => { x.AnalysisTicker = "NVDA"; x.UsesUnderlyingSecurity = true; x.CurrentPrice = 130m; x.Week52High = 131m; });
        var s = await SetUpAsync([Lot(1, "NVDA.TO", "Core", "TFSA", 400m, price: 25m), Lot(2, "OTHER.TO", "Strategic", "TFSA", 100m, sector: "Health")],
            [], [scan, Entry("OTHER.TO")]);

        var exposure = FinalActionService.CandidateExposureFor("NVDA.TO", "Strategic", null, s.Evaluation.Portfolio);
        var candidate = Candidate(s, "NVDA.TO", "Strategic");

        Assert.Equal(10000d / 20000d * 100, exposure.PositionSizePct!.Value, 1);   // CAD listing price, not 130 USD × FX
        Assert.Equal("USD", candidate.AnalysisCurrency);
        Assert.Equal("NVDA", candidate.AnalysisTicker);
    }

    [Fact]
    public async Task CandidateEvaluation_LeavesHoldingActionsUnchanged_AndIsNeverASignalSource()
    {
        var s = await SetUpAsync([Lot(1, "MIX.TO", "Core", "TFSA", 60m), Other()], ["MIX.TO"], [Entry("MIX.TO"), Entry("OTHER.TO")]);
        var portfolioBefore = JsonSerializer.Serialize(s.Evaluation.Snapshot.Portfolio, Json);
        var watchlistBefore = JsonSerializer.Serialize(s.Evaluation.Snapshot.Watchlist, Json);

        Candidate(s, "MIX.TO", "Swing");
        Candidate(s, "MIX.TO", "Strategic");

        Assert.Equal(portfolioBefore, JsonSerializer.Serialize(s.Evaluation.Snapshot.Portfolio, Json));
        Assert.Equal(watchlistBefore, JsonSerializer.Serialize(s.Evaluation.Snapshot.Watchlist, Json));
        Assert.DoesNotContain(FinalActionService.CandidateSource, new[] { SignalSources.Watchlist, SignalSources.Portfolio });
    }
}
