using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.SwingAlerts;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionSharedQuoteCycleTests
{
    [Fact]
    public async Task ExistingIntradayRunner_FetchesOneUnionedQuoteBatchForSwingAndPm009()
    {
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var market = new FakeMarket();
        var swing = new FakeSwing();
        var monitor = new FakeMonitor();
        var runner = new SwingAlertCheckRunner(
            db, swing, new FakeGuard(tradingDay: false), new FakeOwner(), new FakeOps(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SwingAlertCheckRunner.EnabledConfigKey] = "true",
            }).Build(),
            new FixedClock(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero)),
            NullLogger<SwingAlertCheckRunner>.Instance,
            market, monitor, new TradingDecisionMonitorOptions { Enabled = true });

        var result = await runner.RunIntradayAsync();

        Assert.Equal(SwingAlertRunOutcomes.Completed, result.Outcome);
        Assert.Equal(1, market.Calls);
        Assert.True(swing.SawSharedQuote);
        Assert.True(monitor.SawSharedQuote);
        Assert.Equal(2, market.LastSymbols.Count);
    }

    private sealed class FakeMarket : IMarketDataProvider
    {
        public int Calls { get; private set; }
        public IReadOnlyList<string> LastSymbols { get; private set; } = [];
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(
            IEnumerable<string> symbols, CancellationToken ct = default)
        {
            Calls++;
            LastSymbols = symbols.ToArray();
            return Task.FromResult(LastSymbols.ToDictionary(
                symbol => symbol,
                symbol => new StockQuote
                {
                    Symbol = symbol,
                    CurrentPrice = 10m,
                    Currency = symbol.EndsWith(".TO") ? "CAD" : "USD",
                    MarketState = "REGULAR",
                    SourcePriceTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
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

    private sealed class FakeSwing : ISwingPriceAlertService
    {
        public bool SawSharedQuote { get; private set; }
        public Task<SwingAlertTestResult> SendSampleAlertsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetMonitoredSymbolsAsync(string ownerId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>(["PMX.TO"]);
        public Task<SwingAlertCheckResult> RunIntradayAsync(string ownerId, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<SwingAlertCheckResult> RunIntradayAsync(
            string ownerId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct = default)
        {
            SawSharedQuote = quotes.ContainsKey("PMX.TO");
            return Task.FromResult(new SwingAlertCheckResult(1, 1, 0, 0, []));
        }
        public Task<SwingEodReminderResult> RunEodRemindersAsync(
            string ownerId, CancellationToken ct = default) =>
            Task.FromResult(new SwingEodReminderResult(0, 0, 0, 0));
    }

    private sealed class FakeMonitor : ITradingDecisionMonitorService
    {
        public bool SawSharedQuote { get; private set; }
        public Task<IReadOnlyList<TradingDecisionMonitorTarget>> GetTargetsAsync(
            string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionMonitorTarget>>(
                [Target("CABA", "USD")]);
        public Task<TradingDecisionMonitorRunResult> RunIntradayAsync(
            string userId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct)
        {
            SawSharedQuote = quotes.ContainsKey("CABA");
            return Task.FromResult(new TradingDecisionMonitorRunResult(1, 1, 1, 0, 0, 0, 0, []));
        }
        public Task<int> ProcessEodConfirmationAsync(
            string userId, FinalActionSnapshotDto snapshot, CancellationToken ct) => Task.FromResult(0);
    }

    private static TradingDecisionMonitorTarget Target(string symbol, string currency) =>
        new(
            "owner", symbol, symbol, "Nyse", currency,
            TradingDecisionMonitorSourceTypes.Technical, "level", "Support",
            "VerifiedStructural", "Support", 10m, 10m, 10m,
            "ListingComparable", 1m, TradingDecisionTriggerDirections.Down,
            new DateOnly(2026, 12, 11), TradingDecisionMonitorPolicy.PolicyVersion,
            null, null, null, null, null, null, null, false);

    private sealed class FakeGuard(bool tradingDay = true) : ITradingSessionGuard
    {
        public Task<bool> IsTodayATradingDayAsync(CancellationToken ct = default) =>
            Task.FromResult(tradingDay);
        public Task<DateOnly?> GetLatestTradingDateAsync(CancellationToken ct = default) =>
            Task.FromResult<DateOnly?>(new DateOnly(2026, 12, 11));
    }

    private sealed class FakeOwner : IAutomationOwnerResolver
    {
        public Task<string?> ResolveOwnerIdAsync(CancellationToken ct = default) =>
            Task.FromResult<string?>("owner");
    }

    private sealed class FakeOps : IAutomationRunNotificationService
    {
        public Task SendRunSummaryAsync(AutomationRunLog run, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task SendOperationSummaryAsync(
            string operationKey, string action, string subject, string htmlBody,
            CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FixedClock(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
