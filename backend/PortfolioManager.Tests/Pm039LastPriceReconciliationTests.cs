using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

// PM-039 UAT: Close Decision Effectiveness "Last Price" must reconcile with the Transactions page (DIFF $).
// Figures reproduce the TSLA.TO case from UAT: sold 500 @ 32.96 on 2026-10-22; 5th session after = 34.81; last price 30.08.
public class Pm039LastPriceReconciliationTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 22, 0, 0, DateTimeKind.Utc); // Saturday; last completed session = Fri 12-11

    private sealed class Accessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u1"), new Claim(ClaimTypes.Role, "Trader")], "test")),
        };
    }

    private sealed class Market(List<MarketDailyClose> bars, decimal? quote) : IMarketDataProvider
    {
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MarketDailyClose>?>(bars);
        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) => Task.FromResult<StockQuote?>(null);
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default) =>
            Task.FromResult(quote is { } q
                ? symbols.ToDictionary(s => s, s => new StockQuote { Symbol = s, CurrentPrice = q, Currency = "CAD" })
                : new Dictionary<string, StockQuote>());
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => Task.FromResult(("", ""));
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SymbolSearchResult>>([]);
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => Task.FromResult<FundamentalsSnapshot?>(null);
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, DateTime>());
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
    }

    private static MarketDailyClose Bar(DateOnly d, decimal close) =>
        new(d, close, close, close * 1.05m, close * 0.95m, 1_000, true, "CAD");

    private static CloseDecisionEffectivenessService Service(decimal? lastQuote)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Pm033RiskTests.SimulateRowVersions(db);
        db.PortfolioItems.Add(new PortfolioItem
        {
            UserId = "u1", Symbol = "TSLA.TO", CompanyName = "TSLA CDR", Shares = 500, AverageCostBasis = 30.83m, ClosingPrice = 32.96m,
            TransactionType = "CLOSE", AccountType = "TFSA_D_TD", HoldingRole = "Swing", DecisionSource = "Catalyst",
            DecisionSourceClosed = "Risk Control - all out", OpenDate = new DateTime(2026, 9, 1), CloseDate = new DateTime(2026, 10, 22),
        });
        db.SaveChanges();

        var bars = new List<MarketDailyClose>();
        for (var d = new DateOnly(2026, 10, 1); d <= new DateOnly(2026, 12, 11); d = d.AddDays(1))
        {
            if (TradingCalendar.ExchangeFor("TSLA.TO") is var ex && !TradingCalendar.IsTradingDay(d, ex)) continue;
            var price = d == new DateOnly(2026, 10, 22) ? 32.35m
                : d == new DateOnly(2026, 10, 29) ? 34.81m   // 5th session after the close
                : d == new DateOnly(2026, 12, 11) ? 30.08m   // latest completed session
                : 33m;
            bars.Add(Bar(d, price));
        }
        return new CloseDecisionEffectivenessService(db, new Market(bars, lastQuote), new MemoryCache(new MemoryCacheOptions()), new Accessor()) { UtcNow = () => Now };
    }

    [Fact]
    public async Task Last_price_and_diff_match_the_transactions_page_formula()
    {
        var row = (await Service(30.08m).GetAsync(new CloseDecisionQuery())).Rows.Single();

        row.LastPrice.Should().Be(30.08m);
        row.LastPriceDiff.Should().Be(1440.00m, "Transactions DIFF $ = (closing price - last price) x shares = (32.96 - 30.08) x 500");
    }

    [Fact]
    public async Task Five_day_evaluation_uses_the_evaluation_date_price_not_the_last_price()
    {
        var row = (await Service(30.08m).GetAsync(new CloseDecisionQuery(Period: "5D"))).Rows.Single();

        row.FuturePrice.Should().Be(34.81m);
        row.EvaluationDate.Should().Be("2026-10-29");
        row.AvoidedValue.Should().Be(-925.00m, "(32.96 - 34.81) x 500: the stock rose in the 5 sessions after the sale");
        row.PostClosePct.Should().Be(5.61m);
        row.Status.Should().Be("Unfavorable");
        row.LastPriceDiff.Should().NotBe(row.AvoidedValue, "different price dates answer different questions");
    }

    [Fact]
    public async Task Evaluating_on_the_latest_session_makes_avoided_value_equal_transactions_diff()
    {
        var row = (await Service(30.08m).GetAsync(new CloseDecisionQuery(Period: "Custom", CustomDate: new DateOnly(2026, 12, 12)))).Rows.Single();

        row.EvaluationDate.Should().Be("2026-12-11");
        row.FuturePrice.Should().Be(30.08m);
        row.AvoidedValue.Should().Be(row.LastPriceDiff).And.Be(1440.00m);
        row.Status.Should().Be("Favorable");
    }

    [Fact]
    public async Task A_missing_quote_leaves_last_price_empty_instead_of_zero()
    {
        var row = (await Service(null).GetAsync(new CloseDecisionQuery())).Rows.Single();

        row.LastPrice.Should().BeNull();
        row.LastPriceDiff.Should().BeNull();
        row.AvoidedValue.Should().NotBeNull("the post-close evaluation does not depend on the live quote");
    }
}
