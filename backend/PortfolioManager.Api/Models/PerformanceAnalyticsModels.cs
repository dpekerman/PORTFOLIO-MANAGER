namespace PortfolioManager.Api.Models;

/// <summary>Views of the Performance screen. Closed = realized only, Open = unrealized only, Combined = both side by side.</summary>
public static class PerformanceViews
{
    public const string Closed = "Closed";
    public const string Open = "Open";
    public const string Combined = "Combined";
    public static readonly string[] All = [Closed, Open, Combined];
}

/// <summary>
/// From/To filter TRANSACTION dates (close date for closed rows, open date for open rows). AsOf is the reporting /
/// valuation date and is independent of them; null means "now".
/// </summary>
public sealed record PerformanceQuery(
    string View = PerformanceViews.Closed,
    string Role = "All",
    string? Source = null,
    string? Ticker = null,
    string? Account = null,
    string? Currency = null,
    DateOnly? From = null,
    DateOnly? To = null,
    DateOnly? AsOf = null);

/// <summary>
/// One closing transaction (a CLOSE row = the quantity actually closed at its own cost basis) or one open lot.
/// AttributionSource is the CLOSING source for closed rows and the ENTRY source for open rows; both are also exposed.
/// </summary>
public sealed record PerformanceRowDto(
    int TransactionId,
    string Ticker,
    string CompanyName,
    string Account,
    string Role,
    string Status,
    string Currency,
    string EntrySource,
    string? ClosingSource,
    string AttributionSource,
    string? OpenDate,
    string? CloseDate,
    int? AgeDays,
    int? SinceCloseDays,
    decimal Quantity,
    decimal AverageCost,
    decimal? ExitOrCurrentPrice,
    decimal? ProfitLoss,
    decimal? ProfitLossPct,
    string Valuation);

public sealed record PerformanceCurrencyTotalsDto(
    string Currency,
    int ClosedCount,
    int WinCount,
    decimal? WinRatePct,
    decimal Realized,
    int OpenCount,
    int ProfitableOpenCount,
    decimal? ProfitableOpenPct,
    int UnpricedOpenCount,
    decimal Unrealized,
    decimal Combined);

/// <summary>
/// Per source and currency. Realized uses the closing source, Unrealized uses the entry source; there is deliberately no
/// blended per-source "combined" figure because the two sides are attributed by different decisions.
/// </summary>
public sealed record PerformanceSourceRowDto(
    string Source,
    string Currency,
    int ClosedCount,
    int WinCount,
    decimal? WinRatePct,
    decimal? AverageReturnPct,
    decimal? AverageHoldingDays,
    decimal Realized,
    int OpenCount,
    decimal Unrealized);

public sealed record PerformanceOptionsDto(
    IReadOnlyList<string> Tickers,
    IReadOnlyList<string> Accounts,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Currencies);

public sealed record PerformanceDto(
    string View,
    string AsOf,
    bool ValuationIsCurrent,
    string? Limitation,
    string AttributionPolicy,
    IReadOnlyList<PerformanceCurrencyTotalsDto> Totals,
    IReadOnlyList<PerformanceSourceRowDto> Sources,
    IReadOnlyList<PerformanceRowDto> Rows,
    PerformanceOptionsDto Options);
