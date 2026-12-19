using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

// PM-039: Performance analytics. Synthetic data, in-memory EF and a fake market-data provider.
public class Pm039PerformanceAnalyticsTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 20, 0, 0, DateTimeKind.Utc);

    private sealed class TestAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private static TestAccessor Trader(string userId = "u1") => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Role, "Trader")], "test")),
        },
    };

    private sealed class FakeMarket(Dictionary<string, decimal> prices) : IMarketDataProvider
    {
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MarketDailyClose>?>(null);
        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) => Task.FromResult<StockQuote?>(null);
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default) =>
            Task.FromResult(symbols.Where(prices.ContainsKey).ToDictionary(s => s, s => new StockQuote { Symbol = s, CurrentPrice = prices[s] }));
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => Task.FromResult(("", ""));
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SymbolSearchResult>>([]);
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => Task.FromResult<FundamentalsSnapshot?>(null);
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, DateTime>());
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, decimal>());
    }

    private static PortfolioItem Close(string symbol, decimal shares, decimal cost, decimal exit, DateTime closed,
        string account = "TFSA", string role = "Swing", string? entry = "Catalyst", string? closing = "Risk Control", DateTime? opened = null) => new()
    {
        UserId = "u1", Symbol = symbol, CompanyName = symbol, Shares = shares, AverageCostBasis = cost, ClosingPrice = exit,
        TransactionType = "CLOSE", AccountType = account, HoldingRole = role, DecisionSource = entry, DecisionSourceClosed = closing,
        OpenDate = opened ?? new DateTime(2026, 1, 5), CloseDate = closed,
    };

    private static PortfolioItem Open(string symbol, decimal shares, decimal cost, string account = "TFSA", string role = "Strategic",
        string? entry = "Valuation") => new()
    {
        UserId = "u1", Symbol = symbol, CompanyName = symbol, Shares = shares, AverageCostBasis = cost, TransactionType = "OPEN",
        AccountType = account, HoldingRole = role, DecisionSource = entry, OpenDate = new DateTime(2026, 5, 1),
    };

    private static PerformanceAnalyticsService Service(Dictionary<string, decimal>? prices, params PortfolioItem[] items)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Pm033RiskTests.SimulateRowVersions(db);
        db.PortfolioItems.AddRange(items);
        db.SaveChanges();
        return new PerformanceAnalyticsService(db, new FakeMarket(prices ?? []), Trader()) { UtcNow = () => Now };
    }

    private static readonly DateTime Mar10 = new(2026, 3, 10);
    private static readonly DateTime Apr20 = new(2026, 4, 20);

    [Fact]
    public async Task Realized_matches_the_transactions_formula_and_partial_closes_count_once_each()
    {
        // Same holding closed in two parts at different prices (a partial close splits the lot).
        var svc = Service(null,
            Close("AAA.TO", 60, 10m, 12m, Mar10),
            Close("AAA.TO", 40, 10m, 9m, Apr20));

        var r = await svc.GetAsync(new PerformanceQuery());

        r.Rows.Should().HaveCount(2);
        r.Rows.Sum(x => x.ProfitLoss!.Value).Should().Be(60 * 2m + 40 * -1m);
        var t = r.Totals.Single();
        t.Currency.Should().Be("CAD");
        t.ClosedCount.Should().Be(2);
        t.WinCount.Should().Be(1);
        t.Realized.Should().Be(80m);
    }

    [Fact]
    public async Task Currencies_and_accounts_are_separated_and_filters_drive_totals()
    {
        var svc = Service(null,
            Close("AAA.TO", 10, 10m, 11m, Mar10, account: "TFSA"),
            Close("AAA.TO", 10, 10m, 13m, Mar10, account: "RRSP"),
            Close("BBB", 10, 20m, 25m, Mar10, account: "TFSA"));

        var all = await svc.GetAsync(new PerformanceQuery());
        all.Totals.Select(t => (t.Currency, t.Realized)).Should().Equal(("CAD", 40m), ("USD", 50m));

        var rrsp = await svc.GetAsync(new PerformanceQuery(Account: "RRSP"));
        rrsp.Totals.Should().ContainSingle().Which.Realized.Should().Be(30m);
        rrsp.Options.Accounts.Should().Contain(["RRSP", "TFSA"], "options come from the unfiltered scope");

        var usd = await svc.GetAsync(new PerformanceQuery(Currency: "USD"));
        usd.Rows.Should().ContainSingle().Which.Ticker.Should().Be("BBB");
    }

    [Fact]
    public async Task Closed_results_use_the_closing_source_and_expose_the_entry_source()
    {
        var svc = Service(null, Close("AAA.TO", 10, 10m, 11m, Mar10, entry: "Catalyst", closing: "Risk Control"));

        var r = await svc.GetAsync(new PerformanceQuery());

        r.Sources.Should().ContainSingle().Which.Source.Should().Be("Risk Control");
        var row = r.Rows.Single();
        row.EntrySource.Should().Be("Catalyst");
        row.ClosingSource.Should().Be("Risk Control");
        (await svc.GetAsync(new PerformanceQuery(Source: "Catalyst"))).Rows.Should().BeEmpty("source filters the attribution (closing) source");
    }

    [Fact]
    public async Task Open_view_values_live_lots_and_excludes_unpriced_lots_from_totals()
    {
        var svc = Service(new() { ["AAA.TO"] = 12m }, Open("AAA.TO", 100, 10m), Open("NOQUOTE.TO", 50, 5m));

        var r = await svc.GetAsync(new PerformanceQuery(View: PerformanceViews.Open));

        var t = r.Totals.Single();
        t.OpenCount.Should().Be(2);
        t.UnpricedOpenCount.Should().Be(1);
        t.Unrealized.Should().Be(200m);
        r.Rows.Single(x => x.Ticker == "NOQUOTE.TO").Valuation.Should().Be("PriceUnavailable");
        r.Rows.Single(x => x.Ticker == "NOQUOTE.TO").ProfitLoss.Should().BeNull();
        r.Rows.Single(x => x.Ticker == "AAA.TO").AgeDays.Should().Be(60);
    }

    [Fact]
    public async Task Combined_keeps_realized_and_unrealized_separate_per_source_and_sums_per_currency()
    {
        var svc = Service(new() { ["AAA.TO"] = 12m },
            Close("AAA.TO", 10, 10m, 11m, Mar10, entry: "Valuation", closing: "Risk Control"),
            Open("AAA.TO", 100, 10m, entry: "Valuation"));

        var r = await svc.GetAsync(new PerformanceQuery(View: PerformanceViews.Combined));

        var t = r.Totals.Single();
        (t.Realized, t.Unrealized, t.Combined).Should().Be((10m, 200m, 210m));
        r.Sources.Should().HaveCount(2, "Risk Control (closing) and Valuation (entry) are different attributions");
        r.Sources.Single(s => s.Source == "Risk Control").Unrealized.Should().Be(0m);
        r.Sources.Single(s => s.Source == "Valuation").Realized.Should().Be(0m);
        r.AttributionPolicy.Should().Contain("never blends");
    }

    [Fact]
    public async Task Past_reporting_date_limits_open_valuation_instead_of_mixing_current_prices()
    {
        var svc = Service(new() { ["AAA.TO"] = 12m },
            Close("AAA.TO", 10, 10m, 11m, Mar10),
            Close("AAA.TO", 10, 10m, 11m, Apr20),
            Open("AAA.TO", 100, 10m));

        var r = await svc.GetAsync(new PerformanceQuery(View: PerformanceViews.Combined, AsOf: new DateOnly(2026, 4, 1)));

        r.ValuationIsCurrent.Should().BeFalse();
        r.Limitation.Should().NotBeNullOrEmpty();
        r.Rows.Should().ContainSingle("only the March close is on or before the reporting date and no open valuation is mixed in")
            .Which.Status.Should().Be("Closed");
    }

    [Fact]
    public async Task Transaction_date_filters_are_independent_of_the_reporting_date()
    {
        var svc = Service(null, Close("AAA.TO", 10, 10m, 11m, Mar10), Close("AAA.TO", 10, 10m, 11m, Apr20));

        var r = await svc.GetAsync(new PerformanceQuery(From: new DateOnly(2026, 4, 1), To: new DateOnly(2026, 4, 30)));

        r.ValuationIsCurrent.Should().BeTrue();
        r.Rows.Should().ContainSingle().Which.CloseDate.Should().Be("2026-04-20");
    }

    [Fact]
    public void Age_and_since_close_follow_the_transactions_definitions()
    {
        var closed = Close("AAA.TO", 1, 1m, 2m, new DateTime(2026, 3, 10), opened: new DateTime(2026, 1, 5));
        var today = new DateOnly(2026, 6, 30);

        TransactionAccounting.AgeDays(closed, today).Should().Be(64, "closed AGE = close date - open date");
        TransactionAccounting.SinceCloseDays(closed, today).Should().Be(112);
        TransactionAccounting.SinceCloseDays(closed, new DateOnly(2026, 3, 1)).Should().BeNull("a future close is bad data, never negative");
        var open = Open("AAA.TO", 1, 1m);
        TransactionAccounting.AgeDays(open, today).Should().Be(60, "open AGE = today - open date");
        TransactionAccounting.SinceCloseDays(open, today).Should().BeNull();
    }

    [Fact]
    public async Task Other_users_rows_are_not_included()
    {
        var other = Close("AAA.TO", 10, 10m, 11m, Mar10);
        other.UserId = "someone-else";
        var svc = Service(null, other, Close("BBB.TO", 10, 10m, 11m, Mar10));

        (await svc.GetAsync(new PerformanceQuery())).Rows.Should().ContainSingle().Which.Ticker.Should().Be("BBB.TO");
    }

    [Fact]
    public async Task Invalid_inputs_are_rejected()
    {
        var svc = Service(null);
        await svc.Invoking(s => s.GetAsync(new PerformanceQuery(View: "Nope"))).Should().ThrowAsync<ArgumentException>();
        await svc.Invoking(s => s.GetAsync(new PerformanceQuery(From: new DateOnly(2026, 5, 1), To: new DateOnly(2026, 4, 1)))).Should().ThrowAsync<ArgumentException>();
        await svc.Invoking(s => s.GetAsync(new PerformanceQuery(AsOf: new DateOnly(2026, 7, 5)))).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Real_partial_close_through_portfolio_service_reconciles_without_double_counting()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Pm033RiskTests.SimulateRowVersions(db);
        db.AccountTypes.Add(new AccountType { Name = "A", NormalizedName = "A" });
        db.SaveChanges();
        var portfolio = new PortfolioService(db, null!, new MutationClock(), Trader());
        var open = await portfolio.AddAsync(new("SYNTH.TO", "Synthetic", 100, 10, "OPEN", "A", new DateTime(2026, 1, 5), null, null, "Catalyst", "Swing", null));
        await portfolio.UpdateAsync(open.Id, new UpdatePortfolioItemRequest("Synthetic", 40, 10, TransactionType: "CLOSE", AccountType: "A",
            OpenDate: new DateTime(2026, 1, 5), CloseDate: new DateTime(2026, 3, 10), ClosingPrice: 12m, HoldingRole: "Swing",
            DecisionSource: "Catalyst", DecisionSourceClosed: "Risk Control"));
        var svc = new PerformanceAnalyticsService(db, new FakeMarket(new() { ["SYNTH.TO"] = 11m }), Trader()) { UtcNow = () => Now };

        var r = await svc.GetAsync(new PerformanceQuery(View: PerformanceViews.Combined));

        var t = r.Totals.Single();
        (t.ClosedCount, t.OpenCount).Should().Be((1, 1));
        t.Realized.Should().Be(80m, "40 closed shares x (12 - 10)");
        t.Unrealized.Should().Be(60m, "only the 60 remaining shares are valued");
        r.Rows.Sum(x => x.Quantity).Should().Be(100m, "closed + open quantity equals the original lot");
    }

    [Fact]
    public async Task Close_effectiveness_rows_carry_final_action_at_close_as_unavailable_when_no_evidence_exists()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Pm033RiskTests.SimulateRowVersions(db);
        db.PortfolioItems.Add(Close("AAA.TO", 10, 10m, 11m, Mar10));
        db.SaveChanges();
        var svc = new CloseDecisionEffectivenessService(db, new FakeMarket([]), new MemoryCache(new MemoryCacheOptions()), Trader()) { UtcNow = () => Now };

        var r = await svc.GetAsync(new CloseDecisionQuery());

        var row = r.Rows.Single();
        row.Account.Should().Be("TFSA");
        row.EntrySource.Should().Be("Catalyst");
        row.AgeDays.Should().Be(64);
        row.SinceCloseDays.Should().Be(112);
        row.FinalActionAtClose.Should().NotBeNull();
        row.FinalActionAtClose!.Status.Should().Be(TransactionFinalActionSnapshot.Unavailable);
        row.FinalActionAtClose.Id.Should().BeNull("missing evidence is never inferred as HOLD");
    }
}
