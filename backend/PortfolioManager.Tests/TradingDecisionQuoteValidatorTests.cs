using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionQuoteValidatorTests
{
    [Fact]
    public async Task MondayBoxingDay_BlocksCdrButAllowsUsListedSymbol()
    {
        await using var db = Db();
        var service = Validator(db);
        var now = new DateTime(2026, 12, 28, 17, 0, 0, DateTimeKind.Utc);
        var us = Target("CABA", "USD") with { Exchange = "Nyse" };
        var cdr = Target("NVDA.NE", "CAD") with { Exchange = "Tsx" };

        var usResult = await service.ValidateAsync(us, Quote("CABA", "USD", 17, 0, 28), now, default);
        var cdrResult = await service.ValidateAsync(cdr, Quote("NVDA.NE", "CAD", 17, 0, 28), now, default);

        Assert.True(usResult.IsUsable);
        Assert.False(cdrResult.IsUsable);
        Assert.Contains("OutOfSession", cdrResult.Reason);
    }

    [Fact]
    public async Task DelayedQuote_RequiresObservedProviderTimestampProgression()
    {
        await using var db = Db();
        var settings = new Dictionary<string, string?>
        {
            ["SwingAlerts:FeedDelayAllowanceMinutes:Cdr"] = "15",
        };
        var service = Validator(db, settings);
        var target = Target("NVDA.NE", "CAD");
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);

        var first = await service.ValidateAsync(
            target, Quote("NVDA.NE", "CAD", 16, 40), now, default);
        var advanced = await service.ValidateAsync(
            target, Quote("NVDA.NE", "CAD", 16, 41), now, default);

        Assert.False(first.IsUsable);
        Assert.Contains("progression", first.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.True(advanced.IsUsable);
        Assert.Equal(19 * 60, advanced.AgeSeconds);
    }

    [Fact]
    public async Task StaleQuote_ReportsAUsableReasonWithoutAdvancingMonitorState()
    {
        await using var db = Db();
        var service = Validator(db);
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);

        var result = await service.ValidateAsync(
            Target("CABA", "USD"), Quote("CABA", "USD", 16, 0), now, default);

        Assert.False(result.IsUsable);
        Assert.Contains("Stale", result.Reason);
    }

    [Fact]
    public async Task WrongListingOrCurrency_IsNotComparable()
    {
        await using var db = Db();
        var service = Validator(db);
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);
        var target = Target("CABA", "USD");

        var listing = await service.ValidateAsync(target, Quote("OTHER", "USD", 17, 0), now, default);
        var currency = await service.ValidateAsync(target, Quote("CABA", "CAD", 17, 0), now, default);

        Assert.False(listing.IsUsable);
        Assert.False(currency.IsUsable);
        Assert.Contains("Mismatch", listing.Reason);
        Assert.Contains("Mismatch", currency.Reason);
    }

    private static TradingDecisionIntradayQuoteValidator Validator(
        AppDbContext db, Dictionary<string, string?>? settings = null) =>
        new(
            db,
            new TradingDecisionMonitorOptions { MaxQuoteAgeMinutes = 10 },
            new ConfigurationBuilder().AddInMemoryCollection(settings ?? new()).Build());

    private static TradingDecisionMonitorTarget Target(string symbol, string currency) =>
        new(
            "owner", symbol, symbol, symbol.EndsWith(".NE") ? "Tsx" : "Nyse", currency,
            TradingDecisionMonitorSourceTypes.Technical, $"level:{symbol}", "Support",
            "VerifiedStructural", "Support", 40m, 40m, 40m, "ListingComparable", 1m,
            TradingDecisionTriggerDirections.Down, new DateOnly(2026, 12, 24),
            TradingDecisionMonitorPolicy.PolicyVersion, "HOLD", "HOLD", null, null,
            null, null, null, false);

    private static StockQuote Quote(
        string symbol, string currency, int hour, int minute, int day = 29) =>
        new()
        {
            Symbol = symbol,
            CurrentPrice = 41m,
            Currency = currency,
            MarketState = "REGULAR",
            SourcePriceTimestamp = new DateTimeOffset(
                2026, 12, day, hour, minute, 0,
                TimeSpan.Zero).ToUnixTimeSeconds(),
        };

    private static AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
