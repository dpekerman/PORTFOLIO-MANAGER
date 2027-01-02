using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services;

public sealed record TradingDecisionQuoteValidation(
    bool IsUsable,
    string? Reason,
    decimal Price,
    string Currency,
    DateTime ProviderTimestampUtc,
    int AgeSeconds);

public interface ITradingDecisionIntradayQuoteValidator
{
    Task<TradingDecisionQuoteValidation> ValidateAsync(
        TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
        CancellationToken ct);
}

public sealed class TradingDecisionIntradayQuoteValidator(
    AppDbContext db,
    TradingDecisionMonitorOptions options,
    IConfiguration config)
    : ITradingDecisionIntradayQuoteValidator
{
    public async Task<TradingDecisionQuoteValidation> ValidateAsync(
        TradingDecisionMonitorTarget target, StockQuote? quote, DateTime nowUtc,
        CancellationToken ct)
    {
        if (quote is null)
            return Invalid(target, "Unavailable: no quote returned by the provider.");
        if (!TradingCurrency.IsListingQuote(target.Symbol, quote))
            return Invalid(target, "Mismatch: quote is not for the traded listing.");
        if (!string.Equals(TradingCurrency.Resolve(target.Symbol, quote.Currency).Code, target.Currency,
                StringComparison.OrdinalIgnoreCase))
            return Invalid(target, $"Mismatch: {target.Currency} level cannot use {quote.Currency ?? "unknown"} quote.");
        if (!string.Equals(quote.MarketState, "REGULAR", StringComparison.OrdinalIgnoreCase))
            return Invalid(target, $"ClosedSession: provider market state is {quote.MarketState ?? "unknown"}.");
        if (quote.SourcePriceTimestamp is not > 0)
            return Invalid(target, "Unverified: quote has no provider timestamp.");
        if (!TradingCalendar.IsRegularSessionOpen(nowUtc, target.Symbol))
            return Invalid(target, "OutOfSession: listed exchange is not in regular-session hours.");

        var providerAt = DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp.Value).UtcDateTime;
        if (providerAt > nowUtc.AddSeconds(2))
            return Invalid(target, "Unverified: provider timestamp is in the future.");
        if (!TradingCalendar.IsRegularSessionOpen(providerAt, target.Symbol))
            return Invalid(target, "Unverified: provider timestamp is outside the listed regular session.");

        var exchangeDate = TradingCalendar.TorontoDate(nowUtc);
        if (TradingCalendar.TorontoDate(providerAt) != exchangeDate)
            return Invalid(target, "Stale: provider quote is not from the current listed exchange session.");

        var age = Math.Max(0, (int)(nowUtc - providerAt).TotalSeconds);
        var maxAge = TimeSpan.FromMinutes(options.MaxQuoteAgeMinutes);
        var feedClass = SwingAlerts.SwingPriceAlertService.FeedClassOf(target.Symbol);
        var delay = TimeSpan.FromMinutes(
            config.GetValue($"{SwingAlerts.SwingPriceAlertService.FeedDelayAllowanceKey}:{feedClass}", 0));
        var window = TimeSpan.FromMinutes(
            config.GetValue(SwingAlerts.SwingPriceAlertService.ProgressionWindowKey,
                SwingAlerts.SwingPriceAlertService.DefaultProgressionWindowMinutes));

        var observation = await db.SwingQuoteObservations.SingleOrDefaultAsync(
            o => o.Symbol == target.Symbol, ct);
        var backwards = false;
        if (observation is null)
        {
            observation = new SwingQuoteObservation
            {
                Symbol = target.Symbol,
                LastProviderTimestampUtc = providerAt,
            };
            db.SwingQuoteObservations.Add(observation);
        }
        else if (providerAt > observation.LastProviderTimestampUtc)
        {
            observation.LastProviderTimestampUtc = providerAt;
            observation.LastAdvancedAtUtc = nowUtc;
        }
        else if (providerAt < observation.LastProviderTimestampUtc)
        {
            backwards = true;
        }

        observation.LastObservedAtUtc = nowUtc;
        observation.Samples++;
        observation.AgeSumSeconds += age;
        observation.LastAgeSeconds = age;
        observation.MaxAgeSeconds = Math.Max(observation.MaxAgeSeconds, age);
        await db.SaveChangesAsync(ct);

        var elapsed = TimeSpan.FromSeconds(age);
        var allowed = maxAge + delay;
        if (elapsed > allowed)
            return Invalid(target, $"Stale: quote is {elapsed.TotalMinutes:0.#} min old (limit {allowed.TotalMinutes:0.#} min).",
                quote.CurrentPrice, providerAt, age);
        if (elapsed <= maxAge)
            return Valid(quote, providerAt, age);
        if (backwards)
            return Invalid(target, "Unverified: provider timestamp went backwards.", quote.CurrentPrice, providerAt, age);
        if (observation.LastAdvancedAtUtc is null)
            return Invalid(target, "Unverified: delayed-quote progression is not yet confirmed.",
                quote.CurrentPrice, providerAt, age);
        if (nowUtc - observation.LastAdvancedAtUtc.Value > window)
            return Invalid(target, "Unchanged: provider timestamp is not advancing.", quote.CurrentPrice, providerAt, age);

        return Valid(quote, providerAt, age);
    }

    private static TradingDecisionQuoteValidation Valid(StockQuote quote, DateTime providerAt, int age) =>
        new(true, null, quote.CurrentPrice,
            TradingCurrency.Resolve(quote.Symbol, quote.Currency).Code, providerAt, age);

    private static TradingDecisionQuoteValidation Invalid(
        TradingDecisionMonitorTarget target, string reason, decimal price = 0m,
        DateTime providerAt = default, int age = 0)
    {
        return new(false, reason, price, target.Currency, providerAt, age);
    }
}
