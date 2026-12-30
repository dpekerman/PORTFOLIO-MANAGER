using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionsService
{
    Task<TradingDecisionsResponse> GetAsync(string userId, CancellationToken ct);
    Task<TradingDecisionsResponse> GetForMonitoringAsync(string userId, CancellationToken ct) =>
        GetAsync(userId, ct);
    Task<TradingDecisionsResponse> RefreshQuotesAsync(string userId, CancellationToken ct);
    Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildTechnicalEvidenceAsync(
        string userId, CancellationToken ct);
    Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureTechnicalEvidenceAsync(
        string userId, string symbol, CancellationToken ct);
    Task HideAsync(string userId, string rowKey, CancellationToken ct);
}
