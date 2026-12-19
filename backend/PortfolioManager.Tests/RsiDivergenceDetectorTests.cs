using FluentAssertions;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

/// <summary>Backlog #6 (PM-006): RSI-DIV-1 detector — deterministic synthetic daily closes only.</summary>
public class RsiDivergenceDetectorTests
{
    private static readonly DateOnly Start = new(2026, 1, 5);

    // Warm-up saw-tooth, steep fall to low 1, bounce, slow fall to a lower low 2, bounce.
    private static List<decimal> BullishCloses(decimal secondLow = 79m)
    {
        var c = new List<decimal>();
        for (var i = 0; i < 30; i++) c.Add(100m + (i % 2 == 0 ? 1m : -1m) * 0.5m);
        Ramp(c, 100m, 80m, 10);
        Ramp(c, 80m, 90m, 8);
        Ramp(c, 90m, secondLow, 22);
        Ramp(c, secondLow, 92m, 10);
        return c;
    }

    private static void Ramp(List<decimal> c, decimal from, decimal to, int steps)
    {
        for (var i = 1; i <= steps; i++) c.Add(Math.Round(from + (to - from) * i / steps, 4));
    }

    private static List<DivergenceBar> Bars(IEnumerable<decimal> closes, int? take = null)
    {
        var list = new List<DivergenceBar>();
        var d = Start;
        foreach (var close in closes)
        {
            while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
            list.Add(new(d, close));
            d = d.AddDays(1);
        }
        return take is null ? list : list.Take(take.Value).ToList();
    }

    private static List<decimal> Mirror(IEnumerable<decimal> c) => c.Select(x => 200m - x).ToList();

    private static RsiDivergenceSignal Single(RsiDivergenceResult r)
    {
        r.Available.Should().BeTrue(r.Reason);
        return r.Signals.Should().ContainSingle().Subject;
    }

    [Fact]
    public void Bullish_divergence_is_confirmed_three_sessions_after_the_second_pivot()
    {
        var bars = Bars(BullishCloses());
        var s = Single(RsiDivergenceDetector.Detect(bars));

        s.Direction.Should().Be(RsiDivergenceDirection.Bullish);
        s.Pivot2Close.Should().BeLessThan(s.Pivot1Close);
        s.Pivot2Rsi.Should().BeGreaterThan(s.Pivot1Rsi);
        s.PolicyVersion.Should().Be("RSI-DIV-1");
        var pivotIdx = bars.FindIndex(b => b.Date == s.Pivot2Date);
        s.ConfirmationDate.Should().Be(bars[pivotIdx + 3].Date);
        s.ConfirmationDelaySessions.Should().Be(3);
        s.Id.Should().Be($"RSI-DIV-1|Bullish|{s.Pivot1Date:yyyy-MM-dd}|{s.Pivot2Date:yyyy-MM-dd}");
    }

    [Fact]
    public void Bearish_divergence_is_the_mirror_image()
    {
        // Mirroring about 200 shrinks the relative price gap below 1%, so the magnitude threshold is relaxed for this fixture only.
        var s = Single(RsiDivergenceDetector.Detect(Bars(Mirror(BullishCloses())), new RsiDivergenceOptions { MinPriceDiffPct = 0.005m }));
        s.Direction.Should().Be(RsiDivergenceDirection.Bearish);
        s.Pivot2Close.Should().BeGreaterThan(s.Pivot1Close);
        s.Pivot2Rsi.Should().BeLessThan(s.Pivot1Rsi);
    }

    [Fact]
    public void No_look_ahead_a_pivot_is_not_confirmed_before_its_confirmation_session()
    {
        var full = Bars(BullishCloses());
        var s = Single(RsiDivergenceDetector.Detect(full));
        var pivotIdx = full.FindIndex(b => b.Date == s.Pivot2Date);

        for (var k = pivotIdx - 5; k < pivotIdx + 3; k++)
        {
            var prefix = RsiDivergenceDetector.Detect(full.Take(k + 1).ToList());
            prefix.Signals.Should().NotContain(x => x.ConfirmationDate != null, $"as of index {k} the pivot is not yet knowable");
        }
        var atConfirmation = RsiDivergenceDetector.Detect(full.Take(pivotIdx + 4).ToList());
        atConfirmation.Signals.Should().ContainSingle(x => x.State == RsiDivergenceState.Confirmed && x.ConfirmationDate == s.ConfirmationDate);
    }

    [Fact]
    public void Replaying_any_prefix_gives_exactly_the_signals_confirmed_by_that_date()
    {
        var full = Bars(BullishCloses());
        var all = RsiDivergenceDetector.Detect(full);
        for (var k = 40; k < full.Count; k++)
        {
            var asOf = full[k].Date;
            var prefix = RsiDivergenceDetector.Detect(full.Take(k + 1).ToList());
            prefix.Signals.Where(x => x.ConfirmationDate != null).Select(x => x.Id).Should()
                .BeEquivalentTo(all.Signals.Where(x => x.ConfirmationDate <= asOf).Select(x => x.Id));
        }
    }

    [Fact]
    public void Second_pivot_with_fewer_than_three_confirming_bars_is_pending_and_has_no_confirmation_date()
    {
        var full = Bars(BullishCloses());
        var s = Single(RsiDivergenceDetector.Detect(full));
        var pivotIdx = full.FindIndex(b => b.Date == s.Pivot2Date);

        var pending = RsiDivergenceDetector.Detect(full.Take(pivotIdx + 3).ToList()).Signals.Should().ContainSingle().Subject;
        pending.State.Should().Be(RsiDivergenceState.Pending);
        pending.ConfirmationDate.Should().BeNull();
        pending.ConfirmationDelaySessions.Should().BeNull();
    }

    [Fact]
    public void Repeated_runs_are_idempotent_with_stable_unique_ids()
    {
        var bars = Bars(BullishCloses());
        var a = RsiDivergenceDetector.Detect(bars).Signals.Select(x => x.Id).ToList();
        var b = RsiDivergenceDetector.Detect(bars).Signals.Select(x => x.Id).ToList();
        a.Should().Equal(b);
        a.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Close_below_the_second_pivot_invalidates_the_signal()
    {
        var closes = BullishCloses();
        closes.AddRange([78m, 78.5m]);
        var original = Single(RsiDivergenceDetector.Detect(Bars(BullishCloses())));
        var s = RsiDivergenceDetector.Detect(Bars(closes)).Signals.Single(x => x.Id == original.Id);
        s.State.Should().Be(RsiDivergenceState.Invalidated);
        s.EndDate.Should().NotBeNull();
    }

    [Fact]
    public void Signal_expires_twenty_completed_sessions_after_confirmation_not_after_the_pivot()
    {
        var closes = BullishCloses();
        var baseBars = Bars(closes);
        var s = Single(RsiDivergenceDetector.Detect(baseBars));
        var confIdx = baseBars.FindIndex(b => b.Date == s.ConfirmationDate);

        // Keep every later close above the pivot and length so that exactly 19 / 20 sessions follow confirmation.
        var padded = closes.Take(confIdx + 1).Concat(Enumerable.Range(0, 20).Select(i => 92m + i * 0.01m)).ToList();
        RsiDivergenceDetector.Detect(Bars(padded.Take(confIdx + 20))).Signals.Single().State.Should().Be(RsiDivergenceState.Confirmed);
        RsiDivergenceDetector.Detect(Bars(padded.Take(confIdx + 21))).Signals.Single().State.Should().Be(RsiDivergenceState.Expired);
    }

    [Fact]
    public void Flat_equal_closes_and_trends_without_pivots_produce_no_signal()
    {
        var flat = Enumerable.Repeat(50m, 120).ToList();
        RsiDivergenceDetector.Detect(Bars(flat)).Signals.Should().BeEmpty();

        var trend = Enumerable.Range(0, 120).Select(i => 50m + i).ToList();
        RsiDivergenceDetector.Detect(Bars(trend)).Signals.Should().BeEmpty();
    }

    [Fact]
    public void Equal_lows_are_not_a_lower_low()
    {
        RsiDivergenceDetector.Detect(Bars(BullishCloses(secondLow: 80m))).Signals.Should().BeEmpty();
    }

    [Fact]
    public void Price_difference_below_one_percent_is_rejected()
    {
        RsiDivergenceDetector.Detect(Bars(BullishCloses(secondLow: 79.5m))).Signals.Should().BeEmpty();
    }

    [Fact]
    public void Individual_thresholds_and_the_zone_filter_can_each_reject_the_pair()
    {
        var bars = Bars(BullishCloses());
        RsiDivergenceDetector.Detect(bars, new RsiDivergenceOptions { MinRsiDiff = 99m }).Signals.Should().BeEmpty();
        RsiDivergenceDetector.Detect(bars, new RsiDivergenceOptions { MinSeparation = 50, MaxSeparation = 60 }).Signals.Should().BeEmpty();
        RsiDivergenceDetector.Detect(bars, new RsiDivergenceOptions { RequireZone = true, BullishZoneMax = 1m }).Signals.Should().BeEmpty();
        RsiDivergenceDetector.Detect(bars, new RsiDivergenceOptions { PivotWidth = 40 }).Signals.Should().BeEmpty();
    }

    [Fact]
    public void Insufficient_or_invalid_history_is_unavailable_not_guessed()
    {
        RsiDivergenceDetector.Detect(Bars(BullishCloses()).Take(15).ToList()).Should().BeEquivalentTo(
            RsiDivergenceResult.Unavailable("InsufficientHistory"));

        var withZero = Bars(BullishCloses());
        withZero[40] = withZero[40] with { Close = 0m };
        RsiDivergenceDetector.Detect(withZero).Reason.Should().Be("InvalidBars");

        var outOfOrder = Bars(BullishCloses());
        outOfOrder[41] = outOfOrder[41] with { Date = outOfOrder[39].Date };
        RsiDivergenceDetector.Detect(outOfOrder).Reason.Should().Be("InvalidBars");
    }

    [Fact]
    public void Legacy_detector_keeps_its_original_contract()
    {
        var closes = Enumerable.Repeat(50m, 120).ToList();
        var rsi = RsiScannerService.CalculateRsiSeries(closes, 14);
        RsiScannerService.DetectRsiDivergence(closes, rsi, closes, closes).Should().Be("None");
    }
}
