using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

/// <summary>Status values of <see cref="RsiDivergenceEvidenceDto"/>. Evidence only - never an instruction.</summary>
public static class RsiDivergenceStatuses
{
    public const string BullishDivergence = "BullishDivergence";
    public const string BearishDivergence = "BearishDivergence";
    public const string AwaitingConfirmation = "AwaitingConfirmation";
    public const string Invalidated = "Invalidated";
    public const string Expired = "Expired";
    public const string Unavailable = "Unavailable";
    public const string NoDivergence = "NoDivergence";
}

/// <summary>
/// The single RSI divergence evidence contract shared by Signal Tracker detail, Trading Opportunities, Watchlist and Portfolio.
/// <see cref="IsActionable"/> is always false and <see cref="Kind"/> is always TechnicalEvent: a divergence never authorises a trade.
/// </summary>
public sealed record RsiDivergenceEvidenceDto(
    string Symbol,
    string Status,
    string? Direction,
    long? EventId,
    string RuleVersion,
    DateOnly? ConfirmedSession,
    DateOnly? Pivot1Date, decimal? Pivot1Close, decimal? Pivot1Rsi,
    DateOnly? Pivot2Date, decimal? Pivot2Close, decimal? Pivot2Rsi,
    DateOnly? EndedSession,
    string? StatusReason,
    DateTime? CapturedAtUtc,
    DateTime? LastValidatedAtUtc,
    /// <summary>Fresh | Stale | Unknown.</summary>
    string EvidenceHealth,
    string? UnavailableReason,
    bool IsActionable = false,
    string Kind = "TechnicalEvent",
    /// <summary>Recorded = a stored Signal Tracker event; Computed = the detector's current result from the latest evaluation, not (yet) a recorded event.</summary>
    string Source = "Recorded");

public sealed record RsiDivergenceEvidenceResponse(bool Enabled, string RuleVersion, DateTime GeneratedAtUtc, IReadOnlyList<RsiDivergenceEvidenceDto> Items);

/// <summary>The last post-settle pass, kept in the existing UserPreferences table so it survives restarts. No new table.</summary>
public sealed record RsiDivergenceRunSummary(
    string Status, string? Reason, DateOnly TargetSession, DateOnly? EvaluatedSession, DateTime AttemptedAtUtc,
    DateTime? LastSuccessfulRefreshUtc, string DataFreshness, int ConfirmedBullish, int ConfirmedBearish,
    int Symbols, int Evaluable, int StaleSession, int Attempts, List<RsiDivergenceEvidenceDto> Evidence, bool Reconstructed = false)
{
    public const string PreferenceKey = "rsiDivergence.lastRun";
}

/// <summary>What the Automation tab shows. <see cref="PublishedEventCount"/> counts recorded Signal Tracker events; confirmed counts are computed evidence.</summary>
public sealed record RsiDivergenceStatusDto(
    bool Enabled, string? Status, string? Reason, DateOnly? TargetSession, DateOnly? LastEvaluatedSession, DateTime? LastAttemptUtc,
    DateTime? LastSuccessfulRefreshUtc, string DataFreshness, int ConfirmedBullish, int ConfirmedBearish, int PublishedEventCount,
    int ActiveEventCount, int Attempts, int Symbols, int Evaluable, int StaleSession, bool Reconstructed = false);

public interface IRsiDivergenceEvidenceService
{
    bool Enabled { get; }
    Task<RsiDivergenceEvidenceResponse> GetAsync(string userId, IReadOnlyCollection<string> symbols, CancellationToken ct = default);
    Task<RsiDivergenceStatusDto> GetStatusAsync(string userId, CancellationToken ct = default);
}

/// <summary>
/// Read-only evidence for the UI. Published evidence comes only from stored RSI-DIV-1 Technical Events; Awaiting Confirmation and
/// Unavailable come from the cached EOD evaluation (never a fresh scan or provider call). Nothing is calculated in the browser.
/// With <c>RsiDivergence:PublishEnabled=false</c> the response is empty and disabled.
/// </summary>
public sealed class RsiDivergenceEvidenceService(
    AppDbContext db, RsiDivergenceShadowOptions options, IFinalActionService finalActions) : IRsiDivergenceEvidenceService
{
    /// <summary>Terminal (Invalidated / Expired) evidence stays visible this long, then reads as No Divergence.</summary>
    public const int TerminalVisibleDays = 30;
    /// <summary>An Active event that has not been revalidated for this long is flagged Stale.</summary>
    public const int StaleAfterDays = 5;

    public bool Enabled => options.PublishEnabled;

    public async Task<RsiDivergenceEvidenceResponse> GetAsync(string userId, IReadOnlyCollection<string> symbols, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        if (!Enabled) return new(false, RsiDivergenceDetector.PolicyVersion, now, []);

        var wanted = symbols.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToUpperInvariant()).Distinct().Take(500).ToList();
        if (wanted.Count == 0) return new(true, RsiDivergenceDetector.PolicyVersion, now, []);

        var stored = await db.SignalAuditEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.RecordKind == SignalRecordKinds.TechnicalEvent
                && (e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey || e.SignalType == SignalTypeCatalog.RsiBearishDivergenceKey)
                && wanted.Contains(e.Symbol))
            .ToListAsync(ct);
        var bySymbol = stored.GroupBy(e => e.Symbol.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.ToList());
        var summary = await LoadSummaryAsync(userId, ct);
        var computed = (summary?.Evidence ?? []).GroupBy(e => e.Symbol.ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Status is "BullishDivergence" or "BearishDivergence").ThenByDescending(e => e.ConfirmedSession).First());
        var cached = finalActions.TryGetCachedEvaluation(userId);
        var plan = cached is null ? [] : RsiDivergenceEvaluationPlan.Build(cached, now).ToDictionary(p => p.Symbol.ToUpperInvariant());
        var cutoff = DateOnly.FromDateTime(now).AddDays(-TerminalVisibleDays);

        var items = new List<RsiDivergenceEvidenceDto>();
        foreach (var symbol in wanted)
        {
            var current = bySymbol.TryGetValue(symbol, out var events) ? Pick(events, cutoff) : null;
            if (current is not null) items.Add(FromEvent(symbol, current, now));
            else if (computed.TryGetValue(symbol, out var c) && summary is not null) items.Add(AsComputed(c, summary, now));
            else items.Add(FromCachedEvaluation(symbol, plan.GetValueOrDefault(symbol), now));
        }
        return new(true, RsiDivergenceDetector.PolicyVersion, now, items);
    }

    public async Task<RsiDivergenceStatusDto> GetStatusAsync(string userId, CancellationToken ct = default)
    {
        if (!Enabled) return new(false, null, null, null, null, null, null, "Unknown", 0, 0, 0, 0, 0, 0, 0, 0);
        var summary = await LoadSummaryAsync(userId, ct);
        var recorded = await db.SignalAuditEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.RecordKind == SignalRecordKinds.TechnicalEvent
                && (e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey || e.SignalType == SignalTypeCatalog.RsiBearishDivergenceKey))
            .GroupBy(e => 1).Select(g => new { Total = g.Count(), Active = g.Count(e => e.Status == SignalStatuses.Active) })
            .FirstOrDefaultAsync(ct);
        return new(true, summary?.Status, summary?.Reason, summary?.TargetSession, summary?.EvaluatedSession, summary?.AttemptedAtUtc,
            summary?.LastSuccessfulRefreshUtc, summary?.DataFreshness ?? "Unknown", summary?.ConfirmedBullish ?? 0, summary?.ConfirmedBearish ?? 0,
            recorded?.Total ?? 0, recorded?.Active ?? 0, summary?.Attempts ?? 0, summary?.Symbols ?? 0, summary?.Evaluable ?? 0, summary?.StaleSession ?? 0,
            summary?.Reconstructed ?? false);
    }

    private async Task<RsiDivergenceRunSummary?> LoadSummaryAsync(string userId, CancellationToken ct)
    {
        var json = await db.UserPreferences.AsNoTracking()
            .Where(p => p.UserId == userId && p.PreferenceKey == RsiDivergenceRunSummary.PreferenceKey)
            .Select(p => p.PreferenceValue).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<RsiDivergenceRunSummary>(json, SummaryJson); }
        catch (JsonException) { return null; }
    }

    public static readonly JsonSerializerOptions SummaryJson = new(JsonSerializerDefaults.Web);

    /// <summary>Computed evidence is current only while its evaluated session is still the last completed one; afterwards it reads as Stale.</summary>
    private static RsiDivergenceEvidenceDto AsComputed(RsiDivergenceEvidenceDto e, RsiDivergenceRunSummary summary, DateTime now)
    {
        var expected = TradingCalendar.LastCompletedSession(now, TradingCalendar.ExchangeFor(e.Symbol, null));
        var fresh = summary.EvaluatedSession is { } s && s >= expected;
        return e with { Source = "Computed", EvidenceHealth = fresh ? "Fresh" : "Stale", CapturedAtUtc = null, LastValidatedAtUtc = summary.LastSuccessfulRefreshUtc };
    }

    /// <summary>The detector's result for one divergence as evidence, before (or without) any Signal Tracker record.</summary>
    public static RsiDivergenceEvidenceDto FromProposed(RsiDivergenceShadow.ProposedTechnicalEvent e, string? evidenceHealth)
    {
        var bullish = e.Direction == "Buy";
        var status = e.Status switch
        {
            "Active" => bullish ? RsiDivergenceStatuses.BullishDivergence : RsiDivergenceStatuses.BearishDivergence,
            "Expired" => RsiDivergenceStatuses.Expired,
            _ => RsiDivergenceStatuses.Invalidated,
        };
        var (p1d, p1c, p1r, p2d, p2c, p2r) = ParsePivots(e.ContextJson);
        return new RsiDivergenceEvidenceDto(
            e.Symbol, status, bullish ? "Bullish" : "Bearish", null, e.RuleVersion, e.ConfirmedSessionDate,
            p1d, p1c, p1r, p2d, p2c, p2r, e.EpisodeEndedDate, e.StatusReason, null, null, evidenceHealth is "Fresh" or "Stale" ? evidenceHealth : "Fresh", null,
            Source: "Computed");
    }

    private static (DateOnly?, decimal?, decimal?, DateOnly?, decimal?, decimal?) ParsePivots(string? contextJson)
    {
        decimal? p1c = null, p1r = null, p2c = null, p2r = null;
        DateOnly? p1d = null, p2d = null;
        if (!string.IsNullOrWhiteSpace(contextJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(contextJson);
                var root = doc.RootElement;
                if (root.TryGetProperty("pivot1", out var a)) (p1d, p1c, p1r) = Pivot(a);
                if (root.TryGetProperty("pivot2", out var b)) (p2d, p2c, p2r) = Pivot(b);
            }
            catch (JsonException) { /* stored context unreadable: the pivot evidence reads as unavailable */ }
        }
        return (p1d, p1c, p1r, p2d, p2c, p2r);
    }

    /// <summary>Active evidence wins (newest confirmation); otherwise the newest terminal one that ended recently enough to still be context.</summary>
    private static SignalAuditEvent? Pick(List<SignalAuditEvent> events, DateOnly cutoff)
    {
        var active = events.Where(e => e.Status == SignalStatuses.Active)
            .OrderByDescending(e => e.ConfirmedSessionDate).ThenByDescending(e => e.Id).FirstOrDefault();
        if (active is not null) return active;
        return events.Where(e => (e.EpisodeEndedDate ?? e.ConfirmedSessionDate ?? e.SignalDate) >= cutoff)
            .OrderByDescending(e => e.EpisodeEndedDate ?? e.ConfirmedSessionDate).ThenByDescending(e => e.Id).FirstOrDefault();
    }

    private static RsiDivergenceEvidenceDto FromEvent(string symbol, SignalAuditEvent e, DateTime now)
    {
        var bullish = e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey;
        var status = e.Status switch
        {
            SignalStatuses.Active => bullish ? RsiDivergenceStatuses.BullishDivergence : RsiDivergenceStatuses.BearishDivergence,
            SignalStatuses.Expired => RsiDivergenceStatuses.Expired,
            _ => RsiDivergenceStatuses.Invalidated,
        };
        var (p1d, p1c, p1r, p2d, p2c, p2r) = ParsePivots(e.ContextJson);
        var stale = e.Status == SignalStatuses.Active
            && (e.LastValidatedAtUtc is null || e.LastValidatedAtUtc < now.AddDays(-StaleAfterDays));
        return new RsiDivergenceEvidenceDto(
            symbol, status, bullish ? "Bullish" : "Bearish", e.Id, e.RuleVersion ?? RsiDivergenceDetector.PolicyVersion,
            e.ConfirmedSessionDate, p1d, p1c, p1r, p2d, p2c, p2r, e.EpisodeEndedDate, e.StatusReason,
            e.CapturedAtUtc, e.LastValidatedAtUtc, stale ? "Stale" : "Fresh", null);
    }

    private static (DateOnly?, decimal?, decimal?) Pivot(JsonElement p)
    {
        DateOnly? date = p.TryGetProperty("date", out var d) && DateOnly.TryParse(d.GetString(), out var parsed) ? parsed : null;
        decimal? close = p.TryGetProperty("close", out var c) && c.TryGetDecimal(out var cv) ? cv : null;
        decimal? rsi = p.TryGetProperty("rsi", out var r) && r.TryGetDecimal(out var rv) ? rv : null;
        return (date, close, rsi);
    }

    private static RsiDivergenceEvidenceDto FromCachedEvaluation(string symbol, RsiDivergenceEvaluationPlan.Item? item, DateTime now)
    {
        RsiDivergenceEvidenceDto Make(string status, string health, string? reason = null,
            RsiDivergenceSignal? s = null) => new(
            symbol, status, s?.Direction.ToString(), null, RsiDivergenceDetector.PolicyVersion, null,
            s?.Pivot1Date, s?.Pivot1Close, s?.Pivot1Rsi, s?.Pivot2Date, s?.Pivot2Close, s?.Pivot2Rsi, null, null, null, null, health, reason);

        if (item is null) return Make(RsiDivergenceStatuses.NoDivergence, "Unknown");
        if (item.Listing is null) return Make(RsiDivergenceStatuses.Unavailable, "Unknown", item.UnavailableReason);
        if (item.Listing.UnderlyingMappingInvolved
            || !string.Equals(item.Listing.Symbol, item.Listing.AnalysisSymbol, StringComparison.OrdinalIgnoreCase))
            return Make(RsiDivergenceStatuses.Unavailable, "Fresh", "UnderlyingMappingNotApproved");

        var bars = item.Listing.Bars.Where(b => b.Date <= item.Expected).ToList();
        var result = RsiDivergenceDetector.Detect(bars);
        if (!result.Available) return Make(RsiDivergenceStatuses.Unavailable, "Fresh", result.Reason);
        var pending = result.Signals.Where(s => s.State == RsiDivergenceState.Pending).OrderByDescending(s => s.Pivot2Date).FirstOrDefault();
        return pending is not null
            ? Make(RsiDivergenceStatuses.AwaitingConfirmation, "Fresh", null, pending)
            : Make(RsiDivergenceStatuses.NoDivergence, "Fresh");
    }
}
