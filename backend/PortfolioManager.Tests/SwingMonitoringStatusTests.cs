using Microsoft.Extensions.Configuration;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Tests;

public sealed class SwingMonitoringStatusTests
{
    private readonly IConfiguration _config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SwingAlerts:MaxQuoteAgeMinutes"] = "10",
        })
        .Build();

    [Fact]
    public void FreshOpenSessionQuote_AllowsRiskMonitoring()
    {
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);
        var quote = Quote(now.AddMinutes(-5));
        var result = SwingTradingService.AssessMonitoring("KKR.TO", quote, null, true, _config, now);

        Assert.Equal("Available", result.State);
    }

    [Fact]
    public void FrozenOpenSessionQuote_BlocksRiskMonitoringAfterTenMinutes()
    {
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);
        var quote = Quote(now.AddMinutes(-11));
        var result = SwingTradingService.AssessMonitoring("KKR.TO", quote, null, true, _config, now);

        Assert.Equal("MonitoringStale", result.State);
        Assert.Contains("stop/target monitoring is unavailable", result.Reason);
    }

    [Fact]
    public void ExpectedMarketClosure_DoesNotReportAMonitoringFailure()
    {
        var now = new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc);
        var result = SwingTradingService.AssessMonitoring("KKR.TO", Quote(now.AddMinutes(-60)), null, true, _config, now);

        Assert.Equal("Closed", result.State);
    }

    [Fact]
    public void MissingQuote_IsExplicitlyUnavailableDuringTheSession()
    {
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);
        var result = SwingTradingService.AssessMonitoring("KKR.TO", null, null, true, _config, now);

        Assert.Equal("MonitoringUnavailable", result.State);
    }

    private static StockQuote Quote(DateTime providerAt) => new()
    {
        Symbol = "KKR.TO",
        Currency = "CAD",
        CurrentPrice = 20m,
        MarketState = "REGULAR",
        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        SourcePriceTimestamp = new DateTimeOffset(providerAt).ToUnixTimeSeconds(),
    };
}
