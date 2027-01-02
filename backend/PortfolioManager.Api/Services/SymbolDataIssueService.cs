using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

public sealed record SymbolDataIssueDto(
    int Id, string Symbol, string Source, string Reason, string? TradingDate,
    DateTime FirstSeenUtc, DateTime LastSeenUtc, int OccurrenceCount, DateTime? ResolvedAtUtc, DateTime? DismissedAtUtc);

public sealed record SymbolIssueInput(string Symbol, string Reason, string? TradingDate);

public interface ISymbolDataIssueService
{
    /// <summary>
    /// Records the symbols a pass could not evaluate and resolves every earlier issue of the same source that is no longer
    /// reported. Returns the symbols the user chose not to be warned about again.
    /// </summary>
    Task<IReadOnlySet<string>> SyncAsync(string userId, string source, IReadOnlyCollection<SymbolIssueInput> current, CancellationToken ct = default);

    Task<IReadOnlyList<SymbolDataIssueDto>> ListAsync(string userId, bool includeDismissed, bool includeResolved, CancellationToken ct = default);
    Task<bool> DismissAsync(string userId, int id, CancellationToken ct = default);
    Task<bool> RestoreAsync(string userId, int id, CancellationToken ct = default);
}

public sealed class SymbolDataIssueService(AppDbContext db) : ISymbolDataIssueService
{
    public async Task<IReadOnlySet<string>> SyncAsync(string userId, string source, IReadOnlyCollection<SymbolIssueInput> current, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var bySymbol = current
            .GroupBy(c => c.Symbol.Trim().ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.First());
        var existing = await db.SymbolDataIssues
            .Where(i => i.UserId == userId && i.Source == source)
            .ToListAsync(ct);

        foreach (var issue in existing.Where(i => i.ResolvedAtUtc is null && !bySymbol.ContainsKey(i.Symbol)))
        {
            issue.ResolvedAtUtc = now;
            issue.DismissedAtUtc = null; // a recurrence after recovery is new information
        }

        var dismissed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (symbol, input) in bySymbol)
        {
            var reason = input.Reason.Length <= 500 ? input.Reason : input.Reason[..500];
            var issue = existing.FirstOrDefault(i => i.Symbol == symbol);
            if (issue is null)
            {
                db.SymbolDataIssues.Add(new SymbolDataIssue
                {
                    UserId = userId, Symbol = symbol, Source = source, Reason = reason, TradingDate = input.TradingDate,
                    FirstSeenUtc = now, LastSeenUtc = now,
                });
                continue;
            }
            if (issue.ResolvedAtUtc is not null)
            {
                issue.ResolvedAtUtc = null;
                issue.FirstSeenUtc = now;
                issue.OccurrenceCount = 1;
                issue.DismissedAtUtc = null;
            }
            else
            {
                issue.OccurrenceCount++;
            }
            issue.Reason = reason;
            issue.TradingDate = input.TradingDate;
            issue.LastSeenUtc = now;
            if (issue.DismissedAtUtc is not null) dismissed.Add(symbol);
        }
        await db.SaveChangesAsync(ct);
        return dismissed;
    }

    public async Task<IReadOnlyList<SymbolDataIssueDto>> ListAsync(string userId, bool includeDismissed, bool includeResolved, CancellationToken ct = default)
    {
        var query = db.SymbolDataIssues.AsNoTracking().Where(i => i.UserId == userId);
        if (!includeResolved) query = query.Where(i => i.ResolvedAtUtc == null);
        if (!includeDismissed) query = query.Where(i => i.DismissedAtUtc == null);
        var rows = await query.OrderByDescending(i => i.LastSeenUtc).ToListAsync(ct);
        return rows.Select(i => new SymbolDataIssueDto(i.Id, i.Symbol, i.Source, i.Reason, i.TradingDate,
            i.FirstSeenUtc, i.LastSeenUtc, i.OccurrenceCount, i.ResolvedAtUtc, i.DismissedAtUtc)).ToList();
    }

    public Task<bool> DismissAsync(string userId, int id, CancellationToken ct = default) => SetDismissedAsync(userId, id, DateTime.UtcNow, ct);

    public Task<bool> RestoreAsync(string userId, int id, CancellationToken ct = default) => SetDismissedAsync(userId, id, null, ct);

    private async Task<bool> SetDismissedAsync(string userId, int id, DateTime? at, CancellationToken ct)
    {
        var issue = await db.SymbolDataIssues.SingleOrDefaultAsync(i => i.Id == id && i.UserId == userId, ct);
        if (issue is null) return false;
        issue.DismissedAtUtc = at;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
