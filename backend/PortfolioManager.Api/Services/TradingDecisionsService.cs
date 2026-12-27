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
    ILogger<TradingDecisionsService> logger) : ITradingDecisionsService
{
    public const string HiddenPreferenceKey = "tradingDecisions.hidden.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> WatchActions =
        new(["BUY WATCH", "REVERSAL WATCH"], StringComparer.Ordinal);

    public Task<TradingDecisionsResponse> GetAsync(string userId, CancellationToken ct) =>
        BuildAsync(userId, freshQuotes: false, ct);

    public Task<TradingDecisionsResponse> RefreshQuotesAsync(string userId, CancellationToken ct) =>
        BuildAsync(userId, freshQuotes: true, ct);

    public async Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildTechnicalEvidenceAsync(
        string userId, CancellationToken ct)
    {
        var opportunity = await opportunities.GetLatestAsync(userId, ct);
        var opportunitySymbols = opportunity.Rows.Select(r => r.Symbol)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var manualSymbols = (await manualPlans.GetActiveAsync(userId, ct))
            .Select(p => p.Symbol)
            .Where(symbol => !opportunitySymbols.Contains(symbol))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return await technicalEvidence.RebuildAsync(userId, manualSymbols, ct);
    }

    public async Task HideAsync(string userId, string rowKey, CancellationToken ct)
    {
        var board = await BuildAsync(userId, freshQuotes: false, ct);
        if (!board.Rows.Any(r => string.Equals(r.RowKey, rowKey, StringComparison.Ordinal)))
            throw new ArgumentException("The decision is not present on today's board.");

        var today = BoardTradingDate(DateTime.UtcNow);
        var state = await ReadHiddenAsync(userId, today, ct);
        if (!state.Hidden.Add(rowKey)) return;

        var preference = await db.UserPreferences.SingleOrDefaultAsync(
            p => p.UserId == userId && p.PreferenceKey == HiddenPreferenceKey, ct);
        var stored = new HiddenStateDto(today.ToString("yyyy-MM-dd"), state.Hidden.Order(StringComparer.Ordinal).ToArray());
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
        string userId, bool freshQuotes, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = BoardTradingDate(now);
        var open = await openDecisions.GetAsync(userId, null, ct);
        var snapshot = await opportunities.GetLatestAsync(userId, ct);
        var details = await opportunities.GetLatestDetailsAsync(userId, ct);
        var portfolio = await portfolioSnapshots.GetLatestAsync(userId, ct) ?? [];
        var watchlist = await watchlistSnapshots.GetLatestAsync(userId, ct) ?? [];
        var risk = await swingTrading.GetOpenTradesAsync(ct);
        var hidden = await ReadHiddenAsync(userId, today, ct);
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
        var rows = new List<TradingDecisionRowDto>();

        foreach (var decision in open.Items)
        {
            opportunityBySymbol.TryGetValue(decision.Symbol, out var opportunity);
            detailBySymbol.TryGetValue(decision.Symbol, out var opportunityDetail);
            var role = decision.Role ?? opportunity?.WatchlistRole ?? opportunity?.Roles.FirstOrDefault();
            var candidate = PickCandidate(opportunity, role);
            rows.Add(BuildActionRow(
                decision, opportunity, opportunityDetail, candidate, snapshot.SnapshotId, quotes, risk.Rows));
        }

        var actionableSymbols = rows.Select(r => r.Symbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var opportunity in snapshot.Rows)
        {
            if (opportunity.RowStatus != "Ok" || actionableSymbols.Contains(opportunity.Symbol))
                continue;
            var watch = PickWatchCandidate(opportunity);
            if (watch is null) continue;
            detailBySymbol.TryGetValue(opportunity.Symbol, out var opportunityDetail);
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

        var visibleSystem = rows
            .Where(r => !hidden.Hidden.Contains(r.RowKey))
            .ToList();
        var consumedManual = new HashSet<long>();
        var combinedSystem = new List<TradingDecisionRowDto>();
        foreach (var row in visibleSystem)
        {
            var matches = plans.Where(p =>
                !consumedManual.Contains(p.Id) &&
                string.Equals(p.Symbol, row.Symbol, StringComparison.OrdinalIgnoreCase)
                && ManualRoleMatches(p.Role, row.Role)).ToList();
            if (matches.Count != 1) { combinedSystem.Add(row); continue; }
            var plan = matches[0];
            consumedManual.Add(plan.Id);
            combinedSystem.Add(row with
            {
                HasManualPlan = true,
                SystemRowKey = row.RowKey,
                ManualPlans = [plan],
                Management = new TradingDecisionManagementDto(
                    "ManualPlan", plan.ManualAction, plan.Notes, null),
                ApplicationNextCondition = row.NextCondition,
                ManualNextCondition = plan.NextCondition,
                TechnicalLevels = AddPersonalLevels(row.TechnicalLevels ?? [], plan, row.Quote),
                PrimaryTechnicalLevel = PrimaryLevel(
                    AddPersonalLevels(row.TechnicalLevels ?? [], plan, row.Quote), row.Category,
                    plan.Intent is "BUY" or "ADD"),
            });
        }
        var manualOnly = plans
            .Where(plan => !consumedManual.Contains(plan.Id))
            .Select(plan => BuildManualRow(
                plan, manualTechnical.GetValueOrDefault(plan.Symbol), quotes.GetValueOrDefault(plan.Symbol)))
            .ToList();
        var visible = combinedSystem.Concat(manualOnly)
            .OrderBy(r => r.SortPriority)
            .ThenBy(r => r.Category, StringComparer.Ordinal)
            .ThenBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToList();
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
        StockQuote? quote)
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
        var technicalLevels = AddPersonalLevels(technical?.Levels ?? [], plan, currentQuote);
        var primary = PrimaryLevel(technicalLevels, "Manual",
            plan.Intent is "BUY" or "ADD");
        return new TradingDecisionRowDto(
            rowKey,
            rowKey,
            "ManualPlan",
            nameof(TradingDecisionCategory.Manual),
            plan.Symbol,
            plan.CompanyName,
            plan.AnalysisSymbol,
            !string.Equals(plan.AnalysisSymbol, plan.Symbol, StringComparison.OrdinalIgnoreCase),
            plan.Role,
            false,
            direction,
            "No app recommendation",
            null,
            "ManualPlan",
            null,
            null,
            null,
            false,
            new TradingDecisionManagementDto("ManualPlan", plan.ManualAction, plan.Notes, null),
            currentQuote,
            levels,
            plan.NextCondition,
            null,
            null,
            null,
            plan.LastQuoteFetchedAtUtc,
            null,
            plan.IsIllustrative ? "Illustrative / unvalidated" : "Manual",
            2,
            new TradingDecisionDetailsDto(
                null, null, [], ["Manual plan — not an authoritative app recommendation"],
                [], "User-created manual plan"),
            true,
            null,
            [plan],
            null,
            plan.NextCondition,
            technicalLevels,
            primary,
            primary?.NextCondition,
            technical is null ? "Unavailable" : technical.Status);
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
            category == TradingDecisionCategory.Buy, candidate?.IsActionable == true, false);
        return new TradingDecisionRowDto(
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
                sourceAlternative: opportunity?.Indicators.Price,
                sourceCurrency: opportunity?.Currency,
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
            TechnicalState(opportunity, technicalLevels));
    }

    private static IReadOnlyList<TradingDecisionTechnicalLevelDto> ToTechnicalLevels(
        string symbol,
        OpportunityRowDto? opportunity,
        OpportunityDetailDto? detail,
        RsiScanResult? scan,
        DateOnly? evidenceSession,
        bool authoritativeEntry,
        bool candidateEntry,
        bool manualEntry)
    {
        if (opportunity is null && scan is null) return [];
        return TradingTechnicalEvidenceProjector.Project(new TradingTechnicalProjectionInput(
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
            manualEntry));
    }

    private static IReadOnlyList<TradingDecisionTechnicalLevelDto> AddPersonalLevels(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> technical,
        TradingDecisionPlanDto plan,
        TradingDecisionQuoteDto quote)
    {
        var result = technical.ToList();
        if (plan.EntryPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalEntry", "My entry level", plan.EntryPrice.Value));
        if (plan.TargetPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalTarget", "My target level", plan.TargetPrice.Value));
        if (plan.StopPrice is > 0m)
            result.Add(PersonalLevel(plan, quote, "PersonalInvalidation", "My stop / invalidation", plan.StopPrice.Value));
        return result;
    }

    private static TradingDecisionTechnicalLevelDto PersonalLevel(
        TradingDecisionPlanDto plan, TradingDecisionQuoteDto quote, string kind, string label, decimal value)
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
            plan.NextCondition ?? "User-entered level; not a verified technical calculation.");
    }

    private static TradingDecisionRowDto WithRefreshedQuote(
        TradingDecisionRowDto row, StockQuote quote, DateTime nowUtc)
    {
        var current = ToQuoteDto(quote, "QuoteRefresh", nowUtc);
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
        return row with
        {
            Quote = current,
            TechnicalLevels = levels,
            PrimaryTechnicalLevel = row.PrimaryTechnicalLevel is null ? null
                : levels.FirstOrDefault(l => l.LevelKey == row.PrimaryTechnicalLevel.LevelKey),
        };
    }

    private static TradingDecisionTechnicalLevelDto? PrimaryLevel(
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels, string category, bool manualEntry)
    {
        if (levels.Count == 0) return null;
        return TradingTechnicalEvidenceProjector.Primary(
            levels, category == nameof(TradingDecisionCategory.Exit) ? "Exit"
                : category == nameof(TradingDecisionCategory.Buy) ? "Buy"
                : category,
            manualEntry);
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
        var normalized = opportunity.Symbol.Trim().ToUpperInvariant();
        var stable = $"watch:{normalized}:{candidate.Role}:{candidate.FinalActionId}";
        var risk = BuildSavedRisk(opportunity.Symbol, riskRows);
        var technicalLevels = ToTechnicalLevels(
            opportunity.Symbol, opportunity, detail, null, null, false, candidate.IsActionable, false);
        return new TradingDecisionRowDto(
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
                sourceAlternative: opportunity.Indicators.Price,
                sourceCurrency: opportunity.Currency,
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
                DistinctReasons(opportunity, candidate),
                risk,
                "Trading Opportunities immutable snapshot"),
            false,
            null,
            null,
            candidate.Reason ?? "Review the existing candidate evidence and wait for authoritative confirmation.",
            null,
            technicalLevels,
            PrimaryLevel(technicalLevels, "Watch", false),
            TradingTechnicalEvidenceProjector.TechnicalNextCondition(technicalLevels),
            TechnicalState(opportunity, technicalLevels));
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
        IReadOnlyList<SwingTradeRowDto> riskRows) =>
        new(
            decision.Rationale,
            null,
            decision.ReasonCodes ?? [],
            opportunity is null ? [] : DistinctReasons(opportunity, null),
            BuildSavedRisk(decision.Symbol, riskRows),
            opportunity is null ? decision.Evidence : "Signal Tracker + Trading Opportunities");

    private static IReadOnlyList<string> DistinctReasons(
        OpportunityRowDto? opportunity,
        OpportunityCandidateDto? candidate,
        decimal? score = null)
    {
        if (opportunity is null && candidate is null) return [];
        return (candidate?.ReasonCodes ?? [])
            .Concat(opportunity?.Setup.ReasonCodes ?? [])
            .Concat(opportunity?.Risk.Basis is { Length: > 0 } basis ? [basis] : [])
            .Concat(score is { } value ? [$"Score {value:0}"] : [])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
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
        var freshness = source == "QuoteRefresh" ? QuoteFreshness(quote, providerAt, fetchedAtUtc ?? DateTime.UtcNow) : "Stored";
        return new TradingDecisionQuoteDto(
            quote.CurrentPrice, quote.ChangePercent, quote.Currency, quote.MarketState,
            fetched, providerAt, freshness, source);
    }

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
        var freshness = string.Equals(plan.LastQuoteMarketState, "REGULAR", StringComparison.OrdinalIgnoreCase)
            ? "Stored"
            : plan.LastQuotePrice is null ? "Unavailable" : "OutOfSession";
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

    private async Task<HiddenState> ReadHiddenAsync(string userId, DateOnly today, CancellationToken ct)
    {
        var pref = await db.UserPreferences.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId && p.PreferenceKey == HiddenPreferenceKey, ct);
        if (pref is null || string.IsNullOrWhiteSpace(pref.PreferenceValue))
            return new HiddenState(new HashSet<string>(StringComparer.Ordinal));
        try
        {
            var value = JsonSerializer.Deserialize<HiddenStateDto>(pref.PreferenceValue, Json);
            if (value is null || value.TradingDate != today.ToString("yyyy-MM-dd"))
                return new HiddenState(new HashSet<string>(StringComparer.Ordinal));
            return new HiddenState(value.Hidden is null
                ? new HashSet<string>(StringComparer.Ordinal)
                : new HashSet<string>(value.Hidden, StringComparer.Ordinal));
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Trading Decisions hide preference for {UserId} is invalid; ignoring it.", userId);
            return new HiddenState(new HashSet<string>(StringComparer.Ordinal));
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
    private sealed record HiddenState(HashSet<string> Hidden);
    private sealed record HiddenStateDto(string TradingDate, string[] Hidden);
}
