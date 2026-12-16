namespace PortfolioManager.Api.Services;

/// <summary>A completed daily session: its date and close.</summary>
public readonly record struct DivergenceBar(DateOnly Date, decimal Close);

/// <summary>
/// RSI-DIV-1 parameters. All values are EXPERIMENTAL (approved for read-only validation only), not proven trading thresholds.
/// </summary>
public sealed record RsiDivergenceOptions
{
    public int RsiPeriod { get; init; } = 14;
    /// <summary>Bars required on EACH side of a pivot. Confirmation therefore lags the pivot by exactly this many completed sessions.</summary>
    public int PivotWidth { get; init; } = 3;
    public int MinSeparation { get; init; } = 5;
    public int MaxSeparation { get; init; } = 60;
    /// <summary>Minimum relative close difference between the two pivots (0.01 = 1%).</summary>
    public decimal MinPriceDiffPct { get; init; } = 0.01m;
    public decimal MinRsiDiff { get; init; } = 3m;
    /// <summary>When true, bullish needs the second pivot's RSI below <see cref="BullishZoneMax"/>, bearish above <see cref="BearishZoneMin"/>.</summary>
    public bool RequireZone { get; init; }
    public decimal BullishZoneMax { get; init; } = 40m;
    public decimal BearishZoneMin { get; init; } = 60m;
    /// <summary>Completed sessions after confirmation at which an un-invalidated signal expires.</summary>
    public int ExpirySessions { get; init; } = 20;
    /// <summary>Diagnostic only: pair each pivot with every earlier same-type pivot in range instead of only the previous one.</summary>
    public bool PairAllInWindow { get; init; }
}

public enum RsiDivergenceDirection { Bullish, Bearish }

/// <summary>Pending: second pivot not yet confirmed (provisional, never publishable). Unavailable is reported on the result, not per signal.</summary>
public enum RsiDivergenceState { Pending, Confirmed, Invalidated, Expired }

public sealed record RsiDivergenceSignal(
    string Id,
    RsiDivergenceDirection Direction,
    RsiDivergenceState State,
    DateOnly Pivot1Date, decimal Pivot1Close, decimal Pivot1Rsi,
    DateOnly Pivot2Date, decimal Pivot2Close, decimal Pivot2Rsi,
    DateOnly? ConfirmationDate,
    int Separation,
    decimal PriceDiffPct,
    decimal RsiDiff,
    bool InZone,
    DateOnly? EndDate,
    string PolicyVersion)
{
    /// <summary>Completed sessions between the second pivot and the session it first became knowable.</summary>
    public int? ConfirmationDelaySessions { get; init; }
}

public sealed record RsiDivergenceResult(bool Available, string? Reason, IReadOnlyList<RsiDivergenceSignal> Signals)
{
    public static RsiDivergenceResult Unavailable(string reason) => new(false, reason, []);
}

/// <summary>
/// RSI(14) divergence on COMPLETED daily closes (policy RSI-DIV-1). Reuses <see cref="RsiScannerService"/>'s Wilder RSI series.
///
/// Pivot: bar i is a pivot low (high) when its close is strictly below (above) the closes of the <c>PivotWidth</c> bars on EACH side.
/// Equal closes therefore never form a pivot. A pivot at i can only be known at session i + PivotWidth (the confirmation date);
/// it is never reported earlier, so a replay on any prefix of the history yields exactly the signals confirmed by that date (no look-ahead).
/// The pivot's RSI is the extreme of RSI over i-1..i+1 (price/RSI correspondence tolerance of one bar).
/// Pairing: the second pivot is paired with the immediately preceding confirmed pivot of the same type, 5-60 bars earlier.
/// Bullish: lower close and higher RSI. Bearish: higher close and lower RSI. Both must meet the minimum magnitudes.
/// Lifecycle (as of the last supplied bar): Pending, Confirmed, Invalidated (a later close beyond the second pivot), Expired
/// (ExpirySessions completed sessions after confirmation). Identity: PolicyVersion|direction|pivot1|pivot2 (stable across runs).
/// </summary>
public static class RsiDivergenceDetector
{
    public const string PolicyVersion = "RSI-DIV-1";

    public static RsiDivergenceResult Detect(IReadOnlyList<DivergenceBar> bars, RsiDivergenceOptions? options = null)
    {
        var o = options ?? new RsiDivergenceOptions();
        if (o.PivotWidth < 1 || o.RsiPeriod < 2) return RsiDivergenceResult.Unavailable("InvalidOptions");
        if (bars.Count < o.RsiPeriod + 2 * o.PivotWidth + o.MinSeparation + 2) return RsiDivergenceResult.Unavailable("InsufficientHistory");
        for (var i = 0; i < bars.Count; i++)
        {
            if (bars[i].Close <= 0m) return RsiDivergenceResult.Unavailable("InvalidBars");
            if (i > 0 && bars[i].Date <= bars[i - 1].Date) return RsiDivergenceResult.Unavailable("InvalidBars");
        }

        var n = bars.Count;
        var closes = bars.Select(b => b.Close).ToList();
        var rsiSeries = RsiScannerService.CalculateRsiSeries(closes, o.RsiPeriod);
        var offset = n - rsiSeries.Count;
        if (rsiSeries.Count == 0) return RsiDivergenceResult.Unavailable("InsufficientHistory");
        decimal Rsi(int i) => rsiSeries[i - offset];

        var w = o.PivotWidth;
        var first = Math.Max(w, offset + 1);
        var signals = new List<RsiDivergenceSignal>();

        foreach (var low in new[] { true, false })
        {
            var confirmed = new List<int>();
            for (var i = first; i + w <= n - 1; i++)
                if (IsPivot(closes, i, w, low, n - 1)) confirmed.Add(i);

            for (var b = 0; b < confirmed.Count; b++)
            {
                foreach (var a in Priors(confirmed, b, o.PairAllInWindow))
                    TryAdd(signals, bars, closes, Rsi, a, confirmed[b], low, o, w, n, pending: false);
            }

            // Pending: a candidate second pivot with at least one but fewer than w confirming bars.
            for (var i = Math.Max(first, n - w); i <= n - 2; i++)
            {
                if (!IsPivot(closes, i, w, low, n - 1)) continue;
                var prior = confirmed.Where(p => p < i).ToList();
                if (prior.Count == 0) continue;
                foreach (var a in o.PairAllInWindow ? prior : [prior[^1]])
                    TryAdd(signals, bars, closes, Rsi, a, i, low, o, w, n, pending: true);
            }
        }

        return new RsiDivergenceResult(true, null, signals.OrderBy(s => s.Pivot2Date).ThenBy(s => s.Direction).ToList());
    }

    private static IEnumerable<int> Priors(List<int> confirmed, int b, bool all)
    {
        if (b == 0) yield break;
        if (!all) { yield return confirmed[b - 1]; yield break; }
        for (var k = b - 1; k >= 0; k--) yield return confirmed[k];
    }

    /// <summary>Right-hand bars are checked only up to <paramref name="lastIndex"/>, so a pending candidate never reads beyond the data.</summary>
    private static bool IsPivot(List<decimal> c, int i, int w, bool low, int lastIndex)
    {
        for (var k = 1; k <= w; k++)
        {
            if (i - k < 0) return false;
            if (low ? !(c[i] < c[i - k]) : !(c[i] > c[i - k])) return false;
            if (i + k <= lastIndex && (low ? !(c[i] < c[i + k]) : !(c[i] > c[i + k]))) return false;
        }
        return true;
    }

    private static void TryAdd(List<RsiDivergenceSignal> sink, IReadOnlyList<DivergenceBar> bars, List<decimal> closes,
        Func<int, decimal> rsi, int a, int b, bool low, RsiDivergenceOptions o, int w, int n, bool pending)
    {
        var sep = b - a;
        if (sep < o.MinSeparation || sep > o.MaxSeparation) return;
        var ra = Extreme(rsi, a, low, n);
        var rb = Extreme(rsi, b, low, n);
        var pa = closes[a];
        var pb = closes[b];
        var priceDiff = Math.Abs(pb - pa) / pa;
        var rsiDiff = Math.Abs(rb - ra);

        var directional = low ? pb < pa && rb > ra : pb > pa && rb < ra;
        if (!directional || priceDiff < o.MinPriceDiffPct || rsiDiff < o.MinRsiDiff) return;
        var inZone = low ? rb < o.BullishZoneMax : rb > o.BearishZoneMin;
        if (o.RequireZone && !inZone) return;

        var direction = low ? RsiDivergenceDirection.Bullish : RsiDivergenceDirection.Bearish;
        RsiDivergenceState state;
        DateOnly? confirmationDate = null;
        DateOnly? endDate = null;
        if (pending)
        {
            state = RsiDivergenceState.Pending;
        }
        else
        {
            var conf = b + w;
            confirmationDate = bars[conf].Date;
            state = RsiDivergenceState.Confirmed;
            for (var j = conf + 1; j < n; j++)
            {
                if (j - conf > o.ExpirySessions) break;
                if (low ? closes[j] < pb : closes[j] > pb)
                {
                    state = RsiDivergenceState.Invalidated;
                    endDate = bars[j].Date;
                    break;
                }
            }
            if (state == RsiDivergenceState.Confirmed && n - 1 - conf >= o.ExpirySessions)
            {
                state = RsiDivergenceState.Expired;
                endDate = bars[conf + o.ExpirySessions].Date;
            }
        }

        var id = $"{PolicyVersion}|{direction}|{bars[a].Date:yyyy-MM-dd}|{bars[b].Date:yyyy-MM-dd}";
        sink.Add(new RsiDivergenceSignal(id, direction, state, bars[a].Date, pa, ra, bars[b].Date, pb, rb,
            confirmationDate, sep, priceDiff, rsiDiff, inZone, endDate, PolicyVersion)
        {
            ConfirmationDelaySessions = pending ? null : w,
        });
    }

    private static decimal Extreme(Func<int, decimal> rsi, int i, bool low, int n)
    {
        var lo = i - 1;
        var hi = Math.Min(i + 1, n - 1);
        var v = rsi(lo);
        for (var k = lo + 1; k <= hi; k++) v = low ? Math.Min(v, rsi(k)) : Math.Max(v, rsi(k));
        return v;
    }
}
