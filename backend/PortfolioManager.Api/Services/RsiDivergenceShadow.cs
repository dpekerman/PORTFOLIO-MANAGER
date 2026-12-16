using System.Text.Json;
using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Backlog #6 shadow producer. Builds PROPOSED Technical Event records from <see cref="RsiDivergenceDetector"/> output.
/// It is read-only and non-publishing: nothing here touches <c>SignalAuditEvents</c> or any other table, sends a notification,
/// or registers new signal types in <see cref="Models.SignalTypeCatalog"/>. Records carry the column values the existing
/// SignalAuditEvents schema would hold, so the same shape can later be persisted after approval.
/// </summary>
public static class RsiDivergenceShadow
{
    public const string BullishKey = SignalTypeCatalog.RsiBullishDivergenceKey;
    public const string BearishKey = SignalTypeCatalog.RsiBearishDivergenceKey;
    public const string Origin = "SHADOW";
    public const string LateOrigin = "SHADOW_LATE";
    public const string Source = "TechnicalAnalysis";

    /// <param name="UnderlyingMappingInvolved">True for a CDR / wrapper whose analysis would need an underlying symbol. Such listings are Unavailable.</param>
    public sealed record ShadowListing(
        string Symbol, string AnalysisSymbol, string? Currency, bool UnderlyingMappingInvolved, IReadOnlyList<DivergenceBar> Bars);

    /// <summary>
    /// A proposed Technical Event. <see cref="Direction"/> ("Buy"/"Sell") is only the schema's objective technical-direction field
    /// (as for the existing TE: types); the event is never an order intent: <see cref="IsActionable"/> is always false and
    /// <see cref="RecordKind"/> is always TechnicalEvent, so it can never be classified as an Investment Recommendation.
    /// <see cref="SignalDate"/> / <see cref="ConfirmedSessionDate"/> are the session the divergence became knowable;
    /// the historical pivots are <see cref="Pivot1Date"/> / <see cref="Pivot2Date"/>; <see cref="CapturedAtUtc"/> is the real
    /// processing time and is never moved earlier. <see cref="CaptureLagSessions"/> > 0 marks a late capture (Origin SHADOW_LATE).
    /// </summary>
    public sealed record ProposedTechnicalEvent(
        string Symbol, string AnalysisSymbol, string? Currency,
        string SignalType, string SignalCategory, string Direction,
        DateOnly SignalDate, DateOnly ConfirmedSessionDate, decimal SignalPrice, decimal BasisClose,
        string Source, string Origin, string RuleVersion, string EpisodeKey,
        string Status, string? StatusReason, DateOnly? EpisodeEndedDate, string? SupersededByEpisodeKey,
        string ContextJson,
        string RecordKind, string TechnicalDirection, bool IsActionable,
        DateOnly Pivot1Date, DateOnly Pivot2Date, DateTime CapturedAtUtc, int CaptureLagSessions);

    public sealed record ShadowEvaluation(
        string Symbol, DateOnly AsOf, bool Available, string? Reason, IReadOnlyList<ProposedTechnicalEvent> Events);

    /// <summary>
    /// Evaluates one listing as of a completed session. Only signals confirmed within the last
    /// <c>ExpirySessions + 1</c> sessions are proposed (those that can still be open or have just ended); nothing older is back-filled.
    /// </summary>
    public static ShadowEvaluation Evaluate(ShadowListing listing, DateOnly asOf, RsiDivergenceOptions? options = null, DateTime? evaluatedAtUtc = null, int? lookbackSessions = null)
    {
        var o = options ?? new RsiDivergenceOptions();
        var capturedAt = evaluatedAtUtc ?? DateTime.UtcNow;
        if (listing.UnderlyingMappingInvolved || !string.Equals(listing.Symbol, listing.AnalysisSymbol, StringComparison.OrdinalIgnoreCase))
            return Unavailable(listing, asOf, "UnderlyingMappingNotApproved");

        var bars = listing.Bars.Where(b => b.Date <= asOf).ToList();
        if (bars.Count == 0 || bars[^1].Date != asOf) return Unavailable(listing, asOf, "NoCompletedSessionForDate");

        var result = RsiDivergenceDetector.Detect(bars, o);
        if (!result.Available) return Unavailable(listing, asOf, result.Reason ?? "Unavailable");

        var last = bars.Count - 1;
        var confirmed = result.Signals
            .Where(s => s.ConfirmationDate is not null)
            .Select(s => (Signal: s, ConfIdx: bars.FindIndex(b => b.Date == s.ConfirmationDate)))
            .Where(x => last - x.ConfIdx <= (lookbackSessions ?? o.ExpirySessions + 1))
            .ToList();

        var events = new List<ProposedTechnicalEvent>();
        foreach (var group in confirmed.GroupBy(x => x.Signal.Direction))
        {
            var ordered = group.OrderBy(x => x.Signal.ConfirmationDate).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                var s = ordered[i].Signal;
                var next = i + 1 < ordered.Count ? ordered[i + 1].Signal : null;
                events.Add(ToEvent(listing, bars, ordered[i].ConfIdx, s, next, capturedAt, last - ordered[i].ConfIdx));
            }
        }
        return new ShadowEvaluation(listing.Symbol, asOf, true, null,
            events.OrderBy(e => e.ConfirmedSessionDate).ThenBy(e => e.Direction).ToList());
    }

    private static ShadowEvaluation Unavailable(ShadowListing l, DateOnly asOf, string reason) => new(l.Symbol, asOf, false, reason, []);

    private static ProposedTechnicalEvent ToEvent(ShadowListing l, List<DivergenceBar> bars, int confIdx, RsiDivergenceSignal s, RsiDivergenceSignal? newer, DateTime capturedAtUtc, int lagSessions)
    {
        var bullish = s.Direction == RsiDivergenceDirection.Bullish;
        var status = s.State switch
        {
            RsiDivergenceState.Invalidated => "Invalidated",
            RsiDivergenceState.Expired => "Expired",
            _ => "Active",
        };
        var reason = s.State switch
        {
            RsiDivergenceState.Invalidated => "Close beyond the second pivot",
            RsiDivergenceState.Expired => "20 completed sessions after confirmation",
            _ => null,
        };
        var ended = s.EndDate;
        string? supersededBy = null;

        // A newer same-direction divergence ends the older episode only if the older one is still open then.
        // The older record's evidence is never rewritten; only its lifecycle fields change.
        if (newer?.ConfirmationDate is { } newerDate && (ended is null || ended > newerDate))
        {
            supersededBy = EpisodeKey(l.Symbol, newer);
            status = "Invalidated";
            reason = "Superseded by a newer divergence";
            ended = newerDate;
        }

        var context = JsonSerializer.Serialize(new
        {
            policy = RsiDivergenceDetector.PolicyVersion,
            pivot1 = new { date = s.Pivot1Date, close = s.Pivot1Close, rsi = Math.Round(s.Pivot1Rsi, 2) },
            pivot2 = new { date = s.Pivot2Date, close = s.Pivot2Close, rsi = Math.Round(s.Pivot2Rsi, 2) },
            separation = s.Separation,
            priceDiffPct = Math.Round(s.PriceDiffPct * 100m, 2),
            rsiDiff = Math.Round(s.RsiDiff, 2),
            inZone = s.InZone,
            confirmationDelaySessions = s.ConfirmationDelaySessions,
        });

        return new ProposedTechnicalEvent(
            l.Symbol.ToUpperInvariant(), l.AnalysisSymbol.ToUpperInvariant(), l.Currency,
            bullish ? BullishKey : BearishKey, "Advisory", bullish ? "Buy" : "Sell",
            s.ConfirmationDate!.Value, s.ConfirmationDate.Value, bars[confIdx].Close, bars[confIdx].Close,
            Source, lagSessions == 0 ? Origin : LateOrigin, RsiDivergenceDetector.PolicyVersion, EpisodeKey(l.Symbol, s),
            status, reason, ended, supersededBy, context,
            "TechnicalEvent", bullish ? "Bullish" : "Bearish", false,
            s.Pivot1Date, s.Pivot2Date, capturedAtUtc, lagSessions);
    }

    public static string EpisodeKey(string symbol, RsiDivergenceSignal s) =>
        $"{RsiDivergenceDetector.PolicyVersion}|{symbol.ToUpperInvariant()}|{s.Direction}|{s.Pivot1Date:yyyyMMdd}|{s.Pivot2Date:yyyyMMdd}";
}

public sealed record ShadowApplyResult(int Created, int LifecycleUpdated, int Duplicates, int Ignored)
{
    public IReadOnlyList<string> CreatedKeys { get; init; } = [];
    public IReadOnlyList<string> UpdatedKeys { get; init; } = [];
}

/// <summary>Serializable ledger state, so a file-only shadow run keeps first-capture times and idempotency across days.</summary>
public sealed record ShadowLedgerState(List<RsiDivergenceShadow.ProposedTechnicalEvent> Events, Dictionary<string, DateOnly> LastSession);

/// <summary>
/// In-memory stand-in for the SignalAuditEvents behaviour the shadow run must respect:
/// unique episode key (idempotent), facts written once, terminal states never reopen, stale sessions ignored,
/// and at most one open episode per (symbol, type).
/// </summary>
public sealed class RsiDivergenceShadowLedger(DateOnly baselineSession)
{
    private readonly Dictionary<string, RsiDivergenceShadow.ProposedTechnicalEvent> _events = new();
    private readonly Dictionary<string, DateOnly> _lastSession = new();

    public IReadOnlyCollection<RsiDivergenceShadow.ProposedTechnicalEvent> Events => _events.Values;

    public ShadowApplyResult Apply(RsiDivergenceShadow.ShadowEvaluation evaluation)
    {
        if (!evaluation.Available) return new(0, 0, 0, 0);
        if (_lastSession.TryGetValue(evaluation.Symbol, out var seen) && evaluation.AsOf < seen)
            return new(0, 0, 0, evaluation.Events.Count);
        _lastSession[evaluation.Symbol] = evaluation.AsOf;

        int created = 0, updated = 0, duplicates = 0, ignored = 0;
        var createdKeys = new List<string>();
        var updatedKeys = new List<string>();
        foreach (var e in evaluation.Events)
        {
            // Signals confirmed before the shadow started are baseline history, never fabricated as events.
            if (e.ConfirmedSessionDate < baselineSession) { ignored++; continue; }
            if (!_events.TryGetValue(e.EpisodeKey, out var existing))
            {
                _events[e.EpisodeKey] = e;
                created++;
                createdKeys.Add(e.EpisodeKey);
            }
            else if (existing.Status != "Active")
            {
                duplicates++; // terminal states never reopen or change
            }
            else if (e.Status != "Active")
            {
                _events[e.EpisodeKey] = existing with
                {
                    Status = e.Status, StatusReason = e.StatusReason,
                    EpisodeEndedDate = e.EpisodeEndedDate, SupersededByEpisodeKey = e.SupersededByEpisodeKey,
                };
                updated++;
                updatedKeys.Add(e.EpisodeKey);
            }
            else
            {
                duplicates++;
            }
        }
        return new(created, updated, duplicates, ignored) { CreatedKeys = createdKeys, UpdatedKeys = updatedKeys };
    }

    public ShadowLedgerState ExportState() => new(_events.Values.ToList(), new Dictionary<string, DateOnly>(_lastSession));

    public void Restore(ShadowLedgerState state)
    {
        foreach (var e in state.Events) _events[e.EpisodeKey] = e;
        foreach (var (k, v) in state.LastSession) _lastSession[k] = v;
    }

    /// <summary>Drops terminal episodes that ended before <paramref name="cutoff"/> and caps the total, so the file-only ledger stays bounded.</summary>
    public int Prune(DateOnly cutoff, int maxEvents)
    {
        var drop = _events.Values.Where(e => e.Status != "Active" && (e.EpisodeEndedDate ?? e.ConfirmedSessionDate) < cutoff).Select(e => e.EpisodeKey).ToList();
        foreach (var k in drop) _events.Remove(k);
        if (_events.Count > maxEvents)
            foreach (var k in _events.Values.Where(e => e.Status != "Active").OrderBy(e => e.ConfirmedSessionDate).Take(_events.Count - maxEvents).Select(e => e.EpisodeKey).ToList())
                _events.Remove(k);
        return drop.Count;
    }

    /// <summary>Open episodes per (symbol, type) that exceed one - must be zero to satisfy the SignalAuditEvents open-identity index.</summary>
    public int OpenIdentityViolations() => _events.Values
        .Where(e => e.EpisodeEndedDate is null)
        .GroupBy(e => (e.Symbol, e.SignalType, e.Source))
        .Count(g => g.Count() > 1);
}
