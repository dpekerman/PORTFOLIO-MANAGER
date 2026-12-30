using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Api.Services;

public sealed class TradingDecisionTechnicalEvidenceException(string message) : Exception(message);

public sealed class TradingDecisionTechnicalEvidenceService(
    AppDbContext db,
    IRsiScannerService scanner,
    ISecurityAnalysisResolver identityResolver) : ITradingDecisionTechnicalEvidenceService
{
    private const int HistorySessions = 5;
    private static readonly TimeSpan AutomaticRetryAfter = TimeSpan.FromMinutes(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates =
        new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> SymbolGates =
        new(StringComparer.Ordinal);

    public async Task<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>> GetLatestAsync(
        string userId, IReadOnlyCollection<string> symbols, CancellationToken ct)
    {
        if (symbols.Count == 0)
            return new Dictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>(
                StringComparer.OrdinalIgnoreCase);
        var normalized = symbols.Select(Normalize).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var stored = await db.TradingDecisionTechnicalSnapshots.AsNoTracking()
            .Where(s => s.UserId == userId && normalized.Contains(s.Symbol) && s.Status != "Failed")
            .OrderByDescending(s => s.EvidenceSession).ThenByDescending(s => s.ComputedAtUtc)
            .ToListAsync(ct);
        return stored
            .GroupBy(s => s.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => ToCurrentDto(group.First()),
                StringComparer.OrdinalIgnoreCase);
    }

    public async Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureAsync(
        string userId, string symbol, CancellationToken ct)
    {
        var normalized = Normalize(symbol);
        if (normalized.Length == 0)
            throw new TradingDecisionTechnicalEvidenceException("A valid trading symbol is required.");

        var gate = SymbolGates.GetOrAdd($"{userId}|{normalized}", _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var plan = await db.TradingDecisionPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId && p.IsActive && p.Symbol == normalized, ct);
            if (plan is null)
                throw new TradingDecisionTechnicalEvidenceException(
                    $"{normalized}: no active manual plan.");

            var identity = await identityResolver.ResolveReadOnlyAsync(normalized, userId, ct);
            if (identity.ResolutionStatus == UnderlyingResolutionStatus.NeedsUserInput)
                return new(1, 0, 0, 1,
                    [$"{normalized}: underlying security identity needs user input."]);

            var exchange = TradingCalendar.ExchangeFor(identity.AnalysisTicker, identity.AnalysisMarket);
            var session = TradingCalendar.LastCompletedSession(DateTime.UtcNow, exchange);
            var existing = await TryGetCurrentAsync(userId, normalized, identity, session, ct);
            if (existing is { Status: "Succeeded" } && existing.Levels.Count > 0)
                return new(1, 1, 0, 0, []);
            if (existing is not null && DateTime.UtcNow - existing.ComputedAtUtc < AutomaticRetryAfter)
                return new(1, 0, 0, 1, [existing.ErrorSummary
                    ?? $"{normalized}: technical evidence is temporarily unavailable; retry is bounded."]);

            var scanned = await scanner.AnalyzeSymbolsReadOnlyAsync(
                [normalized], 30m, 75m, "Enhanced", userId, ct, completedSessionsOnly: true);
            var scan = scanned.FirstOrDefault(result =>
                string.Equals(result.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
            if (scan is null)
            {
                await SaveUnavailableAsync(
                    userId, identity, session,
                    $"{normalized}: completed session technical analysis was unavailable.",
                    ct);
                return new(1, 0, 0, 1,
                    [$"{normalized}: completed session technical analysis was unavailable."]);
            }

            var nowUtc = DateTime.UtcNow;
            var manualEntry = plan.Intent is TradingDecisionPlanIntents.Buy or TradingDecisionPlanIntents.Add;
            var input = new ResolvedInput(normalized, identity, session);
            var levels = TradingTechnicalEvidenceProjector.ProjectManual(
                normalized, scan, session, nowUtc, manualEntry);
            var evidenceHash = InputHash(identity, session, scan, levels);
            if (await db.TradingDecisionTechnicalSnapshots.AsNoTracking().AnyAsync(
                    snapshot => snapshot.UserId == userId
                        && snapshot.Symbol == normalized
                        && snapshot.EvidenceSession == session
                        && snapshot.InputHash == evidenceHash, ct))
                return new(1, 1, 0, 0, []);

            var status = levels.Count == 0 ? "Unavailable" : "Succeeded";
            var dto = SnapshotDto(
                input,
                evidenceHash,
                status,
                nowUtc,
                levels,
                levels.Count == 0 ? "No validated technical level was produced." : null);
            db.TradingDecisionTechnicalSnapshots.Add(new TradingDecisionTechnicalSnapshot
            {
                UserId = userId,
                Symbol = dto.Symbol,
                AnalysisSymbol = dto.AnalysisSymbol,
                AnalysisMarket = dto.AnalysisMarket,
                AnalysisCurrency = dto.AnalysisCurrency,
                EvidenceSession = dto.EvidenceSession,
                ComputedAtUtc = dto.ComputedAtUtc,
                Status = dto.Status,
                EvidenceVersion = dto.EvidenceVersion,
                InputHash = dto.InputHash,
                SnapshotJson = JsonSerializer.Serialize(dto, Json),
                ErrorSummary = dto.ErrorSummary,
            });
            await db.SaveChangesAsync(ct);
            await TrimHistoryAsync(userId, [normalized], ct);
            return levels.Count == 0
                ? new(1, 0, 0, 1, [$"{normalized}: no validated technical level was produced."])
                : new(1, 0, 1, 0, []);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildAsync(
        string userId, IReadOnlyCollection<string> symbols, CancellationToken ct)
    {
        var gate = Gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, ct))
            throw new TradingDecisionTechnicalEvidenceException(
                "A technical evidence rebuild is already running for this user.");
        try
        {
            var normalized = symbols.Select(Normalize).Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var plans = await db.TradingDecisionPlans.AsNoTracking()
                .Where(p => p.UserId == userId && p.IsActive && normalized.Contains(p.Symbol))
                .ToListAsync(ct);
            var allowed = plans.Select(p => p.Symbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var warnings = new List<string>();
            var unresolved = new List<ResolvedInput>();
            var reused = 0;

            foreach (var symbol in normalized)
            {
                if (!allowed.Contains(symbol))
                {
                    warnings.Add($"{symbol}: no active manual plan.");
                    continue;
                }
                var identity = await identityResolver.ResolveReadOnlyAsync(symbol, userId, ct);
                var exchange = TradingCalendar.ExchangeFor(identity.AnalysisTicker, identity.AnalysisMarket);
                var session = TradingCalendar.LastCompletedSession(DateTime.UtcNow, exchange);
                if (identity.ResolutionStatus == UnderlyingResolutionStatus.NeedsUserInput)
                {
                    warnings.Add($"{symbol}: underlying security identity needs user input.");
                    continue;
                }
                unresolved.Add(new ResolvedInput(symbol, identity, session));
            }

            if (unresolved.Count == 0)
                return new RebuildTradingDecisionTechnicalEvidenceResult(
                    normalized.Count, reused, 0, warnings.Count, warnings);

            var scanned = await scanner.AnalyzeSymbolsReadOnlyAsync(
                unresolved.Select(x => x.Symbol), 30m, 75m, "Enhanced", userId, ct,
                completedSessionsOnly: true);
            var bySymbol = scanned
                .GroupBy(r => r.Symbol, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var rebuilt = 0;
            var unavailable = 0;
            var nowUtc = DateTime.UtcNow;

            foreach (var input in unresolved)
            {
                TradingDecisionTechnicalEvidenceSnapshotDto dto;
                if (!bySymbol.TryGetValue(input.Symbol, out var scan))
                {
                    unavailable++;
                    warnings.Add($"{input.Symbol}: completed session technical analysis was unavailable.");
                    continue;
                }
                else
                {
                    var manualEntry = plans.Any(p => p.Symbol == input.Symbol
                        && p.Intent is TradingDecisionPlanIntents.Buy or TradingDecisionPlanIntents.Add);
                    var levels = TradingTechnicalEvidenceProjector.ProjectManual(
                        input.Symbol, scan, input.Session, nowUtc, manualEntry);
                    var evidenceHash = InputHash(input.Identity, input.Session, scan, levels);
                    var alreadyStored = await db.TradingDecisionTechnicalSnapshots.AsNoTracking()
                        .AnyAsync(s => s.UserId == userId && s.Symbol == input.Symbol
                            && s.EvidenceSession == input.Session && s.InputHash == evidenceHash, ct);
                    if (alreadyStored)
                    {
                        reused++;
                        continue;
                    }
                    dto = SnapshotDto(input, evidenceHash, levels.Count == 0 ? "Unavailable" : "Succeeded",
                        nowUtc, levels, levels.Count == 0 ? "No validated technical level was produced." : null);
                    if (levels.Count == 0) unavailable++; else rebuilt++;
                }

                db.TradingDecisionTechnicalSnapshots.Add(new TradingDecisionTechnicalSnapshot
                {
                    UserId = userId,
                    Symbol = dto.Symbol,
                    AnalysisSymbol = dto.AnalysisSymbol,
                    AnalysisMarket = dto.AnalysisMarket,
                    AnalysisCurrency = dto.AnalysisCurrency,
                    EvidenceSession = dto.EvidenceSession,
                    ComputedAtUtc = dto.ComputedAtUtc,
                    Status = dto.Status,
                    EvidenceVersion = dto.EvidenceVersion,
                    InputHash = dto.InputHash,
                    SnapshotJson = JsonSerializer.Serialize(dto, Json),
                    ErrorSummary = dto.ErrorSummary,
                });
            }

            await db.SaveChangesAsync(ct);
            await TrimHistoryAsync(userId, unresolved.Select(x => x.Symbol), ct);
            return new RebuildTradingDecisionTechnicalEvidenceResult(
                normalized.Count, reused, rebuilt, unavailable, warnings);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task TrimHistoryAsync(
        string userId, IEnumerable<string> symbols, CancellationToken ct)
    {
        foreach (var symbol in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var old = await db.TradingDecisionTechnicalSnapshots
                .Where(s => s.UserId == userId && s.Symbol == symbol)
                .OrderByDescending(s => s.EvidenceSession).ThenByDescending(s => s.ComputedAtUtc)
                .Skip(HistorySessions)
                .ToListAsync(ct);
            if (old.Count > 0) db.TradingDecisionTechnicalSnapshots.RemoveRange(old);
        }
        await db.SaveChangesAsync(ct);
    }

    private static TradingDecisionTechnicalEvidenceSnapshotDto SnapshotDto(
        ResolvedInput input, string inputHash, string status, DateTime nowUtc,
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels, string? error)
        => new(
            input.Symbol,
            input.Identity.AnalysisTicker,
            input.Identity.AnalysisMarket,
            input.Identity.AnalysisCurrency,
            input.Session,
            nowUtc,
            status,
            TradingTechnicalEvidenceProjector.PolicyVersion,
            inputHash,
            levels,
            error);

    private static TradingDecisionTechnicalEvidenceSnapshotDto ToDto(TradingDecisionTechnicalSnapshot stored)
    {
        var value = JsonSerializer.Deserialize<TradingDecisionTechnicalEvidenceSnapshotDto>(
            stored.SnapshotJson, Json);
        return value ?? new TradingDecisionTechnicalEvidenceSnapshotDto(
            stored.Symbol, stored.AnalysisSymbol, stored.AnalysisMarket, stored.AnalysisCurrency,
            stored.EvidenceSession, stored.ComputedAtUtc, stored.Status, stored.EvidenceVersion,
            stored.InputHash, [], stored.ErrorSummary);
    }

    private TradingDecisionTechnicalEvidenceSnapshotDto ToCurrentDto(TradingDecisionTechnicalSnapshot stored)
    {
        var dto = ToDto(stored);
        var exchange = TradingCalendar.ExchangeFor(dto.AnalysisSymbol ?? dto.Symbol, dto.AnalysisMarket);
        var expected = TradingCalendar.LastCompletedSession(DateTime.UtcNow, exchange);
        return stored.EvidenceSession < expected
            ? dto with { EvidenceSession = stored.EvidenceSession, Status = "Stale" }
            : dto;
    }

    private async Task<TradingDecisionTechnicalEvidenceSnapshotDto?> TryGetCurrentAsync(
        string userId, string symbol, ResolvedSecurityAnalysis identity, DateOnly session, CancellationToken ct)
    {
        var stored = await db.TradingDecisionTechnicalSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.UserId == userId
                && snapshot.Symbol == symbol
                && snapshot.EvidenceSession == session
                && snapshot.AnalysisSymbol == identity.AnalysisTicker
                && snapshot.AnalysisMarket == identity.AnalysisMarket
                && snapshot.AnalysisCurrency == identity.AnalysisCurrency
                && snapshot.Status != "Failed")
            .OrderByDescending(snapshot => snapshot.ComputedAtUtc)
            .FirstOrDefaultAsync(ct);
        return stored is null
            ? null
            : ToDto(stored) with
            {
                EvidenceSession = stored.EvidenceSession,
                ComputedAtUtc = stored.ComputedAtUtc,
            };
    }

    private async Task SaveUnavailableAsync(
        string userId,
        ResolvedSecurityAnalysis identity,
        DateOnly session,
        string error,
        CancellationToken ct)
    {
        var symbol = identity.TradingTicker;
        var nowUtc = DateTime.UtcNow;
        var input = new ResolvedInput(symbol, identity, session);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{identity.TradingTicker}|{identity.AnalysisTicker}|{identity.AnalysisMarket}|{session:yyyy-MM-dd}|Unavailable")))
            .ToLowerInvariant();
        var dto = SnapshotDto(input, hash, "Unavailable", nowUtc, [], error);
        db.TradingDecisionTechnicalSnapshots.Add(new TradingDecisionTechnicalSnapshot
        {
            UserId = userId,
            Symbol = dto.Symbol,
            AnalysisSymbol = dto.AnalysisSymbol,
            AnalysisMarket = dto.AnalysisMarket,
            AnalysisCurrency = dto.AnalysisCurrency,
            EvidenceSession = dto.EvidenceSession,
            ComputedAtUtc = dto.ComputedAtUtc,
            Status = dto.Status,
            EvidenceVersion = dto.EvidenceVersion,
            InputHash = dto.InputHash,
            SnapshotJson = JsonSerializer.Serialize(dto, Json),
            ErrorSummary = dto.ErrorSummary,
        });
        await db.SaveChangesAsync(ct);
        await TrimHistoryAsync(userId, [symbol], ct);
    }

    internal static string InputHash(
        ResolvedSecurityAnalysis identity, DateOnly session, RsiScanResult scan,
        IReadOnlyList<TradingDecisionTechnicalLevelDto> levels, string? policyVersion = null)
    {
        var evidence = new
        {
            identity.TradingTicker,
            identity.AnalysisTicker,
            identity.AnalysisMarket,
            identity.AnalysisCurrency,
            session,
            Version = policyVersion ?? TradingTechnicalEvidenceProjector.PolicyVersion,
            scan.TradingDate,
            scan.CurrentPrice,
            scan.OpenPrice,
            scan.DayHigh,
            scan.DayLow,
            scan.PreviousClose,
            scan.DailyAtr,
            scan.DynamicStopLoss,
            scan.Week52High,
            scan.NearestOpenGapAbove,
            scan.UpperRailToday,
            scan.LowerRailToday,
            scan.Fib38_2,
            scan.Fib50,
            scan.Fib61_8,
            scan.Fib78_6,
            Structure = NormalizeStructure(scan.PriceStructure),
            Levels = levels.OrderBy(level => level.Kind, StringComparer.Ordinal)
                .ThenBy(level => level.Classification, StringComparer.Ordinal)
                .ThenBy(level => level.AnchorPrice)
                .Select(level => new
            {
                level.Kind,
                level.Classification,
                level.LowerPrice,
                level.UpperPrice,
                level.AnchorPrice,
                level.Currency,
                level.SecuritySymbol,
                level.PriceBasis,
                level.Source,
                level.PolicyVersion,
                level.EvidenceSession,
                ReasonCodes = level.ReasonCodes.OrderBy(code => code, StringComparer.Ordinal),
            }),
        };
        var raw = JsonSerializer.Serialize(evidence, Json);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }

    private static object NormalizeStructure(PriceStructureResult structure) => new
    {
        structure.Symbol,
        structure.Label,
        structure.Quality,
        structure.PatternStart,
        structure.UpperTrendline,
        structure.LowerTrendline,
        structure.StartWidth,
        structure.CurrentWidth,
        structure.ContractionPercent,
        structure.ProjectedApexDate,
        structure.TradingDaysToApex,
        structure.PivotHighs,
        structure.PivotLows,
        structure.Atr,
        structure.Ema9,
        structure.VolumeRatio20,
        structure.RawPivotHighCount,
        structure.RawPivotLowCount,
        structure.IndependentUpperTouchCount,
        structure.IndependentLowerTouchCount,
        structure.UpperFitQuality,
        structure.LowerFitQuality,
        structure.PrimaryPatternType,
        structure.PrimaryPatternState,
        structure.PrimaryPatternQuality,
        structure.PrimaryPatternHorizon,
        structure.KeyLevelPrice,
        structure.KeyLevelType,
        structure.KeyLevelRole,
        structure.KeyLevelState,
        structure.KeyLevelDistancePercent,
        structure.KeyLevelDistanceAtr,
        structure.KeyLevelQuality,
        KeyLevelSources = structure.KeyLevelSources.OrderBy(source => source, StringComparer.Ordinal),
        structure.KeyLevelConfluenceCount,
        structure.BreakoutTriggerPrice,
        structure.BreakdownTriggerPrice,
        structure.PatternHorizon,
        structure.PatternLookbackSessions,
        structure.KeyLevelLow,
        structure.KeyLevelHigh,
        structure.DailyHigh,
        structure.DailyLow,
        structure.EodClose,
        ChannelTouchDetails = structure.ChannelTouchDetails
            .OrderBy(detail => detail.TouchNumber)
            .ThenBy(detail => detail.TouchDate)
            .Select(detail => new
            {
                detail.TouchNumber,
                detail.TouchDate,
                detail.RailPrice,
                detail.ActualLow,
                detail.BounceATR,
                detail.ConfirmedBounce,
            }),
        structure.KeyLevelOriginalRole,
    };

    private static string Normalize(string symbol) => symbol.Trim().ToUpperInvariant();

    private sealed record ResolvedInput(
        string Symbol,
        ResolvedSecurityAnalysis Identity,
        DateOnly Session);
}
