using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>PM-006 post-closure fix: RSI-DIV-1 publishes once the session has settled, from a current evaluation, with a verified baseline.</summary>
public sealed class RsiDivergencePostSettleTests : IAsyncLifetime
{
    private static readonly DateOnly Target = new(2026, 12, 16); // Wednesday
    private static DateTime Et(int y, int m, int d, int h, int min) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, d, h, min, 0, DateTimeKind.Unspecified), TradingCalendar.TorontoZone());
    private static DateTime EtOnTarget(int h, int min) => Et(2026, 12, 16, h, min);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _options = null!;
    private FinalActionEvaluation _template = null!;
    private List<decimal> _closes = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options;
        await using (var db = new AppDbContext(_options)) await db.Database.EnsureCreatedAsync();

        var closes = RsiRig.Closes();
        var full = RsiRig.BarsEndingOn(closes, Target);
        var confirm = full.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(full).Signals.First().ConfirmationDate);
        _closes = closes.Take(confirm + 1).ToList();
        _template = (await RsiRig.EvaluateAsync()).Evaluation;
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private AppDbContext Db() => new(_options);

    private static RsiDivergenceEventProducer Producer(AppDbContext db, bool enabled = true) =>
        new(db, new RsiDivergenceShadowOptions { PublishEnabled = enabled }, NullLogger<RsiDivergenceEventProducer>.Instance);

    /// <summary>An evaluation whose HELD.TO scan ends on <paramref name="session"/> (NVDA.TO on <paramref name="otherSession"/> when given).</summary>
    private FinalActionEvaluation Eval(DateOnly session, DateTime computedAtUtc, bool passComplete = true, DateOnly? otherSession = null)
    {
        var held = RsiRig.BarsEndingOn(_closes, session);
        var other = otherSession ?? session;
        var scans = new Dictionary<string, RsiScanResult>(StringComparer.OrdinalIgnoreCase)
        {
            ["HELD.TO"] = RsiRig.Scan("HELD.TO", session, held),
            ["NVDA.TO"] = RsiRig.Scan("NVDA.TO", other, RsiRig.BarsEndingOn(_closes, other), cdr: true),
        };
        return _template with
        {
            Scans = scans,
            Snapshot = _template.Snapshot with { ComputedAtUtc = computedAtUtc, Meta = new FinalActionEvaluationMeta(new HashSet<string>(), null, passComplete) },
        };
    }

    private sealed class FakeFinalActions(FinalActionEvaluation? cached, Func<FinalActionEvaluation>? fresh = null) : IFinalActionService
    {
        public int FreshCalls;
        public Task<FinalActionSnapshotDto> ComputeAsync(string userId, bool fresh = false, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> PublishPortfolioActionsAsync(string userId, FinalActionSnapshotDto snapshot, CancellationToken ct = default) => throw new NotSupportedException();
        public FinalActionEvaluation? TryGetCachedEvaluation(string userId) => cached;
        public Task<FinalActionEvaluation> EvaluatePreviewAsync(string userId, CancellationToken ct = default)
        {
            FreshCalls++;
            return Task.FromResult(fresh_ is { } f ? f() : throw new InvalidOperationException("no fresh evaluation configured"));
        }
        private readonly Func<FinalActionEvaluation>? fresh_ = fresh;
    }

    private RsiDivergencePostSettlePublisher Publisher(AppDbContext db, FakeFinalActions fa, bool enabled = true, Func<DateTime>? clock = null) =>
        new(db, fa, Producer(db, enabled), NullLogger<RsiDivergencePostSettlePublisher>.Instance, clock ?? (() => EtOnTarget(20, 0)));

    private static async Task<int> Events(AppDbContext db) => await db.SignalAuditEvents.CountAsync(e => SignalTypeCatalog.RsiBullishDivergenceKey == e.SignalType || SignalTypeCatalog.RsiBearishDivergenceKey == e.SignalType);
    private static Task<string?> Pref(AppDbContext db, string key) =>
        db.UserPreferences.Where(p => p.UserId == RsiRig.Owner && p.PreferenceKey == key).Select(p => p.PreferenceValue).FirstOrDefaultAsync();

    // ------------------------------------------------------------------ calendar

    [Theory]
    [InlineData(16, 31, true, 15)] // before today's session settles the target is still the previous session (catch-up)
    [InlineData(18, 4, false, 16)]
    [InlineData(18, 6, true, 16)]
    public void The_window_opens_only_after_close_plus_grace_plus_settle(int h, int m, bool open, int targetDay)
    {
        var w = RsiDivergencePostSettle.Window(EtOnTarget(h, m));
        (w.Open, w.TargetSession).Should().Be((open, new DateOnly(2026, 12, targetDay)));
    }

    [Fact]
    public void Weekends_holidays_early_closes_and_daylight_saving_follow_the_trading_calendar()
    {
        // Saturday: the Friday session is the target and the window is open.
        var sat = RsiDivergencePostSettle.Window(Et(2026, 12, 19, 12, 0));
        (sat.Open, sat.TargetSession).Should().Be((true, new DateOnly(2026, 12, 18)));

        // Christmas Day (closed on both exchanges): Christmas Eve is the target.
        var xmas = RsiDivergencePostSettle.Window(Et(2026, 12, 25, 12, 0));
        (xmas.Open, xmas.TargetSession).Should().Be((true, new DateOnly(2026, 12, 24)));

        // Christmas Eve closes at 13:00, so it settles at 15:05.
        RsiDivergencePostSettle.Window(Et(2026, 12, 24, 15, 4)).Open.Should().BeFalse();
        var early = RsiDivergencePostSettle.Window(Et(2026, 12, 24, 15, 6));
        (early.Open, early.TargetSession).Should().Be((true, new DateOnly(2026, 12, 24)));

        // DST starts Sunday 2027-03-14: 18:05 ET is 23:05 UTC on Friday and 22:05 UTC on Monday.
        RsiDivergencePostSettle.Window(new DateTime(2027, 3, 12, 23, 4, 0, DateTimeKind.Utc)).Open.Should().BeFalse();
        RsiDivergencePostSettle.Window(new DateTime(2027, 3, 12, 23, 5, 0, DateTimeKind.Utc)).Open.Should().BeTrue();
        RsiDivergencePostSettle.Window(new DateTime(2027, 3, 15, 22, 4, 0, DateTimeKind.Utc)).Open.Should().BeFalse();
        var mon = RsiDivergencePostSettle.Window(new DateTime(2027, 3, 15, 22, 5, 0, DateTimeKind.Utc));
        (mon.Open, mon.TargetSession).Should().Be((true, new DateOnly(2027, 3, 15)));

        // DST ends Sunday 2026-11-01: Monday 18:05 ET is 23:05 UTC again.
        RsiDivergencePostSettle.Window(new DateTime(2026, 11, 2, 23, 4, 0, DateTimeKind.Utc)).Open.Should().BeFalse();
        RsiDivergencePostSettle.Window(new DateTime(2026, 11, 2, 23, 5, 0, DateTimeKind.Utc)).Open.Should().BeTrue();
    }

    [Fact]
    public void Catch_up_is_due_after_a_restart_until_the_session_is_recorded_and_fresh_scans_are_bounded()
    {
        var sat = Et(2026, 12, 19, 12, 0);
        RsiDivergencePostSettle.IsDue(sat, null).Should().BeTrue("a restart after the window still catches the missed session up");
        RsiDivergencePostSettle.IsDue(sat, new DateOnly(2026, 12, 17)).Should().BeTrue();
        RsiDivergencePostSettle.IsDue(sat, new DateOnly(2026, 12, 18)).Should().BeFalse("the session is already published");
        RsiDivergencePostSettle.IsDue(EtOnTarget(16, 31), new DateOnly(2026, 12, 15)).Should().BeFalse("yesterday is recorded and today has not settled");
        RsiDivergencePostSettle.IsDue(EtOnTarget(16, 31), null).Should().BeTrue("a never-published previous session is recovered after the next day begins");
        RsiDivergencePostSettle.IsDue(Et(2026, 12, 17, 9, 0), new DateOnly(2026, 12, 15)).Should().BeTrue("the missed 12-16 session is recovered the next morning");

        var state = new RsiDivergencePostSettleState();
        var t = EtOnTarget(18, 6);
        state.CanScan(Target, t).Should().BeTrue();
        state.RecordScan(Target, t);
        state.CanScan(Target, t.AddMinutes(5)).Should().BeFalse("scans are spaced");
        state.CanScan(Target, t.AddMinutes(16)).Should().BeFalse("scans are spaced");
        state.CanScan(Target, t.AddMinutes(31)).Should().BeTrue();
        for (var i = 1; i < RsiDivergencePostSettleState.MaxFreshAttemptsPerSession; i++) state.RecordScan(Target, t.AddMinutes(31 * i));
        state.CanScan(Target, t.AddHours(12)).Should().BeFalse("attempts per session are capped");
        state.CanScan(Target.AddDays(1), t.AddDays(1)).Should().BeTrue();
    }

    // ------------------------------------------------------------------ EOD step before settle

    [Fact]
    public async Task At_1631_the_eod_step_publishes_nothing_and_creates_no_baseline()
    {
        await using var db = Db();
        var cached = Eval(Target, EtOnTarget(16, 31));
        var result = await EodAutomationOrchestratorService.RunDivergencePublishStepAsync(
            Producer(db), new FakeFinalActions(cached), RsiRig.Owner, true, NullLogger.Instance, default, EtOnTarget(16, 31));

        result.Ran.Should().BeFalse();
        result.SkippedReason.Should().Be("NoCurrentSessionData", "the 4:31 PM cache holds scans for a session that has not settled");
        (await Events(Db())).Should().Be(0);
        (await Db().UserPreferences.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task At_1804_the_post_settle_pass_is_still_closed()
    {
        await using var db = Db();
        var fa = new FakeFinalActions(null, () => Eval(Target, EtOnTarget(18, 4)));
        var o = await Publisher(db, fa).RunAsync(RsiRig.Owner, EtOnTarget(18, 4), true);

        o.Reason.Should().Be("BeforeSettleWindow");
        fa.FreshCalls.Should().Be(0);
        (await Db().UserPreferences.CountAsync()).Should().Be(0);
    }

    // ------------------------------------------------------------------ post-settle publication

    [Fact]
    public async Task At_1806_a_current_cached_evaluation_publishes_once_with_a_verified_baseline_and_never_twice()
    {
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(Eval(Target, now.AddSeconds(-30)));
        await using var db = Db();

        var first = await Publisher(db, fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: false);
        first.Status.Should().Be("Published");
        first.Publish!.Created.Should().Be(1);
        first.Publish.BaselineStatus.Should().Be("Created");
        first.UsedFreshEvaluation.Should().BeFalse("a current cache needs no provider request");
        fa.FreshCalls.Should().Be(0);
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().Be(Target.ToString("yyyy-MM-dd"));
        (await Pref(Db(), RsiDivergenceEventProducer.BaselineVerifiedPreferenceKey)).Should().Be(Target.ToString("yyyy-MM-dd"));
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().Be(Target.ToString("yyyy-MM-dd"));

        var again = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now.AddMinutes(1), false);
        again.Reason.Should().Be("AlreadyPublished");
        (await Events(Db())).Should().Be(1);

        // Even without the session marker, the episode key keeps the event unique.
        await using (var clear = Db())
        {
            clear.UserPreferences.RemoveRange(clear.UserPreferences.Where(p => p.PreferenceKey == RsiDivergencePostSettle.PublishedSessionPreferenceKey));
            await clear.SaveChangesAsync();
        }
        var rerun = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now.AddMinutes(2), false);
        rerun.Publish!.Created.Should().Be(0);
        (await Events(Db())).Should().Be(1);
    }

    [Fact]
    public async Task A_cache_computed_before_the_session_settled_is_not_current_and_needs_a_controlled_fresh_evaluation()
    {
        var now = EtOnTarget(18, 6);
        var priorSession = new DateOnly(2026, 12, 15);
        var cached = Eval(priorSession, EtOnTarget(16, 31));
        var fa = new FakeFinalActions(cached, () => Eval(Target, now));
        await using var db = Db();

        var deferred = await Publisher(db, fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: false);
        deferred.Status.Should().Be("NeedsFreshEvaluation");
        fa.FreshCalls.Should().Be(0, "no provider request unless the throttle allows one");
        (await Events(Db())).Should().Be(0);

        var published = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: true);
        published.Status.Should().Be("Published");
        published.UsedFreshEvaluation.Should().BeTrue();
        fa.FreshCalls.Should().Be(1);
        published.Freshness!.ActualSession.Should().Be(Target);
    }

    [Fact]
    public async Task A_cache_computed_after_settle_but_for_the_prior_session_is_rejected_as_stale()
    {
        var now = EtOnTarget(18, 30);
        var fa = new FakeFinalActions(Eval(new DateOnly(2026, 12, 15), now.AddMinutes(-5)));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: false);

        o.Status.Should().Be("NeedsFreshEvaluation");
        o.Reason.Should().Be("NoCurrentSessionData");
        (await Events(Db())).Should().Be(0);
    }

    [Fact]
    public async Task A_missing_cache_triggers_exactly_one_fresh_evaluation()
    {
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(null, () => Eval(Target, now));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: true);

        o.Status.Should().Be("Published");
        fa.FreshCalls.Should().Be(1);
        o.SymbolsRequested.Should().Be(2);
    }

    [Fact]
    public async Task A_stale_provider_response_skips_with_a_reason_and_writes_nothing()
    {
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(null, () => Eval(Target, now, otherSession: new DateOnly(2026, 12, 15)));
        await using var db = Db();

        var o = await Publisher(db, fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: true);

        o.Status.Should().Be("Skipped");
        o.Reason.Should().Be("StaleProviderData");
        o.Freshness!.StaleSession.Should().Be(1);
        (await Events(Db())).Should().Be(0);
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().BeNull("no baseline from a stale pass");
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().BeNull("a skipped pass never marks the session published");
        var status = await new RsiDivergenceEvidenceService(Db(), new RsiDivergenceShadowOptions { PublishEnabled = true }, new FakeFinalActions(null)).GetStatusAsync(RsiRig.Owner);
        (status.Status, status.Reason, status.DataFreshness, status.StaleSession, status.Attempts).Should().Be(("Skipped", "StaleProviderData", "Stale", 1, 1));
    }

    [Fact]
    public async Task An_incomplete_fresh_evaluation_never_establishes_a_baseline()
    {
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(null, () => Eval(Target, now, passComplete: false));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: true);

        o.Reason.Should().Be("EvaluationIncomplete");
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().BeNull();
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().BeNull();
    }

    [Fact]
    public async Task Computed_evidence_is_shown_without_a_recorded_event_and_is_never_a_published_event()
    {
        // An unverified baseline blocks publication, but the detector's current result is still saved as computed evidence.
        await using (var seed = Db())
        {
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = "2026-12-15" });
            await seed.SaveChangesAsync();
        }
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(null, () => Eval(Target, now));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, allowFreshEvaluation: true);
        o.Reason.Should().Be("BaselineUnverified");
        (await Events(Db())).Should().Be(0);

        var service = new RsiDivergenceEvidenceService(Db(), new RsiDivergenceShadowOptions { PublishEnabled = true }, fa);
        var item = (await service.GetAsync(RsiRig.Owner, ["HELD.TO", "NVDA.TO"])).Items.Single(i => i.Symbol == "HELD.TO");
        item.Status.Should().Be(RsiDivergenceStatuses.BullishDivergence);
        item.Source.Should().Be("Computed");
        item.EventId.Should().BeNull("nothing was recorded");
        item.IsActionable.Should().BeFalse();
        item.ConfirmedSession.Should().Be(Target);
        item.Pivot1Date.Should().NotBeNull();

        var status = await service.GetStatusAsync(RsiRig.Owner);
        (status.ConfirmedBullish, status.ConfirmedBearish, status.PublishedEventCount, status.LastEvaluatedSession, status.DataFreshness)
            .Should().Be((1, 0, 0, Target, "Fresh"));
        status.LastSuccessfulRefreshUtc.Should().Be(now);
    }

    [Fact]
    public async Task A_recorded_event_wins_over_computed_evidence_and_the_status_counts_it()
    {
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(Eval(Target, now));
        await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, false);

        var service = new RsiDivergenceEvidenceService(Db(), new RsiDivergenceShadowOptions { PublishEnabled = true }, fa);
        var item = (await service.GetAsync(RsiRig.Owner, ["HELD.TO"])).Items.Single();
        item.Source.Should().Be("Recorded");
        item.EventId.Should().NotBeNull();
        var status = await service.GetStatusAsync(RsiRig.Owner);
        (status.PublishedEventCount, status.ActiveEventCount, status.ConfirmedBullish).Should().Be((1, 1, 1));
    }

    [Fact]
    public async Task A_skipped_pass_keeps_the_last_good_evidence_and_refresh_time()
    {
        var good = EtOnTarget(18, 6);
        await Publisher(Db(), new FakeFinalActions(Eval(Target, good))).RunAsync(RsiRig.Owner, good, false);
        await using (var clear = Db())
        {
            clear.UserPreferences.RemoveRange(clear.UserPreferences.Where(p => p.PreferenceKey == RsiDivergencePostSettle.PublishedSessionPreferenceKey));
            await clear.SaveChangesAsync();
        }

        var later = good.AddMinutes(40);
        var fa = new FakeFinalActions(null, () => Eval(Target, later, otherSession: new DateOnly(2026, 12, 15)));
        (await Publisher(Db(), fa).RunAsync(RsiRig.Owner, later, true)).Reason.Should().Be("StaleProviderData");

        var status = await new RsiDivergenceEvidenceService(Db(), new RsiDivergenceShadowOptions { PublishEnabled = true }, fa).GetStatusAsync(RsiRig.Owner);
        (status.Status, status.Reason, status.DataFreshness, status.ConfirmedBullish).Should().Be(("Skipped", "StaleProviderData", "Stale", 1));
        status.LastSuccessfulRefreshUtc.Should().Be(good, "only fresh, complete data replaces the last successful refresh");
    }

    [Fact]
    public async Task A_missed_session_is_recovered_after_the_next_trading_day_begins_and_a_restart_does_not_duplicate_it()
    {
        // 12-16 was never published. The API restarts at 09:00 ET on 12-17: the preview evaluation holds completed 12-16 bars (today's bar is excluded).
        var morning = Et(2026, 12, 17, 9, 0);
        var fa = new FakeFinalActions(null, () => Eval(Target, morning));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, morning, allowFreshEvaluation: true);
        o.Status.Should().Be("Published");
        o.TargetSession.Should().Be(Target);
        o.Publish!.Created.Should().Be(1);
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().Be("2026-12-16");

        // A second restart finds the session recorded and scans nothing.
        var restarted = new FakeFinalActions(null, () => Eval(Target, morning));
        (await Publisher(Db(), restarted).RunAsync(RsiRig.Owner, morning.AddMinutes(30), true)).Reason.Should().Be("AlreadyPublished");
        restarted.FreshCalls.Should().Be(0);
        (await Events(Db())).Should().Be(1);
    }

    [Fact]
    public async Task A_bar_with_a_null_close_is_never_treated_as_confirmed_data()
    {
        // The scanner drops a bar whose close is null, so the symbol's last scan is the prior session: it must read as stale, never as 12-16 evidence.
        var now = EtOnTarget(18, 6);
        var fa = new FakeFinalActions(null, () => Eval(new DateOnly(2026, 12, 15), now));
        var o = await Publisher(Db(), fa).RunAsync(RsiRig.Owner, now, true);

        o.Status.Should().Be("Skipped");
        o.Reason.Should().Be("NoCurrentSessionData");
        (await Events(Db())).Should().Be(0);
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().BeNull();
    }

    [Fact]
    public async Task A_disabled_flag_does_nothing()
    {
        var fa = new FakeFinalActions(null, () => Eval(Target, EtOnTarget(18, 6)));
        var o = await Publisher(Db(), fa, enabled: false).RunAsync(RsiRig.Owner, EtOnTarget(18, 6), true);

        o.Reason.Should().Be("Disabled");
        fa.FreshCalls.Should().Be(0);
        (await Db().UserPreferences.CountAsync()).Should().Be(0);
    }

    // ------------------------------------------------------------------ baseline

    [Fact]
    public async Task An_existing_unverified_baseline_is_preserved_and_blocks_publication_until_it_is_approved()
    {
        await using (var seed = Db())
        {
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = "2026-12-15" });
            await seed.SaveChangesAsync();
        }
        var now = EtOnTarget(18, 6);
        var o = await Publisher(Db(), new FakeFinalActions(Eval(Target, now))).RunAsync(RsiRig.Owner, now, false);

        o.Reason.Should().Be("BaselineUnverified");
        o.Publish!.BaselineStatus.Should().Be("Unverified");
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().Be("2026-12-15", "never silently rewritten");
        (await Pref(Db(), RsiDivergenceEventProducer.BaselineVerifiedPreferenceKey)).Should().BeNull();
        (await Events(Db())).Should().Be(0);
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().BeNull();
    }

    [Fact]
    public async Task An_existing_verified_baseline_is_kept_and_applied()
    {
        await using (var seed = Db())
        {
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = "2026-12-16" });
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergenceEventProducer.BaselineVerifiedPreferenceKey, PreferenceValue = "2026-12-16" });
            await seed.SaveChangesAsync();
        }
        var now = EtOnTarget(18, 6);
        var o = await Publisher(Db(), new FakeFinalActions(Eval(Target, now))).RunAsync(RsiRig.Owner, now, false);

        o.Status.Should().Be("Published");
        o.Publish!.BaselineStatus.Should().Be("Existing");
        (await Pref(Db(), RsiDivergenceEventProducer.BaselinePreferenceKey)).Should().Be("2026-12-16");
    }

    [Fact]
    public async Task The_legacy_producer_call_without_verification_is_unchanged()
    {
        await using var db = Db();
        var r = await Producer(db).PublishAsync(RsiRig.Owner, Eval(Target, EtOnTarget(18, 6)), true, EtOnTarget(18, 6));

        r.Created.Should().Be(1);
        (await Pref(Db(), RsiDivergenceEventProducer.BaselineVerifiedPreferenceKey)).Should().BeNull();
    }

    [Fact]
    public async Task Technical_status_events_do_not_suppress_or_get_touched_by_the_publication()
    {
        await using (var seed = Db())
        {
            seed.SignalAuditEvents.Add(new SignalAuditEvent
            {
                UserId = RsiRig.Owner, Symbol = "HELD.TO", AnalysisSymbol = "HELD.TO", SignalType = SignalTypeCatalog.BullishConfirmationKey,
                SignalCategory = "Advisory", Direction = "Buy", SignalDate = Target, CapturedAtUtc = EtOnTarget(16, 31), Source = SignalSources.TechnicalAnalysis,
                Origin = SignalOrigins.Live, RuleVersion = "TECH-STATUS-1", EpisodeKey = "TECH-STATUS-1|HELD.TO|x", ContextJson = "{}",
                MyAction = SignalMyActions.NotApplicable, EligibilityStatus = SignalEligibility.Verified, RecordKind = SignalRecordKinds.TechnicalEvent,
                ConfirmedSessionDate = Target, Status = SignalStatuses.Active,
            });
            await seed.SaveChangesAsync();
        }
        var now = EtOnTarget(18, 6);
        var o = await Publisher(Db(), new FakeFinalActions(Eval(Target, now))).RunAsync(RsiRig.Owner, now, false);

        o.Publish!.Created.Should().Be(1);
        await using var db = Db();
        (await db.SignalAuditEvents.CountAsync(e => e.SignalType == SignalTypeCatalog.BullishConfirmationKey && e.Status == SignalStatuses.Active)).Should().Be(1);
    }

    // ------------------------------------------------------------------ capture time, restart recovery, GEV regression

    private RsiDivergenceEvidenceService Evidence(FakeFinalActions? fa = null) =>
        new(Db(), new RsiDivergenceShadowOptions { PublishEnabled = true }, fa ?? new FakeFinalActions(null));

    [Fact]
    public async Task Captured_at_is_taken_after_the_fresh_evaluation_and_never_at_the_start_of_the_pass()
    {
        var start = EtOnTarget(18, 6);
        var evaluationDone = start.AddMinutes(2).AddSeconds(24);
        var fa = new FakeFinalActions(null, () => Eval(Target, evaluationDone));
        var o = await Publisher(Db(), fa, clock: () => evaluationDone).RunAsync(RsiRig.Owner, start, allowFreshEvaluation: true);

        o.Status.Should().Be("Published");
        await using var db = Db();
        var ev = await db.SignalAuditEvents.SingleAsync(e => e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey);
        ev.CapturedAtUtc.Should().Be(evaluationDone, "the evaluation finished 2m24s after the tick started");
        ev.LastValidatedAtUtc.Should().Be(evaluationDone);
        ev.ConfirmedSessionDate.Should().Be(Target);
        (await Evidence().GetStatusAsync(RsiRig.Owner)).LastSuccessfulRefreshUtc.Should().Be(evaluationDone);
    }

    [Fact]
    public async Task Existing_event_timestamps_are_never_rewritten_by_later_passes()
    {
        var start = EtOnTarget(18, 6);
        var first = start.AddMinutes(2);
        await Publisher(Db(), new FakeFinalActions(null, () => Eval(Target, first)), clock: () => first).RunAsync(RsiRig.Owner, start, true);
        await using (var clear = Db())
        {
            clear.UserPreferences.RemoveRange(clear.UserPreferences.Where(p => p.PreferenceKey == RsiDivergencePostSettle.PublishedSessionPreferenceKey));
            await clear.SaveChangesAsync();
        }
        var later = start.AddHours(1);
        await Publisher(Db(), new FakeFinalActions(null, () => Eval(Target, later)), clock: () => later).RunAsync(RsiRig.Owner, later, true);

        await using var db = Db();
        var ev = await db.SignalAuditEvents.SingleAsync(e => e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey);
        ev.CapturedAtUtc.Should().Be(first, "capture time is written once");
        ev.LastValidatedAtUtc.Should().Be(later, "only the validation time moves");
    }

    [Fact]
    public async Task After_a_restart_the_status_is_rebuilt_from_persisted_events_not_from_the_marker_alone()
    {
        var start = EtOnTarget(18, 6);
        var done = start.AddMinutes(2);
        await Publisher(Db(), new FakeFinalActions(null, () => Eval(Target, done)), clock: () => done).RunAsync(RsiRig.Owner, start, true);
        await using (var wipe = Db())
        {
            // The pass ran on a build that did not persist its summary.
            wipe.UserPreferences.RemoveRange(wipe.UserPreferences.Where(p => p.PreferenceKey == RsiDivergenceRunSummary.PreferenceKey));
            await wipe.SaveChangesAsync();
        }
        (await Evidence().GetStatusAsync(RsiRig.Owner)).Status.Should().BeNull("a restarted API has no summary yet");

        var restartedAt = start.AddHours(1);
        var restarted = new FakeFinalActions(null, () => throw new InvalidOperationException("recovery must never scan"));
        await Publisher(Db(), restarted).RecoverSummaryAsync(RsiRig.Owner, restartedAt);

        var status = await Evidence().GetStatusAsync(RsiRig.Owner);
        (status.Status, status.Reason, status.LastEvaluatedSession, status.DataFreshness, status.Reconstructed)
            .Should().Be(("Published", "RecoveredFromEvents", Target, "Fresh", true));
        (status.ConfirmedBullish, status.ConfirmedBearish, status.PublishedEventCount).Should().Be((1, 0, 1));
        status.LastSuccessfulRefreshUtc.Should().Be(done);
        restarted.FreshCalls.Should().Be(0);

        // The normal pass after the restart finds the session published and keeps the recovered status intact.
        (await Publisher(Db(), restarted).RunAsync(RsiRig.Owner, restartedAt.AddMinutes(1), true)).Reason.Should().Be("AlreadyPublished");
        restarted.FreshCalls.Should().Be(0);
        (await Events(Db())).Should().Be(1);
    }

    [Fact]
    public async Task A_marker_without_supporting_evidence_is_reported_as_unverified()
    {
        await using (var seed = Db())
        {
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergencePostSettle.PublishedSessionPreferenceKey, PreferenceValue = "2026-12-16" });
            await seed.SaveChangesAsync();
        }
        await Publisher(Db(), new FakeFinalActions(null)).RecoverSummaryAsync(RsiRig.Owner, EtOnTarget(19, 0));

        var status = await Evidence().GetStatusAsync(RsiRig.Owner);
        (status.Reason, status.DataFreshness, status.LastEvaluatedSession, status.LastSuccessfulRefreshUtc, status.Reconstructed)
            .Should().Be(("RecoveredFromMarker", "Unverified", null, null, true));
    }

    [Fact]
    public async Task An_event_validated_before_the_session_settled_is_not_evidence_that_the_session_was_evaluated()
    {
        await using (var seed = Db())
        {
            seed.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergencePostSettle.PublishedSessionPreferenceKey, PreferenceValue = "2026-12-16" });
            seed.SignalAuditEvents.Add(new SignalAuditEvent
            {
                UserId = RsiRig.Owner, Symbol = "HELD.TO", AnalysisSymbol = "HELD.TO", SignalType = SignalTypeCatalog.RsiBullishDivergenceKey, SignalCategory = "Advisory",
                Direction = "Buy", SignalDate = new DateOnly(2026, 12, 15), CapturedAtUtc = EtOnTarget(16, 31), LastValidatedAtUtc = EtOnTarget(16, 31),
                Source = SignalSources.TechnicalAnalysis, Origin = SignalOrigins.Live, RuleVersion = "RSI-DIV-1", EpisodeKey = "RSI-DIV-1|HELD.TO|Bullish|1|2",
                ContextJson = "{}", MyAction = SignalMyActions.NotApplicable, EligibilityStatus = SignalEligibility.Verified, RecordKind = SignalRecordKinds.TechnicalEvent,
                ConfirmedSessionDate = new DateOnly(2026, 12, 15), Status = SignalStatuses.Active,
            });
            await seed.SaveChangesAsync();
        }
        await Publisher(Db(), new FakeFinalActions(null)).RecoverSummaryAsync(RsiRig.Owner, EtOnTarget(19, 0));

        var status = await Evidence().GetStatusAsync(RsiRig.Owner);
        (status.Reason, status.DataFreshness, status.LastEvaluatedSession).Should().Be(("RecoveredFromMarker", "Unverified", null));
    }

    [Fact]
    public async Task A_real_pass_summary_is_never_overwritten_by_recovery()
    {
        var now = EtOnTarget(18, 6);
        await Publisher(Db(), new FakeFinalActions(null, () => Eval(Target, now)), clock: () => now).RunAsync(RsiRig.Owner, now, true);
        var before = await Pref(Db(), RsiDivergenceRunSummary.PreferenceKey);

        await Publisher(Db(), new FakeFinalActions(null)).RecoverSummaryAsync(RsiRig.Owner, now.AddHours(2));

        (await Pref(Db(), RsiDivergenceRunSummary.PreferenceKey)).Should().Be(before);
    }

    // Real Yahoo daily closes for GEV (rounded to 2 decimals), 2026-04-30 .. 2026-12-16, with a non-null 12-16 close.
    private const string GevCloses =
        "26-04-30:1083.46 26-05-01:1062.95 26-05-04:1073.95 26-05-05:1095.21 26-05-06:1118.96 26-05-07:1045.63 26-05-08:1040.15 26-05-11:1073.08 26-05-12:1071.98 26-05-13:1062.57 " +
        "26-05-14:1090.53 26-05-15:1049.23 26-05-18:1012.25 26-05-19:1011.8 26-05-20:1024.52 26-05-21:1043.82 26-05-22:1038.74 26-05-26:1070.47 26-05-27:1031.89 26-05-28:996 " +
        "26-05-29:968.32 26-06-01:950.54 26-06-02:969.67 26-06-03:959.36 26-06-04:963.33 26-06-05:933.61 26-06-08:933.85 26-06-09:920.15 26-06-10:867.09 26-06-11:906.79 " +
        "26-06-12:940.66 26-06-15:979.07 26-06-16:982.35 26-06-17:1048.86 26-06-18:1109.73 26-06-22:1127.59 26-06-23:1034.98 26-06-24:1057.65 26-06-25:1085.47 26-06-26:1045.17 " +
        "26-06-29:1102.51 26-06-30:1174.86 26-07-01:1134.35 26-07-02:1113.11 26-07-06:1152.04 26-07-07:1077.08 26-07-08:1070.99 26-07-09:1075.26 26-07-10:1091.57 26-07-13:1042.6 " +
        "26-07-14:1066.01 26-07-15:1055.28 26-07-16:1036.22 26-07-17:1057.84 26-07-20:1079.18 26-07-21:1078.81 26-07-22:985.03 26-07-23:1031.19 26-07-24:1014.75 26-07-27:996.57 " +
        "26-07-28:943.38 26-07-29:900.28 26-07-30:981.98 26-07-31:990.29 26-08-03:1006.76 26-08-04:1018.53 26-08-05:1017.96 26-08-06:1000.3 26-08-07:990.32 26-08-10:990.85 " +
        "26-08-11:1011.88 26-08-12:1039.9 26-08-13:1049.42 26-08-14:1063.25 26-08-17:1079 26-08-18:1004.53 26-08-19:987.46 26-08-20:966.01 26-08-21:956.85 26-08-24:942.1 " +
        "26-08-25:926.73 26-08-26:953.09 26-08-27:953.83 26-08-28:911.93 26-08-31:898.53 26-09-01:898.53 26-09-02:921.94 26-09-03:941.84 26-09-04:941.95 26-09-08:971.31 " +
        "26-09-09:951.04 26-09-10:923.91 26-09-11:957.27 26-09-14:874.76 26-09-15:882.81 26-09-16:925.09 26-09-17:924.93 26-09-18:940.33 26-09-21:946.22 26-09-22:950.28 " +
        "26-09-23:951.82 26-09-24:955.04 26-09-25:957.63 26-09-28:949.77 26-09-29:962.49 26-09-30:950.49 26-10-01:987.45 26-10-02:988.7 26-10-05:990 26-10-06:1029.21 " +
        "26-10-07:997.09 26-10-08:999.35 26-10-09:1004.73 26-10-12:996.8 26-10-13:1004.04 26-10-14:941.78 26-10-15:926.44 26-10-16:921.2 26-10-19:908.44 26-10-20:890.33 " +
        "26-10-21:925.92 26-10-22:827.42 26-10-23:815 26-10-26:855.12 26-10-27:895.08 26-10-28:878.03 26-10-29:887.85 26-10-30:857.87 26-11-02:862.25 26-11-03:918.2 " +
        "26-11-04:832.83 26-11-05:770.51 26-11-06:774.11 26-11-09:829.34 26-11-10:797.04 26-11-11:808.24 26-11-12:818.49 26-11-13:803.13 26-11-16:763.57 26-11-17:779.91 " +
        "26-11-18:772.22 26-11-19:756.28 26-11-20:699.33 26-11-23:756.71 26-11-24:720.65 26-11-25:715 26-11-27:735.31 26-11-30:776.26 26-12-01:802.72 26-12-02:819.28 " +
        "26-12-03:841.39 26-12-04:785.17 26-12-07:731.42 26-12-08:739.55 26-12-09:741.49 26-12-10:691.76 26-12-11:684.93 26-12-14:703.58 26-12-15:706.16 26-12-16:767.07";

    private static List<DivergenceBar> GevBars(DateOnly? upTo = null) =>
        GevCloses.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':'))
            .Select(p => new DivergenceBar(DateOnly.ParseExact("20" + p[0], "yyyy-MM-dd"), decimal.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)))
            .Where(b => upTo is null || b.Date <= upTo).ToList();

    private FinalActionEvaluation GevEval(DateOnly session, DateTime computedAt, DateOnly lastBar)
    {
        var bars = GevBars(lastBar);
        var scans = new Dictionary<string, RsiScanResult>(StringComparer.OrdinalIgnoreCase)
        {
            ["HELD.TO"] = RsiRig.Scan("HELD.TO", bars[^1].Date, bars),
            ["NVDA.TO"] = RsiRig.Scan("NVDA.TO", bars[^1].Date, bars, cdr: true),
        };
        return _template with
        {
            Scans = scans,
            Snapshot = _template.Snapshot with { ComputedAtUtc = computedAt, Meta = new FinalActionEvaluationMeta(new HashSet<string>(), null, true) },
        };
    }

    [Fact]
    public void GEV_is_pending_through_12_15_and_confirms_exactly_on_12_16_with_the_expected_pivots()
    {
        var through1215 = RsiDivergenceDetector.Detect(GevBars(new DateOnly(2026, 12, 15)));
        var pending = through1215.Signals.Single(s => s.Direction == RsiDivergenceDirection.Bullish && s.Pivot2Date == new DateOnly(2026, 12, 11));
        pending.State.Should().Be(RsiDivergenceState.Pending);
        pending.ConfirmationDate.Should().BeNull("12-15 does not yet confirm the 12-11 pivot");

        var through1216 = RsiDivergenceDetector.Detect(GevBars());
        var confirmed = through1216.Signals.Single(s => s.Direction == RsiDivergenceDirection.Bullish && s.Pivot2Date == new DateOnly(2026, 12, 11));
        (confirmed.State, confirmed.ConfirmationDate, confirmed.Pivot1Date, confirmed.ConfirmationDelaySessions)
            .Should().Be((RsiDivergenceState.Confirmed, new DateOnly(2026, 12, 16), new DateOnly(2026, 11, 20), 3));
        (confirmed.Pivot1Close, confirmed.Pivot2Close).Should().Be((699.33m, 684.93m));
    }

    [Fact]
    public async Task GEV_is_not_published_from_12_15_data_and_is_published_once_the_12_16_close_is_final()
    {
        var now = EtOnTarget(18, 6);

        // Yahoo still reports a null 12-16 close: the scanner drops that bar, so the scan ends on 12-15 and the whole pass reads as stale.
        var notFinal = new FakeFinalActions(null, () => GevEval(Target, now, new DateOnly(2026, 12, 15)));
        var skipped = await Publisher(Db(), notFinal, clock: () => now).RunAsync(RsiRig.Owner, now, true);
        skipped.Status.Should().Be("Skipped");
        (skipped.Reason is "NoCurrentSessionData" or "StaleProviderData").Should().BeTrue();
        (await Events(Db())).Should().Be(0);
        (await Pref(Db(), RsiDivergencePostSettle.PublishedSessionPreferenceKey)).Should().BeNull();

        // The 12-16 close is final: the same pass publishes the event with the real confirmation facts.
        var later = now.AddMinutes(40);
        var final = new FakeFinalActions(null, () => GevEval(Target, later, Target));
        var published = await Publisher(Db(), final, clock: () => later).RunAsync(RsiRig.Owner, later, true);
        published.Status.Should().Be("Published");
        published.Freshness!.ActualSession.Should().Be(Target);

        await using var db = Db();
        var ev = await db.SignalAuditEvents.SingleAsync(e => e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey);
        (ev.ConfirmedSessionDate, ev.SignalDate, ev.SignalPrice, ev.BasisClose, ev.Origin, ev.CapturedAtUtc)
            .Should().Be((Target, Target, 767.07m, 767.07m, SignalOrigins.Live, later));
        ev.ContextJson.Should().Contain("2026-11-20").And.Contain("2026-12-11");

        // Restart + repeat: nothing is created twice.
        var restarted = new FakeFinalActions(null, () => GevEval(Target, later.AddHours(1), Target));
        (await Publisher(Db(), restarted).RunAsync(RsiRig.Owner, later.AddHours(1), true)).Reason.Should().Be("AlreadyPublished");
        (await Events(Db())).Should().Be(1);
    }
}
