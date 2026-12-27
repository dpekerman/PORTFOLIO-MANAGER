using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Opportunities;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionsServiceTests
{
    private const string UserId = "trading-decisions-user";

    [Fact]
    public async Task Board_ComposesActionableAndWatchRows_WithoutCountingWatchAsBuy()
    {
        await using var db = Db();
        var harness = Create(db);

        var result = await harness.Service.GetAsync(UserId, CancellationToken.None);

        Assert.Equal((1, 1, 0, 1, 3), (
            result.Summary.Buys,
            result.Summary.Exits,
            result.Summary.ManualPlans,
            result.Summary.WatchCandidates,
            result.Summary.Total));
        Assert.Equal(["ExitAction", "BuyAction", "BUY WATCH"], result.Rows.Select(r => r.AppAction));
        Assert.Equal("Watch", result.Rows.Single(r => r.Symbol == "CAT.TO").Category);
        Assert.False(result.Rows.Single(r => r.Symbol == "CAT.TO").CandidateIsActionable);
        var cabaLike = result.Rows.Single(r => r.Symbol == "BUY.TO");
        Assert.Equal("BuyAction", cabaLike.AppAction);
        Assert.Equal("Buy", cabaLike.Category);
        Assert.Contains(cabaLike.TechnicalLevels!, level =>
            level.Classification == "VerifiedStructural" || level.Classification == "Unavailable");
    }

    [Fact]
    public async Task Hide_IsStableAcrossSameDaySnapshotRefresh()
    {
        await using var db = Db();
        var harness = Create(db);
        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None)).Rows.Single(r => r.Symbol == "CAT.TO");

        await harness.Service.HideAsync(UserId, row.RowKey, CancellationToken.None);
        harness.Opportunities.SnapshotId = 88;

        var afterRefresh = await harness.Service.GetAsync(UserId, CancellationToken.None);

        Assert.DoesNotContain(afterRefresh.Rows, r => r.Symbol == "CAT.TO");
        Assert.Equal(0, afterRefresh.Summary.WatchCandidates);
        var nowDate = TradingCalendar.TorontoDate(DateTime.UtcNow);
        var boardDate = TradingCalendar.IsTradingDay(nowDate, MarketExchange.Tsx)
            ? nowDate
            : TradingCalendar.PreviousTradingDay(nowDate, MarketExchange.Tsx);
        Assert.Equal(boardDate.ToString("yyyy-MM-dd"),
            System.Text.Json.JsonDocument.Parse(
                db.UserPreferences.Single(p => p.PreferenceKey == TradingDecisionsService.HiddenPreferenceKey).PreferenceValue)
                .RootElement.GetProperty("tradingDate").GetString());
    }

    [Fact]
    public async Task QuoteRefresh_UsesProviderOnly_AndNeverRefreshesTechnicalEvidence()
    {
        await using var db = Db();
        var harness = Create(db);

        var result = await harness.Service.RefreshQuotesAsync(UserId, CancellationToken.None);

        Assert.True(result.QuotesRefreshed);
        Assert.Equal(1, harness.Market.BatchCalls);
        Assert.Equal(0, harness.Opportunities.RefreshCalls);
        Assert.All(result.Rows, row => Assert.Equal("QuoteRefresh", row.Quote.Source));
        Assert.All(result.Rows, row => Assert.Equal("Fresh", row.Quote.Freshness));
    }

    [Fact]
    public async Task ManualPlan_CombinesWithSystemRow_AndHidingSystemKeepsTheManualPlan()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(77, "BUY.TO", "Swing", "SELL", "REDUCE / ROTATE"));

        var board = await harness.Service.GetAsync(UserId, CancellationToken.None);
        var combined = board.Rows.Single(r => r.Symbol == "BUY.TO");

        Assert.True(combined.HasManualPlan);
        Assert.Equal("signal:2", combined.SystemRowKey);
        Assert.Single(combined.ManualPlans!);
        Assert.Equal(1, board.Summary.Buys);
        Assert.Equal(1, board.Summary.ManualPlans);

        await harness.Service.HideAsync(UserId, combined.SystemRowKey!, CancellationToken.None);
        var afterHide = await harness.Service.GetAsync(UserId, CancellationToken.None);
        var manualOnly = afterHide.Rows.Single(r => r.Symbol == "BUY.TO");

        Assert.Equal("Manual", manualOnly.Category);
        Assert.True(manualOnly.HasManualPlan);
        Assert.Equal(0, afterHide.Summary.Buys);
        Assert.Equal(1, afterHide.Summary.ManualPlans);
    }

    private static AppDbContext Db()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static (
        TradingDecisionsService Service,
        FakeOpportunityService Opportunities,
        FakeMarketDataProvider Market,
        FakeTradingDecisionPlanService Plans) Create(AppDbContext db)
    {
        var opportunities = new FakeOpportunityService();
        var market = new FakeMarketDataProvider();
        var plans = new FakeTradingDecisionPlanService();
        var service = new TradingDecisionsService(
            new FakeOpenDecisionsService(),
            opportunities,
            new FakePortfolioSnapshotService(),
            new FakeWatchlistSnapshotService(),
            new FakeSwingTradingService(),
            plans,
            new FakeTechnicalEvidenceService(),
            market,
            db,
            NullLogger<TradingDecisionsService>.Instance);
        return (service, opportunities, market, plans);
    }

    private static TradingDecisionPlanDto ManualPlan(
        long id, string symbol, string role, string intent, string action) =>
        new(
            id, symbol, $"{symbol} Company", role, intent, action, null, null, null, "CAD",
            null, null, "Review existing evidence.", null, false, true, null, null, symbol, "CA", "CAD",
            TradingDecisionIdentityStatuses.Verified, null, 20m, 1m, "CAD", "CLOSED",
            DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddDays(-2),
            DateTime.UtcNow.AddHours(-1), null, null, "version");

    private static OpenDecisionDto Decision(long id, string symbol, string action, string bucket) =>
        new(
            id, symbol, "Holding", "Swing", action, action, bucket, bucket == "RiskReview" ? "Urgent" : "Normal",
            "Authoritative reason", "Signal Tracker / EOD", "2026-12-24", DateTime.UtcNow.AddHours(-1),
            false, "Active", "Pending", 20m, "Live", "CurrentValid", 0, false, ["ACTION_REASON"], DateTime.UtcNow.AddHours(-2));

    private sealed class FakeOpenDecisionsService : IOpenDecisionsService
    {
        public Task<OpenDecisionsResponse> GetAsync(string userId, string? filter, CancellationToken ct = default) =>
            Task.FromResult(new OpenDecisionsResponse(
                new ActionSummaryDto(1, 0, 1, 2, DateTime.UtcNow, DateTime.UtcNow),
                [
                    Decision(1, "EXIT.TO", "ExitAction", nameof(DecisionBucket.RiskReview)),
                    Decision(2, "BUY.TO", "BuyAction", nameof(DecisionBucket.EntryAdd)),
                ],
                new ValidationStatusDto("Validated", DateTime.UtcNow, DateTime.UtcNow, 0)));
    }

    private sealed class FakeOpportunityService : IOpportunityService
    {
        public int SnapshotId { get; set; } = 42;
        public int RefreshCalls { get; private set; }

        public Task<OpportunitySnapshotDto> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult(Snapshot());

        public Task<OpportunitySnapshotDto> RefreshAsync(string userId, CancellationToken ct = default)
        {
            RefreshCalls++;
            return Task.FromResult(Snapshot());
        }

        public Task<IReadOnlyList<OpportunityScanHistoryDto>> GetHistoryAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<OpportunityScanHistoryDto>>([]);

        public Task<OpportunityDetailDto?> GetDetailAsync(string userId, string symbol, int? snapshotId, CancellationToken ct = default) =>
            Task.FromResult<OpportunityDetailDto?>(null);

        private OpportunitySnapshotDto Snapshot() =>
            new(
                SnapshotId, "test", "synthetic", DateTime.UtcNow, DateTime.UtcNow,
                TradingCalendar.TorontoDate(DateTime.UtcNow), "Succeeded", null, null,
                new OpportunityUniverseCountsDto(1, 1, 1, 3), false, false, false,
                [OpportunityRow("EXIT.TO", "Avoid"), OpportunityRow("BUY.TO", "ENTRY CANDIDATE"), OpportunityRow("CAT.TO", "BUY WATCH")]);

        private static OpportunityRowDto OpportunityRow(string symbol, string candidateAction)
        {
            var score = new OpportunityScoreSummaryDto(72, 100m, "Verified", "Attractive", []);
            var candidate = new OpportunityCandidateDto(
                "Swing", candidateAction, candidateAction, candidateAction == "BUY WATCH" ? "Advisory" : "Entry",
                "ma-confirmed-buy", candidateAction != "BUY WATCH", "CurrentValid", "Fresh", "Candidate reason",
                ["CANDIDATE_REASON"], new OpportunityFitDto("Eligible", [], 2, 10, 8, 10, 15, 5));
            return new OpportunityRowDto(
                symbol, $"{symbol} Company", symbol, false, "TSX", "CAD", ["Fixture"], false, [], ["Swing"],
                "Swing", "Technology", "Software", "Fixture", score, score,
                new OpportunitySectorHeatDto(1m, 2m, 3m, 2m, "Matched", "Positive", 1, "TEST"),
                new OpportunitySetupDto("ValidCandidate", 20m, 18m, 24m, "Resistance", 2m, 10m, 20m, 10m, "CAD", []),
                new OpportunityRiskDto("Low", 10m, 2m, false, "Risk to stop"),
                new OpportunityFitDto("Eligible", [], 2, 10, 8, 10, 15, 5),
                new OpportunityFinalActionDto("None", null, null, null, null, false, null, null, null, 0, []),
                new OpportunityIndicatorsDto(20m, 1m, 28m, 25m, 0.2m, 19m, 18m, 17m, 1m, 1.2m, 25m, 12m, 18m,
                    "Bull Turn", "Bullish", "Neutral", "None", 1m, 2m),
                new OpportunityFreshnessDto(
                    TradingCalendar.TorontoDate(DateTime.UtcNow), TradingCalendar.TorontoDate(DateTime.UtcNow),
                    DateTime.UtcNow.AddHours(-1), false, null, null),
                "Ok",
                SetupQuality: new SetupQualityResult(
                    "Poor", SetupQualityCalculator.PolicyVersion, true, "CAD", 20m, null, 18m,
                    TradingCalendar.TorontoDate(DateTime.UtcNow).AddDays(-3), 1m, 22m, "Resistance",
                    22m, 22m, TradingCalendar.TorontoDate(DateTime.UtcNow).AddDays(-10), 2m, 1m,
                    TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow.AddHours(-1),
                    ["NoValidStop", "StopOutsideVolatilityBand"]),
                CandidateActions: new OpportunityCandidateActionsDto(candidate, candidate with { Role = "Strategic" }));
        }
    }

    private sealed class FakePortfolioSnapshotService : IPortfolioSnapshotService
    {
        public Task<IReadOnlyList<PortfolioSummaryDto>?> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PortfolioSummaryDto>?>([]);
        public Task SaveAsync(string userId, IReadOnlyList<PortfolioSummaryDto> data, CancellationToken ct = default) => Task.CompletedTask;
        public Task PatchHoldingRoleAsync(string userId, int itemId, string holdingRole, CancellationToken ct = default) => Task.CompletedTask;
        public Task PatchFinalActionsAsync(string userId, IReadOnlyList<FinalActionSyncItem> items, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpsertItemsAsync(string userId, IReadOnlyList<PortfolioItemDto> items, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveItemAsync(string userId, int itemId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeWatchlistSnapshotService : IWatchlistSnapshotService
    {
        public Task<IReadOnlyList<WatchlistSummaryDto>?> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WatchlistSummaryDto>?>([]);
        public Task SaveAsync(string userId, IReadOnlyList<WatchlistSummaryDto> data, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeSwingTradingService : ISwingTradingService
    {
        public Task<OpenTradesResponse> GetOpenTradesAsync(CancellationToken ct = default) =>
            Task.FromResult(new OpenTradesResponse(
                new OpenTradesSummaryDto(0, 0, [], DateTime.UtcNow, false, false), [], 2m, "test"));
        public Task<IReadOnlyList<JournalRowDto>> GetJournalAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<JournalRowDto>>([]);
    }

    private sealed class FakeTradingDecisionPlanService : ITradingDecisionPlanService
    {
        public List<TradingDecisionPlanDto> Items { get; } = [];
        public Task<IReadOnlyList<TradingDecisionPlanDto>> GetActiveAsync(string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionPlanDto>>(Items);
        public Task<IReadOnlyList<TradingDecisionPlanDto>> GetArchivedAsync(string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionPlanDto>>([]);
        public Task<TradingDecisionPlanDto> CreateAsync(string userId, CreateTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<TradingDecisionPlanDto> UpdateAsync(string userId, long id, UpdateTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task ArchiveAsync(string userId, long id, ArchiveTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<TradingDecisionPlanDto> RestoreAsync(string userId, long id, RestoreTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<SeedTradingDecisionPlansResult> ReconcileApprovedAsync(string userId, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task UpdateQuoteSnapshotsAsync(
            string userId, IReadOnlyDictionary<string, StockQuote> quotes, DateTime fetchedAtUtc, CancellationToken ct) =>
            Task.CompletedTask;
    }

    private sealed class FakeTechnicalEvidenceService : ITradingDecisionTechnicalEvidenceService
    {
        public Task<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>> GetLatestAsync(
            string userId, IReadOnlyCollection<string> symbols, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>>(
                new Dictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>(StringComparer.OrdinalIgnoreCase));
        public Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildAsync(
            string userId, IReadOnlyCollection<string> symbols, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMarketDataProvider : IMarketDataProvider
    {
        public int BatchCalls { get; private set; }
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default)
        {
            BatchCalls++;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Task.FromResult(symbols.ToDictionary(
                symbol => symbol,
                symbol => new StockQuote
                {
                    Symbol = symbol, CurrentPrice = 20.5m, ChangePercent = 1.25m, Currency = "CAD",
                    MarketState = "REGULAR", Timestamp = now, SourcePriceTimestamp = now,
                },
                StringComparer.OrdinalIgnoreCase));
        }
        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
