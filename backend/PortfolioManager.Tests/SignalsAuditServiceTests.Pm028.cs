using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Tests;

/// <summary>#28 Technical Events (producer, history, lifecycle) and their isolation from recommendations.</summary>
public sealed partial class SignalsAuditServiceTests
{
    private static readonly DateOnly S1 = new(2026, 11, 30);
    private static readonly DateOnly S2 = new(2026, 12, 1);
    private static readonly DateOnly S3 = new(2026, 12, 2);
    private static readonly DateOnly S4 = new(2026, 12, 3);

    private static TechnicalEventProducer Producer(Harness h) => new(h.Db, NullLogger<TechnicalEventProducer>.Instance);

    private static TechnicalStatusDto Tech(string status, DateOnly? session, string freshness = "Fresh") =>
        new(status, TechnicalStatuses.Label(status), 4, $"{status} reason", ["RSI 50"], session, freshness, []);

    private static FinalActionResultDto WithTech(FinalActionResultDto r, string status, DateOnly? session, string freshness = "Fresh") =>
        r with { TechnicalStatus = Tech(status, session, freshness) };

    private static FinalActionSnapshotDto Snap(
        IEnumerable<FinalActionResultDto> watch, IEnumerable<FinalActionResultDto>? portfolio = null, bool passComplete = true) =>
        new(watch.ToList(), (portfolio ?? []).ToList(), DateTime.UtcNow,
            new FinalActionEvaluationMeta(new HashSet<string>(), DateTime.UtcNow, passComplete));

    private static FinalActionResultDto Watch(string symbol, string status, DateOnly session, string freshness = "Fresh") =>
        WithTech(Result(symbol, "WATCH", SignalSources.Watchlist, 20m), status, session, freshness);

    private static FinalActionResultDto Held(string symbol, string status, DateOnly session) =>
        WithTech(Result(symbol, "Hold", SignalSources.Portfolio, 20m), status, session);

    private static Task<TechnicalEventCaptureResult> Eod(Harness h, FinalActionSnapshotDto snap, bool complete = true) =>
        Producer(h).CaptureAsync(User, snap, new CaptureOptions(IsEodPass: true, EvaluationComplete: complete));

    private static List<SignalAuditEvent> TechEvents(Harness h) =>
        h.Db.SignalAuditEvents.Where(e => e.RecordKind == SignalRecordKinds.TechnicalEvent).OrderBy(e => e.Id).ToList();

    [Fact]
    public async Task TechEvents_FirstObservation_IsABaseline_NoSyntheticEvent()
    {
        var h = new Harness([]);
        var r = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S1)]));

        Assert.Equal(1, r.Observed);
        Assert.Equal(0, r.Created);
        Assert.Single(h.Db.TechnicalStatusHistories);
        Assert.Empty(TechEvents(h));
    }

    [Fact]
    public async Task TechEvents_TransitionIntoQualifyingStatus_CreatesOneRoleNeutralEvent_WithConfirmedSession()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        var r = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        Assert.Equal(1, r.Created);
        var ev = Assert.Single(TechEvents(h));
        Assert.Equal(SignalTypeCatalog.BullishConfirmationKey, ev.SignalType);
        Assert.Equal(SignalSources.TechnicalAnalysis, ev.Source);
        Assert.Null(ev.Role);
        Assert.Equal(S2, ev.ConfirmedSessionDate);
        Assert.Equal(S2, ev.SignalDate);
        Assert.Equal(SignalMyActions.NotApplicable, ev.MyAction);
        Assert.Equal(SignalStatuses.Active, ev.Status);
        Assert.NotNull(ev.LastValidatedAtUtc);
        Assert.Contains("previousStatus", ev.ContextJson);
    }

    [Fact]
    public async Task TechEvents_PersistentCondition_ValidatesOnly_NoDailyDuplicates()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BearishTrendDamage, S2)]));
        var first = Assert.Single(TechEvents(h)).LastValidatedAtUtc;

        await Task.Delay(5);
        var r3 = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BearishTrendDamage, S3)]));
        var r4 = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BearishTrendDamage, S4)]));

        Assert.Equal(0, r3.Created + r4.Created);
        var ev = Assert.Single(TechEvents(h));
        Assert.Equal(SignalStatuses.Active, ev.Status);
        Assert.True(ev.LastValidatedAtUtc > first);
        Assert.Equal(4, h.Db.TechnicalStatusHistories.Count());
    }

    [Fact]
    public async Task TechEvents_InvalidatedWhenConditionEnds_AndReconfirmationCreatesANewEpisode_PreservingHistory()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        var r = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)]));
        Assert.Equal(1, r.Closed);
        var first = Assert.Single(TechEvents(h));
        Assert.Equal(SignalStatuses.Invalidated, first.Status);
        Assert.Equal(S3, first.EpisodeEndedDate);

        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S4)]));
        var all = TechEvents(h);
        Assert.Equal(2, all.Count);
        Assert.Equal(S2, all[0].ConfirmedSessionDate);                 // original preserved
        Assert.Equal(S4, all[1].ConfirmedSessionDate);
        Assert.NotEqual(all[0].EpisodeKey, all[1].EpisodeKey);
        Assert.Equal(SignalStatuses.Active, all[1].Status);
    }

    [Fact]
    public async Task TechEvents_OppositeEvent_SupersedesThePreviousOne()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S2)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S3)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BearishTrendDamage, S4)]));

        var all = TechEvents(h);
        Assert.Equal(2, all.Count);
        Assert.Equal(SignalStatuses.Invalidated, all[0].Status);
        Assert.Equal(all[1].Id, all[0].SupersededByEventId);
        Assert.Equal(SignalTypeCatalog.BearishTrendDamageKey, all[1].SignalType);
    }

    [Theory]
    [InlineData(TechnicalStatuses.NeutralConsolidating)]
    [InlineData(TechnicalStatuses.ExtendedPullback)]
    [InlineData(TechnicalStatuses.ReversalDeveloping)]
    public async Task TechEvents_NonQualifyingConditions_NeverCreateEvents(string status)
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BearishTrendDamage, S1)]));
        await Eod(h, Snap([Watch("AAA", status, S2)]));
        Assert.Empty(TechEvents(h));
    }

    [Fact]
    public async Task TechEvents_SymbolInWatchlistAndPortfolio_HasOneObservationAndOneEvent()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)], [Held("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)], [Held("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        Assert.Equal(2, h.Db.TechnicalStatusHistories.Count());
        Assert.Single(TechEvents(h));
    }

    [Fact]
    public async Task TechEvents_SymbolMovesFromWatchlistToPortfolio_KeepsHistoryAndTheActiveEvent()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        var id = Assert.Single(TechEvents(h)).Id;

        await Eod(h, Snap([], [Held("AAA", TechnicalStatuses.BullishConfirmation, S3)]));

        var ev = Assert.Single(TechEvents(h));
        Assert.Equal(id, ev.Id);
        Assert.Equal(SignalStatuses.Active, ev.Status);
        Assert.Equal(3, h.Db.TechnicalStatusHistories.Count(x => x.Symbol == "AAA"));
    }

    [Fact]
    public async Task TechEvents_OlderSessionArrivingLate_DoesNotOverwriteHistoryOrRegressLifecycle()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)]));   // event closed

        var late = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        Assert.Equal(0, late.Observed + late.Created + late.Closed);
        var ev = Assert.Single(TechEvents(h));
        Assert.Equal(SignalStatuses.Invalidated, ev.Status);
        Assert.Equal(3, h.Db.TechnicalStatusHistories.Count());
    }

    [Fact]
    public async Task TechEvents_ConflictingRetryOfARecordedSession_DoesNotOverwriteTheRecordedObservation()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S2)]));    // same session, different answer

        Assert.Equal(TechnicalStatuses.BullishConfirmation, h.Db.TechnicalStatusHistories.Single(x => x.SessionDate == S2).Status);
        Assert.Equal(SignalStatuses.Active, Assert.Single(TechEvents(h)).Status);
    }

    [Fact]
    public async Task TechEvents_IncompleteOrNonEodPass_AdvancesNothingAndInvalidatesNothing()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        var incomplete = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)]), complete: false);
        var metaIncomplete = await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)], passComplete: false));
        var manual = await Producer(h).CaptureAsync(User, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)]), new CaptureOptions(IsEodPass: false));

        Assert.True(incomplete.Skipped && metaIncomplete.Skipped && manual.Skipped);
        Assert.Equal(2, h.Db.TechnicalStatusHistories.Count());
        Assert.Equal(SignalStatuses.Active, Assert.Single(TechEvents(h)).Status);
    }

    [Theory]
    [InlineData(TechnicalStatuses.DataUnavailable, "Fresh")]
    [InlineData(TechnicalStatuses.NeutralConsolidating, "Stale")]
    [InlineData(TechnicalStatuses.NeutralConsolidating, "Missing")]
    public async Task TechEvents_UnavailableOrStaleEvidence_NeitherRecordsNorInvalidates(string status, string freshness)
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        var r = await Eod(h, Snap([Watch("AAA", status, S3, freshness)]));

        Assert.True(r.Skipped);
        Assert.Equal(2, h.Db.TechnicalStatusHistories.Count());
        Assert.Equal(SignalStatuses.Active, Assert.Single(TechEvents(h)).Status);
    }

    [Fact]
    public async Task TechEvents_ReprocessingTheSameSession_IsIdempotent()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        var snap = Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]);
        await Eod(h, snap);
        await Eod(h, snap);
        await Eod(h, snap);

        Assert.Equal(2, h.Db.TechnicalStatusHistories.Count());
        Assert.Single(TechEvents(h));
    }

    [Fact]
    public async Task TechEvents_RecoversAnEventLostToAPartialRun_WithoutDuplicating()
    {
        var h = new Harness([]);
        // History for both sessions was written, but the event was not (a failure between the two writes).
        h.Db.TechnicalStatusHistories.AddRange(
            new TechnicalStatusHistory { UserId = User, Symbol = "AAA", AnalysisSymbol = "AAA", SessionDate = S1, Status = TechnicalStatuses.NeutralConsolidating },
            new TechnicalStatusHistory { UserId = User, Symbol = "AAA", AnalysisSymbol = "AAA", SessionDate = S2, Status = TechnicalStatuses.BullishConfirmation });
        await h.Db.SaveChangesAsync();

        var snap = Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]);
        Assert.Equal(1, (await Eod(h, snap)).Created);
        Assert.Equal(0, (await Eod(h, snap)).Created);
        Assert.Single(TechEvents(h));
    }

    [Fact]
    public async Task TechEvents_ElvaStyleBearishTrendDamage_IsAnEventAndNeverARecommendation()
    {
        var h = new Harness([Score("BASE", 10m)]);
        await h.Service.CaptureAsync(User);
        Hold(h, "ELVA.TO");
        var held = Held("ELVA.TO", TechnicalStatuses.NeutralConsolidating, S1);
        await Eod(h, Snap([], [held]));
        var bearish = Held("ELVA.TO", TechnicalStatuses.BearishTrendDamage, S2);
        await Eod(h, Snap([], [bearish]));

        var ev = Assert.Single(TechEvents(h));
        Assert.Equal(SignalTypeCatalog.BearishTrendDamageKey, ev.SignalType);
        Assert.Equal("Bearish / Trend Damage", SignalTypeCatalog.BearishTrendDamage.Label);
        Assert.DoesNotContain(h.Db.SignalAuditEvents, e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix));
    }

    [Fact]
    public async Task Isolation_RecommendationReconciliationNeverClosesTechnicalEvents_AndViceVersa()
    {
        var h = new Harness([Score("BASE", 10m)]);
        await h.Service.CaptureAsync(User);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));

        h.FinalActions.ExtraWatchlist.Add(Result("AAA", "STARTER ENTRY", SignalSources.Watchlist, 20m));
        await h.EodAsync();
        var rec = h.Db.SignalAuditEvents.Single(e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix));
        Assert.Equal(SignalRecordKinds.Recommendation, rec.RecordKind);

        h.FinalActions.ExtraWatchlist.Clear();               // recommendation ends
        await h.EodAsync();
        Assert.Equal(SignalStatuses.Invalidated, h.Db.SignalAuditEvents.Single(e => e.Id == rec.Id).Status);
        Assert.Equal(SignalStatuses.Active, Assert.Single(TechEvents(h)).Status);   // the event coexists, untouched

        h.FinalActions.ExtraWatchlist.Add(Result("AAA", "STARTER ENTRY", SignalSources.Watchlist, 21m));
        await h.EodAsync();
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S3)]));   // event ends
        Assert.Equal(SignalStatuses.Invalidated, Assert.Single(TechEvents(h)).Status);
        Assert.Equal(SignalStatuses.Active, h.Db.SignalAuditEvents.Single(e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix) && e.EpisodeEndedDate == null).Status);
    }

    [Fact]
    public async Task Enforcement_TechnicalEvent_RejectsMyAction_Dismiss_AndTransactionLinking()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        var ev = Assert.Single(TechEvents(h));
        h.AddTransaction("AAA", "OPEN", S2);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            h.Service.SaveActionAsync(User, ev.Id, new SaveSignalActionRequest(SignalMyActions.Actioned, null, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => h.Service.DismissAsync(User, ev.Id, null));
        Assert.Empty((await h.Service.GetTransactionCandidatesAsync(User, ev.Id))!);

        var stored = h.Db.SignalAuditEvents.Single(e => e.Id == ev.Id);
        Assert.Equal(SignalMyActions.NotApplicable, stored.MyAction);
        Assert.Equal(SignalStatuses.Active, stored.Status);
        Assert.Null(stored.LinkedTransactionId);
    }

    [Fact]
    public async Task Query_RecordKindFilter_SeparatesEventsRecommendationsAndLegacy_AndRejectsUnknownValues()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        var legacy = h.AddEvent("OLD", SignalsAuditService.TorontoToday(), "Core", SignalMyActions.Actioned);
        var rec = h.AddEvent("REC", SignalsAuditService.TorontoToday(), "Core", SignalMyActions.Pending);
        rec.RecordKind = SignalRecordKinds.Recommendation;
        await h.Db.SaveChangesAsync();

        async Task<List<string>> Symbols(string kind) =>
            (await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: kind, IncludeUnaudited: true))).Items.Select(i => i.Symbol).OrderBy(s => s).ToList();

        Assert.Equal(["AAA"], await Symbols("TechnicalEvent"));
        Assert.Equal(["REC"], await Symbols("Recommendation"));
        Assert.Equal(["OLD"], await Symbols("Legacy"));
        Assert.Equal(["AAA", "OLD", "REC"], await Symbols("All"));
        await Assert.ThrowsAsync<ArgumentException>(() => Symbols("Nonsense"));

        var row = (await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: "TechnicalEvent"))).Items.Single();
        Assert.Equal("TechnicalEvent", row.RecordKind);
        Assert.Equal(S2.ToString("yyyy-MM-dd"), row.ConfirmedSessionDate);
        Assert.Equal("N/A", row.MyAction);
        Assert.Null(row.Role);
        Assert.Null((await h.Service.QueryAsync(User, new SignalsAuditQuery(RecordKind: "Legacy"))).Items.Single().RecordKind);

        // Legacy keeps its My Action and still accepts new ones.
        var saved = await h.Service.SaveActionAsync(User, legacy.Id, new SaveSignalActionRequest(SignalMyActions.NotActioned, "kept", null));
        Assert.Equal(SignalMyActions.NotActioned, saved!.MyAction);
    }

    [Fact]
    public async Task Summary_PendingReviewAndEffectiveness_ExcludeTechnicalEvents_ButCountThemSeparately()
    {
        var h = new Harness([]);
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.NeutralConsolidating, S1)]));
        await Eod(h, Snap([Watch("AAA", TechnicalStatuses.BullishConfirmation, S2)]));
        h.AddEvent("OLD", SignalsAuditService.TorontoToday(), "Core", SignalMyActions.Pending);

        var s = await h.Service.GetSummaryAsync(User, new SignalsAuditQuery());
        Assert.Equal(1, s.PendingReview);
        Assert.Equal(1, s.OpenTechnicalEvents);
        Assert.Equal(1, s.OpenLegacy);
        Assert.DoesNotContain(s.Effectiveness, r => r.SignalType.StartsWith(SignalTypeCatalog.TechnicalEventPrefix));
    }

    [Fact]
    public async Task Effectiveness_AggregatesPerRecordKind_AndTechnicalEventsHaveNoSuccessCriteria()
    {
        var h = new Harness([]);
        var start = Day(40);
        foreach (var (symbol, type) in new[] { ("TEV", SignalTypeCatalog.BullishConfirmationKey), ("LEG", SignalTypeCatalog.PriorityCandidateKey) })
        {
            var ev = Eff(h, symbol, start, type: type);
            if (symbol == "TEV") { ev.RecordKind = SignalRecordKinds.TechnicalEvent; ev.Source = SignalSources.TechnicalAnalysis; }
            Rising(h, symbol, start);
        }
        h.Db.SaveChanges();

        var result = await h.Service.GetEffectivenessAsync(User, new SignalEffectivenessQuery("all"));

        var tech = Assert.Single(result.Rows, r => r.RecordKind == SignalRecordKinds.TechnicalEvent);
        Assert.False(tech.DirectionDefined);
        Assert.Null(tech.FavourablePct);
        Assert.Equal(0, tech.FavourableObservations);
        Assert.Null(tech.AdjustedAvg20D);
        Assert.NotNull(tech.RawAvg20D);                                    // objective subsequent performance is still shown
        var legacy = Assert.Single(result.Rows, r => r.RecordKind == SignalRecordKinds.Legacy);
        Assert.True(legacy.DirectionDefined);
        Assert.Equal(100m, legacy.FavourablePct);

        var onlyTech = await h.Service.GetEffectivenessAsync(User, new SignalEffectivenessQuery("all", RecordKind: "TechnicalEvent"));
        Assert.Equal(SignalRecordKinds.TechnicalEvent, Assert.Single(onlyTech.Rows).RecordKind);
    }

    [Fact]
    public void Producer_MapsOnlyConfirmedStatusesToEventTypes()
    {
        Assert.Equal(SignalTypeCatalog.BullishConfirmationKey, TechnicalEventProducer.EventTypeFor(TechnicalStatuses.BullishConfirmation)!.Key);
        Assert.Equal(SignalTypeCatalog.BearishTrendDamageKey, TechnicalEventProducer.EventTypeFor(TechnicalStatuses.BearishTrendDamage)!.Key);
        foreach (var s in new[] { TechnicalStatuses.DataUnavailable, TechnicalStatuses.ExtendedPullback, TechnicalStatuses.NeutralConsolidating, TechnicalStatuses.ReversalDeveloping })
            Assert.Null(TechnicalEventProducer.EventTypeFor(s));
    }
}
