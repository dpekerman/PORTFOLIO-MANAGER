using FluentAssertions;
using PortfolioManager.Api.Services;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

namespace PortfolioManager.Tests;

/// <summary>Backlog #6 (PM-006): read-only shadow producer - in-memory proposals only, deterministic synthetic data.</summary>
public class RsiDivergenceShadowTests
{
    private static readonly DateOnly Start = new(2026, 1, 5);

    private static List<decimal> BullishCloses()
    {
        var c = new List<decimal>();
        for (var i = 0; i < 30; i++) c.Add(100m + (i % 2 == 0 ? 0.5m : -0.5m));
        Ramp(c, 100m, 80m, 10);
        Ramp(c, 80m, 90m, 8);
        Ramp(c, 90m, 79m, 22);
        Ramp(c, 79m, 92m, 10);
        return c;
    }

    private static void Ramp(List<decimal> c, decimal from, decimal to, int steps)
    {
        for (var i = 1; i <= steps; i++) c.Add(Math.Round(from + (to - from) * i / steps, 4));
    }

    private static List<DivergenceBar> Bars(IEnumerable<decimal> closes)
    {
        var list = new List<DivergenceBar>();
        var d = Start;
        foreach (var close in closes)
        {
            while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(1);
            list.Add(new(d, close));
            d = d.AddDays(1);
        }
        return list;
    }

    private static ShadowListing Listing(List<DivergenceBar> bars, string symbol = "TEST.TO", string? analysis = null, bool cdr = false) =>
        new(symbol, analysis ?? symbol, "CAD", cdr, bars);

    private static List<DivergenceBar> Walk(int seed, int n)
    {
        var rnd = new Random(seed);
        var closes = new List<decimal>();
        var p = 100m;
        for (var i = 0; i < n; i++)
        {
            p = Math.Max(5m, Math.Round(p * (1m + (decimal)(rnd.NextDouble() - 0.5) * 0.06m), 4));
            closes.Add(p);
        }
        return Bars(closes);
    }

    private static (RsiDivergenceShadowLedger Ledger, int Created, int Duplicates) Replay(ShadowListing l, int from, RsiDivergenceShadowLedger? ledger = null)
    {
        ledger ??= new RsiDivergenceShadowLedger(l.Bars[from].Date);
        int created = 0, dup = 0;
        for (var k = from; k < l.Bars.Count; k++)
        {
            var r = ledger.Apply(Evaluate(l, l.Bars[k].Date));
            created += r.Created;
            dup += r.Duplicates;
        }
        return (ledger, created, dup);
    }

    [Fact]
    public void Confirmed_divergence_becomes_a_proposed_technical_event_with_separate_bullish_identity()
    {
        var bars = Bars(BullishCloses());
        var signal = RsiDivergenceDetector.Detect(bars).Signals.Single();
        var asOf = signal.ConfirmationDate!.Value;

        var eval = Evaluate(Listing(bars), asOf);
        var e = eval.Events.Should().ContainSingle().Subject;

        e.SignalType.Should().Be(BullishKey);
        e.Origin.Should().Be("SHADOW");
        e.Source.Should().Be("TechnicalAnalysis");
        e.RuleVersion.Should().Be("RSI-DIV-1");
        e.ConfirmedSessionDate.Should().Be(asOf);
        e.SignalDate.Should().Be(asOf);
        e.Status.Should().Be("Active");
        e.EpisodeKey.Should().Be($"RSI-DIV-1|TEST.TO|Bullish|{signal.Pivot1Date:yyyyMMdd}|{signal.Pivot2Date:yyyyMMdd}");
        e.EpisodeKey.Length.Should().BeLessThan(120);
        e.ContextJson.Should().Contain("pivot1").And.Contain("pivot2");
    }

    [Fact]
    public void Before_confirmation_nothing_is_proposed()
    {
        var bars = Bars(BullishCloses());
        var signal = RsiDivergenceDetector.Detect(bars).Signals.Single();
        var beforeIdx = bars.FindIndex(b => b.Date == signal.ConfirmationDate) - 1;
        Evaluate(Listing(bars), bars[beforeIdx].Date).Events.Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_eod_evaluations_do_not_create_a_second_record()
    {
        var bars = Bars(BullishCloses());
        var asOf = RsiDivergenceDetector.Detect(bars).Signals.Single().ConfirmationDate!.Value;
        var ledger = new RsiDivergenceShadowLedger(bars[0].Date);
        var eval = Evaluate(Listing(bars), asOf);

        ledger.Apply(eval).Created.Should().Be(1);
        ledger.Apply(eval).Created.Should().Be(0);
        ledger.Apply(eval).Duplicates.Should().Be(1);
        ledger.Events.Should().HaveCount(1);
    }

    [Fact]
    public void Full_daily_replay_twice_is_idempotent()
    {
        var l = Listing(Bars(BullishCloses()));
        var (ledger, created, _) = Replay(l, 40);
        created.Should().Be(1);
        var second = Replay(l, 40, ledger);
        second.Created.Should().Be(0);
        ledger.Events.Should().HaveCount(1);
        ledger.OpenIdentityViolations().Should().Be(0);
    }

    [Fact]
    public void Lifecycle_ends_the_episode_without_rewriting_evidence_and_never_reopens()
    {
        var closes = BullishCloses();
        var bars = Bars(closes);
        var l = Listing(bars);
        var (ledger, _, _) = Replay(l, 40);
        var active = ledger.Events.Single();

        var extended = Bars(closes.Concat([78m, 78.5m, 95m, 96m]));
        var l2 = Listing(extended);
        var last = extended[^1].Date;
        ledger.Apply(Evaluate(l2, last)).LifecycleUpdated.Should().Be(1);

        var ended = ledger.Events.Single(x => x.EpisodeKey == active.EpisodeKey);
        ended.Status.Should().Be("Invalidated");
        ended.EpisodeEndedDate.Should().NotBeNull();
        ended.ContextJson.Should().Be(active.ContextJson);
        ended.SignalPrice.Should().Be(active.SignalPrice);
        ended.ConfirmedSessionDate.Should().Be(active.ConfirmedSessionDate);

        // A later evaluation that no longer shows the end must not reopen it.
        ledger.Apply(Evaluate(l, bars[^1].Date)).LifecycleUpdated.Should().Be(0);
        ledger.Events.Single(x => x.EpisodeKey == active.EpisodeKey).Status.Should().Be("Invalidated");
    }

    [Fact]
    public void Signals_confirmed_before_the_shadow_baseline_are_not_fabricated()
    {
        var bars = Bars(BullishCloses());
        var confirmed = RsiDivergenceDetector.Detect(bars).Signals.Single().ConfirmationDate!.Value;
        var ledger = new RsiDivergenceShadowLedger(confirmed.AddDays(1));
        var r = ledger.Apply(Evaluate(Listing(bars), confirmed));
        r.Created.Should().Be(0);
        ledger.Events.Should().BeEmpty();
    }

    [Fact]
    public void Late_retry_for_an_older_session_is_ignored()
    {
        var bars = Bars(BullishCloses());
        var l = Listing(bars);
        var ledger = new RsiDivergenceShadowLedger(bars[0].Date);
        ledger.Apply(Evaluate(l, bars[^1].Date));
        var older = Evaluate(l, RsiDivergenceDetector.Detect(bars).Signals.Single().ConfirmationDate!.Value);
        ledger.Apply(older).Created.Should().Be(0);
    }

    [Fact]
    public void Cdr_or_mapped_listings_are_unavailable_and_never_use_the_underlying()
    {
        var bars = Bars(BullishCloses());
        var asOf = bars[^1].Date;
        Evaluate(Listing(bars, cdr: true), asOf).Should().BeEquivalentTo(new ShadowEvaluation("TEST.TO", asOf, false, "UnderlyingMappingNotApproved", []));
        Evaluate(Listing(bars, symbol: "NVDA.TO", analysis: "NVDA"), asOf).Reason.Should().Be("UnderlyingMappingNotApproved");
    }

    [Fact]
    public void Missing_session_or_short_history_is_unavailable()
    {
        var bars = Bars(BullishCloses());
        Evaluate(Listing(bars), bars[^1].Date.AddDays(7)).Reason.Should().Be("NoCompletedSessionForDate");
        Evaluate(Listing(bars.Take(10).ToList()), bars[9].Date).Reason.Should().Be("InsufficientHistory");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    public void Random_walk_replays_never_break_open_identity_or_idempotency(int seed)
    {
        var l = Listing(Walk(seed, 420));
        var (ledger, _, _) = Replay(l, 60);
        ledger.OpenIdentityViolations().Should().Be(0);
        ledger.Events.Select(e => e.EpisodeKey).Should().OnlyHaveUniqueItems();
        var count = ledger.Events.Count;
        Replay(l, 60, ledger).Created.Should().Be(0);
        ledger.Events.Should().HaveCount(count);
        ledger.Events.Should().OnlyContain(e => e.ConfirmedSessionDate >= l.Bars[60].Date);
    }
}
