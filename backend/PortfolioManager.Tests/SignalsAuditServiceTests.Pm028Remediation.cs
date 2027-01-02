using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>#28 remediation: D11 producer isolation, D12 lifecycle on ELVA-like evidence, D16 unmonitored events.</summary>
public sealed partial class SignalsAuditServiceTests
{
    private sealed class SwitchableSignalsAudit(SignalsAuditService inner, Microsoft.EntityFrameworkCore.DbContext db) : ISignalsAuditService
    {
        public bool Fail { get; set; }
        public int FailureMarks { get; private set; }

        public async Task<SignalCaptureResultDto> CaptureAsync(string userId, FinalActionSnapshotDto snapshot, CaptureOptions options, CancellationToken ct = default)
        {
            if (Fail)
            {
                // A half-finished save: a pending recommendation row is left in the shared change tracker.
                db.Add(new SignalAuditEvent
                {
                    UserId = userId, Symbol = "STRAY", AnalysisSymbol = "STRAY", SignalType = "FA:STARTER ENTRY", SignalCategory = SignalCategories.Entry,
                    Direction = SignalDirections.Buy, SignalDate = new DateOnly(2026, 12, 1), SignalPrice = 1m, Source = SignalSources.Watchlist,
                    Origin = SignalOrigins.Live, EpisodeKey = "STRAY|1", MyAction = SignalMyActions.Pending, RecordKind = SignalRecordKinds.Recommendation,
                });
                throw new InvalidOperationException("recommendation store unavailable");
            }
            return await inner.CaptureAsync(userId, snapshot, options, ct);
        }

        public Task RecordEvaluationFailureAsync(string userId, CancellationToken ct = default)
        {
            FailureMarks++;
            return inner.RecordEvaluationFailureAsync(userId, ct);
        }

        public Task<SignalCaptureResultDto> CaptureAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalsAuditSettingsDto> GetSettingsAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalsAuditSettingsDto> SaveSettingsAsync(string userId, SaveSignalsAuditSettingsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalAuditRowDto?> DismissAsync(string userId, long id, string? note, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SignalTypeOptionDto>> GetSignalTypesAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalAuditPagedResponse> QueryAsync(string userId, SignalsAuditQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalAuditSummaryDto> GetSummaryAsync(string userId, SignalsAuditQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalEffectivenessResultDto> GetEffectivenessAsync(string userId, SignalEffectivenessQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalAuditDetailDto?> GetDetailAsync(string userId, long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SignalTransactionCandidateDto>?> GetTransactionCandidatesAsync(string userId, long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SignalAuditRowDto?> SaveActionAsync(string userId, long id, SaveSignalActionRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class SwitchableTechnical(ITechnicalEventProducer inner, Microsoft.EntityFrameworkCore.DbContext db) : ITechnicalEventProducer
    {
        public bool Fail { get; set; }

        public async Task<TechnicalEventCaptureResult> CaptureAsync(string userId, FinalActionSnapshotDto snapshot, CaptureOptions options, CancellationToken ct = default)
        {
            if (Fail)
            {
                db.Add(new TechnicalStatusHistory { UserId = userId, Symbol = "STRAY", AnalysisSymbol = "STRAY", SessionDate = new DateOnly(2026, 12, 1), Status = TechnicalStatuses.NeutralConsolidating });
                throw new InvalidOperationException("technical store unavailable");
            }
            return await inner.CaptureAsync(userId, snapshot, options, ct);
        }
    }

    private sealed record Rig(Harness H, SwitchableSignalsAudit Recs, SwitchableTechnical Tech, SignalCaptureCoordinator Coordinator);

    private static Rig NewRig()
    {
        var h = new Harness([Score("BASE", 10m)]);
        var recs = new SwitchableSignalsAudit(h.Service, h.Db);
        var tech = new SwitchableTechnical(Producer(h), h.Db);
        return new Rig(h, recs, tech, new SignalCaptureCoordinator(recs, tech, h.Db, NullLogger.Instance));
    }

    private static Task<SignalCaptureOutcome> RunBoth(Rig r, DateOnly session, string status, params FinalActionResultDto[] extraWatch)
    {
        var watch = new[] { Watch("AAA", status, session) }.Concat(extraWatch);
        return r.Coordinator.RunAsync(User, Snap(watch), new CaptureOptions(IsEodPass: true), CancellationToken.None);
    }

    private static List<SignalAuditEvent> Recommendations(Harness h) =>
        h.Db.SignalAuditEvents.Where(e => e.RecordKind == SignalRecordKinds.Recommendation).OrderBy(e => e.Id).ToList();

    [Fact]
    public async Task D11_RecommendationCaptureFails_ValidTechnicalEvidenceIsStillCaptured_AndFailureIsReported()
    {
        var r = NewRig();
        await RunBoth(r, S1, TechnicalStatuses.NeutralConsolidating);
        r.Recs.Fail = true;

        var outcome = await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation);

        Assert.True(outcome.Failed);
        Assert.NotNull(outcome.RecommendationFailure);
        Assert.Null(outcome.TechnicalFailure);
        Assert.Contains("Recommendation capture failed", outcome.FailureSummary);
        Assert.Equal(1, r.Recs.FailureMarks);                                        // the evaluation marker still reports the failure
        Assert.Equal(1, outcome.TechnicalEvents!.Created);
        Assert.Single(TechEvents(r.H));
        Assert.DoesNotContain(r.H.Db.SignalAuditEvents, e => e.Symbol == "STRAY");   // the failed producer's pending row never persisted
    }

    [Fact]
    public async Task D11_TechnicalCaptureFails_RecommendationsStillCaptured_AndExistingRecordsAreUntouched()
    {
        var r = NewRig();
        await r.H.Service.CaptureAsync(User);
        var first = await RunBoth(r, S1, TechnicalStatuses.NeutralConsolidating, Result("REC1", "STARTER ENTRY", SignalSources.Watchlist, 10m));
        Assert.False(first.Failed);
        var before = r.H.Db.SignalAuditEvents.AsNoTracking().OrderBy(e => e.Id).Select(e => new { e.Id, e.EpisodeKey, e.SignalPrice, e.Status }).ToList();

        r.Tech.Fail = true;
        var outcome = await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation,
            Result("REC1", "STARTER ENTRY", SignalSources.Watchlist, 10m), Result("REC2", "Small Add", SignalSources.Watchlist, 11m));

        Assert.True(outcome.Failed);
        Assert.NotNull(outcome.TechnicalFailure);
        Assert.Null(outcome.RecommendationFailure);
        Assert.Contains("Technical Event capture failed", outcome.FailureSummary);
        Assert.Equal(1, outcome.Recommendations!.Created);
        Assert.Contains(Recommendations(r.H), e => e.Symbol == "REC2");
        Assert.Empty(TechEvents(r.H));
        Assert.DoesNotContain(r.H.Db.TechnicalStatusHistories, h => h.Symbol == "STRAY");
        foreach (var b in before)                                                    // pre-existing records are unchanged
        {
            var now = r.H.Db.SignalAuditEvents.AsNoTracking().Single(e => e.Id == b.Id);
            Assert.Equal((b.EpisodeKey, b.SignalPrice, b.Status), (now.EpisodeKey, now.SignalPrice, now.Status));
        }
    }

    [Fact]
    public async Task D11_RetryRecoversTheFailedProducer_WithoutDuplicates_AndSurvivesRepeatedRetries()
    {
        var r = NewRig();
        await r.H.Service.CaptureAsync(User);
        await RunBoth(r, S1, TechnicalStatuses.NeutralConsolidating);

        r.Recs.Fail = true;
        r.Tech.Fail = false;
        var broken = await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation, Result("REC1", "STARTER ENTRY", SignalSources.Watchlist, 10m));
        Assert.True(broken.Failed);
        Assert.Empty(Recommendations(r.H));
        Assert.Single(TechEvents(r.H));

        r.Recs.Fail = false;                                                         // the same evaluation is retried, several times
        for (var i = 0; i < 3; i++)
        {
            var retry = await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation, Result("REC1", "STARTER ENTRY", SignalSources.Watchlist, 10m));
            Assert.False(retry.Failed);
        }

        Assert.Single(Recommendations(r.H));
        Assert.Single(TechEvents(r.H));
        Assert.Equal(2, r.H.Db.TechnicalStatusHistories.Count(h => h.Symbol == "AAA"));
    }

    [Fact]
    public async Task D11_TechnicalFailureThenRetry_RecoversTheEventExactlyOnce()
    {
        var r = NewRig();
        await RunBoth(r, S1, TechnicalStatuses.NeutralConsolidating);
        r.Tech.Fail = true;
        Assert.True((await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation)).Failed);
        Assert.Empty(TechEvents(r.H));

        r.Tech.Fail = false;
        await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation);
        await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation);
        Assert.Single(TechEvents(r.H));
    }

    [Fact]
    public async Task D11_FailureCleanup_IsTargeted_UnrelatedPendingChangesAreNotDiscarded()
    {
        var r = NewRig();
        await RunBoth(r, S1, TechnicalStatuses.NeutralConsolidating);

        r.H.Db.AuditLogs.Add(new AuditLog { Source = AuditSources.System, Category = AuditCategories.Automation, Action = AuditActions.Other, EntityType = "t", Summary = "KEEP1" });
        r.Recs.Fail = true;
        await RunBoth(r, S2, TechnicalStatuses.BullishConfirmation);          // recommendation side fails and is cleaned up

        r.H.Db.AuditLogs.Add(new AuditLog { Source = AuditSources.System, Category = AuditCategories.Automation, Action = AuditActions.Other, EntityType = "t", Summary = "KEEP2" });
        r.Recs.Fail = false;
        r.Tech.Fail = true;
        await RunBoth(r, S3, TechnicalStatuses.BullishConfirmation);          // technical side fails and is cleaned up
        await r.H.Db.SaveChangesAsync();

        Assert.Equal(["KEEP1", "KEEP2"], r.H.Db.AuditLogs.Select(p => p.Summary).OrderBy(s => s).ToList());
        Assert.DoesNotContain(r.H.Db.SignalAuditEvents, e => e.Symbol == "STRAY");
        Assert.DoesNotContain(r.H.Db.TechnicalStatusHistories, h => h.Symbol == "STRAY");
    }

    [Fact]
    public async Task D11_CancellationIsNotSwallowedAsAProducerFailure()
    {
        var r = NewRig();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            r.Coordinator.RunAsync(User, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]), new CaptureOptions(IsEodPass: true), cts.Token));
    }

    [Fact]
    public void D11_OverallRunIsPartialSuccess_WhenACaptureFailed()
    {
        var log = new AutomationRunLog { RunId = Guid.NewGuid(), TradingDate = "2026-12-03" };
        log.RefreshStatus = AutomationStatuses.Success;
        log.SnapshotStatus = AutomationStatuses.Success;
        log.RsiStatus = AutomationStatuses.Success;
        log.ErrorStep = "SignalCaptureFailed";
        Assert.Equal(AutomationStatuses.PartialSuccess, EodAutomationOrchestratorService.DeriveOverallStatus(log));
        log.ErrorStep = null;
        Assert.Equal(AutomationStatuses.Success, EodAutomationOrchestratorService.DeriveOverallStatus(log));
    }

    // ── D12: five-session lifecycle on ELVA-like evidence (synthetic; the original saved fixture was not found) ───────

    [Fact]
    public async Task D12_FiveSessionLifecycle_NeutralBearishPersistRecoveryRenewed_NeverCreatesAnExit()
    {
        var h = new Harness([Score("BASE", 10m)]);
        await h.Service.CaptureAsync(User);
        h.FinalActions.ExtraWatchlist.Add(Result("OTHER", "STARTER ENTRY", SignalSources.Watchlist, 10m));   // independent legitimate FINAL ACTION
        FinalActionSnapshotDto S(string status, DateOnly d) => Snap([Watch("ELVA.TO", status, d), Watch("OTHER", TechnicalStatuses.NeutralConsolidating, d)]);
        var sessions = new[] { S1, S2, S3, S4, new DateOnly(2026, 12, 4) };

        Assert.Equal(0, (await Eod(h, S(TechnicalStatuses.NeutralConsolidating, sessions[0]))).Created);         // 1 baseline
        Assert.Empty(TechEvents(h));
        Assert.Equal(1, (await Eod(h, S(TechnicalStatuses.BearishTrendDamage, sessions[1]))).Created);          // 2 event
        var first = Assert.Single(TechEvents(h));
        Assert.Equal(sessions[1], first.ConfirmedSessionDate);
        Assert.Equal(0, (await Eod(h, S(TechnicalStatuses.BearishTrendDamage, sessions[2]))).Created);          // 3 persists
        Assert.Single(TechEvents(h));
        Assert.Equal(1, (await Eod(h, S(TechnicalStatuses.NeutralConsolidating, sessions[3]))).Closed);         // 4 recovery
        Assert.Equal(SignalStatuses.Invalidated, h.Db.SignalAuditEvents.Single(e => e.Id == first.Id).Status);
        Assert.Equal(1, (await Eod(h, S(TechnicalStatuses.BearishTrendDamage, sessions[4]))).Created);          // 5 renewed

        var all = TechEvents(h);
        Assert.Equal(2, all.Count);
        Assert.Equal(first.EpisodeKey, all[0].EpisodeKey);
        Assert.Equal(sessions[4], all[1].ConfirmedSessionDate);

        // The producer wrote no recommendation of any kind; the independent FINAL ACTION pass still produces its own.
        Assert.DoesNotContain(h.Db.SignalAuditEvents, e => e.RecordKind == SignalRecordKinds.Recommendation);
        await h.EodAsync();
        var rec = Assert.Single(h.Db.SignalAuditEvents, e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix));
        Assert.Equal("OTHER", rec.Symbol);
        Assert.Equal(SignalStatuses.Active, rec.Status);
        Assert.All(h.Db.SignalAuditEvents.Where(e => e.RecordKind == SignalRecordKinds.TechnicalEvent), e => Assert.DoesNotContain("EXIT", e.SignalType));
    }

    [Fact]
    public async Task D12_ElvaFirstObservedAlreadyBearish_IsABaseline_NoEvent()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("ELVA.TO", TechnicalStatuses.BearishTrendDamage, S3)]));
        Assert.Empty(TechEvents(h));
        Assert.Single(h.Db.TechnicalStatusHistories);
        await Eod(h, Snap([Watch("ELVA.TO", TechnicalStatuses.BearishTrendDamage, S4)]));
        Assert.Empty(TechEvents(h));                                                 // persistent from baseline: still no event
    }

    // ── D16: an event whose symbol is no longer monitored ───────────────────────────────────────────────────────────

    [Fact]
    public async Task D16_UnmonitoredTechnicalEvent_StaysVisible_IsNotInvalidated_AndIsNotConfirmedCurrent()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        var ev = Assert.Single(TechEvents(h));
        ev.LastValidatedAtUtc = DateTime.UtcNow.AddDays(-10);                        // not confirmed by the latest completed session
        await h.Db.SaveChangesAsync();

        await Eod(h, Snap([Watch("OTHER", TechnicalStatuses.NeutralConsolidating, S3)]));   // AAA is in neither Watchlist nor Portfolio now

        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single(e => e.Id == ev.Id).Status);
        var row = Assert.Single((await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: "TechnicalEvent", Status: "All"))).Items);
        Assert.True(row.RevalidationRequired);
        Assert.Equal("Active", row.Status);
        Assert.Null(row.IsActionable);                                               // never an actionable recommendation

        var s = await h.Service.GetSummaryAsync(User, new SignalsAuditQuery(Status: "All"));
        Assert.Equal(0, s.OpenTechnicalEvents);                                      // not a confirmed-current event
        Assert.Equal(0, s.EntryAdd + s.TrimExit + s.PendingReview + s.PriorityCandidate);
        Assert.Equal(1, (await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: "TechnicalEvent", Status: "RevalidationRequired"))).Total);
        Assert.Equal(0, (await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: "TechnicalEvent", Status: "Active"))).Total);

        // Reintroducing the symbol with the same condition revalidates the same event; no duplicate.
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S4)]));
        Assert.Single(TechEvents(h));
        Assert.Equal(1, (await h.Service.GetSummaryAsync(User, new SignalsAuditQuery(Status: "All"))).OpenTechnicalEvents);
    }

    [Fact]
    public async Task D16_ConfirmedTechnicalEvents_NeverFeedRecommendationKpis()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1), Watch("BBB", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2), Watch("BBB", TechnicalStatuses.BearishTrendDamage, S2)]));

        var s = await h.Service.GetSummaryAsync(User, new SignalsAuditQuery(Status: "All"));
        Assert.Equal(2, TechEvents(h).Count);
        Assert.Equal(0, s.EntryAdd);
        Assert.Equal(0, s.TrimExit);
        Assert.Equal(0, s.PendingReview);
        Assert.Equal(0, s.Actioned);
        Assert.Equal(0, s.PriorityCandidate);
    }
}
