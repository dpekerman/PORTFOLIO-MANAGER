using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionPlanServiceTests
{
    private const string Owner = "owner-1";
    private const string Other = "owner-2";

    [Fact]
    public async Task Create_EnforcesOneActivePlanPerTickerListing()
    {
        await using var db = Db();
        var service = Service(db);

        var original = await service.CreateAsync(
            Owner, Request("MDA.TO", "Swing", "TRIM", "TRIM 25%"), CancellationToken.None);
        await Assert.ThrowsAsync<TradingDecisionPlanConflictException>(() =>
            service.CreateAsync(
                Owner, Request("MDA.TO", "Non-Swing", "SELL", "Sell on weakness")
                    with { TargetPrice = 48m, TargetDirection = TradingDecisionTriggerDirections.Down },
                CancellationToken.None));

        Assert.NotEqual(0, original.Id);
        Assert.Single(await service.GetActiveAsync(Owner, CancellationToken.None));
    }

    [Fact]
    public async Task ArchiveAndRestore_PreserveHistory_AndNeverExposeAnotherOwnersPlan()
    {
        await using var db = Db();
        var service = Service(db);
        var created = await service.CreateAsync(
            Owner, Request("BCE.TO", "Non-Swing", "TRIM", "TRIM ON STRENGTH"), CancellationToken.None);

        await service.ArchiveAsync(
            Owner, created.Id, new ArchiveTradingDecisionPlanRequest("No longer active", created.RowVersion),
            CancellationToken.None);

        Assert.Empty(await service.GetActiveAsync(Owner, CancellationToken.None));
        Assert.Single(await service.GetArchivedAsync(Owner, CancellationToken.None));
        Assert.Empty(await service.GetArchivedAsync(Other, CancellationToken.None));
        var archived = Assert.Single(await service.GetArchivedAsync(Owner, CancellationToken.None));
        await service.RestoreAsync(
            Owner, created.Id, new RestoreTradingDecisionPlanRequest(archived.RowVersion), CancellationToken.None);
        Assert.Single(await service.GetActiveAsync(Owner, CancellationToken.None));
    }

    [Fact]
    public async Task ReconcileApproved_IsOwnerRestricted_Idempotent_AndLinksRotation()
    {
        await using var db = Db();
        var service = Service(db);

        await Assert.ThrowsAsync<TradingDecisionPlanForbiddenException>(() =>
            service.ReconcileApprovedAsync(Other, CancellationToken.None));

        var first = await service.ReconcileApprovedAsync(Owner, CancellationToken.None);
        var second = await service.ReconcileApprovedAsync(Owner, CancellationToken.None);
        var plans = await service.GetActiveAsync(Owner, CancellationToken.None);

        Assert.Equal(4, first.ActiveCount);
        Assert.Equal(4, first.Created);
        Assert.Empty(first.Issues);
        Assert.Equal(0, second.Created);
        Assert.Equal(4, second.Unchanged);
        Assert.Equal(4, plans.Count);
        Assert.Equal(48m, plans.Single(p => p.Symbol == "MDA.TO").TargetPrice);
        Assert.Equal(25m, plans.Single(p => p.Symbol == "MDA.TO").Percentage);
        Assert.Equal(34m, plans.Single(p => p.Symbol == "BCE.TO").TargetPrice);
        Assert.True(plans.Single(p => p.Symbol == "BCE.TO").IsIllustrative);
        var cp = plans.Single(p => p.Symbol == "CP.TO");
        var cnr = plans.Single(p => p.Symbol == "CNR.TO");
        Assert.Equal("SELL", cp.Intent);
        Assert.Equal(cp.RelationshipKey, cnr.RelationshipKey);
        Assert.Equal(cnr.Id, cp.RelatedPlanId);
        Assert.Equal(cp.Id, cnr.RelatedPlanId);
    }

    [Fact]
    public async Task ReconcileApproved_DoesNotReactivateArchivedPlan()
    {
        await using var db = Db();
        var service = Service(db);
        var initial = await service.ReconcileApprovedAsync(Owner, CancellationToken.None);
        var mda = (await service.GetActiveAsync(Owner, CancellationToken.None)).Single(p => p.Symbol == "MDA.TO");
        await service.ArchiveAsync(
            Owner, mda.Id, new ArchiveTradingDecisionPlanRequest("Archive by owner", mda.RowVersion),
            CancellationToken.None);

        var rerun = await service.ReconcileApprovedAsync(Owner, CancellationToken.None);

        Assert.Equal(4, initial.ActiveCount);
        Assert.Contains(rerun.Issues, i => i.Symbol == "MDA.TO" && i.Code == "ARCHIVED");
        Assert.DoesNotContain(await service.GetActiveAsync(Owner, CancellationToken.None), p => p.Symbol == "MDA.TO");
    }

    [Fact]
    public async Task Directions_PersistIndependentlyAcrossServiceRestartAndEdit()
    {
        await using var db = Db();
        var service = Service(db);
        var created = await service.CreateAsync(Owner,
            Request("DIRECT.TO", "Swing", "BUY", "RETEST") with
            {
                EntryPrice = 19m,
                EntryDirection = TradingDecisionTriggerDirections.Down,
                TargetPrice = 25m,
                TargetDirection = TradingDecisionTriggerDirections.Up,
                StopPrice = 17m,
                StopDirection = TradingDecisionTriggerDirections.Down,
            }, CancellationToken.None);

        var reloaded = Assert.Single(await Service(db).GetActiveAsync(Owner, CancellationToken.None));
        Assert.Equal(TradingDecisionTriggerDirections.Down, reloaded.EntryDirection);
        Assert.Equal(TradingDecisionTriggerDirections.Up, reloaded.TargetDirection);
        Assert.Equal(TradingDecisionTriggerDirections.Down, reloaded.StopDirection);

        var updated = await Service(db).UpdateAsync(Owner, created.Id,
            new UpdateTradingDecisionPlanRequest(
                created.Role, created.Intent, created.ManualAction,
                18.5m, 26m, 16.5m, created.Currency, created.Percentage, created.Quantity,
                created.NextCondition, created.Notes, created.IsIllustrative, created.RowVersion,
                TradingDecisionTriggerDirections.Up,
                TradingDecisionTriggerDirections.Down,
                TradingDecisionTriggerDirections.Up),
            CancellationToken.None);

        Assert.Equal(TradingDecisionTriggerDirections.Up, updated.EntryDirection);
        Assert.Equal(TradingDecisionTriggerDirections.Down, updated.TargetDirection);
        Assert.Equal(TradingDecisionTriggerDirections.Up, updated.StopDirection);
        var restarted = Assert.Single(await Service(db).GetActiveAsync(Owner, CancellationToken.None));
        Assert.Equal(updated.EntryDirection, restarted.EntryDirection);
        Assert.Equal(updated.TargetDirection, restarted.TargetDirection);
        Assert.Equal(updated.StopDirection, restarted.StopDirection);
    }

    [Fact]
    public async Task PriceWithoutDirection_IsSavedButMonitoringRemainsUnconfirmed()
    {
        await using var db = Db();
        var created = await Service(db).CreateAsync(Owner,
            Request("LEGACY.TO", "Swing", "BUY", "REVIEW") with
            {
                EntryPrice = 19m,
            }, CancellationToken.None);

        Assert.Equal(19m, created.EntryPrice);
        Assert.Null(created.EntryDirection);
    }

    [Fact]
    public async Task DirectionRequiresAValidMatchingPrice()
    {
        await using var db = Db();
        var service = Service(db);

        await Assert.ThrowsAsync<TradingDecisionPlanValidationException>(() =>
            service.CreateAsync(Owner, Request("MISSING.TO", "Swing", "BUY", "REVIEW") with
            {
                EntryDirection = TradingDecisionTriggerDirections.Down,
            }, CancellationToken.None));
        await Assert.ThrowsAsync<TradingDecisionPlanValidationException>(() =>
            service.CreateAsync(Owner, Request("INVALID.TO", "Swing", "BUY", "REVIEW") with
            {
                EntryPrice = 19m,
                EntryDirection = "Side",
            }, CancellationToken.None));
    }

    [Theory]
    [InlineData("Buy on pullback", "BUY", "Entry", "Down")]
    [InlineData("Buy on breakout", "BUY", "Entry", "Up")]
    [InlineData("Add on pullback", "ADD", "Entry", "Down")]
    [InlineData("Add on breakout", "ADD", "Entry", "Up")]
    [InlineData("Trim on strength", "TRIM", "Target", "Up")]
    [InlineData("Trim on weakness", "TRIM", "Target", "Down")]
    [InlineData("Sell on strength", "SELL", "Target", "Up")]
    [InlineData("Sell on weakness", "SELL", "Target", "Down")]
    [InlineData("Protect profits", "PROTECT", "Stop", "Down")]
    [InlineData("Watch price rise", "WATCH", "Entry", "Up")]
    [InlineData("Watch price decline", "WATCH", "Entry", "Down")]
    public async Task ApprovedAction_DerivesCanonicalFields(
        string action, string intent, string level, string direction)
    {
        await using var db = Db();
        var request = Request("ACTION.TO", "Swing", "WATCH", action);
        request = level switch
        {
            "Entry" => request with { EntryPrice = 19m },
            "Target" => request with { TargetPrice = 19m },
            _ => request with { StopPrice = 19m },
        };

        var plan = await Service(db).CreateAsync(Owner, request, CancellationToken.None);

        Assert.Equal(intent, plan.Intent);
        Assert.Equal(action, plan.ManualAction);
        Assert.Equal(level == "Entry" ? direction : null, plan.EntryDirection);
        Assert.Equal(level == "Target" ? direction : null, plan.TargetDirection);
        Assert.Equal(level == "Stop" ? direction : null, plan.StopDirection);
        Assert.NotNull(plan.NextCondition);
    }

    [Fact]
    public async Task ApprovedAction_RejectsZeroOrNonFiniteCompatiblePrice()
    {
        await using var db = Db();
        var service = Service(db);

        await Assert.ThrowsAsync<TradingDecisionPlanValidationException>(() =>
            service.CreateAsync(
                Owner,
                Request("ZERO.TO", "Swing", "BUY", "Buy on pullback")
                    with { EntryPrice = 0m },
                CancellationToken.None));
    }

    [Fact]
    public async Task LegacyReplacement_ArchivesAllOriginalFieldsAndCreatesOneActivePlan()
    {
        await using var db = Db();
        var service = Service(db);
        var legacy = await service.CreateAsync(
            Owner,
            Request("LEGACY-MULTI.TO", "Swing", "BUY", "Legacy multi-level") with
            {
                EntryPrice = 19m,
                EntryDirection = TradingDecisionTriggerDirections.Down,
                TargetPrice = 25m,
                TargetDirection = TradingDecisionTriggerDirections.Up,
                StopPrice = 17m,
                StopDirection = TradingDecisionTriggerDirections.Down,
                Percentage = 25m,
                Quantity = 10m,
                Notes = "Preserve this note",
            },
            CancellationToken.None);

        var replacement = await service.ReplaceAsync(
            Owner,
            legacy.Id,
            new ReplaceTradingDecisionPlanRequest(
                legacy.RowVersion,
                "User confirmed simplified-plan transition.",
                Request("LEGACY-MULTI.TO", "Swing", "BUY", "Buy on pullback") with
                {
                    EntryPrice = 18.5m,
                    Percentage = legacy.Percentage,
                    Quantity = legacy.Quantity,
                    Notes = "Simplified note",
                }),
            CancellationToken.None);

        var active = Assert.Single(await service.GetActiveAsync(Owner, CancellationToken.None));
        var archived = Assert.Single(await service.GetArchivedAsync(Owner, CancellationToken.None));
        Assert.Equal(replacement.Id, active.Id);
        Assert.Equal(19m, archived.EntryPrice);
        Assert.Equal(25m, archived.TargetPrice);
        Assert.Equal(17m, archived.StopPrice);
        Assert.Equal(25m, archived.Percentage);
        Assert.Equal(10m, archived.Quantity);
        Assert.Equal("Preserve this note", archived.Notes);
        Assert.Equal(18.5m, active.EntryPrice);
        Assert.Null(active.TargetPrice);
        Assert.Null(active.StopPrice);
    }

    private static AppDbContext Db()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static TradingDecisionPlanService Service(AppDbContext db)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [TradingDecisionPlanService.ApprovedOwnerConfigurationKey] = Owner,
            })
            .Build();
        return new TradingDecisionPlanService(db, new FakeMarketDataProvider(), new FakeIdentityResolver(), configuration);
    }

    private static CreateTradingDecisionPlanRequest Request(
        string symbol, string role, string intent, string action) =>
        new(symbol, role, intent, action, Currency: "CAD");

    private sealed class FakeIdentityResolver : ISecurityAnalysisResolver
    {
        public Task<ResolvedSecurityAnalysis> ResolveAsync(string tradingTicker, string? userId, CancellationToken ct = default) =>
            ResolveReadOnlyAsync(tradingTicker, userId, ct);
        public Task<ResolvedSecurityAnalysis> ResolveReadOnlyAsync(string tradingTicker, string? userId, CancellationToken ct = default) =>
            Task.FromResult(new ResolvedSecurityAnalysis(
                tradingTicker, tradingTicker, "CA", "CAD", false,
                UnderlyingResolutionStatus.NotApplicable, null));
        public Task<bool> ValidateUnderlyingTickerAsync(string underlyingTicker, CancellationToken ct = default) =>
            Task.FromResult(true);
        public Task<ResolvedSecurityAnalysis> SaveUserMappingAsync(string tradingTicker, string underlyingTicker, string userId, bool useUnderlyingForAnalysis, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<bool> RemoveUserMappingAsync(string tradingTicker, string userId, CancellationToken ct = default) =>
            Task.FromResult(false);
    }

    private sealed class FakeMarketDataProvider : IMarketDataProvider
    {
        private static readonly DateTimeOffset QuoteTime = DateTimeOffset.UtcNow.AddMinutes(-5);

        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) =>
            Task.FromResult<StockQuote?>(new StockQuote
            {
                Symbol = symbol,
                CompanyName = $"{symbol} Company",
                CurrentPrice = 20m,
                ChangePercent = 0.5m,
                Currency = "CAD",
                MarketState = "REGULAR",
                Timestamp = QuoteTime.ToUnixTimeSeconds(),
                SourcePriceTimestamp = QuoteTime.ToUnixTimeSeconds(),
            });
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default) =>
            Task.FromResult(symbols.ToDictionary(
                symbol => symbol,
                symbol => new StockQuote
                {
                    Symbol = symbol, CompanyName = $"{symbol} Company", CurrentPrice = 20m, ChangePercent = 0.5m,
                    Currency = "CAD", MarketState = "REGULAR",
                    Timestamp = QuoteTime.ToUnixTimeSeconds(), SourcePriceTimestamp = QuoteTime.ToUnixTimeSeconds(),
                },
                StringComparer.OrdinalIgnoreCase));
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
