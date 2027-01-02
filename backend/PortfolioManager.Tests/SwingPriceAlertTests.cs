using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PortfolioManager.Api.Controllers;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Risk;
using PortfolioManager.Api.Services.SwingAlerts;

namespace PortfolioManager.Tests;

/// <summary>
/// Backlog #12: Swing STOP/TARGET price alerts, EOD reminders, scheduler runner/endpoint guards and RSI Awaiting-email suppression.
/// All quotes, the clock, SMTP delivery and scheduling are fakes; nothing sends mail or touches the market. One class on purpose:
/// the runner's single-run lock is process-wide, so these tests must not run in parallel with each other.
/// </summary>
public class SwingPriceAlertTests
{
    private const string Owner = "u1";
    private const string Acct = "Corp_TD";
    private static readonly DateTime MondayIntraday = new(2026, 12, 14, 16, 0, 0, DateTimeKind.Utc);   // 11:00 ET
    private static readonly DateTime MondayClose = new(2026, 12, 14, 21, 0, 0, DateTimeKind.Utc);      // 16:00 ET close
    private static readonly DateTime MondayEod = new(2026, 12, 14, 21, 45, 0, DateTimeKind.Utc);       // 16:45 ET automation
    private static readonly DateTime TuesdayIntraday = MondayIntraday.AddDays(1);
    private static readonly DateTime TuesdayClose = MondayClose.AddDays(1);
    private static readonly DateTime TuesdayEod = MondayEod.AddDays(1);

    // ── Fakes ───────────────────────────────────────────────────────────────────────────────────

    private sealed class TestClock(DateTime utc) : TimeProvider
    {
        public DateTime Utc { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Utc, DateTimeKind.Utc));
    }

    private sealed class FakeMailer : ISwingAlertMailer
    {
        public List<(string Subject, string Body)> Sent { get; } = [];
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public Action? OnSend { get; set; }
        public Task<(bool Success, string Message)> SendAsync(string subject, string textBody, CancellationToken ct = default)
        {
            Calls++;
            OnSend?.Invoke();
            if (Fail) return Task.FromResult((false, "smtp down"));
            Sent.Add((subject, textBody));
            return Task.FromResult((true, "ok"));
        }
    }

    private sealed class FakeMarket : IMarketDataProvider
    {
        public Dictionary<string, StockQuote> Quotes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Throw { get; set; }
        public Task? Gate { get; set; }
        public int Requests { get; private set; }

        public async Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default)
        {
            Requests++;
            if (Gate is not null) await Gate;
            if (Throw) throw new HttpRequestException("provider down");
            return symbols.Where(Quotes.ContainsKey).ToDictionary(s => s, s => Quotes[s], StringComparer.OrdinalIgnoreCase);
        }

        public Task<StockQuote?> GetQuoteAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MarketDailyClose>?> GetDailyClosesAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(string sector, string industry)> GetSectorAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SymbolSearchResult>> SearchSymbolAsync(string query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetAnalystTargetsAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<FundamentalsSnapshot?> GetFundamentalsAsync(string symbol, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, DateTime>> GetEarningsDatesAsync(IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Dictionary<string, decimal>> GetHistoricalClosingPricesAsync(string dateStr, IEnumerable<string> symbols, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeOwner(string? id = Owner) : IAutomationOwnerResolver
    {
        public Task<string?> ResolveOwnerIdAsync(CancellationToken ct = default) => Task.FromResult(id);
    }

    private sealed class FakeOps : IAutomationRunNotificationService
    {
        public List<string> Keys { get; } = [];
        public Task SendRunSummaryAsync(AutomationRunLog run, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendOperationSummaryAsync(string operationKey, string action, string subject, string htmlBody, CancellationToken ct = default)
        {
            Keys.Add(operationKey);
            return Task.CompletedTask;
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"swing-alerts-{Guid.NewGuid():N}.db");
        public TestClock Clock { get; } = new(MondayIntraday);
        public FakeMarket Market { get; } = new();
        public FakeMailer Mailer { get; } = new();
        public FakeOps Ops { get; } = new();

        public Harness()
        {
            using var db = NewDb();
            db.Database.EnsureCreated();
        }

        public AppDbContext NewDb()
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite($"Data Source={_path};Pooling=False").Options);
            Pm033RiskTests.SimulateRowVersions(db);
            return db;
        }

        public Dictionary<string, string?> Settings { get; } = new();
        public IConfiguration Config => new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();

        public SwingPriceAlertService Service(AppDbContext db) => new(db,
            new OpenRiskReader(db, new ConfigurationBuilder().Build(), Clock), Market, Mailer, Config, Clock, NullLogger<SwingPriceAlertService>.Instance);

        public SwingAlertCheckRunner Runner(AppDbContext db, bool enabled = true) => new(db, Service(db),
            new FakeOwner(), Ops,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [SwingAlertCheckRunner.EnabledConfigKey] = enabled.ToString() }).Build(),
            Clock, NullLogger<SwingAlertCheckRunner>.Instance);

        public Guid Seed(string symbol = "NVDA.TO", decimal? stop = 46.50m, decimal? target = null, string currency = "CAD", string account = Acct)
        {
            using var db = NewDb();
            var episode = Guid.NewGuid();
            var open = new DateTime(2026, 12, 1);
            db.TradeEpisodes.Add(new TradeEpisode { Id = episode, UserId = Owner, AccountType = account, Symbol = symbol, OpenDate = open });
            db.PortfolioItems.Add(new PortfolioItem
            {
                Symbol = symbol, CompanyName = symbol, Shares = 100, AverageCostBasis = 50m, AccountType = account, TransactionType = "OPEN",
                OpenDate = open, HoldingRole = "Swing", UserId = Owner, TradeEpisodeId = episode,
            });
            db.RiskPlans.Add(new RiskPlan
            {
                UserId = Owner, AccountType = account, Symbol = symbol, PlannedStopPrice = stop, TargetPrice = target,
                Currency = currency, TradeEpisodeId = episode, EpisodeOpenDate = open,
            });
            db.SaveChanges();
            return episode;
        }

        public void AddBrokerStop(Guid episode, decimal trigger, string symbol = "NVDA.TO", string currency = "CAD")
        {
            using var db = NewDb();
            db.BrokerStopRecords.Add(new BrokerStopRecord
            {
                UserId = Owner, AccountType = Acct, Symbol = symbol, TriggerPrice = trigger, Currency = currency,
                TradeEpisodeId = episode, EpisodeOpenDate = new DateTime(2026, 12, 1), CoveredQuantity = 100,
            });
            db.SaveChanges();
        }

        public void SetPlannedStop(Guid episode, decimal stop)
        {
            using var db = NewDb();
            db.RiskPlans.Single(p => p.TradeEpisodeId == episode).PlannedStopPrice = stop;
            db.SaveChanges();
        }

        /// <summary>Records a partial SELL the way the app does: a CLOSE row on the same episode (the open row keeps the remainder).</summary>
        public void RecordPartialSell(Guid episode, string symbol = "NVDA.TO", string closeDate = "2026-12-14")
        {
            using var db = NewDb();
            db.PortfolioItems.Add(new PortfolioItem
            {
                Symbol = symbol, CompanyName = symbol, Shares = 20, AverageCostBasis = 50m, AccountType = Acct, TransactionType = "CLOSE",
                OpenDate = new DateTime(2026, 12, 1), CloseDate = DateTime.Parse(closeDate), ClosingPrice = 46.2m,
                HoldingRole = "Swing", UserId = Owner, TradeEpisodeId = episode,
            });
            db.SaveChanges();
        }

        public void CloseAll(string symbol = "NVDA.TO")
        {
            using var db = NewDb();
            foreach (var lot in db.PortfolioItems.Where(i => i.Symbol == symbol && i.TransactionType == "OPEN"))
            {
                lot.TransactionType = "CLOSE";
                lot.CloseDate = new DateTime(2026, 12, 14);
            }
            db.SaveChanges();
        }

        public StockQuote Live(string symbol, decimal price, string? currency = "CAD", int ageSeconds = 60, bool providerTimestamp = true)
        {
            var q = new StockQuote
            {
                Symbol = symbol, CurrentPrice = price, MarketState = "REGULAR", Currency = currency,
                Timestamp = new DateTimeOffset(Clock.Utc).ToUnixTimeSeconds(),
                SourcePriceTimestamp = providerTimestamp ? new DateTimeOffset(Clock.Utc.AddSeconds(-ageSeconds)).ToUnixTimeSeconds() : null,
            };
            Market.Quotes[symbol] = q;
            return q;
        }

        public void Close(string symbol, decimal price, DateTime closeUtc, string currency = "CAD")
        {
            Market.Quotes[symbol] = new StockQuote
            {
                Symbol = symbol, CurrentPrice = price, MarketState = "CLOSED", Currency = currency,
                Timestamp = new DateTimeOffset(Clock.Utc).ToUnixTimeSeconds(),
                SourcePriceTimestamp = new DateTimeOffset(closeUtc).ToUnixTimeSeconds(),
            };
        }

        public async Task<SwingAlertCheckResult> Check(string? owner = null)
        {
            await using var db = NewDb();
            return await Service(db).RunIntradayAsync(owner ?? Owner);
        }

        public async Task<SwingEodReminderResult> Eod()
        {
            await using var db = NewDb();
            return await Service(db).RunEodRemindersAsync(Owner);
        }

        public List<SwingPriceAlert> Alerts()
        {
            using var db = NewDb();
            return db.SwingPriceAlerts.AsNoTracking().OrderBy(a => a.Id).ToList();
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(_path); } catch { /* best effort */ }
        }
    }

    // ── Crossings and message content ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Stop_alert_fires_at_the_exact_boundary_with_the_short_format()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.50m);

        var r = await h.Check();

        r.AlertsRaised.Should().Be(1);
        h.Mailer.Sent.Single().Subject.Should().Be("STOP ALERT! NVDA.TO");
        h.Mailer.Sent.Single().Body.Should().Be("NVDA.TO\r\n\r\nStop: C$46.50\r\n\r\nCurrent: C$46.50\r\n\r\nDifference vs Stop: 0.00%");
    }

    [Fact]
    public async Task Stop_difference_is_signed_percent_of_the_trigger()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.30m);

        await h.Check();

        h.Mailer.Sent.Single().Body.Should().Contain("Current: C$46.30").And.Contain("Difference vs Stop: -0.43%");
    }

    [Fact]
    public async Task Target_alert_fires_at_or_above_the_target_and_not_below()
    {
        using var h = new Harness();
        h.Seed(stop: null, target: 60m);
        h.Live("NVDA.TO", 59.99m);
        (await h.Check()).AlertsRaised.Should().Be(0);

        h.Live("NVDA.TO", 60.00m);
        (await h.Check()).AlertsRaised.Should().Be(1);

        h.Mailer.Sent.Single().Subject.Should().Be("TARGET ALERT! NVDA.TO");
        h.Mailer.Sent.Single().Body.Should().Contain("Target: C$60.00").And.Contain("Difference vs Target: 0.00%");
    }

    [Fact]
    public async Task Price_above_stop_sends_nothing()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.51m);

        var r = await h.Check();

        r.AlertsRaised.Should().Be(0);
        h.Mailer.Calls.Should().Be(0);
        r.Status.Should().Be(SwingCheckStatuses.Healthy);
    }

    [Fact]
    public async Task A_gap_through_the_level_between_polls_alerts_on_the_first_observation()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 48m);
        await h.Check();
        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 41m);

        (await h.Check()).AlertsRaised.Should().Be(1);
        h.Mailer.Sent.Single().Body.Should().Contain("Current: C$41.00");
    }

    // ── Deduplication, restart, concurrency ─────────────────────────────────────────────────────

    [Fact]
    public async Task Repeated_quotes_beyond_a_triggered_level_send_one_email()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        for (var i = 0; i < 4; i++)
        {
            h.Clock.Utc = MondayIntraday.AddMinutes(5 * i);
            h.Live("NVDA.TO", 46m - i);
            await h.Check();
        }

        h.Mailer.Sent.Should().HaveCount(1);
        h.Alerts().Should().HaveCount(1);
    }

    [Fact]
    public async Task Price_oscillation_around_the_level_does_not_rearm_within_the_session()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        foreach (var p in new[] { 46.3m, 46.8m, 46.2m, 47.0m, 46.1m })
        {
            h.Live("NVDA.TO", p);
            await h.Check();
        }

        h.Mailer.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task Persisted_state_survives_a_restart()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        // a "restarted" process: brand new context and service, same database
        h.Clock.Utc = MondayIntraday.AddMinutes(30);
        h.Live("NVDA.TO", 45.9m);
        var again = await h.Check();

        again.AlertsRaised.Should().Be(0);
        h.Mailer.Sent.Should().HaveCount(1);
    }

    [Fact]
    public async Task A_competing_run_that_records_the_same_breach_first_cannot_cause_a_duplicate_email()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);

        await using var db = h.NewDb();
        var raced = false;
        db.SavingChanges += (_, _) =>
        {
            if (raced || !db.ChangeTracker.Entries<SwingPriceAlert>().Any(e => e.State == EntityState.Added)) return;
            raced = true;
            var added = db.ChangeTracker.Entries<SwingPriceAlert>().Single(e => e.State == EntityState.Added).Entity;
            using var other = h.NewDb();
            other.SwingPriceAlerts.Add(new SwingPriceAlert
            {
                OwnerUserId = added.OwnerUserId, Account = added.Account, Symbol = added.Symbol, TradeEpisodeId = added.TradeEpisodeId,
                Kind = added.Kind, LevelSource = added.LevelSource, LevelPrice = added.LevelPrice, Currency = added.Currency,
                BreachSequence = added.BreachSequence, IdempotencyKey = added.IdempotencyKey, TriggerObservedPrice = added.TriggerObservedPrice,
                QuoteTimestampUtc = added.QuoteTimestampUtc, SessionDate = added.SessionDate, CreatedAtUtc = added.CreatedAtUtc,
                DeliveryState = SwingAlertDeliveryStates.Sent, AttemptCount = 1, SentAtUtc = added.CreatedAtUtc,
            });
            other.SaveChanges();
        };

        var r = await h.Service(db).RunIntradayAsync(Owner);

        raced.Should().BeTrue();
        r.AlertsRaised.Should().Be(0);
        h.Mailer.Calls.Should().Be(0, "the competing run owns this breach");
        h.Alerts().Should().HaveCount(1);
    }

    [Fact]
    public async Task Overlapping_scheduler_invocations_are_rejected_not_queued()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        var gate = new TaskCompletionSource();
        h.Market.Gate = gate.Task;

        await using var db1 = h.NewDb();
        await using var db2 = h.NewDb();
        var first = h.Runner(db1).RunIntradayAsync();
        var second = await h.Runner(db2).RunIntradayAsync();

        second.Outcome.Should().Be(SwingAlertRunOutcomes.AlreadyRunning);
        gate.SetResult();
        (await first).Outcome.Should().Be(SwingAlertRunOutcomes.Completed);
        h.Mailer.Sent.Should().HaveCount(1);
    }

    // ── Quote freshness and listing identity ────────────────────────────────────────────────────

    [Theory]
    [InlineData(40 * 60, true)]    // older than the shared 30-minute live window
    [InlineData(-120, true)]       // provider timestamp in the future
    [InlineData(60, false)]        // no provider timestamp at all
    public async Task Stale_future_or_untimestamped_quotes_never_alert_and_degrade_monitoring(int ageSeconds, bool withTimestamp)
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 40m, ageSeconds: ageSeconds, providerTimestamp: withTimestamp);

        var r = await h.Check();

        r.AlertsRaised.Should().Be(0);
        r.Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
        r.Unusable.Should().ContainSingle().Which.Should().StartWith("NVDA.TO");
        h.Mailer.Calls.Should().Be(0);
        h.Alerts().Should().BeEmpty();
    }

    [Fact]
    public async Task A_closed_market_quote_is_not_a_live_observation_intraday()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Close("NVDA.TO", 40m, MondayClose.AddDays(-3));

        var r = await h.Check();

        r.AlertsRaised.Should().Be(0);
        r.Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
    }

    [Fact]
    public async Task A_provider_failure_is_reported_as_unavailable_not_healthy_and_sends_nothing()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Market.Throw = true;

        var r = await h.Check();

        r.Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
        h.Mailer.Calls.Should().Be(0);
        (await h.Eod()).RemindersSent.Should().Be(0);
    }

    [Fact]
    public async Task Quote_for_a_different_listing_or_currency_is_rejected()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 40m, currency: "USD");   // a USD print for a TSX listing

        (await h.Check()).Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);

        var wrong = h.Live("NVDA.TO", 40m);
        wrong.Symbol = "NVDA";                      // quote is for a different listing
        (await h.Check()).Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
        h.Mailer.Calls.Should().Be(0);
    }

    [Fact]
    public async Task A_level_declared_in_another_currency_than_the_listing_is_not_evaluated()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m, currency: "USD");
        h.Live("NVDA.TO", 40m);

        (await h.Check()).Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
        h.Mailer.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("NVDA.TO", "CAD", "C$")]
    [InlineData("NVDA", "USD", "$")]
    [InlineData("NVDA.NE", "CAD", "C$")]   // CAD-denominated CDR is evaluated on its Canadian listing
    public async Task Currency_follows_the_traded_listing(string symbol, string currency, string prefix)
    {
        using var h = new Harness();
        h.Seed(symbol: symbol, stop: 46.50m, currency: currency);
        h.Live(symbol, 46m, currency);

        await h.Check();

        h.Mailer.Sent.Single().Body.Should().Contain($"Stop: {prefix}46.50").And.Contain($"Current: {prefix}46.00");
    }

    // ── Levels ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Planned_and_broker_stop_at_the_same_price_are_one_event()
    {
        using var h = new Harness();
        var ep = h.Seed(stop: 46.50m);
        h.AddBrokerStop(ep, 46.50m);
        h.Live("NVDA.TO", 46m);

        await h.Check();

        h.Mailer.Sent.Should().HaveCount(1);
        h.Alerts().Should().ContainSingle().Which.LevelSource.Should().Be(SwingAlertLevelSources.Broker);
    }

    [Fact]
    public async Task Distinct_planned_and_broker_levels_keep_separate_identities()
    {
        using var h = new Harness();
        var ep = h.Seed(stop: 46.50m);
        h.AddBrokerStop(ep, 46.00m);
        h.Live("NVDA.TO", 45.90m);

        await h.Check();
        await h.Check();

        h.Mailer.Sent.Should().HaveCount(2);
        h.Alerts().Select(a => a.LevelPrice).Should().BeEquivalentTo([46.50m, 46.00m]);
    }

    [Fact]
    public async Task A_modified_stop_closes_the_old_alert_and_a_new_breach_of_the_new_level_alerts_again()
    {
        using var h = new Harness();
        var ep = h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        h.SetPlannedStop(ep, 46.00m);
        h.Live("NVDA.TO", 45.9m);
        await h.Check();

        h.Mailer.Sent.Should().HaveCount(2);
        var alerts = h.Alerts();
        alerts[0].ResolutionReason.Should().Be(SwingAlertResolutions.LevelChanged);
        alerts[1].LevelPrice.Should().Be(46.00m);
    }

    [Fact]
    public async Task A_new_trade_episode_is_a_new_alert()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        h.CloseAll();
        h.Seed(stop: 46.50m);
        await h.Check();

        h.Mailer.Sent.Should().HaveCount(2);
        h.Alerts().Select(a => a.TradeEpisodeId).Distinct().Should().HaveCount(2);
        h.Alerts()[0].ResolutionReason.Should().Be(SwingAlertResolutions.Closed);
    }

    [Fact]
    public async Task Independent_accounts_alert_independently()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Seed(stop: 46.50m, account: "TFSA_L_TD");
        h.Live("NVDA.TO", 46m);

        (await h.Check()).AlertsRaised.Should().Be(2);
        h.Alerts().Select(a => a.Account).Should().BeEquivalentTo([Acct, "TFSA_L_TD"]);
    }

    // ── Closed positions, partial trims and recorded actions ────────────────────────────────────

    [Fact]
    public async Task A_closed_position_resolves_its_alert_and_never_alerts()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        await h.Check();
        h.CloseAll();

        var r = await h.Check();

        r.PositionsMonitored.Should().Be(0);
        h.Mailer.Sent.Should().HaveCount(1);
        h.Alerts().Single().ResolutionReason.Should().Be(SwingAlertResolutions.Closed);
        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 46m, MondayClose);
        (await h.Eod()).RemindersSent.Should().Be(0);
    }

    [Fact]
    public async Task A_recorded_partial_sell_counts_as_action_so_no_reminder_and_no_resend_while_exposure_stays_breached()
    {
        using var h = new Harness();
        var ep = h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        await h.Check();
        h.RecordPartialSell(ep);

        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 45.8m);
        await h.Check();
        h.Alerts().Single().ResolutionReason.Should().Be(SwingAlertResolutions.Action);

        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 45.7m, MondayClose);
        var eod = await h.Eod();

        eod.RemindersSent.Should().Be(0);
        h.Mailer.Sent.Should().HaveCount(1, "the same unchanged level is not re-alerted after the user acted");
        h.Alerts().Should().HaveCount(1);
    }

    [Fact]
    public async Task A_sell_recorded_before_the_alert_day_is_not_an_action_on_this_alert()
    {
        using var h = new Harness();
        var ep = h.Seed(stop: 46.50m);
        h.RecordPartialSell(ep, closeDate: "2026-12-10");
        h.Live("NVDA.TO", 46m);

        await h.Check();
        await h.Check();

        h.Alerts().Single().Status.Should().Be(SwingAlertStatuses.Active);
    }

    // ── EOD reminders ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EOD_reminder_is_sent_once_per_session_while_the_breach_is_unresolved_and_again_next_session()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 46.20m, MondayClose);
        (await h.Eod()).RemindersSent.Should().Be(1);
        (await h.Eod()).RemindersSent.Should().Be(0);

        h.Mailer.Sent[1].Subject.Should().Be("EOD REMINDER \u2014 STOP ALERT! NVDA.TO");
        h.Mailer.Sent[1].Body.Should().Contain("Current: C$46.20").And.Contain("Difference vs Stop: -0.65%");

        h.Clock.Utc = TuesdayEod;
        h.Close("NVDA.TO", 46.00m, TuesdayClose);
        (await h.Eod()).RemindersSent.Should().Be(1);
        h.Mailer.Sent.Should().HaveCount(3);
    }

    [Fact]
    public async Task EOD_target_reminder_uses_the_target_subject()
    {
        using var h = new Harness();
        h.Seed(stop: null, target: 60m);
        h.Live("NVDA.TO", 60.5m);
        await h.Check();
        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 60.2m, MondayClose);

        await h.Eod();

        h.Mailer.Sent[1].Subject.Should().Be("EOD REMINDER \u2014 TARGET ALERT! NVDA.TO");
    }

    [Fact]
    public async Task EOD_sends_no_reminder_when_the_close_is_unusable_or_the_level_was_never_alerted()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 46.2m, MondayClose.AddDays(-1));     // a previous session's close is not today's evidence
        (await h.Eod()).RemindersSent.Should().Be(0);

        using var h2 = new Harness();
        h2.Seed(stop: 46.50m);
        h2.Clock.Utc = MondayEod;
        h2.Close("NVDA.TO", 40m, MondayClose);
        (await h2.Eod()).RemindersSent.Should().Be(0);            // never triggered intraday, so nothing to remind about
    }

    [Fact]
    public async Task EOD_recovery_closes_the_alert_and_a_later_breach_rearms_with_a_new_sequence()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46.3m);
        await h.Check();

        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 48m, MondayClose);
        (await h.Eod()).RemindersSent.Should().Be(0);
        h.Alerts().Single().ResolutionReason.Should().Be(SwingAlertResolutions.Recovered);

        h.Clock.Utc = TuesdayIntraday;
        h.Live("NVDA.TO", 46.0m);
        (await h.Check()).AlertsRaised.Should().Be(1);

        h.Mailer.Sent.Should().HaveCount(2);
        h.Alerts().Select(a => a.BreachSequence).Should().BeEquivalentTo([1, 2]);
        h.Alerts().Select(a => a.IdempotencyKey).Distinct().Should().HaveCount(2);
    }

    // ── Delivery ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_attempt_is_persisted_before_dispatch_and_sent_is_recorded_only_after_acceptance()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        SwingPriceAlert? duringSend = null;
        h.Mailer.OnSend = () => duringSend = h.Alerts().Single();

        await h.Check();

        duringSend!.DeliveryState.Should().Be(SwingAlertDeliveryStates.Pending);
        duringSend.AttemptCount.Should().Be(1);
        duringSend.SentAtUtc.Should().BeNull();
        h.Alerts().Single().DeliveryState.Should().Be(SwingAlertDeliveryStates.Sent);
        h.Alerts().Single().SentAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task A_failed_send_is_retried_on_a_later_check_without_creating_another_alert()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        h.Mailer.Fail = true;
        var first = await h.Check();
        first.DeliveryFailures.Should().Be(1);
        h.Alerts().Single().DeliveryState.Should().Be(SwingAlertDeliveryStates.RetryRequired);

        h.Mailer.Fail = false;
        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 45.5m);
        await h.Check();

        h.Alerts().Should().HaveCount(1);
        h.Alerts().Single().DeliveryState.Should().Be(SwingAlertDeliveryStates.Sent);
        h.Mailer.Sent.Should().HaveCount(1);
        h.Alerts().Single().AttemptCount.Should().Be(2);
    }

    [Fact]
    public async Task Retries_are_bounded()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        h.Mailer.Fail = true;
        for (var i = 0; i < SwingPriceAlertService.MaxDeliveryAttempts + 3; i++) await h.Check();

        h.Mailer.Calls.Should().Be(SwingPriceAlertService.MaxDeliveryAttempts);
    }

    [Fact]
    public async Task A_stale_pending_attempt_left_by_a_crash_is_retried_but_a_fresh_one_is_not()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        h.Mailer.Fail = true;
        await h.Check();
        h.Mailer.Fail = false;

        await using (var db = h.NewDb())
        {
            var a = db.SwingPriceAlerts.Single();
            a.DeliveryState = SwingAlertDeliveryStates.Pending;
            a.LastAttemptUtc = h.Clock.Utc.AddMinutes(-1);
            db.SaveChanges();
        }
        await h.Check();
        h.Mailer.Sent.Should().BeEmpty("another run may still be sending");

        h.Clock.Utc = h.Clock.Utc.AddMinutes(10);
        h.Live("NVDA.TO", 46m);
        await h.Check();
        h.Mailer.Sent.Should().HaveCount(1);
    }

    // ── Scheduler runner ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Runner_does_nothing_until_swing_alerts_are_enabled()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        await using var db = h.NewDb();

        var r = await h.Runner(db, enabled: false).RunIntradayAsync();

        r.Outcome.Should().Be(SwingAlertRunOutcomes.Disabled);
        h.Market.Requests.Should().Be(0);
        h.Mailer.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Runner_skips_outside_market_hours_and_on_non_trading_days()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m);
        await using var db = h.NewDb();

        h.Clock.Utc = new DateTime(2026, 12, 14, 3, 0, 0, DateTimeKind.Utc);
        (await h.Runner(db).RunIntradayAsync()).Outcome.Should().Be(SwingAlertRunOutcomes.NotTradingSession);

        h.Clock.Utc = new DateTime(2026, 12, 25, 16, 0, 0, DateTimeKind.Utc);   // Christmas: both exchanges closed
        (await h.Runner(db).RunIntradayAsync()).Outcome.Should().Be(SwingAlertRunOutcomes.NotTradingSession);
        h.Market.Requests.Should().Be(0);

        // US Independence Day observed: the TSX is open, so Canadian positions are still checked.
        h.Clock.Utc = new DateTime(2027, 7, 5, 15, 0, 0, DateTimeKind.Utc);
        h.Live("NVDA.TO", 46m);
        (await h.Runner(db).RunIntradayAsync()).Outcome.Should().NotBe(SwingAlertRunOutcomes.NotTradingSession);
        h.Market.Requests.Should().Be(1);
    }

    [Fact]
    public async Task Runner_records_each_executed_check_so_silence_is_not_healthy()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 47m);
        await using (var db = h.NewDb())
            (await h.Runner(db).RunIntradayAsync()).Status.Should().Be(SwingCheckStatuses.Healthy);

        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 47m, ageSeconds: 3600);
        await using (var db = h.NewDb())
            (await h.Runner(db).RunIntradayAsync()).Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);

        await using var read = h.NewDb();
        read.SwingAlertCheckRuns.Select(x => x.Status).ToList().Should().Equal(SwingCheckStatuses.Healthy, SwingCheckStatuses.QuotesUnavailable);
    }

    [Fact]
    public async Task Sustained_degraded_monitoring_raises_one_deduplicated_warning_key_per_session()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        for (var i = 0; i < 4; i++)
        {
            h.Clock.Utc = MondayIntraday.AddMinutes(5 * i);
            h.Live("NVDA.TO", 47m, ageSeconds: 3600);
            await using var db = h.NewDb();
            await h.Runner(db).RunIntradayAsync();
        }

        h.Ops.Keys.Should().NotBeEmpty();
        h.Ops.Keys.Distinct().Should().Equal("swing-monitor-degraded:2026-12-14");
        h.Ops.Keys.Count.Should().Be(2, "only the 3rd and 4th consecutive degraded checks cross the threshold");
    }

    [Fact]
    public async Task EOD_reports_a_session_without_a_healthy_check_only_once_monitoring_was_ever_activated()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 47m, MondayClose);

        await using (var db = h.NewDb()) await h.Runner(db).RunEodAsync(Owner);
        h.Ops.Keys.Should().BeEmpty("monitoring was never activated, so there is nothing to miss");

        await using (var db = h.NewDb())
        {
            db.SwingAlertCheckRuns.Add(new SwingAlertCheckRun { StartedAtUtc = MondayIntraday.AddDays(-1), TradingDate = "2026-12-11", Status = SwingCheckStatuses.Healthy });
            db.SaveChanges();
        }
        await using (var db = h.NewDb()) await h.Runner(db).RunEodAsync(Owner);
        h.Ops.Keys.Should().Equal("swing-monitor-missed:2026-12-14");
    }

    [Fact]
    public async Task EOD_does_not_warn_when_a_healthy_check_ran_today()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        await using (var db = h.NewDb())
        {
            db.SwingAlertCheckRuns.Add(new SwingAlertCheckRun { StartedAtUtc = MondayIntraday, TradingDate = "2026-12-14", Status = SwingCheckStatuses.Healthy });
            db.SaveChanges();
        }
        h.Clock.Utc = MondayEod;
        h.Close("NVDA.TO", 47m, MondayClose);

        await using var db2 = h.NewDb();
        await h.Runner(db2).RunEodAsync(Owner);

        h.Ops.Keys.Should().BeEmpty();
    }

    // ── Live-quote freshness, feed-delay allowance and persisted progression ────────────────────

    [Theory]
    [InlineData(600, true)]    // exactly the 10-minute default passes
    [InlineData(601, false)]   // one second over is stale
    public async Task Default_max_quote_age_boundary(int ageSeconds, bool alerts)
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 46m, ageSeconds: ageSeconds);

        var r = await h.Check();

        (r.AlertsRaised == 1).Should().Be(alerts);
        if (!alerts) r.Unusable.Single().Should().Contain("Stale");
    }

    [Fact]
    public async Task Max_quote_age_is_configurable()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Settings[SwingPriceAlertService.MaxQuoteAgeKey] = "3";
        h.Live("NVDA.TO", 46m, ageSeconds: 240);

        (await h.Check()).Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
    }

    [Fact]
    public async Task A_regular_quote_from_a_previous_session_is_rejected()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 40m, ageSeconds: 24 * 3600);

        (await h.Check()).AlertsRaised.Should().Be(0);
        h.Mailer.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("NVDA.TO", "Tsx")]
    [InlineData("ABC.V", "Tsx")]
    [InlineData("NVDA.NE", "Cdr")]
    [InlineData("NVDA", "Us")]
    public void Feed_class_follows_the_traded_listing(string symbol, string expected) =>
        SwingPriceAlertService.FeedClassOf(symbol).Should().Be(expected);

    [Fact]
    public async Task A_delay_allowance_is_applied_only_to_its_own_feed_class_and_needs_observed_progression()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Seed(symbol: "NVDA", stop: 46.50m, currency: "USD");
        h.Settings[$"{SwingPriceAlertService.FeedDelayAllowanceKey}:Tsx"] = "15";   // 20-minute-old TSX quote is within 10 + 15

        h.Live("NVDA.TO", 46m, ageSeconds: 20 * 60);
        h.Live("NVDA", 46m, "USD", ageSeconds: 20 * 60);
        var first = await h.Check();
        first.AlertsRaised.Should().Be(0, "a delayed quote must first be seen advancing");
        first.Unusable.Should().Contain(u => u.StartsWith("NVDA.TO") && u.Contains("Unverified"));
        first.Unusable.Should().Contain(u => u.StartsWith("NVDA:") && u.Contains("Stale"), "no allowance is configured for US listings");

        h.Clock.Utc = MondayIntraday.AddMinutes(5);          // the provider timestamp moved forward after a restart-equivalent new context
        h.Live("NVDA.TO", 46m, ageSeconds: 20 * 60);
        var second = await h.Check();

        second.AlertsRaised.Should().Be(1);
        h.Alerts().Single().Symbol.Should().Be("NVDA.TO");
    }

    [Fact]
    public async Task A_frozen_delayed_quote_is_not_trusted()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Settings[$"{SwingPriceAlertService.FeedDelayAllowanceKey}:Tsx"] = "15";
        h.Settings[SwingPriceAlertService.ProgressionWindowKey] = "4";

        h.Live("NVDA.TO", 48m, ageSeconds: 20 * 60);
        await h.Check();                                    // first observation: unverified
        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 48m, ageSeconds: 20 * 60);
        (await h.Check()).Status.Should().Be(SwingCheckStatuses.Healthy);   // advanced

        h.Clock.Utc = MondayIntraday.AddMinutes(10);
        var frozen = h.Market.Quotes["NVDA.TO"];             // same provider timestamp as the previous check
        frozen.Timestamp = new DateTimeOffset(h.Clock.Utc).ToUnixTimeSeconds();
        var r = await h.Check();

        r.Status.Should().Be(SwingCheckStatuses.QuotesUnavailable);
        r.Unusable.Single().Should().Contain("Unchanged");
    }

    [Fact]
    public async Task A_provider_timestamp_that_moves_backwards_is_unverified()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Settings[$"{SwingPriceAlertService.FeedDelayAllowanceKey}:Tsx"] = "15";

        h.Live("NVDA.TO", 48m, ageSeconds: 20 * 60);
        await h.Check();
        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 48m, ageSeconds: 20 * 60);
        await h.Check();
        h.Clock.Utc = MondayIntraday.AddMinutes(6);
        h.Live("NVDA.TO", 48m, ageSeconds: 22 * 60);          // older than the last timestamp seen

        var r = await h.Check();

        r.Unusable.Single().Should().Contain("went backwards");
    }

    [Fact]
    public async Task Quote_age_is_recorded_per_check_and_persisted_for_latency_reporting()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);
        h.Live("NVDA.TO", 48m, ageSeconds: 90);
        var first = await h.Check();
        h.Clock.Utc = MondayIntraday.AddMinutes(5);
        h.Live("NVDA.TO", 48m, ageSeconds: 210);
        await h.Check();

        first.QuoteAges.Should().Equal("NVDA.TO=90s");
        await using var db = h.NewDb();
        var obs = db.SwingQuoteObservations.Single();
        obs.Samples.Should().Be(2);
        obs.AgeSumSeconds.Should().Be(300);
        obs.MaxAgeSeconds.Should().Be(210);
        obs.LastAgeSeconds.Should().Be(210);
    }

    [Fact]
    public async Task A_confirmed_provider_failure_is_reported_as_unavailable_not_as_unverified_or_unchanged()
    {
        using var h = new Harness();
        h.Seed(stop: 46.50m);

        var r = await h.Check();   // provider returned no quote for the listing

        r.Unusable.Single().Should().Contain("Unavailable");
    }

    // ── Reminder independence, DST boundaries, test email ───────────────────────────────────────

    [Theory]
    [InlineData("Succeeded", "Failed", true)]
    [InlineData("Succeeded", "NotEligible", true)]
    [InlineData("Succeeded", "Succeeded", true)]
    [InlineData("Failed", "Succeeded", false)]
    [InlineData("", "Succeeded", false)]
    public void EOD_reminders_depend_on_the_data_refresh_but_not_on_RSI(string refresh, string rsi, bool expected) =>
        EodAutomationOrchestratorService.ShouldSendSwingReminders(new AutomationRunLog { RefreshStatus = refresh, RsiStatus = rsi })
            .Should().Be(expected);

    [Theory]
    [InlineData("2026-12-15T14:30:00Z", SwingAlertRunOutcomes.Completed)]            // winter (EST) 09:30 ET
    [InlineData("2026-12-15T14:29:00Z", SwingAlertRunOutcomes.Completed)]            // 09:29 is inside the backend's wider 09:00-16:30 guard
    [InlineData("2026-12-15T13:59:00Z", SwingAlertRunOutcomes.NotTradingSession)]    // 08:59 ET
    [InlineData("2026-12-15T21:00:00Z", SwingAlertRunOutcomes.Completed)]            // 16:00 ET
    [InlineData("2026-12-15T21:31:00Z", SwingAlertRunOutcomes.NotTradingSession)]    // 16:31 ET
    [InlineData("2026-07-14T13:30:00Z", SwingAlertRunOutcomes.Completed)]            // summer (EDT) 09:30 ET
    [InlineData("2026-07-14T12:59:00Z", SwingAlertRunOutcomes.NotTradingSession)]    // 08:59 ET
    [InlineData("2026-07-14T20:00:00Z", SwingAlertRunOutcomes.Completed)]            // 16:00 ET
    [InlineData("2026-07-14T20:31:00Z", SwingAlertRunOutcomes.NotTradingSession)]    // 16:31 ET
    [InlineData("2026-12-13T15:00:00Z", SwingAlertRunOutcomes.NotTradingSession)]    // Sunday
    public async Task Runner_follows_Eastern_market_hours_in_both_standard_and_daylight_time(string utc, string expected)
    {
        using var h = new Harness();
        h.Clock.Utc = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        await using var db = h.NewDb();

        (await h.Runner(db).RunIntradayAsync()).Outcome.Should().Be(expected);
    }

    [Fact]
    public async Task Sample_alert_emails_use_the_real_formats_and_touch_no_alert_state()
    {
        using var h = new Harness();
        await using var db = h.NewDb();

        var r = await h.Service(db).SendSampleAlertsAsync();

        r.Should().Be(new SwingAlertTestResult(3, 0, null));
        h.Mailer.Sent.Select(s => s.Subject).Should().Equal("STOP ALERT! TEST.TO", "TARGET ALERT! TEST.TO", "EOD REMINDER \u2014 STOP ALERT! TEST.TO");
        h.Alerts().Should().BeEmpty();
        h.Market.Requests.Should().Be(0);
    }

    [Fact]
    public async Task Sample_alert_failures_are_reported_not_hidden()
    {
        using var h = new Harness();
        h.Mailer.Fail = true;
        await using var db = h.NewDb();

        var r = await h.Service(db).SendSampleAlertsAsync();

        r.Sent.Should().Be(0);
        r.Failed.Should().Be(3);
        r.Error.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Test_email_endpoint_is_admin_only_and_reports_the_mailer_outcome()
    {
        var test = typeof(NotificationController).GetMethod(nameof(NotificationController.SendSwingAlertTest))!;
        test.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles.Should().Be("Admin");

        using var h = new Harness();
        await using var db = h.NewDb();
        var controller = new NotificationController(null!, null!, null!, null!, db, NullLogger<NotificationController>.Instance);

        var ok = await controller.SendSwingAlertTest(h.Service(db), default);
        ok.Result.Should().BeOfType<OkObjectResult>();

        h.Mailer.Fail = true;
        (await controller.SendSwingAlertTest(h.Service(db), default)).Result.Should().BeOfType<UnprocessableEntityObjectResult>();
    }

    // ── Scheduled-task endpoint guards ──────────────────────────────────────────────────────────

    private sealed class FakeSecrets(bool valid) : IAutomationSecretStore
    {
        public Task GenerateAndStoreAsync(CancellationToken ct = default) => Task.CompletedTask;
        public bool Exists() => true;
        public Task<bool> ValidateAsync(string? headerValue, CancellationToken ct = default) => Task.FromResult(valid);
    }

    private sealed class FakeRunner(string outcome) : ISwingAlertCheckRunner
    {
        public int Runs { get; private set; }
        public Task<SwingAlertRunResult> RunIntradayAsync(CancellationToken ct = default)
        {
            Runs++;
            return Task.FromResult(new SwingAlertRunResult(outcome, null, 0, 0, 0, 0));
        }
        public Task RunEodAsync(string ownerId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static AutomationController Controller(bool loopback, bool validSecret, bool enabled, FakeRunner runner)
    {
        var controller = new AutomationController(null!, null!, new FakeSecrets(validSecret), new AutomationRuntimeConfig { Enabled = enabled },
            null!, null!, null!, null!, null!, null!, runner, new ConfigurationBuilder().Build(), NullLogger<AutomationController>.Instance);
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = loopback ? System.Net.IPAddress.Loopback : System.Net.IPAddress.Parse("203.0.113.9");
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    [Fact]
    public async Task Endpoint_rejects_remote_callers_and_bad_secrets_before_running_anything()
    {
        var runner = new FakeRunner(SwingAlertRunOutcomes.Completed);
        (await Controller(loopback: false, validSecret: true, enabled: true, runner).SwingAlertCheck(default)).Result.Should().BeOfType<ForbidResult>();
        (await Controller(loopback: true, validSecret: false, enabled: true, runner).SwingAlertCheck(default)).Result.Should().BeOfType<ForbidResult>();
        runner.Runs.Should().Be(0);
    }

    [Fact]
    public async Task Endpoint_honours_the_automation_switch_and_reports_overlap_as_conflict()
    {
        var runner = new FakeRunner(SwingAlertRunOutcomes.Completed);
        var disabled = await Controller(true, true, enabled: false, runner).SwingAlertCheck(default);
        ((SwingAlertRunResult)((OkObjectResult)disabled.Result!).Value!).Outcome.Should().Be(SwingAlertRunOutcomes.Disabled);
        runner.Runs.Should().Be(0);

        (await Controller(true, true, true, new FakeRunner(SwingAlertRunOutcomes.Completed)).SwingAlertCheck(default)).Result.Should().BeOfType<OkObjectResult>();
        (await Controller(true, true, true, new FakeRunner(SwingAlertRunOutcomes.AlreadyRunning)).SwingAlertCheck(default)).Result.Should().BeOfType<ConflictObjectResult>();
    }

    // ── RSI Awaiting-only email suppression ─────────────────────────────────────────────────────

    private sealed class CapturingLogger : ILogger<EmailNotificationService>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private sealed class FakeEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedRecipients : NotificationRecipientsService
    {
        public FixedRecipients() : base(NullLogger<NotificationRecipientsService>.Instance, new FakeEnvironment()) { }
        public override List<string> GetAll() => ["nobody@example.invalid"];
    }

    private static RsiScanResult Rsi(string symbol) => new() { Symbol = symbol, ScanType = ScanType.Oversold, Rsi = 28m, TrendShift = "Bull Turn" };

    private static (EmailNotificationService Service, CapturingLogger Log) EmailService()
    {
        // SMTP points at a closed local port: if a send were attempted it fails fast and is logged; nothing leaves the machine.
        var settings = new EmailSettings { Enabled = true, Username = "user", Password = "pw", SmtpHost = "127.0.0.1", SmtpPort = 1 };
        var log = new CapturingLogger();
        return (new EmailNotificationService(Options.Create(settings), new FixedRecipients(), new SignalNotificationTracker(), log), log);
    }

    [Fact]
    public async Task Awaiting_only_EOD_report_is_not_emailed()
    {
        var (service, log) = EmailService();

        await service.NotifyEodReportAsync([], [Rsi("AAA"), Rsi("BBB")], DateTime.UtcNow);

        log.Messages.Should().BeEmpty("no email was generated or attempted");
    }

    [Fact]
    public async Task Confirmed_EOD_report_is_still_generated_and_a_changing_awaiting_list_does_not_repeat_it()
    {
        var (service, log) = EmailService();

        await service.NotifyEodReportAsync([Rsi("AAA")], [Rsi("BBB")], DateTime.UtcNow);
        log.Messages.Should().ContainSingle().Which.Should().Contain("RSI 2-Stage EOD Report");

        await service.NotifyEodReportAsync([Rsi("AAA")], [Rsi("CCC")], DateTime.UtcNow);
        log.Messages.Should().HaveCount(1, "only a newly confirmed signal is new activity");
    }
}
