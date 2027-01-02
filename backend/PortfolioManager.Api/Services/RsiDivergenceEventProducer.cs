using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;
using static PortfolioManager.Api.Services.RsiDivergenceShadow;

namespace PortfolioManager.Api.Services;

public sealed record RsiDivergencePublishResult(
    bool Ran, string? SkippedReason, int Evaluated, int Unavailable, int Created, int Updated, int Validated, int Duplicates,
    int BaselineSkipped, double DurationMs)
{
    /// <summary>"Created", "Existing" or "Unverified" (a stored baseline that was never validated; nothing is published).</summary>
    public string? BaselineStatus { get; init; }

    /// <summary>Divergences the detector currently reports (Active, or ended recently) from the scans this pass used. Computed evidence, not recorded events.</summary>
    public IReadOnlyList<RsiDivergenceEvidenceDto> Evidence { get; init; } = [];

    public static RsiDivergencePublishResult Skipped(string reason) => new(false, reason, 0, 0, 0, 0, 0, 0, 0, 0);
}

public interface IRsiDivergenceEventProducer
{
    bool Enabled { get; }

    /// <param name="requireVerifiedBaseline">
    /// Used by the post-settle publication path. A baseline is then created only together with its verification marker, and a stored
    /// baseline without that marker (for example one set by an earlier, unvalidated pass) is never trusted or rewritten: nothing is published.
    /// </param>
    Task<RsiDivergencePublishResult> PublishAsync(
        string userId, FinalActionEvaluation evaluation, bool evaluationComplete, DateTime nowUtc, CancellationToken ct = default,
        bool requireVerifiedBaseline = false);
}

/// <summary>
/// RSI-DIV-1 Technical Event producer (Backlog #6). Persists divergences as Technical Events in <c>SignalAuditEvents</c> using the
/// existing PM-028 conventions (RecordKind TechnicalEvent, EpisodeKey uniqueness, filtered open-identity index, ConfirmedSessionDate).
///
/// Ownership: it only creates, validates or closes rows whose type is <c>TE:RSI_*_DIVERGENCE</c>; the TECH-STATUS-1 producer is
/// scoped to its own types in the same way, so neither can touch the other's rows and neither touches recommendations.
/// Gated by <c>RsiDivergence:PublishEnabled</c> (default false): with the flag off this class never reads or writes the database.
///
/// Rules: an event exists only from its confirmation session; pivot evidence and capture time are written once; the structural end
/// session (<c>EpisodeEndedDate</c>) is distinct from the processing time (<c>StatusChangedAtUtc</c>); terminal episodes never reopen;
/// unavailable / unevaluated listings change nothing; divergences confirmed before the first publication session are baseline
/// history and are never back-filled.
/// </summary>
public sealed class RsiDivergenceEventProducer(AppDbContext db, RsiDivergenceShadowOptions options, ILogger<RsiDivergenceEventProducer> logger)
    : IRsiDivergenceEventProducer
{
    public const string BaselinePreferenceKey = "rsiDivergence.publishBaseline";
    /// <summary>Holds the baseline date it vouches for; written only by a pass that passed the completed-session and completeness checks.</summary>
    public const string BaselineVerifiedPreferenceKey = "rsiDivergence.publishBaselineVerified";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public bool Enabled => options.PublishEnabled;

    public async Task<RsiDivergencePublishResult> PublishAsync(
        string userId, FinalActionEvaluation evaluation, bool evaluationComplete, DateTime nowUtc, CancellationToken ct = default,
        bool requireVerifiedBaseline = false)
    {
        if (!Enabled) return RsiDivergencePublishResult.Skipped("Disabled");
        if (!evaluationComplete) return RsiDivergencePublishResult.Skipped("EvaluationIncomplete");

        var started = System.Diagnostics.Stopwatch.StartNew();
        var plan = RsiDivergenceEvaluationPlan.Build(evaluation, nowUtc);
        var evaluable = plan.Where(p => p.Listing is not null).ToList();
        if (evaluable.Count == 0) return RsiDivergencePublishResult.Skipped("NothingToEvaluate");

        // Detection is pure CPU on the scans already held: it runs once and feeds both the current-evidence list and the publication below.
        var evaluations = new List<(RsiDivergenceEvaluationPlan.Item Item, ShadowEvaluation Eval)>();
        var unavailable = plan.Count - evaluable.Count;
        foreach (var item in evaluable)
        {
            // A wide look-back lets a late run still end an open episode whose structural end passed many sessions ago; the baseline keeps old history out.
            var eval = Evaluate(item.Listing!, item.Expected, null, nowUtc, lookbackSessions: 250);
            if (!eval.Available) unavailable++;
            else evaluations.Add((item, eval));
        }
        var currentEvidence = CurrentEvidence(evaluations, nowUtc);

        await Gate.WaitAsync(ct);
        try
        {
            var symbols = plan.Select(p => p.Symbol.ToUpperInvariant()).Distinct().ToList();
            var (baseline, baselineStatus) = await LoadOrCreateBaselineAsync(userId, evaluable.Min(p => p.Expected), nowUtc, requireVerifiedBaseline, ct);
            if (baselineStatus == "Unverified")
                return RsiDivergencePublishResult.Skipped("BaselineUnverified") with { BaselineStatus = baselineStatus, Evidence = currentEvidence, Evaluated = evaluations.Count, Unavailable = unavailable };

            var existing = await db.SignalAuditEvents
                .Where(e => e.UserId == userId && e.RecordKind == SignalRecordKinds.TechnicalEvent
                    && (e.SignalType == SignalTypeCatalog.RsiBullishDivergenceKey || e.SignalType == SignalTypeCatalog.RsiBearishDivergenceKey)
                    && symbols.Contains(e.Symbol))
                .ToListAsync(ct);

            int evaluated = evaluations.Count, created = 0, updated = 0, validated = 0, duplicates = 0, skipped = 0;

            foreach (var (item, eval) in evaluations)
            {
                foreach (var e in eval.Events)
                {
                    if (e.ConfirmedSessionDate < baseline) { skipped++; continue; }
                    var row = existing.FirstOrDefault(x => x.EpisodeKey == e.EpisodeKey);
                    if (row is null)
                    {
                        var fresh = NewEvent(userId, e, item.EvidenceHealth, nowUtc);
                        // At most one open episode per (symbol, type): a still-open older one ends when a newer divergence is confirmed.
                        foreach (var open in existing.Where(x => x.Symbol == fresh.Symbol && x.SignalType == fresh.SignalType
                                     && x.EpisodeEndedDate is null && x.Status == SignalStatuses.Active).ToList())
                        {
                            open.EpisodeEndedDate = e.ConfirmedSessionDate;
                            RecommendationLifecycle.TryTransition(open, SignalStatuses.Invalidated, "Superseded by a newer divergence",
                                e.ConfirmedSessionDate, nowUtc, fresh);
                        }
                        if (e.Status != "Active") ApplyTerminal(fresh, e, nowUtc);
                        db.SignalAuditEvents.Add(fresh);
                        existing.Add(fresh);
                        created++;
                    }
                    else if (row.Status != SignalStatuses.Active)
                    {
                        duplicates++; // terminal episodes never reopen or change
                    }
                    else if (e.Status != "Active")
                    {
                        ApplyTerminal(row, e, nowUtc);
                        updated++;
                    }
                    else
                    {
                        row.LastValidatedAtUtc = nowUtc;
                        validated++;
                    }
                }
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (TechnicalEventProducer.IsUniqueViolation(ex))
            {
                DetachOwnPending();
                logger.LogWarning(ex, "[RsiDivergence] Duplicate episode detected; treated as already published.");
                return RsiDivergencePublishResult.Skipped("DuplicateSuppressed");
            }

            started.Stop();
            logger.LogInformation("[RsiDivergence] Published: {Created} new, {Updated} ended, {Validated} validated, {Duplicates} duplicate, {Skipped} baseline-skipped, {Unavailable} unavailable ({Ms:0.0} ms).",
                created, updated, validated, duplicates, skipped, unavailable, started.Elapsed.TotalMilliseconds);
            return new RsiDivergencePublishResult(true, null, evaluated, unavailable, created, updated, validated, duplicates, skipped, started.Elapsed.TotalMilliseconds)
            {
                BaselineStatus = baselineStatus,
                Evidence = currentEvidence,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never leave this producer's unsaved rows in the shared context: the EOD run saves it again later.
            DetachOwnPending();
            logger.LogError(ex, "[RsiDivergence] Publication failed; it is re-derived on the next complete pass.");
            return RsiDivergencePublishResult.Skipped("Failed");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static List<RsiDivergenceEvidenceDto> CurrentEvidence(
        List<(RsiDivergenceEvaluationPlan.Item Item, ShadowEvaluation Eval)> evaluations, DateTime nowUtc)
    {
        var cutoff = DateOnly.FromDateTime(nowUtc).AddDays(-RsiDivergenceEvidenceService.TerminalVisibleDays);
        var list = new List<RsiDivergenceEvidenceDto>();
        foreach (var (item, eval) in evaluations)
            foreach (var group in eval.Events.GroupBy(e => e.Direction))
            {
                var latest = group.OrderByDescending(e => e.ConfirmedSessionDate).First();
                if (latest.Status != "Active" && (latest.EpisodeEndedDate ?? latest.ConfirmedSessionDate) < cutoff) continue;
                list.Add(RsiDivergenceEvidenceService.FromProposed(latest, item.EvidenceHealth));
            }
        return list;
    }

    private async Task<(DateOnly Baseline, string Status)> LoadOrCreateBaselineAsync(
        string userId, DateOnly firstSession, DateTime nowUtc, bool requireVerified, CancellationToken ct)
    {
        var prefs = await db.UserPreferences
            .Where(p => p.UserId == userId && (p.PreferenceKey == BaselinePreferenceKey || p.PreferenceKey == BaselineVerifiedPreferenceKey))
            .ToListAsync(ct);
        var pref = prefs.FirstOrDefault(p => p.PreferenceKey == BaselinePreferenceKey);
        if (pref is not null && DateOnly.TryParse(pref.PreferenceValue, out var stored))
        {
            // A stored baseline is never rewritten. In verified mode it is only trusted when its verification marker names the same date.
            var verified = prefs.Any(p => p.PreferenceKey == BaselineVerifiedPreferenceKey && p.PreferenceValue == pref.PreferenceValue);
            return (stored, requireVerified && !verified ? "Unverified" : "Existing");
        }
        var value = firstSession.ToString("yyyy-MM-dd");
        db.UserPreferences.Add(new UserPreference { UserId = userId, PreferenceKey = BaselinePreferenceKey, PreferenceValue = value, UpdatedAt = nowUtc });
        if (requireVerified)
            db.UserPreferences.Add(new UserPreference { UserId = userId, PreferenceKey = BaselineVerifiedPreferenceKey, PreferenceValue = value, UpdatedAt = nowUtc });
        return (firstSession, "Created");
    }

    private static void ApplyTerminal(SignalAuditEvent ev, ProposedTechnicalEvent e, DateTime nowUtc)
    {
        var to = e.Status == "Expired" ? SignalStatuses.Expired : SignalStatuses.Invalidated;
        // The structural end session is kept as the episode end; the real processing time goes to StatusChangedAtUtc.
        ev.EpisodeEndedDate = e.EpisodeEndedDate;
        if (ev.Status == SignalStatuses.Active)
            RecommendationLifecycle.TryTransition(ev, to, e.StatusReason ?? to, e.EpisodeEndedDate ?? e.ConfirmedSessionDate, nowUtc);
        else
        {
            ev.Status = to;
            ev.StatusChangedAtUtc = nowUtc;
            ev.StatusReason = e.StatusReason;
        }
    }

    private static SignalAuditEvent NewEvent(string userId, ProposedTechnicalEvent e, string? evidenceHealth, DateTime nowUtc)
    {
        var context = JsonNode.Parse(e.ContextJson)!.AsObject();
        context["ruleVersion"] = e.RuleVersion;
        context["technicalDirection"] = e.TechnicalDirection;
        context["isActionable"] = false;
        context["confirmedSession"] = e.ConfirmedSessionDate.ToString("yyyy-MM-dd");
        context["captureLagSessions"] = e.CaptureLagSessions;
        context["captureTiming"] = e.CaptureLagSessions == 0 ? "SameSession" : "LateCapture";
        context["evidenceHealth"] = evidenceHealth;
        context["reasonCodes"] = new JsonArray("RSI_DIVERGENCE_CONFIRMED");
        context["note"] = "Technical Event: objective momentum evidence, not an investment recommendation. The Buy/Sell field is only the technical direction.";

        return new SignalAuditEvent
        {
            UserId = userId,
            Symbol = e.Symbol,
            AnalysisSymbol = e.AnalysisSymbol,
            Currency = e.Currency,
            SignalType = e.SignalType,
            SignalCategory = e.SignalCategory,
            Direction = e.Direction,
            SignalDate = e.ConfirmedSessionDate,
            CapturedAtUtc = nowUtc,
            SignalPrice = e.SignalPrice,
            BasisClose = e.BasisClose,
            Source = SignalSources.TechnicalAnalysis,
            Origin = SignalOrigins.Live,
            RuleVersion = e.RuleVersion,
            EpisodeKey = e.EpisodeKey,
            ContextJson = context.ToJsonString(),
            MyAction = SignalMyActions.NotApplicable,
            EligibilityStatus = SignalEligibility.Verified,
            RecordKind = SignalRecordKinds.TechnicalEvent,
            ConfirmedSessionDate = e.ConfirmedSessionDate,
            LastValidatedAtUtc = nowUtc,
        };
    }

    private void DetachOwnPending()
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var own = entry.Entity switch
            {
                SignalAuditEvent se => SignalTypeCatalog.IsRsiDivergenceType(se.SignalType),
                UserPreference up => up.PreferenceKey is BaselinePreferenceKey or BaselineVerifiedPreferenceKey,
                _ => false,
            };
            if (!own) continue;
            if (entry.State == EntityState.Added) entry.State = EntityState.Detached;
            else
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }
}
