using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Api.Services;

/// <summary>One existing FINAL ACTION result, read for display. Nothing is evaluated here.</summary>
public sealed record TradingDecisionApplicationRecommendation(
    string Source,
    string? Role,
    string Action,
    string ActionId,
    string Category,
    string? Reason,
    IReadOnlyList<string> ReasonCodes,
    DateTime? EvaluatedAtUtc);

/// <summary>
/// Reads the same holding recommendation the Portfolio page shows: the cached canonical evaluation unless a newer publication
/// changed the action, otherwise the newer of the published portfolio action and the Opportunity scan copy. Never scans, calls
/// a provider or recomputes a FINAL ACTION.
/// </summary>
public static class TradingDecisionApplicationRecommendations
{
    public static IReadOnlyList<TradingDecisionApplicationRecommendation> Holdings(
        string symbol,
        IReadOnlyList<PortfolioSummaryDto> portfolio,
        FinalActionSnapshotDto? cached,
        OpportunityDetailDto? detail,
        bool opportunityOwned)
    {
        var scanCopies = detail?.Decisions
            .Where(d => d.Source == SignalSources.Portfolio)
            .ToList() ?? [];
        // Without any portfolio snapshot the scan copy is the only ownership evidence available.
        if (portfolio.Count == 0)
        {
            var current = cached?.Portfolio.Where(r => SameSymbol(r.Symbol, symbol)).ToList();
            if (current is { Count: > 0 }) return current.Select(FromResult).ToList();
            return opportunityOwned ? scanCopies.Select(FromResult).ToList() : [];
        }

        var result = new List<TradingDecisionApplicationRecommendation>();
        foreach (var lot in portfolio.Where(p => SameSymbol(p.Item.Symbol, symbol) && IsOpenHolding(p.Item)))
        {
            var canonical = cached?.Portfolio.FirstOrDefault(r => r.ItemId == lot.Item.Id);
            if (canonical is not null && !IsSupersededByPublication(canonical, lot.Item))
            {
                result.Add(FromResult(canonical));
                continue;
            }

            var copy = scanCopies.FirstOrDefault(d => d.ItemId == lot.Item.Id)
                ?? scanCopies.FirstOrDefault(d => d.ItemId is null && d.Role == lot.Item.HoldingRole);
            var publishedAt = lot.Item.FinalActionUpdatedAt;
            var usePublished = !string.IsNullOrWhiteSpace(lot.Item.FinalAction)
                && (copy is null || (publishedAt is not null && publishedAt >= (EvaluatedAt(copy) ?? DateTime.MinValue)));
            if (usePublished)
                result.Add(Published(lot.Item, copy));
            else if (copy is not null)
                result.Add(FromResult(copy));
        }
        return result;
    }

    /// <summary>Open, non-manual lot of this listing (the same definition FINAL ACTION uses).</summary>
    public static bool HasOpenLot(IReadOnlyList<PortfolioSummaryDto> portfolio, string symbol) =>
        portfolio.Any(p => SameSymbol(p.Item.Symbol, symbol) && IsOpenHolding(p.Item));

    /// <summary>Watchlist context for a symbol that is not held (used only as context for a personal plan).</summary>
    public static TradingDecisionApplicationRecommendation? Watchlist(
        string symbol, FinalActionSnapshotDto? cached, OpportunityDetailDto? detail)
    {
        var result = cached?.Watchlist.FirstOrDefault(r => SameSymbol(r.Symbol, symbol))
            ?? detail?.Decisions.FirstOrDefault(d => d.Source == SignalSources.Watchlist);
        return result is null ? null : FromResult(result);
    }

    // The cache is per process and lives up to ten minutes; a headless run can publish a newer, different action meanwhile.
    private static bool IsSupersededByPublication(FinalActionResultDto cached, PortfolioItemDto item) =>
        !string.IsNullOrWhiteSpace(item.FinalAction)
        && item.FinalAction != cached.FinalAction
        && item.FinalActionUpdatedAt > EvaluatedAt(cached);

    // The published stamp is an evaluation time. An Awaiting Data copy carries the previous published stamp as its last
    // successful evaluation, so its own attempt time (the scan) decides whether it is newer.
    private static DateTime? EvaluatedAt(FinalActionResultDto copy) =>
        copy.EvaluationState == nameof(EffectiveState.AwaitingData)
            ? copy.EvidenceAsOfUtc
            : copy.LastSuccessfulEvaluationUtc ?? copy.EvidenceAsOfUtc;

    private static bool IsOpenHolding(PortfolioItemDto item) =>
        !item.IsManual && !string.Equals(item.TransactionType, "CLOSE", StringComparison.OrdinalIgnoreCase);

    private static bool SameSymbol(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static TradingDecisionApplicationRecommendation FromResult(FinalActionResultDto r) => new(
        r.Source, r.Role, r.FinalAction, r.FinalActionId, r.Category,
        string.IsNullOrWhiteSpace(r.Reason) ? r.HoverDescription : r.Reason,
        r.ReasonCodes ?? [],
        r.LastSuccessfulEvaluationUtc ?? r.EvidenceAsOfUtc);

    private static TradingDecisionApplicationRecommendation Published(PortfolioItemDto item, FinalActionResultDto? copy)
    {
        var definition = FinalActionCatalog.Describe(item.FinalAction!);
        // The scan copy's explanation applies only when it is about the same action.
        var sameAction = copy is not null && copy.FinalAction == item.FinalAction ? copy : null;
        return new(
            SignalSources.Portfolio, item.HoldingRole, item.FinalAction!, definition.Id, definition.Category,
            sameAction is null ? null : FromResult(sameAction).Reason,
            sameAction?.ReasonCodes ?? [],
            item.FinalActionUpdatedAt);
    }
}
