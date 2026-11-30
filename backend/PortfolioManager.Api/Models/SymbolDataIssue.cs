namespace PortfolioManager.Api.Models;

/// <summary>
/// A per-symbol market-data problem (e.g. Yahoo quote older than the scan). It never fails a run: the symbol keeps its
/// previous recommendation, the issue is logged here, and it resolves itself once the symbol evaluates cleanly again.
/// </summary>
public class SymbolDataIssue
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string Symbol { get; set; } = "";
    /// <summary>Evaluation source that reported the problem, e.g. "FinalAction".</summary>
    public string Source { get; set; } = "FinalAction";
    /// <summary>Evidence health plus reason codes, e.g. "Stale: AWAITING_STALE_DATA/QUOTE_OLDER_THAN_SCAN".</summary>
    public string Reason { get; set; } = "";
    public string? TradingDate { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public int OccurrenceCount { get; set; } = 1;
    /// <summary>Set when a later evaluation succeeded for the symbol.</summary>
    public DateTime? ResolvedAtUtc { get; set; }
    /// <summary>"Do not display again": hidden from the UI and excluded from run warnings until it recovers.</summary>
    public DateTime? DismissedAtUtc { get; set; }
}
