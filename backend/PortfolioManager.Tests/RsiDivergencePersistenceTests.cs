using System.Data.Common;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>Shared synthetic rig for the RSI-DIV-1 persistence, ownership and evidence tests (no network, no production data).</summary>
internal static class RsiRig
{
    public const string Owner = "rsi-test-owner";

    public static List<decimal> Closes(int tailFlat = 0, params decimal[] tail)
    {
        var c = new List<decimal>();
        for (var i = 0; i < 30; i++) c.Add(100m + (i % 2 == 0 ? 0.5m : -0.5m));
        Ramp(c, 100m, 80m, 10); Ramp(c, 80m, 90m, 8); Ramp(c, 90m, 79m, 22); Ramp(c, 79m, 92m, 10);
        for (var i = 0; i < tailFlat; i++) c.Add(92m + i * 0.01m);
        c.AddRange(tail);
        return c;
    }

    private static void Ramp(List<decimal> c, decimal from, decimal to, int steps)
    {
        for (var i = 1; i <= steps; i++) c.Add(Math.Round(from + (to - from) * i / steps, 4));
    }

    /// <summary>Bars on real TSX trading days ending on <paramref name="last"/>, so each day maps to a completed session.</summary>
    public static List<DivergenceBar> BarsEndingOn(IReadOnlyList<decimal> closes, DateOnly last)
    {
        var dates = new List<DateOnly>();
        var d = last;
        for (var i = 0; i < closes.Count; i++)
        {
            dates.Add(d);
            d = TradingCalendar.PreviousTradingDay(d, MarketExchange.Tsx);
        }
        dates.Reverse();
        return dates.Select((dt, i) => new DivergenceBar(dt, closes[i])).ToList();
    }

    public static DateTime NowFor(DateOnly session) => TradingCalendar.SessionCloseUtc(session, MarketExchange.Tsx).AddHours(3);

    public static DateOnly Today() => TradingCalendar.LastCompletedSession(DateTime.UtcNow, MarketExchange.Tsx);

    public static RsiScanResult Scan(string symbol, DateOnly session, IReadOnlyList<DivergenceBar> bars, bool cdr = false, Action<RsiScanResult>? tweak = null)
    {
        var scan = new RsiScanResult
        {
            Symbol = symbol, AnalysisTicker = cdr ? "NVDA" : symbol, AnalysisCurrency = cdr ? "USD" : "CAD", UsesUnderlyingSecurity = cdr,
            Rsi = 50m, RsiSignal = 50m, RsiSignalAvailable = true, CurrentPrice = 100m, DayHigh = 101m, DayLow = 99m,
            OpenPrice = 100m, PreviousClose = 100m, VolumeRatio = 1.0m, MacdHistogram = 0.1m, MacdHistDelta = -0.1m,
            Ema9Price = 99m, Ema10Price = 98m, Ema20Price = 96m, Sma20Price = 95m, Sma50Price = 90m, Sma200 = 80m, Has200Dma = true,
            Status = SignalStatus.Neutral, ScanType = ScanType.Neutral, FibZone = "Neutral",
            TradingDate = session, ScannedAt = DateTime.UtcNow, PriceStructure = PriceStructureResult.None, DailyCloseHistory = bars,
        };
        tweak?.Invoke(scan);
        return scan;
    }

    private sealed class Scanner(params RsiScanResult[] results) : IRsiScannerService
    {
        public Task<List<RsiScanResult>> AnalyzeSymbolsAsync(IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default)
        {
            var wanted = symbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(results.Where(r => wanted.Contains(r.Symbol)).ToList());
        }

        public Task<ScannerResponse> ScanAsync(IEnumerable<string>? extraSymbols = null, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static PortfolioSummaryDto Held(int id, string symbol) => new(
        new PortfolioItemDto(id, symbol, symbol, 10m, 50m, "", "", false, false, null, DateTime.UtcNow.AddDays(-30),
            "OPEN", "TFSA_D_TD", DateTime.UtcNow.AddDays(-30), null, null, "Core", null, null, null),
        new StockQuote { Symbol = symbol, CurrentPrice = 100m }, PriceStructureResult.None);

    /// <summary>A real Final Action evaluation (in-memory database) holding HELD.TO and the CDR NVDA.TO, using today's last completed session.</summary>
    public static async Task<(FinalActionService Service, FinalActionEvaluation Evaluation)> EvaluateAsync(
        IReadOnlyList<DivergenceBar>? bars = null, Action<RsiScanResult>? tweakHeld = null)
    {
        var session = Today();
        bars ??= BarsEndingOn(Closes(), session);
        var scanner = new Scanner(Scan("HELD.TO", session, bars, tweak: tweakHeld), Scan("NVDA.TO", session, bars, cdr: true));
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var held = new[] { Held(1, "HELD.TO"), Held(2, "NVDA.TO") };
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = Owner, SnapshotJson = JsonSerializer.Serialize(held, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        var service = new FinalActionService(db, scanner, new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        return (service, await service.EvaluateAsync(Owner, fresh: true));
    }

    /// <summary>The evaluation as the EOD run would have seen it on day <paramref name="k"/> of a longer bar history.</summary>
    public static FinalActionEvaluation DayOf(FinalActionEvaluation template, IReadOnlyList<DivergenceBar> all, int k, string symbol = "HELD.TO")
    {
        var bars = all.Take(k + 1).ToList();
        var scans = new Dictionary<string, RsiScanResult>(StringComparer.OrdinalIgnoreCase) { [symbol] = Scan(symbol, bars[^1].Date, bars) };
        return template with { Scans = scans };
    }

    public static string TypeKey(bool bullish) => bullish ? SignalTypeCatalog.RsiBullishDivergenceKey : SignalTypeCatalog.RsiBearishDivergenceKey;
}

/// <summary>Counts every database command: proves a disabled producer never touches the database.</summary>
internal sealed class CommandCounter : DbCommandInterceptor
{
    public int Commands;
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r) { Commands++; return r; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<DbDataReader> r, CancellationToken ct = default) { Commands++; return ValueTask.FromResult(r); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand c, CommandEventData e, InterceptionResult<int> r) { Commands++; return r; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand c, CommandEventData e, InterceptionResult<int> r, CancellationToken ct = default) { Commands++; return ValueTask.FromResult(r); }
}

/// <summary>Fails the next SaveChanges: proves a publication failure leaves no pending rows behind.</summary>
internal sealed class FailingSave : SaveChangesInterceptor
{
    public bool Fail;
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        => Fail ? throw new InvalidOperationException("simulated failure") : ValueTask.FromResult(result);
}

/// <summary>Backlog #6: RSI-DIV-1 Technical Event persistence, lifecycle, ownership and evidence (SQLite enforces the real unique indexes).</summary>
public sealed class RsiDivergencePersistenceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _options = null!;
    private readonly CommandCounter _counter = new();
    private readonly FailingSave _failing = new();

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).AddInterceptors(_counter, _failing).Options;
        await using var db = new AppDbContext(_options);
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private AppDbContext Db() => new(_options);

    private static RsiDivergenceEventProducer Producer(AppDbContext db, bool publish = true) =>
        new(db, new RsiDivergenceShadowOptions { PublishEnabled = publish }, NullLogger<RsiDivergenceEventProducer>.Instance);

    private sealed record Sim(FinalActionEvaluation Template, List<DivergenceBar> Bars, int Confirm);

    /// <summary>History with one bullish divergence that is confirmed at index <c>Confirm</c> and a tail after it.</summary>
    private static async Task<Sim> SimAsync(int tailFlat = 0, params decimal[] tail)
    {
        var closes = RsiRig.Closes(tailFlat, tail);
        var bars = RsiRig.BarsEndingOn(closes, RsiRig.Today());
        var (_, template) = await RsiRig.EvaluateAsync(bars);
        var confirm = bars.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(bars).Signals.First().ConfirmationDate);
        return new Sim(template, bars, confirm);
    }

    private static Task<RsiDivergencePublishResult> RunDay(RsiDivergenceEventProducer p, Sim s, int k) =>
        p.PublishAsync(RsiRig.Owner, RsiRig.DayOf(s.Template, s.Bars, k), true, RsiRig.NowFor(s.Bars[k].Date));

    private static async Task SeedBaselineAsync(AppDbContext db, DateOnly firstSession)
    {
        db.UserPreferences.Add(new UserPreference { UserId = RsiRig.Owner, PreferenceKey = RsiDivergenceEventProducer.BaselinePreferenceKey, PreferenceValue = firstSession.ToString("yyyy-MM-dd") });
        await db.SaveChangesAsync();
    }

    // ---------------------------------------------------------------- feature flag

    [Fact]
    public async Task With_publish_disabled_the_producer_never_touches_the_database()
    {
        var sim = await SimAsync();
        await using var db = Db();
        var before = _counter.Commands;

        var r = await RunDay(Producer(db, publish: false), sim, sim.Confirm);

        r.Ran.Should().BeFalse();
        r.SkippedReason.Should().Be("Disabled");
        _counter.Commands.Should().Be(before, "no query and no write while RsiDivergence:PublishEnabled is false");
        db.ChangeTracker.HasChanges().Should().BeFalse();
        (await Db().SignalAuditEvents.CountAsync()).Should().Be(0);
        (await Db().UserPreferences.CountAsync()).Should().Be(0);
        new RsiDivergenceShadowOptions().PublishEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task The_eod_publish_step_does_nothing_when_disabled_and_swallows_failures_when_enabled()
    {
        var (service, _) = await RsiRig.EvaluateAsync();
        var disabled = await EodAutomationOrchestratorService.RunDivergencePublishStepAsync(
            Producer(Db(), publish: false), service, RsiRig.Owner, true, NullLogger.Instance, default);
        disabled.SkippedReason.Should().Be("Disabled");

        var noCache = new FinalActionService(Db(), null!, null!, new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        (await EodAutomationOrchestratorService.RunDivergencePublishStepAsync(Producer(Db()), noCache, RsiRig.Owner, true, NullLogger.Instance, default))
            .SkippedReason.Should().Be("NoCachedEvaluation");
    }

    // ---------------------------------------------------------------- persistence + lifecycle

    [Fact]
    public async Task A_confirmed_divergence_is_stored_as_one_advisory_non_actionable_technical_event()
    {
        var sim = await SimAsync();
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);

        var result = await RunDay(Producer(db), sim, sim.Confirm);

        result.Created.Should().Be(1);
        var ev = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();
        ev.RecordKind.Should().Be(SignalRecordKinds.TechnicalEvent);
        ev.SignalType.Should().Be(SignalTypeCatalog.RsiBullishDivergenceKey);
        ev.SignalCategory.Should().Be(SignalCategories.Advisory);
        ev.Direction.Should().Be(SignalDirections.Buy);
        ev.Source.Should().Be(SignalSources.TechnicalAnalysis);
        ev.Origin.Should().Be(SignalOrigins.Live);
        ev.RuleVersion.Should().Be("RSI-DIV-1");
        ev.MyAction.Should().Be(SignalMyActions.NotApplicable);
        ev.Status.Should().Be(SignalStatuses.Active);
        ev.EpisodeEndedDate.Should().BeNull();
        ev.Symbol.Should().Be("HELD.TO");
        ev.AnalysisSymbol.Should().Be("HELD.TO");
        ev.Currency.Should().Be("CAD");
        ev.ConfirmedSessionDate.Should().Be(sim.Bars[sim.Confirm].Date);
        ev.SignalDate.Should().Be(ev.ConfirmedSessionDate!.Value);
        ev.CapturedAtUtc.Should().Be(RsiRig.NowFor(sim.Bars[sim.Confirm].Date));
        ev.EpisodeKey.Should().StartWith("RSI-DIV-1|HELD.TO|Bullish|").And.HaveLength(ev.EpisodeKey.Length).And.Subject.Length.Should().BeLessThan(120);
        using var ctx = JsonDocument.Parse(ev.ContextJson!);
        var root = ctx.RootElement;
        root.GetProperty("isActionable").GetBoolean().Should().BeFalse();
        root.GetProperty("technicalDirection").GetString().Should().Be("Bullish");
        root.GetProperty("captureTiming").GetString().Should().Be("SameSession");
        root.GetProperty("pivot1").GetProperty("date").GetString().Should().NotBeNullOrEmpty();
        root.GetProperty("pivot2").GetProperty("rsi").GetDecimal().Should().BeGreaterThan(root.GetProperty("pivot1").GetProperty("rsi").GetDecimal());
        root.GetProperty("reasonCodes")[0].GetString().Should().Be("RSI_DIVERGENCE_CONFIRMED");
        (await Db().SignalAuditEvents.CountAsync(e => e.RecordKind == SignalRecordKinds.Recommendation)).Should().Be(0);
    }

    [Fact]
    public async Task Duplicate_eod_runs_create_no_second_row_and_never_rewrite_capture_or_pivot_evidence()
    {
        var sim = await SimAsync();
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);
        var producer = Producer(db);

        await RunDay(producer, sim, sim.Confirm);
        var first = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();
        var again = await RunDay(producer, sim, sim.Confirm);
        var third = await RunDay(Producer(Db()), sim, sim.Confirm + 1);

        again.Created.Should().Be(0);
        again.Validated.Should().Be(1);
        third.Created.Should().Be(0);
        var rows = await Db().SignalAuditEvents.AsNoTracking().ToListAsync();
        rows.Should().ContainSingle();
        rows[0].CapturedAtUtc.Should().Be(first.CapturedAtUtc);
        rows[0].ContextJson.Should().Be(first.ContextJson);
        rows[0].SignalPrice.Should().Be(first.SignalPrice);
        rows[0].ConfirmedSessionDate.Should().Be(first.ConfirmedSessionDate);
        rows[0].LastValidatedAtUtc.Should().BeAfter(first.LastValidatedAtUtc!.Value);
    }

    [Fact]
    public async Task Nothing_is_created_before_the_confirmation_session()
    {
        var sim = await SimAsync();
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm - 5].Date);
        for (var k = sim.Confirm - 5; k < sim.Confirm; k++) (await RunDay(Producer(db), sim, k)).Created.Should().Be(0);
        (await Db().SignalAuditEvents.CountAsync()).Should().Be(0);
        (await RunDay(Producer(db), sim, sim.Confirm)).Created.Should().Be(1);
    }

    [Fact]
    public async Task Expiry_uses_completed_sessions_and_a_late_run_keeps_the_structural_end_distinct_from_processing_time()
    {
        var sim = await SimAsync(tailFlat: 30);
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);
        await RunDay(Producer(db), sim, sim.Confirm);
        var created = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();

        // 19 and 20 sessions after confirmation: still active, then expired (not counted from the pivot).
        await RunDay(Producer(Db()), sim, sim.Confirm + 19);
        (await Db().SignalAuditEvents.AsNoTracking().SingleAsync()).Status.Should().Be(SignalStatuses.Active);

        // The EOD run was missed for several days and runs late: the episode ended on the structural session.
        var lateIndex = sim.Confirm + 25;
        await RunDay(Producer(Db()), sim, lateIndex);
        var expired = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();
        expired.Status.Should().Be(SignalStatuses.Expired);
        expired.EpisodeEndedDate.Should().Be(sim.Bars[sim.Confirm + 20].Date, "the structural end is the 20th completed session after confirmation");
        expired.StatusChangedAtUtc.Should().Be(RsiRig.NowFor(sim.Bars[lateIndex].Date), "the real processing time is kept separately");
        expired.CapturedAtUtc.Should().Be(created.CapturedAtUtc);
        expired.ConfirmedSessionDate.Should().Be(created.ConfirmedSessionDate);
        expired.ContextJson.Should().Be(created.ContextJson);
    }

    [Fact]
    public async Task Structural_invalidation_ends_the_episode_once_and_terminal_episodes_never_reopen()
    {
        var sim = await SimAsync(tailFlat: 0, 78m, 78.5m, 95m, 96m, 97m);
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);
        for (var k = sim.Confirm; k < sim.Bars.Count; k++) await RunDay(Producer(db), sim, k);

        var ev = (await Db().SignalAuditEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync()).First();
        ev.Status.Should().Be(SignalStatuses.Invalidated);
        ev.EpisodeEndedDate.Should().BeAfter(ev.ConfirmedSessionDate!.Value);
        ev.StatusReason.Should().Contain("second pivot");

        // Price recovering above the pivot later must not reopen it, and re-running the same day changes nothing.
        var before = ev.StatusChangedAtUtc;
        (await RunDay(Producer(Db()), sim, sim.Bars.Count - 1)).Updated.Should().Be(0);
        var after = (await Db().SignalAuditEvents.AsNoTracking().OrderBy(e => e.Id).ToListAsync()).First();
        after.Status.Should().Be(SignalStatuses.Invalidated);
        after.StatusChangedAtUtc.Should().Be(before);
    }

    [Fact]
    public async Task A_late_first_capture_keeps_the_confirmation_session_and_records_the_real_capture_time()
    {
        var sim = await SimAsync();
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm - 3].Date); // publication started before the divergence was confirmed
        var lateDay = sim.Confirm + 4;

        await RunDay(Producer(db), sim, lateDay);

        var ev = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();
        ev.ConfirmedSessionDate.Should().Be(sim.Bars[sim.Confirm].Date);
        ev.SignalDate.Should().Be(sim.Bars[sim.Confirm].Date);
        ev.CapturedAtUtc.Should().Be(RsiRig.NowFor(sim.Bars[lateDay].Date));
        using var ctx = JsonDocument.Parse(ev.ContextJson!);
        ctx.RootElement.GetProperty("captureTiming").GetString().Should().Be("LateCapture");
        ctx.RootElement.GetProperty("captureLagSessions").GetInt32().Should().Be(4);
    }

    [Fact]
    public async Task Divergences_confirmed_before_the_first_publication_session_are_never_back_filled()
    {
        var sim = await SimAsync();
        await using var db = Db();

        var r = await RunDay(Producer(db), sim, sim.Confirm + 4); // first ever run, after the confirmation

        r.Created.Should().Be(0);
        r.BaselineSkipped.Should().Be(1);
        (await Db().SignalAuditEvents.CountAsync()).Should().Be(0);
        (await Db().UserPreferences.SingleAsync()).PreferenceValue.Should().Be(sim.Bars[sim.Confirm + 4].Date.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task Cdr_listings_are_unavailable_and_write_nothing()
    {
        var bars = RsiRig.BarsEndingOn(RsiRig.Closes(), RsiRig.Today());
        var (_, template) = await RsiRig.EvaluateAsync(bars);
        var cdrOnly = template with { Scans = new Dictionary<string, RsiScanResult>(StringComparer.OrdinalIgnoreCase)
            { ["NVDA.TO"] = RsiRig.Scan("NVDA.TO", RsiRig.Today(), bars, cdr: true) } };
        await using var db = Db();

        var r = await Producer(db).PublishAsync(RsiRig.Owner, cdrOnly, true, DateTime.UtcNow);

        r.Created.Should().Be(0);
        (await Db().SignalAuditEvents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_publication_failure_leaves_no_pending_rows_and_does_not_corrupt_other_history()
    {
        var sim = await SimAsync();
        await using var db = Db();
        db.SignalAuditEvents.Add(Other("TE:BULLISH_CONFIRMATION", "TECH-STATUS-1", "TE:BULLISH_CONFIRMATION|OTHER.TO|20260101|1", "OTHER.TO"));
        await db.SaveChangesAsync();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);
        _failing.Fail = true;
        try
        {
            var r = await RunDay(Producer(db), sim, sim.Confirm);
            r.SkippedReason.Should().Be("Failed");
        }
        finally { _failing.Fail = false; }

        db.ChangeTracker.Entries<SignalAuditEvent>().Count(e => e.State == EntityState.Added).Should().Be(0);
        (await Db().SignalAuditEvents.CountAsync()).Should().Be(1);
        (await Db().SignalAuditEvents.SingleAsync()).SignalType.Should().Be("TE:BULLISH_CONFIRMATION");
    }

    // ---------------------------------------------------------------- constraints

    private static SignalAuditEvent Other(string type, string rule, string key, string symbol = "HELD.TO", DateOnly? ended = null) => new()
    {
        UserId = RsiRig.Owner, Symbol = symbol, AnalysisSymbol = symbol, SignalType = type, SignalCategory = SignalCategories.Advisory,
        Direction = type.Contains("BEAR") ? SignalDirections.Sell : SignalDirections.Buy, SignalDate = new DateOnly(2026, 1, 5), SignalPrice = 10m,
        Source = SignalSources.TechnicalAnalysis, RuleVersion = rule, EpisodeKey = key, RecordKind = SignalRecordKinds.TechnicalEvent,
        MyAction = SignalMyActions.NotApplicable, EpisodeEndedDate = ended, ConfirmedSessionDate = new DateOnly(2026, 1, 5),
    };

    [Fact]
    public async Task Database_constraints_allow_one_open_bullish_and_one_open_bearish_but_not_duplicates()
    {
        await using (var db = Db())
        {
            db.SignalAuditEvents.AddRange(
                Other(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bullish|20260105|20260115"),
                Other(SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bearish|20260105|20260115"));
            await db.SaveChangesAsync();
        }

        await using (var db = Db())
        {
            db.SignalAuditEvents.Add(Other(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bullish|20260105|20260120"));
            var second = () => db.SaveChangesAsync();
            (await second.Should().ThrowAsync<DbUpdateException>()).Which.Should().Match<DbUpdateException>(e => TechnicalEventProducer.IsUniqueViolation(e));
        }

        await using (var db = Db())
        {
            db.SignalAuditEvents.Add(Other(SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bearish|20260105|20260115", ended: new DateOnly(2026, 2, 1)));
            var dup = () => db.SaveChangesAsync();
            await dup.Should().ThrowAsync<DbUpdateException>();
        }
    }

    // ---------------------------------------------------------------- producer ownership

    [Fact]
    public async Task Tech_status_producer_never_closes_rsi_divergence_events_and_both_run_on_the_same_symbol_and_session()
    {
        var session = RsiRig.Today();
        var bars = RsiRig.BarsEndingOn(RsiRig.Closes(), session);
        var confirmIdx = bars.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(bars).Signals.First().ConfirmationDate);
        var closes = RsiRig.Closes();
        // Re-anchor so that the divergence is confirmed on the evaluation session itself (same session for both producers).
        var anchored = RsiRig.BarsEndingOn(closes.Take(confirmIdx + 1).ToList(), session);
        var (service, evaluation) = await RsiRig.EvaluateAsync(anchored, s => s.PriceStructure = PriceStructureResult.None with { KeyLevelRole = "RESISTANCE", KeyLevelState = "BREAKOUT_CONFIRMED" });

        await using var db = Db();
        var previous = TradingCalendar.PreviousTradingDay(session, MarketExchange.Tsx);
        db.TechnicalStatusHistories.Add(new TechnicalStatusHistory { UserId = RsiRig.Owner, Symbol = "HELD.TO", AnalysisSymbol = "HELD.TO", SessionDate = previous, Status = TechnicalStatuses.NeutralConsolidating, Price = 100m });
        await db.SaveChangesAsync();
        await SeedBaselineAsync(db, session);

        var publish = await Producer(db).PublishAsync(RsiRig.Owner, evaluation, true, DateTime.UtcNow);
        var tech = await new TechnicalEventProducer(db, NullLogger<TechnicalEventProducer>.Instance)
            .CaptureAsync(RsiRig.Owner, evaluation.Snapshot, new CaptureOptions(IsEodPass: true, EvaluationComplete: true, RunStartedUtc: DateTime.UtcNow));

        publish.Created.Should().Be(1);
        tech.Created.Should().Be(1);
        var rows = await Db().SignalAuditEvents.AsNoTracking().ToListAsync();
        rows.Should().HaveCount(2);
        rows.Single(r => r.SignalType == SignalTypeCatalog.BullishConfirmationKey).Status.Should().Be(SignalStatuses.Active);
        rows.Single(r => SignalTypeCatalog.IsRsiDivergenceType(r.SignalType)).Status.Should().Be(SignalStatuses.Active);

        // A rerun of both producers in the same session stays idempotent and neither touches the other's row.
        (await Producer(Db()).PublishAsync(RsiRig.Owner, evaluation, true, DateTime.UtcNow)).Created.Should().Be(0);
        (await new TechnicalEventProducer(Db(), NullLogger<TechnicalEventProducer>.Instance)
            .CaptureAsync(RsiRig.Owner, evaluation.Snapshot, new CaptureOptions(IsEodPass: true, EvaluationComplete: true, RunStartedUtc: DateTime.UtcNow))).Created.Should().Be(0);
        _ = service;
        var after = await Db().SignalAuditEvents.AsNoTracking().ToListAsync();
        after.Should().HaveCount(2);
        after.Single(r => SignalTypeCatalog.IsRsiDivergenceType(r.SignalType)).Status.Should().Be(SignalStatuses.Active, "another producer's events are never touched");
        after.Single(r => r.SignalType == SignalTypeCatalog.BullishConfirmationKey).Status.Should().Be(SignalStatuses.Active);
    }

    [Fact]
    public async Task Rsi_producer_invalidation_and_expiry_never_touch_tech_status_events()
    {
        var sim = await SimAsync(tailFlat: 30);
        await using var db = Db();
        db.SignalAuditEvents.Add(Other(SignalTypeCatalog.BullishConfirmationKey, "TECH-STATUS-1", "TE:BULLISH_CONFIRMATION|HELD.TO|20260105|1"));
        await db.SaveChangesAsync();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);

        for (var k = sim.Confirm; k <= sim.Confirm + 25; k++) await RunDay(Producer(Db()), sim, k);

        var rows = await Db().SignalAuditEvents.AsNoTracking().ToListAsync();
        rows.Single(r => r.SignalType == SignalTypeCatalog.BullishConfirmationKey).Status.Should().Be(SignalStatuses.Active);
        rows.Single(r => SignalTypeCatalog.IsRsiDivergenceType(r.SignalType)).Status.Should().Be(SignalStatuses.Expired);
    }

    [Fact]
    public async Task Tech_status_producer_ignores_rsi_events_when_they_are_the_only_open_events_for_the_symbol()
    {
        var (_, evaluation) = await RsiRig.EvaluateAsync();
        await using var db = Db();
        db.SignalAuditEvents.Add(Other(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bullish|20260105|20260115"));
        db.TechnicalStatusHistories.Add(new TechnicalStatusHistory { UserId = RsiRig.Owner, Symbol = "HELD.TO", AnalysisSymbol = "HELD.TO",
            SessionDate = TradingCalendar.PreviousTradingDay(RsiRig.Today(), MarketExchange.Tsx), Status = TechnicalStatuses.NeutralConsolidating, Price = 100m });
        await db.SaveChangesAsync();

        for (var i = 0; i < 3; i++)
            await new TechnicalEventProducer(Db(), NullLogger<TechnicalEventProducer>.Instance)
                .CaptureAsync(RsiRig.Owner, evaluation.Snapshot, new CaptureOptions(IsEodPass: true, EvaluationComplete: true, RunStartedUtc: DateTime.UtcNow));

        var ev = await Db().SignalAuditEvents.AsNoTracking().SingleAsync();
        ev.Status.Should().Be(SignalStatuses.Active);
        ev.EpisodeEndedDate.Should().BeNull();
    }

    // ---------------------------------------------------------------- one controlled configuration change

    [Fact]
    public void A_single_configuration_value_turns_publication_on_and_everything_defaults_to_off()
    {
        var off = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build()
            .GetSection("RsiDivergence").Get<RsiDivergenceShadowOptions>() ?? new RsiDivergenceShadowOptions();
        off.PublishEnabled.Should().BeFalse();
        off.ShadowEnabled.Should().BeFalse();

        // The same key an environment variable (RsiDivergence__PublishEnabled) or appsettings would supply.
        var on = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["RsiDivergence:PublishEnabled"] = "true" }).Build()
            .GetSection("RsiDivergence").Get<RsiDivergenceShadowOptions>()!;
        on.PublishEnabled.Should().BeTrue();
        on.ShadowEnabled.Should().BeFalse("shadow and publication are controlled independently");
    }

    [Fact]
    public async Task Publication_leaves_the_final_action_evaluation_recommendations_and_scanner_untouched()
    {
        var sim = await SimAsync();
        var (service, evaluation) = await RsiRig.EvaluateAsync(sim.Bars);
        var before = System.Text.Json.JsonSerializer.Serialize(evaluation.Snapshot);
        await using var db = Db();
        await SeedBaselineAsync(db, sim.Bars[sim.Confirm].Date);

        await Producer(db).PublishAsync(RsiRig.Owner, RsiRig.DayOf(evaluation, sim.Bars, sim.Confirm), true, RsiRig.NowFor(sim.Bars[sim.Confirm].Date));

        System.Text.Json.JsonSerializer.Serialize(evaluation.Snapshot).Should().Be(before);
        service.TryGetCachedEvaluation(RsiRig.Owner).Should().BeSameAs(evaluation);
        (await Db().SignalAuditEvents.CountAsync(e => e.RecordKind != SignalRecordKinds.TechnicalEvent)).Should().Be(0);
        (await Db().SignalAuditEvents.CountAsync(e => !EF.Functions.Like(e.SignalType, "TE:RSI_%"))).Should().Be(0);
    }

    // ---------------------------------------------------------------- evidence contract

    private static RsiDivergenceEvidenceService Evidence(AppDbContext db, IFinalActionService service, bool enabled = true) =>
        new(db, new RsiDivergenceShadowOptions { PublishEnabled = enabled }, service);

    [Fact]
    public async Task Evidence_is_empty_and_disabled_when_publication_is_off()
    {
        var (service, _) = await RsiRig.EvaluateAsync();
        var r = await Evidence(Db(), service, enabled: false).GetAsync(RsiRig.Owner, ["HELD.TO"]);
        r.Enabled.Should().BeFalse();
        r.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Evidence_reports_active_terminal_unavailable_and_none_states_without_ever_being_actionable()
    {
        var session = RsiRig.Today();
        var (service, _) = await RsiRig.EvaluateAsync();
        await using var db = Db();
        var bull = Other(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|HELD.TO|Bullish|20260105|20260115");
        bull.ConfirmedSessionDate = session; bull.LastValidatedAtUtc = DateTime.UtcNow;
        bull.ContextJson = "{\"pivot1\":{\"date\":\"2026-01-05\",\"close\":10.5,\"rsi\":28.1},\"pivot2\":{\"date\":\"2026-01-15\",\"close\":10.1,\"rsi\":33.4}}";
        var inval = Other(SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|OLD.TO|Bearish|20260105|20260115", "OLD.TO", ended: session.AddDays(-3));
        inval.Status = SignalStatuses.Invalidated; inval.StatusReason = "Close beyond the second pivot";
        var stale = Other(SignalTypeCatalog.RsiBearishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|GONE.TO|Bearish|20250105|20250115", "GONE.TO", ended: session.AddDays(-200));
        stale.Status = SignalStatuses.Expired; stale.ConfirmedSessionDate = session.AddDays(-230);
        db.SignalAuditEvents.AddRange(bull, inval, stale);
        await db.SaveChangesAsync();

        var r = await Evidence(Db(), service).GetAsync(RsiRig.Owner, ["HELD.TO", "OLD.TO", "GONE.TO", "NVDA.TO", "UNKNOWN.TO"]);

        r.Enabled.Should().BeTrue();
        var by = r.Items.ToDictionary(i => i.Symbol);
        by["HELD.TO"].Status.Should().Be(RsiDivergenceStatuses.BullishDivergence);
        by["HELD.TO"].Direction.Should().Be("Bullish");
        by["HELD.TO"].Pivot1Rsi.Should().Be(28.1m);
        by["HELD.TO"].Pivot2Close.Should().Be(10.1m);
        by["HELD.TO"].EvidenceHealth.Should().Be("Fresh");
        by["OLD.TO"].Status.Should().Be(RsiDivergenceStatuses.Invalidated);
        by["GONE.TO"].Status.Should().NotBe(RsiDivergenceStatuses.Expired, "old terminal evidence is not presented as current");
        by["NVDA.TO"].Status.Should().Be(RsiDivergenceStatuses.Unavailable);
        by["NVDA.TO"].UnavailableReason.Should().Be("UnderlyingMappingNotApproved");
        by["UNKNOWN.TO"].Status.Should().Be(RsiDivergenceStatuses.NoDivergence);
        r.Items.Should().OnlyContain(i => !i.IsActionable && i.Kind == "TechnicalEvent");
    }

    [Fact]
    public async Task Evidence_shows_awaiting_confirmation_only_from_reliable_cached_evidence_and_flags_stale_active_events()
    {
        var closes = RsiRig.Closes();
        var probe = RsiRig.BarsEndingOn(closes, RsiRig.Today());
        var signal = RsiDivergenceDetector.Detect(probe).Signals.First();
        var pivotIdx = probe.FindIndex(b => b.Date == signal.Pivot2Date);
        var (service, _) = await RsiRig.EvaluateAsync(RsiRig.BarsEndingOn(closes.Take(pivotIdx + 2).ToList(), RsiRig.Today()));

        var r = await Evidence(Db(), service).GetAsync(RsiRig.Owner, ["HELD.TO"]);
        r.Items.Single().Status.Should().Be(RsiDivergenceStatuses.AwaitingConfirmation);
        r.Items.Single().EventId.Should().BeNull("provisional evidence is never stored or presented as a confirmed event");

        await using var db = Db();
        var old = Other(SignalTypeCatalog.RsiBullishDivergenceKey, "RSI-DIV-1", "RSI-DIV-1|STALE.TO|Bullish|20260105|20260115", "STALE.TO");
        old.LastValidatedAtUtc = DateTime.UtcNow.AddDays(-12);
        db.SignalAuditEvents.Add(old);
        await db.SaveChangesAsync();
        (await Evidence(Db(), service).GetAsync(RsiRig.Owner, ["STALE.TO"])).Items.Single().EvidenceHealth.Should().Be("Stale");
    }
}
