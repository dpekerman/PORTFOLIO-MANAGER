using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public static class TradingDecisionPersonalActionPolicy
{
    public static IReadOnlyList<TradingDecisionPersonalAction> All { get; } =
    [
        new("Buy on pullback", TradingDecisionPlanIntents.Buy, "Entry", TradingDecisionTriggerDirections.Down),
        new("Buy on breakout", TradingDecisionPlanIntents.Buy, "Entry", TradingDecisionTriggerDirections.Up),
        new("Add on pullback", TradingDecisionPlanIntents.Add, "Entry", TradingDecisionTriggerDirections.Down),
        new("Add on breakout", TradingDecisionPlanIntents.Add, "Entry", TradingDecisionTriggerDirections.Up),
        new("Trim on strength", TradingDecisionPlanIntents.Trim, "Target", TradingDecisionTriggerDirections.Up),
        new("Trim on weakness", TradingDecisionPlanIntents.Trim, "Target", TradingDecisionTriggerDirections.Down),
        new("Sell on strength", TradingDecisionPlanIntents.Sell, "Target", TradingDecisionTriggerDirections.Up),
        new("Sell on weakness", TradingDecisionPlanIntents.Sell, "Target", TradingDecisionTriggerDirections.Down),
        new("Protect profits", TradingDecisionPlanIntents.Protect, "Stop", TradingDecisionTriggerDirections.Down),
        new("Watch price rise", TradingDecisionPlanIntents.Watch, "Entry", TradingDecisionTriggerDirections.Up),
        new("Watch price decline", TradingDecisionPlanIntents.Watch, "Entry", TradingDecisionTriggerDirections.Down),
    ];

    public static TradingDecisionPersonalAction? Resolve(string? action) =>
        All.FirstOrDefault(item => string.Equals(
            item.Action, action?.Trim(), StringComparison.Ordinal));

    public static string NextCondition(
        TradingDecisionPersonalAction action, decimal price, string currency)
    {
        var comparison = action.Direction == TradingDecisionTriggerDirections.Up
            ? "rises to"
            : "falls to";
        var suffix = action.Direction == TradingDecisionTriggerDirections.Up
            ? "or above"
            : "or below";
        var symbol = currency == "USD" ? "US$" : "C$";
        return $"{action.Action} when price {comparison} {symbol}{price:#,##0.####} {suffix}.";
    }
}

public sealed record TradingDecisionPersonalAction(
    string Action,
    string Intent,
    string Level,
    string Direction);
