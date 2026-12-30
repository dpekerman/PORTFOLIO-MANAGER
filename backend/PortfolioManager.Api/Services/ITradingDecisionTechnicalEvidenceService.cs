using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionTechnicalEvidenceService
{
    Task<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>> GetLatestAsync(
        string userId, IReadOnlyCollection<string> symbols, CancellationToken ct);

    Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildAsync(
        string userId, IReadOnlyCollection<string> symbols, CancellationToken ct);

    Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureAsync(
        string userId, string symbol, CancellationToken ct);
}
