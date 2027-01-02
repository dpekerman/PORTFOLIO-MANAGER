using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services;

public sealed class TradingDecisionPlanValidationException(string message) : Exception(message);
public sealed class TradingDecisionPlanForbiddenException(string message) : Exception(message);

public sealed class TradingDecisionPlanService(
    AppDbContext db,
    IMarketDataProvider marketData,
    ISecurityAnalysisResolver identityResolver,
    IConfiguration configuration) : ITradingDecisionPlanService
{
    public const string ApprovedOwnerConfigurationKey = "TradingDecisions:ApprovedPlanOwnerUserId";
    private const string ApprovedRotationKey = "pm009-approved-rotation-cp-cnr";
    private const string ActivePlanExists = "An active manual plan already exists for this ticker/listing. Edit that plan instead.";
    // One active plan per ticker is checked in code (the unique index also includes the action), so the check and the
    // save that activates a plan must not interleave. The API is single-instance.
    private static readonly SemaphoreSlim ActivationGate = new(1, 1);
    private static readonly Regex SymbolPattern =
        new(@"^[A-Z0-9][A-Z0-9.\-^=]{0,19}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<IReadOnlyList<TradingDecisionPlanDto>> GetActiveAsync(string userId, CancellationToken ct) =>
        (await db.TradingDecisionPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderBy(p => p.Symbol).ThenBy(p => p.Role).ThenBy(p => p.Id)
            .ToListAsync(ct))
        .Select(ToDto).ToArray();

    public async Task<IReadOnlyList<TradingDecisionPlanDto>> GetArchivedAsync(string userId, CancellationToken ct) =>
        (await db.TradingDecisionPlans.AsNoTracking()
            .Where(p => p.UserId == userId && !p.IsActive)
            .OrderByDescending(p => p.ArchivedAtUtc).ThenBy(p => p.Symbol)
            .ToListAsync(ct))
        .Select(ToDto).ToArray();

    public Task<TradingDecisionPlanDto> CreateAsync(
        string userId, CreateTradingDecisionPlanRequest request, CancellationToken ct) =>
        OneActivationAtATimeAsync(() => CreateCoreAsync(userId, request, ct), ct);

    private async Task<TradingDecisionPlanDto> CreateCoreAsync(
        string userId, CreateTradingDecisionPlanRequest request, CancellationToken ct)
    {
        ValidateRequestShape(request);
        var identity = await ResolveIdentityAsync(request.Symbol, userId, ct);
        var currency = ValidateCurrency(request.Currency ?? identity.Currency);
        if (!string.Equals(currency, identity.Currency, StringComparison.OrdinalIgnoreCase))
            throw new TradingDecisionPlanValidationException(
                $"Currency must match the verified listing currency ({identity.Currency}).");
        request = ApplyApprovedAction(request, currency);
        ValidateTextAndSizing(
            request.Role, request.Intent, request.ManualAction, request.EntryPrice, request.TargetPrice,
            request.StopPrice, request.Percentage, request.Quantity, request.NextCondition, request.Notes);
        ValidateDirections(request.EntryPrice, request.EntryDirection, request.TargetPrice,
            request.TargetDirection, request.StopPrice, request.StopDirection);
        await RejectActiveDuplicateAsync(
            userId, identity.Symbol, request.Role.Trim(), request.Intent.Trim().ToUpperInvariant(),
            request.ManualAction.Trim(), excludeId: null, ct);

        var plan = new TradingDecisionPlan
        {
            UserId = userId,
            Symbol = identity.Symbol,
            CompanyName = identity.CompanyName,
            AnalysisSymbol = identity.AnalysisSymbol,
            AnalysisMarket = identity.AnalysisMarket,
            AnalysisCurrency = identity.AnalysisCurrency,
            IdentityStatus = identity.IdentityStatus,
            IdentityDetail = identity.IdentityDetail,
            Role = request.Role.Trim(),
            Intent = request.Intent.Trim().ToUpperInvariant(),
            ManualAction = request.ManualAction.Trim(),
            EntryPrice = request.EntryPrice,
            EntryDirection = NormalizeDirection(request.EntryDirection),
            TargetPrice = request.TargetPrice,
            TargetDirection = NormalizeDirection(request.TargetDirection),
            StopPrice = request.StopPrice,
            StopDirection = NormalizeDirection(request.StopDirection),
            Currency = currency,
            Percentage = request.Percentage,
            Quantity = request.Quantity,
            NextCondition = NormalizeOptional(request.NextCondition),
            Notes = NormalizeOptional(request.Notes),
            IsIllustrative = request.IsIllustrative,
            LastQuotePrice = identity.Quote.CurrentPrice,
            LastQuoteChangePct = identity.Quote.ChangePercent,
            LastQuoteCurrency = identity.Currency,
            LastQuoteMarketState = identity.Quote.MarketState,
            LastQuoteFetchedAtUtc = identity.Quote.Timestamp > 0 ? ToUtc(identity.Quote.Timestamp) : null,
            LastQuoteProviderAtUtc = identity.Quote.SourcePriceTimestamp is { } unix ? ToUtc(unix) : null,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        db.TradingDecisionPlans.Add(plan);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            throw new TradingDecisionPlanConflictException(ActivePlanExists, ex);
        }
        return ToDto(plan);
    }

    public async Task<TradingDecisionPlanDto> UpdateAsync(
        string userId, long id, UpdateTradingDecisionPlanRequest request, CancellationToken ct)
    {
        var plan = await OwnedActiveAsync(userId, id, ct);
        CheckVersion(plan, request.RowVersion);
        var currency = ValidateCurrency(request.Currency ?? plan.Currency);
        request = ApplyApprovedAction(request, currency);
        ValidateTextAndSizing(
            request.Role, request.Intent, request.ManualAction, request.EntryPrice, request.TargetPrice,
            request.StopPrice, request.Percentage, request.Quantity, request.NextCondition, request.Notes);
        ValidateDirections(request.EntryPrice, request.EntryDirection, request.TargetPrice,
            request.TargetDirection, request.StopPrice, request.StopDirection);
        if (!string.Equals(currency, plan.Currency, StringComparison.OrdinalIgnoreCase))
            throw new TradingDecisionPlanValidationException(
                $"Currency must remain {plan.Currency} because changing the security identity is not supported by edit.");

        plan.Role = request.Role.Trim();
        plan.Intent = request.Intent.Trim().ToUpperInvariant();
        plan.ManualAction = request.ManualAction.Trim();
        plan.EntryPrice = request.EntryPrice;
        plan.EntryDirection = NormalizeDirection(request.EntryDirection);
        plan.TargetPrice = request.TargetPrice;
        plan.TargetDirection = NormalizeDirection(request.TargetDirection);
        plan.StopPrice = request.StopPrice;
        plan.StopDirection = NormalizeDirection(request.StopDirection);
        plan.Currency = currency;
        plan.Percentage = request.Percentage;
        plan.Quantity = request.Quantity;
        plan.NextCondition = NormalizeOptional(request.NextCondition);
        plan.Notes = NormalizeOptional(request.Notes);
        plan.IsIllustrative = request.IsIllustrative;
        plan.UpdatedAtUtc = DateTime.UtcNow;
        await RejectActiveDuplicateAsync(
            userId, plan.Symbol, plan.Role, plan.Intent, plan.ManualAction, plan.Id, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new TradingDecisionPlanConflictException(
                "The manual plan changed in another window. Reload it before saving.", ex);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            throw new TradingDecisionPlanConflictException(ActivePlanExists, ex);
        }
        return ToDto(plan);
    }

    public Task<TradingDecisionPlanDto> ReplaceAsync(
        string userId, long id, ReplaceTradingDecisionPlanRequest request, CancellationToken ct) =>
        OneActivationAtATimeAsync(() => ReplaceCoreAsync(userId, id, request, ct), ct);

    private async Task<TradingDecisionPlanDto> ReplaceCoreAsync(
        string userId, long id, ReplaceTradingDecisionPlanRequest request, CancellationToken ct)
    {
        var existing = await OwnedActiveAsync(userId, id, ct);
        CheckVersion(existing, request.RowVersion);
        var reason = request.ArchiveReason.Trim();
        if (reason.Length is < 2 or > 500)
            throw new TradingDecisionPlanValidationException("Archive reason must be 2–500 characters.");
        if (!string.Equals(request.Plan.Symbol.Trim(), existing.Symbol, StringComparison.OrdinalIgnoreCase))
            throw new TradingDecisionPlanValidationException(
                "A legacy plan can only be replaced with a plan for the same ticker/listing.");

        ValidateRequestShape(request.Plan);
        var identity = await ResolveIdentityAsync(request.Plan.Symbol, userId, ct);
        var currency = ValidateCurrency(request.Plan.Currency ?? identity.Currency);
        if (!string.Equals(currency, identity.Currency, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(currency, existing.Currency, StringComparison.OrdinalIgnoreCase))
            throw new TradingDecisionPlanValidationException(
                $"Replacement currency must remain {existing.Currency} for the existing listing.");
        var replacementRequest = ApplyApprovedAction(request.Plan, currency);
        ValidateTextAndSizing(
            replacementRequest.Role, replacementRequest.Intent, replacementRequest.ManualAction,
            replacementRequest.EntryPrice, replacementRequest.TargetPrice, replacementRequest.StopPrice,
            replacementRequest.Percentage, replacementRequest.Quantity, replacementRequest.NextCondition,
            replacementRequest.Notes);
        ValidateDirections(
            replacementRequest.EntryPrice, replacementRequest.EntryDirection,
            replacementRequest.TargetPrice, replacementRequest.TargetDirection,
            replacementRequest.StopPrice, replacementRequest.StopDirection);
        await RejectActiveDuplicateAsync(
            userId, identity.Symbol, replacementRequest.Role.Trim(), replacementRequest.Intent.Trim(),
            replacementRequest.ManualAction.Trim(), existing.Id, ct);

        existing.IsActive = false;
        existing.ArchivedAtUtc = DateTime.UtcNow;
        existing.ArchiveReason = reason;
        existing.UpdatedAtUtc = DateTime.UtcNow;
        var replacement = NewPlan(userId, identity, replacementRequest, currency);
        db.TradingDecisionPlans.Add(replacement);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new TradingDecisionPlanConflictException(
                "The legacy plan changed in another window. Reload it before replacing it.", ex);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            throw new TradingDecisionPlanConflictException(ActivePlanExists, ex);
        }
        return ToDto(replacement);
    }

    public async Task ArchiveAsync(
        string userId, long id, ArchiveTradingDecisionPlanRequest request, CancellationToken ct)
    {
        var plan = await OwnedActiveAsync(userId, id, ct);
        CheckVersion(plan, request.RowVersion);
        var reason = request.Reason.Trim();
        if (reason.Length is < 2 or > 500)
            throw new TradingDecisionPlanValidationException("Archive reason must be 2–500 characters.");
        plan.IsActive = false;
        plan.ArchivedAtUtc = DateTime.UtcNow;
        plan.ArchiveReason = reason;
        plan.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new TradingDecisionPlanConflictException(
                "The manual plan changed in another window. Reload it before archiving.", ex);
        }
    }

    public Task<TradingDecisionPlanDto> RestoreAsync(
        string userId, long id, RestoreTradingDecisionPlanRequest request, CancellationToken ct) =>
        OneActivationAtATimeAsync(() => RestoreCoreAsync(userId, id, request, ct), ct);

    private static async Task<T> OneActivationAtATimeAsync<T>(Func<Task<T>> activate, CancellationToken ct)
    {
        await ActivationGate.WaitAsync(ct);
        try
        {
            return await activate();
        }
        finally
        {
            ActivationGate.Release();
        }
    }

    private async Task<TradingDecisionPlanDto> RestoreCoreAsync(
        string userId, long id, RestoreTradingDecisionPlanRequest request, CancellationToken ct)
    {
        var plan = await db.TradingDecisionPlans.SingleOrDefaultAsync(
            p => p.UserId == userId && p.Id == id, ct)
            ?? throw new TradingDecisionPlanValidationException("Manual plan not found.");
        if (plan.IsActive)
            throw new TradingDecisionPlanConflictException("The manual plan is already active.");
        CheckVersion(plan, request.RowVersion);
        await RejectActiveDuplicateAsync(
            userId, plan.Symbol, plan.Role, plan.Intent, plan.ManualAction, plan.Id, ct);
        plan.IsActive = true;
        plan.ArchivedAtUtc = null;
        plan.ArchiveReason = null;
        plan.UpdatedAtUtc = DateTime.UtcNow;
        // The plan was not monitored while archived, so nothing observed before can prove a crossing now.
        foreach (var state in await db.TradingDecisionMonitorStates
                     .Where(s => s.UserId == userId && s.ManualPlanId == plan.Id)
                     .ToListAsync(ct))
            TradingDecisionMonitorService.StartOver(state, plan.UpdatedAtUtc);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new TradingDecisionPlanConflictException(
                "The manual plan changed in another window. Reload it before restoring.", ex);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            throw new TradingDecisionPlanConflictException(ActivePlanExists, ex);
        }
        return ToDto(plan);
    }

    public Task<SeedTradingDecisionPlansResult> ReconcileApprovedAsync(string userId, CancellationToken ct) =>
        OneActivationAtATimeAsync(() => ReconcileApprovedCoreAsync(userId, ct), ct);

    private async Task<SeedTradingDecisionPlansResult> ReconcileApprovedCoreAsync(string userId, CancellationToken ct)
    {
        var approvedOwner = configuration[ApprovedOwnerConfigurationKey]?.Trim();
        if (string.IsNullOrWhiteSpace(approvedOwner) ||
            !string.Equals(approvedOwner, userId, StringComparison.Ordinal))
            throw new TradingDecisionPlanForbiddenException(
                "This user is not the verified owner approved to initialize the four manual plans.");

        var approved = new[]
        {
            new ApprovedPlan("MDA.TO", TradingDecisionPlanRoles.NonSwing, TradingDecisionPlanIntents.Trim, "TRIM 25%",
                48m, 25m, false, null),
            new ApprovedPlan("BCE.TO", TradingDecisionPlanRoles.NonSwing, TradingDecisionPlanIntents.Trim,
                "TRIM ON STRENGTH", 34m, null, true, null),
            new ApprovedPlan("CP.TO", TradingDecisionPlanRoles.NonSwing, TradingDecisionPlanIntents.Sell,
                "REDUCE / ROTATE", null, null, false, ApprovedRotationKey),
            new ApprovedPlan("CNR.TO", TradingDecisionPlanRoles.NonSwing, TradingDecisionPlanIntents.Buy,
                "BUY REPLACEMENT", null, null, false, ApprovedRotationKey),
        };
        var issues = new List<SeedTradingDecisionPlanIssue>();
        var created = 0;
        var unchanged = 0;
        var touched = new Dictionary<string, TradingDecisionPlan>(StringComparer.OrdinalIgnoreCase);

        var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            foreach (var spec in approved)
            {
                var matches = await db.TradingDecisionPlans
                    .Where(p => p.UserId == userId && p.Symbol == spec.Symbol
                        && p.Intent == spec.Intent && p.ManualAction == spec.ManualAction)
                    .ToListAsync(ct);
                var active = matches.Where(p => p.IsActive).ToList();
                if (active.Count > 1)
                {
                    issues.Add(new(spec.Symbol, "DUPLICATE_ACTIVE", "Multiple active matching plans require manual review."));
                    continue;
                }
                if (active.Count == 1)
                {
                    var existing = active[0];
                    if (ApprovedFieldsMatch(existing, spec))
                    {
                        unchanged++;
                        touched[spec.Symbol] = existing;
                    }
                    else
                    {
                        issues.Add(new(spec.Symbol, "NEWER_USER_DATA",
                            "An active matching plan has different user-edited fields; it was not overwritten."));
                    }
                    continue;
                }
                if (matches.Any(p => !p.IsActive))
                {
                    issues.Add(new(spec.Symbol, "ARCHIVED",
                        "A matching archived plan exists; it was not reactivated. Restore it explicitly after review."));
                    continue;
                }

                if (await db.TradingDecisionPlans.AnyAsync(
                        p => p.UserId == userId && p.Symbol == spec.Symbol && p.IsActive, ct))
                {
                    issues.Add(new(spec.Symbol, "NEWER_USER_DATA",
                        "A different active plan exists for this ticker; it was not changed."));
                    continue;
                }

                var identity = await ResolveIdentityAsync(spec.Symbol, userId, ct);
                var entity = NewPlan(userId, identity, spec);
                db.TradingDecisionPlans.Add(entity);
                touched[spec.Symbol] = entity;
                created++;
            }
            await db.SaveChangesAsync(ct);

            if (touched.TryGetValue("CP.TO", out var cp) &&
                touched.TryGetValue("CNR.TO", out var cnr))
            {
                cp.RelatedPlanId = cnr.Id;
                cp.RelationshipKey = ApprovedRotationKey;
                cnr.RelatedPlanId = cp.Id;
                cnr.RelationshipKey = ApprovedRotationKey;
                await db.SaveChangesAsync(ct);
            }
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            throw new TradingDecisionPlanConflictException(ActivePlanExists, ex);
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }

        var activeApproved = await db.TradingDecisionPlans.AsNoTracking()
            .CountAsync(p => p.UserId == userId && p.IsActive
                && approved.Select(a => a.Symbol).Contains(p.Symbol)
                && approved.Select(a => a.ManualAction).Contains(p.ManualAction), ct);
        return new SeedTradingDecisionPlansResult(userId, activeApproved, created, unchanged, issues);
    }

    public async Task UpdateQuoteSnapshotsAsync(
        string userId, IReadOnlyDictionary<string, StockQuote> quotes, DateTime fetchedAtUtc, CancellationToken ct)
    {
        var symbols = quotes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plans = await db.TradingDecisionPlans
            .Where(p => p.UserId == userId && p.IsActive && symbols.Contains(p.Symbol))
            .ToListAsync(ct);
        foreach (var plan in plans)
        {
            if (!quotes.TryGetValue(plan.Symbol, out var quote)
                || !string.Equals(quote.Symbol, plan.Symbol, StringComparison.OrdinalIgnoreCase)
                || quote.CurrentPrice <= 0m
                || !string.Equals(
                    TradingCurrency.Resolve(plan.Symbol, quote.Currency).Code,
                    plan.Currency,
                    StringComparison.OrdinalIgnoreCase))
                continue;
            plan.LastQuotePrice = quote.CurrentPrice;
            plan.LastQuoteChangePct = quote.ChangePercent;
            plan.LastQuoteCurrency = TradingCurrency.Resolve(plan.Symbol, quote.Currency).Code;
            plan.LastQuoteMarketState = quote.MarketState;
            plan.LastQuoteFetchedAtUtc = fetchedAtUtc;
            plan.LastQuoteProviderAtUtc = quote.SourcePriceTimestamp is { } unix ? ToUtc(unix) : null;
        }
        if (plans.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task<ResolvedManualIdentity> ResolveIdentityAsync(
        string rawSymbol, string userId, CancellationToken ct)
    {
        var symbol = rawSymbol.Trim().ToUpperInvariant();
        if (!SymbolPattern.IsMatch(symbol))
            throw new TradingDecisionPlanValidationException("Ticker format is invalid.");
        var quote = await marketData.GetQuoteAsync(symbol, ct);
        if (quote is null || quote.CurrentPrice <= 0m ||
            !string.Equals(quote.Symbol, symbol, StringComparison.OrdinalIgnoreCase))
            throw new TradingDecisionPlanValidationException("Ticker identity could not be verified by the market-data provider.");
        var resolved = await identityResolver.ResolveReadOnlyAsync(symbol, userId, ct);
        var currency = TradingCurrency.Resolve(symbol, quote.Currency).Code;
        if (currency is not ("CAD" or "USD"))
            throw new TradingDecisionPlanValidationException($"Unsupported listing currency: {currency}.");
        return new ResolvedManualIdentity(
            symbol, string.IsNullOrWhiteSpace(quote.CompanyName) ? symbol : quote.CompanyName.Trim(),
            resolved.AnalysisTicker, resolved.AnalysisMarket, resolved.AnalysisCurrency, currency, quote,
            resolved.ResolutionStatus == UnderlyingResolutionStatus.NeedsUserInput
                ? TradingDecisionIdentityStatuses.NeedsUserInput
                : TradingDecisionIdentityStatuses.Verified,
            resolved.DataError);
    }

    private static TradingDecisionPlan NewPlan(string userId, ResolvedManualIdentity identity, ApprovedPlan spec) =>
        new()
        {
            UserId = userId,
            Symbol = identity.Symbol,
            CompanyName = identity.CompanyName,
            AnalysisSymbol = identity.AnalysisSymbol,
            AnalysisMarket = identity.AnalysisMarket,
            AnalysisCurrency = identity.AnalysisCurrency,
            IdentityStatus = identity.IdentityStatus,
            IdentityDetail = identity.IdentityDetail,
            Role = spec.Role,
            Intent = spec.Intent,
            ManualAction = spec.ManualAction,
            TargetPrice = spec.Target,
            Percentage = spec.Percentage,
            Currency = identity.Currency,
            IsIllustrative = spec.Illustrative,
            RelationshipKey = spec.RelationshipKey,
            LastQuotePrice = identity.Quote.CurrentPrice,
            LastQuoteChangePct = identity.Quote.ChangePercent,
            LastQuoteCurrency = identity.Currency,
            LastQuoteMarketState = identity.Quote.MarketState,
            LastQuoteFetchedAtUtc = identity.Quote.Timestamp > 0 ? ToUtc(identity.Quote.Timestamp) : null,
            LastQuoteProviderAtUtc = identity.Quote.SourcePriceTimestamp is { } unix ? ToUtc(unix) : null,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };

    private static bool ApprovedFieldsMatch(TradingDecisionPlan plan, ApprovedPlan spec) =>
        plan.Role == spec.Role && plan.Intent == spec.Intent && plan.ManualAction == spec.ManualAction
        && plan.TargetPrice == spec.Target && plan.Percentage == spec.Percentage
        && plan.EntryPrice is null && plan.StopPrice is null && plan.Quantity is null
        && plan.EntryDirection is null && plan.TargetDirection is null && plan.StopDirection is null
        && plan.IsIllustrative == spec.Illustrative;

    private async Task<TradingDecisionPlan> OwnedActiveAsync(string userId, long id, CancellationToken ct) =>
        await db.TradingDecisionPlans.SingleOrDefaultAsync(
            p => p.UserId == userId && p.Id == id && p.IsActive, ct)
            ?? throw new TradingDecisionPlanValidationException("Active manual plan not found.");

    private async Task RejectActiveDuplicateAsync(
        string userId, string symbol, string role, string intent, string manualAction,
        long? excludeId, CancellationToken ct)
    {
        if (await db.TradingDecisionPlans.AnyAsync(
            p => p.UserId == userId && p.IsActive && p.Symbol == symbol
                && (!excludeId.HasValue || p.Id != excludeId.Value), ct))
            throw new TradingDecisionPlanConflictException(ActivePlanExists);
    }

    private static void ValidateRequestShape(CreateTradingDecisionPlanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Symbol))
            throw new TradingDecisionPlanValidationException("Ticker is required.");
    }

    private static void ValidateTextAndSizing(
        string role, string intent, string action, decimal? entry, decimal? target, decimal? stop,
        decimal? percentage, decimal? quantity, string? nextCondition, string? notes)
    {
        if (!TradingDecisionPlanRoles.All.Contains(role.Trim(), StringComparer.Ordinal))
            throw new TradingDecisionPlanValidationException("Role must be Swing or Non-Swing.");
        if (!TradingDecisionPlanIntents.All.Contains(intent.Trim().ToUpperInvariant(), StringComparer.Ordinal))
            throw new TradingDecisionPlanValidationException("Unsupported manual action intent.");
        if (action.Trim().Length is < 2 or > 120)
            throw new TradingDecisionPlanValidationException("Manual action must be 2–120 characters.");
        foreach (var (name, value) in new[] { ("Entry", entry), ("Target", target), ("Stop", stop) })
            if (value is <= 0)
                throw new TradingDecisionPlanValidationException($"{name} price must be positive when supplied.");
        if (percentage is <= 0 or > 100)
            throw new TradingDecisionPlanValidationException("Percentage must be greater than 0 and at most 100.");
        if (quantity is <= 0)
            throw new TradingDecisionPlanValidationException("Quantity must be positive when supplied.");
        if (nextCondition?.Trim().Length > 500)
            throw new TradingDecisionPlanValidationException("Next condition must be at most 500 characters.");
        if (notes?.Trim().Length > 2000)
            throw new TradingDecisionPlanValidationException("Notes must be at most 2000 characters.");
    }

    private static string ValidateCurrency(string? value)
    {
        var currency = value?.Trim().ToUpperInvariant();
        if (currency is not ("CAD" or "USD"))
            throw new TradingDecisionPlanValidationException("Currency must be CAD or USD.");
        return currency;
    }

    private static void ValidateDirections(
        decimal? entryPrice, string? entryDirection,
        decimal? targetPrice, string? targetDirection,
        decimal? stopPrice, string? stopDirection)
    {
        ValidateDirection("Entry", entryPrice, entryDirection);
        ValidateDirection("Target", targetPrice, targetDirection);
        ValidateDirection("Stop", stopPrice, stopDirection);
    }

    private static void ValidateDirection(string level, decimal? price, string? direction)
    {
        if (string.IsNullOrWhiteSpace(direction))
            return;
        if (NormalizeDirection(direction) is not TradingDecisionTriggerDirections.Up
            and not TradingDecisionTriggerDirections.Down)
            throw new TradingDecisionPlanValidationException(
                $"{level} monitoring direction must be At or above or At or below.");
        if (price is null)
            throw new TradingDecisionPlanValidationException(
                $"{level} monitoring direction requires a {level.ToLowerInvariant()} price.");
    }

    private static string? NormalizeDirection(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Trim() switch
        {
            var direction when string.Equals(direction, TradingDecisionTriggerDirections.Up,
                StringComparison.OrdinalIgnoreCase) => TradingDecisionTriggerDirections.Up,
            var direction when string.Equals(direction, TradingDecisionTriggerDirections.Down,
                StringComparison.OrdinalIgnoreCase) => TradingDecisionTriggerDirections.Down,
            _ => value.Trim(),
        };
    }

    private static CreateTradingDecisionPlanRequest ApplyApprovedAction(
        CreateTradingDecisionPlanRequest request, string currency)
    {
        var action = TradingDecisionPersonalActionPolicy.Resolve(request.ManualAction);
        if (action is null) return request;
        var selectedPrice = action.Level switch
        {
            "Entry" => request.EntryPrice,
            "Target" => request.TargetPrice,
            "Stop" => request.StopPrice,
            _ => null,
        };
        if (selectedPrice is null or <= 0m)
            throw new TradingDecisionPlanValidationException(
                $"{action.Action} requires a positive price level.");
        if ((action.Level != "Entry" && request.EntryPrice is not null)
            || (action.Level != "Target" && request.TargetPrice is not null)
            || (action.Level != "Stop" && request.StopPrice is not null))
            throw new TradingDecisionPlanValidationException(
                $"{action.Action} can monitor only its derived {action.Level.ToLowerInvariant()} level.");
        return request with
        {
            Intent = action.Intent,
            ManualAction = action.Action,
            EntryDirection = action.Level == "Entry" ? action.Direction : null,
            TargetDirection = action.Level == "Target" ? action.Direction : null,
            StopDirection = action.Level == "Stop" ? action.Direction : null,
            NextCondition = TradingDecisionPersonalActionPolicy.NextCondition(
                action, selectedPrice.Value, currency),
        };
    }

    private static UpdateTradingDecisionPlanRequest ApplyApprovedAction(
        UpdateTradingDecisionPlanRequest request, string currency)
    {
        var action = TradingDecisionPersonalActionPolicy.Resolve(request.ManualAction);
        if (action is null) return request;
        var selectedPrice = action.Level switch
        {
            "Entry" => request.EntryPrice,
            "Target" => request.TargetPrice,
            "Stop" => request.StopPrice,
            _ => null,
        };
        if (selectedPrice is null or <= 0m)
            throw new TradingDecisionPlanValidationException(
                $"{action.Action} requires a positive price level.");
        if ((action.Level != "Entry" && request.EntryPrice is not null)
            || (action.Level != "Target" && request.TargetPrice is not null)
            || (action.Level != "Stop" && request.StopPrice is not null))
            throw new TradingDecisionPlanValidationException(
                $"{action.Action} can monitor only its derived {action.Level.ToLowerInvariant()} level.");
        return request with
        {
            Intent = action.Intent,
            ManualAction = action.Action,
            EntryDirection = action.Level == "Entry" ? action.Direction : null,
            TargetDirection = action.Level == "Target" ? action.Direction : null,
            StopDirection = action.Level == "Stop" ? action.Direction : null,
            NextCondition = TradingDecisionPersonalActionPolicy.NextCondition(
                action, selectedPrice.Value, currency),
        };
    }

    private static void CheckVersion(TradingDecisionPlan plan, string supplied)
    {
        if (string.IsNullOrWhiteSpace(supplied) || !Convert.TryFromBase64String(supplied, stackalloc byte[64], out _))
            throw new TradingDecisionPlanValidationException("Reload the manual plan; its current row version is required.");
        if (!string.Equals(Convert.ToBase64String(plan.RowVersion), supplied, StringComparison.Ordinal))
            throw new TradingDecisionPlanConflictException(
                "The manual plan changed in another window. Reload it before saving.");
    }

    private static bool IsDuplicate(DbUpdateException ex) =>
        ex.InnerException?.Message.Contains("2601", StringComparison.Ordinal) == true ||
        ex.InnerException?.Message.Contains("2627", StringComparison.Ordinal) == true ||
        ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;

    private static DateTime ToUtc(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static TradingDecisionPlanDto ToDto(TradingDecisionPlan plan) =>
        new(
            plan.Id, plan.Symbol, plan.CompanyName, plan.Role, plan.Intent, plan.ManualAction,
            plan.EntryPrice, plan.TargetPrice, plan.StopPrice, plan.Currency, plan.Percentage, plan.Quantity,
            plan.NextCondition, plan.Notes, plan.IsIllustrative, plan.IsActive, plan.RelationshipKey,
            plan.RelatedPlanId, plan.AnalysisSymbol, plan.AnalysisMarket, plan.AnalysisCurrency,
            plan.IdentityStatus, plan.IdentityDetail, plan.LastQuotePrice, plan.LastQuoteChangePct,
            plan.LastQuoteCurrency, plan.LastQuoteMarketState, plan.LastQuoteFetchedAtUtc,
            plan.LastQuoteProviderAtUtc, plan.CreatedAtUtc, plan.UpdatedAtUtc, plan.ArchivedAtUtc,
            plan.ArchiveReason, Convert.ToBase64String(plan.RowVersion),
            DistancePct(plan.LastQuotePrice, plan.EntryPrice),
            DistancePct(plan.LastQuotePrice, plan.TargetPrice),
            DistancePct(plan.LastQuotePrice, plan.StopPrice),
            plan.EntryDirection,
            plan.TargetDirection,
            plan.StopDirection);

    private static TradingDecisionPlan NewPlan(
        string userId,
        ResolvedManualIdentity identity,
        CreateTradingDecisionPlanRequest request,
        string currency) =>
        new()
        {
            UserId = userId,
            Symbol = identity.Symbol,
            CompanyName = identity.CompanyName,
            AnalysisSymbol = identity.AnalysisSymbol,
            AnalysisMarket = identity.AnalysisMarket,
            AnalysisCurrency = identity.AnalysisCurrency,
            IdentityStatus = identity.IdentityStatus,
            IdentityDetail = identity.IdentityDetail,
            Role = request.Role.Trim(),
            Intent = request.Intent.Trim().ToUpperInvariant(),
            ManualAction = request.ManualAction.Trim(),
            EntryPrice = request.EntryPrice,
            EntryDirection = NormalizeDirection(request.EntryDirection),
            TargetPrice = request.TargetPrice,
            TargetDirection = NormalizeDirection(request.TargetDirection),
            StopPrice = request.StopPrice,
            StopDirection = NormalizeDirection(request.StopDirection),
            Currency = currency,
            Percentage = request.Percentage,
            Quantity = request.Quantity,
            NextCondition = NormalizeOptional(request.NextCondition),
            Notes = NormalizeOptional(request.Notes),
            IsIllustrative = request.IsIllustrative,
            LastQuotePrice = identity.Quote.CurrentPrice,
            LastQuoteChangePct = identity.Quote.ChangePercent,
            LastQuoteCurrency = identity.Currency,
            LastQuoteMarketState = identity.Quote.MarketState,
            LastQuoteFetchedAtUtc = identity.Quote.Timestamp > 0 ? ToUtc(identity.Quote.Timestamp) : null,
            LastQuoteProviderAtUtc = identity.Quote.SourcePriceTimestamp is { } unix ? ToUtc(unix) : null,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };

    private static decimal? DistancePct(decimal? current, decimal? level) =>
        current is > 0 && level is { } value
            ? Math.Round((value - current.Value) / current.Value * 100m, 2)
            : null;

    private sealed record ResolvedManualIdentity(
        string Symbol, string CompanyName, string? AnalysisSymbol, string? AnalysisMarket,
        string? AnalysisCurrency, string Currency, StockQuote Quote, string IdentityStatus, string? IdentityDetail);
    private sealed record ApprovedPlan(
        string Symbol, string Role, string Intent, string ManualAction, decimal? Target,
        decimal? Percentage, bool Illustrative, string? RelationshipKey);
}

public sealed class TradingDecisionPlanConflictException : Exception
{
    public TradingDecisionPlanConflictException(string message) : base(message) { }
    public TradingDecisionPlanConflictException(string message, Exception inner) : base(message, inner) { }
}
