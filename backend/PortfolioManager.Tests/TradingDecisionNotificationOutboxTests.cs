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
