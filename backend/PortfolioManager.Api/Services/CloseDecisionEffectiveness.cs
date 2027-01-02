using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;
using System.Security.Claims;

namespace PortfolioManager.Api.Services;

public static class CloseOutcomeStatuses
{
    public const string Favorable = "Favorable";
    public const string Unfavorable = "Unfavorable";
    public const string Flat = "Flat";
    public const string Pending = "Pending";
    public const string Unavailable = "Unavailable";
    /// <summary>Custom evaluation date is not after the close: there is nothing to observe, so the close is left out of the population.</summary>
    public const string Excluded = "Excluded";

    public static bool IsEligible(string status) => status is Favorable or Unfavorable or Flat;
}

public sealed record CloseOutcome(
    string Status,
    string? Reason,
    DateOnly? EvaluationSession,
    decimal? ExecutionPrice,
    decimal? FuturePrice,
    decimal? PostClosePct,
    decimal? AvoidedValue);

/// <summary>Where a close sits relative to the selected evaluation horizon, before any price data is needed.</summary>
public sealed record CloseOutcomePlan(CloseOutcome? Terminal, DateOnly? Target, MarketExchange Exchange);

/// <summary>
/// Price-only post-close evaluation of one closing transaction. Pure and deterministic: it never calls a provider, never
/// reads a bar after the cutoff and returns Unavailable rather than an estimate when the evidence is not comparable.
/// </summary>
public static class CloseOutcomeCalculator
{
    public static readonly string[] Periods = ["5D", "10D", "30D", "3M", "6M", "Custom"];

    public static int? SessionsFor(string period) => period switch
    {
        "5D" => 5,
        "10D" => 10,
        "30D" => 30,
        "3M" => 63,
        "6M" => 126,
        _ => null,
    };

    public static CloseOutcomePlan Plan(
        string symbol, DateOnly closeDate, string period, DateOnly? customDate, DateTime nowUtc, DateOnly? toDate)
    {
        var ex = TradingCalendar.ExchangeFor(symbol);
        var lastCompleted = TradingCalendar.LastCompletedSession(nowUtc, ex);
        var cutoff = toDate is { } t && t < lastCompleted ? t : lastCompleted;

        if (!TradingCalendar.IsTradingDay(closeDate, ex))
            return Terminal(ex, CloseOutcomeStatuses.Unavailable, "CloseDateNotTradingSession");

        if (period == "Custom")
        {
            if (customDate is null) throw new ArgumentException("A custom evaluation date is required.");
            var limit = customDate.Value < cutoff ? customDate.Value : cutoff;
            var valuation = limit;
            while (!TradingCalendar.IsTradingDay(valuation, ex)) valuation = valuation.AddDays(-1);
            if (closeDate >= valuation) return Terminal(ex, CloseOutcomeStatuses.Excluded, "NotBeforeEvaluationDate");
            return new CloseOutcomePlan(null, valuation, ex);
        }

        var sessions = SessionsFor(period) ?? throw new ArgumentException($"Unknown period '{period}'.");
        var target = closeDate;
        for (var i = 0; i < sessions; i++) target = TradingCalendar.NextTradingDay(target, ex);
        return target > cutoff
            ? Terminal(ex, CloseOutcomeStatuses.Pending, null)
            : new CloseOutcomePlan(null, target, ex);
    }

    public static CloseOutcome Finish(
        CloseOutcomePlan plan, string symbol, DateOnly closeDate, decimal executionPrice, decimal quantitySold,
        IReadOnlyList<MarketDailyClose>? closes)
    {
        if (plan.Terminal is { } done) return done;
        var target = plan.Target!.Value;
        if (executionPrice <= 0m) return Unavailable("InvalidExecutionPrice", target);
        if (quantitySold <= 0m) return Unavailable("InvalidQuantity", target);
        if (closes is not { Count: > 0 }) return Unavailable("NoPriceHistory", target);

        var reference = closes.FirstOrDefault(c => c.Date == closeDate && c.Close > 0m);
        if (reference is null) return Unavailable("NoReferenceBar", target);
        var future = closes.FirstOrDefault(c => c.Date == target && c.Close > 0m);
        if (future is null) return Unavailable("MissingTargetBar", target);

        var currency = TradingCurrency.Resolve(symbol, null).Code;
        if (new[] { reference, future }.Any(c => !string.IsNullOrWhiteSpace(c.PriceCurrency)
                && !string.Equals(c.PriceCurrency, currency, StringComparison.OrdinalIgnoreCase)))
            return Unavailable("CurrencyMismatch", target);

        // The provider series is split-adjusted; the recorded execution price is not. Comparability is established only when
        // the execution sits inside that session's own high/low range (ordinary volatility, however large, passes). A price
        // outside the range, or no range to check, is never "adjusted" or guessed: it is Unavailable, labelled split-like only
        // when the gap matches a common split ratio.
        var basisReason = AssessBasis(executionPrice, reference);
        if (basisReason is not null) return Unavailable(basisReason, target);

        var move = (future.Close - executionPrice) / executionPrice * 100m;
        var avoided = (executionPrice - future.Close) * quantitySold;
        var status = decimal.Round(future.Close, 4) == decimal.Round(executionPrice, 4)
            ? CloseOutcomeStatuses.Flat
            : future.Close < executionPrice ? CloseOutcomeStatuses.Favorable : CloseOutcomeStatuses.Unfavorable;
        if (status == CloseOutcomeStatuses.Flat) { move = 0m; avoided = 0m; }
        return new CloseOutcome(status, null, target, executionPrice, future.Close, move, avoided);
    }

    /// <summary>Slack on the session's high/low for rounding and prints just outside the regular range.</summary>
    public const decimal RangeSlack = 0.01m;
    private const decimal SplitRatioTolerance = 0.12m;
    private static readonly decimal[] SplitFactors = [1.5m, 2m, 3m, 4m, 5m, 8m, 10m, 15m, 20m];

    /// <summary>True when two prices that should be close differ by a common split ratio.</summary>
    public static bool IsSplitLikeRatio(decimal ratio) =>
        SplitFactors.Any(f => Math.Abs(ratio / f - 1m) <= SplitRatioTolerance
            || Math.Abs(ratio * f - 1m) <= SplitRatioTolerance);

    /// <summary>Null when the execution price is demonstrably on the provider's price basis; otherwise the reason it is not.</summary>
    public static string? AssessBasis(decimal executionPrice, MarketDailyClose reference)
    {
        var hasRange = reference.OriginalOhlcAvailable == true && reference.High > 0m && reference.Low > 0m;
        if (hasRange)
        {
            var low = Math.Min(reference.Low, reference.High) * (1m - RangeSlack);
            var high = Math.Max(reference.Low, reference.High) * (1m + RangeSlack);
            if (executionPrice >= low && executionPrice <= high) return null;
        }
        return IsSplitLikeRatio(reference.Close / executionPrice) ? "PriceBasisMismatch" : "PriceBasisUncertain";
    }

    private static CloseOutcomePlan Terminal(MarketExchange ex, string status, string? reason) =>
        new(new CloseOutcome(status, reason, null, null, null, null, null), null, ex);

    private static CloseOutcome Unavailable(string reason, DateOnly? target) =>
        new(CloseOutcomeStatuses.Unavailable, reason, target, null, null, null, null);
}

public sealed record CloseDecisionQuery(
    string Role = "All",
    string Period = "5D",
    DateOnly? ToDate = null,
    DateOnly? CustomDate = null,
    DateOnly? ClosedFrom = null,
    DateOnly? ClosedTo = null,
    string GroupBy = "Source");

public sealed record CurrencyAmountDto(string Currency, decimal Total, int Count);

public sealed record CloseDecisionSummaryDto(
    int TotalCloses,
    int EligibleCount,
    int FavorableCount,
    int UnfavorableCount,
    int FlatCount,
    int PendingCount,
    int UnavailableCount,
    int ExcludedCount,
    decimal? FavorablePct,
    decimal? UnfavorablePct,
    decimal? AverageAvoidedDeclinePct,
    IReadOnlyList<CurrencyAmountDto> AvoidedValueByCurrency);

public sealed record CloseDecisionBreakdownRowDto(
    string Key,
    int TotalCloses,
    int EligibleCount,
    int FavorableCount,
    decimal? FavorablePct,
    decimal? AverageAvoidedDeclinePct);

public sealed record CloseDecisionRowDto(
    int TransactionId,
    string Ticker,
    string Currency,
    string DecisionSource,
    string Role,
    string CloseDate,
    decimal QuantitySold,
    decimal ExecutionPrice,
    string Status,
    string? Reason,
    string? EvaluationDate,
    decimal? FuturePrice,
    decimal? PostClosePct,
    decimal? AvoidedPct,
    decimal? AvoidedValue,
    string Account = "",
    string EntrySource = "",
    int? AgeDays = null,
    int? SinceCloseDays = null,
    FinalActionAtTradeDto? FinalActionAtClose = null,
    decimal? LastPrice = null,
    decimal? LastPriceDiff = null);

public sealed record CloseDecisionEffectivenessDto(
    string Role,
    string Period,
    string GroupBy,
    string ToDate,
    string? CustomDate,
    CloseDecisionSummaryDto Summary,
    IReadOnlyList<CloseDecisionBreakdownRowDto> Breakdown,
    IReadOnlyList<CloseDecisionRowDto> Rows);

public interface ICloseDecisionEffectivenessService
{
    Task<CloseDecisionEffectivenessDto> GetAsync(CloseDecisionQuery query, CancellationToken ct = default);
}

public sealed class CloseDecisionEffectivenessService(
    AppDbContext db,
    IMarketDataProvider marketData,
    IMemoryCache cache,
    IHttpContextAccessor httpCtx) : ICloseDecisionEffectivenessService
{
    private static readonly TimeSpan SeriesCacheTtl = TimeSpan.FromMinutes(15);
    public static readonly string[] Roles = ["All", "Swing", "Non-Swing"];
    public static readonly string[] Groupings = ["Source", "Role"];
    private const string Unspecified = "Unspecified";

    /// <summary>Test seam; production uses the real clock.</summary>
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    public async Task<CloseDecisionEffectivenessDto> GetAsync(CloseDecisionQuery q, CancellationToken ct = default)
    {
        if (!Roles.Contains(q.Role, StringComparer.Ordinal)) throw new ArgumentException($"Unknown role filter '{q.Role}'.");
        if (!CloseOutcomeCalculator.Periods.Contains(q.Period, StringComparer.Ordinal)) throw new ArgumentException($"Unknown period '{q.Period}'.");
        if (!Groupings.Contains(q.GroupBy, StringComparer.Ordinal)) throw new ArgumentException($"Unknown grouping '{q.GroupBy}'.");
        if (q.Period == "Custom" && q.CustomDate is null) throw new ArgumentException("A custom evaluation date is required.");
        if (q.ClosedFrom is { } f && q.ClosedTo is { } t && f > t) throw new ArgumentException("Closed From cannot be after Closed To.");

        var now = UtcNow();
        var rows = await LoadClosesAsync(q, ct);

        var plans = rows.ToDictionary(r => r.Id, r => CloseOutcomeCalculator.Plan(
            r.Symbol, DateOnly.FromDateTime(r.CloseDate!.Value), q.Period, q.CustomDate, now, q.ToDate));
        var series = await LoadSeriesAsync(
            rows.Where(r => plans[r.Id].Terminal is null).Select(r => r.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), ct);

        var evaluated = rows.Select(r =>
        {
            series.TryGetValue(r.Symbol.ToUpperInvariant(), out var closes);
            var outcome = CloseOutcomeCalculator.Finish(plans[r.Id], r.Symbol, DateOnly.FromDateTime(r.CloseDate!.Value),
                r.ClosingPrice!.Value, r.Shares, closes);
            return (Row: r, Outcome: outcome);
        })
        .Where(x => x.Outcome.Status != CloseOutcomeStatuses.Excluded)
        .ToList();
        var excluded = rows.Count - evaluated.Count;

        var lastCompleted = TradingCalendar.LastCompletedSession(now, MarketExchange.Tsx);
        var toDate = q.ToDate is { } td && td < lastCompleted ? td : lastCompleted;

        var ids = evaluated.Select(x => x.Row.Id).ToList();
        var snapshots = ids.Count == 0
            ? new Dictionary<int, TransactionFinalActionSnapshot>()
            : (await db.TransactionFinalActionSnapshots.AsNoTracking().Where(s => ids.Contains(s.TransactionId)).ToListAsync(ct))
                .ToDictionary(s => s.TransactionId);
        var today = DateOnly.FromDateTime(TradingCalendar.TorontoNow(now));
        var lastPrices = await LoadLastPricesAsync(evaluated.Select(x => x.Row.Symbol), ct);

        return new CloseDecisionEffectivenessDto(
            q.Role, q.Period, q.GroupBy, toDate.ToString("yyyy-MM-dd"), q.CustomDate?.ToString("yyyy-MM-dd"),
            BuildSummary(evaluated.Select(x => (x.Row, x.Outcome)).ToList(), excluded),
            BuildBreakdown(evaluated, q.GroupBy),
            evaluated.Select(x => ToRow(x.Row, x.Outcome, today, FinalActionAtTradeCapture.ToDto(x.Row, snapshots.GetValueOrDefault(x.Row.Id)),
                lastPrices.TryGetValue(x.Row.Symbol, out var last) ? last : null))
                .OrderBy(r => r.PostClosePct is null)
                .ThenByDescending(r => r.PostClosePct ?? 0m)
                .ThenByDescending(r => r.TransactionId)
                .ToList());
    }

    private async Task<List<PortfolioItem>> LoadClosesAsync(CloseDecisionQuery q, CancellationToken ct)
    {
        var query = db.PortfolioItems.AsNoTracking().Where(p => p.TransactionType == "CLOSE" && !p.IsManual
            && p.CloseDate != null && p.ClosingPrice > 0m && p.Shares > 0m);
        var principal = httpCtx.HttpContext?.User;
        if (principal?.IsInRole("Admin") != true)
        {
            var uid = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            query = query.Where(p => p.UserId == uid || p.UserId == null);
        }
        if (q.ClosedFrom is { } from) { var d = from.ToDateTime(TimeOnly.MinValue); query = query.Where(p => p.CloseDate >= d); }
        if (q.ClosedTo is { } to) { var d = to.AddDays(1).ToDateTime(TimeOnly.MinValue); query = query.Where(p => p.CloseDate < d); }

        var rows = await query.ToListAsync(ct);
        return rows.Where(r => q.Role switch
        {
            "Swing" => IsSwing(r.HoldingRole),
            "Non-Swing" => !string.IsNullOrWhiteSpace(r.HoldingRole) && !IsSwing(r.HoldingRole),
            _ => true,
        }).ToList();
    }

    private static bool IsSwing(string? role) => string.Equals(role?.Trim(), "Swing", StringComparison.OrdinalIgnoreCase);

    private async Task<Dictionary<string, IReadOnlyList<MarketDailyClose>?>> LoadSeriesAsync(
        IReadOnlyList<string> symbols, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(4);
        var fetched = await Task.WhenAll(symbols.Select(async symbol =>
        {
            var key = $"close-decisions-closes:{symbol.ToUpperInvariant()}";
            if (cache.TryGetValue(key, out IReadOnlyList<MarketDailyClose>? hit)) return (symbol, hit);
            await gate.WaitAsync(ct);
            try
            {
                var closes = await marketData.GetDailyClosesAsync(symbol, ct);
                if (closes is { Count: > 0 }) cache.Set(key, closes, SeriesCacheTtl);
                return (symbol, closes);
            }
            finally { gate.Release(); }
        }));
        return fetched.ToDictionary(x => x.symbol.ToUpperInvariant(), x => x.Item2);
    }

    /// <summary>
    /// The same "Last Price" the Transactions page shows: the provider's current quote (not a session close, not the
    /// evaluation-date price). Symbols without a usable listing quote are simply absent, never 0.
    /// </summary>
    private async Task<Dictionary<string, decimal>> LoadLastPricesAsync(IEnumerable<string> symbols, CancellationToken ct)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var list = symbols.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return result;
        try
        {
            foreach (var (symbol, quote) in await marketData.GetBatchQuotesAsync(list, ct))
                if (TradingCurrency.IsListingQuote(symbol, quote)) result[symbol] = quote.CurrentPrice;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Last price is informational; the post-close evaluation does not depend on it.
        }
        return result;
    }

    private static CloseDecisionRowDto ToRow(PortfolioItem r, CloseOutcome o, DateOnly today, FinalActionAtTradeDto finalAction, decimal? lastPrice) => new(
        r.Id, r.Symbol, TradingCurrency.Resolve(r.Symbol, null).Code,
        string.IsNullOrWhiteSpace(r.DecisionSourceClosed) ? Unspecified : r.DecisionSourceClosed!,
        string.IsNullOrWhiteSpace(r.HoldingRole) ? Unspecified : r.HoldingRole!,
        r.CloseDate!.Value.ToString("yyyy-MM-dd"), r.Shares, r.ClosingPrice!.Value,
        o.Status, o.Reason, o.EvaluationSession?.ToString("yyyy-MM-dd"), o.FuturePrice,
        o.PostClosePct is { } p ? decimal.Round(p, 2) : null,
        o.PostClosePct is { } a ? decimal.Round(-a, 2) : null,
        o.AvoidedValue is { } v ? decimal.Round(v, 2) : null,
        string.IsNullOrWhiteSpace(r.AccountType) ? Unspecified : r.AccountType!.Trim(),
        string.IsNullOrWhiteSpace(r.DecisionSource) ? Unspecified : r.DecisionSource!.Trim(),
        TransactionAccounting.AgeDays(r, today), TransactionAccounting.SinceCloseDays(r, today), finalAction,
        lastPrice, lastPrice is { } lp ? decimal.Round((r.ClosingPrice!.Value - lp) * r.Shares, 2) : null);

    private static CloseDecisionSummaryDto BuildSummary(IReadOnlyList<(PortfolioItem Row, CloseOutcome Outcome)> items, int excluded)
    {
        var eligible = items.Where(x => CloseOutcomeStatuses.IsEligible(x.Outcome.Status)).ToList();
        int Count(string s) => items.Count(x => x.Outcome.Status == s);
        var fav = Count(CloseOutcomeStatuses.Favorable);
        var unfav = Count(CloseOutcomeStatuses.Unfavorable);
        var byCurrency = eligible
            .GroupBy(x => TradingCurrency.Resolve(x.Row.Symbol, null).Code)
            .Select(g => new CurrencyAmountDto(g.Key, decimal.Round(g.Sum(x => x.Outcome.AvoidedValue ?? 0m), 2), g.Count()))
            .OrderBy(c => c.Currency, StringComparer.Ordinal).ToList();
        return new CloseDecisionSummaryDto(
            items.Count, eligible.Count, fav, unfav, Count(CloseOutcomeStatuses.Flat),
            Count(CloseOutcomeStatuses.Pending), Count(CloseOutcomeStatuses.Unavailable), excluded,
            Pct(fav, eligible.Count), Pct(unfav, eligible.Count), AvgAvoided(eligible.Select(x => x.Outcome)), byCurrency);
    }

    private static IReadOnlyList<CloseDecisionBreakdownRowDto> BuildBreakdown(
        IReadOnlyList<(PortfolioItem Row, CloseOutcome Outcome)> items, string groupBy) =>
        items
            .GroupBy(x => groupBy == "Role"
                ? (string.IsNullOrWhiteSpace(x.Row.HoldingRole) ? Unspecified : x.Row.HoldingRole!.Trim())
                : (string.IsNullOrWhiteSpace(x.Row.DecisionSourceClosed) ? Unspecified : x.Row.DecisionSourceClosed!.Trim()),
                StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var eligible = g.Where(x => CloseOutcomeStatuses.IsEligible(x.Outcome.Status)).ToList();
                var fav = eligible.Count(x => x.Outcome.Status == CloseOutcomeStatuses.Favorable);
                return new CloseDecisionBreakdownRowDto(g.Key, g.Count(), eligible.Count, fav,
                    Pct(fav, eligible.Count), AvgAvoided(eligible.Select(x => x.Outcome)));
            })
            .OrderByDescending(r => r.EligibleCount).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Null (shown as N/A) when nothing is eligible, never 0%.</summary>
    private static decimal? Pct(int part, int whole) => whole == 0 ? null : decimal.Round(part * 100m / whole, 1);

    private static decimal? AvgAvoided(IEnumerable<CloseOutcome> eligible)
    {
        var moves = eligible.Where(o => o.PostClosePct.HasValue).Select(o => -o.PostClosePct!.Value).ToList();
        return moves.Count == 0 ? null : decimal.Round(moves.Average(), 2);
    }
}
