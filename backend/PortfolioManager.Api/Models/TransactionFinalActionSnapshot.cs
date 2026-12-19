namespace PortfolioManager.Api.Models;

/// <summary>
/// Immutable record of the application's FINAL ACTION that was demonstrably available before a closing
/// transaction was executed. Written once per closing transaction and never updated: later EOD runs, Role changes,
/// re-opened positions and transaction corrections do not change it. When no authoritative earlier evaluation can be
/// established the row says so (<see cref="Status"/> = Unavailable) instead of holding an inferred value.
/// </summary>
public class TransactionFinalActionSnapshot
{
    public const string Captured = "Captured";
    public const string Unavailable = "Unavailable";
    public const string AtRecording = "AtRecording";
    public const string HistoricalLink = "HistoricalLink";
    public const string CurrentRuleVersion = "pm003-v1";

    public long Id { get; set; }
    /// <summary>FK-by-convention to PortfolioItems.Id of the CLOSE row. Unique: one snapshot per closing transaction.</summary>
    public int TransactionId { get; set; }
    public string? UserId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public string? AccountType { get; set; }
    /// <summary>Investment Role of the closing transaction when the snapshot was taken.</summary>
    public string? RoleAtTrade { get; set; }
    /// <summary>Execution date as recorded on the transaction. Execution time is not recorded, see <see cref="ExecutionTimeKnown"/>.</summary>
    public DateOnly ExecutionDate { get; set; }
    /// <summary>False for every date-only transaction; evaluations on the execution date are then never accepted.</summary>
    public bool ExecutionTimeKnown { get; set; }
    /// <summary>When the snapshot was written. Distinct from the execution date: a back-dated entry is recorded later.</summary>
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;
    public string CaptureMethod { get; set; } = AtRecording;
    public string RuleVersion { get; set; } = CurrentRuleVersion;

    public string Status { get; set; } = Unavailable;
    /// <summary>Why no recommendation could be attributed (only when <see cref="Status"/> is Unavailable).</summary>
    public string? UnavailableReason { get; set; }

    /// <summary>Canonical Final Action id (without the FA: prefix).</summary>
    public string? FinalActionId { get; set; }
    public string? FinalActionLabel { get; set; }
    /// <summary>When the source evaluation was persisted.</summary>
    public DateTime? EvaluatedAtUtc { get; set; }
    /// <summary>Completed market session the evaluation belongs to.</summary>
    public DateOnly? EvaluationSession { get; set; }
    /// <summary>SignalAuditEvents.Id of the persisted evaluation this value was read from.</summary>
    public long? SourceEventId { get; set; }
    public string? SourceOrigin { get; set; }
}

/// <summary>Read-only projection shown in the Transactions grid.</summary>
public sealed record FinalActionAtTradeDto(
    string Status,
    string? Id,
    string? Label,
    DateTime? EvaluatedAtUtc,
    string? Session,
    string? Role,
    string? Reason,
    bool CorrectedSinceCapture);
