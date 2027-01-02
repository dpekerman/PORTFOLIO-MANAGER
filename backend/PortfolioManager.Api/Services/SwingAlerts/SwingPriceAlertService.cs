using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Api.Services.SwingAlerts;

public sealed record SwingAlertCheckResult(
    int PositionsMonitored, int UsableQuotes, int AlertsRaised, int DeliveryFailures, IReadOnlyList<string> Unusable,
    IReadOnlyList<string>? QuoteAges = null)
{
    public string Status => PositionsMonitored == 0 || UsableQuotes == PositionsMonitored ? SwingCheckStatuses.Healthy
        : UsableQuotes == 0 ? SwingCheckStatuses.QuotesUnavailable : SwingCheckStatuses.Degraded;
}

public sealed record SwingEodReminderResult(int PositionsMonitored, int UsableQuotes, int RemindersSent, int DeliveryFailures);

public sealed record SwingAlertTestResult(int Sent, int Failed, string? Error);

public interface ISwingPriceAlertService
{
    /// <summary>Admin test: sends a sample STOP, TARGET and EOD-reminder email (ticker TEST.TO, fixed sample prices). Touches no positions, quotes or alert rows.</summary>
    Task<SwingAlertTestResult> SendSampleAlertsAsync(CancellationToken ct = default);

    /// <summary>Symbols with an active Swing STOP/TARGET level, used to share one quote batch with PM-009.</summary>
    Task<IReadOnlyList<string>> GetMonitoredSymbolsAsync(string ownerId, CancellationToken ct = default);

    /// <summary>One intraday check: fresh listing quotes, threshold crossings, immediate alerts, delivery retries.</summary>
    Task<SwingAlertCheckResult> RunIntradayAsync(string ownerId, CancellationToken ct = default);

    /// <summary>One intraday check using the quote batch already acquired by the shared scheduler coordinator.</summary>
    Task<SwingAlertCheckResult> RunIntradayAsync(
        string ownerId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct = default);

    /// <summary>EOD step: recovery verification and at most one reminder per session for each unresolved breach. Call only after a complete EOD evaluation.</summary>
    Task<SwingEodReminderResult> RunEodRemindersAsync(string ownerId, CancellationToken ct = default);
}

/// <summary>
/// STOP/TARGET price alerts for open Swing positions. It reuses <see cref="IOpenRiskReader"/> (plans, broker stops, episodes,
/// evidence rules), the market data provider and the email path; it adds no decision logic. A price alert is an observation only.
/// </summary>
public sealed class SwingPriceAlertService(
    AppDbContext db,
    IOpenRiskReader reader,
    IMarketDataProvider market,
    ISwingAlertMailer mailer,
    IConfiguration config,
    TimeProvider clock,
    ILogger<SwingPriceAlertService> logger) : ISwingPriceAlertService
{
    public const int MaxDeliveryAttempts = 5;
    public static readonly TimeSpan PendingStaleAfter = TimeSpan.FromMinutes(5);

    public const string MaxQuoteAgeKey = "SwingAlerts:MaxQuoteAgeMinutes";
    public const string FeedDelayAllowanceKey = "SwingAlerts:FeedDelayAllowanceMinutes";   // + ":Tsx" | ":Us" | ":Cdr"
    public const string ProgressionWindowKey = "SwingAlerts:ProgressionWindowMinutes";
    public const int DefaultMaxQuoteAgeMinutes = 10;
    public const int DefaultProgressionWindowMinutes = 15;

    /// <summary>Feed class of a traded listing: CAD-denominated CDRs (.NE) and TSX listings have their own feed-delay allowance.</summary>
    public static string FeedClassOf(string symbol)
    {
        var s = symbol.Trim().ToUpperInvariant();
        if (s.EndsWith(".NE", StringComparison.Ordinal)) return "Cdr";
        return TradingCalendar.ExchangeFor(s) == MarketExchange.Tsx ? "Tsx" : "Us";
    }

    private sealed record Level(string Kind, string Source, decimal Price, string? DeclaredCurrency)
    {
        public bool IsBreachedBy(decimal price) => Kind == SwingAlertKinds.Target ? price >= Price : price <= Price;
    }

    private sealed record Observed(OpenRiskPosition Position, IReadOnlyList<Level> Levels, bool Usable, string Reason,
        decimal Price, DateTime QuoteTimestampUtc, DateTime SessionDate, string Currency, int? AgeSeconds = null)
    {
        public string Account => Position.Position.Account;
        public string Symbol => Position.Position.Symbol;
        public Guid? EpisodeId => Position.Position.EpisodeId;
    }

    public async Task<SwingAlertTestResult> SendSampleAlertsAsync(CancellationToken ct = default)
    {
        const string symbol = "TEST.TO";
        var samples = new[]
        {
            (SwingAlertEmailFormatter.Subject(SwingAlertKinds.Stop, symbol, false), SwingAlertEmailFormatter.Body(SwingAlertKinds.Stop, symbol, "CAD", 46.50m, 46.30m)),
            (SwingAlertEmailFormatter.Subject(SwingAlertKinds.Target, symbol, false), SwingAlertEmailFormatter.Body(SwingAlertKinds.Target, symbol, "CAD", 60.00m, 60.25m)),
            (SwingAlertEmailFormatter.Subject(SwingAlertKinds.Stop, symbol, true), SwingAlertEmailFormatter.Body(SwingAlertKinds.Stop, symbol, "CAD", 46.50m, 46.20m)),
        };
        int sent = 0, failed = 0;
        string? error = null;
        foreach (var (subject, body) in samples)
        {
            var (ok, message) = await SendSafelyAsync(subject, body, ct);
            if (ok) sent++; else { failed++; error ??= message; }
        }
        return new SwingAlertTestResult(sent, failed, error);
    }

    public async Task<IReadOnlyList<string>> GetMonitoredSymbolsAsync(
        string ownerId, CancellationToken ct = default)
    {
        var first = await reader.ReadAsync(
            new RiskScope(ownerId, false),
            new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase), ct);
        return first.Positions
            .Where(p => p.Position.SwingQuantity > 0 && LevelsOf(p).Count > 0)
            .Select(p => p.Position.Symbol)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public Task<SwingAlertCheckResult> RunIntradayAsync(string ownerId, CancellationToken ct = default) =>
        ExecuteIntradayAsync(ownerId, null, ct);

    public Task<SwingAlertCheckResult> RunIntradayAsync(
        string ownerId, IReadOnlyDictionary<string, StockQuote> quotes, CancellationToken ct = default) =>
        ExecuteIntradayAsync(ownerId, quotes, ct);

    private async Task<SwingAlertCheckResult> ExecuteIntradayAsync(
        string ownerId, IReadOnlyDictionary<string, StockQuote>? suppliedQuotes, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var observed = await ObserveAsync(ownerId, requireLive: true, suppliedQuotes, ct);
        var alerts = await db.SwingPriceAlerts.Where(a => a.OwnerUserId == ownerId).ToListAsync(ct);

        await ReconcileAsync(ownerId, observed, alerts, now, ct);

        var monitored = observed.Where(o => o.Levels.Count > 0).ToList();
        var raised = 0;
        var failures = 0;
        var toDeliver = new List<SwingPriceAlert>();

        foreach (var o in monitored.Where(o => o.Usable))
        {
            foreach (var level in o.Levels.Where(l => l.IsBreachedBy(o.Price)))
            {
                var group = Group(alerts, o, level);
                var latest = group.OrderByDescending(a => a.BreachSequence).FirstOrDefault();
                if (latest is not null && latest.RecoveryVerifiedAtUtc is null) continue; // already alerted (or acted on); retries handled below
                var created = await TryCreateAsync(ownerId, o, level, (latest?.BreachSequence ?? 0) + 1, now, ct);
                if (created is null) continue;
                alerts.Add(created);
                toDeliver.Add(created);
                raised++;
            }
        }

        foreach (var retry in alerts.Where(a => a.Status == SwingAlertStatuses.Active && NeedsDelivery(a, now) && !toDeliver.Contains(a)))
            toDeliver.Add(retry);

        foreach (var alert in toDeliver)
            if (!await DeliverAsync(alert, eodReminder: false, ct)) failures++;

        var unusable = monitored.Where(o => !o.Usable).Select(o => $"{o.Symbol}: {o.Reason}").ToList();
        var ages = monitored.Where(o => o.AgeSeconds is not null).Select(o => $"{o.Symbol}={o.AgeSeconds}s").ToList();
        return new SwingAlertCheckResult(monitored.Count, monitored.Count(o => o.Usable), raised, failures, unusable, ages);
    }

    public async Task<SwingEodReminderResult> RunEodRemindersAsync(string ownerId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var observed = await ObserveAsync(ownerId, requireLive: false, null, ct);
        var alerts = await db.SwingPriceAlerts.Where(a => a.OwnerUserId == ownerId).ToListAsync(ct);

        await ReconcileAsync(ownerId, observed, alerts, now, ct);

        var monitored = observed.Where(o => o.Levels.Count > 0).ToList();
        var sent = 0;
        var failures = 0;

        foreach (var o in monitored.Where(o => o.Usable))
        {
            foreach (var alert in alerts.Where(a => Matches(a, o)).ToList())
            {
                var level = o.Levels.FirstOrDefault(l => l.Kind == alert.Kind && l.Price == alert.LevelPrice);
                if (level is null) continue;

                if (!level.IsBreachedBy(o.Price))
                {
                    // Verified recovery on a valid price: unresolved alerts close, and the next breach re-arms.
                    alert.RecoveryVerifiedAtUtc ??= now;
                    if (alert.Status == SwingAlertStatuses.Active) Resolve(alert, SwingAlertResolutions.Recovered, now);
                    continue;
                }

                if (alert.Status != SwingAlertStatuses.Active) continue;
                if (alert.EodReminderSession == o.SessionDate)
                {
                    if (alert.EodReminderState == SwingAlertDeliveryStates.Sent || alert.EodReminderAttempts >= MaxDeliveryAttempts) continue;
                }
                else
                {
                    alert.EodReminderSession = o.SessionDate;
                    alert.EodReminderState = SwingAlertDeliveryStates.Pending;
                    alert.EodReminderAttempts = 0;
                }

                if (await DeliverEodReminderAsync(alert, o.Price, ct)) sent++; else failures++;
            }
        }

        await db.SaveChangesAsync(ct);
        return new SwingEodReminderResult(monitored.Count, monitored.Count(o => o.Usable), sent, failures);
    }

    // ── Observation ─────────────────────────────────────────────────────────────────────────────

    private async Task<IReadOnlyList<Observed>> ObserveAsync(
        string ownerId, bool requireLive, IReadOnlyDictionary<string, StockQuote>? suppliedQuotes,
        CancellationToken ct)
    {
        var scope = new RiskScope(ownerId, false);
        var first = await reader.ReadAsync(scope, new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase), ct);
        var symbols = first.Positions.Where(p => p.Position.SwingQuantity > 0).Select(p => p.Position.Symbol)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (symbols.Count == 0) return [];

        Dictionary<string, StockQuote> quotes;
        if (suppliedQuotes is not null)
        {
            quotes = new Dictionary<string, StockQuote>(suppliedQuotes, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            try
            {
                quotes = await market.GetBatchQuotesAsync(symbols, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "[SwingAlerts] Fresh quote request failed; no threshold can be evaluated this check.");
                quotes = new Dictionary<string, StockQuote>(StringComparer.OrdinalIgnoreCase);
            }
        }

        var snapshot = await reader.ReadAsync(scope, quotes, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var tracked = requireLive
            ? await db.SwingQuoteObservations.Where(o => symbols.Contains(o.Symbol)).ToDictionaryAsync(o => o.Symbol, StringComparer.OrdinalIgnoreCase, ct)
            : new Dictionary<string, SwingQuoteObservation>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Observed>();
        foreach (var rp in snapshot.Positions.Where(p => p.Position.SwingQuantity > 0))
        {
            var levels = LevelsOf(rp);
            var symbol = rp.Position.Symbol;
            var evidence = rp.Evidence;
            if (!requireLive && !evidence.IsUsable && rp.Quote is not null)
                evidence = SessionCloseEvidence(rp.Quote, symbol, now) ?? evidence;
            string? reason = null;
            if (rp.Quote is null) reason = "Unavailable: no quote returned by the provider";
            else if (!TradingCurrency.IsListingQuote(symbol, rp.Quote)) reason = "Mismatch: quote is not for the traded listing";
            else if (!evidence.IsUsable) reason = $"Stale: {evidence.Basis} - {evidence.Source}";
            else if (requireLive && evidence.Basis != PriceBases.Live) reason = $"Stale: not a live regular-session quote ({evidence.Basis})";
            else if (evidence.SessionDate is null || evidence.AsOfUtc is null) reason = "Unverified: quote has no provider timestamp";

            var currency = TradingCurrency.Resolve(symbol, rp.Quote?.Currency).Code;
            if (reason is null && levels.Any(l => !string.IsNullOrWhiteSpace(l.DeclaredCurrency)
                    && !string.Equals(l.DeclaredCurrency, currency, StringComparison.OrdinalIgnoreCase)))
                reason = $"Mismatch: level currency differs from {currency} listing";

            int? ageSeconds = null;
            if (requireLive && reason is null && levels.Count > 0)
            {
                ageSeconds = (int)Math.Max(0, (now - evidence.AsOfUtc!.Value).TotalSeconds);
                reason = CheckFreshness(symbol, evidence.AsOfUtc.Value, ageSeconds.Value, now, tracked);
            }

            result.Add(new Observed(rp, levels, reason is null, reason ?? string.Empty, evidence.Price ?? 0m,
                evidence.AsOfUtc ?? default, evidence.SessionDate?.ToDateTime(TimeOnly.MinValue) ?? default, currency, ageSeconds));
        }
        if (requireLive) await db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>
    /// Live-quote freshness for alerts. Limit = configured max age + the explicitly configured, verified feed-delay allowance of
    /// the listing's feed class (default 0: no delay is assumed). A quote older than the max age is trusted only while its provider
    /// timestamp has been observed ADVANCING across checks (persisted), so a frozen quote is never mistaken for a delayed one.
    /// Also records the actual quote age for latency reporting. Returns a reason when the quote must not be used.
    /// </summary>
    private string? CheckFreshness(string symbol, DateTime providerTime, int ageSeconds, DateTime now,
        Dictionary<string, SwingQuoteObservation> tracked)
    {
        var maxAge = TimeSpan.FromMinutes(config.GetValue(MaxQuoteAgeKey, DefaultMaxQuoteAgeMinutes));
        var allowance = TimeSpan.FromMinutes(config.GetValue($"{FeedDelayAllowanceKey}:{FeedClassOf(symbol)}", 0));
        var window = TimeSpan.FromMinutes(config.GetValue(ProgressionWindowKey, DefaultProgressionWindowMinutes));

        var backwards = false;
        if (!tracked.TryGetValue(symbol, out var obs))
        {
            obs = new SwingQuoteObservation { Symbol = symbol, LastProviderTimestampUtc = providerTime };
            tracked[symbol] = obs;
            db.SwingQuoteObservations.Add(obs);
        }
        else if (providerTime > obs.LastProviderTimestampUtc)
        {
            obs.LastProviderTimestampUtc = providerTime;
            obs.LastAdvancedAtUtc = now;
        }
        else if (providerTime < obs.LastProviderTimestampUtc)
        {
            backwards = true;
        }
        obs.LastObservedAtUtc = now;
        obs.Samples++;
        obs.AgeSumSeconds += ageSeconds;
        obs.LastAgeSeconds = ageSeconds;
        obs.MaxAgeSeconds = Math.Max(obs.MaxAgeSeconds, ageSeconds);

        var age = TimeSpan.FromSeconds(ageSeconds);
        var limit = maxAge + allowance;
        if (age > limit) return $"Stale: quote is {age.TotalMinutes:0.#} min old (limit {limit.TotalMinutes:0.#} min)";
        if (age <= maxAge) return null;
        // Relying on the delay allowance: require observed progression.
        if (backwards) return "Unverified: provider timestamp went backwards";
        if (obs.LastAdvancedAtUtc is null) return "Unverified: delayed-quote progression not yet confirmed";
        if (now - obs.LastAdvancedAtUtc.Value > window) return "Unchanged: provider timestamp is not advancing";
        return null;
    }

    /// <summary>
    /// The shared evidence rule accepts a session close only after a 2-hour pipeline grace (18:00 ET), which is later than the
    /// EOD automation runs. For a reminder, a provider-timestamped regular-session close of the latest CLOSED session is itself
    /// the official close, so it is accepted without the grace. Everything else (future, missing or wrong-session timestamps) stays rejected.
    /// </summary>
    private static PriceEvidence? SessionCloseEvidence(StockQuote quote, string symbol, DateTime utcNow)
    {
        if (quote.CurrentPrice <= 0m || quote.SourcePriceTimestamp is not > 0) return null;
        var state = (quote.MarketState ?? string.Empty).ToUpperInvariant();
        if (state is not ("CLOSED" or "POST" or "POSTPOST" or "PRE" or "PREPRE")) return null;
        var source = DateTimeOffset.FromUnixTimeSeconds(quote.SourcePriceTimestamp.Value).UtcDateTime;
        if (source > utcNow) return null;
        var exchange = TradingCalendar.ExchangeFor(symbol);
        var session = TradingCalendar.TorontoDate(source);
        if (session != TradingCalendar.LastClosedSession(utcNow, exchange)) return null;
        if (TimeOnly.FromDateTime(TradingCalendar.TorontoNow(source)) < TradingCalendar.CloseTime(session, exchange)) return null;
        return new PriceEvidence(quote.CurrentPrice, source, session, PriceBases.Eod, "provider regular-session close");
    }

    /// <summary>Planned/broker stops collapse by price (one effective event); the target is its own level.</summary>
    private static List<Level> LevelsOf(OpenRiskPosition rp)
    {
        var levels = new List<Level>();
        var stops = new Dictionary<decimal, Level>();
        if (rp.PlanCurrent && rp.Plan?.PlannedStopPrice is > 0m)
        {
            var p = Math.Round(rp.Plan.PlannedStopPrice.Value, 4);
            stops[p] = new Level(SwingAlertKinds.Stop, SwingAlertLevelSources.Planned, p, rp.Plan.Currency);
        }
        foreach (var s in rp.ActiveStops.Where(s => s.TriggerPrice > 0m))
        {
            var p = Math.Round(s.TriggerPrice, 4);
            stops[p] = new Level(SwingAlertKinds.Stop, SwingAlertLevelSources.Broker, p, s.Currency);
        }
        levels.AddRange(stops.Values);
        if (rp.PlanCurrent && rp.Plan?.TargetPrice is > 0m)
            levels.Add(new Level(SwingAlertKinds.Target, SwingAlertLevelSources.Target, Math.Round(rp.Plan.TargetPrice.Value, 4), rp.Plan.Currency));
        return levels;
    }

    // ── Lifecycle ───────────────────────────────────────────────────────────────────────────────

    private static bool Matches(SwingPriceAlert a, Observed o) =>
        a.Account == o.Account && string.Equals(a.Symbol, o.Symbol, StringComparison.OrdinalIgnoreCase) && a.TradeEpisodeId == o.EpisodeId;

    private static List<SwingPriceAlert> Group(IEnumerable<SwingPriceAlert> alerts, Observed o, Level level) =>
        alerts.Where(a => Matches(a, o) && a.Kind == level.Kind && a.LevelPrice == level.Price).ToList();

    private static void Resolve(SwingPriceAlert a, string reason, DateTime now)
    {
        a.Status = SwingAlertStatuses.Resolved;
        a.ResolutionReason = reason;
        a.ResolvedAtUtc = now;
    }

    /// <summary>
    /// Closes active alerts that no longer apply: a changed or removed level, a closed or replaced episode, or a recorded
    /// SELL/TRIM/CLOSE on the same episode after the alert (the only reliable action signal; a viewed email is not an action).
    /// </summary>
    private async Task ReconcileAsync(string ownerId, IReadOnlyList<Observed> observed, List<SwingPriceAlert> alerts, DateTime now, CancellationToken ct)
    {
        foreach (var a in alerts.Where(x => x.Status == SwingAlertStatuses.Active))
        {
            var position = observed.FirstOrDefault(o => Matches(a, o));
            if (position is null) { Resolve(a, SwingAlertResolutions.Closed, now); continue; }
            if (!position.Levels.Any(l => l.Kind == a.Kind && l.Price == a.LevelPrice)) { Resolve(a, SwingAlertResolutions.LevelChanged, now); continue; }
            if (await HasRecordedActionAsync(ownerId, a, ct)) Resolve(a, SwingAlertResolutions.Action, now);
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> HasRecordedActionAsync(string ownerId, SwingPriceAlert alert, CancellationToken ct)
    {
        // Ambiguous history (no persisted episode) is never guessed at: no action is assumed.
        if (alert.TradeEpisodeId is null) return false;
        var since = alert.SessionDate.Date;
        return await db.PortfolioItems.AsNoTracking().AnyAsync(i =>
            (i.UserId == ownerId || i.UserId == null) && i.TradeEpisodeId == alert.TradeEpisodeId
            && i.TransactionType == "CLOSE" && i.CloseDate != null && i.CloseDate >= since, ct);
    }

    private static string KeyOf(string ownerId, Observed o, Level level, int sequence)
    {
        var raw = string.Join('|', ownerId, o.Account, o.Symbol.ToUpperInvariant(), o.EpisodeId?.ToString("N") ?? "none",
            level.Kind, level.Price.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture), sequence);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private async Task<SwingPriceAlert?> TryCreateAsync(string ownerId, Observed o, Level level, int sequence, DateTime now, CancellationToken ct)
    {
        var alert = new SwingPriceAlert
        {
            OwnerUserId = ownerId,
            Account = o.Account,
            Symbol = o.Symbol,
            TradeEpisodeId = o.EpisodeId,
            Kind = level.Kind,
            LevelSource = level.Source,
            LevelPrice = level.Price,
            Currency = o.Currency,
            BreachSequence = sequence,
            IdempotencyKey = KeyOf(ownerId, o, level, sequence),
            TriggerObservedPrice = o.Price,
            QuoteTimestampUtc = o.QuoteTimestampUtc,
            SessionDate = o.SessionDate,
            CreatedAtUtc = now,
        };
        db.SwingPriceAlerts.Add(alert);
        try
        {
            await db.SaveChangesAsync(ct);
            return alert;
        }
        catch (DbUpdateException ex)
        {
            // Another run already recorded this exact breach.
            logger.LogInformation(ex, "[SwingAlerts] Alert {Symbol} {Kind} {Level} already recorded; skipping.", o.Symbol, level.Kind, level.Price);
            db.Entry(alert).State = EntityState.Detached;
            return null;
        }
    }

    // ── Delivery ────────────────────────────────────────────────────────────────────────────────

    private static bool NeedsDelivery(SwingPriceAlert a, DateTime now) =>
        a.DeliveryState != SwingAlertDeliveryStates.Sent && a.AttemptCount < MaxDeliveryAttempts
        && (a.DeliveryState != SwingAlertDeliveryStates.Pending || a.LastAttemptUtc is null || now - a.LastAttemptUtc.Value >= PendingStaleAfter);

    /// <summary>The attempt is persisted BEFORE dispatch; Sent is recorded only after SMTP accepted the message.</summary>
    private async Task<bool> DeliverAsync(SwingPriceAlert alert, bool eodReminder, CancellationToken ct)
    {
        alert.AttemptCount++;
        alert.LastAttemptUtc = clock.GetUtcNow().UtcDateTime;
        alert.DeliveryState = SwingAlertDeliveryStates.Pending;
        await db.SaveChangesAsync(ct);

        var subject = SwingAlertEmailFormatter.Subject(alert.Kind, alert.Symbol, eodReminder);
        var body = SwingAlertEmailFormatter.Body(alert.Kind, alert.Symbol, alert.Currency, alert.LevelPrice, alert.TriggerObservedPrice);
        var (ok, message) = await SendSafelyAsync(subject, body, ct);
        alert.DeliveryState = ok ? SwingAlertDeliveryStates.Sent : SwingAlertDeliveryStates.RetryRequired;
        alert.SentAtUtc = ok ? clock.GetUtcNow().UtcDateTime : alert.SentAtUtc;
        alert.LastError = ok ? null : Truncate(message);
        await db.SaveChangesAsync(CancellationToken.None);
        return ok;
    }

    private async Task<bool> DeliverEodReminderAsync(SwingPriceAlert alert, decimal eodPrice, CancellationToken ct)
    {
        alert.EodReminderAttempts++;
        alert.EodReminderState = SwingAlertDeliveryStates.Pending;
        await db.SaveChangesAsync(ct);

        var subject = SwingAlertEmailFormatter.Subject(alert.Kind, alert.Symbol, eodReminder: true);
        var body = SwingAlertEmailFormatter.Body(alert.Kind, alert.Symbol, alert.Currency, alert.LevelPrice, eodPrice);
        var (ok, message) = await SendSafelyAsync(subject, body, ct);
        alert.EodReminderState = ok ? SwingAlertDeliveryStates.Sent : SwingAlertDeliveryStates.RetryRequired;
        alert.EodReminderSentAtUtc = ok ? clock.GetUtcNow().UtcDateTime : alert.EodReminderSentAtUtc;
        alert.LastError = ok ? null : Truncate(message);
        await db.SaveChangesAsync(CancellationToken.None);
        return ok;
    }

    private async Task<(bool Ok, string Message)> SendSafelyAsync(string subject, string body, CancellationToken ct)
    {
        try
        {
            return await mailer.SendAsync(subject, body, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "[SwingAlerts] Mailer threw while sending '{Subject}'.", subject);
            return (false, ex.Message);
        }
    }

    private static string Truncate(string s) => s.Length <= 500 ? s : s[..500];
}
