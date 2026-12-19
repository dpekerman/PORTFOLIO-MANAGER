using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Models;

// DTOs for API request/response

public record AddPortfolioItemRequest(
    string Symbol,
    string CompanyName,
    decimal Shares,
    decimal AverageCostBasis,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? DecisionSource = null,
    string? HoldingRole = null,
    string? DecisionSourceClosed = null);

/// <summary>
/// Request to add a manual (non-ticker) position such as Cash, Options, Bonds, etc.
/// Name is stored as Sector; Description as Industry. Shares is always 1.
/// </summary>
public record AddManualPositionRequest(
    string Name,
    string Description,
    decimal AverageCost,
    decimal MarketValue);

public record UpdatePortfolioItemRequest(
    string CompanyName,
    decimal Shares,
    decimal AverageCostBasis,
    string Sector = "",
    string Industry = "",
    bool OverrideSector = false,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? HoldingRole = null,
    string? DecisionSource = null,
    string? DecisionSourceClosed = null);

public record PortfolioItemDto(
    int Id,
    string Symbol,
    string CompanyName,
    decimal Shares,
    decimal AverageCostBasis,
    string Sector,
    string Industry,
    bool SectorIsOverridden,
    bool IsManual,
    decimal? ManualMarketValue,
    DateTime AddedAt,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? HoldingRole = null,
    string? Notes = null,
    string? DecisionSource = null,
    string? DecisionSourceClosed = null,
    string? FinalAction = null,
    string? FinalActionSeverity = null,
    string? FinalActionPriority = null,
    DateTime? FinalActionUpdatedAt = null,
    /// <summary>Completed market session (yyyy-MM-dd) the published Final Action's evidence belongs to.</summary>
    string? FinalActionSession = null,
    /// <summary>Immutable FINAL ACTION AT TRADE of a closing transaction; null on rows that are not closing transactions.</summary>
    FinalActionAtTradeDto? FinalActionAtTrade = null);

/// <summary>Result of PUT /api/portfolio/{id}. NewOpenItem is populated only when the edit was a
/// partial close (TransactionType changed to CLOSE with Shares less than the position's prior
/// Shares) — the remaining shares are auto-split into a new OPEN row so the user never has to
/// manually create it.</summary>
public record UpdatePortfolioItemResponse(PortfolioItemDto Updated, PortfolioItemDto? NewOpenItem);

public record PortfolioSummaryDto(
    PortfolioItemDto Item,
    StockQuote? Quote,
    PriceStructureResult? PriceStructure = null,
    SharedTechnicalFacts? TechnicalFacts = null);

/// <summary>One Portfolio holding's Final Action, computed client-side and pushed after every recompute.</summary>
public record FinalActionSyncItem(int ItemId, string FinalAction, string Severity, string Priority,
    /// <summary>When this symbol was successfully evaluated (not when it was written); null for legacy callers.</summary>
    DateTime? EvaluatedAtUtc = null,
    /// <summary>The completed market session (yyyy-MM-dd) the evaluation's evidence belongs to.</summary>
    string? Session = null);

public record SyncFinalActionsRequest(IReadOnlyList<FinalActionSyncItem> Items);

public sealed record SharedTechnicalFacts(
    string Symbol,
    decimal? Rsi,
    string? MaStructure,
    string? MaCrossState,
    string? MomentumState,
    PriceStructureResult PriceStructure,
    int? BuyScore,
    DateTime CalculatedAt,
    // ── Latest EOD Signal (populated from DailySignals table) ────────────────
    string? LatestEodTradingDate = null,
    DateTime? LatestEodSignalDate = null,
    string? LatestEodSignalState = null,        // "Active" | "Invalidated" | "FollowThrough" | etc.
    string? LatestEodScanType = null,           // "Oversold" | "Overbought"
    decimal? LatestEodRsi = null,
    string? LatestEodTrendShift = null,         // "Bull Turn" | "Bear Turn" | "Stabilizing" | "Bull Turn — Early"
    decimal? LatestEodEntryPrice = null,
    decimal? LatestEodStopLoss = null,
    decimal? LatestEodRiskPercent = null,
    string? LatestEodReversalStrength = null,   // "Low" | "Medium" | "Strong"
    string? LatestEodVolumeState = null,        // "Validated" | "Neutral" | "Low"
    bool LatestEodIsNew = false,                // true if signal created in latest trading session
    bool LatestEodIsInvalidated = false,
    string? AnalysisTicker = null,
    string? AnalysisMarket = null,
    string? AnalysisCurrency = null,
    bool UsesUnderlyingSecurity = false);

// ── Watchlist ──────────────────────────────────────────────────────────────────
public record AddWatchlistItemRequest(string Symbol, string Notes = "", string Role = "Strategic", string WatchlistTier = "Strategic");

public record UpdateWatchlistRoleRequest(string Role);
public record UpdateWatchlistTierRequest(string WatchlistTier);
public record UpdatePortfolioHoldingRoleRequest(string HoldingRole);
public record UpdatePortfolioNotesRequest(string? Notes);

public record WatchlistItemDto(int Id, string Symbol, string Notes, DateTime AddedAt, string Role = "Strategic", bool IsFavorite = false, DateTime? EarningsDate = null, string WatchlistTier = "Strategic");

public record WatchlistSummaryDto(
    WatchlistItemDto Item,
    StockQuote? Quote,
    PriceStructureResult? PriceStructure = null,
    SharedTechnicalFacts? TechnicalFacts = null);

public record UpdateWatchlistFavoriteRequest(bool IsFavorite);
public record UpdateWatchlistNotesRequest(string Notes);
public record UpdateWatchlistEarningsDateRequest(DateTime? EarningsDate);

// ── Security analysis mappings ───────────────────────────────────────────────
public record SecurityAnalysisMappingDto(
    string TradingTicker,
    string AnalysisTicker,
    string AnalysisMarket,
    string AnalysisCurrency,
    bool UsesUnderlyingSecurity,
    UnderlyingResolutionStatus ResolutionStatus,
    SecurityAnalysisMappingSource? MappingSource,
    string? DataError = null);

public record SaveSecurityAnalysisMappingRequest(string UnderlyingTicker, bool UseUnderlyingForAnalysis = true);

// ── Sector / Industry Lists ─────────────────────────────────────────────────────
public record SectorIndustryListsDto(List<string> Sectors, List<string> Industries, List<string>? DecisionSources = null);
public record UpdateSectorIndustryListsRequest(List<string> Sectors, List<string> Industries, List<string>? DecisionSources = null);

/// <summary>Dedicated payload for the Decision Source picklist endpoint.</summary>
public record DecisionSourcesDto(List<string> Items);
public record UpdateDecisionSourcesRequest(List<string> Items);

// ── Cash ─────────────────────────────────────────────────────────────────────
// CashFlowType is required (no default) — see Services.CashFlowTypeRules for the allowed values,
// sign direction, and IsExternalFlow classification.
public record AddCashItemRequest(string Description, decimal Amount, string CashFlowType, string? AccountType = null, DateTime? TransactionDate = null);
public record UpdateCashItemRequest(string Description, decimal Amount, string CashFlowType, string? AccountType = null, DateTime? TransactionDate = null);
public record CashItemDto(int Id, string Description, decimal Amount, DateTime AddedAt, string? AccountType = null, DateTime? TransactionDate = null, string? CashFlowType = null, bool IsExternalFlow = false, DateTime? ModifiedAt = null, string? SourceType = null, int? SourceItemId = null);
/// <summary>Creates the cash row for one trade leg. Amount is a positive magnitude; the server derives
/// CashFlowType (TradePurchase for *Open, TradeProceeds for *Close) and the sign from SourceType.</summary>
public record AddLinkedCashRequest(string SourceType, int SourceItemId, decimal Amount, string? Description = null, string? AccountType = null, DateTime? TransactionDate = null);
/// <summary>One trade leg with no cash-ledger counterpart. Reason: NoCash, or MissingPrice when the leg has no price to size the cash row.</summary>
public record UnlinkedTradeDto(string SourceType, int SourceItemId, string Symbol, string Label, string Quantity, decimal? Price, decimal? Amount, string? AccountType, DateTime TradeDate, string Reason, UnlinkedTradeDiagnosisDto? Diagnosis = null);
/// <summary>Why a trade leg is reported: a plain-English summary, the cash row that was expected, the closest
/// existing cash row (if any) and every individual finding.</summary>
public record UnlinkedTradeDiagnosisDto(string Summary, DateTime TradeRecordedAt, string ExpectedCashFlowType, decimal? ExpectedCashAmount, decimal? AmountTolerance, UnlinkedNearestCashDto? NearestCash, IReadOnlyList<string> Details);
public record UnlinkedNearestCashDto(int Id, string Description, decimal Amount, string? AccountType, DateTime? Date, string? CashFlowType, IReadOnlyList<string> Mismatches);
public record UnlinkedBaselineResultDto(int Added, int AlreadyBaselined);
/// <summary>"Adjust Balance" — user types the desired new total; backend computes the delta and inserts
/// one new ledger row. cashFlowType is required and validated against the delta's sign direction.</summary>
public record AdjustCashBalanceRequest(string AccountType, decimal DesiredNewTotal, string CashFlowType, DateTime? TransactionDate = null);

// ── Options ───────────────────────────────────────────────────────────────────
public record AddOptionItemRequest(
    string UnderlyingTicker,
    string PositionType,
    DateTime ExpirationDate,
    decimal Strike,
    decimal Premium,
    int NumberOfContracts,
    decimal MarketPrice,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? DecisionSource = null);

public record UpdateOptionItemRequest(
    string UnderlyingTicker,
    string PositionType,
    DateTime ExpirationDate,
    decimal Strike,
    decimal Premium,
    int NumberOfContracts,
    decimal MarketPrice,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? DecisionSource = null,
    string? DecisionSourceClosed = null);

public record UpdateOptionNotesRequest(string? Notes);

public record OptionItemDto(
    int Id,
    string UnderlyingTicker,
    string PositionType,
    DateTime ExpirationDate,
    decimal Strike,
    decimal Premium,
    int NumberOfContracts,
    decimal MarketPrice,
    DateTime AddedAt,
    string? TransactionType = null,
    string? AccountType = null,
    DateTime? OpenDate = null,
    DateTime? CloseDate = null,
    decimal? ClosingPrice = null,
    string? Notes = null,
    string? DecisionSource = null,
    string? DecisionSourceClosed = null);

/// <summary>Technical indicators for the underlying ticker, used by the frontend option state engine.</summary>
public record OptionTechnicalDataDto(
    string Symbol,
    decimal CurrentPrice,
    decimal PreviousClose,
    decimal YesterdayHigh,
    decimal YesterdayLow,
    decimal Rsi14,
    decimal RsiSignal9,
    bool RsiSignalAvailable,
    decimal Sma20,
    decimal Sma50,
    decimal Ema21,
    decimal Atr14,
    decimal BollingerUpper,
    decimal BollingerLower);

// ── Backup / Restore ───────────────────────────────────────────────────────────

/// <summary>Single watchlist item in a backup export.</summary>
public record WatchlistBackupItem(string Symbol, string Notes, string Role, DateTime AddedAt, DateTime? EarningsDate = null);
/// <summary>Restore request: clears existing watchlist and inserts all provided items.</summary>
public record RestoreWatchlistRequest(List<WatchlistBackupItem> Items);

/// <summary>Single cash item in a backup export.</summary>
public record CashBackupItem(string Description, decimal Amount, DateTime AddedAt);
/// <summary>Restore request: clears existing cash items and inserts all provided items.</summary>
public record RestoreCashRequest(List<CashBackupItem> Items);

/// <summary>Single option item in a backup export.</summary>
public record OptionBackupItem(
    string UnderlyingTicker,
    string PositionType,
    DateTime ExpirationDate,
    decimal Strike,
    decimal Premium,
    int NumberOfContracts,
    decimal MarketPrice,
    string? TransactionType,
    string? AccountType,
    DateTime? OpenDate,
    DateTime? CloseDate,
    decimal? ClosingPrice,
    string? Notes,
    DateTime AddedAt);
/// <summary>Restore request: clears existing options and inserts all provided items.</summary>
public record RestoreOptionsRequest(List<OptionBackupItem> Items);

/// <summary>Single portfolio item in a backup export.</summary>
public record PortfolioBackupItem(
    string Symbol,
    string CompanyName,
    decimal Shares,
    decimal AverageCostBasis,
    string Sector,
    string Industry,
    bool SectorIsOverridden,
    bool IsManual,
    decimal? ManualMarketValue,
    string? TransactionType,
    string? AccountType,
    DateTime? OpenDate,
    DateTime? CloseDate,
    decimal? ClosingPrice,
    string? HoldingRole,
    string? Notes,
    DateTime AddedAt);
/// <summary>Restore request: clears existing portfolio items and inserts all provided items.</summary>
public record RestorePortfolioRequest(List<PortfolioBackupItem> Items);

// ── Allocation & Risk Management ────────────────────────────────────────────────
public record AllocationRiskTargetDto(int Id, string Role, decimal TargetPct, int DisplayOrder);
public record AllocationSectorTargetDto(int Id, string Sector, decimal TargetPct, int DisplayOrder);
public record SinglePositionLimitDto(int Id, string Role, decimal TargetPct, int DisplayOrder);

public record UpsertAllocationRiskTargetRequest(string Role, decimal TargetPct);
public record UpsertAllocationSectorTargetRequest(string Sector, decimal TargetPct);
public record UpsertSinglePositionLimitRequest(string Role, decimal TargetPct);

public record AllocationRiskConfigDto(
    List<AllocationRiskTargetDto> RiskTargets,
    List<AllocationSectorTargetDto> SectorTargets,
    List<SinglePositionLimitDto> PositionLimits);

