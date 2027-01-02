using System.Text.Json;
using System.Text.Json.Serialization;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Models;

public sealed class TradingDecisionMonitorState
{
    public long Id { get; set; }
    public string MonitorKey { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string Exchange { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public string LevelKey { get; set; } = string.Empty;
    public string LevelKind { get; set; } = string.Empty;
    public string Classification { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal LowerPrice { get; set; }
    public decimal UpperPrice { get; set; }
    public decimal AnchorPrice { get; set; }
    public string PriceBasis { get; set; } = string.Empty;
    public decimal? Atr { get; set; }
    public string TriggerDirection { get; set; } = string.Empty;
    public DateOnly EvidenceSession { get; set; }
    public string PolicyVersion { get; set; } = string.Empty;
    public string EpisodeKey { get; set; } = string.Empty;
    public int EpisodeSequence { get; set; } = 1;
    public string PreviousState { get; set; } = TradingDecisionMonitorStates.Wait;
    public string CurrentState { get; set; } = TradingDecisionMonitorStates.Wait;
    public DateTime? StateEnteredAtUtc { get; set; }
    public DateTime? FirstTouchedAtUtc { get; set; }
    public DateTime? FirstCrossedAtUtc { get; set; }
    public decimal? LastObservedPrice { get; set; }
    public DateTime? LastQuoteTimestampUtc { get; set; }
    public DateTime? LastProcessedAtUtc { get; set; }
    public string? LastEventKey { get; set; }
    public string? ApplicationFinalAction { get; set; }
    public string? ApplicationFinalActionId { get; set; }
    public long? ManualPlanId { get; set; }
    public string? ManualIntent { get; set; }
    public string? ManualAction { get; set; }
    public string? ManualNextCondition { get; set; }
    public string? ManualNotes { get; set; }
    public bool IsIllustrative { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class TradingDecisionMonitorEvent
{
    public long Id { get; set; }
    public string EventKey { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string Exchange { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty;
    public string LevelKey { get; set; } = string.Empty;
    public string LevelKind { get; set; } = string.Empty;
    public string Classification { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public decimal LowerPrice { get; set; }
    public decimal UpperPrice { get; set; }
    public decimal AnchorPrice { get; set; }
    public string PriceBasis { get; set; } = string.Empty;
    public decimal? Atr { get; set; }
    public string TriggerDirection { get; set; } = string.Empty;
    public DateOnly EvidenceSession { get; set; }
    public string PolicyVersion { get; set; } = string.Empty;
    public string EpisodeKey { get; set; } = string.Empty;
    public int EpisodeSequence { get; set; }
    public string PreviousState { get; set; } = string.Empty;
    public string CurrentState { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public decimal ObservedPrice { get; set; }
    public DateTime QuoteTimestampUtc { get; set; }
    public DateTime QuoteFetchedAtUtc { get; set; }
    public string ObservedReason { get; set; } = string.Empty;
    public string ReasonsJson { get; set; } = "[]";
    public string? ApplicationFinalAction { get; set; }
    public string? ApplicationFinalActionId { get; set; }
    public long? ManualPlanId { get; set; }
    public string? ManualIntent { get; set; }
    public string? ManualAction { get; set; }
    public string? ManualNextCondition { get; set; }
    public string? ManualNotes { get; set; }
    public bool IsIllustrative { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class TradingDecisionMonitorRun
{
    public long Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateOnly TradingDate { get; set; }
    public string Status { get; set; } = TradingDecisionMonitorRunStatuses.Healthy;
    public int SymbolsRequested { get; set; }
    public int UsableQuotes { get; set; }
    public int StatesEvaluated { get; set; }
    public int TransitionsCreated { get; set; }
    public int EventsCreated { get; set; }
    public int DeliveriesCreated { get; set; }
    public int SuppressedAmbiguousDirections { get; set; }
    public string? Detail { get; set; }
}

public sealed class TradingDecisionNotificationDelivery
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public string DeliveryKey { get; set; } = string.Empty;
    public string Mode { get; set; } = TradingDecisionNotificationModes.Shadow;
    public string EventType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = TradingDecisionDeliveryStates.Pending;
    public string Subject { get; set; } = string.Empty;
    public string PreviewHtml { get; set; } = string.Empty;
    public string BodyHash { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public string? ProviderMessageId { get; set; }
    public string? CoveredBySwingAlert { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public TradingDecisionMonitorEvent Event { get; set; } = null!;
}

public sealed class TradingDecisionMonitorOptions
{
    public bool Enabled { get; set; }
    public string DeliveryMode { get; set; } = TradingDecisionNotificationModes.Shadow;
    public bool LiveDeliveryEnabled { get; set; }
    public decimal ApproachAtrMultiple { get; set; } = 0.50m;
    public decimal ConfirmationAtrMultiple { get; set; } = 0.10m;
    public decimal RearmAtrMultiple { get; set; } = 0.25m;
    /// <summary>How far price must recover past a personal level before it can trigger again.</summary>
    public decimal PersonalRearmBufferPercent { get; set; } = 0.5m;
    public int MaxQuoteAgeMinutes { get; set; } = 10;
    public int MaxDeliveryAttempts { get; set; } = 5;
    public int RetryDelayMinutes { get; set; } = 5;
    public string? FrontendBaseUrl { get; set; }

    private static readonly string ConfigFilePath =
        RuntimeStatePaths.Resolve("trading-decision-monitor-config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void LoadFromFile()
    {
        if (!File.Exists(ConfigFilePath))
            return;
        var json = File.ReadAllText(ConfigFilePath);
        var stored = JsonSerializer.Deserialize<TradingDecisionMonitorOptionsFile>(
            json, JsonOptions)
            ?? throw new InvalidOperationException(
                "Trading decision monitor configuration file is invalid.");
        Enabled = stored.Enabled;
        DeliveryMode = TradingDecisionNotificationModes.Shadow;
        LiveDeliveryEnabled = false;
        ApproachAtrMultiple = stored.ApproachAtrMultiple;
        ConfirmationAtrMultiple = stored.ConfirmationAtrMultiple;
        RearmAtrMultiple = stored.RearmAtrMultiple;
        PersonalRearmBufferPercent = stored.PersonalRearmBufferPercent ?? PersonalRearmBufferPercent;
        MaxQuoteAgeMinutes = stored.MaxQuoteAgeMinutes;
        MaxDeliveryAttempts = stored.MaxDeliveryAttempts;
        RetryDelayMinutes = stored.RetryDelayMinutes;
        FrontendBaseUrl = stored.FrontendBaseUrl ?? FrontendBaseUrl;
    }

    public void SaveToFile()
    {
        var directory = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var stored = new TradingDecisionMonitorOptionsFile
        {
            Enabled = Enabled,
            ApproachAtrMultiple = ApproachAtrMultiple,
            ConfirmationAtrMultiple = ConfirmationAtrMultiple,
            RearmAtrMultiple = RearmAtrMultiple,
            PersonalRearmBufferPercent = PersonalRearmBufferPercent,
            MaxQuoteAgeMinutes = MaxQuoteAgeMinutes,
            MaxDeliveryAttempts = MaxDeliveryAttempts,
            RetryDelayMinutes = RetryDelayMinutes,
            FrontendBaseUrl = FrontendBaseUrl,
        };
        File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(stored, JsonOptions));
    }

    private sealed class TradingDecisionMonitorOptionsFile
    {
        public bool Enabled { get; set; }
        public decimal ApproachAtrMultiple { get; set; } = 0.50m;
        public decimal ConfirmationAtrMultiple { get; set; } = 0.10m;
        public decimal RearmAtrMultiple { get; set; } = 0.25m;
        // Absent in files saved before this setting existed; keep the appsettings or default value then.
        public decimal? PersonalRearmBufferPercent { get; set; }
        public int MaxQuoteAgeMinutes { get; set; } = 10;
        public int MaxDeliveryAttempts { get; set; } = 5;
        public int RetryDelayMinutes { get; set; } = 5;
        public string? FrontendBaseUrl { get; set; }
    }
}

public sealed record TradingDecisionMonitorTarget(
    string UserId,
    string Symbol,
    string CompanyName,
    string Exchange,
    string Currency,
    string SourceType,
    string LevelKey,
    string LevelKind,
    string Classification,
    string Label,
    decimal LowerPrice,
    decimal UpperPrice,
    decimal AnchorPrice,
    string PriceBasis,
    decimal? Atr,
    string? TriggerDirection,
    DateOnly EvidenceSession,
    string PolicyVersion,
    string? ApplicationFinalAction,
    string? ApplicationFinalActionId,
    long? ManualPlanId,
    string? ManualIntent,
    string? ManualAction,
    string? ManualNextCondition,
    string? ManualNotes,
    bool IsIllustrative);

public sealed record TradingDecisionMonitorRunResult(
    int SymbolsRequested,
    int UsableQuotes,
    int StatesEvaluated,
    int TransitionsCreated,
    int EventsCreated,
    int DeliveriesCreated,
    int AmbiguousDirections,
    IReadOnlyList<string> Warnings);

public sealed record TradingDecisionTransitionResult(
    string PreviousState,
    string CurrentState,
    string? EventType,
    string? Severity,
    string Reason,
    bool ShouldPersistEvent,
    bool Rearmed = false,
    bool IsQualifyingObservation = false,
    bool ResetConfirmation = false);

public static class TradingDecisionMonitorStates
{
    public const string Wait = "WAIT";
    public const string Approaching = "APPROACHING";
    public const string ConditionSatisfied = "CONDITION_SATISFIED";
    public const string ZoneTouched = "ZONE_TOUCHED";
    public const string SupportTest = "SUPPORT_TEST";
    public const string BreakoutTest = "BREAKOUT_TEST";
    public const string ConfirmationPending = "CONFIRMATION_PENDING";
    public const string SupportHeld = "SUPPORT_HELD";
    public const string BreakoutHeld = "BREAKOUT_HELD";
    public const string SetupFailed = "SETUP_FAILED";
    public const string Invalidated = "INVALIDATED";
}

public static class TradingDecisionTriggerDirections
{
    public const string Up = "Up";
    public const string Down = "Down";
}

public static class TradingDecisionMonitorEventTypes
{
    public const string TechnicalReview = "TECHNICAL REVIEW";
    public const string ManualPlanReview = "MANUAL PLAN REVIEW";
    public const string TechnicalInvalidation = "TECHNICAL INVALIDATION";
    public const string TechnicalConfirmation = "TECHNICAL CONFIRMATION";
    public const string ConfirmedEntry = "AUTHORITATIVE EOD ENTRY";
}

public static class TradingDecisionEventSeverities
{
    public const string Review = "REVIEW";
    public const string Confirmed = "CONFIRMED";
    public const string High = "HIGH";
}

public static class TradingDecisionNotificationModes
{
    public const string Shadow = "Shadow";
    public const string Live = "Live";
}

public static class TradingDecisionDeliveryStates
{
    public const string Pending = "Pending";
    public const string Previewed = "Previewed";
    public const string Claimed = "Claimed";
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Uncertain = "Uncertain";
    public const string Suppressed = "Suppressed";
}

public static class TradingDecisionMonitorRunStatuses
{
    public const string Healthy = "Healthy";
    public const string Degraded = "Degraded";
    public const string QuotesUnavailable = "QuotesUnavailable";
    public const string Failed = "Failed";
}

public sealed record EmailDispatchResult(
    string Outcome,
    string? Message,
    int RecipientCount,
    string? ProviderMessageId = null);

public static class EmailDispatchOutcomes
{
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Uncertain = "Uncertain";
}

public sealed record TradingDecisionAlertTestResult(
    int Sent,
    int Failed,
    int RecipientCount,
    string? Error = null);
