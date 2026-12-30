using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

namespace PortfolioManager.Tests;

/// <summary>Backlog #6: Technical Event semantics and the file-only EOD shadow step. Synthetic data, temp directories, in-memory database only.</summary>
public sealed class RsiDivergenceEodShadowTests : IDisposable
{
    private const string Owner = "owner-secret-9f3";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rsi-div-shadow-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class Env(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeScanner(params RsiScanResult[] results) : IRsiScannerService
    {
        public int Calls;
        public Task<List<RsiScanResult>> AnalyzeSymbolsAsync(IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default)
        {
            Calls++;
            var wanted = symbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(results.Where(r => wanted.Contains(r.Symbol)).ToList());
        }

        public Task<ScannerResponse> ScanAsync(IEnumerable<string>? extraSymbols = null, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingRunner(Exception ex) : IRsiDivergenceShadowRunner
    {
        public bool Enabled => true;
        public Task<ShadowRunSummary> RunAsync(FinalActionEvaluation evaluation, bool evaluationComplete, DateTime nowUtc, CancellationToken ct = default) => throw ex;
    }

    private static List<decimal> BullishCloses()
    {
        var c = new List<decimal>();
        for (var i = 0; i < 30; i++) c.Add(100m + (i % 2 == 0 ? 0.5m : -0.5m));
        Ramp(c, 100m, 80m, 10); Ramp(c, 80m, 90m, 8); Ramp(c, 90m, 79m, 22); Ramp(c, 79m, 92m, 10);
        return c;
    }

    private static void Ramp(List<decimal> c, decimal from, decimal to, int steps)
    {
        for (var i = 1; i <= steps; i++) c.Add(Math.Round(from + (to - from) * i / steps, 4));
    }

    /// <summary>Bars whose LAST bar is <paramref name="last"/>, going backwards over weekdays.</summary>
    private static List<DivergenceBar> BarsEndingOn(IReadOnlyList<decimal> closes, DateOnly last)
    {
        var dates = new List<DateOnly>();
        var d = last;
        for (var i = 0; i < closes.Count; i++)
        {
            while (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) d = d.AddDays(-1);
            dates.Add(d);
            d = d.AddDays(-1);
        }
        dates.Reverse();
        return dates.Select((dt, i) => new DivergenceBar(dt, closes[i])).ToList();
    }

    /// <summary>Closes up to and including the confirmation session (lag 0) or <paramref name="extra"/> sessions later.</summary>
    private static List<decimal> ClosesConfirmedWithLag(int extra)
    {
        var all = BullishCloses();
        var probe = BarsEndingOn(all, new DateOnly(2026, 6, 30));
        var conf = probe.FindIndex(b => b.Date == RsiDivergenceDetector.Detect(probe).Signals.Single().ConfirmationDate);
        return all.Take(conf + 1 + extra).ToList();
    }

    private static RsiScanResult Scan(string symbol, DateOnly session, IReadOnlyList<DivergenceBar> bars, bool cdr = false) => new()
    {
        Symbol = symbol, AnalysisTicker = cdr ? "NVDA" : symbol, AnalysisCurrency = cdr ? "USD" : "CAD", UsesUnderlyingSecurity = cdr,
        Rsi = 50m, RsiSignal = 50m, RsiSignalAvailable = true, CurrentPrice = 100m, DayHigh = 101m, DayLow = 99m,
        OpenPrice = 100m, PreviousClose = 100m, VolumeRatio = 1.0m, MacdHistogram = 0.1m, MacdHistDelta = -0.1m,
        Ema9Price = 99m, Ema10Price = 98m, Ema20Price = 96m, Sma20Price = 95m, Sma50Price = 90m, Sma200 = 80m, Has200Dma = true,
        Status = SignalStatus.Neutral, ScanType = ScanType.Neutral, FibZone = "Neutral",
        TradingDate = session, ScannedAt = DateTime.UtcNow, PriceStructure = PriceStructureResult.None, DailyCloseHistory = bars,
    };

    private static PortfolioSummaryDto Held(int id, string symbol) => new(
        new PortfolioItemDto(id, symbol, symbol, 10m, 50m, "", "", false, false, null, DateTime.UtcNow.AddDays(-30),
            "OPEN", "TFSA_D_TD", DateTime.UtcNow.AddDays(-30), null, null, "Core", null, null, null),
        new StockQuote { Symbol = symbol, CurrentPrice = 100m },
        PriceStructureResult.None);

    private sealed record Rig(AppDbContext Db, FinalActionService Service, FakeScanner Scanner, FinalActionEvaluation Evaluation, DateOnly Session);

    private static async Task<Rig> BuildAsync(int lagSessions = 0)
    {
        var session = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor("HELD.TO", null));
        var bars = BarsEndingOn(ClosesConfirmedWithLag(lagSessions), session);
        var scanner = new FakeScanner(Scan("HELD.TO", session, bars), Scan("NVDA.TO", session, bars, cdr: true));
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var held = new[] { Held(1, "HELD.TO"), Held(2, "NVDA.TO") };
        db.PortfolioSnapshots.Add(new PortfolioSnapshot { UserId = Owner, SnapshotJson = JsonSerializer.Serialize(held, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        var service = new FinalActionService(db, scanner, new PortfolioSnapshotService(db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        var evaluation = await service.EvaluateAsync(Owner, fresh: true);
        return new Rig(db, service, scanner, evaluation, session);
    }

    private RsiDivergenceShadowRunner Runner(Action<RsiDivergenceShadowOptions>? tweak = null)
    {
        var options = new RsiDivergenceShadowOptions { ShadowEnabled = true, OutputDirectory = _dir };
        tweak?.Invoke(options);
        return new RsiDivergenceShadowRunner(options, new Env(_dir), NullLogger<RsiDivergenceShadowRunner>.Instance);
    }

    private static string StripVolatile(FinalActionSnapshotDto s) =>
        System.Text.RegularExpressions.Regex.Replace(JsonSerializer.Serialize(s, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            "\"\\d{4}-\\d\\d-\\d\\dT[0-9:.]+(Z|[+-]\\d\\d:\\d\\d)?\"|\"[0-9a-f]{8}-[0-9a-f-]{27}\"", "\"<volatile>\"");

    // ---------------------------------------------------------------- Technical Event semantics

    [Fact]
    public void Proposed_event_is_a_technical_event_that_can_never_be_actionable_or_a_recommendation()
    {
        var session = new DateOnly(2026, 6, 30);
        var bars = BarsEndingOn(ClosesConfirmedWithLag(0), session);
        var now = new DateTime(2026, 6, 30, 21, 5, 0, DateTimeKind.Utc);

        var e = Evaluate(new ShadowListing("HELD.TO", "HELD.TO", "CAD", false, bars), session, null, now).Events.Single();

        e.RecordKind.Should().Be(SignalRecordKinds.TechnicalEvent);
        e.IsActionable.Should().BeFalse();
        e.TechnicalDirection.Should().Be("Bullish");
        e.SignalCategory.Should().Be(SignalCategories.Advisory);
        e.SignalCategory.Should().NotBe(SignalCategories.Entry).And.NotBe(SignalCategories.TrimExit);
        SignalTypeCatalog.IsTechnicalEvent(e.SignalType).Should().BeTrue();
        SignalTypeCatalog.Find(e.SignalType).Should().NotBeNull().And.Match<SignalTypeDefinition>(d => d.Category == SignalCategories.Advisory);
        SignalTypeCatalog.TechnicalEvents.Should().Contain(d => d.Key == e.SignalType);
        SignalTypeCatalog.IsRsiDivergenceType(e.SignalType).Should().BeTrue();
        SignalTypeCatalog.IsTechStatusType(e.SignalType).Should().BeFalse();
        e.SignalType.Should().NotStartWith(SignalTypeCatalog.FinalActionPrefix);
        e.Source.Should().Be(SignalSources.TechnicalAnalysis);
        e.Origin.Should().Be("SHADOW");
    }

    [Fact]
    public void Dates_keep_pivot_occurrence_confirmation_and_capture_time_separate()
    {
        var session = new DateOnly(2026, 6, 30);
        var bars = BarsEndingOn(ClosesConfirmedWithLag(0), session);
        var now = new DateTime(2026, 6, 30, 21, 5, 0, DateTimeKind.Utc);

        var e = Evaluate(new ShadowListing("HELD.TO", "HELD.TO", "CAD", false, bars), session, null, now).Events.Single();

        e.SignalDate.Should().Be(e.ConfirmedSessionDate).And.Be(session);
        e.Pivot2Date.Should().BeBefore(e.ConfirmedSessionDate);
        e.Pivot1Date.Should().BeBefore(e.Pivot2Date);
        e.CapturedAtUtc.Should().Be(now);
        e.CaptureLagSessions.Should().Be(0);
    }

    [Fact]
    public void A_late_run_is_flagged_and_never_backdates_capture_or_publication()
    {
        var session = new DateOnly(2026, 7, 8);
        var bars = BarsEndingOn(ClosesConfirmedWithLag(4), session);
        var now = new DateTime(2026, 7, 8, 21, 0, 0, DateTimeKind.Utc);

        var e = Evaluate(new ShadowListing("HELD.TO", "HELD.TO", "CAD", false, bars), session, null, now).Events.Single();

        e.CaptureLagSessions.Should().Be(4);
        e.Origin.Should().Be("SHADOW_LATE");
        e.ConfirmedSessionDate.Should().BeBefore(session);
        e.SignalDate.Should().Be(e.ConfirmedSessionDate, "the signal date stays the real confirmation session");
        e.CapturedAtUtc.Should().Be(now, "capture time is the real processing time, never the confirmation session");
    }

    [Fact]
    public void First_capture_time_is_preserved_when_the_same_event_is_seen_again_later()
    {
        var session = new DateOnly(2026, 6, 30);
        var bars = BarsEndingOn(ClosesConfirmedWithLag(0), session);
        var listing = new ShadowListing("HELD.TO", "HELD.TO", "CAD", false, bars);
        var ledger = new RsiDivergenceShadowLedger(session);
        var t1 = new DateTime(2026, 6, 30, 21, 5, 0, DateTimeKind.Utc);

        ledger.Apply(Evaluate(listing, session, null, t1));
        ledger.Apply(Evaluate(listing, session, null, t1.AddHours(3)));

        ledger.Events.Should().ContainSingle().Which.CapturedAtUtc.Should().Be(t1);
    }

    [Fact]
    public void Scan_results_never_serialize_the_in_process_close_history()
    {
        var scan = Scan("HELD.TO", new DateOnly(2026, 6, 30), BarsEndingOn(BullishCloses(), new DateOnly(2026, 6, 30)));
        JsonSerializer.Serialize(scan, new JsonSerializerOptions(JsonSerializerDefaults.Web)).Should().NotContainEquivalentOf("dailyCloseHistory");
    }

    // ---------------------------------------------------------------- EOD shadow step

    [Fact]
    public async Task Disabled_by_default_writes_nothing_and_never_looks_at_the_evaluation()
    {
        var rig = await BuildAsync();
        var disabled = new RsiDivergenceShadowRunner(new RsiDivergenceShadowOptions { OutputDirectory = _dir }, new Env(_dir), NullLogger<RsiDivergenceShadowRunner>.Instance);
        new RsiDivergenceShadowOptions().ShadowEnabled.Should().BeFalse();
        var calls = rig.Scanner.Calls;

        var summary = await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(disabled, rig.Service, Owner, true, NullLogger.Instance, default);

        summary.Ran.Should().BeFalse();
        summary.SkippedReason.Should().Be("Disabled");
        Directory.Exists(_dir).Should().BeFalse();
        rig.Scanner.Calls.Should().Be(calls);
    }

    [Fact]
    public async Task Enabled_run_writes_a_file_only_report_without_scans_decisions_database_writes_or_identifiers()
    {
        var rig = await BuildAsync();
        var before = StripVolatile(rig.Evaluation.Snapshot);
        var calls = rig.Scanner.Calls;
        var dbEvents = await rig.Db.SignalAuditEvents.CountAsync();
        var dbHistory = await rig.Db.TechnicalStatusHistories.CountAsync();

        var summary = await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(Runner(), rig.Service, Owner, true, NullLogger.Instance, default);

        summary.Ran.Should().BeTrue();
        summary.Created.Should().Be(1);
        summary.Unavailable.Should().Be(1, "the CDR must not borrow its USD underlying");
        rig.Scanner.Calls.Should().Be(calls, "the shadow step reuses the cached evaluation and never scans");
        StripVolatile(rig.Evaluation.Snapshot).Should().Be(before, "Final Action output is untouched");
        StripVolatile(rig.Service.TryGetCachedEvaluation(Owner)!.Snapshot).Should().Be(before);
        (await rig.Db.SignalAuditEvents.CountAsync()).Should().Be(dbEvents);
        (await rig.Db.TechnicalStatusHistories.CountAsync()).Should().Be(dbHistory);
        rig.Db.ChangeTracker.HasChanges().Should().BeFalse();

        var report = File.ReadAllText(summary.ReportPath!);
        report.Should().NotContain(Owner);
        foreach (var f in Directory.GetFiles(_dir)) File.ReadAllText(f).Should().NotContain(Owner);
        using var doc = JsonDocument.Parse(report);
        var root = doc.RootElement;
        root.GetProperty("published").GetBoolean().Should().BeFalse();
        root.GetProperty("mode").GetString().Should().Be("SHADOW_FILE_ONLY");
        root.GetProperty("providerRequests").GetInt32().Should().Be(0);
        root.GetProperty("databaseWrites").GetInt32().Should().Be(0);
        root.GetProperty("policy").GetString().Should().Be("RSI-DIV-1");
        var ev = root.GetProperty("events").EnumerateArray().Single();
        ev.GetProperty("recordKind").GetString().Should().Be("TechnicalEvent");
        ev.GetProperty("isActionable").GetBoolean().Should().BeFalse();
        ev.GetProperty("technicalDirection").GetString().Should().Be("Bullish");
        var cdr = root.GetProperty("listings").EnumerateArray().Single(l => l.GetProperty("symbol").GetString() == "NVDA.TO");
        cdr.GetProperty("state").GetString().Should().Be("Unavailable");
        cdr.GetProperty("reason").GetString().Should().Be("UnderlyingMappingNotApproved");
    }

    [Fact]
    public async Task Repeated_processing_of_the_same_session_creates_no_duplicates_and_keeps_first_capture_time()
    {
        var rig = await BuildAsync();
        var runner = Runner();
        var t1 = TradingCalendar.SessionCloseUtc(rig.Session, MarketExchange.Tsx).Add(TradingCalendar.EvidenceGrace);

        var first = await runner.RunAsync(rig.Evaluation, true, t1, default);
        var second = await runner.RunAsync(rig.Evaluation, true, t1.AddHours(2), default);
        var third = await runner.RunAsync(rig.Evaluation, true, t1.AddHours(4), default);

        first.Created.Should().Be(1);
        second.Created.Should().Be(0);
        third.Created.Should().Be(0);
        second.Duplicates.Should().BeGreaterThan(0);
        Directory.GetFiles(_dir, "rsi-divergence-shadow-*.json").Should().ContainSingle();
        using var doc = JsonDocument.Parse(File.ReadAllText(first.ReportPath!));
        doc.RootElement.GetProperty("runCount").GetInt32().Should().Be(3);
        var ev = doc.RootElement.GetProperty("events").EnumerateArray().Single();
        ev.GetProperty("capturedAtUtc").GetDateTime().Should().BeCloseTo(t1, TimeSpan.FromMilliseconds(5));
        doc.RootElement.GetProperty("diagnostics").GetProperty("openIdentityViolations").GetInt32().Should().Be(0);
        doc.RootElement.GetProperty("diagnostics").GetProperty("duplicateEpisodeKeysInRun").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Divergences_confirmed_before_the_first_shadow_session_are_not_fabricated_as_events()
    {
        var rig = await BuildAsync(lagSessions: 5);

        var summary = await Runner().RunAsync(rig.Evaluation, true, DateTime.UtcNow, default);

        summary.Created.Should().Be(0);
        using var doc = JsonDocument.Parse(File.ReadAllText(summary.ReportPath!));
        doc.RootElement.GetProperty("events").GetArrayLength().Should().Be(0);
        doc.RootElement.GetProperty("diagnostics").GetProperty("baselineSkipped").GetInt32().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Incomplete_evaluations_do_not_advance_the_shadow()
    {
        var rig = await BuildAsync();
        var summary = await Runner().RunAsync(rig.Evaluation, evaluationComplete: false, DateTime.UtcNow, default);
        summary.Ran.Should().BeFalse();
        summary.SkippedReason.Should().Be("EvaluationIncomplete");
        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task Shadow_failures_never_interrupt_the_eod_step_but_cancellation_is_respected()
    {
        var rig = await BuildAsync();

        var failed = await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(
            new ThrowingRunner(new InvalidOperationException("boom")), rig.Service, Owner, true, NullLogger.Instance, default);
        failed.Ran.Should().BeFalse();
        failed.SkippedReason.Should().Be("Failed");

        var act = () => EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(
            new ThrowingRunner(new OperationCanceledException()), rig.Service, Owner, true, NullLogger.Instance, default);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Missing_cached_evaluation_skips_the_step_without_rescanning()
    {
        var rig = await BuildAsync();
        var emptyService = new FinalActionService(rig.Db, rig.Scanner, new PortfolioSnapshotService(rig.Db, NullLogger<PortfolioSnapshotService>.Instance),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<FinalActionService>.Instance);
        var calls = rig.Scanner.Calls;

        var summary = await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(Runner(), emptyService, Owner, true, NullLogger.Instance, default);

        summary.SkippedReason.Should().Be("NoCachedEvaluation");
        rig.Scanner.Calls.Should().Be(calls);
    }

    [Fact]
    public async Task Output_is_bounded_by_file_retention_and_report_size()
    {
        Directory.CreateDirectory(_dir);
        for (var i = 1; i <= 5; i++) File.WriteAllText(Path.Combine(_dir, $"rsi-divergence-shadow-2020-01-0{i}.json"), "{}");
        var rig = await BuildAsync();

        var summary = await Runner(o => { o.RetentionFiles = 2; o.MaxReportBytes = 1500; }).RunAsync(rig.Evaluation, true, DateTime.UtcNow, default);

        Directory.GetFiles(_dir, "rsi-divergence-shadow-*.json").Should().HaveCount(2);
        File.Exists(summary.ReportPath!).Should().BeTrue();
        using var doc = JsonDocument.Parse(File.ReadAllText(summary.ReportPath!));
        doc.RootElement.GetProperty("diagnostics").GetProperty("truncated").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Existing_eod_decisions_are_identical_with_the_shadow_enabled_or_disabled()
    {
        var withShadow = await BuildAsync();
        var without = await BuildAsync();

        await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(Runner(), withShadow.Service, Owner, true, NullLogger.Instance, default);
        await EodAutomationOrchestratorService.RunDivergenceShadowStepAsync(new RsiDivergenceShadowRunner(new RsiDivergenceShadowOptions(), new Env(_dir),
            NullLogger<RsiDivergenceShadowRunner>.Instance), without.Service, Owner, true, NullLogger.Instance, default);

        StripVolatile(withShadow.Service.TryGetCachedEvaluation(Owner)!.Snapshot)
            .Should().Be(StripVolatile(without.Service.TryGetCachedEvaluation(Owner)!.Snapshot));
        withShadow.Scanner.Calls.Should().Be(without.Scanner.Calls);
        (await withShadow.Db.SignalAuditEvents.CountAsync()).Should().Be(await without.Db.SignalAuditEvents.CountAsync()).And.Be(0);
    }
}
