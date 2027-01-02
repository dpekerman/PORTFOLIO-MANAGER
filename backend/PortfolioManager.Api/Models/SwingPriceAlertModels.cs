namespace PortfolioManager.Api.Models;

/// <summary>
/// One logical STOP or TARGET breach of an open Swing position. A price alert is an observation, never evidence
/// of a broker execution. Identity (<see cref="IdempotencyKey"/>) covers owner, account, listing, trade episode, kind,
/// level source, level price and breach sequence, so a restart or a concurrent run can never create a second row.
/// </summary>
public class SwingPriceAlert
{
    public long Id { get; set; }
    public string OwnerUserId { get; set; } = string.Empty;
    public string Account { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public Guid? TradeEpisodeId { get; set; }
    /// <summary>Stop | Target</summary>
    public string Kind { get; set; } = SwingAlertKinds.Stop;
    /// <summary>Planned | Broker | Target</summary>
    public string LevelSource { get; set; } = SwingAlertLevelSources.Planned;
    public decimal LevelPrice { get; set; }
    public string Currency { get; set; } = string.Empty;
    /// <summary>Increments only after a verified recovery, so a re-arm gets a fresh idempotency key.</summary>
    public int BreachSequence { get; set; } = 1;
    public string IdempotencyKey { get; set; } = string.Empty;

    public decimal TriggerObservedPrice { get; set; }
    public DateTime QuoteTimestampUtc { get; set; }
    /// <summary>Exchange session date (date part only) of the triggering observation.</summary>
    public DateTime SessionDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Pending | Sent | RetryRequired (immediate alert delivery).</summary>
    public string DeliveryState { get; set; } = SwingAlertDeliveryStates.Pending;
    public int AttemptCount { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public string? LastError { get; set; }

    /// <summary>Active | Resolved</summary>
    public string Status { get; set; } = SwingAlertStatuses.Active;
    public DateTime? ResolvedAtUtc { get; set; }
    /// <summary>Action | Closed | Recovered | LevelChanged</summary>
    public string? ResolutionReason { get; set; }
    /// <summary>A valid fresh price was seen back on the safe side of the level; the next breach re-arms with a new sequence.</summary>
    public DateTime? RecoveryVerifiedAtUtc { get; set; }

    public DateTime? EodReminderSession { get; set; }
    public string? EodReminderState { get; set; }
    public int EodReminderAttempts { get; set; }
    public DateTime? EodReminderSentAtUtc { get; set; }
}

/// <summary>One executed intraday monitoring check, so a missing or degraded check is never read as "healthy".</summary>
public class SwingAlertCheckRun
{
    public long Id { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public string TradingDate { get; set; } = string.Empty;
    /// <summary>Healthy | Degraded | QuotesUnavailable | Failed</summary>
    public string Status { get; set; } = SwingCheckStatuses.Healthy;
    public int PositionsMonitored { get; set; }
    public int UsableQuotes { get; set; }
    public int AlertsRaised { get; set; }
    public int DeliveryFailures { get; set; }
    public string? Detail { get; set; }
}

/// <summary>
/// Persisted provider-timestamp progression per traded listing (survives restarts). Lets a delayed feed be trusted only
/// while its provider timestamp is observed advancing, and accumulates actual quote age for latency reporting.
/// </summary>
public class SwingQuoteObservation
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime LastProviderTimestampUtc { get; set; }
    /// <summary>When a check last saw the provider timestamp move forward (null until a second distinct timestamp is seen).</summary>
    public DateTime? LastAdvancedAtUtc { get; set; }
    public DateTime LastObservedAtUtc { get; set; }
    public int Samples { get; set; }
    public long AgeSumSeconds { get; set; }
    public int MaxAgeSeconds { get; set; }
    public int LastAgeSeconds { get; set; }
}

public static class SwingAlertKinds
{
    public const string Stop = "Stop";
    public const string Target = "Target";
}

public static class SwingAlertLevelSources
{
    public const string Planned = "Planned";
    public const string Broker = "Broker";
    public const string Target = "Target";
}

public static class SwingAlertDeliveryStates
{
    public const string Pending = "Pending";
    public const string Sent = "Sent";
    public const string RetryRequired = "RetryRequired";
}

public static class SwingAlertStatuses
{
    public const string Active = "Active";
    public const string Resolved = "Resolved";
}

public static class SwingAlertResolutions
{
    public const string Action = "Action";
    public const string Closed = "Closed";
    public const string Recovered = "Recovered";
    public const string LevelChanged = "LevelChanged";
}

public static class SwingCheckStatuses
{
    public const string Healthy = "Healthy";
    public const string Degraded = "Degraded";
    public const string QuotesUnavailable = "QuotesUnavailable";
    public const string Failed = "Failed";
}
