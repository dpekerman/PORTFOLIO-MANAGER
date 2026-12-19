using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

public sealed record FinalActionTradeContext(string? UserId, string Symbol, string? Role, DateOnly ExecutionDate);

public sealed record FinalActionAttribution(string Status, string? Reason, SignalAuditEvent? Source)
{
    public bool IsCaptured => Status == TransactionFinalActionSnapshot.Captured;
}

/// <summary>
/// Decides which persisted FINAL ACTION evaluation, if any, was demonstrably available before a closing transaction.
/// Pure function over already-persisted Signal Tracker evidence: it never recalculates a recommendation, never reads
/// today's state and prefers "Unavailable" to any inference.
/// </summary>
public static class FinalActionAtTradeResolver
{
    private static readonly string[] ReasonPriority =
        ["RoleUnknown", "RoleMismatch", "NotInEffect", "UnverifiedEvaluation", "UnsupportedOrigin", "EvaluatedAfterTrade"];

    /// <summary>Start of the execution date in Toronto, as UTC. Execution time is unknown, so nothing from that day onward counts.</summary>
    public static DateTime ExecutionDayStartUtc(DateOnly executionDate) =>
        TimeZoneInfo.ConvertTimeToUtc(executionDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), TradingCalendar.TorontoZone());

    public static FinalActionAttribution Resolve(FinalActionTradeContext tx, IEnumerable<SignalAuditEvent> events)
    {
        var symbol = (tx.Symbol ?? string.Empty).Trim();
        var role = (tx.Role ?? string.Empty).Trim();
        var cutoffUtc = ExecutionDayStartUtc(tx.ExecutionDate);

        var candidates = events
            .Where(e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix, StringComparison.Ordinal)
                && string.Equals(e.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.UserId ?? string.Empty, tx.UserId ?? string.Empty, StringComparison.Ordinal))
            .ToList();
        if (candidates.Count == 0) return Unavailable("NoPersistedEvaluation");
        if (role.Length == 0) return Unavailable("RoleUnknown");

        var rejected = new HashSet<string>();
        var accepted = new List<SignalAuditEvent>();
        foreach (var e in candidates)
        {
            var reason = Reject(e, role, tx.ExecutionDate, cutoffUtc);
            if (reason is null) accepted.Add(e); else rejected.Add(reason);
        }

        if (accepted.Count == 0)
            return Unavailable(ReasonPriority.FirstOrDefault(rejected.Contains) ?? "NoPersistedEvaluation");

        var latestSession = accepted.Max(e => e.SignalDate);
        var latest = accepted.Where(e => e.SignalDate == latestSession).ToList();
        if (latest.Select(e => e.SignalType).Distinct(StringComparer.Ordinal).Count() > 1)
            return Unavailable("Ambiguous");

        var source = latest.OrderByDescending(e => e.CapturedAtUtc).ThenByDescending(e => e.Id).First();
        return new FinalActionAttribution(TransactionFinalActionSnapshot.Captured, null, source);
    }

    private static string? Reject(SignalAuditEvent e, string role, DateOnly executionDate, DateTime cutoffUtc)
    {
        if (!string.Equals((e.Role ?? string.Empty).Trim(), role, StringComparison.OrdinalIgnoreCase)) return "RoleMismatch";
        if (e.SignalDate >= executionDate || e.CapturedAtUtc >= cutoffUtc) return "EvaluatedAfterTrade";
        if (e.EligibilityStatus != SignalEligibility.Verified) return "UnverifiedEvaluation";
        if (e.Origin is not (SignalOrigins.Live or SignalOrigins.InitialBaseline)) return "UnsupportedOrigin";
        if (e.EpisodeEndedDate is { } ended && ended < executionDate) return "NotInEffect";
        if (e.StatusChangedAtUtc is { } changed && changed < cutoffUtc
            && e.Status is SignalStatuses.Invalidated or SignalStatuses.Superseded or SignalStatuses.Expired)
            return "NotInEffect";
        return null;
    }

    private static FinalActionAttribution Unavailable(string reason) =>
        new(TransactionFinalActionSnapshot.Unavailable, reason, null);
}

/// <summary>Writes the immutable per-transaction snapshot. Idempotent: an existing snapshot is never changed.</summary>
public static class FinalActionAtTradeCapture
{
    private static bool IsClose(PortfolioItem p) => string.Equals(p.TransactionType, "CLOSE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Stages (does not save) a snapshot for a closing transaction when none exists. Never throws: any failure to read
    /// evidence yields an Unavailable snapshot.
    /// </summary>
    public static async Task<TransactionFinalActionSnapshot?> StageAsync(
        AppDbContext db, PortfolioItem item, string method, DateTime nowUtc, CancellationToken ct,
        string? attributionUserId = null, PortfolioItemDto? publishedBadge = null)
    {
        if (!IsClose(item) || item.CloseDate is null || item.Id == 0 || item.IsManual) return null;
        if (await db.TransactionFinalActionSnapshots.AnyAsync(s => s.TransactionId == item.Id, ct)
            || db.TransactionFinalActionSnapshots.Local.Any(s => s.TransactionId == item.Id)) return null;

        var execution = DateOnly.FromDateTime(item.CloseDate.Value);
        var effectiveUserId = attributionUserId ?? item.UserId;
        FinalActionAttribution result;
        var badge = ResolvePublishedBadge(item, publishedBadge, effectiveUserId, execution);
        if (badge is not null)
        {
            result = new FinalActionAttribution(TransactionFinalActionSnapshot.Captured, null, null);
        }
        else
        {
            try
            {
                var events = await db.SignalAuditEvents.AsNoTracking()
                    .Where(e => e.UserId == (effectiveUserId ?? string.Empty) && e.Symbol == item.Symbol
                        && e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix))
                    .ToListAsync(ct);
                result = FinalActionAtTradeResolver.Resolve(
                    new FinalActionTradeContext(effectiveUserId, item.Symbol, item.HoldingRole, execution), events);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                result = new FinalActionAttribution(TransactionFinalActionSnapshot.Unavailable, "EvidenceReadFailed", null);
            }
        }

        var snapshot = new TransactionFinalActionSnapshot
        {
            TransactionId = item.Id,
            UserId = effectiveUserId,
            Symbol = item.Symbol,
            AccountType = item.AccountType,
            RoleAtTrade = item.HoldingRole,
            ExecutionDate = execution,
            ExecutionTimeKnown = false,
            RecordedAtUtc = nowUtc,
            CaptureMethod = method,
            Status = result.Status,
            UnavailableReason = result.Reason,
        };
        if (badge is not null)
        {
            snapshot.FinalActionId = FinalActionCatalog.CanonicalId(badge.FinalAction!);
            snapshot.FinalActionLabel = badge.FinalAction;
            snapshot.EvaluatedAtUtc = badge.FinalActionUpdatedAt;
            snapshot.EvaluationSession = DateOnly.ParseExact(badge.FinalActionSession!, "yyyy-MM-dd");
            snapshot.SourceOrigin = "PortfolioBadge";
        }
        else if (result.Source is { } src)
        {
            var id = src.SignalType[SignalTypeCatalog.FinalActionPrefix.Length..];
            snapshot.FinalActionId = id;
            snapshot.FinalActionLabel = FinalActionCatalog.Describe(id).Label;
            snapshot.EvaluatedAtUtc = src.CapturedAtUtc;
            snapshot.EvaluationSession = src.SignalDate;
            snapshot.SourceEventId = src.Id;
            snapshot.SourceOrigin = src.Origin;
        }
        db.TransactionFinalActionSnapshots.Add(snapshot);
        return snapshot;
    }

    private static PortfolioItemDto? ResolvePublishedBadge(
        PortfolioItem item, PortfolioItemDto? badge, string? effectiveUserId, DateOnly executionDate)
    {
        if (effectiveUserId is null
            || badge is null
            || badge.Id != item.Id
            || !string.Equals(badge.Symbol, item.Symbol, StringComparison.OrdinalIgnoreCase)
            || !string.Equals((badge.HoldingRole ?? string.Empty).Trim(), (item.HoldingRole ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(badge.FinalAction)
            || badge.FinalActionUpdatedAt is null
            || string.IsNullOrWhiteSpace(badge.FinalActionSession)
            || !DateOnly.TryParseExact(badge.FinalActionSession, "yyyy-MM-dd", out var session)
            || session >= executionDate
            || badge.FinalActionUpdatedAt.Value >= FinalActionAtTradeResolver.ExecutionDayStartUtc(executionDate))
            return null;

        return badge;
    }

    public static FinalActionAtTradeDto ToDto(PortfolioItem item, TransactionFinalActionSnapshot? s)
    {
        if (s is null)
            return new FinalActionAtTradeDto(TransactionFinalActionSnapshot.Unavailable, null, null, null, null, null, "NotCaptured", false);
        var corrected = item.CloseDate is null
            || DateOnly.FromDateTime(item.CloseDate.Value) != s.ExecutionDate
            || !string.Equals(item.Symbol, s.Symbol, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(item.HoldingRole ?? string.Empty, s.RoleAtTrade ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return new FinalActionAtTradeDto(s.Status, s.FinalActionId, s.FinalActionLabel, s.EvaluatedAtUtc,
            s.EvaluationSession?.ToString("yyyy-MM-dd"), s.RoleAtTrade, s.UnavailableReason, corrected);
    }
}

public sealed record FinalActionBackfillResult(int ClosingTransactions, int AlreadyCaptured, int Linked, int Unavailable,
    IReadOnlyDictionary<string, int> UnavailableReasons, bool DryRun);

public interface IFinalActionAtTradeBackfillService
{
    /// <summary>Links existing CLOSE rows without a snapshot to genuinely persisted earlier evaluations. Never overwrites.</summary>
    Task<FinalActionBackfillResult> RunAsync(bool dryRun, CancellationToken ct = default);
}

public sealed class FinalActionAtTradeBackfillService(AppDbContext db) : IFinalActionAtTradeBackfillService
{
    public async Task<FinalActionBackfillResult> RunAsync(bool dryRun, CancellationToken ct = default)
    {
        var closes = await db.PortfolioItems.AsNoTracking()
            .Where(p => p.TransactionType == "CLOSE" && p.CloseDate != null && !p.IsManual)
            .ToListAsync(ct);
        var existing = (await db.TransactionFinalActionSnapshots.AsNoTracking().Select(s => s.TransactionId).ToListAsync(ct)).ToHashSet();
        var allEvents = await db.SignalAuditEvents.AsNoTracking()
            .Where(e => e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix))
            .ToListAsync(ct);
        var byKey = allEvents.GroupBy(e => (e.UserId, e.Symbol.ToUpperInvariant())).ToDictionary(g => g.Key, g => g.ToList());

        int linked = 0, unavailable = 0;
        var reasons = new Dictionary<string, int>();
        var now = DateTime.UtcNow;
        foreach (var p in closes.Where(c => !existing.Contains(c.Id)))
        {
            byKey.TryGetValue((p.UserId ?? string.Empty, p.Symbol.ToUpperInvariant()), out var evs);
            var result = FinalActionAtTradeResolver.Resolve(
                new FinalActionTradeContext(p.UserId, p.Symbol, p.HoldingRole, DateOnly.FromDateTime(p.CloseDate!.Value)),
                evs ?? []);
            if (result.IsCaptured) linked++;
            else { unavailable++; reasons[result.Reason ?? "Unknown"] = reasons.GetValueOrDefault(result.Reason ?? "Unknown") + 1; }
            if (!dryRun) await FinalActionAtTradeCapture.StageAsync(db, p, TransactionFinalActionSnapshot.HistoricalLink, now, ct);
        }
        if (!dryRun) await db.SaveChangesAsync(ct);
        return new FinalActionBackfillResult(closes.Count, closes.Count(c => existing.Contains(c.Id)), linked, unavailable, reasons, dryRun);
    }
}
