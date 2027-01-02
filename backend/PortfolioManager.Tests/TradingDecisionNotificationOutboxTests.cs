using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionNotificationOutboxTests
{
    [Fact]
    public async Task EquivalentSwingTarget_SuppressesOnlyThePm009Delivery()
    {
        await using var db = Db();
        db.SwingPriceAlerts.Add(new SwingPriceAlert
        {
            OwnerUserId = "owner",
            Account = "TFSA",
            Symbol = "PMX.TO",
            Kind = SwingAlertKinds.Target,
            LevelSource = SwingAlertLevelSources.Target,
            LevelPrice = 50m,
            Currency = "CAD",
            BreachSequence = 1,
            IdempotencyKey = "swing-key",
            TriggerObservedPrice = 50m,
            QuoteTimestampUtc = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc),
            SessionDate = new DateTime(2026, 12, 24),
            CreatedAtUtc = DateTime.UtcNow,
        });
        var monitorEvent = Event(50m);
        await db.SaveChangesAsync();
        db.TradingDecisionMonitorEvents.Add(monitorEvent);
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        var delivery = await service.QueueAsync(monitorEvent, default);
        await db.SaveChangesAsync();

        Assert.NotNull(delivery);
        Assert.Equal(TradingDecisionDeliveryStates.Suppressed, delivery!.Status);
        Assert.StartsWith("CoveredBySwingAlert:", delivery.CoveredBySwingAlert);
        Assert.Single(db.TradingDecisionMonitorEvents);
        Assert.Single(db.SwingPriceAlerts);
    }

    [Fact]
    public async Task DistinctManualEvent_IsShadowPreviewWithRequiredWording()
    {
        await using var db = Db();
        var monitorEvent = Event(48m);
        db.TradingDecisionMonitorEvents.Add(monitorEvent);
        var service = Outbox(db, new TradingDecisionMonitorOptions
        {
            DeliveryMode = TradingDecisionNotificationModes.Shadow,
        });

        var delivery = await service.QueueAsync(monitorEvent, default);
        await db.SaveChangesAsync();

        Assert.Equal(TradingDecisionDeliveryStates.Previewed, delivery!.Status);
        Assert.Contains("MANUAL PLAN REVIEW", delivery.PreviewHtml);
        Assert.Contains("TRIM ON STRENGTH", delivery.PreviewHtml);
        Assert.Contains("Illustrative / unvalidated", delivery.PreviewHtml);
        Assert.Contains("periodic five-minute", delivery.PreviewHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not an authoritative BUY/SELL", delivery.PreviewHtml);
        Assert.Contains("symbol=PMX.TO", delivery.PreviewHtml);
    }

    [Fact]
    public async Task RepeatedQueue_ReturnsTheSameDelivery()
    {
        await using var db = Db();
        var monitorEvent = Event(48m);
        db.TradingDecisionMonitorEvents.Add(monitorEvent);
        await db.SaveChangesAsync();
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        var first = await service.QueueAsync(monitorEvent, default);
        await db.SaveChangesAsync();
        var second = await service.QueueAsync(monitorEvent, default);

        Assert.Same(first, second);
        Assert.Single(db.TradingDecisionNotificationDeliveries);
    }

    [Fact]
    public async Task TechnicalConfirmation_RemainsShadowReviewNotAuthoritativeBuy()
    {
        await using var db = Db();
        var monitorEvent = Event(50m);
        monitorEvent.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        monitorEvent.LevelKind = "Support";
        monitorEvent.Classification = "VerifiedStructural";
        monitorEvent.EventType = TradingDecisionMonitorEventTypes.TechnicalConfirmation;
        monitorEvent.Severity = TradingDecisionEventSeverities.Review;
        monitorEvent.PreviousState = TradingDecisionMonitorStates.ConfirmationPending;
        monitorEvent.CurrentState = TradingDecisionMonitorStates.SupportHeld;
        monitorEvent.ManualPlanId = null;
        monitorEvent.ApplicationFinalAction = "BUY / START";
        monitorEvent.ApplicationFinalActionId = "BUY/START";
        db.TradingDecisionMonitorEvents.Add(monitorEvent);
        var service = Outbox(db, new TradingDecisionMonitorOptions
        {
            DeliveryMode = TradingDecisionNotificationModes.Shadow,
        });

        var delivery = await service.QueueAsync(monitorEvent, default);

        Assert.Equal(TradingDecisionDeliveryStates.Previewed, delivery!.Status);
        Assert.Contains("TECHNICAL CONFIRMATION", delivery.PreviewHtml);
        Assert.Contains("BUY / START", delivery.PreviewHtml);
        Assert.DoesNotContain("AUTHORITATIVE EOD ENTRY", delivery.PreviewHtml);
        Assert.Contains("not a confirmed BUY", delivery.PreviewHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EquivalentTechnicalLevels_ConsolidateIntoOneDelivery()
    {
        await using var db = Db();
        var first = Event(403m);
        first.EventKey = "resistance-one";
        first.IdempotencyKey = "resistance-one";
        first.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        first.LevelKey = "setup-quality:resistance:403";
        first.LevelKind = "ResistanceTarget";
        first.Classification = "VerifiedStructural";
        first.ManualPlanId = null;
        first.ApplicationFinalAction = "BUY WATCH";
        first.ApplicationFinalActionId = "BUY WATCH";
        var second = Event(403m);
        second.EventKey = "resistance-two";
        second.IdempotencyKey = "resistance-two";
        second.SourceType = first.SourceType;
        second.LevelKey = "strategic-quality:resistance:403";
        second.LevelKind = first.LevelKind;
        second.Classification = first.Classification;
        second.ManualPlanId = null;
        second.ApplicationFinalAction = first.ApplicationFinalAction;
        second.ApplicationFinalActionId = first.ApplicationFinalActionId;
        db.TradingDecisionMonitorEvents.AddRange(first, second);
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        var delivery = await service.QueueAsync(first, default);
        var consolidated = await service.QueueAsync(second, default);

        Assert.Same(delivery, consolidated);
        Assert.Single(db.TradingDecisionNotificationDeliveries.Local);
        Assert.Contains("Consolidated evidence", consolidated!.PreviewHtml);
    }

    [Fact]
    public async Task SupportAndRetestAtTheSameAnchor_ConsolidateIntoOneDelivery()
    {
        await using var db = Db();
        var support = Event(114.1539m);
        support.EventKey = "support";
        support.IdempotencyKey = "support";
        support.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        support.LevelKind = "Support";
        support.Classification = "VerifiedStructural";
        support.TriggerDirection = TradingDecisionTriggerDirections.Down;
        support.ManualPlanId = null;
        support.ApplicationFinalAction = "BUY WATCH";
        support.ApplicationFinalActionId = "BUY WATCH";
        var retest = Event(114.1539m);
        retest.EventKey = "retest";
        retest.IdempotencyKey = "retest";
        retest.SourceType = support.SourceType;
        retest.LevelKey = "retest:114.1539";
        retest.LevelKind = "RetestZone";
        retest.Classification = support.Classification;
        retest.TriggerDirection = support.TriggerDirection;
        retest.ManualPlanId = null;
        retest.ApplicationFinalAction = support.ApplicationFinalAction;
        retest.ApplicationFinalActionId = support.ApplicationFinalActionId;
        db.TradingDecisionMonitorEvents.AddRange(support, retest);
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        var delivery = await service.QueueAsync(support, default);
        var consolidated = await service.QueueAsync(retest, default);

        Assert.Same(delivery, consolidated);
        Assert.Single(db.TradingDecisionNotificationDeliveries.Local);
        Assert.Contains("Consolidated evidence", consolidated!.PreviewHtml);
    }

    [Fact]
    public async Task DifferentTechnicalDirections_RemainDistinctAtTheSamePrice()
    {
        await using var db = Db();
        var support = Event(114.1539m);
        support.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        support.LevelKind = "Support";
        support.TriggerDirection = TradingDecisionTriggerDirections.Down;
        support.ManualPlanId = null;
        var resistance = Event(114.1539m);
        resistance.EventKey = "resistance-direction";
        resistance.IdempotencyKey = "resistance-direction";
        resistance.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        resistance.LevelKind = "ResistanceTarget";
        resistance.TriggerDirection = TradingDecisionTriggerDirections.Up;
        resistance.ManualPlanId = null;
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        await service.QueueAsync(support, default);
        await service.QueueAsync(resistance, default);

        Assert.Equal(2, db.TradingDecisionNotificationDeliveries.Local.Count);
    }

    [Fact]
    public async Task EquivalentTechnicalEvent_DeduplicatesAfterServiceRestart()
    {
        await using var db = Db();
        var support = Event(114.1539m);
        support.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        support.LevelKind = "Support";
        support.TriggerDirection = TradingDecisionTriggerDirections.Down;
        support.ManualPlanId = null;
        db.TradingDecisionMonitorEvents.Add(support);
        var first = await Outbox(db, new TradingDecisionMonitorOptions()).QueueAsync(support, default);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var retest = Event(114.1539m);
        retest.EventKey = "retest-after-restart";
        retest.IdempotencyKey = "retest-after-restart";
        retest.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        retest.LevelKind = "RetestZone";
        retest.TriggerDirection = TradingDecisionTriggerDirections.Down;
        retest.ManualPlanId = null;
        db.TradingDecisionMonitorEvents.Add(retest);
        var restartedService = Outbox(db, new TradingDecisionMonitorOptions());
        var second = await restartedService.QueueAsync(retest, default);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first!.DeliveryKey, second!.DeliveryKey);
        Assert.Equal(1, await db.TradingDecisionNotificationDeliveries.CountAsync());
    }

    [Fact]
    public async Task GenuineNewEpisode_RemainsASeparateDelivery()
    {
        await using var db = Db();
        var first = Event(114.1539m);
        first.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        first.LevelKind = "Support";
        first.TriggerDirection = TradingDecisionTriggerDirections.Down;
        first.ManualPlanId = null;
        var second = Event(114.1539m);
        second.EventKey = "new-episode";
        second.IdempotencyKey = "new-episode";
        second.SourceType = first.SourceType;
        second.LevelKind = "Support";
        second.TriggerDirection = first.TriggerDirection;
        second.ManualPlanId = null;
        second.EpisodeKey = "episode-2";
        second.EpisodeSequence = 2;
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        await service.QueueAsync(first, default);
        await service.QueueAsync(second, default);

        Assert.Equal(2, db.TradingDecisionNotificationDeliveries.Local.Count);
    }

    [Fact]
    public async Task AuthoritativeEodAction_ConsolidatesAcrossSupportAndResistance()
    {
        await using var db = Db();
        var support = Event(.246m);
        support.Symbol = "CABA";
        support.Currency = "USD";
        support.Exchange = "Nyse";
        support.EventKey = "eod-support";
        support.IdempotencyKey = "eod-support";
        support.SourceType = TradingDecisionMonitorSourceTypes.Technical;
        support.LevelKind = "Support";
        support.Classification = "VerifiedStructural";
        support.EventType = TradingDecisionMonitorEventTypes.ConfirmedEntry;
        support.Severity = TradingDecisionEventSeverities.Confirmed;
        support.ApplicationFinalAction = "Add / Staged Entry";
        support.ApplicationFinalActionId = "ADD/STAGED ENTRY";
        support.ManualPlanId = null;
        var resistance = Event(1.22m);
        resistance.Symbol = support.Symbol;
        resistance.Currency = support.Currency;
        resistance.Exchange = support.Exchange;
        resistance.EventKey = "eod-resistance";
        resistance.IdempotencyKey = "eod-resistance";
        resistance.SourceType = support.SourceType;
        resistance.LevelKey = "resistance:1.22";
        resistance.LevelKind = "ResistanceTarget";
        resistance.Classification = support.Classification;
        resistance.EventType = support.EventType;
        resistance.Severity = support.Severity;
        resistance.ApplicationFinalAction = support.ApplicationFinalAction;
        resistance.ApplicationFinalActionId = support.ApplicationFinalActionId;
        resistance.ManualPlanId = null;
        db.TradingDecisionMonitorEvents.AddRange(support, resistance);
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        var first = await service.QueueAsync(support, default);
        var second = await service.QueueAsync(resistance, default);

        Assert.Same(first, second);
        Assert.Single(db.TradingDecisionNotificationDeliveries.Local);
        Assert.Contains("Add / Staged Entry", second!.Subject + second.PreviewHtml);
    }

    [Fact]
    public async Task DistinctManualInstruction_RemainsDistinct()
    {
        await using var db = Db();
        var entry = Event(390m);
        entry.LevelKind = "PersonalEntry";
        entry.ManualAction = "Buy only after pullback";
        entry.ManualIntent = "BUY";
        var target = Event(400m);
        target.EventKey = "target-400";
        target.IdempotencyKey = "target-400";
        target.LevelKind = "PersonalTarget";
        target.ManualAction = "Trim at target";
        target.ManualIntent = "TRIM";
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        await service.QueueAsync(entry, default);
        await service.QueueAsync(target, default);

        Assert.Equal(2, db.TradingDecisionNotificationDeliveries.Local.Count);
    }

    [Fact]
    public async Task LiveUncertainOutcome_IsPreservedWithoutBlindRetry()
    {
        await using var db = Db();
        var monitorEvent = Event(48m);
        var delivery = new TradingDecisionNotificationDelivery
        {
            Event = monitorEvent,
            DeliveryKey = "delivery-key",
            Mode = TradingDecisionNotificationModes.Live,
            EventType = monitorEvent.EventType,
            Severity = monitorEvent.Severity,
            Status = TradingDecisionDeliveryStates.Pending,
            Subject = "subject",
            PreviewHtml = "<p>body</p>",
            BodyHash = "hash",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.AddRange(monitorEvent, delivery);
        await db.SaveChangesAsync();
        var sender = new FakeSender(new EmailDispatchResult(
            EmailDispatchOutcomes.Uncertain, "unknown SMTP outcome", 1));
        var service = Outbox(db, new TradingDecisionMonitorOptions
        {
            DeliveryMode = TradingDecisionNotificationModes.Live,
            LiveDeliveryEnabled = true,
        }, sender);

        var sent = await service.DispatchPendingAsync(default);
        await db.Entry(delivery).ReloadAsync();

        Assert.Equal(0, sent);
        Assert.Equal(TradingDecisionDeliveryStates.Uncertain, delivery.Status);
        Assert.Null(delivery.NextAttemptAtUtc);
        Assert.Equal(1, sender.Calls);
    }

    [Fact]
    public async Task LiveKnownFailure_SchedulesBoundedRetry()
    {
        await using var db = Db();
        var monitorEvent = Event(48m);
        var delivery = new TradingDecisionNotificationDelivery
        {
            Event = monitorEvent,
            DeliveryKey = "failed-delivery-key",
            Mode = TradingDecisionNotificationModes.Live,
            EventType = monitorEvent.EventType,
            Severity = monitorEvent.Severity,
            Status = TradingDecisionDeliveryStates.Pending,
            Subject = "subject",
            PreviewHtml = "<p>body</p>",
            BodyHash = "hash",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.AddRange(monitorEvent, delivery);
        await db.SaveChangesAsync();
        var service = Outbox(db, new TradingDecisionMonitorOptions
        {
            DeliveryMode = TradingDecisionNotificationModes.Live,
            LiveDeliveryEnabled = true,
            RetryDelayMinutes = 5,
        }, new FakeSender(new EmailDispatchResult(EmailDispatchOutcomes.Failed, "rejected", 1)));

        await service.DispatchPendingAsync(default);
        await db.Entry(delivery).ReloadAsync();

        Assert.Equal(TradingDecisionDeliveryStates.Failed, delivery.Status);
        Assert.NotNull(delivery.NextAttemptAtUtc);
        Assert.Equal("rejected", delivery.LastError);
    }

    [Fact]
    public async Task ALevelSetBackToAnEarlierValue_QueuesItsOwnDelivery()
    {
        await using var db = Db();
        var first = Event(100m);
        var later = Event(100m);               // same plan, level and sequence, observed by a new state
        later.EventKey = "after-revert";
        later.IdempotencyKey = "after-revert";
        later.EpisodeKey = "state-after-revert";
        var service = Outbox(db, new TradingDecisionMonitorOptions());

        await service.QueueAsync(first, default);
        await service.QueueAsync(later, default);

        Assert.Equal(2, db.TradingDecisionNotificationDeliveries.Local.Count);
    }

    [Fact]
    public async Task InterruptedSend_BecomesUncertain_AndIsNotSentAgain()
    {
        await using var db = Db();
        var monitorEvent = Event(48m);
        var delivery = new TradingDecisionNotificationDelivery
        {
            Event = monitorEvent,
            DeliveryKey = "interrupted-delivery-key",
            Mode = TradingDecisionNotificationModes.Live,
            EventType = monitorEvent.EventType,
            Severity = monitorEvent.Severity,
            Status = TradingDecisionDeliveryStates.Claimed,
            LeaseUntilUtc = DateTime.UtcNow.AddMinutes(-1),
            Subject = "subject",
            PreviewHtml = "<p>body</p>",
            BodyHash = "hash",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.AddRange(monitorEvent, delivery);
        await db.SaveChangesAsync();
        var sender = new FakeSender(new EmailDispatchResult(EmailDispatchOutcomes.Sent, "sent", 1));
        var service = Outbox(db, new TradingDecisionMonitorOptions
        {
            DeliveryMode = TradingDecisionNotificationModes.Live,
            LiveDeliveryEnabled = true,
        }, sender);

        Assert.Equal(0, await service.DispatchPendingAsync(default));
        Assert.Equal(0, await service.DispatchPendingAsync(default));

        Assert.Equal(TradingDecisionDeliveryStates.Uncertain, delivery.Status);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task SampleAlerts_SendThreeClearlyMarkedMessagesWithoutPersistence()
    {
        await using var db = Db();
        var sender = new FakeSender(new EmailDispatchResult(
            EmailDispatchOutcomes.Sent, "sent", 2));
        var service = Outbox(db, new TradingDecisionMonitorOptions(), sender);

        var result = await service.SendSampleAlertsAsync(default);

        Assert.Equal(3, result.Sent);
        Assert.Equal(0, result.Failed);
        Assert.Equal(2, result.RecipientCount);
        Assert.Equal(3, sender.Calls);
        Assert.All(sender.Subjects, subject => Assert.StartsWith("[TEST]", subject));
        Assert.Empty(db.TradingDecisionMonitorEvents);
        Assert.Empty(db.TradingDecisionNotificationDeliveries);
    }

    private static TradingDecisionNotificationOutbox Outbox(
        AppDbContext db, TradingDecisionMonitorOptions options,
        ITradingDecisionEmailSender? sender = null) =>
        new(db, options, sender ?? new FakeSender(new EmailDispatchResult(
            EmailDispatchOutcomes.Sent, "sent", 1)), TimeProvider.System,
            NullLogger<TradingDecisionNotificationOutbox>.Instance);

    private static TradingDecisionMonitorEvent Event(decimal levelPrice) => new()
    {
        EventKey = $"event-{levelPrice}",
        IdempotencyKey = $"idempotency-{levelPrice}",
        UserId = "owner",
        Symbol = "PMX.TO",
        CompanyName = "PMX Company",
        Exchange = "Tsx",
        Currency = "CAD",
        SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
        LevelKey = $"manual:1:target:{levelPrice}",
        LevelKind = "PersonalTarget",
        Classification = "UserEnteredPersonal",
        Label = "My target level",
        LowerPrice = levelPrice,
        UpperPrice = levelPrice,
        AnchorPrice = levelPrice,
        PriceBasis = "Listing",
        TriggerDirection = TradingDecisionTriggerDirections.Up,
        EvidenceSession = new DateOnly(2026, 12, 24),
        PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
        EpisodeKey = "episode",
        EpisodeSequence = 1,
        PreviousState = TradingDecisionMonitorStates.Wait,
        CurrentState = TradingDecisionMonitorStates.ZoneTouched,
        EventType = TradingDecisionMonitorEventTypes.ManualPlanReview,
        Severity = TradingDecisionEventSeverities.Review,
        ObservedPrice = levelPrice,
        QuoteTimestampUtc = new DateTime(2026, 12, 24, 18, 0, 0, DateTimeKind.Utc),
        QuoteFetchedAtUtc = new DateTime(2026, 12, 24, 18, 1, 0, DateTimeKind.Utc),
        ObservedReason = "Observed.",
        ReasonsJson = "[]",
        ApplicationFinalAction = "No app recommendation",
        ManualPlanId = 1,
        ManualIntent = "TRIM",
        ManualAction = "TRIM ON STRENGTH",
        ManualNextCondition = "Review at target",
        ManualNotes = "Illustrative",
        IsIllustrative = true,
        CreatedAtUtc = DateTime.UtcNow,
    };

    private static AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FakeSender(EmailDispatchResult result) : ITradingDecisionEmailSender
    {
        public int Calls { get; private set; }
        public List<string> Subjects { get; } = [];
        public Task<EmailDispatchResult> SendAsync(
            string subject, string htmlBody, CancellationToken ct)
        {
            Calls++;
            Subjects.Add(subject);
            return Task.FromResult(result);
        }
    }
}
