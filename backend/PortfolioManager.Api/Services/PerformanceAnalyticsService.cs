using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services;

/// <summary>
/// The accounting rules the Transactions and Portfolio screens already apply, expressed once on the server so analytics
/// never re-derives them differently. A CLOSE row is the quantity actually closed (a partial close splits the lot) with
/// its own average cost, so no allocation is needed here. The schema carries no commission/fee field and no FX rate.
/// </summary>
public static class TransactionAccounting
{
    public static bool IsClosed(PortfolioItem p) =>
        string.Equals(p.TransactionType, "CLOSE", StringComparison.OrdinalIgnoreCase);

    /// <summary>Realized gain/loss of a closing row: (closing price - average cost) x closed shares. Null without a closing price.</summary>
    public static decimal? RealizedGainLoss(PortfolioItem p) =>
        p.ClosingPrice is { } cp ? (cp - p.AverageCostBasis) * p.Shares : null;

    /// <summary>Unrealized gain/loss of an open lot at a live price, or the manual value for manual holdings.</summary>
    public static decimal UnrealizedGainLoss(PortfolioItem p, decimal? livePrice) =>
        p.IsManual
            ? (p.ManualMarketValue ?? p.AverageCostBasis * p.Shares) - p.AverageCostBasis * p.Shares
            : ((livePrice ?? p.AverageCostBasis) - p.AverageCostBasis) * p.Shares;

    /// <summary>Gain as a percentage of cost; 0 when the cost is 0 (same as the Transactions grid).</summary>
    public static decimal GainPct(decimal gainLoss, PortfolioItem p)
    {
        var cost = p.AverageCostBasis * p.Shares;
        return cost == 0m ? 0m : gainLoss / cost * 100m;
    }

    /// <summary>AGE: closed rows close date - open date, open rows reference date - open date; whole calendar days.</summary>
    public static int? AgeDays(PortfolioItem p, DateOnly reference)
    {
        if (p.OpenDate is not { } open) return null;
        var end = IsClosed(p) && p.CloseDate is { } close ? DateOnly.FromDateTime(close) : reference;
        return end.DayNumber - DateOnly.FromDateTime(open).DayNumber;
    }

    /// <summary>SINCE CLOSE: calendar days from the close date to the reference date; null when open, undated or in the future.</summary>
    public static int? SinceCloseDays(PortfolioItem p, DateOnly reference)
    {
        if (!IsClosed(p) || p.CloseDate is not { } close) return null;
        var days = reference.DayNumber - DateOnly.FromDateTime(close).DayNumber;
        return days >= 0 ? days : null;
    }
}

public interface IPerformanceAnalyticsService
{
    Task<PerformanceDto> GetAsync(PerformanceQuery query, CancellationToken ct = default);
}

public sealed class PerformanceAnalyticsService(
    AppDbContext db,
    IMarketDataProvider marketData,
    IHttpContextAccessor httpCtx) : IPerformanceAnalyticsService
{
    public const string Unspecified = "Unspecified";
    public const string AttributionPolicyText =
        "Realized P/L is attributed to the closing Decision Source; unrealized P/L to the entry Decision Source. " +
        "Combined shows both side by side and never blends them into one per-source figure.";

    /// <summary>Test seam; production uses the real clock.</summary>
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    public async Task<PerformanceDto> GetAsync(PerformanceQuery q, CancellationToken ct = default)
    {
        if (!PerformanceViews.All.Contains(q.View, StringComparer.Ordinal)) throw new ArgumentException($"Unknown view '{q.View}'.");
        if (!CloseDecisionEffectivenessService.Roles.Contains(q.Role, StringComparer.Ordinal)) throw new ArgumentException($"Unknown role filter '{q.Role}'.");
        if (q.From is { } f && q.To is { } t && f > t) throw new ArgumentException("From cannot be after To.");

        var today = DateOnly.FromDateTime(TradingCalendar.TorontoNow(UtcNow()));
        var asOf = q.AsOf is { } a && a < today ? a : today;
        var current = asOf == today;
        if (q.AsOf is { } future && future > today) throw new ArgumentException("The reporting date cannot be in the future.");

        var wantClosed = q.View is PerformanceViews.Closed or PerformanceViews.Combined;
        var wantOpen = q.View is PerformanceViews.Open or PerformanceViews.Combined;
        string? limitation = null;
        if (wantOpen && !current)
        {
            limitation = "Open holdings cannot be valued as of a past date: reliable historical holdings and price snapshots are not available, " +
                "and current prices are never mixed with a historical date. Choose today's date for Open and Combined results.";
            wantOpen = false;
        }

        var items = await LoadScopeAsync(ct);
        var rows = new List<PerformanceRowDto>();

        if (wantClosed)
        {
            foreach (var p in items.Where(x => TransactionAccounting.IsClosed(x) && x.ClosingPrice != null))
            {
                var closeDate = p.CloseDate is { } c ? DateOnly.FromDateTime(c) : (DateOnly?)null;
                if (closeDate is { } cd && cd > asOf) continue;
                if (closeDate is null && (q.From is not null || q.To is not null || !current)) continue;
                if (q.From is { } from && closeDate < from) continue;
                if (q.To is { } to && closeDate > to) continue;
                rows.Add(ToClosedRow(p, asOf));
            }
        }

        if (wantOpen)
        {
            var open = items.Where(x => !TransactionAccounting.IsClosed(x) && x.Shares > 0m).ToList();
            open = open.Where(p =>
            {
                var od = p.OpenDate is { } o ? DateOnly.FromDateTime(o) : (DateOnly?)null;
                return (q.From is null || od >= q.From) && (q.To is null || od <= q.To);
            }).ToList();
            var quotes = await LoadQuotesAsync(open.Where(p => !p.IsManual).Select(p => p.Symbol), ct);
            rows.AddRange(open.Select(p => ToOpenRow(p, quotes, asOf)));
        }

        var options = BuildOptions(rows);
        var filtered = rows.Where(r => Matches(r, q)).ToList();
        return new PerformanceDto(
            q.View, asOf.ToString("yyyy-MM-dd"), current, limitation, AttributionPolicyText,
            BuildTotals(filtered), BuildSources(filtered), filtered.OrderByDescending(r => r.CloseDate ?? r.OpenDate).ThenByDescending(r => r.TransactionId).ToList(), options);
    }

    private async Task<List<PortfolioItem>> LoadScopeAsync(CancellationToken ct)
    {
        var query = db.PortfolioItems.AsNoTracking().AsQueryable();
        var principal = httpCtx.HttpContext?.User;
        if (principal?.IsInRole("Admin") != true)
        {
            var uid = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            query = query.Where(p => p.UserId == uid || p.UserId == null);
        }
        return await query.ToListAsync(ct);
    }

    private async Task<Dictionary<string, decimal>> LoadQuotesAsync(IEnumerable<string> symbols, CancellationToken ct)
    {
        var list = symbols.Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (list.Count == 0) return result;
        var quotes = await marketData.GetBatchQuotesAsync(list, ct);
        foreach (var (symbol, quote) in quotes)
            if (TradingCurrency.IsListingQuote(symbol, quote)) result[symbol] = quote.CurrentPrice;
        return result;
    }

    private static string Source(string? value) => string.IsNullOrWhiteSpace(value) ? Unspecified : value.Trim();
    private static string Role(string? value) => string.IsNullOrWhiteSpace(value) ? Unspecified : value.Trim();
    private static string Account(string? value) => string.IsNullOrWhiteSpace(value) ? Unspecified : value.Trim();
    private static string Date(DateTime? d) => d is { } v ? v.ToString("yyyy-MM-dd") : string.Empty;

    private static PerformanceRowDto ToClosedRow(PortfolioItem p, DateOnly reference)
    {
        var gl = TransactionAccounting.RealizedGainLoss(p)!.Value;
        return new PerformanceRowDto(
            p.Id, p.Symbol, p.CompanyName, Account(p.AccountType), Role(p.HoldingRole), "Closed",
            TradingCurrency.Resolve(p.Symbol, null).Code, Source(p.DecisionSource), Source(p.DecisionSourceClosed), Source(p.DecisionSourceClosed),
            p.OpenDate is null ? null : Date(p.OpenDate), p.CloseDate is null ? null : Date(p.CloseDate),
            TransactionAccounting.AgeDays(p, reference), TransactionAccounting.SinceCloseDays(p, reference),
            p.Shares, p.AverageCostBasis, p.ClosingPrice, gl, TransactionAccounting.GainPct(gl, p), "Realized");
    }

    private static PerformanceRowDto ToOpenRow(PortfolioItem p, Dictionary<string, decimal> quotes, DateOnly reference)
    {
        decimal? price = p.IsManual ? null : quotes.TryGetValue(p.Symbol, out var q) ? q : null;
        var priced = p.IsManual || price is not null;
        decimal? gl = priced ? TransactionAccounting.UnrealizedGainLoss(p, price) : null;
        return new PerformanceRowDto(
            p.Id, p.Symbol, p.CompanyName, Account(p.AccountType), Role(p.HoldingRole), "Open",
            TradingCurrency.Resolve(p.Symbol, null).Code, Source(p.DecisionSource), null, Source(p.DecisionSource),
            p.OpenDate is null ? null : Date(p.OpenDate), null,
            TransactionAccounting.AgeDays(p, reference), null,
            p.Shares, p.AverageCostBasis, price, gl, gl is { } g ? TransactionAccounting.GainPct(g, p) : null,
            p.IsManual ? "Manual" : price is null ? "PriceUnavailable" : "Live");
    }

    private static bool Matches(PerformanceRowDto r, PerformanceQuery q)
    {
        static bool Eq(string a, string? b) => string.IsNullOrWhiteSpace(b) || b == "All" || string.Equals(a, b.Trim(), StringComparison.OrdinalIgnoreCase);
        var roleOk = q.Role switch
        {
            "Swing" => string.Equals(r.Role, "Swing", StringComparison.OrdinalIgnoreCase),
            "Non-Swing" => r.Role != Unspecified && !string.Equals(r.Role, "Swing", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
        return roleOk && Eq(r.AttributionSource, q.Source) && Eq(r.Ticker, q.Ticker) && Eq(r.Account, q.Account) && Eq(r.Currency, q.Currency);
    }

    private static PerformanceOptionsDto BuildOptions(IReadOnlyList<PerformanceRowDto> rows)
    {
        static List<string> Distinct(IEnumerable<string> v) => v.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        return new PerformanceOptionsDto(
            Distinct(rows.Select(r => r.Ticker)), Distinct(rows.Select(r => r.Account)),
            Distinct(rows.Select(r => r.AttributionSource)), Distinct(rows.Select(r => r.Currency)));
    }

    private static decimal Round(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);
    private static decimal? Pct(int part, int whole) => whole == 0 ? null : decimal.Round(part * 100m / whole, 1);

    private static IReadOnlyList<PerformanceCurrencyTotalsDto> BuildTotals(IReadOnlyList<PerformanceRowDto> rows) =>
        rows.GroupBy(r => r.Currency).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var closed = g.Where(r => r.Status == "Closed").ToList();
            var open = g.Where(r => r.Status == "Open").ToList();
            var priced = open.Where(r => r.ProfitLoss != null).ToList();
            var wins = closed.Count(r => r.ProfitLoss > 0m);
            var profitable = priced.Count(r => r.ProfitLoss > 0m);
            var realized = Round(closed.Sum(r => r.ProfitLoss ?? 0m));
            var unrealized = Round(priced.Sum(r => r.ProfitLoss ?? 0m));
            return new PerformanceCurrencyTotalsDto(
                g.Key, closed.Count, wins, Pct(wins, closed.Count), realized,
                open.Count, profitable, Pct(profitable, priced.Count), open.Count - priced.Count, unrealized, realized + unrealized);
        }).ToList();

    private static IReadOnlyList<PerformanceSourceRowDto> BuildSources(IReadOnlyList<PerformanceRowDto> rows) =>
        rows.GroupBy(r => (Source: r.AttributionSource.ToUpperInvariant(), r.Currency))
            .Select(sc =>
            {
                var all = sc.ToList();
                var closed = all.Where(r => r.Status == "Closed").ToList();
                var open = all.Where(r => r.Status == "Open" && r.ProfitLoss != null).ToList();
                var wins = closed.Count(r => r.ProfitLoss > 0m);
                var ages = closed.Where(r => r.AgeDays != null).Select(r => (decimal)r.AgeDays!.Value).ToList();
                return new PerformanceSourceRowDto(
                    all[0].AttributionSource, sc.Key.Currency, closed.Count, wins, Pct(wins, closed.Count),
                    closed.Count == 0 ? null : decimal.Round(closed.Average(r => r.ProfitLossPct ?? 0m), 2),
                    ages.Count == 0 ? null : decimal.Round(ages.Average(), 0),
                    Round(closed.Sum(r => r.ProfitLoss ?? 0m)), all.Count(r => r.Status == "Open"), Round(open.Sum(r => r.ProfitLoss ?? 0m)));
            })
            .OrderBy(s => s.Source, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Currency, StringComparer.Ordinal)
            .ToList();
}
