namespace PortfolioManager.Api.Models;

public sealed class TradingDecisionPlan
{
    public long Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string? AnalysisSymbol { get; set; }
    public string? AnalysisMarket { get; set; }
    public string? AnalysisCurrency { get; set; }
    public string IdentityStatus { get; set; } = TradingDecisionIdentityStatuses.Verified;
    public string? IdentityDetail { get; set; }
    public string Role { get; set; } = TradingDecisionPlanRoles.Swing;
    public string Intent { get; set; } = TradingDecisionPlanIntents.Watch;
    public string ManualAction { get; set; } = string.Empty;
    public decimal? EntryPrice { get; set; }
    public string? EntryDirection { get; set; }
    public decimal? TargetPrice { get; set; }
    public string? TargetDirection { get; set; }
    public decimal? StopPrice { get; set; }
    public string? StopDirection { get; set; }
    public string Currency { get; set; } = "CAD";
    public decimal? Percentage { get; set; }
    public decimal? Quantity { get; set; }
    public string? NextCondition { get; set; }
    public string? Notes { get; set; }
    public bool IsIllustrative { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ArchivedAtUtc { get; set; }
    public string? ArchiveReason { get; set; }
    public string? RelationshipKey { get; set; }
    public long? RelatedPlanId { get; set; }
    public TradingDecisionPlan? RelatedPlan { get; set; }
    public decimal? LastQuotePrice { get; set; }
    public decimal? LastQuoteChangePct { get; set; }
    public string? LastQuoteCurrency { get; set; }
    public string? LastQuoteMarketState { get; set; }
    public DateTime? LastQuoteFetchedAtUtc { get; set; }
    public DateTime? LastQuoteProviderAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Guid.NewGuid().ToByteArray();
}

public static class TradingDecisionPlanRoles
{
    public const string Swing = "Swing";
    public const string NonSwing = "Non-Swing";
    public static readonly string[] All = [Swing, NonSwing];
}

public static class TradingDecisionPlanIntents
{
    public const string Buy = "BUY";
    public const string Add = "ADD";
    public const string Sell = "SELL";
    public const string Trim = "TRIM";
    public const string Protect = "PROTECT";
    public const string Watch = "WATCH";
    public static readonly string[] All = [Buy, Add, Sell, Trim, Protect, Watch];
}

public static class TradingDecisionIdentityStatuses
{
    public const string Verified = "Verified";
    public const string NeedsUserInput = "NeedsUserInput";
}
