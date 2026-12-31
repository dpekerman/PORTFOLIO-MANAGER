using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services.Opportunities;

public interface IOpportunityService
{
    /// <summary>Latest stored snapshot for the user. Never calls market data.</summary>
    Task<OpportunitySnapshotDto> GetLatestAsync(string userId, CancellationToken ct = default);

    /// <summary>Recent persisted scans and the latest failed/in-flight attempt for the user.</summary>
    Task<IReadOnlyList<OpportunityScanHistoryDto>> GetHistoryAsync(string userId, CancellationToken ct = default);

    /// <summary>One row's detail from a specific snapshot (or the latest). Null when the snapshot no longer exists (HTTP 410).</summary>
    Task<OpportunityDetailDto?> GetDetailAsync(string userId, string symbol, int? snapshotId, CancellationToken ct = default);

    /// <summary>All immutable detail records from the latest snapshot for server-side technical evidence consumers.</summary>
    Task<IReadOnlyList<OpportunityDetailDto>> GetLatestDetailsAsync(
        string userId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<OpportunityDetailDto>>([]);

    /// <summary>Builds and stores a new snapshot. Single-flight per user: throws <see cref="OpportunityRefreshInProgressException"/>.</summary>
    Task<OpportunitySnapshotDto> RefreshAsync(string userId, CancellationToken ct = default);
}

/// <summary>
/// PM-029 orchestration (docs/pm-029-trading-opportunities.md). Read-only decision support:
/// <list type="bullet">
/// <item>FINAL ACTION comes only from <see cref="IFinalActionService"/> (the user's evaluation bundle for Watchlist + holdings, and the
/// side-effect-free universe evaluation for TSX 60-only symbols). Decisions are copied verbatim.</item>
/// <item>Scores, Sector Heat, setups and Fit come from the pure calculators, using the exact scans the decisions were made from.</item>
/// <item>The only rows a refresh writes are <c>OpportunitySnapshots</c>, <c>OpportunityRefreshState</c> and Value Screener
/// <c>Origin = Universe</c> snapshots.</item>
/// </list>
/// </summary>
public sealed class OpportunityService(
    AppDbContext db,
    IFinalActionService finalActions,
    IMarketDataProvider marketData,
    ISecurityAnalysisResolver analysisResolver,
    ValueScreenerService valueScreener,
    ValueScreenerPersistenceService valuePersistence,
    ILogger<OpportunityService> logger,
    IConfiguration? configuration = null,
    IRsiDivergenceEvidenceService? divergence = null,
    OpportunityScheduleConfig? schedule = null) : IOpportunityService
{
    public const string IndexCode = "TSX60";
    public const string SourceWatchlist = "Watchlist";
    public const string SourcePortfolio = "Portfolio";
    public const string SourceTsx60 = "TSX60";
    internal const int HistoryBatchSize = 5;
    internal static TimeSpan HistoryBatchDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>Yahoo USD→CAD daily series, used only to put a US sector-ETF proxy into CAD for TSX stocks.</summary>
    private const string UsdCadSymbol = "CAD=X";
    private const string UsProxySuffix = " (US proxy, converted to CAD)";
    private const int SnapshotsKept = 5;

    /// <summary>Activation switch for the Swing structural-stop policy (<see cref="SwingStopSources.PolicyVersion"/>). Off unless explicitly enabled.</summary>
    internal const string SwingStructuralStopSetting = "Opportunities:SwingStructuralStop:Enabled";

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> RefreshGates = new(StringComparer.Ordinal);

    // ── Read ──────────────────────────────────────────────────────────────────

    public async Task<OpportunitySnapshotDto> GetLatestAsync(string userId, CancellationToken ct = default)
    {
        var state = await db.OpportunityRefreshStates.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);
        var snap = await db.OpportunitySnapshots.AsNoTracking()
            .Where(s => s.UserId == userId).OrderByDescending(s => s.ComputedAtUtc).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var inFlight = RefreshGates.TryGetValue(userId, out var gate) && gate.CurrentCount == 0;
        var lastAttempt = state is null ? null : new OpportunityLastAttemptDto(state.LastAttemptAtUtc, state.LastAttemptStatus, state.ErrorSummary);
        if (snap is null)
            return new OpportunitySnapshotDto(null, OpportunityScoringConfig.Version, OpportunityScoringConfig.Disclaimer, null, null, null,
                null, null, lastAttempt, new OpportunityUniverseCountsDto(0, 0, 0, 0), true, 0, false, inFlight, []);

        var payload = Deserialize(snap.SnapshotJson);
        var portfolioSnapshot = await db.PortfolioSnapshots.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var listingNames = await ExistingListingNamesAsync(userId, portfolioSnapshot, ct);
        var session = DateOnly.FromDateTime(snap.DataAsOfSession);
        var nowUtc = DateTime.UtcNow;
        var rows = payload.Records
            .Select(r => ProjectCurrentFreshness(ProjectListingName(r.Row, listingNames), nowUtc))
            .ToList();
        var staleRowCount = rows.Count(row => row.Freshness.IsStale);
        return new OpportunitySnapshotDto(
            snap.Id, snap.ScoringVersion, OpportunityScoringConfig.DisclaimerFor(snap.ScoringVersion), snap.ComputedAtUtc, snap.FinalActionComputedAtUtc, session,
            snap.Status, snap.ErrorSummary, lastAttempt, payload.Counts,
            IsSnapshotStale(session, nowUtc), staleRowCount,
            portfolioSnapshot?.UpdatedAt is { } now && payload.PortfolioUpdatedAtUtc is { } then ? now > then : portfolioSnapshot is not null && payload.PortfolioUpdatedAtUtc is null,
            inFlight,
            await WithDivergenceAsync(userId, rows, ct));
    }

    /// <summary>Attaches the shared RSI divergence evidence to each row. Read-only; a failure leaves the rows unchanged.</summary>
    private async Task<List<OpportunityRowDto>> WithDivergenceAsync(string userId, List<OpportunityRowDto> rows, CancellationToken ct)
    {
        if (divergence is null || !divergence.Enabled || rows.Count == 0) return rows;
        try
        {
            var evidence = (await divergence.GetAsync(userId, rows.Select(r => r.Symbol).ToList(), ct)).Items
                .ToDictionary(i => i.Symbol, StringComparer.OrdinalIgnoreCase);
            return rows.Select(r => evidence.TryGetValue(r.Symbol, out var e) ? r with { RsiDivergence = e } : r).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "[Opportunities] RSI divergence evidence unavailable; rows are shown without it.");
            return rows;
        }
    }

    public async Task<IReadOnlyList<OpportunityScanHistoryDto>> GetHistoryAsync(string userId, CancellationToken ct = default)
    {
        List<OpportunityScanHistoryDto> history;
        if (db.Database.IsSqlServer())
        {
            // Return only the counts; full snapshots can be several MB each.
            var summaries = await db.Database.SqlQuery<ScanSummary>($"""
                SELECT TOP ({SnapshotsKept}) [Id], [ComputedAtUtc], [DataAsOfSession], [Status], [ErrorSummary],
                    JSON_QUERY([SnapshotJson], '$.counts') AS [CountsJson]
                FROM [OpportunitySnapshots]
                WHERE [UserId] = {userId}
                ORDER BY [ComputedAtUtc] DESC, [Id] DESC
                """).ToListAsync(ct);
            history = summaries.Select(s => ToHistoryRow(s.Id, s.ComputedAtUtc, s.DataAsOfSession,
                s.Status, s.CountsJson is null
                    ? throw new JsonException($"Opportunity snapshot {s.Id} is missing counts.")
                    : JsonSerializer.Deserialize<OpportunityUniverseCountsDto>(s.CountsJson, Json)
                        ?? throw new JsonException($"Opportunity snapshot {s.Id} has invalid counts."),
                s.ErrorSummary)).ToList();
        }
        else
        {
            var snapshots = await db.OpportunitySnapshots.AsNoTracking()
                .Where(s => s.UserId == userId)
                .OrderByDescending(s => s.ComputedAtUtc).ThenByDescending(s => s.Id)
                .Take(SnapshotsKept)
                .ToListAsync(ct);
            history = snapshots.Select(s => ToHistoryRow(s.Id, s.ComputedAtUtc, s.DataAsOfSession,
                s.Status, Deserialize(s.SnapshotJson).Counts, s.ErrorSummary)).ToList();
        }

        var attempt = await db.OpportunityRefreshStates.AsNoTracking()
            .SingleOrDefaultAsync(s => s.UserId == userId, ct);
        if (attempt?.LastAttemptAtUtc is { } attemptedAt &&
            attempt.LastAttemptStatus is "Failed" or "Running")
        {
            history.Add(new OpportunityScanHistoryDto(
                null,
                attemptedAt,
                TradingCalendar.LastCompletedSession(attemptedAt, MarketExchange.Tsx),
                attempt.LastAttemptStatus,
                new OpportunityUniverseCountsDto(0, 0, 0, 0),
                attempt.ErrorSummary));
        }

        return history.OrderByDescending(s => s.AtUtc).Take(SnapshotsKept + 1).ToList();
    }

    private static OpportunityScanHistoryDto ToHistoryRow(int id, DateTime computedAtUtc,
        DateTime dataAsOfSession, string status, OpportunityUniverseCountsDto counts, string? errorSummary) =>
        new(id, computedAtUtc, DateOnly.FromDateTime(dataAsOfSession), status, counts, errorSummary);

    private sealed class ScanSummary
    {
        public int Id { get; set; }
        public DateTime ComputedAtUtc { get; set; }
        public DateTime DataAsOfSession { get; set; }
        public string Status { get; set; } = null!;
        public string? ErrorSummary { get; set; }
        public string? CountsJson { get; set; }
    }

    public async Task<OpportunityDetailDto?> GetDetailAsync(string userId, string symbol, int? snapshotId, CancellationToken ct = default)
    {
        var query = db.OpportunitySnapshots.AsNoTracking().Where(s => s.UserId == userId);
        var snap = snapshotId is { } id
            ? await query.SingleOrDefaultAsync(s => s.Id == id, ct)
            : await query.OrderByDescending(s => s.ComputedAtUtc).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        if (snap is null) return null;
        var record = Deserialize(snap.SnapshotJson).Records
            .FirstOrDefault(r => string.Equals(r.Row.Symbol, symbol.Trim(), StringComparison.OrdinalIgnoreCase));
        if (record is null) return null;
        var portfolioSnapshot = await db.PortfolioSnapshots.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var listingNames = await ExistingListingNamesAsync(userId, portfolioSnapshot, ct);
        var projected = (await WithDivergenceAsync(userId,
            [ProjectCurrentFreshness(ProjectListingName(record.Row, listingNames), DateTime.UtcNow)], ct))[0];
        return record with { SnapshotId = snap.Id, Row = projected };
    }

    public async Task<IReadOnlyList<OpportunityDetailDto>> GetLatestDetailsAsync(
        string userId, CancellationToken ct = default)
    {
        var snap = await db.OpportunitySnapshots.AsNoTracking().Where(s => s.UserId == userId)
            .OrderByDescending(s => s.ComputedAtUtc).ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(ct);
        if (snap is null) return [];

        var payload = Deserialize(snap.SnapshotJson);
        var portfolioSnapshot = await db.PortfolioSnapshots.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var listingNames = await ExistingListingNamesAsync(userId, portfolioSnapshot, ct);
        var rows = payload.Records
            .Select(r => ProjectCurrentFreshness(ProjectListingName(r.Row, listingNames), DateTime.UtcNow))
            .ToList();
        var projectedRows = await WithDivergenceAsync(userId, rows, ct);
        var bySymbol = projectedRows.ToDictionary(r => r.Symbol, StringComparer.OrdinalIgnoreCase);
        return payload.Records
            .Select(r => r with { SnapshotId = snap.Id, Row = bySymbol[r.Row.Symbol] })
            .ToArray();
    }

    // ── Refresh ───────────────────────────────────────────────────────────────

    public async Task<OpportunitySnapshotDto> RefreshAsync(string userId, CancellationToken ct = default)
    {
        var gate = RefreshGates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct)) throw new OpportunityRefreshInProgressException();
        try
        {
            var startedAt = DateTime.UtcNow;
            await SetStateAsync(userId, startedAt, "Running", null, null, ct);
            try
            {
                var (payload, evaluation, warnings) = await BuildAsync(userId, ct);
                var status = warnings.Count == 0 ? "Succeeded" : "Partial";
                var errorSummary = warnings.Count == 0 ? null : Truncate(string.Join("; ", warnings), 1900);
                var required = OpportunityRefreshSchedulerService.RequiredSessions(startedAt);
                var snapshot = new OpportunitySnapshot
                {
                    UserId = userId,
                    ScoringVersion = OpportunityScoringConfig.Version,
                    EvaluationId = evaluation.EvaluationId.ToString(),
                    ComputedAtUtc = DateTime.UtcNow,
                    FinalActionComputedAtUtc = evaluation.Snapshot.ComputedAtUtc,
                    DataAsOfSession = (required.Nyse >= required.Tsx ? required.Nyse : required.Tsx).ToDateTime(TimeOnly.MinValue),
                    Status = status,
                    ErrorSummary = errorSummary,
                    SnapshotJson = JsonSerializer.Serialize(payload, Json),
                };
                db.OpportunitySnapshots.Add(snapshot);
                await db.SaveChangesAsync(ct);

                var old = await db.OpportunitySnapshots.Where(s => s.UserId == userId)
                    .OrderByDescending(s => s.ComputedAtUtc).ThenByDescending(s => s.Id).Skip(SnapshotsKept).ToListAsync(ct);
                if (old.Count > 0)
                {
                    db.OpportunitySnapshots.RemoveRange(old);
                    await db.SaveChangesAsync(ct);
                }
                await SetStateAsync(userId, startedAt, status, errorSummary, snapshot.Id, ct);
                schedule?.RecordCompletedSessions(required.Nyse, required.Tsx);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A failed refresh is recorded separately and never replaces or relabels the last successful snapshot.
                logger.LogError(ex, "[Opportunities] Refresh failed for user {UserId}", userId);
                await SetStateAsync(userId, startedAt, "Failed", Truncate(ex.Message, 1900), null, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                await SetStateAsync(userId, startedAt, "Failed", "Refresh was cancelled.", null, CancellationToken.None);
                throw;
            }
        }
        finally { gate.Release(); }
        return await GetLatestAsync(userId, ct);
    }

    private async Task SetStateAsync(string userId, DateTime attemptAt, string status, string? error, int? snapshotId, CancellationToken ct)
    {
        var state = await db.OpportunityRefreshStates.SingleOrDefaultAsync(s => s.UserId == userId, ct);
        if (state is null)
        {
            state = new OpportunityRefreshState { UserId = userId };
            db.OpportunityRefreshStates.Add(state);
        }
        state.LastAttemptAtUtc = attemptAt;
        state.LastAttemptStatus = status;
        state.ErrorSummary = error;
        if (snapshotId is not null) state.LastSuccessfulSnapshotId = snapshotId;
        await db.SaveChangesAsync(ct);
    }

    private sealed record UniverseMember(string Symbol, bool Watchlist, bool Portfolio, bool Tsx60, string? WatchlistRole, string? IndexName);

    private async Task<(OpportunitySnapshotPayload Payload, FinalActionEvaluation Evaluation, List<string> Warnings)> BuildAsync(
        string userId, CancellationToken ct)
    {
        var warnings = new List<string>();
        var nowUtc = DateTime.UtcNow;

        // 1. Authoritative Final Action evaluation for the user's Watchlist + holdings (the same evaluation the Final Action page uses).
        var evaluation = await finalActions.EvaluatePreviewAsync(userId, ct);
        var basis = evaluation.Portfolio;

        // 2. Universe: Watchlist (same visibility rule as Final Action) + open holdings + current TSX 60 constituents.
        var watchlist = await db.WatchlistItems.AsNoTracking().Where(w => w.UserId == userId || w.UserId == null).ToListAsync(ct);
        var constituents = await db.IndexConstituents.AsNoTracking()
            .Where(c => c.IndexCode == IndexCode && c.EffectiveTo == null).ToListAsync(ct);
        var members = new Dictionary<string, UniverseMember>(StringComparer.OrdinalIgnoreCase);
        UniverseMember Get(string s) => members.TryGetValue(s, out var m) ? m : new UniverseMember(s, false, false, false, null, null);
        foreach (var w in watchlist)
        {
            var key = w.Symbol.Trim().ToUpperInvariant();
            members[key] = Get(key) with { Watchlist = true, WatchlistRole = string.IsNullOrWhiteSpace(w.Role) ? "Strategic" : w.Role.Trim() };
        }
        foreach (var h in basis.OpenHoldings)
        {
            var key = h.Item.Symbol.Trim().ToUpperInvariant();
            members[key] = Get(key) with { Portfolio = true };
        }
        foreach (var c in constituents)
        {
            var key = c.Symbol.Trim().ToUpperInvariant();
            if (key.Length == 0) continue;
            members[key] = Get(key) with { Tsx60 = true, IndexName = string.IsNullOrWhiteSpace(c.CompanyName) ? null : c.CompanyName.Trim() };
        }
        var universeOnly = members.Values.Where(m => !m.Watchlist && !m.Portfolio).Select(m => m.Symbol).OrderBy(s => s, StringComparer.Ordinal).ToList();

        // 3. Fundamentals for universe-only symbols: re-screen only those with no Universe result within the freshness window (U3/U5).
        if (universeOnly.Count > 0)
            await RefreshUniverseFundamentalsAsync(universeOnly, nowUtc, warnings, ct);

        // 4. Side-effect-free decisions for universe-only symbols (identical watchlist path, role Strategic).
        var universe = universeOnly.Count > 0
            ? await finalActions.EvaluateUniverseAsync(userId, universeOnly, ct)
            : new UniverseFinalActions([], new Dictionary<string, RsiScanResult>(), new HashSet<string>(), nowUtc);

        var scans = new Dictionary<string, RsiScanResult>(evaluation.Scans, StringComparer.OrdinalIgnoreCase);
        foreach (var (s, scan) in universe.Scans) scans.TryAdd(s, scan);

        var valueByTicker = await FinalActionService.LoadValueScreenerAsync(db, ct);
        var valueOrigins = await ValueOriginTimesAsync(ct);
        var mappings = await db.SectorBenchmarkMappings.AsNoTracking().Where(m => m.IsActive).ToListAsync(ct);
        var watchQuotes = await WatchlistQuotesAsync(userId, ct);
        var savedPlans = await SavedPlansAsync(userId, basis, ct);

        // 5. Identity: a symbol with no scan may be one whose analysis security needs the user's mapping (read-only check).
        var unresolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in members.Keys.Where(s => !scans.ContainsKey(s)))
        {
            try
            {
                var r = await analysisResolver.ResolveReadOnlyAsync(s, userId, ct);
                if (r.ResolutionStatus == UnderlyingResolutionStatus.NeedsUserInput) unresolved.Add(s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "[Opportunities] Identity check failed for {Symbol}", s);
            }
        }

        // 6. Classification, benchmark and calendar per row; then daily histories (throttled) for Sector Heat.
        var plans = new Dictionary<string, RowPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in members.Values)
        {
            scans.TryGetValue(m.Symbol, out var scan);
            valueByTicker.TryGetValue(m.Symbol, out var value);
            watchQuotes.TryGetValue(m.Symbol, out var wq);
            var listingQuote = wq is not null && string.Equals(wq.Symbol, m.Symbol, StringComparison.OrdinalIgnoreCase) ? wq : null;
            if (wq is not null && listingQuote is null)
                logger.LogWarning("Ignoring listing name/type metadata for {Symbol}: cached quote identifies {QuoteSymbol}.", m.Symbol, wq.Symbol);
            var lots = basis.OpenHoldings.Where(h => string.Equals(h.Item.Symbol, m.Symbol, StringComparison.OrdinalIgnoreCase)).Select(h => h.Item).ToList();
            var providerSector = FirstUsable(scan?.Sector, wq?.Sector, value?.Sector);
            var classification = SectorClassificationResolver.Resolve(lots, providerSector, FirstUsable(wq?.Industry));
            var analysisTicker = scan is null || string.IsNullOrEmpty(scan.AnalysisTicker) ? m.Symbol : scan.AnalysisTicker;
            var exchange = TradingCalendar.ExchangeFor(analysisTicker, scan?.AnalysisMarket);
            var mapping = SectorClassificationResolver.FindBenchmark(mappings, classification.Sector, exchange);
            var usProxy = false;
            if (mapping is null && exchange == MarketExchange.Tsx && classification.IsClassified)
            {
                // TSX has no sector ETF for Consumer Discretionary, Communication Services or Health Care: use the US sector ETF in CAD.
                mapping = SectorClassificationResolver.FindBenchmark(mappings, classification.Sector, MarketExchange.Nyse);
                usProxy = mapping is not null;
            }
            plans[m.Symbol] = new RowPlan(m, scan, value, lots, classification, analysisTicker, exchange, mapping,
                TradingCalendar.LastCompletedSession(nowUtc, exchange),
                ResolveInstrumentType(scan, listingQuote?.InstrumentType),
                listingQuote?.CompanyName, usProxy, providerSector,
                listingQuote?.HistoricalRange
                ?? basis.OpenHoldings.FirstOrDefault(holding =>
                    string.Equals(holding.Item.Symbol, m.Symbol, StringComparison.OrdinalIgnoreCase))
                    ?.Quote?.HistoricalRange);
        }
        var historySymbols = plans.Values.Where(p => p.Scan is not null)
            .SelectMany(p => p.Mapping is null ? new[] { p.AnalysisTicker } : new[] { p.AnalysisTicker, p.Mapping.BenchmarkSymbol })
            .Concat(plans.Values.Any(p => p.Scan is not null && p.BenchmarkIsUsProxy) ? [UsdCadSymbol] : [])
            .Select(s => s.Trim().ToUpperInvariant()).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var histories = await LoadHistoriesAsync(historySymbols, ct);
        var failedBenchmarks = plans.Values.Where(p => p.Mapping is not null)
            .Select(p => p.Mapping!.BenchmarkSymbol.Trim().ToUpperInvariant())
            .Concat(plans.Values.Any(p => p.Scan is not null && p.BenchmarkIsUsProxy) ? [UsdCadSymbol] : []).Distinct()
            .Where(b => histories.GetValueOrDefault(b) is not { Count: > 0 }).ToList();
        if (failedBenchmarks.Count > 0) warnings.Add($"Benchmark history unavailable: {string.Join(", ", failedBenchmarks)}");

        // 7. Calculators and decisions per row.
        var faRows = evaluation.Snapshot.Watchlist.Concat(evaluation.Snapshot.Portfolio).Concat(universe.Rows).ToList();
        var records = new List<OpportunityDetailDto>(plans.Count);
        var structuralStop = configuration?.GetValue<bool>(SwingStructuralStopSetting) == true;
        foreach (var p in plans.Values.OrderBy(p => p.Member.Symbol, StringComparer.Ordinal))
        {
            var benchInfo = p.Mapping is null ? null
                : new SectorBenchmarkInfo(p.Mapping.BenchmarkSymbol.Trim().ToUpperInvariant(),
                    p.BenchmarkIsUsProxy ? p.Mapping.BenchmarkName + UsProxySuffix : p.Mapping.BenchmarkName,
                    p.BenchmarkIsUsProxy ? "CAD" : p.Mapping.Currency);
            var analysisBars = histories.GetValueOrDefault(p.AnalysisTicker.Trim().ToUpperInvariant());
            var benchBars = benchInfo is null ? null
                : p.BenchmarkIsUsProxy
                    ? SectorRelativeCalculator.ConvertUsBenchmarkToCad(
                        histories.GetValueOrDefault(benchInfo.Symbol), histories.GetValueOrDefault(UsdCadSymbol), analysisBars)
                    : histories.GetValueOrDefault(benchInfo.Symbol);
            SectorRelativeResult? sector = p.Scan is null ? null : SectorRelativeCalculator.Compute(
                analysisBars, benchBars,
                p.ExpectedSession, p.Exchange, p.Scan.AnalysisCurrency, benchInfo, p.Classification.IsClassified);
            var setup = TradeSetupResolver.Resolve(p.Scan, p.ExpectedSession);
            // Risk, scoring and every other field keep the original setup; the structural stop only enriches the setup card and Setup Quality.
            var risk = TradeSetupResolver.AssessRisk(p.Scan, setup, p.ExpectedSession);
            var input = new OpportunityScoringInput(p.Scan, p.ExpectedSession, sector, setup, p.Value, DateTime.UtcNow,
                IdentityResolved: !unresolved.Contains(p.Member.Symbol), InstrumentType: p.InstrumentType);
            var swing = OpportunityScoringEngine.ScoreSwing(input);
            var strategic = OpportunityScoringEngine.ScoreStrategic(input);

            var exposure = FinalActionService.ExposureFor(p.Member.Symbol, p.Member.WatchlistRole ?? "Strategic", p.Classification.Sector ?? p.Scan?.Sector, basis);
            var fit = PortfolioFitCalculator.Evaluate(new FitInput(exposure.Owned, exposure.AllocationReliable, exposure.PositionSizePct,
                exposure.PositionLimitPct, exposure.RolePolicyAmbiguous, exposure.SectorKnown, exposure.SectorPct, exposure.SectorTargetPct));

            var decisions = faRows.Where(r => string.Equals(r.Symbol, p.Member.Symbol, StringComparison.OrdinalIgnoreCase)).ToList();
            var structuralHistory = histories.GetValueOrDefault(p.AnalysisTicker.Trim().ToUpperInvariant());
            var evaluatedAtUtc = DateTime.UtcNow;
            // Confirmed structure is computed once and shared by the Swing setup, Swing and Strategic Setup Quality.
            var structure = SetupQualityCalculator.ConfirmStructure(p.Scan, structuralHistory, p.ExpectedSession, evaluatedAtUtc);
            var displaySetup = structuralStop
                ? TradeSetupResolver.Resolve(p.Scan, p.ExpectedSession,
                    new StructuralStopEvidence(structure.Support, structure.SupportSession, p.Scan?.AnalysisCurrency))
                : setup;
            var row = BuildRow(p, swing, strategic, sector, displaySetup, risk, fit, decisions, unresolved.Contains(p.Member.Symbol), valueOrigins);
            // The Good/Caution/Poor policy was approved by the owner on 2026-11-15; it remains advisory and never changes scores, FINAL ACTION or stops.
            // Swing grades the staged-signal setup (or, with the structural-stop policy on, the confirmed swing low when no staged stop exists);
            // Strategic grades the confirmed-structure setup (no signal stop required).
            row = row with
            {
                SetupQuality = SetupQualityCalculator.Evaluate(p.Scan, structuralHistory, p.ExpectedSession, evaluatedAtUtc,
                    classificationApproved: true, structuralStopPolicy: structuralStop, structure: structure),
                StrategicSetupQuality = SetupQualityCalculator.EvaluateStrategic(p.Scan, structuralHistory, p.ExpectedSession, evaluatedAtUtc, structure),
                CandidateActions = new OpportunityCandidateActionsDto(
                    BuildCandidate(p, "Swing", valueByTicker, basis, nowUtc),
                    BuildCandidate(p, "Strategic", valueByTicker, basis, nowUtc)),
            };
            var evidence = BuildEvidence(p, valueOrigins, basis, evaluation, decisions);
            records.Add(new OpportunityDetailDto(0, row, swing, strategic, sector, displaySetup, decisions,
                savedPlans.GetValueOrDefault(p.Member.Symbol) ?? [], evidence));
        }

        var counts = new OpportunityUniverseCountsDto(
            members.Values.Count(m => m.Watchlist), members.Values.Count(m => m.Portfolio), members.Values.Count(m => m.Tsx60), members.Count);
        return (new OpportunitySnapshotPayload(counts, basis.PortfolioUpdatedAt, records), evaluation, warnings);
    }

    /// <summary>
    /// #25: Candidate Action + role-specific Portfolio Fit for one evaluation role. Uses the scan and portfolio basis this refresh already
    /// holds (no extra market-data calls); independent of the Watchlist role and of the roles of any existing holding.
    /// </summary>
    private static OpportunityCandidateDto BuildCandidate(
        RowPlan p, string role, IReadOnlyDictionary<string, ValueScreenerResult> valueByTicker, FinalActionPortfolioBasis basis, DateTime nowUtc)
    {
        // The sector Portfolio Fit uses is also the sector the ADD gate uses, so the two can never disagree about a sector limit.
        // For a security that is not held it is first matched to the portfolio's own sector targets (ETFs/funds stay exempt).
        var owned = basis.OpenHoldings.Any(h => string.Equals(h.Item.Symbol, p.Member.Symbol, StringComparison.OrdinalIgnoreCase));
        var sector = p.Classification.Sector ?? p.ProviderSector ?? p.Scan?.Sector;
        var fitSector = owned ? sector : FinalActionService.ResolveNewPositionSector(sector, null, basis.SectorTargets).Sector;
        var decision = FinalActionService.EvaluateCandidate(p.Member.Symbol, role, p.Scan, valueByTicker, basis, nowUtc, sector);
        var exposure = FinalActionService.CandidateExposureFor(p.Member.Symbol, role, fitSector, basis);
        var fit = PortfolioFitCalculator.Evaluate(new FitInput(exposure.Owned, exposure.AllocationReliable, exposure.PositionSizePct,
            exposure.PositionLimitPct, exposure.RolePolicyAmbiguous, exposure.SectorKnown, exposure.SectorPct, exposure.SectorTargetPct));
        var fitDto = new OpportunityFitDto(fit.Status.ToString(), fit.ReasonCodes, fit.WeightPct, fit.PositionLimitPct, fit.PositionHeadroomPct,
            fit.SectorWeightPct, fit.SectorTargetPct, fit.SectorHeadroomPct);
        // Missing or unreliable allocation evidence, or a Portfolio Fit that forbids adding, must never read as an actionable entry.
        var actionable = decision.IsActionable && fit.Status is not (FitStatus.Unavailable or FitStatus.NoAdd);
        return new OpportunityCandidateDto(role, decision.FinalAction, decision.FinalActionId, decision.Category, decision.FinalActionClass,
            actionable, decision.EvaluationState, decision.EvidenceHealth, decision.Reason, decision.ReasonCodes ?? [], fitDto);
    }

    private sealed record RowPlan(
        UniverseMember Member,
        RsiScanResult? Scan,
        ValueScreenerResult? Value,
        IReadOnlyList<PortfolioItemDto> Lots,
        SectorClassification Classification,
        string AnalysisTicker,
        MarketExchange Exchange,
        SectorBenchmarkMapping? Mapping,
        DateOnly ExpectedSession,
        string? InstrumentType,
        string? ListingCompanyName,
        bool BenchmarkIsUsProxy = false,
        string? ProviderSector = null,
        HistoricalPriceEvidence? HistoricalRange = null);

    // ── Row mapping ───────────────────────────────────────────────────────────

    private static OpportunityRowDto BuildRow(
        RowPlan p, ScoreResult swing, ScoreResult strategic, SectorRelativeResult? sector, TradeSetupResult setup, RiskAssessment risk,
        FitResult fit, IReadOnlyList<FinalActionResultDto> decisions, bool unresolved, IReadOnlyDictionary<string, (string Origin, DateTime RunAt)> valueOrigins)
    {
        var m = p.Member;
        var scan = p.Scan;
        var sources = new List<string>();
        if (m.Watchlist) sources.Add(SourceWatchlist);
        if (m.Portfolio) sources.Add(SourcePortfolio);
        if (m.Tsx60) sources.Add(SourceTsx60);
        var accounts = p.Lots.Select(l => l.AccountType ?? "").Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a).ToList();
        var roles = p.Lots.Select(l => string.IsNullOrWhiteSpace(l.HoldingRole) ? "Strategic" : l.HoldingRole!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r).ToList();
        var companyName = ListingName(m.Symbol, p.Lots.OrderBy(l => l.Id).Select(l => l.CompanyName)
            .Concat([p.ListingCompanyName, m.IndexName, scan?.UsesUnderlyingSecurity == true ? null : scan?.CompanyName, p.Value?.Description])) ?? m.Symbol;
        var stale = scan is not null && scan.TradingDate != p.ExpectedSession;
        var rowStatus = unresolved ? "IdentityUnresolved" : scan is null ? "NoScan" : stale ? "StaleScan" : "Ok";
        var d20 = sector?.D20;
        var d60 = sector?.D60;
        string? valueOrigin = p.Value is not null && valueOrigins.TryGetValue(p.Member.Symbol, out var vo) ? vo.Origin : null;

        return new OpportunityRowDto(
            m.Symbol, companyName, scan?.AnalysisTicker is { Length: > 0 } at ? at : null, scan?.UsesUnderlyingSecurity == true,
            TradingCalendar.ExchangeFor(m.Symbol).ToString(), FirstUsable(scan?.AnalysisCurrency),
            sources, p.Lots.Count > 0, accounts, roles, m.WatchlistRole,
            p.Classification.Sector, p.Classification.Industry, p.Classification.Source,
            Summary(swing), Summary(strategic),
            new OpportunitySectorHeatDto(d20?.IsAvailable == true ? d20.DisplayDiffPp : null, d60?.IsAvailable == true ? d60.DisplayDiffPp : null,
                d20?.StockReturnPct, d20?.BenchmarkReturnPct,
                (sector?.Status ?? SectorHeatStatus.Stale).ToString(), (d20?.Direction ?? SectorHeatDirection.None).ToString(), d20?.Intensity ?? 0,
                sector?.BenchmarkSymbol),
            new OpportunitySetupDto(setup.Kind.ToString(), setup.Entry, setup.Stop, setup.Target, setup.TargetSource, setup.RewardRisk,
                setup.RiskPct, setup.RewardPct, setup.StopDistanceAtr, setup.Currency, setup.ReasonCodes,
                setup.StopSource, setup.StructuralLevel, setup.PolicyVersion),
            new OpportunityRiskDto(risk.Category.ToString(), risk.RiskToStopPct, risk.AtrPct, risk.HardStructuralNegative, risk.Basis),
            new OpportunityFitDto(fit.Status.ToString(), fit.ReasonCodes, fit.WeightPct, fit.PositionLimitPct, fit.PositionHeadroomPct,
                fit.SectorWeightPct, fit.SectorTargetPct, fit.SectorHeadroomPct),
            SummarizeDecisions(decisions, p.Lots.Count > 0),
            scan is null
                ? new OpportunityIndicatorsDto(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
                    d20?.IsAvailable == true ? d20.DisplayDiffPp : null, d60?.IsAvailable == true ? d60.DisplayDiffPp : null,
                    HistoricalRange: p.HistoricalRange)
                : new OpportunityIndicatorsDto(
                    Pos(scan.CurrentPrice), scan.ChangePercent, scan.Rsi, scan.RsiSignalAvailable ? scan.RsiSignal : null, scan.MacdHistogram,
                    Pos(scan.Ema20Price), Pos(scan.Sma50Price), scan.Has200Dma ? Pos(scan.Sma200) : null, Pos(scan.DailyAtr), Pos(scan.VolumeRatio),
                    Pos(scan.Week52High), Pos(scan.Week52Low), Pos(scan.DynamicStopLoss),
                    NullIfBlank(scan.TrendShift), NullIfBlank(scan.MaStructure), NullIfBlank(scan.FibZone), NullIfBlank(scan.ChannelState),
                    d20?.IsAvailable == true ? d20.DisplayDiffPp : null, d60?.IsAvailable == true ? d60.DisplayDiffPp : null,
                    HistoricalRange: p.HistoricalRange),
            new OpportunityFreshnessDto(scan?.TradingDate, p.ExpectedSession, scan?.ScannedAt, scan is null || stale,
                p.Value?.AnalyzedAt, valueOrigin),
            rowStatus, p.InstrumentType, FibonacciSwing: !stale && scan?.FibonacciSwing is { } fib
                && fib.Matches(m.Symbol) ? fib : null,
            ListingExchange: TradingCalendar.ExchangeFor(m.Symbol).ToString(),
            ListingCurrency: TradingCurrency.Resolve(m.Symbol, null).Code);
    }

    private static OpportunityScoreSummaryDto Summary(ScoreResult s) =>
        new(s.Score, s.CompletenessPct, s.Status.ToString(), s.Band.ToString(), s.ReasonCodes);

    /// <summary>
    /// Owned symbols are summarised from their account/lot decisions (the Portfolio rows); a Watchlist "ADD" view of an owned symbol is
    /// listed in the drawer but never overrides a lot decision. Non-owned symbols use their single Watchlist or Universe decision.
    /// Differing labels ⇒ Multiple (neutral); the heatmap never picks a winner.
    /// </summary>
    internal static OpportunityFinalActionDto SummarizeDecisions(IReadOnlyList<FinalActionResultDto> decisions, bool owned)
    {
        var primary = owned
            ? decisions.Where(d => d.Source == SignalSources.Portfolio).ToList()
            : decisions.Where(d => d.Source != SignalSources.Portfolio).ToList();
        if (primary.Count == 0) primary = decisions.ToList();
        if (primary.Count == 0) return new OpportunityFinalActionDto("None", null, null, null, null, false, null, null, null, 0, []);
        var labels = primary.Select(d => d.FinalAction).Distinct(StringComparer.Ordinal).OrderBy(l => l, StringComparer.Ordinal).ToList();
        if (labels.Count > 1)
            return new OpportunityFinalActionDto("Multiple", null, null, null, null, false, null, null, null, primary.Count, labels);
        var d = primary[0];
        return new OpportunityFinalActionDto("Single", d.FinalAction, d.FinalActionId, d.Category, d.FinalActionClass,
            primary.All(x => x.IsActionable), d.EvaluationState, d.EvidenceHealth, d.Reason, primary.Count, labels);
    }

    private static OpportunityEvidenceDto BuildEvidence(
        RowPlan p, IReadOnlyDictionary<string, (string Origin, DateTime RunAt)> valueOrigins,
        FinalActionPortfolioBasis basis, FinalActionEvaluation evaluation, IReadOnlyList<FinalActionResultDto> decisions)
    {
        var warnings = new List<string>();
        if (p.Scan is null) warnings.Add("No technical scan was available for this symbol.");
        else if (p.Scan.TradingDate != p.ExpectedSession)
            warnings.Add($"Technical data is from {p.Scan.TradingDate:yyyy-MM-dd}; the last completed session is {p.ExpectedSession:yyyy-MM-dd}.");
        if (p.Scan?.UsesUnderlyingSecurity == true)
            warnings.Add($"Analysis uses the underlying security {p.Scan.AnalysisTicker}; prices are in {p.Scan.AnalysisCurrency}.");
        if (p.Value?.MarketCapFallbackUsed == true) warnings.Add("Market capitalisation was estimated; market-cap based factors are excluded.");
        if (!basis.Valuation.Reliable) warnings.Add($"Allocation percentages are not verifiable: {basis.Valuation.Detail}.");
        string? valueOrigin = p.Value is not null && valueOrigins.TryGetValue(p.Member.Symbol, out var vo) ? vo.Origin : null;
        return new OpportunityEvidenceDto(
            OpportunityScoringConfig.Version, OpportunityScoringConfig.Disclaimer, OpportunityScoringConfig.SectorMethodology,
            "Yahoo Finance daily chart (split-adjusted close)",
            p.Mapping?.BenchmarkSymbol.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(p.Mapping?.BenchmarkName) ? null : p.Mapping.BenchmarkName + (p.BenchmarkIsUsProxy ? UsProxySuffix : ""),
            p.Classification.Source,
            p.Scan?.ScannedAt, p.Scan?.TradingDate, p.ExpectedSession,
            valueOrigin, p.Value?.AnalyzedAt,
            p.Value?.EarningsYieldBasis, p.Value?.FcfYieldBasis, p.Value?.CapitalEfficiencyBasis,
            decisions.Select(d => d.AllocationStatus).FirstOrDefault(a => a is not null) ?? basis.Valuation.Status,
            basis.PortfolioUpdatedAt, evaluation.EvaluationId.ToString(), evaluation.Snapshot.ComputedAtUtc, warnings,
            p.Mapping is null ? null : p.BenchmarkIsUsProxy ? "Sector mapping (US proxy)" : "Sector mapping",
            p.BenchmarkIsUsProxy ? "CAD" : p.Mapping?.Currency, p.Mapping?.Source,
            p.BenchmarkIsUsProxy ? "No TSX benchmark exists for this sector; the US sector ETF is converted to CAD with the USD/CAD daily rate." : p.Mapping?.Notes,
            p.Mapping?.SourceAsOfDate);
    }

    // ── Data loading ──────────────────────────────────────────────────────────

    private async Task RefreshUniverseFundamentalsAsync(IReadOnlyList<string> universeOnly, DateTime nowUtc, List<string> warnings, CancellationToken ct)
    {
        var latest = await db.ValueScreenerSnapshots.AsNoTracking()
            .Where(s => s.Origin == nameof(ValueOrigin.Universe)).OrderByDescending(s => s.RunAt).FirstOrDefaultAsync(ct);
        var previous = DeserializeValues(latest?.ResultsJson);
        var byKey = previous.GroupBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var due = universeOnly.Where(s => !byKey.TryGetValue(s, out var r) || nowUtc - AsUtc(r.AnalyzedAt) > OpportunityScoringConfig.FundamentalsMaxAge).ToList();
        if (due.Count == 0) return;
        try
        {
            var fresh = await valueScreener.RunUniverseAsync(due, ct);
            foreach (var r in fresh) byKey[r.Symbol] = r;
            // Keep only current universe-only members: a symbol later watched or bought is screened under its own origin.
            var merged = universeOnly.Where(byKey.ContainsKey).Select(s => byKey[s]).ToList();
            await valuePersistence.SaveAsync(nameof(ValueOrigin.Universe), merged, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "[Opportunities] Universe fundamentals refresh failed");
            warnings.Add("Universe fundamentals refresh failed; earlier results (if any) were used.");
        }
    }

    private async Task<Dictionary<string, (string Origin, DateTime RunAt)>> ValueOriginTimesAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, (string, DateTime)>(StringComparer.OrdinalIgnoreCase);
        foreach (var origin in new[] { "Universe", "Watchlist", "Portfolio" })
        {
            var snap = await db.ValueScreenerSnapshots.AsNoTracking()
                .Where(s => s.Origin == origin).OrderByDescending(s => s.RunAt).FirstOrDefaultAsync(ct);
            foreach (var r in DeserializeValues(snap?.ResultsJson)) map[r.Symbol] = (origin, snap!.RunAt);
        }
        return map;
    }

    private async Task<Dictionary<string, StockQuote>> WatchlistQuotesAsync(string userId, CancellationToken ct)
    {
        var map = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
        var snap = await db.WatchlistSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);
        if (string.IsNullOrWhiteSpace(snap?.SnapshotJson)) return map;
        try
        {
            foreach (var w in JsonSerializer.Deserialize<List<WatchlistSummaryDto>>(snap.SnapshotJson, Json) ?? [])
                if (w.Quote is not null) map[w.Item.Symbol] = w.Quote;
        }
        catch (JsonException) { }
        return map;
    }

    /// <summary>Current saved risk plans of open holdings, keyed by symbol. Display only; never an input to a score.</summary>
    private async Task<Dictionary<string, IReadOnlyList<SavedRiskPlanDto>>> SavedPlansAsync(
        string userId, FinalActionPortfolioBasis basis, CancellationToken ct)
    {
        var held = basis.OpenHoldings.Select(h => h.Item.Symbol.ToUpperInvariant()).Distinct().ToList();
        if (held.Count == 0) return new(StringComparer.OrdinalIgnoreCase);
        var plans = await db.RiskPlans.AsNoTracking()
            .Where(r => (r.UserId == userId || r.UserId == null) && held.Contains(r.Symbol.ToUpper())).ToListAsync(ct);
        var result = new Dictionary<string, IReadOnlyList<SavedRiskPlanDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in plans.GroupBy(r => r.Symbol.ToUpperInvariant()))
        {
            var list = new List<SavedRiskPlanDto>();
            foreach (var plan in g.OrderBy(r => r.AccountType, StringComparer.OrdinalIgnoreCase))
            {
                var lots = basis.OpenHoldings.Where(h => string.Equals(h.Item.Symbol, plan.Symbol, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(h.Item.AccountType ?? "", plan.AccountType, StringComparison.OrdinalIgnoreCase)).ToList();
                if (lots.Count == 0) continue;
                var shares = lots.Sum(l => l.Item.Shares);
                decimal? avg = shares > 0 ? Math.Round(lots.Sum(l => l.Item.Shares * l.Item.AverageCostBasis) / shares, 4) : null;
                decimal? rr = avg is { } e && plan.PlannedStopPrice is { } s && plan.TargetPrice is { } t && s < e && e < t
                    ? Math.Round((t - e) / (e - s), 2) : null;
                list.Add(new SavedRiskPlanDto(plan.AccountType, avg, plan.PlannedStopPrice, plan.TargetPrice, rr, plan.StopType, plan.Currency, plan.UpdatedAtUtc));
            }
            if (list.Count > 0) result[g.Key] = list;
        }
        return result;
    }

    /// <summary>Daily closes, fetched once per symbol per refresh in throttled batches (5 symbols, 300 ms apart).</summary>
    private async Task<Dictionary<string, IReadOnlyList<MarketDailyClose>?>> LoadHistoriesAsync(IReadOnlyList<string> symbols, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<MarketDailyClose>?>(StringComparer.OrdinalIgnoreCase);
        var first = true;
        foreach (var batch in symbols.Chunk(HistoryBatchSize))
        {
            if (!first && HistoryBatchDelay > TimeSpan.Zero) await Task.Delay(HistoryBatchDelay, ct);
            first = false;
            var fetched = await Task.WhenAll(batch.Select(async s =>
            {
                try { return (s, await marketData.GetDailyClosesAsync(s, ct)); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "[Opportunities] History fetch failed for {Symbol}", s);
                    return (s, (IReadOnlyList<MarketDailyClose>?)null);
                }
            }));
            foreach (var (s, bars) in fetched) result[s] = DropUnfinishedSessions(s, bars);
        }
        return result;
    }

    /// <summary>The provider's daily chart includes the still-forming session; every freshness rule here expects the last completed one.</summary>
    private static IReadOnlyList<MarketDailyClose>? DropUnfinishedSessions(string symbol, IReadOnlyList<MarketDailyClose>? bars)
    {
        if (bars is null) return null;
        var lastCompleted = TradingCalendar.LastCompletedSession(DateTime.UtcNow, TradingCalendar.ExchangeFor(symbol));
        return bars.Any(b => b.Date > lastCompleted) ? bars.Where(b => b.Date <= lastCompleted).ToList() : bars;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static OpportunitySnapshotPayload Deserialize(string json) =>
        JsonSerializer.Deserialize<OpportunitySnapshotPayload>(json, Json)
        ?? new OpportunitySnapshotPayload(new OpportunityUniverseCountsDto(0, 0, 0, 0), null, []);

    internal static OpportunityRowDto ProjectCurrentFreshness(OpportunityRowDto row, DateTime utcNow)
    {
        var analysisSymbol = row.AnalysisTicker ?? row.Symbol;
        var freshness = ProjectCurrentFreshness(
            row.Freshness, analysisSymbol, row.Exchange, utcNow);
        return row with { Freshness = freshness };
    }

    internal static OpportunityFreshnessDto ProjectCurrentFreshness(
        OpportunityFreshnessDto freshness,
        string analysisSymbol,
        string exchangeBasis,
        DateTime utcNow)
    {
        var exchange = TradingCalendar.ExchangeFor(analysisSymbol, exchangeBasis);
        var expected = TradingCalendar.LastCompletedSession(utcNow, exchange);
        var stale = freshness.DataAsOfDate is { } data
            ? data != expected
            : freshness.IsStale;
        return freshness with
        {
            ExpectedSession = expected,
            IsStale = stale,
        };
    }

    internal static bool IsSnapshotStale(
        DateOnly legacySession, DateTime utcNow)
    {
        var required = OpportunityRefreshSchedulerService.RequiredSessions(utcNow);
        var newestRequired = required.Nyse >= required.Tsx ? required.Nyse : required.Tsx;
        return legacySession < newestRequired;
    }

    private static List<ValueScreenerResult> DeserializeValues(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<ValueScreenerResult>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    private static DateTime AsUtc(DateTime t) => t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);

    private static decimal? Pos(decimal v) => v > 0m ? v : null;

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>
    /// A CDR/wrapper analysed through its mapped underlying is classified by the underlying security; the wrapper listing's own
    /// (often "ETF") type must not defer scoring. Any other row keeps the verified listing type first.
    /// </summary>
    internal static string? ResolveInstrumentType(RsiScanResult? scan, string? listingType)
    {
        if (scan?.UsesUnderlyingSecurity == true)
            return scan.InstrumentType;
        if (IsLikelyCdrListing(scan, listingType))
            return "CDR";
        return listingType ?? scan?.InstrumentType;
    }

    private static bool IsLikelyCdrListing(RsiScanResult? scan, string? listingType)
    {
        if (scan is null
            || !scan.Symbol.EndsWith(".TO", StringComparison.OrdinalIgnoreCase)
            && !scan.Symbol.EndsWith(".NE", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(listingType ?? scan.InstrumentType, "ETF", StringComparison.OrdinalIgnoreCase))
            return false;

        var name = scan.CompanyName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return false;
        string[] fundTerms = ["ETF", "FUND", "INDEX", "TRUST", "UNITS", "PORTFOLIO"];
        return fundTerms.All(term => !name.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static string? FirstUsable(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && !string.Equals(v.Trim(), "ETFs & Funds", StringComparison.OrdinalIgnoreCase))?.Trim();

    private async Task<Dictionary<string, string>> ExistingListingNamesAsync(
        string userId, PortfolioSnapshot? portfolioSnapshot, CancellationToken ct)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<PortfolioSummaryDto> holdings = [];
        try
        {
            holdings = JsonSerializer.Deserialize<List<PortfolioSummaryDto>>(portfolioSnapshot?.SnapshotJson ?? "[]", Json) ?? [];
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "[Opportunities] Could not read Portfolio names for user {UserId}", userId);
        }
        foreach (var holding in holdings
            .Where(h => !h.Item.IsManual && !IsClosedTransaction(h.Item.TransactionType))
            .OrderBy(h => h.Item.Id))
            AddListingName(names, holding.Item.Symbol, holding.Item.CompanyName);

        var watchlistSnapshot = await db.WatchlistSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, ct);
        try
        {
            foreach (var item in JsonSerializer.Deserialize<List<WatchlistSummaryDto>>(watchlistSnapshot?.SnapshotJson ?? "[]", Json) ?? [])
            {
                if (item.Quote is null || !string.Equals(item.Quote.Symbol, item.Item.Symbol, StringComparison.OrdinalIgnoreCase))
                    continue;
                AddListingName(names, item.Item.Symbol, item.Quote.CompanyName);
            }
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "[Opportunities] Could not read Watchlist names for user {UserId}", userId);
        }

        var constituents = await db.IndexConstituents.AsNoTracking()
            .Where(c => c.IndexCode == IndexCode && c.EffectiveTo == null).ToListAsync(ct);
        foreach (var constituent in constituents.OrderBy(c => c.Symbol, StringComparer.Ordinal))
            AddListingName(names, constituent.Symbol, constituent.CompanyName);
        return names;
    }

    private static void AddListingName(IDictionary<string, string> names, string symbol, string? candidate)
    {
        var name = ListingName(symbol, [candidate]);
        if (name is not null) names.TryAdd(symbol.Trim(), name);
    }

    private static string? ListingName(string symbol, IEnumerable<string?> candidates) =>
        candidates.Select(name => name?.Trim()).FirstOrDefault(name =>
            !string.IsNullOrWhiteSpace(name)
            && !string.Equals(name, symbol.Trim(), StringComparison.OrdinalIgnoreCase)
            && name.ToUpperInvariant() is not ("N/A" or "NA" or "UNKNOWN" or "UNAVAILABLE" or "ETFS & FUNDS" or "-"));

    private static OpportunityRowDto ProjectListingName(
        OpportunityRowDto row, IReadOnlyDictionary<string, string> listingNames)
    {
        if (listingNames.TryGetValue(row.Symbol, out var name))
            return row with { CompanyName = name };
        return row.UsesUnderlying ? row with { CompanyName = row.Symbol } : row;
    }

    private static bool IsClosedTransaction(string? transactionType) =>
        string.Equals(transactionType, "CLOSE", StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
