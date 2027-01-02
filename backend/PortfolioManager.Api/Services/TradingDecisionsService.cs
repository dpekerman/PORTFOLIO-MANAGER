using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Opportunities;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services;

/// <summary>
/// Backend-composed PM-009 board. It never evaluates FINAL ACTION or builds a second recommendation engine.
/// </summary>
public sealed class TradingDecisionsService(
    IOpenDecisionsService openDecisions,
    IOpportunityService opportunities,
    IPortfolioSnapshotService portfolioSnapshots,
    IWatchlistSnapshotService watchlistSnapshots,
    ISwingTradingService swingTrading,
    ITradingDecisionPlanService manualPlans,
    ITradingDecisionTechnicalEvidenceService technicalEvidence,
    IMarketDataProvider marketData,
    AppDbContext db,
    ILogger<TradingDecisionsService> logger,
    TradingDecisionMonitorOptions? monitorOptions = null,
    IFinalActionService? finalActions = null) : ITradingDecisionsService
{
    public const string HiddenPreferenceKey = "tradingDecisions.hidden.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> WatchActions =
        new(["BUY WATCH", "REVERSAL WATCH"], StringComparer.Ordinal);

    public Task<TradingDecisionsResponse> GetAsync(string userId, CancellationToken ct) =>
        BuildAsync(userId, freshQuotes: false, includeHidden: false, ct);

    public Task<TradingDecisionsResponse> GetForMonitoringAsync(string userId, CancellationToken ct) =>
        BuildAsync(userId, freshQuotes: false, includeHidden: true, ct);

    public Task<TradingDecisionsResponse> RefreshQuotesAsync(string userId, CancellationToken ct) =>
        BuildAsync(userId, freshQuotes: true, includeHidden: false, ct);

    public async Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildTechnicalEvidenceAsync(
        string userId, CancellationToken ct)
    {
        var opportunity = await opportunities.GetLatestAsync(userId, ct);
        var details = (await opportunities.GetLatestDetailsAsync(userId, ct))
            .GroupBy(detail => detail.Row.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var rows = opportunity.Rows
            .GroupBy(row => row.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var manualSymbols = (await manualPlans.GetActiveAsync(userId, ct))
            .Where(plan => !rows.TryGetValue(plan.Symbol, out var row)
                           || !HasCurrentOpportunityTechnicalEvidence(plan, row, details.GetValueOrDefault(plan.Symbol)))
            .Select(plan => plan.Symbol)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return await technicalEvidence.RebuildAsync(userId, manualSymbols, ct);
    }

    public async Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureTechnicalEvidenceAsync(
        string userId, string symbol, CancellationToken ct)
    {
        var normalized = symbol.Trim().ToUpperInvariant();
        var plan = (await manualPlans.GetActiveAsync(userId, ct))
            .FirstOrDefault(item => string.Equals(item.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
        if (plan is null)
            throw new TradingDecisionTechnicalEvidenceException(
                $"{normalized}: no active manual plan.");

        var opportunity = await opportunities.GetLatestAsync(userId, ct);
        var row = opportunity.Rows.FirstOrDefault(item =>
            string.Equals(item.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
        if (row is not null)
        {
            var detail = (await opportunities.GetLatestDetailsAsync(userId, ct))
                .FirstOrDefault(item => string.Equals(item.Row.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
            if (HasCurrentOpportunityTechnicalEvidence(plan, row, detail))
                return new(1, 1, 0, 0, []);
        }

        return await technicalEvidence.EnsureAsync(userId, normalized, ct);
    }

    public async Task HideAsync(string userId, string rowKey, CancellationToken ct)
    {
        var board = await BuildAsync(userId, freshQuotes: false, includeHidden: false, ct);
        var row = board.Rows.FirstOrDefault(r => string.Equals(r.RowKey, rowKey, StringComparison.Ordinal));
        if (row is null)
            throw new ArgumentException("The decision is not present on today's board.");

        var now = DateTime.UtcNow;
        var today = BoardTradingDate(now);
        var state = await ReadHiddenAsync(userId, ct);
        if (!state.Hide(rowKey, row.Symbol, now)) return;

        var preference = await db.UserPreferences.SingleOrDefaultAsync(
            p => p.UserId == userId && p.PreferenceKey == HiddenPreferenceKey, ct);
        var stored = new HiddenStateDto(
            today.ToString("yyyy-MM-dd"),
            state.Hidden.Order(StringComparer.Ordinal).ToArray(),
            new Dictionary<string, string>(state.Sessions, StringComparer.Ordinal));
        if (preference is null)
            db.UserPreferences.Add(new UserPreference
            {
                UserId = userId,
                PreferenceKey = HiddenPreferenceKey,
                PreferenceValue = JsonSerializer.Serialize(stored, Json),
            });
        else
        {
            preference.PreferenceValue = JsonSerializer.Serialize(stored, Json);
            preference.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<TradingDecisionsResponse> BuildAsync(
        string userId, bool freshQuotes, bool includeHidden, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = BoardTradingDate(now);
        var open = await openDecisions.GetAsync(userId, null, ct);
        var snapshot = await opportunities.GetLatestAsync(userId, ct);
        var details = await opportunities.GetLatestDetailsAsync(userId, ct);
        var portfolio = await portfolioSnapshots.GetLatestAsync(userId, ct) ?? [];
        var watchlist = await watchlistSnapshots.GetLatestAsync(userId, ct) ?? [];
        var risk = await swingTrading.GetOpenTradesAsync(ct);
        var hidden = await ReadHiddenAsync(userId, ct);
        var plans = await manualPlans.GetActiveAsync(userId, ct);
        var manualTechnical = await technicalEvidence.GetLatestAsync(
            userId, plans.Select(p => p.Symbol).ToList(), ct);

        var opportunityBySymbol = snapshot.Rows
            .GroupBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var detailBySymbol = details
            .GroupBy(d => d.Row.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var quotes = BuildStoredQuotes(portfolio, watchlist);
        var cachedActions = finalActions?.TryGetCached(userId);
        IReadOnlyList<TradingDecisionApplicationRecommendation> HoldingsFor(string symbol) =>
            TradingDecisionApplicationRecommendations.Holdings(
                symbol, portfolio, cachedActions, detailBySymbol.GetValueOrDefault(symbol),
                opportunityBySymbol.GetValueOrDefault(symbol)?.Owned == true);
        var rows = new List<TradingDecisionRowDto>();

        foreach (var decision in open.Items)
        {
            opportunityBySymbol.TryGetValue(decision.Symbol, out var opportunity);
            detailBySymbol.TryGetValue(decision.Symbol, out var opportunityDetail);
            var role = decision.Role ?? opportunity?.WatchlistRole ?? opportunity?.Roles.FirstOrDefault();
            var candidate = PickCandidate(opportunity, role);
            rows.Add(WithCurrentHoldingNote(BuildActionRow(
                    decision, opportunity, opportunityDetail, candidate, snapshot.SnapshotId, quotes, risk.Rows),
                MostSignificant(HoldingsFor(decision.Symbol))));
        }

        var actionableSymbols = rows.Select(r => r.Symbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var opportunity in snapshot.Rows)
        {
            if (opportunity.RowStatus != "Ok" || actionableSymbols.Contains(opportunity.Symbol))
                continue;
            detailBySymbol.TryGetValue(opportunity.Symbol, out var opportunityDetail);
            var advisories = HoldingsFor(opportunity.Symbol)
                .Where(item => item.Category == "Advisory" && IsManagementAdvisory(item.Action))
                .OrderBy(item => AdvisorySeverity(item.Action))
                .ThenBy(item => item.Role, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (advisories.Count > 0)
            {
                // Advisory visibility neither adds nor removes PM-009 technical monitoring.
                rows.Add(BuildAdvisoryRow(
                    opportunity, opportunityDetail, advisories[0], advisories.Skip(1), snapshot.SnapshotId,
                    quotes, risk.Rows) with
                {
                    TechnicalMonitoringEligible = PickWatchCandidate(opportunity) is not null,
                });
                actionableSymbols.Add(opportunity.Symbol);
                continue;
            }
            var watch = PickWatchCandidate(opportunity);
            if (watch is null) continue;
            rows.Add(BuildWatchRow(
                opportunity, opportunityDetail, watch.Value.Candidate, watch.Value.Score,
                snapshot.SnapshotId, quotes, risk.Rows));
        }

        if (freshQuotes && rows.Count + plans.Count > 0)
        {
            var symbols = rows.Select(r => r.Symbol)
                .Concat(plans.Select(p => p.Symbol))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var live = await marketData.GetBatchQuotesAsync(symbols, ct);
            rows = rows.Select(row => live.TryGetValue(row.Symbol, out var quote)
                    && string.Equals(quote.Symbol, row.Symbol, StringComparison.OrdinalIgnoreCase)
                    ? WithRefreshedQuote(row, quote, now)
                    : row)
                .ToList();
            await manualPlans.UpdateQuoteSnapshotsAsync(userId, live, now, ct);
            plans = await manualPlans.GetActiveAsync(userId, ct);
        }

        var visibleSystem = includeHidden
            ? rows
            : rows.Where(r => !hidden.IsHidden(r.RowKey, r.Symbol, now)).ToList();
        var consumedManual = new HashSet<long>();
        var combinedSystem = new List<TradingDecisionRowDto>();
        foreach (var visibleRow in visibleSystem)
        {
            var row = visibleRow;
            var matches = plans.Where(p =>
                !consumedManual.Contains(p.Id) &&
                string.Equals(p.Symbol, row.Symbol, StringComparison.OrdinalIgnoreCase)
                && ManualRoleMatches(p.Role, row.Role)).ToList();
            if (matches.Count != 1) { combinedSystem.Add(row); continue; }
            var plan = matches[0];
            consumedManual.Add(plan.Id);
            opportunityBySymbol.TryGetValue(row.Symbol, out var matchedOpportunity);
            // An advisory row must not lose the technical evidence the plan had as a Manual row.
            if (row.ActionProvenance == "AppAdvisory"
                && manualTechnical.GetValueOrDefault(plan.Symbol) is { } technical
                && !(matchedOpportunity is not null && HasCurrentOpportunityTechnicalEvidence(
                    plan, matchedOpportunity, detailBySymbol.GetValueOrDefault(row.Symbol))))
                row = row with { TechnicalLevels = technical.Levels, TechnicalEvidenceState = technical.Status };
            var combined = row with
            {
                HasManualPlan = true,
                SystemRowKey = row.RowKey,
                ManualPlans = [plan],
                Management = new TradingDecisionManagementDto(
                    "ManualPlan", plan.ManualAction, plan.Notes, null),
                Details = AddManualPlanEvidence(row.Details, matchedOpportunity, plan),
                ApplicationNextCondition = row.NextCondition,
                ManualNextCondition = plan.NextCondition,
                TechnicalLevels = AddPersonalLevels(row.TechnicalLevels ?? [], plan, row.Quote),
                PrimaryTechnicalLevel = PrimaryLevel(
                    AddPersonalLevels(row.TechnicalLevels ?? [], plan, row.Quote), row.Category,
                    plan.Intent is "BUY" or "ADD"),
            };
            combinedSystem.Add(WithDecisionSummary(combined));
        }
        var manualOnly = plans
            .Where(plan => !consumedManual.Contains(plan.Id))
            .Select(plan =>
            {
                opportunityBySymbol.TryGetValue(plan.Symbol, out var opportunity);
                detailBySymbol.TryGetValue(plan.Symbol, out var detail);
                var holdings = HoldingsFor(plan.Symbol);
                var held = portfolio.Count > 0
                    ? TradingDecisionApplicationRecommendations.HasOpenLot(portfolio, plan.Symbol)
                    : opportunity?.Owned == true;
                var recommendation = MostSignificant(holdings);
                if (!held && TradingDecisionApplicationRecommendations.Watchlist(plan.Symbol, cachedActions, detail)
                        is { Category: "Advisory" } watchContext)
                    recommendation = watchContext;
                return BuildManualRow(
                    plan, manualTechnical.GetValueOrDefault(plan.Symbol),
                    quotes.GetValueOrDefault(plan.Symbol), opportunity, detail, recommendation, held);
            })
            .ToList();
        var visible = combinedSystem.Concat(manualOnly)
            .OrderBy(r => r.SortPriority)
            .ThenBy(r => r.Category, StringComparer.Ordinal)
            .ThenBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var visibleSymbols = visible.Select(row => row.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (visibleSymbols.Length > 0)
        {
            var states = await db.TradingDecisionMonitorStates.AsNoTracking()
                .Where(state => state.UserId == userId && visibleSymbols.Contains(state.Symbol))
                .OrderByDescending(state => state.UpdatedAtUtc)
                .ThenByDescending(state => state.LastQuoteTimestampUtc)
                .ToListAsync(ct);
            var confirmations = await db.TradingDecisionMonitorEvents.AsNoTracking()
                .Where(e => e.UserId == userId
                            && visibleSymbols.Contains(e.Symbol)
                            && e.EventType == TradingDecisionMonitorEventTypes.ConfirmedEntry)
                .OrderByDescending(e => e.CreatedAtUtc)
                .ToListAsync(ct);
            var recoveryReasons = await db.TradingDecisionMonitorEvents.AsNoTracking()
                .Where(e => e.UserId == userId
                            && visibleSymbols.Contains(e.Symbol)
                            && e.ObservedReason.StartsWith(TradingDecisionMonitorPolicy.MonitoringResumedPrefix))
                .ToDictionaryAsync(e => e.EventKey, e => e.ObservedReason, ct);
            visible = visible.Select(row =>
            {
                var quoteState = states.FirstOrDefault(s =>
                    string.Equals(s.Symbol, row.Symbol, StringComparison.OrdinalIgnoreCase)
                    && ShouldUseMonitoredQuote(
                        row, s, now, monitorOptions?.MaxQuoteAgeMinutes ?? 10));
                var currentRow = quoteState is null ? row : WithMonitoredQuote(row, quoteState);
                var primaryState = states.FirstOrDefault(s =>
                    string.Equals(s.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                    && s.SourceType == TradingDecisionMonitorSourceTypes.Technical
                    && (currentRow.PrimaryTechnicalLevel is null
                        || string.Equals(s.LevelKey, currentRow.PrimaryTechnicalLevel.LevelKey, StringComparison.Ordinal))
                    && IsCompatibleMonitorState(s));
                var matchingTechnicalState = states.FirstOrDefault(s =>
                    string.Equals(s.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                    && IsPhase7TechnicalState(s)
                    && currentRow.PrimaryTechnicalLevel is not null
                    && string.Equals(s.LevelKey, currentRow.PrimaryTechnicalLevel.LevelKey,
                        StringComparison.Ordinal)
                    && s.CurrentState != TradingDecisionMonitorStates.Wait)
                    ?? states.FirstOrDefault(s =>
                        string.Equals(s.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                        && IsPhase7TechnicalState(s)
                        && s.CurrentState != TradingDecisionMonitorStates.Wait);
                var technicalState = matchingTechnicalState
                    ?? states.FirstOrDefault(s =>
                        string.Equals(s.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                        && IsPhase7TechnicalState(s));
                var personalState = states
                    .Where(s => string.Equals(s.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                        && s.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
                        && s.PolicyVersion == TradingDecisionMonitorPolicy.PersonalPolicyVersion)
                    // States are newest first: an older configuration of the same level must not resurface.
                    .DistinctBy(s => s.LevelKey)
                    .FirstOrDefault(s => (currentRow.TechnicalLevels ?? []).Any(level =>
                        level.Classification == "UserEnteredPersonal"
                        && level.LevelKey == s.LevelKey
                        && level.AnchorPrice == s.AnchorPrice
                        && string.Equals(level.TriggerDirection, s.TriggerDirection,
                            StringComparison.Ordinal)));
                var state = technicalState is not null
                            && technicalState.CurrentState != TradingDecisionMonitorStates.Wait
                    ? technicalState
                    : personalState ?? primaryState;
                var currentQuoteAvailable =
                    !TradingCalendar.IsRegularSessionOpen(now, currentRow.Symbol)
                    || quoteState is not null
                    || IsCurrentRowQuote(
                        currentRow, now, monitorOptions?.MaxQuoteAgeMinutes ?? 10);
                var confirmed = confirmations.Any(e =>
                        string.Equals(e.Symbol, currentRow.Symbol, StringComparison.OrdinalIgnoreCase)
                        && (currentRow.PrimaryTechnicalLevel is null
                            || string.Equals(e.LevelKey, currentRow.PrimaryTechnicalLevel.LevelKey, StringComparison.Ordinal)));
                var status = TradingDecisionLevelSelectionPolicy.StatusFromState(
                    currentRow, state, confirmed, currentQuoteAvailable);
                var personalLevel = currentRow.TargetTechnicalLevel?.Classification == "UserEnteredPersonal"
                    ? currentRow.TargetTechnicalLevel
                    : (currentRow.TechnicalLevels ?? []).FirstOrDefault(level =>
                        level.Classification == "UserEnteredPersonal" && level.AnchorPrice is > 0m);
                var directionUnverified = personalLevel is not null
                    && personalLevel.TriggerDirection is not TradingDecisionTriggerDirections.Up
                    and not TradingDecisionTriggerDirections.Down;
                if (directionUnverified && !confirmed
                    && (technicalState is null || technicalState.CurrentState == TradingDecisionMonitorStates.Wait))
                    status = "DIRECTION UNVERIFIED";
                var statusSource = StatusSource(status, state);
                return currentRow with
                {
                    DecisionStatus = status,
                    StatusSource = statusSource,
                    ShortNextCondition = directionUnverified && status == "DIRECTION UNVERIFIED"
                        ? (currentRow.Category == "Exit" ? "EXIT remains active; " : "")
                            + $"{PersonalLevelName(personalLevel!.Kind)} direction unverified; review plan"
                        : ManualNextCondition(currentRow, status, statusSource, personalState)
                        ?? (currentRow.ActionProvenance == "AppAdvisory"
                            ? PortfolioEvidenceGate.BlocksAdd(currentRow.AppAction)
                                ? "Do not add; review position"
                                : "Review position"
                            : null)
                        ?? TradingDecisionLevelSelectionPolicy.ShortNextCondition(
                            status, currentRow.PrimaryTechnicalLevel, currentRow.Category,
                            currentRow.UsesUnderlying, currentRow.Quote.Currency, currentRow.AppAction),
                    IntradayConfirmation = BuildIntradayConfirmation(
                        technicalState, currentQuoteAvailable),
                    PersonalCondition = directionUnverified
                        ? new TradingDecisionPersonalConditionDto(
                            "DIRECTION UNVERIFIED", null, null,
                            $"{PersonalLevelName(personalLevel!.Kind)} direction is not recorded; no crossing can be verified.")
                        : currentQuoteAvailable
                            ? BuildPersonalCondition(personalState, recoveryReasons.GetValueOrDefault(
                                personalState?.LastEventKey ?? string.Empty))
                            : null,
                };
            }).ToList();
        }
        var summary = new TradingDecisionSummaryDto(
            visible.Count(r => r.Category == nameof(TradingDecisionCategory.Buy)),
            visible.Count(r => r.Category == nameof(TradingDecisionCategory.Exit)),
            plans.Count,
            visible.Count(r => r.Category == nameof(TradingDecisionCategory.Watch)),
            visible.Count);

        return new TradingDecisionsResponse(
            summary, visible, today, now, freshQuotes, open.Validation.State);
    }

    private static TradingDecisionRowDto BuildManualRow(
        TradingDecisionPlanDto plan,
        TradingDecisionTechnicalEvidenceSnapshotDto? technical,
        StockQuote? quote,
        OpportunityRowDto? opportunity,
        OpportunityDetailDto? opportunityDetail,
        TradingDecisionApplicationRecommendation? recommendation,
        bool held)
    {
        var direction = plan.Intent is TradingDecisionPlanIntents.Sell or TradingDecisionPlanIntents.Trim
            or TradingDecisionPlanIntents.Protect
            ? "Sell"
            : "Buy";
        var rowKey = $"manual:{plan.Id}";
        var levels = new TradingDecisionLevelsDto(
            null, null, plan.EntryPrice, plan.StopPrice, plan.TargetPrice, null, null,
            plan.Currency, null, "Not set", null, null, []);
        var currentQuote = ToManualQuote(plan, quote);
        var opportunityLevels = ToTechnicalLevels(
            plan.Symbol, NormalizeLegacyIdentity(opportunity), opportunityDetail,
            null, null, false, false, true);
        var useOpportunityEvidence = opportunity is not null
            && HasCurrentOpportunityTechnicalEvidence(plan, opportunity, opportunityDetail);
        var existingLevels = useOpportunityEvidence
            ? opportunityLevels
            : technical?.Levels ?? opportunityLevels;
        var technicalLevels = AddPersonalLevels(existingLevels, plan, currentQuote);
        var primary = PrimaryLevel(technicalLevels, "Manual",
            plan.Intent is "BUY" or "ADD");
        var balancedEvidence = BalancedEvidence(
            null,
            opportunity?.Freshness.IsStale == true ? null : opportunity,
            null,
            plan.Intent is TradingDecisionPlanIntents.Sell or TradingDecisionPlanIntents.Trim
                or TradingDecisionPlanIntents.Protect,
            plan.Role);
        return WithDecisionSummary(new TradingDecisionRowDto(
            rowKey,
            rowKey,
            "ManualPlan",
            nameof(TradingDecisionCategory.Manual),
            plan.Symbol,
            plan.CompanyName,
            plan.AnalysisSymbol,
            !string.Equals(plan.AnalysisSymbol, plan.Symbol, StringComparison.OrdinalIgnoreCase),
            plan.Role,
            held,
            direction,
            recommendation?.Action ?? "No app recommendation",
            recommendation?.ActionId,
            recommendation is null ? "ManualPlan"
                : recommendation.Source == SignalSources.Portfolio ? "PortfolioHolding" : "WatchlistFinalAction",
            null,
            null,
            null,
            false,
            new TradingDecisionManagementDto("ManualPlan", plan.ManualAction, plan.Notes, null),
            currentQuote,
            levels,
            plan.NextCondition,
            null,
            recommendation?.EvaluatedAtUtc,
            null,
            plan.LastQuoteFetchedAtUtc,
            null,
            plan.IsIllustrative ? "Illustrative / unvalidated" : "Manual",
            2,
            new TradingDecisionDetailsDto(
                recommendation?.Reason, null, recommendation?.ReasonCodes ?? [], [],
                [], recommendation is null
                    ? "User-created manual plan — advisory, not an authoritative app recommendation"
                    : $"Personal plan (advisory). Application recommendation read from {recommendation.Source} FINAL ACTION; it does not change your plan.",
                balancedEvidence.For, balancedEvidence.Against,
                [
                    .. (plan.IsIllustrative
                        ? ["Personal level is illustrative and unvalidated"]
                        : Array.Empty<string>()),
                    .. ManualPlanDataIssues(plan, currentQuote),
                ]),
            true,
            null,
            [plan],
            null,
            plan.NextCondition,
            technicalLevels,
            primary,
            primary?.NextCondition,
            useOpportunityEvidence
                ? TechnicalState(opportunity, opportunityLevels)
                : technical is null ? "Unavailable" : technical.Status)
        {
            HistoricalRange = opportunity?.Indicators.HistoricalRange,
        });
    }

    private TradingDecisionRowDto BuildActionRow(
        OpenDecisionDto decision,
        OpportunityRowDto? opportunity,
        OpportunityDetailDto? detail,
        OpportunityCandidateDto? candidate,
        int? snapshotId,
        IReadOnlyDictionary<string, StockQuote> storedQuotes,
        IReadOnlyList<SwingTradeRowDto> riskRows)
    {
        opportunity = NormalizeLegacyIdentity(opportunity);
        var category = decision.Bucket == nameof(DecisionBucket.EntryAdd)
            ? TradingDecisionCategory.Buy
            : TradingDecisionCategory.Exit;
        var urgency = category == TradingDecisionCategory.Exit && decision.Urgency == "Urgent" ? 0
            : category == TradingDecisionCategory.Exit ? 1
            : 2;
        var stable = $"signal:{decision.Id}";
        var actionDate = DateOnly.TryParse(decision.SignalDate, out var parsed) ? parsed : (DateOnly?)null;
        var technicalDate = opportunity?.Freshness.DataAsOfDate;
        var score = candidate is null ? null
            : candidate.Role == "Swing" ? opportunity?.Swing.Score : opportunity?.Strategic.Score;
        var direction = category == TradingDecisionCategory.Buy ? "Buy" : "Sell";
        var storedQuote = storedQuotes.GetValueOrDefault(decision.Symbol);
        var technicalLevels = ToTechnicalLevels(
            decision.Symbol, opportunity, detail, null, null,
            category == TradingDecisionCategory.Buy, candidate?.IsActionable == true, false, decision);
        technicalLevels = AddRiskTargetLevel(
            decision.Symbol, technicalLevels, riskRows,
            opportunity?.Owned ?? decision.Context == "Holding",
            decision.Role ?? candidate?.Role,
            ToQuoteDto(storedQuote, "StoredSnapshot",
                sourceAlternative: opportunity?.UsesUnderlying == true ? null : opportunity?.Indicators.Price,
                sourceCurrency: opportunity?.UsesUnderlying == true ? null : opportunity?.Currency,
                sourceChangePct: opportunity?.Indicators.ChangePct,
                sourceFetchedAtUtc: opportunity?.Freshness.ScannedAtUtc));
        return WithDecisionSummary(new TradingDecisionRowDto(
            stable,
            stable,
            "SignalTracker",
            category.ToString(),
            decision.Symbol,
            opportunity?.CompanyName ?? decision.Symbol,
            opportunity?.AnalysisTicker,
            opportunity?.UsesUnderlying ?? false,
            decision.Role ?? candidate?.Role,
            opportunity?.Owned ?? decision.Context == "Holding",
            direction,
            decision.ActionLabel,
            decision.ActionId,
            "AppDecision",
            candidate?.Label,
            candidate?.FinalActionId,
            candidate?.Role,
            candidate?.IsActionable ?? false,
            null,
            ToQuoteDto(storedQuote, "StoredSnapshot",
                sourceAlternative: opportunity?.UsesUnderlying == true ? null : opportunity?.Indicators.Price,
                sourceCurrency: opportunity?.UsesUnderlying == true ? null : opportunity?.Currency,
                sourceChangePct: opportunity?.Indicators.ChangePct,
                sourceFetchedAtUtc: opportunity?.Freshness.ScannedAtUtc),
            ToLevels(opportunity, score),
            decision.Rationale ?? candidate?.Reason,
            actionDate,
            decision.LastValidatedAtUtc,
            snapshotId,
            opportunity?.Freshness.ScannedAtUtc,
            technicalDate,
            decision.Urgency,
            urgency,
            ToDetails(decision, opportunity, riskRows),
            false,
            null,
            null,
            decision.Rationale ?? candidate?.Reason,
            null,
            technicalLevels,
            PrimaryLevel(technicalLevels, category.ToString(), false),
            TradingTechnicalEvidenceProjector.TechnicalNextCondition(technicalLevels),
            TechnicalState(opportunity, technicalLevels))
        {
            HistoricalRange = opportunity?.Indicators.HistoricalRange,
        });
    }

    // Actionable holding results first, then management advisories by severity, then ordinary holds.
    private static TradingDecisionApplicationRecommendation? MostSignificant(
        IReadOnlyList<TradingDecisionApplicationRecommendation> holdings) =>
        holdings
            .OrderBy(item => item.Category is "Advisory" ? 1 : 0)
            .ThenBy(item => AdvisorySeverity(item.Action))
            .ThenBy(item => item.Role, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    private static TradingDecisionRowDto WithCurrentHoldingNote(
        TradingDecisionRowDto row, TradingDecisionApplicationRecommendation? holding)
    {
        if (holding is null || string.Equals(holding.Action, row.AppAction, StringComparison.OrdinalIgnoreCase))
            return row;
        var asOf = holding.EvaluatedAtUtc is { } at ? $" (evaluated {at:yyyy-MM-dd HH:mm} UTC)" : "";
        return row with
        {
            Details = row.Details with
            {
                ExecutionGaps =
                [
                    .. row.Details.ExecutionGaps ?? [],
                    $"Current Portfolio FINAL ACTION: {holding.Action}{asOf}. The tracked recommendation above is retained.",
                ],
            },
        };
    }

    // Only meaningful holding concerns are added automatically: profit protection, stop breach and risk review.
    // Generic technical caution, overbought readings, add restrictions and ordinary holds stay off the board
    // (they remain visible on Portfolio, and on a row that has a personal plan).
    private static bool IsManagementAdvisory(string action) =>
        AdvisorySeverity(action) <= 1
        && !action.Contains("TECHNICAL CAUTION", StringComparison.OrdinalIgnoreCase);

    private static int AdvisorySeverity(string action)
    {
        bool Has(string text) => action.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("PROFIT PROTECTION") || Has("STOP BREACH")) return 0;
        if (Has("RISK REVIEW") || Has("TECHNICAL CAUTION") || Has("HOLD / REVIEW")) return 1;
        if (Has("OVERBOUGHT") || Has("PROFIT WATCH")) return 2;
        if (Has("NO ADD") || Has("NO NEW BUY")) return 3;
        return int.MaxValue;
    }

    private TradingDecisionRowDto BuildAdvisoryRow(
        OpportunityRowDto opportunity,
        OpportunityDetailDto? detail,
        TradingDecisionApplicationRecommendation decision,
        IEnumerable<TradingDecisionApplicationRecommendation> otherAdvisories,
        int? snapshotId,
        IReadOnlyDictionary<string, StockQuote> storedQuotes,
        IReadOnlyList<SwingTradeRowDto> riskRows)
    {
        opportunity = NormalizeLegacyIdentity(opportunity)!;
        var stable = $"advisory:{opportunity.Symbol.ToUpperInvariant()}:{decision.ActionId}";
        var quote = ToQuoteDto(storedQuotes.GetValueOrDefault(opportunity.Symbol), "StoredSnapshot",
            sourceAlternative: opportunity.UsesUnderlying ? null : opportunity.Indicators.Price,
            sourceCurrency: opportunity.UsesUnderlying ? null : opportunity.Currency,
            sourceChangePct: opportunity.Indicators.ChangePct,
            sourceFetchedAtUtc: opportunity.Freshness.ScannedAtUtc);
        var technicalLevels = ToTechnicalLevels(
            opportunity.Symbol, opportunity, detail, null, null,
            authoritativeEntry: false, candidateEntry: false, manualEntry: false);
        technicalLevels = AddRiskTargetLevel(
            opportunity.Symbol, technicalLevels, riskRows, true, decision.Role, quote);
        var evidence = BalancedEvidence(null, opportunity, null, false, decision.Role);
        var reason = decision.Reason;
        var otherLots = otherAdvisories
            .Where(other => other.Role != decision.Role || other.Action != decision.Action)
            .Select(other => $"{other.Role ?? "Unassigned"} lot: {other.Action}")
            .Distinct()
            .ToArray();

        return WithDecisionSummary(new TradingDecisionRowDto(
            stable,
            stable,
            "SignalTracker",
            nameof(TradingDecisionCategory.Watch),
            opportunity.Symbol,
            opportunity.CompanyName,
            opportunity.AnalysisTicker,
            opportunity.UsesUnderlying,
            decision.Role,
            true,
            "Sell",
            decision.Action,
            decision.ActionId,
            "AppAdvisory",
            null,
            null,
            null,
            false,
            null,
            quote,
            ToLevels(opportunity, null),
            reason,
            opportunity.Freshness.DataAsOfDate,
            decision.EvaluatedAtUtc,
            snapshotId,
            opportunity.Freshness.ScannedAtUtc,
            opportunity.Freshness.DataAsOfDate,
            "Normal",
            2,
            new TradingDecisionDetailsDto(
                reason,
                null,
                decision.ReasonCodes,
                DistinctReasons(opportunity, null),
                BuildSavedRisk(opportunity.Symbol, riskRows),
                "FINAL ACTION + Trading Opportunities",
                evidence.For,
                evidence.Against,
                [.. ExecutionGaps(opportunity, decision.ReasonCodes, role: decision.Role),
                 .. otherLots,
                 .. string.IsNullOrWhiteSpace(reason)
                     ? new[] { "No explanation was stored with this advisory; open Portfolio for the current analysis." }
                     : [],
                 "Authoritative advisory only; it is not an actionable BUY, TRIM, or SELL recommendation."]),
            false,
            null,
            null,
            reason,
            null,
            technicalLevels,
            PrimaryLevel(technicalLevels, nameof(TradingDecisionCategory.Watch), false),
            TradingTechnicalEvidenceProjector.TechnicalNextCondition(technicalLevels),
            TechnicalState(opportunity, technicalLevels))
        {
            HistoricalRange = opportunity?.Indicators.HistoricalRange,
        });
    }

    private static IReadOnlyList<TradingDecisionTechnicalLevelDto> ToTechnicalLevels(
        string symbol,
        OpportunityRowDto? opportunity,
        OpportunityDetailDto? detail,
        RsiScanResult? scan,
        DateOnly? evidenceSession,
        bool authoritativeEntry,
        bool candidateEntry,
        bool manualEntry,
        OpenDecisionDto? decision = null)
    {
        if (opportunity is null && scan is null) return [];
        var projected = TradingTechnicalEvidenceProjector.Project(new TradingTechnicalProjectionInput(
            symbol,
            opportunity?.AnalysisTicker ?? scan?.AnalysisTicker,
            opportunity?.UsesUnderlying ?? scan?.UsesUnderlyingSecurity ?? false,
            opportunity?.Currency ?? scan?.AnalysisCurrency,
            opportunity?.Indicators.Price ?? (scan?.CurrentPrice is > 0m ? scan.CurrentPrice : null),
            opportunity?.Freshness.DataAsOfDate ?? evidenceSession ?? scan?.TradingDate,
            opportunity?.Freshness.ScannedAtUtc,
            opportunity,
            detail,
            scan,
            authoritativeEntry,
            candidateEntry,
            manualEntry)).ToList();
        var captured = CapturedThesisLevel(decision, opportunity);
        if (captured is not null) projected.Insert(0, captured);
        return projected;
    }

    private static TradingDecisionTechnicalLevelDto? CapturedThesisLevel(
        OpenDecisionDto? decision, OpportunityRowDto? opportunity)
    {
        if (decision is null || string.IsNullOrWhiteSpace(decision.TechnicalContextJson)
            || decision.Bucket != nameof(DecisionBucket.EntryAdd))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(decision.TechnicalContextJson);
            if (!doc.RootElement.TryGetProperty("technicalFacts", out var facts)
                || facts.ValueKind != JsonValueKind.Object
                || !facts.TryGetProperty("priceStructure", out var structure)
                || structure.ValueKind != JsonValueKind.Object
                || !TryDecimal(structure, "keyLevelPrice", out var anchor)
                || anchor <= 0m)
                return null;

            var state = TryString(structure, "keyLevelState") ?? "NONE";
            var role = TryString(structure, "keyLevelRole")?.ToUpperInvariant();
            if (state is not ("SUPPORT_TEST" or "APPROACHING_SUPPORT" or "SUPPORT_RECLAIM")
                || role != "SUPPORT")
                return null;

            var lower = TryDecimal(structure, "keyLevelLow", out var low) && low > 0m ? low : anchor;
            var upper = TryDecimal(structure, "keyLevelHigh", out var high) && high > 0m ? high : anchor;
            var atr = TryDecimal(structure, "atr", out var parsedAtr) && parsedAtr > 0m
                ? parsedAtr
                : (decimal?)null;
            var current = opportunity?.Indicators.Price;
            var comparable = opportunity?.UsesUnderlying == false
                && current is > 0m
                && opportunity?.Currency is not null;
            var distance = comparable ? anchor - current!.Value : (decimal?)null;
            var distancePct = comparable ? distance / current!.Value * 100m : null;
            var distanceAtr = comparable && atr is > 0m ? distance / atr : null;
            var sourceLabel = TryString(structure, "keyLevelSources") ?? "Signal time technical evidence";

            return new TradingDecisionTechnicalLevelDto(
                $"captured:{decision.Id}:{anchor}:{decision.SignalDate}",
                "RetestZone",
                "CapturedThesis",
                "Signal time entry trigger",
                lower, upper, anchor,
                opportunity?.Currency,
                opportunity?.AnalysisTicker ?? decision.Symbol,
                opportunity?.UsesUnderlying == true ? "Analysis" : "ListingComparable",
                distance, distancePct, distanceAtr, atr, comparable,
                comparable ? null : "Distance unavailable — captured level and listing quote are not proven comparable.",
                "Signal Tracker / captured thesis",
                "signal-capture-v1",
                DateOnly.TryParse(decision.SignalDate, out var signalDate) ? signalDate : null,
                decision.CreatedAtUtc,
                1m,
                [$"Captured state: {state}", $"Captured source: {sourceLabel}"],
                state == "SUPPORT_RECLAIM"
                    ? "Require the reclaimed support to hold in a completed session."
                    : "Require a completed session supported retest; a touch alone does not confirm entry.");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryDecimal(JsonElement element, string name, out decimal value)
    {
        value = 0m;
        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetDecimal(out value);
    }

    private static string? TryString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property)) return null;
        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Array => string.Join(", ", property.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value))),
            _ => property.ValueKind == JsonValueKind.Number ? property.GetRawText() : null,
        };
    }

    private static IReadOnlyList<TradingDecisionTechnicalLevelDto> AddPersonalLevels(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> technical,
        TradingDecisionPlanDto plan,
        TradingDecisionQuoteDto quote)
    {
        var result = technical.ToList();
        if (plan.EntryPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalEntry", "My entry level",
                plan.EntryPrice.Value, plan.EntryDirection));
        if (plan.TargetPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalTarget", "My target level",
                plan.TargetPrice.Value, plan.TargetDirection));
        if (plan.StopPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalInvalidation", "My stop / invalidation",
                plan.StopPrice.Value, plan.StopDirection));
        return result;
    }

    private static IReadOnlyList<TradingDecisionTechnicalLevelDto> AddRiskTargetLevel(
        string symbol,
        IReadOnlyList<TradingDecisionTechnicalLevelDto> technical,
        IReadOnlyList<SwingTradeRowDto> riskRows,
        bool owned,
        string? role,
        TradingDecisionQuoteDto quote)
    {
        if (!owned || !string.Equals(role, "Swing", StringComparison.OrdinalIgnoreCase))
            return technical;

        var targets = riskRows
            .Where(row => string.Equals(row.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                          && row.TargetPrice is > 0m)
            .Select(row => (Price: row.TargetPrice!.Value, row.Currency))
            .Distinct()
            .ToArray();
        if (targets.Length == 0) return technical;

        var result = technical.ToList();
        if (targets.Length > 1)
        {
            result.Add(new TradingDecisionTechnicalLevelDto(
                $"risk-target-ambiguous:{symbol}", "RiskPlanTarget", "RiskPlan",
                "Ambiguous Risk Plan targets", null, null, null, quote.Currency, symbol, "Listing",
                null, null, null, null, false,
                "Multiple active Swing Risk Plan targets conflict; no target is selected.",
                "Risk Plan", null, null, DateTime.UtcNow, null,
                ["MultipleRiskPlanTargets"], "Resolve the conflicting Risk Plan targets before selection."));
            return result;
        }

        var target = targets[0];
        var comparable = quote.Price is > 0m
            && string.Equals(quote.Currency, target.Currency, StringComparison.OrdinalIgnoreCase);
        result.Add(new TradingDecisionTechnicalLevelDto(
            $"risk-target:{symbol}:{target.Currency}:{target.Price}", "RiskPlanTarget", "RiskPlan",
            "Risk Plan target", target.Price, target.Price, target.Price, target.Currency, symbol, "ListingComparable",
            comparable ? target.Price - quote.Price : null,
            comparable ? (target.Price - quote.Price!.Value) / quote.Price.Value * 100m : null,
            null, null, comparable,
            comparable ? null : "Risk Plan target is not comparable to the listing quote currency.",
            "Risk Plan", "risk-plan-v1", null, DateTime.UtcNow, null, [],
            "Review this user-owned risk target separately from the monitoring trigger."));
        return result;
    }

    private static TradingDecisionTechnicalLevelDto PersonalLevel(
        TradingDecisionPlanDto plan, TradingDecisionQuoteDto quote, string kind, string label,
        decimal value, string? triggerDirection)
    {
        var comparable = quote.Price is > 0m
            && string.Equals(quote.Currency, plan.Currency, StringComparison.OrdinalIgnoreCase);
        var distanceAbs = comparable ? value - quote.Price!.Value : (decimal?)null;
        var distancePct = comparable ? distanceAbs / quote.Price!.Value * 100m : null;
        return new TradingDecisionTechnicalLevelDto(
            $"manual:{plan.Id}:{kind}", kind, "UserEnteredPersonal", label, value, value, value,
            plan.Currency, plan.Symbol, "Listing", distanceAbs, distancePct, null, null,
            comparable,
            comparable ? null : $"Distance unavailable — manual level is {plan.Currency} and quote basis is {quote.Currency ?? "unknown"}.",
            "ManualPlan", null, null, plan.UpdatedAtUtc, null, [],
            plan.NextCondition ?? "User-entered level; not a verified technical calculation.",
            triggerDirection);
    }

    private static TradingDecisionRowDto WithRefreshedQuote(
        TradingDecisionRowDto row, StockQuote quote, DateTime nowUtc)
    {
        var current = ToQuoteDto(quote, "QuoteRefresh", nowUtc);
        return WithQuote(row, current);
    }

    internal static TradingDecisionRowDto WithMonitoredQuote(
        TradingDecisionRowDto row, TradingDecisionMonitorState state)
    {
        var current = new TradingDecisionQuoteDto(
            state.LastObservedPrice,
            row.Quote.ProviderPriceAtUtc is { } providerAt
            && TradingCalendar.TorontoDate(providerAt) == TradingCalendar.TorontoDate(
                state.LastQuoteTimestampUtc!.Value)
                ? row.Quote.ChangePct
                : null,
            state.Currency,
            "REGULAR",
            state.LastProcessedAtUtc,
            state.LastQuoteTimestampUtc,
            "Fresh",
            "TradingDecisionMonitor");
        return WithQuote(row, current);
    }

    internal static bool IsCurrentMonitorQuote(
        TradingDecisionMonitorState state, string symbol, DateTime nowUtc, int maxAgeMinutes)
    {
        if (state.LastObservedPrice is not > 0m
            || state.LastQuoteTimestampUtc is not { } providerAt
            || !TradingCalendar.IsRegularSessionOpen(nowUtc, symbol)
            || !TradingCalendar.IsRegularSessionOpen(providerAt, symbol)
            || TradingCalendar.TorontoDate(providerAt) != TradingCalendar.TorontoDate(nowUtc)
            || providerAt > nowUtc.AddSeconds(2))
            return false;

        return nowUtc - providerAt <= TimeSpan.FromMinutes(maxAgeMinutes);
    }

    internal static bool ShouldUseMonitoredQuote(
        TradingDecisionRowDto row,
        TradingDecisionMonitorState state,
        DateTime nowUtc,
        int maxAgeMinutes) =>
        IsCurrentMonitorQuote(state, row.Symbol, nowUtc, maxAgeMinutes)
        && string.Equals(state.Symbol, row.Symbol, StringComparison.OrdinalIgnoreCase)
        && (row.PrimaryTechnicalLevel?.Currency ?? row.Levels.Currency ?? row.Quote.Currency) is { } currency
        && string.Equals(state.Currency, currency, StringComparison.OrdinalIgnoreCase)
        && (row.Quote.ProviderPriceAtUtc is not { } snapshotAt
            || state.LastQuoteTimestampUtc > snapshotAt);

    private static TradingDecisionRowDto WithQuote(
        TradingDecisionRowDto row, TradingDecisionQuoteDto current)
    {
        var levels = (row.TechnicalLevels ?? []).Select(level =>
        {
            if (!level.IsDistanceComparable || level.AnchorPrice is not > 0m || current.Price is not > 0m
                || !string.Equals(level.Currency, current.Currency, StringComparison.OrdinalIgnoreCase)
                || level.PriceBasis != "ListingComparable")
                return level;
            var distanceAbs = level.AnchorPrice.Value - current.Price.Value;
            return level with
            {
                DistanceAbs = distanceAbs,
                DistancePct = distanceAbs / current.Price.Value * 100m,
                DistanceAtr = level.Atr is > 0m ? distanceAbs / level.Atr.Value : null,
            };
        }).ToArray();
        return WithDecisionSummary(row with
        {
            Quote = current,
            TechnicalLevels = levels,
            PrimaryTechnicalLevel = row.PrimaryTechnicalLevel is null ? null
                : levels.FirstOrDefault(l => l.LevelKey == row.PrimaryTechnicalLevel.LevelKey),
        });
    }

    private static TradingDecisionTechnicalLevelDto? PrimaryLevel(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels, string category, bool manualEntry)
    {
        if (levels.Count == 0) return null;
        return TradingDecisionLevelSelectionPolicy.SelectTrigger(category, levels, evidenceStale: false);
    }

    private static TradingDecisionRowDto WithDecisionSummary(TradingDecisionRowDto row)
    {
        var trigger = TradingDecisionLevelSelectionPolicy.SelectTrigger(
            row.Category, row.TechnicalLevels ?? [], row.TechnicalEvidenceState == "Stale");
        var target = TradingDecisionLevelSelectionPolicy.SelectMyLevel(
            row.Category, row.TechnicalLevels ?? []);
        var resistance = TradingDecisionLevelSelectionPolicy.SelectResistance(row.TechnicalLevels ?? []);
        var status = TradingDecisionLevelSelectionPolicy.InitialStatus(
            row.Category, row.HasManualPlan, row.UsesUnderlying, row.TechnicalEvidenceState, trigger,
            TradingDecisionLevelSelectionPolicy.HasManualDataIssue(row));
        var statusSource = StatusSource(status, null);
        var summarized = row with
        {
            PrimaryTechnicalLevel = trigger,
            TargetTechnicalLevel = target,
            ResistanceTechnicalLevel = resistance,
            DecisionStatus = status,
            StatusSource = statusSource,
        };
        return summarized with
        {
            ShortNextCondition = ManualNextCondition(summarized, status, statusSource)
                ?? TradingDecisionLevelSelectionPolicy.ShortNextCondition(
                    status, trigger, row.Category, row.UsesUnderlying, row.Quote.Currency, row.AppAction),
        };
    }

    private static bool HasCurrentOpportunityTechnicalEvidence(
        TradingDecisionPlanDto plan,
        OpportunityRowDto row,
        OpportunityDetailDto? detail)
    {
        if (row.Freshness.IsStale)
            return false;
        var levels = TradingTechnicalEvidenceProjector.Project(
            new TradingTechnicalProjectionInput(
                row.Symbol,
                row.AnalysisTicker,
                row.UsesUnderlying,
                row.Currency,
                row.Indicators.Price,
                row.Freshness.DataAsOfDate,
                row.Freshness.ScannedAtUtc,
                row,
                detail,
                null,
                false,
                false,
                plan.Intent is TradingDecisionPlanIntents.Buy or TradingDecisionPlanIntents.Add));
        return levels.Any(level =>
            level.Classification == "VerifiedStructural"
            && level.IsDistanceComparable
            && level.PriceBasis == "ListingComparable");
    }

    private static IReadOnlyList<string> ManualPlanDataIssues(
        TradingDecisionPlanDto plan, TradingDecisionQuoteDto quote)
    {
        var issues = new List<string>();
        if (plan.IdentityStatus == TradingDecisionIdentityStatuses.NeedsUserInput)
            issues.Add("Identity requires validation before personal levels can be compared.");
        if (quote.Price is > 0m
            && quote.Currency is not null
            && !string.Equals(quote.Currency, plan.Currency, StringComparison.OrdinalIgnoreCase))
            issues.Add($"Quote currency {quote.Currency} does not match plan currency {plan.Currency}.");
        return issues;
    }

    private static string? ManualNextCondition(
        TradingDecisionRowDto row,
        string status,
        string? statusSource,
        TradingDecisionMonitorState? personalState = null)
    {
        if (status is "PERSONAL LEVEL REACHED" or "PERSONAL CONDITION SATISFIED")
        {
            var initiallySatisfied = status == "PERSONAL CONDITION SATISFIED";
            if (personalState?.LevelKind == "PersonalTarget")
                return initiallySatisfied
                    ? "Saved personal target already satisfied; no new crossing"
                    : "Saved personal target reached; review plan";
            if (personalState?.LevelKind == "PersonalInvalidation")
                return initiallySatisfied
                    ? "Personal stop already satisfied; no new crossing"
                    : "Personal stop condition reached; review plan";
            var intent = row.ManualPlans?.FirstOrDefault()?.Intent;
            return intent switch
            {
                TradingDecisionPlanIntents.Buy => initiallySatisfied
                    ? "My buy price already satisfied; no new crossing"
                    : "My buy price reached; review plan",
                TradingDecisionPlanIntents.Add => initiallySatisfied
                    ? "My add price already satisfied; no new crossing"
                    : "My add price reached; review plan",
                TradingDecisionPlanIntents.Sell => initiallySatisfied
                    ? "My sell price already satisfied; no new crossing"
                    : "My sell price reached; review plan",
                TradingDecisionPlanIntents.Trim => initiallySatisfied
                    ? "My trim price already satisfied; no new crossing"
                    : "My trim price reached; review plan",
                TradingDecisionPlanIntents.Protect => initiallySatisfied
                    ? "My protection condition already satisfied; no new crossing"
                    : "My protection condition reached; review plan",
                TradingDecisionPlanIntents.Watch => initiallySatisfied
                    ? "My watch price already satisfied; no new crossing"
                    : "My watch price reached; review plan",
                _ => initiallySatisfied
                    ? "Personal condition already satisfied; no new crossing"
                    : "My price condition reached; review plan",
            };
        }
        var plan = row.ManualPlans?.FirstOrDefault();
        if (plan is null) return null;
        if (PersonalPlanCondition(row, plan) is { } condition)
        {
            var exitPrefix = row.Category == "Exit" ? "EXIT remains active; " : "";
            if (status is "WAIT" or "MANUAL" or "RE-ARMED")
                return $"{exitPrefix}Watch {condition}";
            if (status == "APPROACHING" && statusSource == TradingDecisionStatusSources.Personal)
                return $"{exitPrefix}Approaching {condition}";
            // A failed application setup says nothing about the independent personal plan.
            if (status == "CONDITION FAILED" && row.Category != "Exit")
                return $"Watch {condition}";
        }
        if (row.Category != "Manual" || status != "MANUAL") return null;
        var hasOptionalLevel = plan.EntryPrice is > 0m || plan.TargetPrice is > 0m || plan.StopPrice is > 0m;
        return !hasOptionalLevel && plan.Intent is TradingDecisionPlanIntents.Buy or TradingDecisionPlanIntents.Add
            ? "Set review level"
            : "Review my plan";
    }

    /// <summary>"protective stop at C$2,920" from the persisted personal level, whatever the plan's saved wording.</summary>
    private static string? PersonalPlanCondition(TradingDecisionRowDto row, TradingDecisionPlanDto plan)
    {
        if (row.TargetTechnicalLevel is not { Classification: "UserEnteredPersonal", AnchorPrice: > 0m } level
            || level.TriggerDirection is not TradingDecisionTriggerDirections.Up
                and not TradingDecisionTriggerDirections.Down)
            return null;
        var label = level.Kind == "PersonalInvalidation"
            ? "protective stop"
            : plan.Intent switch
            {
                TradingDecisionPlanIntents.Protect => "protective level",
                TradingDecisionPlanIntents.Buy => "buy level",
                TradingDecisionPlanIntents.Add => "add level",
                TradingDecisionPlanIntents.Trim => "trim level",
                TradingDecisionPlanIntents.Sell => "sell level",
                _ => "price level",
            };
        var symbol = level.Currency == "USD" ? "US$" : "C$";
        return $"{label} at {symbol}{level.AnchorPrice.Value.ToString("#,##0.####", CultureInfo.InvariantCulture)}";
    }

    private static string? StatusSource(string status, TradingDecisionMonitorState? state) => status switch
    {
        "MANUAL" or "DIRECTION UNVERIFIED" or "PERSONAL LEVEL REACHED" or "PERSONAL CONDITION SATISFIED"
            or "RE-ARMED" => TradingDecisionStatusSources.Personal,
        "DATA ISSUE" or "REVALIDATE" => TradingDecisionStatusSources.Data,
        "CONFIRMED" => TradingDecisionStatusSources.Technical,
        _ when state is null || state.CurrentState == TradingDecisionMonitorStates.Wait => null,
        _ => state.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
            ? TradingDecisionStatusSources.Personal
            : TradingDecisionStatusSources.Technical,
    };

    private static bool IsIntradayTechnicalState(TradingDecisionMonitorState state) =>
        state.SourceType == TradingDecisionMonitorSourceTypes.Technical
        && state.LevelKind is "Support" or "RetestZone" or "BreakoutReclaim" or "ResistanceTarget";

    private static bool IsPhase7TechnicalState(TradingDecisionMonitorState state) =>
        IsIntradayTechnicalState(state)
        && state.PolicyVersion.StartsWith(
            $"{TradingDecisionMonitorPolicy.PolicyVersion}|", StringComparison.Ordinal);

    private static bool IsCompatibleMonitorState(TradingDecisionMonitorState state) =>
        state.SourceType != TradingDecisionMonitorSourceTypes.Technical
        || !IsIntradayTechnicalState(state)
        || IsPhase7TechnicalState(state);

    internal static TradingDecisionIntradayConfirmationDto? BuildIntradayConfirmation(
        TradingDecisionMonitorState? state, bool currentQuoteAvailable)
    {
        if (state is null || !IsPhase7TechnicalState(state)
            || state.CurrentState == TradingDecisionMonitorStates.Wait)
            return null;

        var count = state.CurrentState switch
        {
            TradingDecisionMonitorStates.SupportHeld
                or TradingDecisionMonitorStates.BreakoutHeld => 3,
            TradingDecisionMonitorStates.ConfirmationPending => state.FirstCrossedAtUtc is null
                ? 1
                : state.LastQuoteTimestampUtc > state.FirstCrossedAtUtc ? 3 : 2,
            TradingDecisionMonitorStates.SupportTest
                or TradingDecisionMonitorStates.BreakoutTest => state.FirstTouchedAtUtc is null ? 0 : 1,
            _ => 0,
        };
        var latest = state.CurrentState is TradingDecisionMonitorStates.SupportHeld
            or TradingDecisionMonitorStates.BreakoutHeld
            ? state.StateEnteredAtUtc
            : state.CurrentState is TradingDecisionMonitorStates.SetupFailed
                or TradingDecisionMonitorStates.Invalidated
                ? state.LastQuoteTimestampUtc
            : count > 0
                ? state.LastQuoteTimestampUtc
                : null;
        var reason = !currentQuoteAvailable
            ? "Historical technical progress remains persisted, but the supporting quote is not currently fresh and comparable."
            : state.CurrentState switch
        {
            TradingDecisionMonitorStates.Approaching =>
                "Price entered the existing approach window; no confirmation observation is claimed.",
            TradingDecisionMonitorStates.SupportTest when count == 0 =>
                "Support is being tested; the sustained-hold sequence has not started.",
            TradingDecisionMonitorStates.BreakoutTest when count == 0 =>
                "Breakout is being tested; the sustained-hold sequence has not started.",
            TradingDecisionMonitorStates.ConfirmationPending =>
                "Two qualifying provider observations are persisted; one more distinct valid observation is required.",
            TradingDecisionMonitorStates.SupportHeld =>
                "Support held across three distinct valid observations over at least ten minutes.",
            TradingDecisionMonitorStates.BreakoutHeld =>
                "Breakout held across three distinct valid observations over at least ten minutes.",
            TradingDecisionMonitorStates.SetupFailed or TradingDecisionMonitorStates.Invalidated =>
                "The existing technical invalidation boundary was breached; the condition is not currently holding.",
            _ => "The first qualifying provider observation was persisted.",
        };
        return new(
            currentQuoteAvailable ? state.CurrentState : "DATA_ISSUE", count,
            TradingDecisionMonitorPolicy.RequiredConfirmationObservations,
            TradingDecisionMonitorPolicy.RequiredConfirmationElapsedMinutes,
            state.FirstTouchedAtUtc, latest, state.LastObservedPrice, reason);
    }

    private static TradingDecisionPersonalConditionDto? BuildPersonalCondition(
        TradingDecisionMonitorState? state, string? recoveryReason)
    {
        if (state?.SourceType == TradingDecisionMonitorSourceTypes.ManualPlan
            && state.CurrentState == TradingDecisionMonitorStates.Wait
            && state.PreviousState is TradingDecisionMonitorStates.ZoneTouched
                or TradingDecisionMonitorStates.ConditionSatisfied)
            return new(
                "RE-ARMED",
                state.LastObservedPrice,
                state.LastQuoteTimestampUtc,
                "The personal condition re-armed after price moved back to the monitored side.",
                $"{PersonalLevelName(state.LevelKind).ToUpperInvariant()} RE-ARMED");
        if (state?.CurrentState is not TradingDecisionMonitorStates.ZoneTouched
            and not TradingDecisionMonitorStates.ConditionSatisfied)
            return null;
        var reason = state.LevelKind switch
        {
            "PersonalTarget" => state.CurrentState == TradingDecisionMonitorStates.ConditionSatisfied
                ? "Saved personal target was already satisfied when observed; no new crossing is claimed."
                : "Saved personal target condition was reached.",
            "PersonalInvalidation" => state.CurrentState == TradingDecisionMonitorStates.ConditionSatisfied
                ? "Personal stop was already satisfied when observed; no new crossing is claimed."
                : "Personal stop or invalidation condition was reached.",
            _ => state.ManualIntent switch
            {
                TradingDecisionPlanIntents.Buy => PersonalConditionReason(
                    "buy price", state.CurrentState),
                TradingDecisionPlanIntents.Add => PersonalConditionReason(
                    "add price", state.CurrentState),
                TradingDecisionPlanIntents.Sell => PersonalConditionReason(
                    "sell price", state.CurrentState),
                TradingDecisionPlanIntents.Trim => PersonalConditionReason(
                    "trim price", state.CurrentState),
                TradingDecisionPlanIntents.Protect => PersonalConditionReason(
                    "protection condition", state.CurrentState),
                TradingDecisionPlanIntents.Watch => PersonalConditionReason(
                    "watched personal price", state.CurrentState),
                _ => state.CurrentState == TradingDecisionMonitorStates.ConditionSatisfied
                    ? "The personal condition was already satisfied when observed; no new crossing is claimed."
                    : "A personal price condition was reached.",
            },
        };
        var initiallySatisfied = state.CurrentState == TradingDecisionMonitorStates.ConditionSatisfied;
        return new(
            initiallySatisfied ? "PERSONAL CONDITION SATISFIED" : "PERSONAL LEVEL REACHED",
            state.LastObservedPrice,
            state.LastQuoteTimestampUtc,
            initiallySatisfied ? reason : recoveryReason ?? reason,
            $"{PersonalLevelName(state.LevelKind).ToUpperInvariant()} "
                + (initiallySatisfied ? "ALREADY SATISFIED" : "REACHED"));
    }

    private static string PersonalConditionReason(string condition, string state) =>
        state == TradingDecisionMonitorStates.ConditionSatisfied
            ? $"My {condition} was already satisfied when observed; no new crossing is claimed."
            : $"My {condition} condition was reached.";

    private static string PersonalLevelName(string kind) => kind switch
    {
        "PersonalEntry" => "Entry",
        "PersonalTarget" => "Target",
        "PersonalInvalidation" => "Stop",
        "Support" => "Support",
        "ResistanceTarget" => "Resistance",
        _ => "Personal level",
    };

    internal static bool IsCurrentRowQuote(
        TradingDecisionRowDto row, DateTime nowUtc, int maxAgeMinutes)
    {
        if (row.Quote.Price is not > 0m
            || row.Quote.ProviderPriceAtUtc is not { } providerAt
            || !string.Equals(row.Quote.MarketState, "REGULAR", StringComparison.OrdinalIgnoreCase)
            || !TradingCalendar.IsRegularSessionOpen(nowUtc, row.Symbol)
            || !TradingCalendar.IsRegularSessionOpen(providerAt, row.Symbol)
            || TradingCalendar.TorontoDate(providerAt) != TradingCalendar.TorontoDate(nowUtc)
            || providerAt > nowUtc.AddSeconds(2))
            return false;

        var expectedCurrency = row.PrimaryTechnicalLevel?.Currency
            ?? row.Levels.Currency;
        return (expectedCurrency is null
                || string.Equals(
                    expectedCurrency, row.Quote.Currency, StringComparison.OrdinalIgnoreCase))
            && nowUtc - providerAt <= TimeSpan.FromMinutes(maxAgeMinutes);
    }

    private static string TechnicalState(
        OpportunityRowDto? opportunity, IReadOnlyList<TradingDecisionTechnicalLevelDto> levels)
    {
        if (opportunity?.Freshness.IsStale == true) return "Stale";
        if (levels.Any(l => l.Classification == "VerifiedStructural")) return "Current";
        if (levels.Any(l => l.Classification == "ProvisionalHypothesis")) return "Provisional";
        if (levels.Any(l => l.Classification == "UserEnteredPersonal")) return "Personal";
        return "Unavailable";
    }

    private TradingDecisionRowDto BuildWatchRow(
        OpportunityRowDto opportunity,
        OpportunityDetailDto? detail,
        OpportunityCandidateDto candidate,
        int score,
        int? snapshotId,
        IReadOnlyDictionary<string, StockQuote> storedQuotes,
        IReadOnlyList<SwingTradeRowDto> riskRows)
    {
        opportunity = NormalizeLegacyIdentity(opportunity)!;
        var normalized = opportunity.Symbol.Trim().ToUpperInvariant();
        var stable = $"watch:{normalized}:{candidate.Role}:{candidate.FinalActionId}";
        var risk = BuildSavedRisk(opportunity.Symbol, riskRows);
        var evidence = BalancedEvidence(null, opportunity, candidate, false, candidate.Role);
        var technicalLevels = ToTechnicalLevels(
            opportunity.Symbol, opportunity, detail, null, null, false, candidate.IsActionable, false);
        technicalLevels = AddRiskTargetLevel(
            opportunity.Symbol, technicalLevels, riskRows, opportunity.Owned, candidate.Role,
            ToQuoteDto(storedQuotes.GetValueOrDefault(opportunity.Symbol), "StoredSnapshot",
                sourceAlternative: opportunity.UsesUnderlying ? null : opportunity.Indicators.Price,
                sourceCurrency: opportunity.UsesUnderlying ? null : opportunity.Currency,
                sourceChangePct: opportunity.Indicators.ChangePct,
                sourceFetchedAtUtc: opportunity.Freshness.ScannedAtUtc));
        return WithDecisionSummary(new TradingDecisionRowDto(
            stable,
            stable,
            "TradingOpportunities",
            nameof(TradingDecisionCategory.Watch),
            opportunity.Symbol,
            opportunity.CompanyName,
            opportunity.AnalysisTicker,
            opportunity.UsesUnderlying,
            candidate.Role,
            opportunity.Owned,
            "Buy",
            candidate.Label,
            candidate.FinalActionId,
            "CandidateAction",
            candidate.Label,
            candidate.FinalActionId,
            candidate.Role,
            false,
            null,
            ToQuoteDto(storedQuotes.GetValueOrDefault(opportunity.Symbol), "StoredSnapshot",
                sourceAlternative: opportunity.UsesUnderlying ? null : opportunity.Indicators.Price,
                sourceCurrency: opportunity.UsesUnderlying ? null : opportunity.Currency,
                sourceChangePct: opportunity.Indicators.ChangePct,
                sourceFetchedAtUtc: opportunity.Freshness.ScannedAtUtc),
            ToLevels(opportunity, score),
            candidate.Reason ?? "Review the existing candidate evidence and wait for authoritative confirmation.",
            null,
            opportunity.Freshness.ScannedAtUtc,
            snapshotId,
            opportunity.Freshness.ScannedAtUtc,
            opportunity.Freshness.DataAsOfDate ?? opportunity.Freshness.ExpectedSession,
            "Normal",
            3,
            new TradingDecisionDetailsDto(
                null,
                candidate.Reason,
                [],
                opportunity.Freshness.IsStale ? [] : DistinctReasons(opportunity, candidate),
                risk,
                "Trading Opportunities immutable snapshot",
                evidence.For,
                evidence.Against,
                ExecutionGaps(opportunity, candidate.ReasonCodes, "Watch", candidate.Role)
                    .Concat(RiskTargetGaps(opportunity.Symbol, riskRows)).Distinct().ToArray()),
            false,
            null,
            null,
            candidate.Reason ?? "Review the existing candidate evidence and wait for authoritative confirmation.",
            null,
            technicalLevels,
            PrimaryLevel(technicalLevels, "Watch", false),
            TradingTechnicalEvidenceProjector.TechnicalNextCondition(technicalLevels),
            TechnicalState(opportunity, technicalLevels))
        {
            HistoricalRange = opportunity.Indicators.HistoricalRange,
        });
    }

    private static OpportunityRowDto? NormalizeLegacyIdentity(OpportunityRowDto? row)
    {
        if (row is null
            || !row.UsesUnderlying
            || string.IsNullOrWhiteSpace(row.AnalysisTicker)
            || !string.Equals(row.Symbol, row.AnalysisTicker, StringComparison.OrdinalIgnoreCase))
            return row;

        return row with
        {
            UsesUnderlying = false,
            ListingExchange = row.ListingExchange ?? row.Exchange,
            ListingCurrency = row.ListingCurrency ?? row.Currency,
        };
    }

    private static (OpportunityCandidateDto Candidate, int Score)? PickWatchCandidate(OpportunityRowDto row)
    {
        var candidates = new (OpportunityCandidateDto Candidate, OpportunityScoreSummaryDto Summary)[]
        {
            (row.CandidateActions?.Swing!, row.Swing),
            (row.CandidateActions?.Strategic!, row.Strategic),
        }
            .Where(x => x.Candidate is not null
                && WatchActions.Contains(x.Candidate.FinalActionId ?? string.Empty)
                && !x.Candidate.IsActionable
                && x.Summary.Score >= (int)PriorityCandidateEligibility.ScoreThresholdWatch)
            .OrderByDescending(x => x.Summary.Score)
            .ThenBy(x => x.Candidate.Role, StringComparer.Ordinal)
            .ToList();
        if (candidates.Count == 0) return null;
        var selected = candidates[0];
        return (selected.Candidate, checked((int)selected.Summary.Score!.Value));
    }

    private static OpportunityCandidateDto? PickCandidate(OpportunityRowDto? row, string? role)
    {
        if (row?.CandidateActions is null) return null;
        return string.Equals(role, "Swing", StringComparison.OrdinalIgnoreCase)
            ? row.CandidateActions.Swing
            : row.CandidateActions.Strategic;
    }

    private static TradingDecisionLevelsDto ToLevels(OpportunityRowDto? row, decimal? score)
    {
        var setup = row?.Setup;
        var quality = row?.SetupQuality ?? row?.StrategicSetupQuality;
        return new TradingDecisionLevelsDto(
            quality?.Support,
            quality?.Resistance,
            setup?.Entry,
            setup?.Stop,
            setup?.Target,
            quality?.Atr,
            setup?.RewardRisk,
            setup?.Currency ?? row?.Currency,
            setup?.TargetSource,
            row?.Freshness.IsStale == true ? "Stale" : quality is null ? "Unavailable" : quality.Status,
            quality?.SupportSession,
            quality?.ResistanceSession,
            DistinctReasons(row, null, score));
    }

    private static TradingDecisionDetailsDto ToDetails(
        OpenDecisionDto decision,
        OpportunityRowDto? opportunity,
        IReadOnlyList<SwingTradeRowDto> riskRows)
    {
        var reasons = opportunity?.Freshness.IsStale == true
            ? []
            : DistinctReasons(opportunity, null);
        var exitDecision = decision.Bucket is nameof(DecisionBucket.TrimExit) or nameof(DecisionBucket.RiskReview);
        var gaps = ExecutionGaps(
            opportunity, decision.ReasonCodes ?? [], decision.Bucket, decision.Role);
        var evidence = BalancedEvidence(
            decision, opportunity, null, exitDecision, decision.Role);
        return new(
            decision.Rationale,
            null,
            decision.ReasonCodes ?? [],
            reasons,
            BuildSavedRisk(decision.Symbol, riskRows),
            opportunity is null ? decision.Evidence : "Signal Tracker + Trading Opportunities",
            evidence.For,
            evidence.Against,
            gaps.Concat(RiskTargetGaps(decision.Symbol, riskRows)).Distinct().ToArray());
    }

    private static IReadOnlyList<string> DistinctReasons(
        OpportunityRowDto? opportunity,
        OpportunityCandidateDto? candidate,
        decimal? score = null)
    {
        if (opportunity is null && candidate is null) return [];
        return (candidate?.ReasonCodes ?? [])
            .Concat(opportunity?.Setup.ReasonCodes ?? [])
            .Concat(opportunity?.SetupQuality?.ReasonCodes ?? [])
            .Concat(opportunity?.StrategicSetupQuality?.ReasonCodes ?? [])
            .Concat(opportunity?.Risk.Basis is { Length: > 0 } basis ? [basis] : [])
            .Concat(score is { } value ? [$"Score {value:0}"] : [])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<string> ExecutionGaps(
        OpportunityRowDto? opportunity,
        IReadOnlyList<string> additional = null!,
        string? bucket = null,
        string? role = null)
    {
        var reasons = (additional ?? [])
            .Concat(opportunity is null || opportunity.Freshness.IsStale
                ? []
                : DistinctReasons(opportunity, null))
            .Where(IsExecutionGap)
            .Where(reason => !IgnoreExecutionGapForContext(reason, bucket, role))
            .ToList();
        if (opportunity?.UsesUnderlying == true)
            reasons.Add("Listing and underlying analysis currencies differ; validate a comparable listing basis.");
        if (opportunity?.Freshness.IsStale == true)
            reasons.Add(
                $"Supplementary technical evidence is stale for {opportunity.Freshness.ExpectedSession:yyyy-MM-dd}; refresh the listing-specific analysis before relying on indicator context.");
        return reasons
            .Select(PresentExecutionGap)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IgnoreExecutionGapForContext(string reason, string? bucket, string? role)
    {
        var exit = bucket is nameof(DecisionBucket.TrimExit) or nameof(DecisionBucket.RiskReview);
        var strategic = string.Equals(role, "Strategic", StringComparison.OrdinalIgnoreCase);
        var scannerEntryRisk = reason.Equals("NoValidStop", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("DynamicStopMissing", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("StructuralStopUnavailable", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("StopAtOrAboveEntry", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("StopOutsideVolatilityBand", StringComparison.OrdinalIgnoreCase)
            || reason.Equals("NoStructuralTarget", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("ATR % (no valid setup)", StringComparison.OrdinalIgnoreCase);
        return scannerEntryRisk && (exit || strategic);
    }

    private static string PresentExecutionGap(string reason)
    {
        if (reason.Equals("NoValidStop", StringComparison.OrdinalIgnoreCase))
            return "No verified new-entry stop is available from the scanner.";
        if (reason.Equals("DynamicStopMissing", StringComparison.OrdinalIgnoreCase))
            return "The scanner-generated dynamic stop is unavailable; review structural, personal or Risk Plan protection before entry.";
        if (reason.Equals("StructuralStopUnavailable", StringComparison.OrdinalIgnoreCase))
            return "A structural stop level could not be validated.";
        if (reason.Equals("StopAtOrAboveEntry", StringComparison.OrdinalIgnoreCase))
            return "The proposed stop is not below the proposed entry.";
        if (reason.Equals("StopOutsideVolatilityBand", StringComparison.OrdinalIgnoreCase))
            return "The proposed stop is outside the accepted volatility band.";
        if (reason.Equals("NoStructuralTarget", StringComparison.OrdinalIgnoreCase))
            return "No valid structural target is available for the proposed entry.";
        if (reason.Contains("ATR % (no valid setup)", StringComparison.OrdinalIgnoreCase))
            return "ATR-based entry risk is unavailable because no valid new-entry setup was produced.";
        if (reason.Contains("StopEvidenceUnverified", StringComparison.OrdinalIgnoreCase))
            return "Stop evidence exists but is not fully verified.";
        return reason;
    }

    private static bool IsExecutionGap(string reason) =>
        reason.Equals("NoValidStop", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("DynamicStopMissing", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("StructuralStopUnavailable", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("StopAtOrAboveEntry", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("StopOutsideVolatilityBand", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("NoStructuralTarget", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("MarketSetupUnavailable", StringComparison.OrdinalIgnoreCase)
        || reason.Equals("MultipleRiskPlanTargets", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("StopEvidenceUnverified", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("ATR % (no valid setup)", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("Unverified", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("Unavailable", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("Missing", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("NotEvaluated", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("EtfScoringDeferred", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("Cdr", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("Basis", StringComparison.OrdinalIgnoreCase);

    private static bool IsAgainstReason(string reason, bool exitDecision = false)
    {
        if (exitDecision
            && (reason.Contains("P >", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Bullish", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Above", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Positive", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (exitDecision
            && (reason.Contains("Overbought", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Active Sell Trigger", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Negative", StringComparison.OrdinalIgnoreCase)
                || reason.Contains("Breakdown", StringComparison.OrdinalIgnoreCase)))
            return false;

        return reason.Contains("Negative", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("Breakdown", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("Overbought", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("Failed", StringComparison.OrdinalIgnoreCase)
               || reason.Contains("Rejected", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<TradingDecisionSavedRiskDto> BuildSavedRisk(
        string symbol, IReadOnlyList<SwingTradeRowDto> rows) =>
        rows.Where(r => string.Equals(r.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
            .Select(r => new TradingDecisionSavedRiskDto(
                r.Account,
                r.PlannedStop,
                r.TargetPrice,
                r.BrokerStopTrigger,
                r.Currency,
                r.BrokerStops.Count > 0,
                r.BrokerVerification))
            .ToArray();

    private static IReadOnlyList<string> RiskTargetGaps(
        string symbol, IReadOnlyList<SwingTradeRowDto> rows)
    {
        var targets = rows
            .Where(row => string.Equals(row.Symbol, symbol, StringComparison.OrdinalIgnoreCase)
                          && row.TargetPrice is > 0m)
            .Select(row => (row.TargetPrice, row.Currency))
            .Distinct()
            .ToArray();
        return targets.Length > 1
            ? ["Multiple active Swing Risk Plan targets conflict; no single target can be displayed."]
            : [];
    }

    private sealed record DecisionEvidenceSections(
        IReadOnlyList<string> For, IReadOnlyList<string> Against);

    private static DecisionEvidenceSections BalancedEvidence(
        OpenDecisionDto? decision,
        OpportunityRowDto? opportunity,
        OpportunityCandidateDto? candidate,
        bool exitDecision,
        string? role)
    {
        var evidence = decision is null
            ? opportunity?.Freshness.IsStale == true
                ? []
                : DistinctReasons(opportunity, candidate)
            : SupportingEvidence(
                decision,
                opportunity?.Freshness.IsStale == true ? [] : DistinctReasons(opportunity, null));
        var supporting = new List<string>();
        var counter = new List<string>();
        foreach (var reason in evidence)
        {
            if (IsExecutionGap(reason) || IsProvenanceReason(reason))
                continue;
            (IsAgainstReason(reason, exitDecision) ? counter : supporting).Add(reason);
        }

        if (opportunity?.Freshness.IsStale != true)
            AddSupplementaryEvidence(
                supporting, counter, opportunity, exitDecision,
                string.Equals(role, "Strategic", StringComparison.OrdinalIgnoreCase));
        return new(
            supporting.Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal).ToArray(),
            counter.Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal).ToArray());
    }

    private static TradingDecisionDetailsDto AddManualPlanEvidence(
        TradingDecisionDetailsDto details,
        OpportunityRowDto? opportunity,
        TradingDecisionPlanDto plan)
    {
        if (opportunity?.Freshness.IsStale == true) return details;
        var evidence = BalancedEvidence(
            null,
            opportunity,
            null,
            plan.Intent is TradingDecisionPlanIntents.Sell
                or TradingDecisionPlanIntents.Trim
                or TradingDecisionPlanIntents.Protect,
            plan.Role);
        return details with
        {
            ReasonsFor = (details.ReasonsFor ?? [])
                .Concat(evidence.For.Select(reason => $"My Plan context: {reason}"))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
            ReasonsAgainst = (details.ReasonsAgainst ?? [])
                .Concat(evidence.Against.Select(reason => $"My Plan context: {reason}"))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
        };
    }

    private static void AddSupplementaryEvidence(
        List<string> supporting,
        List<string> counter,
        OpportunityRowDto? opportunity,
        bool exitDecision,
        bool strategic)
    {
        if (opportunity is null) return;
        var indicators = opportunity.Indicators;
        var prefix = $"Supplementary Opportunity evidence"
            + (opportunity.Freshness.DataAsOfDate is { } asOf
                ? $" ({asOf:yyyy-MM-dd})"
                : string.Empty)
            + ": ";

        void Add(bool favorable, string text) =>
            (favorable == !exitDecision ? supporting : counter).Add(prefix + text);

        var price = indicators.Price;
        if (price is > 0m)
        {
            var above = new List<string>();
            var below = new List<string>();
            if (indicators.Ema20 is > 0m)
                (price > indicators.Ema20 ? above : below).Add("EMA20");
            if (indicators.Sma50 is > 0m)
                (price > indicators.Sma50 ? above : below).Add("SMA50");
            if (indicators.Sma200 is > 0m)
                (price > indicators.Sma200 ? above : below).Add("SMA200");
            if (above.Count >= 2)
                Add(true, $"Price is above {string.Join(", ", above)}.");
            else if (below.Count >= 2)
                Add(false, $"Price is below {string.Join(", ", below)}.");
        }

        if (indicators.Rsi14 is { } rsi)
        {
            var signal = indicators.RsiSignal;
            if (rsi >= 55m || (signal is >= 55m))
                Add(true,
                    $"RSI {rsi:0.##}{(signal is null ? string.Empty : $" and RSI signal {signal:0.##}")} remain constructive.");
            else if (rsi <= 45m || (signal is <= 45m))
                Add(false,
                    $"RSI {rsi:0.##}{(signal is null ? string.Empty : $" and RSI signal {signal:0.##}")} remain weak.");
        }

        if (indicators.MacdHistogram is { } macd && macd != 0m)
            Add(macd > 0m,
                $"MACD histogram is {(macd > 0m ? "positive" : "negative")} at {macd:0.###}.");

        var rs20 = indicators.Rs20Pp;
        var rs60 = indicators.Rs60Pp;
        if (rs20 is not null && rs60 is not null
            && (rs20 > 0m || rs60 > 0m || rs20 < 0m || rs60 < 0m))
        {
            var favorable = rs20 > 0m && rs60 > 0m;
            var unfavorable = rs20 < 0m && rs60 < 0m;
            if (favorable || unfavorable)
                Add(favorable,
                    $"Relative strength is {(favorable ? "positive" : "negative")} over 20D/60D ({rs20:0.0}/{rs60:0.0} pp).");
        }

        if (indicators.VolumeRatio is { } volume && volume < 1m)
        {
            var volumeText =
                $"Volume is below its average at {volume:0.##}x; this limits conviction but does not establish bearishness by itself.";
            counter.Add(prefix + volumeText);
        }

        if (opportunity.Setup.RewardRisk is { } rewardRisk && rewardRisk < 1m)
        {
            counter.Add(prefix + (exitDecision
                ? $"New-entry reward/risk is {rewardRisk:0.00}:1; this is relevant to a new entry, not an exit by itself."
                : $"New-entry reward/risk is weak at {rewardRisk:0.00}:1."));
        }

        var support = opportunity.SetupQuality?.Support
            ?? opportunity.StrategicSetupQuality?.Support;
        var resistance = opportunity.SetupQuality?.Resistance
            ?? opportunity.StrategicSetupQuality?.Resistance;
        if (price is > 0m && support is > 0m && price > support)
            Add(true,
                $"Structural support at {support:0.##} remains below the current price; no support break is evidenced.");
        if (price is > 0m && resistance is > 0m && price < resistance)
        {
            var distance = (resistance.Value - price.Value) / price.Value * 100m;
            counter.Add(prefix
                + $"At the completed-session evidence price, resistance at {resistance:0.##} is {distance:0.0}% above price; current quote distance may differ.");
        }

        var divergence = opportunity.RsiDivergence;
        if (divergence is not null
            && divergence.EvidenceHealth != "Stale"
            && !string.IsNullOrWhiteSpace(divergence.Direction))
        {
            var bullish = divergence.Direction.Contains("Bull", StringComparison.OrdinalIgnoreCase)
                || divergence.Direction.Contains("Buy", StringComparison.OrdinalIgnoreCase);
            Add(bullish,
                $"RSI divergence evidence is {divergence.Direction} ({divergence.Status}); it is advisory only.");
        }

        if (strategic && !exitDecision)
            supporting.Add(prefix + "Strategic review uses structural evidence, not a Swing-specific staged-entry stop.");
    }

    private static IReadOnlyList<string> SupportingEvidence(
        OpenDecisionDto decision, IReadOnlyList<string> existing)
    {
        var evidence = existing.ToList();
        if (string.IsNullOrWhiteSpace(decision.TechnicalContextJson)) return evidence;
        try
        {
            using var doc = JsonDocument.Parse(decision.TechnicalContextJson);
            AddEvidenceLabel(evidence, doc.RootElement, "trendShift", "Trend");
            AddEvidenceLabel(evidence, doc.RootElement, "trendSetup", "Setup");
            if (doc.RootElement.TryGetProperty("technicalFacts", out var technical)
                && technical.ValueKind == JsonValueKind.Object)
            {
                AddEvidenceLabel(evidence, technical, "maStructure", "MA structure");
                AddEvidenceLabel(evidence, technical, "maCrossState", "MA cross");
                if (technical.TryGetProperty("priceStructure", out var structure)
                    && structure.ValueKind == JsonValueKind.Object)
                {
                    var state = TryString(structure, "keyLevelState");
                    var role = TryString(structure, "keyLevelRole");
                    if (!string.IsNullOrWhiteSpace(state))
                        evidence.Add($"Price structure: {state}{(string.IsNullOrWhiteSpace(role) ? "" : $" ({role})")}");
                }
            }
        }
        catch (JsonException)
        {
        }
        return evidence.Where(value => !string.IsNullOrWhiteSpace(value)
            && !IsProvenanceReason(value)).Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void AddEvidenceLabel(
        List<string> evidence, JsonElement element, string propertyName, string label)
    {
        var value = TryString(element, propertyName);
        if (!string.IsNullOrWhiteSpace(value) && !value.Equals("NONE", StringComparison.OrdinalIgnoreCase))
            evidence.Add($"{label}: {value}");
    }

    private static bool IsProvenanceReason(string reason) =>
        reason.Contains("evaluated on", StringComparison.OrdinalIgnoreCase)
        || reason.Contains("evidence as of", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, StockQuote> BuildStoredQuotes(
        IReadOnlyList<PortfolioSummaryDto> portfolio,
        IReadOnlyList<WatchlistSummaryDto> watchlist)
    {
        var result = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in watchlist)
            if (row.Quote is not null) result[row.Item.Symbol] = row.Quote;
        foreach (var row in portfolio)
            if (row.Quote is not null) result[row.Item.Symbol] = row.Quote;
        return result;
    }

    private static TradingDecisionQuoteDto ToQuoteDto(
        StockQuote? quote, string source, DateTime? fetchedAtUtc = null, decimal? sourceAlternative = null,
        string? sourceCurrency = null, decimal? sourceChangePct = null, DateTime? sourceFetchedAtUtc = null)
    {
        if (quote is null || quote.CurrentPrice <= 0m)
            return new TradingDecisionQuoteDto(sourceAlternative is > 0m ? sourceAlternative : null,
                sourceChangePct, sourceCurrency, null, fetchedAtUtc ?? sourceFetchedAtUtc, null,
                sourceAlternative is > 0m ? "TechnicalSnapshot" : "Unavailable", source);
        DateTime? providerAt = null;
        if (quote.SourcePriceTimestamp is { } timestamp)
            providerAt = DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime;
        DateTime? fetched = fetchedAtUtc;
        if (fetched is null && quote.Timestamp > 0)
            fetched = DateTimeOffset.FromUnixTimeSeconds(quote.Timestamp).UtcDateTime;
        var freshness = IsBehindCompletedSession(quote.Symbol, providerAt ?? fetched) ? "Stale"
            : source == "QuoteRefresh" ? QuoteFreshness(quote, providerAt, fetchedAtUtc ?? DateTime.UtcNow)
            : "Stored";
        return new TradingDecisionQuoteDto(
            quote.CurrentPrice, quote.ChangePercent, quote.Currency, quote.MarketState,
            fetched, providerAt, freshness, source);
    }

    /// <summary>A newer session of the listing's exchange has completed since the price was observed.</summary>
    private static bool IsBehindCompletedSession(string symbol, DateTime? observedUtc) =>
        observedUtc is { } at && !string.IsNullOrWhiteSpace(symbol)
        && TradingCalendar.TorontoDate(at)
            < TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor(symbol));

    private static string QuoteFreshness(StockQuote quote, DateTime? providerAt, DateTime nowUtc)
    {
        if (!string.Equals(quote.MarketState, "REGULAR", StringComparison.OrdinalIgnoreCase)) return "OutOfSession";
        if (providerAt is null) return "Unverified";
        return nowUtc - providerAt.Value <= TimeSpan.FromMinutes(30) ? "Fresh" : "Stale";
    }

    private static TradingDecisionQuoteDto ToManualQuote(TradingDecisionPlanDto plan, StockQuote? quote = null)
    {
        if (quote is not null)
            return ToQuoteDto(quote, "StoredSnapshot");
        var freshness = plan.LastQuotePrice is null ? "Unavailable"
            : IsBehindCompletedSession(plan.Symbol, plan.LastQuoteProviderAtUtc ?? plan.LastQuoteFetchedAtUtc) ? "Stale"
            : string.Equals(plan.LastQuoteMarketState, "REGULAR", StringComparison.OrdinalIgnoreCase) ? "Stored"
            : "OutOfSession";
        return new TradingDecisionQuoteDto(
            plan.LastQuotePrice,
            plan.LastQuoteChangePct,
            plan.LastQuoteCurrency ?? plan.Currency,
            plan.LastQuoteMarketState,
            plan.LastQuoteFetchedAtUtc,
            plan.LastQuoteProviderAtUtc,
            freshness,
            "ManualPlanSnapshot");
    }

    private static bool ManualRoleMatches(string planRole, string? rowRole) =>
        rowRole is not null &&
        (string.Equals(planRole, rowRole, StringComparison.OrdinalIgnoreCase) ||
         (!string.Equals(planRole, TradingDecisionPlanRoles.Swing, StringComparison.OrdinalIgnoreCase)
          && !string.Equals(rowRole, TradingDecisionPlanRoles.Swing, StringComparison.OrdinalIgnoreCase)));

    private static string? CombineConditions(string? system, string? manual)
    {
        if (string.IsNullOrWhiteSpace(system)) return manual;
        if (string.IsNullOrWhiteSpace(manual) ||
            string.Equals(system, manual, StringComparison.Ordinal)) return system;
        return $"System: {system} Manual: {manual}";
    }

    private async Task<HiddenState> ReadHiddenAsync(string userId, CancellationToken ct)
    {
        var pref = await db.UserPreferences.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == HiddenPreferenceKey, ct);
        if (pref is null || string.IsNullOrWhiteSpace(pref.PreferenceValue))
            return HiddenState.Empty;
        try
        {
            var value = JsonSerializer.Deserialize<HiddenStateDto>(pref.PreferenceValue, Json);
            if (value is null) return HiddenState.Empty;
            var sessions = value.HiddenSessions is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(value.HiddenSessions, StringComparer.Ordinal);
            foreach (var rowKey in value.Hidden ?? [])
                sessions.TryAdd(rowKey, value.TradingDate);
            return new HiddenState(
                new HashSet<string>(value.Hidden ?? [], StringComparer.Ordinal),
                sessions);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Trading Decisions hide preference for {UserId} is invalid; ignoring it.", userId);
            return HiddenState.Empty;
        }
    }

    private static DateOnly BoardTradingDate(DateTime utcNow)
    {
        var date = TradingCalendar.TorontoDate(utcNow);
        return TradingCalendar.IsTradingDay(date, MarketExchange.Tsx)
            ? date
            : TradingCalendar.PreviousTradingDay(date, MarketExchange.Tsx);
    }

    private enum TradingDecisionCategory { Buy, Exit, Manual, Watch }
    private sealed record HiddenState(
        HashSet<string> Hidden,
        Dictionary<string, string> Sessions)
    {
        public static HiddenState Empty =>
            new(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

        public bool IsHidden(string rowKey, string symbol, DateTime utcNow) =>
            Hidden.Contains(rowKey)
            && Sessions.TryGetValue(rowKey, out var session)
            && session == TradingSessionDate(symbol, utcNow).ToString("yyyy-MM-dd");

        public bool Hide(string rowKey, string symbol, DateTime utcNow)
        {
            var session = TradingSessionDate(symbol, utcNow).ToString("yyyy-MM-dd");
            var changed = Hidden.Add(rowKey)
                || !Sessions.TryGetValue(rowKey, out var existing)
                || existing != session;
            Sessions[rowKey] = session;
            return changed;
        }
    }

    internal static DateOnly TradingSessionDate(string symbol, DateTime utcNow)
    {
        var exchange = TradingCalendar.ExchangeFor(symbol);
        var date = TradingCalendar.TorontoDate(utcNow);
        return TradingCalendar.IsTradingDay(date, exchange)
            ? date
            : TradingCalendar.PreviousTradingDay(date, exchange);
    }

    private sealed record HiddenStateDto(
        string TradingDate,
        string[] Hidden,
        Dictionary<string, string>? HiddenSessions = null);
}
