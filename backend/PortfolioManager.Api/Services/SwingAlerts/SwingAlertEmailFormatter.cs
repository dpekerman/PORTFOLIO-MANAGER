using System.Globalization;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.SwingAlerts;

/// <summary>Short plain-text STOP/TARGET alert content. No analysis, scores or recommendations.</summary>
public static class SwingAlertEmailFormatter
{
    public static string CurrencyPrefix(string currency) => currency.ToUpperInvariant() switch
    {
        "CAD" => "C$",
        "USD" => "$",
        var other => other + " ",
    };

    public static string Price(string currency, decimal value) =>
        CurrencyPrefix(currency) + value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>(Observed - Trigger) / Trigger * 100, signed, two decimals.</summary>
    public static decimal DifferencePct(decimal observed, decimal trigger) =>
        trigger == 0m ? 0m : Math.Round((observed - trigger) / trigger * 100m, 2, MidpointRounding.AwayFromZero);

    public static string SignedPercent(decimal observed, decimal trigger) =>
        DifferencePct(observed, trigger).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);

    public static string Subject(string kind, string symbol, bool eodReminder)
    {
        var core = kind == SwingAlertKinds.Target ? $"TARGET ALERT! {symbol}" : $"STOP ALERT! {symbol}";
        return eodReminder ? $"EOD REMINDER \u2014 {core}" : core;
    }

    public static string Body(string kind, string symbol, string currency, decimal level, decimal observed)
    {
        var label = kind == SwingAlertKinds.Target ? "Target" : "Stop";
        return $"{symbol}\r\n\r\n{label}: {Price(currency, level)}\r\n\r\nCurrent: {Price(currency, observed)}\r\n\r\n"
            + $"Difference vs {label}: {SignedPercent(observed, level)}%";
    }
}
