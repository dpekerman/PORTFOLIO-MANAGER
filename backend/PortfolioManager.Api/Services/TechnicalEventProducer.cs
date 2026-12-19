using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;

namespace PortfolioManager.Api.Services;

public sealed record TechnicalEventCaptureResult(int Observed, int Created, int Closed, int Validated, bool Skipped, string? Reason);

public interface ITechnicalEventProducer
{
    /// <summary>
    /// Records one role-neutral technical observation per symbol and completed session, then creates, validates or closes
    /// Technical Events from the transitions between observations. Only a complete EOD pass may do so.
    /// </summary>
    Task<TechnicalEventCaptureResult> CaptureAsync(
        string userId, FinalActionSnapshotDto snapshot, CaptureOptions options, CancellationToken ct = default);
}

/// <summary>
/// Technical Event producer (#28). Reads the #27 <see cref="TechnicalStatusDto"/> that the Final Action evaluation already
/// computes for every Watchlist and Portfolio symbol; it adds no technical analysis of its own and never reads Investment Role,
/// ownership or allocation. It never creates, closes or alters a recommendation (<c>FA:</c> rows).
///
/// Rules:
///  - The first observation of a symbol is a baseline: no event is created from it (nothing independently proves the condition
///    began in that session, and history is never back-dated).
///  - A qualifying status (<see cref="EventTypeFor"/>) that differs from the previous session's status is a confirmed transition
///    and opens one event, confirmed in that session. The same status on later sessions only revalidates it.
///  - Any other status (including a different qualifying one) closes the open event: evidence-based invalidation, no age expiry.
///  - Unavailable, stale or incomplete evaluations record nothing and change nothing.
///  - A session older than the latest recorded one is ignored, so a late retry cannot regress history or lifecycle.
///  - History and events are written in one SaveChanges, so a failure leaves neither; the next pass re-derives the same result.
/// </summary>
public sealed class TechnicalEventProducer(AppDbContext db, ILogger<TechnicalEventProducer> logger) : ITechnicalEventProducer
{
    public const string RuleVersion = "TECH-STATUS-1";
    private static readonly SemaphoreSlim CaptureLock = new(1, 1);

    /// <summary>Statuses that are events. Neutral, extended / pullback, unconfirmed reversal and data-unavailable conditions are not.</summary>
    public static SignalTypeDefinition? EventTypeFor(string status) => status switch
    {
        TechnicalStatuses.BullishConfirmation => SignalTypeCatalog.BullishConfirmation,
        TechnicalStatuses.BearishTrendDamage => SignalTypeCatalog.BearishTrendDamage,
        _ => null,
    };

    private sealed record Observation(string Symbol, string AnalysisSymbol, DateOnly Session, TechnicalStatusDto Status, decimal Price, string? Currency);

    public async Task<TechnicalEventCaptureResult> CaptureAsync(
        string userId, FinalActionSnapshotDto snapshot, CaptureOptions options, CancellationToken ct = default)
    {
        var meta = snapshot.Meta;
        if (!options.IsEodPass || !options.EvaluationComplete || !(meta?.PassComplete ?? true))
            return new TechnicalEventCaptureResult(0, 0, 0, 0, true, "Incomplete or non-EOD evaluation: technical history not advanced.");

        var observations = Collect(snapshot);
        if (observations.Count == 0)
            return new TechnicalEventCaptureResult(0, 0, 0, 0, true, "No valid technical observations.");

        await CaptureLock.WaitAsync(ct);
        try
        {
            var nowUtc = DateTime.UtcNow;
            var symbols = observations.Select(o => o.Symbol).ToList();
            var history = await db.TechnicalStatusHistories
                .Where(h => h.UserId == userId && symbols.Contains(h.Symbol))
                .ToListAsync(ct);
            var events = await db.SignalAuditEvents
                .Where(e => e.UserId == userId && e.RecordKind == SignalRecordKinds.TechnicalEvent
                    // Producer ownership: only rows of this producer's own types are ever validated, replaced or closed here.
                    && (e.SignalType == SignalTypeCatalog.BullishConfirmationKey || e.SignalType == SignalTypeCatalog.BearishTrendDamageKey))
                .ToListAsync(ct);

            int created = 0, closed = 0, validated = 0, observed = 0;
            foreach (var o in observations)
            {
                var rows = history.Where(h => h.Symbol == o.Symbol).ToList();
                if (rows.Any(h => h.SessionDate > o.Session)) continue;   // out-of-order retry: never regress

                var existing = rows.FirstOrDefault(h => h.SessionDate == o.Session);
                // The recorded observation of a session is authoritative; a conflicting retry cannot overwrite it.
                var status = existing?.Status ?? o.Status.Status;
                if (existing is null)
                {
                    var row = new TechnicalStatusHistory
                    {
                        UserId = userId,
                        Symbol = o.Symbol,
                        AnalysisSymbol = o.AnalysisSymbol,
                        SessionDate = o.Session,
                        Status = o.Status.Status,
                        Price = o.Price,
                        Reason = o.Status.Reason.Length > 500 ? o.Status.Reason[..500] : o.Status.Reason,
                        IndicatorsJson = JsonSerializer.Serialize(o.Status.Indicators),
                        CapturedAtUtc = nowUtc,
                    };
                    db.TechnicalStatusHistories.Add(row);
                    history.Add(row);
                    observed++;
                }

                var previous = rows.Where(h => h.SessionDate < o.Session).OrderByDescending(h => h.SessionDate).FirstOrDefault();
                var target = EventTypeFor(status);
                var open = events.Where(e => e.Symbol == o.Symbol && e.EpisodeEndedDate is null && e.Status == SignalStatuses.Active).ToList();

                SignalAuditEvent? opened = null;
                if (target is not null && previous is not null && previous.Status != status
                    && !open.Any(e => e.SignalType == target.Key)
                    && !events.Any(e => e.Symbol == o.Symbol && e.SignalType == target.Key && e.ConfirmedSessionDate == o.Session))
                {
                    opened = NewEvent(userId, events, target, o, previous.Status, nowUtc);
                    db.SignalAuditEvents.Add(opened);
                    events.Add(opened);
                    created++;
                }

                foreach (var ev in open)
                {
                    if (target is not null && ev.SignalType == target.Key)
                    {
                        ev.LastValidatedAtUtc = nowUtc;
                        validated++;
                        continue;
                    }
                    var reason = target is null
                        ? $"Technical condition ended: now {TechnicalStatuses.Label(status)}"
                        : $"Replaced by {target.Label}";
                    if (RecommendationLifecycle.TryTransition(ev, SignalStatuses.Invalidated, reason, o.Session, nowUtc, opened))
                        closed++;
                }
                if (opened is not null) opened.LastValidatedAtUtc = nowUtc;
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // A concurrent writer stored the same observation or episode. Nothing partial is kept: the next pass re-derives it.
                foreach (var entry in db.ChangeTracker.Entries()
                             .Where(x => x.Entity is TechnicalStatusHistory || (x.Entity is SignalAuditEvent se && se.RecordKind == SignalRecordKinds.TechnicalEvent
                                 && SignalTypeCatalog.IsTechStatusType(se.SignalType))).ToList())
                    entry.State = EntityState.Detached;
                logger.LogWarning(ex, "[TechnicalEvents] Duplicate observation or episode detected; treated as already captured.");
                return new TechnicalEventCaptureResult(0, 0, 0, 0, true, "Duplicate suppressed.");
            }

            logger.LogInformation("[TechnicalEvents] Observed {Observed}, created {Created}, closed {Closed}, validated {Validated}.",
                observed, created, closed, validated);
            return new TechnicalEventCaptureResult(observed, created, closed, validated, false, null);
        }
        finally
        {
            CaptureLock.Release();
        }
    }

    /// <summary>One observation per symbol (Watchlist and Portfolio share it), only from fresh, available evidence.</summary>
    private static List<Observation> Collect(FinalActionSnapshotDto snapshot)
    {
        var unknown = snapshot.Meta?.UnknownSymbols;
        var best = new Dictionary<string, Observation>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in snapshot.Watchlist.Concat(snapshot.Portfolio))
        {
            var s = r.TechnicalStatus;
            if (s is null || s.Status == TechnicalStatuses.DataUnavailable || s.Freshness != nameof(EvidenceHealth.Fresh)
                || s.DataSession is not { } session) continue;
            var symbol = r.Symbol.ToUpperInvariant();
            if (unknown?.Contains(symbol) == true) continue;
            var price = r.AnalysisPrice;
            if (price <= 0m) continue;
            var obs = new Observation(symbol, string.IsNullOrWhiteSpace(r.AnalysisTicker) ? symbol : r.AnalysisTicker.ToUpperInvariant(),
                session, s, price, r.AnalysisCurrency);
            if (!best.TryGetValue(symbol, out var cur) || obs.Session > cur.Session) best[symbol] = obs;
        }
        return best.Values.ToList();
    }

    private static SignalAuditEvent NewEvent(
        string userId, List<SignalAuditEvent> existing, SignalTypeDefinition type, Observation o, string previousStatus, DateTime nowUtc)
    {
        var sequence = existing.Count(e => e.SignalType == type.Key && e.Symbol == o.Symbol && e.SignalDate == o.Session) + 1;
        var context = JsonSerializer.Serialize(new
        {
            observedSession = o.Session.ToString("yyyy-MM-dd"),
            status = o.Status.Status,
            previousStatus,
            reason = o.Status.Reason,
            indicators = o.Status.Indicators,
            conflicts = o.Status.Conflicts,
        });
        return new SignalAuditEvent
        {
            UserId = userId,
            Symbol = o.Symbol,
            AnalysisSymbol = o.AnalysisSymbol,
            Currency = o.Currency,
            SignalType = type.Key,
            SignalCategory = type.Category,
            Direction = type.Direction,
            SignalDate = o.Session,
            CapturedAtUtc = nowUtc,
            SignalPrice = o.Price,
            Source = SignalSources.TechnicalAnalysis,
            Origin = SignalOrigins.Live,
            RuleVersion = RuleVersion,
            EpisodeKey = $"{type.Key.ToUpperInvariant()}|{o.Symbol}|{o.Session:yyyyMMdd}|{sequence}",
            ContextJson = context,
            MyAction = SignalMyActions.NotApplicable,
            EligibilityStatus = SignalEligibility.Verified,
            RecordKind = SignalRecordKinds.TechnicalEvent,
            ConfirmedSessionDate = o.Session,
        };
    }

    internal static bool IsUniqueViolation(DbUpdateException ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is Microsoft.Data.SqlClient.SqlException sql && sql.Number is 2601 or 2627) return true;
            if (e.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
