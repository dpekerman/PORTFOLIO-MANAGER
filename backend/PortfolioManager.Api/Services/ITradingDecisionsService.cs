using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionsService
{
    Task<TradingDecisionsResponse> GetAsync(string userId, CancellationToken ct);
    Task<TradingDecisionsResponse> RefreshQuotesAsync(string userId, CancellationToken ct);
    Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildTechnicalEvidenceAsync(
        string userId, CancellationToken ct);
    Task HideAsync(string userId, string rowKey, CancellationToken ct);
}
