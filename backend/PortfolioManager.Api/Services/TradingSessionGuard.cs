namespace PortfolioManager.Api.Services;

/// <summary>
/// Whether "today" (Eastern Time) is a trading day on the TSX or the NYSE. The exchange calendar decides which markets
/// should be open; each open market's reference index confirms a session actually happened (an unannounced closure leaves
/// its latest bar behind). A holiday in one country never hides the other country's session.
/// </summary>
public interface ITradingSessionGuard
{
    Task<bool> IsTodayATradingDayAsync(CancellationToken ct = default);

    /// <summary>Returns the actual date of the latest completed daily bar (Eastern Time) on either exchange, regardless
    /// of what "today" currently is — safe to call from any timezone/time-of-day.</summary>
    Task<DateOnly?> GetLatestTradingDateAsync(CancellationToken ct = default);
}

public sealed class TradingSessionGuard(
    IMarketDataProvider marketData,
    ILogger<TradingSessionGuard> logger,
    TimeProvider? clock = null) : ITradingSessionGuard
{
    /// <summary>Always-available Yahoo index symbols, already used by the market index strip.</summary>
    private static readonly (MarketExchange Exchange, string Symbol)[] References =
        [(MarketExchange.Nyse, "^GSPC"), (MarketExchange.Tsx, "^GSPTSE")];

    public async Task<bool> IsTodayATradingDayAsync(CancellationToken ct = default)
    {
        var tz = MarketHoursGate.GetEasternTimeZone();
        if (tz is null)
        {
            logger.LogWarning("[TradingSessionGuard] Eastern time zone unavailable; failing open (treating as a trading day).");
            return true;
        }
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var todayEt = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz));

        foreach (var (exchange, symbol) in References)
        {
            if (!TradingCalendar.IsTradingDay(todayEt, exchange)) continue;
            var latestBarDate = await LatestBarDateAsync(symbol, ct);
            if (latestBarDate is null || latestBarDate == todayEt) return true;
        }
        return false;
    }

    public async Task<DateOnly?> GetLatestTradingDateAsync(CancellationToken ct = default)
    {
        DateOnly? latest = null;
        foreach (var (_, symbol) in References)
            if (await LatestBarDateAsync(symbol, ct) is { } date && (latest is null || date > latest))
                latest = date;
        return latest;
    }

    private async Task<DateOnly?> LatestBarDateAsync(string symbol, CancellationToken ct)
    {
        var closes = await marketData.GetDailyClosesAsync(symbol, ct);
        if (closes is null || closes.Count == 0)
        {
            logger.LogWarning("[TradingSessionGuard] No daily closes returned for {Symbol}; cannot determine latest trading date.", symbol);
            return null;
        }
        return closes[^1].Date;
    }
}
