using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionPersonalActionPolicyTests
{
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
    public void ApprovedAction_HasCanonicalIntentLevelAndDirection(
        string label, string intent, string level, string direction)
    {
        var action = TradingDecisionPersonalActionPolicy.Resolve(label);

        Assert.NotNull(action);
        Assert.Equal(intent, action.Intent);
        Assert.Equal(level, action.Level);
        Assert.Equal(direction, action.Direction);
    }

    [Fact]
    public void WatchAction_RemainsAdvisoryAndNonExecutable()
    {
        var action = TradingDecisionPersonalActionPolicy.Resolve("Watch price rise");

        Assert.NotNull(action);
        Assert.Equal(TradingDecisionPlanIntents.Watch, action.Intent);
        Assert.Equal("Entry", action.Level);
        Assert.NotEqual(TradingDecisionPlanIntents.Buy, action.Intent);
        Assert.NotEqual(TradingDecisionPlanIntents.Sell, action.Intent);
    }

    [Fact]
    public void GeneratedDescription_UsesListingCurrencyAndBoundary()
    {
        var action = TradingDecisionPersonalActionPolicy.Resolve("Protect profits")!;

        Assert.Equal(
            "Protect profits when price falls to C$2,920 or below.",
            TradingDecisionPersonalActionPolicy.NextCondition(action, 2920m, "CAD"));
    }
}
