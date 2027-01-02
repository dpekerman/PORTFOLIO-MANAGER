using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services;

public interface ITradingDecisionMonitorService
{
    Task<IReadOnlyList<TradingDecisionMonitorTarget>> GetTargetsAsync(
        string userId, CancellationToken ct);
    Task<TradingDecisionMonitorRunResult> RunIntradayAsync(
        string userId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct);
    Task<int> ProcessEodConfirmationAsync(
        string userId, FinalActionSnapshotDto snapshot, CancellationToken ct);
}

public sealed class TradingDecisionMonitorService(
    AppDbContext db,
    ITradingDecisionsService decisions,
    ITradingDecisionIntradayQuoteValidator quoteValidator,
    ITradingDecisionNotificationOutbox outbox,
    TradingDecisionMonitorOptions options,
    TimeProvider clock,
    ILogger<TradingDecisionMonitorService> logger) : ITradingDecisionMonitorService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates =
        new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<TradingDecisionMonitorTarget>> GetTargetsAsync(
        string userId, CancellationToken ct)
    {
        if (!options.Enabled)
            return [];

        var board = await decisions.GetForMonitoringAsync(userId, ct);
        var targets = new List<TradingDecisionMonitorTarget>();
        foreach (var row in board.Rows)
        {
            var exchange = TradingCalendar.ExchangeFor(row.Symbol).ToString();
            foreach (var level in row.TechnicalLevels ?? [])
            {
                if (level.Classification == "VerifiedStructural")
                {
                    if (!row.TechnicalMonitoringEligible && !row.HasManualPlan)
                        continue;
                    if (!level.IsDistanceComparable
                        || level.PriceBasis != "ListingComparable"
                        || level.Currency is null
                        || level.EvidenceSession is null
                        || level.AnchorPrice is not > 0m
                        || TradingCalendar.LastCompletedSession(clock.GetUtcNow().UtcDateTime,
                            TradingCalendar.ExchangeFor(row.Symbol)) != level.EvidenceSession)
                        continue;

                    var anchor = level.AnchorPrice.Value;
                    targets.Add(new(
                        userId, row.Symbol, row.CompanyName, exchange, level.Currency,
                        TradingDecisionMonitorSourceTypes.Technical,
                        level.LevelKey, level.Kind, level.Classification, level.Label,
                        level.LowerPrice ?? anchor, level.UpperPrice ?? anchor, anchor,
                        level.PriceBasis, level.Atr, TradingDecisionMonitorPolicy.ResolveDirection(
                            TechnicalTargetShell(level, userId, row.Symbol, row.CompanyName, exchange)),
                        level.EvidenceSession.Value, level.PolicyVersion ?? TradingDecisionMonitorPolicy.PolicyVersion,
                        AppAction(row), row.AppActionId, null, null, null, null, null, false));
                }
                else if (level.Classification == "UserEnteredPersonal"
                         && TryPlan(row, level, out var plan))
                {
                    var anchor = level.AnchorPrice ?? 0m;
                    var target = new TradingDecisionMonitorTarget(
                        userId, row.Symbol, row.CompanyName, exchange, plan.Currency,
                        TradingDecisionMonitorSourceTypes.ManualPlan,
                        level.LevelKey, level.Kind, level.Classification, level.Label,
                        anchor, anchor, anchor, level.PriceBasis, null, null,
                        DateOnly.FromDateTime(plan.UpdatedAtUtc),
                        TradingDecisionMonitorPolicy.PersonalPolicyVersion, AppAction(row), row.AppActionId,
                        plan.Id, plan.Intent, plan.ManualAction, plan.NextCondition, plan.Notes,
                        plan.IsIllustrative);
                    targets.Add(target with { TriggerDirection = level.TriggerDirection });
                }
            }
        }
        return targets
            .GroupBy(t => t.LevelKey, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToArray();
    }

    public async Task<TradingDecisionMonitorRunResult> RunIntradayAsync(
        string userId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct)
    {
        var gate = Gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct))
            return new(0, 0, 0, 0, 0, 0, 0, ["A PM-009 monitor check is already running."]);

        var now = clock.GetUtcNow().UtcDateTime;
        var run = new TradingDecisionMonitorRun
        {
            UserId = userId,
            StartedAtUtc = now,
            TradingDate = TradingCalendar.TorontoDate(now),
            Status = TradingDecisionMonitorRunStatuses.Healthy,
        };
        var warnings = new List<string>();
        try
        {
            var targets = await GetTargetsAsync(userId, ct);
            var symbols = targets.Select(t => t.Symbol)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            run.SymbolsRequested = symbols.Length;
            var keys = targets.Select(MonitorKey).ToArray();
            var personalLevels = targets
                .Where(t => t.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
                .Select(t => t.LevelKey).ToArray();
            var states = await db.TradingDecisionMonitorStates
                .Where(s => s.UserId == userId && (keys.Contains(s.MonitorKey)
                    || s.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan && personalLevels.Contains(s.LevelKey)))
                .ToDictionaryAsync(s => s.MonitorKey, StringComparer.Ordinal, ct);
            var transitions = 0;
            var events = 0;
            var deliveries = 0;
            var ambiguous = 0;
            var expectedExclusions = new List<string>();
            var usable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var qualityByListingAndCurrency =
                new Dictionary<(string Symbol, string Currency), TradingDecisionQuoteValidation>();

            foreach (var target in targets)
            {
                var direction = TradingDecisionMonitorPolicy.ResolveDirection(target);
                if (direction is null)
                {
                    ambiguous++;
                    warnings.Add($"{target.Symbol} {target.Label}: ManualTriggerDirectionUnresolved");
                    continue;
                }
                var monitorKey = MonitorKey(target);
                states.TryGetValue(monitorKey, out var state);
                if (target.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan)
                    state = ResumePersonalState(target, direction, state, states.Values, now);
                if (!quotes.TryGetValue(target.Symbol, out var quote))
                {
                    warnings.Add($"{target.Symbol}: no quote in shared observation cycle.");
                    if (TradingCalendar.IsRegularSessionOpen(now, target.Symbol)
                        && InterruptConfirmationIfNeeded(state, now, direction))
                        transitions++;
                    continue;
                }

                var quoteKey = (target.Symbol.ToUpperInvariant(), target.Currency.ToUpperInvariant());
                if (!qualityByListingAndCurrency.TryGetValue(quoteKey, out var quality))
                {
                    quality = await quoteValidator.ValidateAsync(target, quote, now, ct);
                    qualityByListingAndCurrency[quoteKey] = quality;
                }
                if (!quality.IsUsable)
                {
                    if (IsExpectedClosedSession(target, quality, now))
                    {
                        if (!expectedExclusions.Any(w => w.StartsWith($"{target.Symbol}:", StringComparison.Ordinal)))
                            expectedExclusions.Add($"{target.Symbol}: {quality.Reason}");
                    }
                    else if (!warnings.Any(w => w.StartsWith($"{target.Symbol}:", StringComparison.Ordinal)))
                    {
                        warnings.Add($"{target.Symbol}: {quality.Reason}");
                    }
                    if (!IsExpectedClosedSession(target, quality, now)
                        && InterruptConfirmationIfNeeded(state, now, direction))
                        transitions++;
                    continue;
                }
                usable.Add(target.Symbol);
                state ??= CreateState(target, direction, monitorKey, now);
                if (db.Entry(state).State == EntityState.Detached)
                    db.TradingDecisionMonitorStates.Add(state);

                if (target.SourceType != TradingDecisionMonitorSourceTypes.ManualPlan)
                    ResetForNewSessionIfNeeded(state, quality.ProviderTimestampUtc, now);
                else if (DiscardIncomparablePriorObservation(state, quality, quote.PreviousClose) is { } discarded)
                    warnings.Add($"{target.Symbol}: {discarded}");
                var transition = TradingDecisionMonitorPolicy.Evaluate(
                    target with { TriggerDirection = direction }, state, quality.Price, options,
                    quality.ProviderTimestampUtc);
                ApplyState(state, transition, target, quality, direction, now);
                if (transition.PreviousState != transition.CurrentState || transition.Rearmed)
                    transitions++;
                if (transition.ShouldPersistEvent)
                {
                    var monitorEvent = CreateEvent(target, state, quality, transition, direction, now);
                    db.TradingDecisionMonitorEvents.Add(monitorEvent);
                    state.LastEventKey = monitorEvent.EventKey;
                    try
                    {
                        var delivery = await outbox.QueueAsync(monitorEvent, ct);
                        if (delivery is not null
                            && (ReferenceEquals(delivery.Event, monitorEvent)
                                || string.Equals(delivery.Event.EventKey, monitorEvent.EventKey,
                                    StringComparison.Ordinal)))
                            deliveries++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(ex,
                            "[Pm009Monitor] Notification precedence/outbox failed for {EventKey}; observation state will still commit.",
                            monitorEvent.EventKey);
                        warnings.Add($"{target.Symbol}: PM-009 observation committed; delivery precedence deferred.");
                    }
                    events++;
                }
                states[monitorKey] = state;
            }

            run.UsableQuotes = usable.Count;
            run.StatesEvaluated = targets.Count - ambiguous;
            run.TransitionsCreated = transitions;
            run.EventsCreated = events;
            run.DeliveriesCreated = deliveries;
            run.SuppressedAmbiguousDirections = ambiguous;
            run.Status = usable.Count == 0 && warnings.Count > ambiguous
                ? TradingDecisionMonitorRunStatuses.QuotesUnavailable
                : warnings.Count > 0 ? TradingDecisionMonitorRunStatuses.Degraded
                    : TradingDecisionMonitorRunStatuses.Healthy;
            var diagnostics = warnings.ToList();
            if (expectedExclusions.Count > 0)
                diagnostics.Insert(0,
                    $"Expected closed-session exclusions ({expectedExclusions.Count}): {string.Join(" | ", expectedExclusions)}");
            if (targets.Count == 0)
                diagnostics.Add("No eligible monitoring targets.");
            run.Detail = Truncate(diagnostics.Count == 0 ? null : string.Join(" | ", diagnostics));
            run.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            db.TradingDecisionMonitorRuns.Add(run);
            await db.SaveChangesAsync(ct);
            if (options.LiveDeliveryEnabled
                && options.DeliveryMode == TradingDecisionNotificationModes.Live)
            {
                try
                {
                    await outbox.DispatchPendingAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex,
                        "[Pm009Monitor] Outbox dispatch failed after monitoring state/events were committed.");
                    warnings.Add("PM-009 monitoring committed, but outbox dispatch failed.");
                }
            }
            return new(symbols.Length, usable.Count, run.StatesEvaluated, transitions, events, deliveries,
                ambiguous, warnings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "[Pm009Monitor] Intraday processing failed.");
            run.Status = TradingDecisionMonitorRunStatuses.Failed;
            run.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            run.Detail = Truncate(ex.Message);
            db.TradingDecisionMonitorRuns.Add(run);
            try { await db.SaveChangesAsync(CancellationToken.None); }
            catch (Exception saveEx) { logger.LogError(saveEx, "Could not persist PM-009 monitor failure run."); }
            return new(0, 0, 0, 0, 0, 0, 0, [ex.Message]);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<int> ProcessEodConfirmationAsync(
        string userId, FinalActionSnapshotDto snapshot, CancellationToken ct)
    {
        if (!options.Enabled)
            return 0;

        var actionable = snapshot.Watchlist.Concat(snapshot.Portfolio)
            .Where(r => r.IsActionable && r.Direction.Equals("Buy", StringComparison.OrdinalIgnoreCase)
                && r.EvidenceHealth is "Fresh" or null
                && !r.IsHistoricalWarning)
            .ToDictionary(r => r.Symbol, StringComparer.OrdinalIgnoreCase);
        if (actionable.Count == 0)
            return 0;

        var symbols = actionable.Keys.ToArray();
        var states = await db.TradingDecisionMonitorStates
            .Where(s => s.UserId == userId && symbols.Contains(s.Symbol)
                && s.SourceType == TradingDecisionMonitorSourceTypes.Technical
                && s.CurrentState != TradingDecisionMonitorStates.Invalidated)
            .ToListAsync(ct);
        var created = 0;
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var state in states)
        {
            if (!actionable.TryGetValue(state.Symbol, out var finalAction)
                || state.LastObservedPrice is not > 0m
                || state.LastQuoteTimestampUtc is null)
                continue;

            var eventKey = Hash(string.Join('|', "eod", userId, state.EpisodeKey,
                finalAction.FinalActionId, finalAction.DataAsOfDate?.ToString("yyyy-MM-dd") ?? ""));
            if (await db.TradingDecisionMonitorEvents.AnyAsync(e => e.EventKey == eventKey, ct))
                continue;

            var monitorEvent = CreateEodEvent(state, finalAction, eventKey, now);
            state.PreviousState = state.CurrentState;
            state.CurrentState = TradingDecisionMonitorStates.ConfirmationPending;
            state.StateEnteredAtUtc = now;
            state.LastEventKey = eventKey;
            state.UpdatedAtUtc = now;
            db.TradingDecisionMonitorEvents.Add(monitorEvent);
            await outbox.QueueAsync(monitorEvent, ct);
            created++;
        }
        await db.SaveChangesAsync(ct);
        if (created > 0 && options.LiveDeliveryEnabled
            && options.DeliveryMode == TradingDecisionNotificationModes.Live)
        {
            try
            {
                await outbox.DispatchPendingAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex,
                    "[Pm009Monitor] EOD event state committed, but live outbox dispatch failed.");
            }
        }
        return created;
    }

    /// <summary>
    /// A personal level keeps its state as long as what is monitored is unchanged, whatever else about the plan was
    /// edited. The state key carries the edit date, so the latest state of the level is matched on its configuration.
    /// After a change, an older state with this key starts over: nothing observed before applies to the new level.
    /// </summary>
    private static TradingDecisionMonitorState? ResumePersonalState(
        TradingDecisionMonitorTarget target, string direction, TradingDecisionMonitorState? sameKey,
        IEnumerable<TradingDecisionMonitorState> history, DateTime now)
    {
        var latest = history
            .Where(s => s.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan && s.LevelKey == target.LevelKey)
            .MaxBy(s => (s.UpdatedAtUtc, s.LastQuoteTimestampUtc));
        if (latest is null)
            return sameKey;
        if (string.Equals(latest.Symbol, target.Symbol, StringComparison.OrdinalIgnoreCase)
            && string.Equals(latest.Currency, target.Currency, StringComparison.OrdinalIgnoreCase)
            && latest.AnchorPrice == target.AnchorPrice
            && latest.TriggerDirection == direction
            && latest.PolicyVersion == CombinedPolicyVersion(target))
            return latest;
        if (sameKey is not null)
            StartOver(sameKey, now);
        return sameKey;
    }

    /// <summary>
    /// Forgets what was observed and begins a new episode, so a later event can never reuse an earlier event's identity
    /// (the idempotency key is unique in the database).
    /// </summary>
    public static void StartOver(TradingDecisionMonitorState state, DateTime now)
    {
        state.EpisodeSequence++;
        state.EpisodeKey = Hash(string.Join('|', state.MonitorKey, state.EvidenceSession,
            state.EpisodeSequence, now.Ticks));
        state.PreviousState = state.CurrentState = TradingDecisionMonitorStates.Wait;
        state.StateEnteredAtUtc = now;
        state.FirstTouchedAtUtc = null;
        state.FirstCrossedAtUtc = null;
        state.LastObservedPrice = null;
        state.LastQuoteTimestampUtc = null;
        state.LastEventKey = null;
    }

    private static TradingDecisionMonitorState CreateState(
        TradingDecisionMonitorTarget target, string direction, string monitorKey, DateTime now) =>
        new()
        {
            MonitorKey = monitorKey,
            UserId = target.UserId,
            Symbol = target.Symbol,
            CompanyName = target.CompanyName,
            Exchange = target.Exchange,
            Currency = target.Currency,
            SourceType = target.SourceType,
            LevelKey = target.LevelKey,
            LevelKind = target.LevelKind,
            Classification = target.Classification,
            Label = target.Label,
            LowerPrice = target.LowerPrice,
            UpperPrice = target.UpperPrice,
            AnchorPrice = target.AnchorPrice,
            PriceBasis = target.PriceBasis,
            Atr = target.Atr,
            TriggerDirection = direction,
            EvidenceSession = target.EvidenceSession,
            PolicyVersion = CombinedPolicyVersion(target),
            EpisodeKey = Hash(string.Join('|', monitorKey, target.EvidenceSession, 1)),
            EpisodeSequence = 1,
            StateEnteredAtUtc = now,
            ApplicationFinalAction = target.ApplicationFinalAction,
            ApplicationFinalActionId = target.ApplicationFinalActionId,
            ManualPlanId = target.ManualPlanId,
            ManualIntent = target.ManualIntent,
            ManualAction = target.ManualAction,
            ManualNextCondition = target.ManualNextCondition,
            ManualNotes = target.ManualNotes,
            IsIllustrative = target.IsIllustrative,
            UpdatedAtUtc = now,
        };

    private void ApplyState(
        TradingDecisionMonitorState state,
        TradingDecisionTransitionResult transition,
        TradingDecisionMonitorTarget target,
        TradingDecisionQuoteValidation quality,
        string direction,
        DateTime now)
    {
        var advancesProviderObservation = state.LastQuoteTimestampUtc is null
            || quality.ProviderTimestampUtc > state.LastQuoteTimestampUtc.Value;
        if (transition.Rearmed)
        {
            state.EpisodeSequence++;
            state.EpisodeKey = Hash(string.Join('|', state.MonitorKey, target.EvidenceSession,
                state.EpisodeSequence));
        }
        if (transition.ResetConfirmation)
        {
            state.FirstTouchedAtUtc = null;
            state.FirstCrossedAtUtc = null;
        }
        if (transition.PreviousState != transition.CurrentState || transition.Rearmed)
            state.PreviousState = transition.PreviousState;
        state.CurrentState = transition.CurrentState;
        if (transition.PreviousState != transition.CurrentState)
            state.StateEnteredAtUtc = target.SourceType == TradingDecisionMonitorSourceTypes.Technical
                ? quality.ProviderTimestampUtc
                : now;
        if (transition.IsQualifyingObservation)
        {
            // Monitor-v2 stores the first two qualifying provider timestamps in the existing touch/cross fields.
            if (state.FirstTouchedAtUtc is null)
                state.FirstTouchedAtUtc = quality.ProviderTimestampUtc;
            else if (state.FirstCrossedAtUtc is null
                     && quality.ProviderTimestampUtc > state.FirstTouchedAtUtc)
                state.FirstCrossedAtUtc = quality.ProviderTimestampUtc;
        }
        else if (transition.ShouldPersistEvent
                 && target.SourceType != TradingDecisionMonitorSourceTypes.Technical)
        {
            state.FirstTouchedAtUtc ??= now;
            if (transition.CurrentState is TradingDecisionMonitorStates.BreakoutTest
                or TradingDecisionMonitorStates.Invalidated)
                state.FirstCrossedAtUtc ??= now;
        }
        state.TriggerDirection = direction;
        if (advancesProviderObservation)
        {
            state.LastObservedPrice = quality.Price;
            state.LastQuoteTimestampUtc = quality.ProviderTimestampUtc;
        }
        state.LastProcessedAtUtc = now;
        state.ApplicationFinalAction = target.ApplicationFinalAction;
        state.ApplicationFinalActionId = target.ApplicationFinalActionId;
        state.UpdatedAtUtc = now;
    }

    private static void ResetForNewSessionIfNeeded(
        TradingDecisionMonitorState state, DateTime providerAtUtc, DateTime now)
    {
        if (state.LastQuoteTimestampUtc is not { } previous
            || TradingCalendar.TorontoDate(previous) == TradingCalendar.TorontoDate(providerAtUtc))
            return;

        state.EpisodeSequence++;
        state.EpisodeKey = Hash(string.Join('|', state.MonitorKey, state.EvidenceSession,
            state.EpisodeSequence, TradingCalendar.TorontoDate(providerAtUtc)));
        state.PreviousState = state.CurrentState;
        state.CurrentState = TradingDecisionMonitorStates.Wait;
        state.StateEnteredAtUtc = now;
        state.FirstTouchedAtUtc = null;
        state.FirstCrossedAtUtc = null;
        state.LastEventKey = null;
        state.LastObservedPrice = null;
        state.LastQuoteTimestampUtc = null;
    }

    /// <summary>
    /// A personal state survives session changes so a gap through the level can be detected. The earlier observation is
    /// used only when it is from the immediately preceding session and on the same price basis as today's quote; otherwise
    /// it is dropped and no crossing is claimed. Returns a warning when the drop needs the user's attention.
    /// </summary>
    private static string? DiscardIncomparablePriorObservation(
        TradingDecisionMonitorState state, TradingDecisionQuoteValidation quality, decimal previousClose)
    {
        if (state.LastQuoteTimestampUtc is not { } prior
            || TradingCalendar.TorontoDate(prior) == TradingCalendar.TorontoDate(quality.ProviderTimestampUtc))
            return null;

        string? warning = null;
        if (TradingDecisionMonitorPolicy.IsPreviousSession(prior, quality.ProviderTimestampUtc, state.Symbol))
        {
            // The provider restates the previous close after a split; a real gap leaves it unchanged.
            if (previousClose <= 0m || state.LastObservedPrice is not { } observed)
                warning = "gap check skipped: no previous close to verify the prior session's price.";
            else if (IsCorporateActionRestatement(observed / previousClose))
                warning = "gap check skipped: possible stock split or other corporate action; verify the saved level.";
            else
                return null;
        }

        state.LastObservedPrice = null;
        state.LastQuoteTimestampUtc = null;
        return warning;
    }

    // 6:5, 5:4 and 4:3 splits are smaller than the shared split factors; matched tightly so a real move is not mistaken.
    private static bool IsCorporateActionRestatement(decimal ratio) =>
        CloseOutcomeCalculator.IsSplitLikeRatio(ratio)
        || new[] { 6m / 5m, 5m / 4m, 4m / 3m }.Any(f =>
            Math.Abs(ratio / f - 1m) <= 0.04m || Math.Abs(ratio * f - 1m) <= 0.04m);

    private static bool InterruptConfirmationIfNeeded(
        TradingDecisionMonitorState? state, DateTime now, string direction)
    {
        if (state is null
            || state.SourceType != TradingDecisionMonitorSourceTypes.Technical
            || !state.PolicyVersion.StartsWith(
                $"{TradingDecisionMonitorPolicy.PolicyVersion}|", StringComparison.Ordinal)
            || state.CurrentState is not TradingDecisionMonitorStates.SupportTest
                and not TradingDecisionMonitorStates.BreakoutTest
                and not TradingDecisionMonitorStates.ConfirmationPending)
            return false;

        var resetState = direction == TradingDecisionTriggerDirections.Down
            ? TradingDecisionMonitorStates.SupportTest
            : TradingDecisionMonitorStates.BreakoutTest;
        var changed = state.CurrentState != resetState;
        state.PreviousState = state.CurrentState;
        state.CurrentState = resetState;
        state.StateEnteredAtUtc = now;
        state.FirstTouchedAtUtc = null;
        state.FirstCrossedAtUtc = null;
        state.LastProcessedAtUtc = now;
        state.UpdatedAtUtc = now;
        return changed;
    }

    private static TradingDecisionMonitorEvent CreateEvent(
        TradingDecisionMonitorTarget target,
        TradingDecisionMonitorState state,
        TradingDecisionQuoteValidation quote,
        TradingDecisionTransitionResult transition,
        string direction,
        DateTime now)
    {
        var eventKey = Hash(string.Join('|', target.UserId, state.EpisodeKey, transition.CurrentState,
            target.LevelKey, quote.ProviderTimestampUtc.Ticks));
        var reasons = JsonSerializer.Serialize(new[] { transition.Reason }, Json);
        return new()
        {
            EventKey = eventKey,
            IdempotencyKey = Hash(string.Join('|', target.UserId, state.EpisodeKey,
                transition.EventType, transition.CurrentState)),
            UserId = target.UserId,
            Symbol = target.Symbol,
            CompanyName = target.CompanyName,
            Exchange = target.Exchange,
            Currency = target.Currency,
            SourceType = target.SourceType,
            LevelKey = target.LevelKey,
            LevelKind = target.LevelKind,
            Classification = target.Classification,
            Label = target.Label,
            LowerPrice = target.LowerPrice,
            UpperPrice = target.UpperPrice,
            AnchorPrice = target.AnchorPrice,
            PriceBasis = target.PriceBasis,
            Atr = target.Atr,
            TriggerDirection = direction,
            EvidenceSession = target.EvidenceSession,
            PolicyVersion = CombinedPolicyVersion(target),
            EpisodeKey = state.EpisodeKey,
            EpisodeSequence = state.EpisodeSequence,
            PreviousState = transition.PreviousState,
            CurrentState = transition.CurrentState,
            EventType = transition.EventType ?? TradingDecisionMonitorEventTypes.TechnicalReview,
            Severity = transition.Severity ?? TradingDecisionEventSeverities.Review,
            ObservedPrice = quote.Price,
            QuoteTimestampUtc = quote.ProviderTimestampUtc,
            QuoteFetchedAtUtc = now,
            ObservedReason = transition.Reason,
            ReasonsJson = reasons,
            ApplicationFinalAction = target.ApplicationFinalAction,
            ApplicationFinalActionId = target.ApplicationFinalActionId,
            ManualPlanId = target.ManualPlanId,
            ManualIntent = target.ManualIntent,
            ManualAction = target.ManualAction,
            ManualNextCondition = target.ManualNextCondition,
            ManualNotes = target.ManualNotes,
            IsIllustrative = target.IsIllustrative,
            CreatedAtUtc = now,
        };
    }

    private static TradingDecisionMonitorEvent CreateEodEvent(
        TradingDecisionMonitorState state,
        FinalActionResultDto finalAction,
        string eventKey,
        DateTime now)
    {
        return new()
        {
            EventKey = eventKey,
            IdempotencyKey = Hash(string.Join('|', state.UserId, state.EpisodeKey, "eod",
                finalAction.FinalActionId, finalAction.DataAsOfDate)),
            UserId = state.UserId,
            Symbol = state.Symbol,
            CompanyName = state.CompanyName,
            Exchange = state.Exchange,
            Currency = state.Currency,
            SourceType = state.SourceType,
            LevelKey = state.LevelKey,
            LevelKind = state.LevelKind,
            Classification = state.Classification,
            Label = state.Label,
            LowerPrice = state.LowerPrice,
            UpperPrice = state.UpperPrice,
            AnchorPrice = state.AnchorPrice,
            PriceBasis = state.PriceBasis,
            Atr = state.Atr,
            TriggerDirection = state.TriggerDirection,
            EvidenceSession = state.EvidenceSession,
            PolicyVersion = state.PolicyVersion,
            EpisodeKey = state.EpisodeKey,
            EpisodeSequence = state.EpisodeSequence,
            PreviousState = state.CurrentState,
            CurrentState = TradingDecisionMonitorStates.ConfirmationPending,
            EventType = TradingDecisionMonitorEventTypes.ConfirmedEntry,
            Severity = TradingDecisionEventSeverities.Confirmed,
            ObservedPrice = state.LastObservedPrice!.Value,
            QuoteTimestampUtc = finalAction.QuoteTimestampUtc ?? state.LastQuoteTimestampUtc!.Value,
            QuoteFetchedAtUtc = finalAction.QuoteFetchedAtUtc ?? now,
            ObservedReason = "Existing authoritative EOD evaluation confirmed an actionable entry after normal publication.",
            ReasonsJson = JsonSerializer.Serialize(finalAction.ReasonCodes ?? [], Json),
            ApplicationFinalAction = finalAction.FinalAction,
            ApplicationFinalActionId = finalAction.FinalActionId,
            ManualPlanId = state.ManualPlanId,
            ManualIntent = state.ManualIntent,
            ManualAction = state.ManualAction,
            ManualNextCondition = state.ManualNextCondition,
            ManualNotes = state.ManualNotes,
            IsIllustrative = state.IsIllustrative,
            CreatedAtUtc = now,
        };
    }

    private static bool TryPlan(
        TradingDecisionRowDto row, TradingDecisionTechnicalLevelDto level,
        out TradingDecisionPlanDto plan)
    {
        var prefix = "manual:";
        plan = null!;
        if (!level.LevelKey.StartsWith(prefix, StringComparison.Ordinal)
            || !long.TryParse(level.LevelKey.AsSpan(prefix.Length, level.LevelKey.IndexOf(':', prefix.Length) - prefix.Length),
                out var id))
            return false;
        plan = row.ManualPlans?.FirstOrDefault(p => p.Id == id)!;
        return plan is not null
            && plan.IsActive
            && plan.IdentityStatus == TradingDecisionIdentityStatuses.Verified
            && level.AnchorPrice is > 0m;
    }

    private static TradingDecisionMonitorTarget TechnicalTargetShell(
        TradingDecisionTechnicalLevelDto level, string userId, string symbol, string company, string exchange) =>
        new(userId, symbol, company, exchange, level.Currency ?? "",
            TradingDecisionMonitorSourceTypes.Technical, level.LevelKey, level.Kind,
            level.Classification, level.Label,
            level.LowerPrice ?? level.AnchorPrice ?? 0m,
            level.UpperPrice ?? level.AnchorPrice ?? 0m,
            level.AnchorPrice ?? 0m, level.PriceBasis, level.Atr, null,
            level.EvidenceSession ?? default, level.PolicyVersion ?? TradingDecisionMonitorPolicy.PolicyVersion,
            null, null, null, null, null, null, null, false);

    private static string? AppAction(TradingDecisionRowDto row) =>
        row.AppAction == "No app recommendation" ? null : row.AppAction;

    private static bool IsExpectedClosedSession(
        TradingDecisionMonitorTarget target,
        TradingDecisionQuoteValidation quality,
        DateTime nowUtc)
    {
        if (quality.Reason is null
            || (!quality.Reason.StartsWith("ClosedSession:", StringComparison.OrdinalIgnoreCase)
                && !quality.Reason.StartsWith("OutOfSession:", StringComparison.OrdinalIgnoreCase)))
            return false;

        return !TradingCalendar.IsRegularSessionOpen(nowUtc, target.Symbol);
    }

    private static string MonitorKey(TradingDecisionMonitorTarget target)
    {
        var identity = new List<string>
        {
            target.UserId,
            target.Symbol.ToUpperInvariant(),
            target.SourceType,
            target.LevelKey,
            target.EvidenceSession.ToString(),
            target.PolicyVersion,
        };
        if (TradingDecisionMonitorPolicy.IsTechnicalConfirmationEligible(target))
            identity.Add(TradingDecisionMonitorPolicy.PolicyVersion);
        identity.AddRange(
        [
            target.Currency,
            target.LowerPrice.ToString(
                "0.0000", System.Globalization.CultureInfo.InvariantCulture),
            target.UpperPrice.ToString(
                "0.0000", System.Globalization.CultureInfo.InvariantCulture),
            target.AnchorPrice.ToString(
                "0.0000", System.Globalization.CultureInfo.InvariantCulture),
            TradingDecisionMonitorPolicy.ResolveDirection(target) ?? "Unresolved",
        ]);
        return Hash(string.Join('|', identity));
    }

    private static string CombinedPolicyVersion(TradingDecisionMonitorTarget target) =>
        TradingDecisionMonitorPolicy.IsTechnicalConfirmationEligible(target)
            ? $"{TradingDecisionMonitorPolicy.PolicyVersion}|{target.PolicyVersion}"
            : target.PolicyVersion;

    private static string Hash(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    private static string? Truncate(string? value) =>
        value is null ? null : value.Length <= 1000 ? value : value[..1000];
}
