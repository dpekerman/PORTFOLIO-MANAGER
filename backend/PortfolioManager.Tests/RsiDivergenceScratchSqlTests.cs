using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using Xunit.Abstractions;

namespace PortfolioManager.Tests;

public sealed class RsiScratchSqlFactAttribute : FactAttribute
{
    public RsiScratchSqlFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("PM_RSI_SCRATCH_SQL_TESTS") != "1")
            Skip = "Requires explicit opt-in and an isolated scratch catalog restored from the verified backup.";
    }
}

/// <summary>
/// Backlog #6 database verification against a SQL Server catalog RESTORED FROM THE VERIFIED BACKUP under a unique scratch name.
/// Never runs against PortfolioManagerLocal: the connection must target localhost, the catalog must start with
/// <c>PortfolioManager_RsiDivTest_</c> and equal the approved name. All writes use synthetic users, so existing rows are untouched.
/// </summary>
public sealed class RsiDivergenceScratchSqlTests(ITestOutputHelper output)
{
    private const string UserA = "rsi-scratch-user-A";
    private const string UserB = "rsi-scratch-user-B";
    private const string UserC = "rsi-scratch-user-C";
    private const string UserD = "rsi-scratch-user-D";

    private static async Task<object?> Scalar(string connectionString, string sql)
    {
        await using var c = new SqlConnection(connectionString);
        await c.OpenAsync();
        await using var cmd = new SqlCommand(sql, c);
        return await cmd.ExecuteScalarAsync();
    }

    private static Task<string> Fingerprint(string cs, string excludeUserPrefix) => FingerprintAsync(cs, excludeUserPrefix);

    private static async Task<string> FingerprintAsync(string cs, string excludeUserPrefix)
    {
        string Q(string table, string userCol) =>
            $"SELECT CONCAT('{table}=', COUNT_BIG(*), '/', ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0)) FROM [{table}] WHERE [{userCol}] NOT LIKE '{excludeUserPrefix}%'";
        var parts = new List<string>();
        foreach (var (t, u) in new[] { ("SignalAuditEvents", "UserId"), ("UserPreferences", "UserId"), ("TechnicalStatusHistories", "UserId") })
            parts.Add((string)(await Scalar(cs, Q(t, u)))!);
        parts.Add("PortfolioItems=" + await Scalar(cs, "SELECT CONCAT(COUNT_BIG(*), '/', ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0)) FROM PortfolioItems"));
        parts.Add("WatchlistItems=" + await Scalar(cs, "SELECT CONCAT(COUNT_BIG(*), '/', ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0)) FROM WatchlistItems"));
        return string.Join(" | ", parts);
    }

    [RsiScratchSqlFact]
    public async Task Persistence_lifecycle_ownership_and_constraints_hold_on_the_restored_scratch_catalog()
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("PM_RSI_SCRATCH_CONNECTION")
            ?? throw new InvalidOperationException("A scratch connection string is required."));
        builder.DataSource.Should().Be("localhost");
        builder.InitialCatalog.Should().StartWith("PortfolioManager_RsiDivTest_");
        builder.InitialCatalog.Should().Be(Environment.GetEnvironmentVariable("PM_RSI_SCRATCH_APPROVED_DATABASE"));
        builder.InitialCatalog.Should().NotBe("PortfolioManagerLocal");
        builder.TrustServerCertificate = true;
        var cs = builder.ConnectionString;

        // 1. Scratch identity (the server itself confirms which catalog this connection writes to).
        ((string)(await Scalar(cs, "SELECT DB_NAME()"))!).Should().Be(builder.InitialCatalog);
        output.WriteLine($"[1] identity: connected catalog = {builder.InitialCatalog} (not PortfolioManagerLocal)");

        DbContextOptions<AppDbContext> Options() => new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs).Options;
        await using (var probe = new AppDbContext(Options()))
        {
            (await probe.Database.GetPendingMigrationsAsync()).Should().BeEmpty("the existing schema is sufficient: no migration is needed");
            output.WriteLine("[2] schema: 0 pending EF migrations on the restored catalog; no migration applied");
        }
        var indexes = (int)(await Scalar(cs, "SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID('SignalAuditEvents') AND is_unique = 1 AND name IN ('UX_SignalAuditEvents_OpenIdentity', 'IX_SignalAuditEvents_UserId_EpisodeKey')"))!;
        output.WriteLine($"[3] unique indexes present on SignalAuditEvents (OpenIdentity filtered, UserId+EpisodeKey): {indexes}");
        indexes.Should().BeGreaterThanOrEqualTo(1);
        var openIdentityFilter = (string?)await Scalar(cs, "SELECT filter_definition FROM sys.indexes WHERE name = 'UX_SignalAuditEvents_OpenIdentity'");
        openIdentityFilter.Should().Contain("EpisodeEndedDate");

        var baselineExisting = await FingerprintAsync(cs, "rsi-scratch-user");
        var eventsBefore = (int)(await Scalar(cs, "SELECT COUNT(*) FROM SignalAuditEvents"))!;
        output.WriteLine($"[4] existing-data fingerprint: {baselineExisting}; SignalAuditEvents rows = {eventsBefore}");

        // Scenario data
        var closes = RsiRig.Closes(tailFlat: 30);
        var bars = RsiRig.BarsEndingOn(closes, RsiRig.Today());
        var (evidenceService, template) = await RsiRig.EvaluateAsync(bars);
        var confirm = bars.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(bars).Signals.First().ConfirmationDate);
        Task<RsiDivergencePublishResult> Day(string user, int k, bool enabled = true)
        {
            var db = new AppDbContext(Options());
            var producer = new RsiDivergenceEventProducer(db, new RsiDivergenceShadowOptions { PublishEnabled = enabled }, NullLogger<RsiDivergenceEventProducer>.Instance);
            return producer.PublishAsync(user, RsiRig.DayOf(template, bars, k), true, RsiRig.NowFor(bars[k].Date));
        }
        async Task Baseline(string user, int k)
        {
            await using var db = new AppDbContext(Options());
            db.UserPreferences.Add(new UserPreference { UserId = user, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = bars[k].Date.ToString("yyyy-MM-dd") });
            await db.SaveChangesAsync();
        }

        // 8. PublishEnabled=false: zero writes anywhere.
        var offBefore = await FingerprintAsync(cs, "no-such-prefix");
        (await Day(UserA, confirm, enabled: false)).SkippedReason.Should().Be("Disabled");
        (await FingerprintAsync(cs, "no-such-prefix")).Should().Be(offBefore);
        output.WriteLine("[5] PublishEnabled=false: fingerprint of every relevant table identical before and after (zero writes)");

        // 5/6. Create, duplicate EOD runs, late expiry (structural end vs processing time).
        await Baseline(UserA, confirm);
        (await Day(UserA, confirm)).Created.Should().Be(1);
        (await Day(UserA, confirm)).Created.Should().Be(0);
        (await Day(UserA, confirm + 1)).Created.Should().Be(0);
        await using (var db = new AppDbContext(Options()))
        {
            var rows = await db.SignalAuditEvents.AsNoTracking().Where(e => e.UserId == UserA).ToListAsync();
            rows.Should().ContainSingle();
            rows[0].CapturedAtUtc.Should().Be(RsiRig.NowFor(bars[confirm].Date));
            rows[0].RecordKind.Should().Be(SignalRecordKinds.TechnicalEvent);
            output.WriteLine($"[6] created 1 event {rows[0].EpisodeKey}; duplicate EOD runs created 0; captured {rows[0].CapturedAtUtc:O}");
        }
        (await Day(UserA, confirm + 19)).Updated.Should().Be(0);
        var late = confirm + 25;
        (await Day(UserA, late)).Updated.Should().Be(1);
        await using (var db = new AppDbContext(Options()))
        {
            var ev = await db.SignalAuditEvents.AsNoTracking().SingleAsync(e => e.UserId == UserA);
            ev.Status.Should().Be(SignalStatuses.Expired);
            ev.EpisodeEndedDate.Should().Be(bars[confirm + 20].Date);
            ev.StatusChangedAtUtc.Should().Be(RsiRig.NowFor(bars[late].Date));
            ev.ConfirmedSessionDate.Should().Be(bars[confirm].Date);
            output.WriteLine($"[7] expiry: structural end {ev.EpisodeEndedDate:yyyy-MM-dd} (20th completed session after confirmation) vs processed {ev.StatusChangedAtUtc:O}");
        }
        (await Day(UserA, late)).Updated.Should().Be(0);
        (await Day(UserA, late + 3)).Created.Should().Be(0);
        output.WriteLine("[8] terminal episode never reopened and not duplicated by later runs");

        // Invalidation (another synthetic user, same symbol and session).
        var closesDrop = RsiRig.Closes(0, 78m, 78.5m, 95m, 96m);
        var barsDrop = RsiRig.BarsEndingOn(closesDrop, RsiRig.Today());
        var confirmDrop = barsDrop.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(barsDrop).Signals.First().ConfirmationDate);
        await using (var seed = new AppDbContext(Options()))
        {
            seed.UserPreferences.Add(new UserPreference { UserId = UserB, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = barsDrop[confirmDrop].Date.ToString("yyyy-MM-dd") });
            await seed.SaveChangesAsync();
        }
        for (var k = confirmDrop; k < barsDrop.Count; k++)
        {
            await using var db = new AppDbContext(Options());
            await new RsiDivergenceEventProducer(db, new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance)
                .PublishAsync(UserB, RsiRig.DayOf(template, barsDrop, k), true, RsiRig.NowFor(barsDrop[k].Date));
        }
        await using (var db = new AppDbContext(Options()))
        {
            var first = (await db.SignalAuditEvents.AsNoTracking().Where(e => e.UserId == UserB).OrderBy(e => e.Id).ToListAsync()).First();
            first.Status.Should().Be(SignalStatuses.Invalidated);
            first.EpisodeEndedDate.Should().BeAfter(first.ConfirmedSessionDate!.Value);
            output.WriteLine($"[9] structural invalidation: ended {first.EpisodeEndedDate:yyyy-MM-dd} after confirmation {first.ConfirmedSessionDate:yyyy-MM-dd}; reason '{first.StatusReason}'");
        }

        // 4. Cross-producer: a TECH-STATUS-1 row and an RSI row for the same symbol and session (user C).
        await using (var db = new AppDbContext(Options()))
        {
            var session = RsiRig.Today();
            var anchoredCloses = RsiRig.Closes().Take(confirm0(closes) + 1).ToList();
            var anchored = RsiRig.BarsEndingOn(anchoredCloses, session);
            var (_, evaluation) = await RsiRig.EvaluateAsync(anchored, s => s.PriceStructure = PriceStructureResult.None with { KeyLevelRole = "RESISTANCE", KeyLevelState = "BREAKOUT_CONFIRMED" });
            db.TechnicalStatusHistories.Add(new TechnicalStatusHistory { UserId = UserC, Symbol = "HELD.TO", AnalysisSymbol = "HELD.TO",
                SessionDate = TradingCalendar.PreviousTradingDay(session, MarketExchange.Tsx), Status = TechnicalStatuses.NeutralConsolidating, Price = 100m });
            db.UserPreferences.Add(new UserPreference { UserId = UserC, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = session.ToString("yyyy-MM-dd") });
            await db.SaveChangesAsync();
            var published = await new RsiDivergenceEventProducer(db, new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance)
                .PublishAsync(UserC, evaluation, true, DateTime.UtcNow);
            var tech = await new TechnicalEventProducer(db, NullLogger<TechnicalEventProducer>.Instance)
                .CaptureAsync(UserC, evaluation.Snapshot, new CaptureOptions(IsEodPass: true, EvaluationComplete: true, RunStartedUtc: DateTime.UtcNow));
            published.Created.Should().Be(1);
            tech.Created.Should().Be(1);
            for (var i = 0; i < 2; i++)
            {
                await new RsiDivergenceEventProducer(new AppDbContext(Options()), new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance)
                    .PublishAsync(UserC, evaluation, true, DateTime.UtcNow);
                await new TechnicalEventProducer(new AppDbContext(Options()), NullLogger<TechnicalEventProducer>.Instance)
                    .CaptureAsync(UserC, evaluation.Snapshot, new CaptureOptions(IsEodPass: true, EvaluationComplete: true, RunStartedUtc: DateTime.UtcNow));
            }
            var rows = await new AppDbContext(Options()).SignalAuditEvents.AsNoTracking().Where(e => e.UserId == UserC).ToListAsync();
            rows.Should().HaveCount(2);
            rows.Should().OnlyContain(r => r.Status == SignalStatuses.Active);
            rows.Select(r => r.SignalType).Should().BeEquivalentTo([SignalTypeCatalog.BullishConfirmationKey, SignalTypeCatalog.RsiBullishDivergenceKey]);
            output.WriteLine("[10] cross-producer: TECH-STATUS-1 and RSI-DIV-1 events coexist on the same symbol/session; repeated EOD runs of both leave both Active and unique");
        }

        // 3. Constraints enforced by SQL Server.
        await using (var db = new AppDbContext(Options()))
        {
            SignalAuditEvent Row(string type, string key) => new()
            {
                UserId = UserD, Symbol = "CONS.TO", AnalysisSymbol = "CONS.TO", SignalType = type, SignalCategory = SignalCategories.Advisory,
                Direction = type.Contains("BEAR") ? SignalDirections.Sell : SignalDirections.Buy, SignalDate = new DateOnly(2026, 1, 5), SignalPrice = 10m,
                Source = SignalSources.TechnicalAnalysis, RuleVersion = "RSI-DIV-1", EpisodeKey = key, RecordKind = SignalRecordKinds.TechnicalEvent,
                MyAction = SignalMyActions.NotApplicable, ConfirmedSessionDate = new DateOnly(2026, 1, 5),
            };
            db.SignalAuditEvents.AddRange(Row(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1|CONS.TO|Bullish|1|2"), Row(SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1|CONS.TO|Bearish|1|2"));
            await db.SaveChangesAsync();
            output.WriteLine("[11] one open bullish + one open bearish for the same symbol: accepted");
        }
        foreach (var (type, key) in new[] { (SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1|CONS.TO|Bullish|3|4"), (SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1|CONS.TO|Bearish|1|2") })
        {
            await using var db = new AppDbContext(Options());
            db.SignalAuditEvents.Add(new SignalAuditEvent
            {
                UserId = UserD, Symbol = "CONS.TO", AnalysisSymbol = "CONS.TO", SignalType = type, SignalCategory = SignalCategories.Advisory,
                Direction = SignalDirections.Buy, SignalDate = new DateOnly(2026, 1, 6), SignalPrice = 10m, Source = SignalSources.TechnicalAnalysis,
                RuleVersion = "RSI-DIV-1", EpisodeKey = key, RecordKind = SignalRecordKinds.TechnicalEvent, MyAction = SignalMyActions.NotApplicable,
            });
            var act = () => db.SaveChangesAsync();
            (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().Match<DbUpdateException>(e => TechnicalEventProducer.IsUniqueViolation(e));
        }
        output.WriteLine("[12] second open episode of the same type and a duplicate EpisodeKey are both rejected by SQL Server unique indexes");

        // 7. Late first capture (user D publication began before the confirmation).
        await using (var seed = new AppDbContext(Options()))
        {
            seed.UserPreferences.Add(new UserPreference { UserId = "rsi-scratch-user-E", PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = bars[confirm - 3].Date.ToString("yyyy-MM-dd") });
            await seed.SaveChangesAsync();
        }
        await using (var db = new AppDbContext(Options()))
            await new RsiDivergenceEventProducer(db, new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance)
                .PublishAsync("rsi-scratch-user-E", RsiRig.DayOf(template, bars, confirm + 4), true, RsiRig.NowFor(bars[confirm + 4].Date));
        await using (var db = new AppDbContext(Options()))
        {
            var ev = await db.SignalAuditEvents.AsNoTracking().SingleAsync(e => e.UserId == "rsi-scratch-user-E");
            ev.ConfirmedSessionDate.Should().Be(bars[confirm].Date);
            ev.SignalDate.Should().Be(bars[confirm].Date);
            ev.CapturedAtUtc.Should().Be(RsiRig.NowFor(bars[confirm + 4].Date));
            output.WriteLine($"[13] late capture: confirmation {ev.ConfirmedSessionDate:yyyy-MM-dd} unchanged; captured {ev.CapturedAtUtc:O} (4 sessions later)");
        }

        // 9. Survives an application restart: drop pooled connections and read through brand-new context/service instances.
        List<(long, string, string, DateOnly?, DateTime)> Snapshot(List<SignalAuditEvent> rows) =>
            rows.OrderBy(r => r.Id).Select(r => (r.Id, r.EpisodeKey, r.Status, r.EpisodeEndedDate, r.CapturedAtUtc)).ToList();
        List<SignalAuditEvent> before;
        await using (var db = new AppDbContext(Options()))
            before = await db.SignalAuditEvents.AsNoTracking().Where(e => e.UserId.StartsWith("rsi-scratch-user")).ToListAsync();
        SqlConnection.ClearAllPools();
        await using (var db = new AppDbContext(Options()))
        {
            var after = await db.SignalAuditEvents.AsNoTracking().Where(e => e.UserId.StartsWith("rsi-scratch-user")).ToListAsync();
            Snapshot(after).Should().Equal(Snapshot(before));
            var evidence = await new RsiDivergenceEvidenceService(db, new RsiDivergenceShadowOptions { PublishEnabled = true }, evidenceService)
                .GetAsync(UserC, ["HELD.TO"]);
            evidence.Items.Single().Status.Should().Be(RsiDivergenceStatuses.BullishDivergence);
            output.WriteLine($"[14] restart: {after.Count} stored events read back identically after dropping every pooled connection; evidence status {evidence.Items.Single().Status}");
        }

        // 7. Existing Signal Tracker data and everything else intact.
        (await FingerprintAsync(cs, "rsi-scratch-user")).Should().Be(baselineExisting);
        var created = (int)(await Scalar(cs, "SELECT COUNT(*) FROM SignalAuditEvents WHERE UserId LIKE 'rsi-scratch-user%'"))!;
        ((int)(await Scalar(cs, "SELECT COUNT(*) FROM SignalAuditEvents"))!).Should().Be(eventsBefore + created);
        ((int)(await Scalar(cs, "SELECT COUNT(*) FROM SignalAuditEvents WHERE UserId NOT LIKE 'rsi-scratch-user%' AND SignalType LIKE 'TE:RSI%'"))!).Should().Be(0);
        output.WriteLine($"[15] existing data intact: fingerprint unchanged for all pre-existing rows; {created} synthetic rows added; 0 RSI rows for real users");
    }

    [RsiScratchSqlFact]
    public async Task Post_settle_pass_publishes_once_and_preserves_an_unverified_baseline_on_the_restored_scratch_catalog()
    {
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("PM_RSI_SCRATCH_CONNECTION")
            ?? throw new InvalidOperationException("A scratch connection string is required."));
        builder.DataSource.Should().Be("localhost");
        builder.InitialCatalog.Should().StartWith("PortfolioManager_RsiDivTest_");
        builder.InitialCatalog.Should().Be(Environment.GetEnvironmentVariable("PM_RSI_SCRATCH_APPROVED_DATABASE"));
        builder.TrustServerCertificate = true;
        var cs = builder.ConnectionString;
        DbContextOptions<AppDbContext> Options() => new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs).Options;
        const string stale = "rsi-scratch-user-PS-stale", fresh = "rsi-scratch-user-PS-fresh", legacy = "rsi-scratch-user-PS-legacy";

        var existing = await FingerprintAsync(cs, "rsi-scratch-user");
        var target = new DateOnly(2026, 12, 16);
        var closes = RsiRig.Closes();
        var full = RsiRig.BarsEndingOn(closes, target);
        var truncated = closes.Take(full.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(full).Signals.First().ConfirmationDate) + 1).ToList();
        var (_, template) = await RsiRig.EvaluateAsync();
        FinalActionEvaluation Eval(DateOnly session, DateTime computedAt) => template with
        {
            Scans = new Dictionary<string, RsiScanResult>(StringComparer.OrdinalIgnoreCase)
            {
                ["HELD.TO"] = RsiRig.Scan("HELD.TO", session, RsiRig.BarsEndingOn(truncated, session)),
                ["NVDA.TO"] = RsiRig.Scan("NVDA.TO", session, RsiRig.BarsEndingOn(truncated, session), cdr: true),
            },
            Snapshot = template.Snapshot with { ComputedAtUtc = computedAt, Meta = new FinalActionEvaluationMeta(new HashSet<string>(), null, true) },
        };
        DateTime Et(int h, int m) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 16, h, m, 0), TradingCalendar.TorontoZone());
        RsiDivergencePostSettlePublisher Publisher(AppDbContext db, FinalActionEvaluation? cached) => new(db, new ScratchFinalActions(cached),
            new RsiDivergenceEventProducer(db, new RsiDivergenceShadowOptions { PublishEnabled = true }, NullLogger<RsiDivergenceEventProducer>.Instance),
            NullLogger<RsiDivergencePostSettlePublisher>.Instance);

        // 16:31 ET: the stale 4:31 PM evaluation (prior-session scans) is rejected; no baseline, no events.
        await using (var db = new AppDbContext(Options()))
        {
            var o = await Publisher(db, Eval(target, Et(16, 31))).RunAsync(stale, Et(16, 31), false);
            o.Reason.Should().Be("NoCurrentSessionData");
        }
        ((int)(await Scalar(cs, $"SELECT COUNT(*) FROM UserPreferences WHERE UserId = '{stale}'"))!).Should().Be(0);
        output.WriteLine("[PS1] 16:31 ET: cached scans are for an unsettled session -> skipped; zero preferences and zero events written");

        // 18:06 ET: publishes once, creates the verified baseline and the session marker; a repeat creates nothing.
        await using (var db = new AppDbContext(Options()))
            (await Publisher(db, Eval(target, Et(18, 6).AddSeconds(-30))).RunAsync(fresh, Et(18, 6), false)).Status.Should().Be("Published");
        await using (var db = new AppDbContext(Options()))
            (await Publisher(db, Eval(target, Et(18, 6).AddSeconds(-30))).RunAsync(fresh, Et(18, 7), false)).Reason.Should().Be("AlreadyPublished");
        ((int)(await Scalar(cs, $"SELECT COUNT(*) FROM SignalAuditEvents WHERE UserId = '{fresh}' AND SignalType LIKE 'TE:RSI%'"))!).Should().Be(1);
        ((int)(await Scalar(cs, $"SELECT COUNT(*) FROM UserPreferences WHERE UserId = '{fresh}' AND PreferenceKey IN ('rsiDivergence.publishBaseline','rsiDivergence.publishBaselineVerified','rsiDivergence.postSettleSession') AND PreferenceValue = '2026-12-16'"))!).Should().Be(3);
        output.WriteLine("[PS2] 18:06 ET: 1 event, baseline + verification + session marker = 2026-12-16; repeat run skipped (AlreadyPublished)");

        // A pre-existing unverified baseline is preserved byte-for-byte and blocks publication.
        await using (var seed = new AppDbContext(Options()))
        {
            seed.UserPreferences.Add(new UserPreference { UserId = legacy, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = "2026-12-15" });
            await seed.SaveChangesAsync();
        }
        await using (var db = new AppDbContext(Options()))
            (await Publisher(db, Eval(target, Et(18, 6))).RunAsync(legacy, Et(18, 6), false)).Reason.Should().Be("BaselineUnverified");
        ((string)(await Scalar(cs, $"SELECT PreferenceValue FROM UserPreferences WHERE UserId = '{legacy}' AND PreferenceKey = 'rsiDivergence.publishBaseline'"))!).Should().Be("2026-12-15");
        ((int)(await Scalar(cs, $"SELECT COUNT(*) FROM SignalAuditEvents WHERE UserId = '{legacy}'"))!).Should().Be(0);
        output.WriteLine("[PS3] unverified baseline 2026-12-15 preserved unchanged; BaselineUnverified; 0 events");

        (await FingerprintAsync(cs, "rsi-scratch-user")).Should().Be(existing);
        output.WriteLine("[PS4] fingerprint of all pre-existing rows unchanged");
    }

    private sealed class ScratchFinalActions(FinalActionEvaluation? cached) : IFinalActionService
    {
        public Task<FinalActionSnapshotDto> ComputeAsync(string userId, bool fresh = false, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> PublishPortfolioActionsAsync(string userId, FinalActionSnapshotDto snapshot, CancellationToken ct = default) => throw new NotSupportedException();
        public FinalActionEvaluation? TryGetCachedEvaluation(string userId) => cached;
    }

    private static int confirm0(List<decimal> closes)
    {
        var probe = RsiRig.BarsEndingOn(closes, RsiRig.Today());
        return probe.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(probe).Signals.First().ConfirmationDate);
    }
}
