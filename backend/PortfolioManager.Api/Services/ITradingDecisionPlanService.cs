using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionPlanService
{
    Task<IReadOnlyList<TradingDecisionPlanDto>> GetActiveAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<TradingDecisionPlanDto>> GetArchivedAsync(string userId, CancellationToken ct);
    Task<TradingDecisionPlanDto> CreateAsync(string userId, CreateTradingDecisionPlanRequest request, CancellationToken ct);
    Task<TradingDecisionPlanDto> UpdateAsync(string userId, long id, UpdateTradingDecisionPlanRequest request, CancellationToken ct);
    Task<TradingDecisionPlanDto> ReplaceAsync(
        string userId, long id, ReplaceTradingDecisionPlanRequest request, CancellationToken ct);
    Task ArchiveAsync(string userId, long id, ArchiveTradingDecisionPlanRequest request, CancellationToken ct);
    Task<TradingDecisionPlanDto> RestoreAsync(string userId, long id, RestoreTradingDecisionPlanRequest request, CancellationToken ct);
    Task<SeedTradingDecisionPlansResult> ReconcileApprovedAsync(string userId, CancellationToken ct);
    Task UpdateQuoteSnapshotsAsync(
        string userId, IReadOnlyDictionary<string, StockQuote> quotes, DateTime fetchedAtUtc, CancellationToken ct);
}
