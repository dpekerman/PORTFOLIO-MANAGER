using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

public sealed record OpenDecisionDto(
    long Id,
    string Symbol,
    string Context,          // Holding | Watchlist
    string? Role,
    string ActionLabel,
    string ActionId,
    string Bucket,           // EntryAdd | TrimExit | RiskReview
    string Urgency,          // Urgent | High | Normal
    string? Rationale,
    string Evidence,
    string SignalDate,
    DateTime? LastValidatedAtUtc,
    bool IsStale,
    string Status,
    string MyAction,
    decimal SignalPrice,
    string Origin,
    /// <summary>CurrentValid | PriorSessionValid | AwaitingData | Evaluating | HistoricalWarning (see <see cref="EffectiveState"/>).</summary>
    string? EffectiveState = null,
    /// <summary>Completed trading sessions since the recommendation was last validated.</summary>
    int? AgeTradingDays = null,
    bool IsHistoricalWarning = false,
    IReadOnlyList<string>? ReasonCodes = null,
    /// <summary>When the recommendation first appeared; never moved by revalidation.</summary>
    DateTime? CreatedAtUtc = null,
    string? TechnicalContextJson = null);

public sealed record ActionSummaryDto(int EntryAdd, int TrimExit, int RiskReview, int TotalOpen, DateTime AsOfUtc, DateTime? LastValidatedAtUtc,
    /// <summary>Recommendations without usable evidence right now. Never part of the actionable counts or <c>TotalOpen</c>.</summary>
    int AwaitingData = 0,
    /// <summary>Confirmed risk events kept visible as unresolved historical warnings. Not counted as actionable.</summary>
    int HistoricalWarnings = 0);

/// <summary>
/// How far the current numbers can be trusted. <c>Validated</c>: the latest EOD evaluation completed and nothing
/// awaits revalidation. <c>Pending</c>: recommendations exist that no complete evaluation has confirmed yet (or none
/// has run since tracking started). <c>Unavailable</c>: the latest evaluation failed or is incomplete, or the last
/// complete one is stale. Only <c>Validated</c> may be presented as "nothing to do".
/// </summary>
public sealed record ValidationStatusDto(
    string State,
    DateTime? LastCompleteEvaluationUtc,
    DateTime? LastAttemptUtc,
    int PendingCount);

public sealed record OpenDecisionsResponse(ActionSummaryDto Summary, IReadOnlyList<OpenDecisionDto> Items, ValidationStatusDto Validation,
    /// <summary>Awaiting Data and historical-warning rows: listed so nothing is silently hidden, but never counted.</summary>
    IReadOnlyList<OpenDecisionDto>? NotActionable = null);

public interface IOpenDecisionsService
{
    /// <summary>
    /// The single read-model behind the Dashboard summary and the Action Center. Both call this, so counts always
    /// reconcile. <paramref name="filter"/>: All | Entry | ReduceExit | Risk | Holdings | Watchlist.
    /// </summary>
    Task<OpenDecisionsResponse> GetAsync(string userId, string? filter, CancellationToken ct = default);
}

/// <summary>
/// Reads Active, validated recommendations from the Signal Tracker record. It evaluates nothing itself: eligibility
/// comes from <see cref="DecisionEligibility"/>, lifecycle from <see cref="SignalsAuditService"/>. It ignores
/// <c>PerformanceAudited</c> (analytics only).
/// </summary>
public sealed class OpenDecisionsService(AppDbContext db, IFinalActionService? finalActions = null) : IOpenDecisionsService
{
    private static readonly string[] Filters = ["All", "Entry", "ReduceExit", "Risk", "Holdings", "Watchlist"];

    public async Task<OpenDecisionsResponse> GetAsync(string userId, string? filter, CancellationToken ct = default)
    {
        var f = Filters.FirstOrDefault(x => x.Equals(filter, StringComparison.OrdinalIgnoreCase)) ?? "All";
        var open = await db.SignalAuditEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.Status == SignalStatuses.Active && e.EpisodeEndedDate == null
                        && e.SignalType.StartsWith(SignalTypeCatalog.FinalActionPrefix))
            .ToListAsync(ct);
        var rows = open.Where(e => e.LastValidatedAtUtc != null).ToList();

        var nowUtc = DateTime.UtcNow;
        var today = SignalsAuditService.TorontoToday();
        var validation = await BuildValidationAsync(userId, open, today, ct);
        var eval = await EvaluationStatusReader.ReadAsync(db, userId, nowUtc, ct);
        var snapshot = finalActions?.TryGetCached(userId);   // cache-only: opening the Dashboard never scans or renews anything

        var all = new List<OpenDecisionDto>();
        var notActionable = new List<OpenDecisionDto>();
        foreach (var e in rows)
        {
            var id = FaId(e);
            var bucket = DecisionEligibility.Classify(id, e.Source, 1m);
            if (bucket == DecisionBucket.None) continue;
            var holding = e.Source == SignalSources.Portfolio;

            // The same read-only provider the Signal Tracker uses: one effective state for a stored recommendation everywhere.
            var effective = EffectiveStateProvider.ForEvent(e, snapshot, eval, nowUtc)!;
            var status = effective.Status;
            if (status.State == EffectiveState.Expired) continue;

            var urgency = bucket == DecisionBucket.RiskReview ? "Urgent" : holding ? "High" : "Normal";
            var dto = new OpenDecisionDto(
                e.Id, e.Symbol, holding ? "Holding" : "Watchlist", e.Role, FinalActionCatalog.Describe(id).Label, id,
                bucket.ToString(), urgency, Rationale(e.ContextJson), "Signal Tracker / EOD",
                e.SignalDate.ToString("yyyy-MM-dd"), e.LastValidatedAtUtc, (status.AgeTradingDays ?? 0) > 0, e.Status, e.MyAction, e.SignalPrice, e.Origin,
                status.State.ToString(), status.AgeTradingDays, status.IsHistoricalWarning, status.Codes, e.CapturedAtUtc,
                e.ContextJson);

            // Only recommendations with a valid evaluation and usable evidence are decisions; the rest stay visible but uncounted.
            if (status.IsActionable) all.Add(dto); else notActionable.Add(dto);
        }

        // Counts and list come from the same distinct set, so the summary always equals the Action Center total.
        var summary = new ActionSummaryDto(
            all.Count(d => d.Bucket == nameof(DecisionBucket.EntryAdd)),
            all.Count(d => d.Bucket == nameof(DecisionBucket.TrimExit)),
            all.Count(d => d.Bucket == nameof(DecisionBucket.RiskReview)),
            all.Count, nowUtc, all.Count == 0 ? null : all.Max(d => d.LastValidatedAtUtc),
            notActionable.Count(d => !d.IsHistoricalWarning),
            notActionable.Count(d => d.IsHistoricalWarning));

        var filtered = f switch
        {
            "Entry" => all.Where(d => d.Bucket == nameof(DecisionBucket.EntryAdd)),
            "ReduceExit" => all.Where(d => d.Bucket == nameof(DecisionBucket.TrimExit)),
            "Risk" => all.Where(d => d.Bucket == nameof(DecisionBucket.RiskReview)),
            "Holdings" => all.Where(d => d.Context == "Holding"),
            "Watchlist" => all.Where(d => d.Context == "Watchlist"),
            _ => all.AsEnumerable(),
        };

        // Urgent holding risk first, then other holding decisions, then watchlist entries.
        var ordered = filtered
            .OrderBy(d => d.Urgency == "Urgent" ? 0 : d.Context == "Holding" ? 1 : 2)
            .ThenBy(d => d.Bucket == nameof(DecisionBucket.TrimExit) ? 0 : 1)
            .ThenByDescending(d => d.SignalDate)
            .ThenBy(d => d.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new OpenDecisionsResponse(summary, ordered, validation, notActionable
            .OrderBy(d => d.IsHistoricalWarning ? 0 : 1).ThenBy(d => d.Symbol, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private async Task<ValidationStatusDto> BuildValidationAsync(
        string userId, List<SignalAuditEvent> open, DateOnly today, CancellationToken ct)
    {
        var pref = await db.UserPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == SignalsAuditSettings.PreferenceKey, ct);
        SignalsAuditSettings? settings = null;
        if (pref is not null)
        {
            try { settings = JsonSerializer.Deserialize<SignalsAuditSettings>(pref.PreferenceValue, SignalsAuditSettings.Json); }
            catch (JsonException) { /* unreadable settings: treated as never evaluated */ }
        }

        var lastComplete = settings?.LastCompleteEvaluationUtc;
        var lastAttempt = settings?.LastEodEvaluationUtc;

        // Actionable recommendations that the latest complete evaluation has not confirmed. Rows stamped by that same
        // pass are stored with millisecond precision while the settings keep full ticks, so allow a 1s tolerance.
        var confirmedSince = lastComplete?.AddSeconds(-1);
        var pending = open.Count(e =>
            DecisionEligibility.Classify(FaId(e), e.Source, 1m) != DecisionBucket.None
            && (e.LastValidatedAtUtc is null || (confirmedSince is not null && e.LastValidatedAtUtc < confirmedSince)));

        string state;
        if (settings is not null && lastAttempt is not null && !settings.LastEodEvaluationComplete)
            state = "Unavailable";                                   // the latest pass failed or was incomplete
        else if (lastComplete is null)
            state = "Pending";                                       // never validated: no basis for an all-clear
        else if (TradingCalendar.TradingDaysBetween(TradingCalendar.TorontoDate(lastComplete.Value), today, MarketExchange.Tsx) > 1)
            state = "Unavailable";                                   // the last good evaluation is stale
        else
            state = pending > 0 ? "Pending" : "Validated";

        return new ValidationStatusDto(state, lastComplete, lastAttempt, pending);
    }

    private static string FaId(SignalAuditEvent e) => e.SignalType[SignalTypeCatalog.FinalActionPrefix.Length..];

    private static string? Rationale(string? contextJson)
    {
        if (string.IsNullOrWhiteSpace(contextJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(contextJson);
            return doc.RootElement.TryGetProperty("finalActionReason", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString()
                : null;
        }
        catch (JsonException) { return null; }
    }
}
