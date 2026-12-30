using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionTechnicalEvidenceServiceTests
{
    private const string UserId = "owner";

    [Fact]
    public async Task Rebuild_ReusesIdenticalSameSessionEvidence_WithoutAnotherScan()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(new TradingDecisionPlan
        {
            UserId = UserId,
            Symbol = "PMX.TO",
            CompanyName = "PMX",
            Role = TradingDecisionPlanRoles.Swing,
            Intent = TradingDecisionPlanIntents.Buy,
            ManualAction = "BUY on supported retest",
            Currency = "CAD",
            IsActive = true,
        });
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        var first = await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);
        var second = await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);

        Assert.Equal(1, first.RebuiltSymbols);
        Assert.Equal(0, first.ReusedSymbols);
        Assert.Equal(0, second.RebuiltSymbols);
        Assert.Equal(1, second.ReusedSymbols);
        Assert.Equal(2, scanner.Calls);
        Assert.Single(db.TradingDecisionTechnicalSnapshots);
    }

    [Fact]
    public async Task Rebuild_ChangedSameSessionEvidence_CreatesNewHashAndSnapshot()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(new TradingDecisionPlan
        {
            UserId = UserId,
            Symbol = "PMX.TO",
            CompanyName = "PMX",
            Role = TradingDecisionPlanRoles.Swing,
            Intent = TradingDecisionPlanIntents.Buy,
            ManualAction = "BUY on supported retest",
            Currency = "CAD",
            IsActive = true,
        });
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);
        scanner.ChangeEvidence();
        var changed = await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);
        var snapshots = await db.TradingDecisionTechnicalSnapshots
            .OrderBy(s => s.Id).ToListAsync();

        Assert.Equal(1, changed.RebuiltSymbols);
        Assert.Equal(2, snapshots.Count);
        Assert.NotEqual(snapshots[0].InputHash, snapshots[1].InputHash);
    }

    [Fact]
    public async Task Rebuild_FailedRecheck_PreservesLastSuccessfulSnapshot()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(new TradingDecisionPlan
        {
            UserId = UserId,
            Symbol = "PMX.TO",
            CompanyName = "PMX",
            Role = TradingDecisionPlanRoles.Swing,
            Intent = TradingDecisionPlanIntents.Buy,
            ManualAction = "BUY on supported retest",
            Currency = "CAD",
            IsActive = true,
        });
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);
        scanner.FailNext();
        var failed = await service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);

        Assert.Equal(1, failed.UnavailableSymbols);
        Assert.Single(db.TradingDecisionTechnicalSnapshots);
        Assert.Equal("Succeeded", db.TradingDecisionTechnicalSnapshots.Single().Status);
    }

    [Fact]
    public void InputHash_ChangesWithEvidenceAndPolicyButNotEvaluationTime()
    {
        var identity = new ResolvedSecurityAnalysis(
            "PMX.TO", "PMX.TO", "CA", "CAD", false,
            UnderlyingResolutionStatus.NotApplicable, null);
        var session = new DateOnly(2026, 12, 24);
        var evidence = new RsiScanResult
        {
            Symbol = "PMX.TO",
            TradingDate = session,
            ScannedAt = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc),
            CurrentPrice = 20m,
            OpenPrice = 19.5m,
            DayHigh = 20.2m,
            DayLow = 19.1m,
            PreviousClose = 19.4m,
            DailyAtr = 0.75m,
            PriceStructure = PriceStructureResult.None with
            {
                CalculatedAt = new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc),
            },
        };
        var reevaluated = new RsiScanResult
        {
            Symbol = evidence.Symbol,
            TradingDate = evidence.TradingDate,
            ScannedAt = new DateTime(2026, 12, 27, 2, 0, 0, DateTimeKind.Utc),
            CurrentPrice = evidence.CurrentPrice,
            OpenPrice = evidence.OpenPrice,
            DayHigh = evidence.DayHigh,
            DayLow = evidence.DayLow,
            PreviousClose = evidence.PreviousClose,
            DailyAtr = evidence.DailyAtr,
            PriceStructure = evidence.PriceStructure with
            {
                CalculatedAt = new DateTime(2026, 12, 27, 2, 0, 0, DateTimeKind.Utc),
            },
        };
        var changed = new RsiScanResult
        {
            Symbol = evidence.Symbol,
            TradingDate = evidence.TradingDate,
            ScannedAt = evidence.ScannedAt,
            CurrentPrice = evidence.CurrentPrice,
            OpenPrice = evidence.OpenPrice,
            DayHigh = 20.4m,
            DayLow = evidence.DayLow,
            PreviousClose = evidence.PreviousClose,
            DailyAtr = evidence.DailyAtr,
            PriceStructure = evidence.PriceStructure,
        };

        var originalHash = TradingDecisionTechnicalEvidenceService.InputHash(identity, session, evidence, []);
        var reevaluatedHash = TradingDecisionTechnicalEvidenceService.InputHash(identity, session, reevaluated, []);
        var changedHash = TradingDecisionTechnicalEvidenceService.InputHash(identity, session, changed, []);
        var changedPolicyHash = TradingDecisionTechnicalEvidenceService.InputHash(
            identity, session, evidence, [], "pm009-technical-levels-v2");

        Assert.Equal(originalHash, reevaluatedHash);
        Assert.NotEqual(originalHash, changedHash);
        Assert.NotEqual(originalHash, changedPolicyHash);
    }

    [Fact]
    public async Task Rebuild_ConcurrentSameUserRequest_IsRejectedWithoutDuplicate()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(new TradingDecisionPlan
        {
            UserId = UserId,
            Symbol = "PMX.TO",
            CompanyName = "PMX",
            Role = TradingDecisionPlanRoles.Swing,
            Intent = TradingDecisionPlanIntents.Buy,
            ManualAction = "BUY on supported retest",
            Currency = "CAD",
            IsActive = true,
        });
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        scanner.BlockNext();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        var first = service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None);
        await scanner.WaitUntilStartedAsync();
        var concurrent = await Assert.ThrowsAsync<TradingDecisionTechnicalEvidenceException>(
            () => service.RebuildAsync(UserId, ["PMX.TO"], CancellationToken.None));
        scanner.Release();
        await first;

        Assert.Contains("already running", concurrent.Message);
        Assert.Single(db.TradingDecisionTechnicalSnapshots);
    }

    [Fact]
    public async Task Ensure_ReusesCurrentEvidenceWithoutAnotherProviderRequest()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(ActivePlan());
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        var first = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        var second = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);

        Assert.Equal(1, first.RebuiltSymbols);
        Assert.Equal(1, second.ReusedSymbols);
        Assert.Equal(1, scanner.Calls);
        Assert.Single(db.TradingDecisionTechnicalSnapshots);
    }

    [Fact]
    public async Task Ensure_RefreshesStaleEvidenceForTheCurrentSession()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(ActivePlan());
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        var stored = db.TradingDecisionTechnicalSnapshots.Single();
        stored.EvidenceSession = stored.EvidenceSession.AddDays(-1);
        await db.SaveChangesAsync();
        scanner.ChangeEvidence();

        var refreshed = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);

        Assert.Equal(1, refreshed.RebuiltSymbols);
        Assert.Equal(2, scanner.Calls);
        Assert.Equal(2, db.TradingDecisionTechnicalSnapshots.Count());
    }

    [Fact]
    public async Task GetLatest_MarksPriorSessionEvidenceStale()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(ActivePlan());
        await db.SaveChangesAsync();
        var service = new TradingDecisionTechnicalEvidenceService(db, new FakeScanner(), new FakeResolver());
        await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        var stored = db.TradingDecisionTechnicalSnapshots.Single();
        stored.EvidenceSession = stored.EvidenceSession.AddDays(-7);
        await db.SaveChangesAsync();

        var latest = await service.GetLatestAsync(UserId, ["PMX.TO"], CancellationToken.None);

        Assert.Equal("Stale", latest["PMX.TO"].Status);
    }

    [Fact]
    public async Task Ensure_ConcurrentSameSymbolRequest_WaitsAndReusesOneScan()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(ActivePlan());
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        scanner.BlockNext();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        var first = service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        await scanner.WaitUntilStartedAsync();
        var second = service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        scanner.Release();

        var results = await Task.WhenAll(first, second);

        Assert.Equal(1, scanner.Calls);
        Assert.Single(db.TradingDecisionTechnicalSnapshots);
        Assert.Equal(1, results[0].RebuiltSymbols + results[1].RebuiltSymbols);
        Assert.Equal(1, results[0].ReusedSymbols + results[1].ReusedSymbols);
    }

    [Fact]
    public async Task Ensure_ProviderFailureLeavesTheManualPlanSavedAndAllowsLaterRecovery()
    {
        await using var db = Db();
        db.TradingDecisionPlans.Add(ActivePlan());
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        scanner.FailNext();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        var failed = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        var unavailable = db.TradingDecisionTechnicalSnapshots.Single();
        var deferred = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);
        Assert.Equal(1, scanner.Calls);
        Assert.Equal(1, deferred.UnavailableSymbols);
        unavailable.ComputedAtUtc = DateTime.UtcNow.AddMinutes(-31);
        await db.SaveChangesAsync();
        var recovered = await service.EnsureAsync(UserId, "PMX.TO", CancellationToken.None);

        Assert.Equal(1, failed.UnavailableSymbols);
        Assert.True(db.TradingDecisionPlans.Single().IsActive);
        Assert.Equal(1, recovered.RebuiltSymbols);
        Assert.Equal(2, scanner.Calls);
    }

    [Fact]
    public async Task Ensure_IndependentUsAndTsxListingsKeepSeparateIdentityAndCurrency()
    {
        await using var db = Db();
        var us = ActivePlan();
        us.Symbol = "AVGO";
        us.AnalysisSymbol = "AVGO";
        us.AnalysisMarket = "US";
        us.AnalysisCurrency = "USD";
        us.Currency = "USD";
        var tsx = ActivePlan();
        tsx.Symbol = "AVGO.TO";
        tsx.AnalysisSymbol = "AVGO.TO";
        tsx.AnalysisMarket = "CA";
        tsx.AnalysisCurrency = "CAD";
        tsx.Currency = "CAD";
        db.TradingDecisionPlans.AddRange(us, tsx);
        await db.SaveChangesAsync();
        var scanner = new FakeScanner();
        var service = new TradingDecisionTechnicalEvidenceService(db, scanner, new FakeResolver());

        await service.EnsureAsync(UserId, "AVGO", CancellationToken.None);
        await service.EnsureAsync(UserId, "AVGO.TO", CancellationToken.None);

        var snapshots = await db.TradingDecisionTechnicalSnapshots.OrderBy(s => s.Symbol).ToListAsync();
        Assert.Equal(["AVGO", "AVGO.TO"], snapshots.Select(s => s.Symbol));
        Assert.Equal(["USD", "CAD"], snapshots.Select(s => s.AnalysisCurrency));
    }

    private static TradingDecisionPlan ActivePlan() => new()
    {
        UserId = UserId,
        Symbol = "PMX.TO",
        CompanyName = "PMX",
        Role = TradingDecisionPlanRoles.Swing,
        Intent = TradingDecisionPlanIntents.Buy,
        ManualAction = "BUY on supported retest",
        Currency = "CAD",
        IsActive = true,
    };

    private static AppDbContext Db() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class FakeResolver : ISecurityAnalysisResolver
    {
        public Task<ResolvedSecurityAnalysis> ResolveAsync(
            string tradingTicker, string? userId, CancellationToken ct = default) =>
            ResolveReadOnlyAsync(tradingTicker, userId, ct);
        public Task<ResolvedSecurityAnalysis> ResolveReadOnlyAsync(
            string tradingTicker, string? userId, CancellationToken ct = default) =>
            Task.FromResult(tradingTicker.EndsWith(".TO", StringComparison.OrdinalIgnoreCase)
                ? new ResolvedSecurityAnalysis(
                    tradingTicker, tradingTicker, "CA", "CAD", false,
                    UnderlyingResolutionStatus.NotApplicable, null)
                : new ResolvedSecurityAnalysis(
                    tradingTicker, tradingTicker, "US", "USD", false,
                    UnderlyingResolutionStatus.NotApplicable, null));
        public Task<bool> ValidateUnderlyingTickerAsync(string underlyingTicker, CancellationToken ct = default) =>
            Task.FromResult(true);
        public Task<ResolvedSecurityAnalysis> SaveUserMappingAsync(
            string tradingTicker, string underlyingTicker, string userId, bool useUnderlyingForAnalysis,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RemoveUserMappingAsync(string tradingTicker, string userId, CancellationToken ct = default) =>
            Task.FromResult(false);
    }

    private sealed class FakeScanner : IRsiScannerService
    {
        public int Calls { get; private set; }
        private bool _changed;
        private bool _fail;
        private TaskCompletionSource<bool>? _started;
        private TaskCompletionSource<bool>? _release;
        public void ChangeEvidence() => _changed = true;
        public void FailNext() => _fail = true;
        public void BlockNext()
        {
            _started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        public Task WaitUntilStartedAsync() => _started?.Task ?? Task.CompletedTask;
        public void Release() => _release?.TrySetResult(true);
        public async Task<List<RsiScanResult>> AnalyzeSymbolsReadOnlyAsync(
            IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default,
            bool completedSessionsOnly = false)
        {
            Calls++;
            if (_fail)
            {
                _fail = false;
                return [];
            }
            if (_started is not null && _release is not null)
            {
                _started.TrySetResult(true);
                await _release.Task.WaitAsync(ct);
                _started = null;
                _release = null;
            }
            var session = TradingCalendar.LastCompletedSession(DateTime.UtcNow, MarketExchange.Tsx);
            var structure = PriceStructureResult.None with
            {
                Atr = 0.75m,
                KeyLevelPrice = 19.50m,
                KeyLevelLow = 19.40m,
                KeyLevelHigh = 19.60m,
                KeyLevelType = "Confirmed swing low",
                KeyLevelRole = "SUPPORT",
                KeyLevelState = "SUPPORT_TEST",
                KeyLevelQuality = 5,
                KeyLevelSources = ["SwingLow"],
            };
            return symbols.Select(symbol => new RsiScanResult
            {
                Symbol = symbol,
                AnalysisTicker = symbol,
                AnalysisMarket = symbol.EndsWith(".TO", StringComparison.OrdinalIgnoreCase) ? "CA" : "US",
                AnalysisCurrency = symbol.EndsWith(".TO", StringComparison.OrdinalIgnoreCase) ? "CAD" : "USD",
                CurrentPrice = _changed ? 20.25m : 20m,
                OpenPrice = _changed ? 19.80m : 19.60m,
                DayHigh = _changed ? 20.50m : 20.25m,
                DayLow = 19.20m,
                PreviousClose = 19.50m,
                TradingDate = session,
                ScannedAt = DateTime.UtcNow,
                DailyAtr = 0.75m,
                PriceStructure = structure,
            }).ToList();
        }
        public Task<ScannerResponse> ScanAsync(
            IEnumerable<string>? extraSymbols = null, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<List<RsiScanResult>> AnalyzeSymbolsAsync(
            IEnumerable<string> symbols, decimal oversoldThreshold = 30m, decimal overboughtThreshold = 75m,
            string logicMode = "Legacy", string? userId = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
