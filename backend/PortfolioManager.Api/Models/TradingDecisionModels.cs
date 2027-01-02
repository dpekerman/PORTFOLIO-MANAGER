using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Models;

public sealed record TradingDecisionSummaryDto(
    int Buys,
    int Exits,
    int ManualPlans,
    int WatchCandidates,
    int Total);

public sealed record TradingDecisionQuoteDto(
    decimal? Price,
    decimal? ChangePct,
    string? Currency,
    string? MarketState,
    DateTime? FetchedAtUtc,
    DateTime? ProviderPriceAtUtc,
    string Freshness,
    string Source);

public sealed record TradingDecisionManagementDto(
    string Source,
    string Label,
    string? Detail,
    string? PolicyVersion);

public sealed record TradingDecisionLevelsDto(
    decimal? Support,
    decimal? Resistance,
    decimal? Entry,
    decimal? Stop,
    decimal? Target,
    decimal? Atr,
    decimal? RewardRisk,
    string? Currency,
    string? TargetSource,
    string EvidenceStatus,
    DateOnly? SupportSession,
    DateOnly? ResistanceSession,
    IReadOnlyList<string> ReasonCodes);

public sealed record TradingDecisionTechnicalLevelDto(
    string LevelKey,
    string Kind,
    string Classification,
    string Label,
    decimal? LowerPrice,
    decimal? UpperPrice,
    decimal? AnchorPrice,
    string? Currency,
    string? SecuritySymbol,
    string PriceBasis,
    decimal? DistanceAbs,
    decimal? DistancePct,
    decimal? DistanceAtr,
    decimal? Atr,
    bool IsDistanceComparable,
    string? DistanceUnavailableReason,
    string Source,
    string? PolicyVersion,
    DateOnly? EvidenceSession,
    DateTime? EvaluatedAtUtc,
    decimal? Quality,
    IReadOnlyList<string> ReasonCodes,
    string? NextCondition,
    string? TriggerDirection = null);

public sealed record TradingDecisionSavedRiskDto(
    string Account,
    decimal? PlannedStop,
    decimal? Target,
    decimal? BrokerStop,
    string? Currency,
    bool BrokerOrderPresent,
    string? BrokerVerification);

public sealed record TradingDecisionDetailsDto(
    string? ActionReason,
    string? CandidateReason,
    IReadOnlyList<string> ActionReasonCodes,
    IReadOnlyList<string> EvidenceReasonCodes,
    IReadOnlyList<TradingDecisionSavedRiskDto> SavedRisk,
    string? EvidenceSource,
    IReadOnlyList<string>? ReasonsFor = null,
    IReadOnlyList<string>? ReasonsAgainst = null,
    IReadOnlyList<string>? ExecutionGaps = null);

public sealed record TradingDecisionIntradayConfirmationDto(
    string State,
    int QualifyingObservationCount,
    int RequiredObservationCount,
    int RequiredElapsedMinutes,
    DateTime? FirstProviderObservationUtc,
    DateTime? LatestProviderObservationUtc,
    decimal? ObservedPrice,
    string Reason);

public sealed record TradingDecisionPersonalConditionDto(
    string State,
    decimal? ObservedPrice,
    DateTime? QuoteTimestampUtc,
    string Reason,
    string? DisplayLabel = null);

public sealed record TradingDecisionRowDto(
    string RowKey,
    string StableIdentity,
    string Source,
    string Category,
    string Symbol,
    string CompanyName,
    string? AnalysisSymbol,
    bool UsesUnderlying,
    string? Role,
    bool Owned,
    string Direction,
    string AppAction,
    string? AppActionId,
    string ActionProvenance,
    string? CandidateAction,
    string? CandidateActionId,
    string? CandidateRole,
    bool CandidateIsActionable,
    TradingDecisionManagementDto? Management,
    TradingDecisionQuoteDto Quote,
    TradingDecisionLevelsDto Levels,
    string? NextCondition,
    DateOnly? ActionEvidenceSession,
    DateTime? ActionEvaluatedAtUtc,
    int? OpportunitySnapshotId,
    DateTime? TechnicalEvidenceAtUtc,
    DateOnly? TechnicalEvidenceSession,
    string Urgency,
    int SortPriority,
    TradingDecisionDetailsDto Details,
    bool HasManualPlan = false,
    string? SystemRowKey = null,
    IReadOnlyList<TradingDecisionPlanDto>? ManualPlans = null,
    string? ApplicationNextCondition = null,
    string? ManualNextCondition = null,
    IReadOnlyList<TradingDecisionTechnicalLevelDto>? TechnicalLevels = null,
    TradingDecisionTechnicalLevelDto? PrimaryTechnicalLevel = null,
    string? TechnicalWatchNextCondition = null,
    string TechnicalEvidenceState = "Unavailable",
    TradingDecisionTechnicalLevelDto? TargetTechnicalLevel = null,
    TradingDecisionTechnicalLevelDto? ResistanceTechnicalLevel = null,
    string DecisionStatus = "WAIT",
    string? ShortNextCondition = null,
    TradingDecisionIntradayConfirmationDto? IntradayConfirmation = null,
    TradingDecisionPersonalConditionDto? PersonalCondition = null,
    HistoricalPriceEvidence? HistoricalRange = null,
    string? StatusSource = null)
{
    /// <summary>False for advisory rows that add no new PM-009 technical monitoring.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TechnicalMonitoringEligible { get; init; } = true;
}

public static class TradingDecisionStatusSources
{
    public const string Technical = "Technical";
    public const string Personal = "Personal";
    public const string Data = "Data";
}

public sealed record TradingDecisionsResponse(
    TradingDecisionSummaryDto Summary,
    IReadOnlyList<TradingDecisionRowDto> Rows,
    DateOnly TradingDate,
    DateTime GeneratedAtUtc,
    bool QuotesRefreshed,
    string ValidationState);

public sealed record HideTradingDecisionRequest(string RowKey);

public sealed record RebuildTradingDecisionTechnicalEvidenceResult(
    int RequestedSymbols,
    int ReusedSymbols,
    int RebuiltSymbols,
    int UnavailableSymbols,
    IReadOnlyList<string> Warnings);

public sealed record TradingDecisionTechnicalEvidenceSnapshotDto(
    string Symbol,
    string? AnalysisSymbol,
    string? AnalysisMarket,
    string? AnalysisCurrency,
    DateOnly EvidenceSession,
    DateTime ComputedAtUtc,
    string Status,
    string EvidenceVersion,
    string InputHash,
    IReadOnlyList<TradingDecisionTechnicalLevelDto> Levels,
    string? ErrorSummary);

public sealed record TradingDecisionPlanDto(
    long Id,
    string Symbol,
    string CompanyName,
    string Role,
    string Intent,
    string ManualAction,
    decimal? EntryPrice,
    decimal? TargetPrice,
    decimal? StopPrice,
    string Currency,
    decimal? Percentage,
    decimal? Quantity,
    string? NextCondition,
    string? Notes,
    bool IsIllustrative,
    bool IsActive,
    string? RelationshipKey,
    long? RelatedPlanId,
    string? AnalysisSymbol,
    string? AnalysisMarket,
    string? AnalysisCurrency,
    string IdentityStatus,
    string? IdentityDetail,
    decimal? LastQuotePrice,
    decimal? LastQuoteChangePct,
    string? LastQuoteCurrency,
    string? LastQuoteMarketState,
    DateTime? LastQuoteFetchedAtUtc,
    DateTime? LastQuoteProviderAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? ArchivedAtUtc,
    string? ArchiveReason,
    string RowVersion,
    decimal? EntryDistancePct = null,
    decimal? TargetDistancePct = null,
    decimal? StopDistancePct = null,
    string? EntryDirection = null,
    string? TargetDirection = null,
    string? StopDirection = null);

public sealed record CreateTradingDecisionPlanRequest(
    string Symbol,
    string Role,
    string Intent,
    string ManualAction,
    decimal? EntryPrice = null,
    decimal? TargetPrice = null,
    decimal? StopPrice = null,
    string? Currency = null,
    decimal? Percentage = null,
    decimal? Quantity = null,
    string? NextCondition = null,
    string? Notes = null,
    bool IsIllustrative = false,
    string? EntryDirection = null,
    string? TargetDirection = null,
    string? StopDirection = null);

public sealed record UpdateTradingDecisionPlanRequest(
    string Role,
    string Intent,
    string ManualAction,
    decimal? EntryPrice,
    decimal? TargetPrice,
    decimal? StopPrice,
    string? Currency,
    decimal? Percentage,
    decimal? Quantity,
    string? NextCondition,
    string? Notes,
    bool IsIllustrative,
    string RowVersion,
    string? EntryDirection = null,
    string? TargetDirection = null,
    string? StopDirection = null);

public sealed record ReplaceTradingDecisionPlanRequest(
    string RowVersion,
    string ArchiveReason,
    CreateTradingDecisionPlanRequest Plan);

public sealed record ArchiveTradingDecisionPlanRequest(string Reason, string RowVersion);
public sealed record RestoreTradingDecisionPlanRequest(string RowVersion);

public sealed record SeedTradingDecisionPlanIssue(string Symbol, string Code, string Message);
public sealed record SeedTradingDecisionPlansResult(
    string UserId,
    int ActiveCount,
    int Created,
    int Unchanged,
    IReadOnlyList<SeedTradingDecisionPlanIssue> Issues);
