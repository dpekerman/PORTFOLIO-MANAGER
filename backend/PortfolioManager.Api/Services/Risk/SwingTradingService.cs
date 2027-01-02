using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.SwingAlerts;

namespace PortfolioManager.Api.Services.Risk;

public sealed record SwingTradeRowDto(
    string Key, string Symbol, string CompanyName, string Account, int AnchorItemId, IReadOnlyList<int> LotIds,
    string? DecisionSource, DateTime? EpisodeOpenDate, DateTime? FirstPurchaseDate, DateTime? LastExecutionDate, int? DaysHeld,
    string EpisodeResolution, string? EpisodeNote,
    decimal SwingQuantity, decimal TotalQuantity, bool MixedRole, decimal AverageCost,
    string Currency, string CurrencyBasis,
    decimal? CurrentPrice, DateTime? PriceAsOfUtc, DateOnly? PriceSessionDate, string PriceBasis, string PriceSource,
    decimal? MarketValue, decimal? UnrealizedPnl, decimal? UnrealizedPnlPct,
    decimal? PlannedStop, decimal? TargetPrice, string? StopType, bool PlanFromPriorEpisode,
    decimal? BrokerStopTrigger, string? BrokerOrderType, string? BrokerStatus, string? BrokerVerification,
    IReadOnlyList<BrokerStopDto> BrokerStops, decimal? CoveredQuantity, string CoverageState,
    string Protection, IReadOnlyList<string> RiskStatuses, string Severity, int SeverityRank, bool NeedsAttention,
    decimal? DistanceAbs, decimal? DistancePct, string?     GoverningStopSource, string? Observation,
    string PlannedStopState,
    string MonitoringState = "NotMonitored", string? MonitoringReason = null, DateTime? MonitoringAsOfUtc = null);

    public sealed record CurrencyTotalDto(string Currency, decimal MarketValue, decimal UnrealizedPnl, decimal UnrealizedPnlPct);

public sealed record OpenTradesSummaryDto(
    int OpenTrades, int NeedsAttention, IReadOnlyList<CurrencyTotalDto> Totals, DateTime? AsOfUtc, bool AnyStale, bool AnyUnavailable);

public sealed record OpenTradesResponse(
    OpenTradesSummaryDto Summary, IReadOnlyList<SwingTradeRowDto> Rows, decimal ApproachingThresholdPct, string ThresholdNote)
{
    public IReadOnlyList<BrokerOrderReminderDto> BrokerOrderReminders { get; init; } = [];
    public IReadOnlyList<BrokerOrderReminderGroupDto> BrokerOrderReminderGroups { get; init; } = [];
}

public sealed record BrokerOrderReminderDto(string Account, string Symbol, BrokerStopDto Stop);
public sealed record BrokerOrderReminderGroupDto(string Account, string Symbol, DateTime? EpisodeOpenDate, IReadOnlyList<BrokerStopDto> Orders);
public sealed record SwingMonitoringAssessment(string State, string? Reason, DateTime? AsOfUtc);

public sealed record JournalHistoryItemDto(DateTime OccurredAtUtc, string EventType, string Summary);

public sealed record JournalRowDto(
    string Key, string Symbol, string Account, Guid? EpisodeId, string EpisodeResolution,
    DateTime? OpenDate, DateTime? FinalCloseDate, int? DaysHeld, decimal ClosedQuantity,
    decimal? EntryPrice, decimal? ExitPrice, decimal? RealizedPnl, decimal? RealizedPnlPct, string Currency,
    string? OriginalDecisionSource, string? ClosingDecisionSource, string? Thesis, string? Notes,
    string Outcome, bool EpisodeStillOpen, IReadOnlyList<JournalHistoryItemDto> RiskHistory, IReadOnlyList<int> LotIds);

public interface ISwingTradingService
{
    Task<OpenTradesResponse> GetOpenTradesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<JournalRowDto>> GetJournalAsync(CancellationToken ct = default);
}

public sealed class SwingTradingService(
    AppDbContext db,
    IHttpContextAccessor httpCtx,
    IConfiguration config,
    IPortfolioSnapshotService? snapshots = null,
    TimeProvider? clock = null) : ISwingTradingService
{
    public const string ThresholdNote = "Advisory alert threshold in Portfolio Manager only. It is not a broker order level and does not place or change any order.";
    private readonly RiskUserContext _user = new(httpCtx);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private IQueryable<T> Mine<T>(IQueryable<T> q) where T : class
    {
        if (_user.IsAdmin) return q;
        var uid = _user.UserId;
        return typeof(T) == typeof(RiskPlan)
            ? (IQueryable<T>)((IQueryable<RiskPlan>)q).Where(x => x.UserId == uid || x.UserId == null)
            : typeof(T) == typeof(BrokerStopRecord)
                ? (IQueryable<T>)((IQueryable<BrokerStopRecord>)q).Where(x => x.UserId == uid || x.UserId == null)
                : q;
    }

    private async Task<Dictionary<string, StockQuote>> QuotesAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
        if (snapshots is null || _user.UserId is null) return map;
        var snap = await snapshots.GetLatestAsync(_user.UserId, ct);
        foreach (var s in snap ?? [])
            if (s.Quote is not null) map[s.Item.Symbol] = s.Quote;
        return map;
    }

    public async Task<OpenTradesResponse> GetOpenTradesAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var quotes = await QuotesAsync(ct);
        var snap = await new OpenRiskReader(db, config, _clock).ReadAsync(new RiskScope(_user.UserId, _user.IsAdmin), quotes, ct);
        var threshold = snap.ThresholdPct;
        var lots = await _user.OwnedLots(db).AsNoTracking().ToListAsync(ct);
        var positions = snap.Positions.Select(p => p.Position).ToList();
        var stops = snap.AllStops;
        var observedSymbols = positions.Select(p => p.Symbol).ToArray();
        var observations = await db.SwingQuoteObservations.AsNoTracking()
            .Where(o => observedSymbols.Contains(o.Symbol))
            .ToDictionaryAsync(o => o.Symbol, StringComparer.OrdinalIgnoreCase, ct);
        var rows = new List<SwingTradeRowDto>();

        foreach (var rp in snap.Positions)
        {
            var pos = rp.Position;
            var swingLots = pos.OpenLots.Where(l => l.IsSwing).ToList();
            var quote = rp.Quote;
            var evidence = rp.Evidence;
            var (currency, basis) = TradingCurrency.Resolve(pos.Symbol, quote?.Currency);
            var owner = rp.Owner;
            var plan = rp.Plan;
            var planCurrent = rp.PlanCurrent;
            var active = rp.ActiveStops.ToList();
            var eval = rp.Evaluation;
            var monitored = (planCurrent && (plan?.PlannedStopPrice is > 0m || plan?.TargetPrice is > 0m))
                            || active.Count > 0;
            observations.TryGetValue(pos.Symbol, out var observation);
            var monitoring = AssessMonitoring(pos.Symbol, quote, observation, monitored, config, now);
            var avg = swingLots.Sum(l => l.AverageCostBasis * l.Shares) / pos.SwingQuantity;
            decimal? price = evidence.Price is > 0 ? evidence.Price : null;
            decimal? mv = price is null ? null : Math.Round(price.Value * pos.SwingQuantity, 2);
            decimal? pnl = price is null ? null : Math.Round((price.Value - avg) * pos.SwingQuantity, 2);
            decimal? pnlPct = price is null || avg <= 0 ? null : Math.Round((price.Value - avg) / avg * 100m, 2);
            var top = active.FirstOrDefault();
            var anchor = swingLots.OrderBy(l => l.OpenDate ?? DateTime.MaxValue).ThenBy(l => l.Id).First();
            var company = lots.FirstOrDefault(l => l.Id == anchor.Id)?.CompanyName ?? pos.Symbol;

            rows.Add(new SwingTradeRowDto(
                $"{owner ?? "legacy"}|{pos.Account}|{pos.Symbol}", pos.Symbol, company, pos.Account, anchor.Id, swingLots.Select(l => l.Id).ToList(),
                anchor.DecisionSource, pos.EpisodeOpenDate, pos.FirstPurchaseDate, pos.LastExecutionDate,
                pos.EpisodeOpenDate is null ? null : TradeEpisodeResolver.DaysHeld(pos.EpisodeOpenDate, now),
                pos.Resolution, pos.ResolutionNote, pos.SwingQuantity, pos.TotalQuantity, pos.MixedRole, Math.Round(avg, 4),
                currency, basis, price, evidence.AsOfUtc, evidence.SessionDate, evidence.Basis, evidence.Source,
                mv, pnl, pnlPct,
                planCurrent ? plan!.PlannedStopPrice : null, planCurrent ? plan!.TargetPrice : null, planCurrent ? plan!.StopType : null,
                plan is not null && !planCurrent,
                top?.TriggerPrice, top?.OrderType, top?.UserStatus, top?.BrokerVerificationStatus,
                active.Select(s => RiskService.ToDto(s, pos)).ToList(), eval.CoveredQuantity, eval.CoverageState,
                eval.Protection, eval.Statuses, eval.Severity, eval.Rank, eval.NeedsAttention,
                eval.DistanceAbs, eval.DistancePct, eval.GoverningStopSource, eval.Observation, eval.PlannedStopState,
                monitoring.State, monitoring.Reason, monitoring.AsOfUtc));
        }

        var ordered = rows.OrderBy(r => r.SeverityRank).ThenBy(r => r.DistancePct ?? decimal.MaxValue).ThenBy(r => r.Symbol).ToList();
        var totals = ordered.Where(r => r.MarketValue is not null).GroupBy(r => r.Currency).Select(g =>
        {
            var mv = g.Sum(r => r.MarketValue!.Value);
            var pnl = g.Sum(r => r.UnrealizedPnl ?? 0);
            var cost = mv - pnl;
            return new CurrencyTotalDto(g.Key, mv, pnl, cost <= 0 ? 0 : Math.Round(pnl / cost * 100m, 2));
        }).ToList();
        var asOf = ordered.Where(r => r.PriceAsOfUtc.HasValue).Select(r => r.PriceAsOfUtc).Min();

        // Retired (closed-episode) orders always remind. A still-active order reminds only when no open Swing position owns it,
        // and never when it belongs to an open holding of another investment role.
        bool OtherRoleOwns(BrokerStopRecord s) => lots.Any(l => l.TransactionType == "OPEN" && l.Shares > 0
            && !string.Equals(l.HoldingRole, "Swing", StringComparison.OrdinalIgnoreCase)
            && l.Symbol == s.Symbol && l.AccountType == s.AccountType
            && (l.UserId == s.UserId || l.UserId == null || s.UserId == null)
            && (s.TradeEpisodeId is null || l.TradeEpisodeId == s.TradeEpisodeId));
        var reminders = stops.Where(s => s.BrokerCancellationUnverified ||
                (BrokerUserStatuses.IsActive(s.UserStatus) && !OtherRoleOwns(s) && !positions.Any(p =>
                    (p.OpenLots[0].UserId == s.UserId || (p.OpenLots[0].UserId == null && s.UserId == _user.UserId))
                    && p.Account == s.AccountType && p.Symbol == s.Symbol
                    && RiskService.BelongsToEpisode(s.TradeEpisodeId, s.EpisodeOpenDate, p))))
            .OrderBy(s => s.AccountType).ThenBy(s => s.Symbol).ThenBy(s => s.Id)
            .Select(s => new BrokerOrderReminderDto(s.AccountType, s.Symbol, RiskService.ToDto(s, null))).ToList();
        var reminderGroups = reminders
            .GroupBy(x => (x.Account, x.Symbol, Episode: x.Stop.EpisodeOpenDate?.Date))
            .Select(g => new BrokerOrderReminderGroupDto(g.Key.Account, g.Key.Symbol, g.Key.Episode, g.Select(x => x.Stop).ToList()))
            .ToList();
        return new OpenTradesResponse(new OpenTradesSummaryDto(ordered.Count, ordered.Count(r => r.NeedsAttention), totals, asOf,
            ordered.Any(r => r.PriceBasis == PriceBases.Stale || r.MonitoringState == "MonitoringStale"),
            ordered.Any(r => r.PriceBasis == PriceBases.Unavailable || r.MonitoringState == "MonitoringUnavailable")),
            ordered, threshold, ThresholdNote) { BrokerOrderReminders = reminders, BrokerOrderReminderGroups = reminderGroups };
    }

    internal static SwingMonitoringAssessment AssessMonitoring(
        string symbol,
        StockQuote? quote,
        SwingQuoteObservation? observation,
        bool hasLevels,
        IConfiguration config,
        DateTime utcNow)
    {
        if (!hasLevels)
            return new("NotMonitored", null, null);
        if (!TradingCalendar.IsRegularSessionOpen(utcNow, symbol))
            return new("Closed", "Expected market closure; no open-session risk evaluation is required.", observation?.LastProviderTimestampUtc);
        if (quote is null)
            return new("MonitoringUnavailable", "No listing quote is available for stop/target monitoring.", null);
        if (!TradingCurrency.IsListingQuote(symbol, quote))
            return new("MonitoringUnavailable", "The provider quote is not for the traded listing or currency.", null);

        var providerTime = observation?.LastProviderTimestampUtc
            ?? (quote.SourcePriceTimestamp is > 0
                ? DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp.Value).UtcDateTime
                : (DateTime?)null);
        if (providerTime is null)
            return new("MonitoringUnavailable", "The quote has no provider timestamp.", null);
        if (providerTime > utcNow)
            return new("MonitoringStale", "The provider timestamp is in the future.", providerTime);
        if (TradingCalendar.TorontoDate(providerTime.Value) != TradingCalendar.TorontoDate(utcNow))
            return new("MonitoringStale", "The provider quote is outside the current listed exchange session.", providerTime);

        var age = utcNow - providerTime.Value;
        var maxAge = TimeSpan.FromMinutes(config.GetValue(
            SwingPriceAlertService.MaxQuoteAgeKey,
            SwingPriceAlertService.DefaultMaxQuoteAgeMinutes));
        var feedClass = SwingPriceAlertService.FeedClassOf(symbol);
        var allowance = TimeSpan.FromMinutes(config.GetValue(
            $"{SwingPriceAlertService.FeedDelayAllowanceKey}:{feedClass}", 0));
        var limit = maxAge + allowance;
        if (age > limit)
            return new("MonitoringStale",
                $"Quote is {age.TotalMinutes:0.#} minutes old (limit {limit.TotalMinutes:0.#}); stop/target monitoring is unavailable.",
                providerTime);
        if (age > maxAge)
        {
            var progressionWindow = TimeSpan.FromMinutes(config.GetValue(
                SwingPriceAlertService.ProgressionWindowKey,
                SwingPriceAlertService.DefaultProgressionWindowMinutes));
            if (observation?.LastAdvancedAtUtc is not { } advanced || utcNow - advanced > progressionWindow)
                return new("MonitoringStale",
                    "Delayed provider timestamp is not advancing; stop/target monitoring is unavailable.",
                    providerTime);
        }
        return new("Available", null, providerTime);
    }

    public async Task<IReadOnlyList<JournalRowDto>> GetJournalAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var lots = (await _user.OwnedLots(db).AsNoTracking().ToListAsync(ct)).Select(LotRef.From).ToList();
        var closes = lots.Where(l => l.IsClose && l.IsSwing).ToList();
        var quotes = await QuotesAsync(ct);
        var plans = await Mine(db.RiskPlans.AsNoTracking()).ToListAsync(ct);
        var events = await db.RiskAuditEvents.AsNoTracking()
            .Where(e => _user.IsAdmin || e.UserId == _user.UserId || e.UserId == null)
            .OrderBy(e => e.OccurredAtUtc).ToListAsync(ct);
        var episodeIds = closes.Where(c => c.TradeEpisodeId.HasValue).Select(c => c.TradeEpisodeId!.Value).Distinct().ToList();
        var episodes = episodeIds.Count == 0 ? new Dictionary<Guid, TradeEpisode>()
            : await db.TradeEpisodes.AsNoTracking().Where(e => episodeIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);

        var groups = new List<(Guid? Id, List<LotRef> Rows)>();
        foreach (var g in closes.Where(c => c.TradeEpisodeId.HasValue).GroupBy(c => c.TradeEpisodeId!.Value))
            groups.Add((g.Key, g.ToList()));
        // Without an episode id a CLOSE record is never merged with another: each stays its own trade.
        foreach (var c in closes.Where(c => c.TradeEpisodeId is null)) groups.Add((null, [c]));

        var result = new List<JournalRowDto>();
        foreach (var (id, rows) in groups)
        {
            var first = rows.OrderBy(r => r.OpenDate ?? DateTime.MaxValue).ThenBy(r => r.Id).First();
            var symbol = TradeEpisodeResolver.NormSymbol(first.Symbol);
            var account = TradeEpisodeResolver.NormAccount(first.AccountType);
            var stillOpen = id.HasValue && lots.Any(l => l.IsOpen && l.TradeEpisodeId == id);
            episodes.TryGetValue(id ?? Guid.Empty, out var ep);

            var open = ep?.OpenDate.Date ?? rows.Where(r => r.OpenDate.HasValue).Select(r => (DateTime?)r.OpenDate!.Value.Date).Min();
            var lastClose = rows.Where(r => r.CloseDate.HasValue).Select(r => (DateTime?)r.CloseDate!.Value.Date).Max();
            var qty = rows.Sum(r => r.Shares);
            var cost = rows.Sum(r => r.AverageCostBasis * r.Shares);
            var priced = rows.All(r => r.ClosingPrice.HasValue);
            decimal? pnl = priced ? Math.Round(rows.Sum(r => (r.ClosingPrice!.Value - r.AverageCostBasis) * r.Shares), 2) : null;
            decimal? pct = pnl is null || cost <= 0 ? null : Math.Round(pnl.Value / cost * 100m, 2);
            DateTime? endForDays = stillOpen ? now : lastClose;
            int? days = open is null || endForDays is null ? null
                : Math.Max(0, DateOnly.FromDateTime(endForDays.Value).DayNumber - DateOnly.FromDateTime(open.Value).DayNumber);

            quotes.TryGetValue(symbol, out var q);
            var (currency, _) = TradingCurrency.Resolve(symbol, q?.Currency);
            var plan = id is null ? null : plans.FirstOrDefault(p => p.UserId == first.UserId
                && p.AccountType == account && p.Symbol == symbol && p.TradeEpisodeId == id);
            var history = events.Where(e => id.HasValue && e.TradeEpisodeId == id)
                .Select(e => new JournalHistoryItemDto(e.OccurredAtUtc, e.EventType, HistoryLine(e))).ToList();

            result.Add(new JournalRowDto(
                id.HasValue ? $"ep:{id}" : $"lot:{first.Id}", symbol, account, id,
                id.HasValue ? EpisodeResolutions.Persisted : EpisodeResolutions.Unresolved, open, stillOpen ? null : lastClose, days, qty,
                qty <= 0 ? null : Math.Round(cost / qty, 4),
                priced && qty > 0 ? Math.Round(rows.Sum(r => r.ClosingPrice!.Value * r.Shares) / qty, 4) : null,
                pnl, pct, currency,
                first.DecisionSource, rows.OrderBy(r => r.CloseDate).ThenBy(r => r.Id).Last().DecisionSourceClosed, plan?.TradeRationale,
                string.Join(" | ", rows.Select(r => r.Notes).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()),
                stillOpen ? "Partially closed" : pnl is null ? "Unknown" : pnl > 0 ? "Win" : pnl < 0 ? "Loss" : "Flat",
                stillOpen, history, rows.Select(r => r.Id).ToList()));
        }
        return result.OrderByDescending(r => r.FinalCloseDate ?? DateTime.MaxValue).ThenBy(r => r.Symbol).ToList();
    }

    private static string HistoryLine(RiskAuditEvent e)
    {
        if (string.IsNullOrEmpty(e.ChangesJson)) return e.EventType;
        var changes = System.Text.Json.JsonSerializer.Deserialize<List<AuditChangeDto>>(e.ChangesJson, RiskSupport.Json) ?? [];
        return string.Join("; ", changes.Select(c => $"{c.Field}: {c.Old ?? "—"} → {c.New ?? "—"}"));
    }
}
