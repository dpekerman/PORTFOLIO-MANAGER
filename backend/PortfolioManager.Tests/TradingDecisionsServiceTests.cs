using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.FinalAction;
using PortfolioManager.Api.Services.Opportunities;
using PortfolioManager.Api.Services.Risk;

namespace PortfolioManager.Tests;

public sealed class TradingDecisionsServiceTests
{
    private const string UserId = "trading-decisions-user";

    [Fact]
    public async Task Board_ComposesActionableAndWatchRows_WithoutCountingWatchAsBuy()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.SelfMappingUsesUnderlying = true;

        var result = await harness.Service.GetAsync(UserId, CancellationToken.None);

        Assert.Equal((1, 1, 0, 1, 3), (
            result.Summary.Buys,
            result.Summary.Exits,
            result.Summary.ManualPlans,
            result.Summary.WatchCandidates,
            result.Summary.Total));
        Assert.Equal(["ExitAction", "BuyAction", "BUY WATCH"], result.Rows.Select(r => r.AppAction));
        Assert.Equal("Watch", result.Rows.Single(r => r.Symbol == "CAT.TO").Category);
        Assert.False(result.Rows.Single(r => r.Symbol == "CAT.TO").CandidateIsActionable);
        var cabaLike = result.Rows.Single(r => r.Symbol == "BUY.TO");
        Assert.Equal("BuyAction", cabaLike.AppAction);
        Assert.Equal("Buy", cabaLike.Category);
        Assert.False(cabaLike.UsesUnderlying);
        Assert.Contains(cabaLike.TechnicalLevels!, level =>
            level.Classification == "VerifiedStructural" || level.Classification == "Unavailable");
        Assert.Contains(cabaLike.Details.ExecutionGaps!, gap =>
            gap.Contains("No verified new-entry stop", StringComparison.Ordinal));
        Assert.DoesNotContain("NoValidStop", cabaLike.Details.ReasonsFor!);
    }

    [Fact]
    public async Task Board_PrefersCapturedSignalTrigger_ForEntryDecision()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.SelfMappingUsesUnderlying = true;
        harness.Opportunities.CurrentPrice = 176.49m;
        harness.Opportunities.Currency = "USD";
        harness.Opportunities.Target = null;
        harness.Opportunities.CredibleTarget = null;
        harness.Open.BuyContextJson = """
            {
              "technicalFacts": {
                "priceStructure": {
                  "keyLevelPrice": 175.40765,
                  "keyLevelLow": 175.07,
                  "keyLevelHigh": 175.7453,
                  "keyLevelState": "SUPPORT_TEST",
                  "keyLevelRole": "SUPPORT",
                  "atr": 2.4192875453404021428571428571,
                  "keyLevelSources": ["Signal-time support"]
                }
              }
            }
            """;

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");

        Assert.Equal("CapturedThesis", row.PrimaryTechnicalLevel?.Classification);
        Assert.Equal(175.40765m, row.PrimaryTechnicalLevel?.AnchorPrice);
        Assert.True(row.PrimaryTechnicalLevel?.IsDistanceComparable);
        Assert.Equal("USD", row.PrimaryTechnicalLevel?.Currency);
        Assert.Equal(-0.61m, Math.Round(row.PrimaryTechnicalLevel!.DistancePct!.Value, 2));
        Assert.Null(row.TargetTechnicalLevel);
        Assert.Equal("WAIT", row.DecisionStatus);
        Assert.Contains("captured thesis", row.PrimaryTechnicalLevel!.Source,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Cdr_WithoutComparableListingLevel_IsDataIssue_WithNoTrigger()
    {
        var level = new TradingDecisionTechnicalLevelDto(
            "captured:mcd", "RetestZone", "CapturedThesis", "Signal-time entry trigger",
            286m, 286m, 286m, "USD", "MCD", "Analysis", null, null, null, 2m,
            false, "Listing and underlying analysis basis differ.", "Signal Tracker", "v1",
            new DateOnly(2026, 12, 24), DateTime.UtcNow, 1m, [], "Validate CAD basis.");

        var trigger = TradingDecisionLevelSelectionPolicy.SelectTrigger("Buy", [level], false);

        Assert.Null(trigger);
        Assert.Equal("DATA ISSUE",
            TradingDecisionLevelSelectionPolicy.InitialStatus("Buy", false, true, "Current", trigger));
    }

    [Fact]
    public async Task SupportHeld_RendersTechnicalStatusWithoutChangingAuthoritativeBuy()
    {
        await using var db = Db();
        var harness = Create(db);
        var initial = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        var providerAt = DateTime.UtcNow.AddMinutes(-5);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "phase7-buy-state",
            UserId = UserId,
            Symbol = initial.Symbol,
            CompanyName = initial.CompanyName,
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKey = initial.PrimaryTechnicalLevel!.LevelKey,
            LevelKind = initial.PrimaryTechnicalLevel.Kind,
            Classification = initial.PrimaryTechnicalLevel.Classification,
            Label = initial.PrimaryTechnicalLevel.Label,
            LowerPrice = initial.PrimaryTechnicalLevel.AnchorPrice!.Value,
            UpperPrice = initial.PrimaryTechnicalLevel.AnchorPrice.Value,
            AnchorPrice = initial.PrimaryTechnicalLevel.AnchorPrice.Value,
            PriceBasis = initial.PrimaryTechnicalLevel.PriceBasis,
            Atr = 1m,
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = initial.PrimaryTechnicalLevel.EvidenceSession!.Value,
            PolicyVersion = $"{TradingDecisionMonitorPolicy.PolicyVersion}|pm009-technical-levels-v1",
            EpisodeKey = "phase7-buy-episode",
            CurrentState = TradingDecisionMonitorStates.SupportHeld,
            StateEnteredAtUtc = providerAt,
            FirstTouchedAtUtc = providerAt.AddMinutes(-10),
            FirstCrossedAtUtc = providerAt.AddMinutes(-5),
            LastObservedPrice = 21m,
            LastQuoteTimestampUtc = providerAt,
            LastProcessedAtUtc = providerAt,
            ApplicationFinalAction = initial.AppAction,
            ApplicationFinalActionId = initial.AppActionId,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");

        Assert.Equal("BuyAction", row.AppAction);
        Assert.Equal("SUPPORT HELD", row.DecisionStatus);
        Assert.Contains("Support held", row.ShortNextCondition);
        var confirmation = Assert.IsType<TradingDecisionIntradayConfirmationDto>(
            row.IntradayConfirmation);
        Assert.Equal(3, confirmation.QualifyingObservationCount);
        Assert.Equal(providerAt.AddMinutes(-10), confirmation.FirstProviderObservationUtc);
        Assert.Equal(providerAt, confirmation.LatestProviderObservationUtc);
    }

    [Fact]
    public async Task ManualOnlyTechnicalHold_DoesNotGenerateAnApplicationAction()
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(83, "AVGO", "Swing", "ADD", "Add on support") with
        {
            EntryPrice = 390m,
            TargetPrice = 400m,
            Currency = "USD",
            LastQuotePrice = 397.86m,
            LastQuoteCurrency = "USD",
        };
        harness.Plans.Items.Add(plan);
        var initial = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "AVGO");
        var technical = initial.TechnicalLevels!.First(level =>
            level.Classification == "VerifiedStructural");
        var providerAt = DateTime.UtcNow.AddMinutes(-5);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "phase7-manual-state",
            UserId = UserId,
            Symbol = initial.Symbol,
            CompanyName = initial.CompanyName,
            Exchange = "Nyse",
            Currency = "USD",
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKey = technical.LevelKey,
            LevelKind = technical.Kind,
            Classification = technical.Classification,
            Label = technical.Label,
            LowerPrice = technical.AnchorPrice ?? 0m,
            UpperPrice = technical.AnchorPrice ?? 0m,
            AnchorPrice = technical.AnchorPrice ?? 0m,
            PriceBasis = technical.PriceBasis,
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = technical.EvidenceSession ?? new DateOnly(2026, 12, 24),
            PolicyVersion = $"{TradingDecisionMonitorPolicy.PolicyVersion}|pm009-technical-levels-v1",
            EpisodeKey = "phase7-manual-episode",
            CurrentState = TradingDecisionMonitorStates.SupportHeld,
            StateEnteredAtUtc = providerAt,
            FirstTouchedAtUtc = providerAt.AddMinutes(-10),
            FirstCrossedAtUtc = providerAt.AddMinutes(-5),
            LastObservedPrice = 175m,
            LastQuoteTimestampUtc = providerAt,
            LastProcessedAtUtc = providerAt,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "AVGO");

        Assert.Equal("No app recommendation", row.AppAction);
        Assert.Equal("SUPPORT HELD", row.DecisionStatus);
        Assert.NotNull(row.IntradayConfirmation);
    }

    [Fact]
    public void FreshQuoteRequired_OverridesActiveTechnicalStateAsDataIssue()
    {
        var row = new TradingDecisionRowDto(
            "row", "row", "SignalTracker", "Buy", "PG", "PG", "PG", false, "Swing",
            false, "Buy", "BUY / START", "id", "AppDecision", null, null, null, false,
            null, new TradingDecisionQuoteDto(175m, 0m, "USD", "REGULAR", null, null, "Fresh", "Test"),
            new TradingDecisionLevelsDto(null, null, null, null, null, null, null, "USD",
                null, "Unknown", null, null, []),
            null, null, null, null, null, null, "Normal", 1,
            new TradingDecisionDetailsDto(null, null, [], [], [], null));
        var state = new TradingDecisionMonitorState
        {
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            CurrentState = TradingDecisionMonitorStates.SupportTest,
        };

        var status = TradingDecisionLevelSelectionPolicy.StatusFromState(
            row, state, false, currentQuoteAvailable: false);

        Assert.Equal("DATA ISSUE", status);
    }

    [Fact]
    public void HeldState_WithUnavailableSupportingQuote_IsHistoricalNotCurrent()
    {
        var providerAt = new DateTime(2026, 12, 29, 15, 0, 0, DateTimeKind.Utc);
        var state = new TradingDecisionMonitorState
        {
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKind = "Support",
            PolicyVersion = $"{TradingDecisionMonitorPolicy.PolicyVersion}|pm009-technical-levels-v1",
            CurrentState = TradingDecisionMonitorStates.SupportHeld,
            StateEnteredAtUtc = providerAt,
            FirstTouchedAtUtc = providerAt.AddMinutes(-10),
            FirstCrossedAtUtc = providerAt.AddMinutes(-5),
            LastObservedPrice = 175m,
            LastQuoteTimestampUtc = providerAt,
        };

        var confirmation = Assert.IsType<TradingDecisionIntradayConfirmationDto>(
            TradingDecisionsService.BuildIntradayConfirmation(
                state, currentQuoteAvailable: false));

        Assert.Equal("DATA_ISSUE", confirmation.State);
        Assert.Equal(3, confirmation.QualifyingObservationCount);
        Assert.Contains("Historical technical progress", confirmation.Reason);
    }

    [Fact]
    public async Task LegacyTechnicalState_RemainsHistoricalAndDoesNotParticipateInPhase7Display()
    {
        await using var db = Db();
        var harness = Create(db);
        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "phase4-legacy-state",
            UserId = UserId,
            Symbol = row.Symbol,
            CompanyName = row.CompanyName,
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKey = row.PrimaryTechnicalLevel!.LevelKey,
            LevelKind = row.PrimaryTechnicalLevel.Kind,
            Classification = row.PrimaryTechnicalLevel.Classification,
            Label = row.PrimaryTechnicalLevel.Label,
            LowerPrice = row.PrimaryTechnicalLevel.AnchorPrice!.Value,
            UpperPrice = row.PrimaryTechnicalLevel.AnchorPrice.Value,
            AnchorPrice = row.PrimaryTechnicalLevel.AnchorPrice.Value,
            PriceBasis = row.PrimaryTechnicalLevel.PriceBasis,
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = row.PrimaryTechnicalLevel.EvidenceSession!.Value,
            PolicyVersion = row.PrimaryTechnicalLevel.PolicyVersion!,
            EpisodeKey = "phase4-legacy-episode",
            CurrentState = TradingDecisionMonitorStates.SupportHeld,
            LastObservedPrice = 21m,
            LastQuoteTimestampUtc = DateTime.UtcNow.AddMinutes(-2),
        });
        await db.SaveChangesAsync();

        var refreshed = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");

        Assert.Equal("WAIT", refreshed.DecisionStatus);
        Assert.Null(refreshed.IntradayConfirmation);
    }

    [Fact]
    public async Task CurrentRowQuote_UsesProviderTimeAndComparableCurrency()
    {
        await using var db = Db();
        var harness = Create(db);
        var initial = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        var now = new DateTime(2026, 12, 29, 17, 0, 0, DateTimeKind.Utc);
        var fresh = initial with
        {
            Quote = initial.Quote with
            {
                Price = 21m,
                Currency = "CAD",
                MarketState = "REGULAR",
                ProviderPriceAtUtc = now.AddMinutes(-2),
            },
        };
        var stale = fresh with
        {
            Quote = fresh.Quote with { ProviderPriceAtUtc = now.AddMinutes(-11) },
        };
        var wrongCurrency = fresh with
        {
            Quote = fresh.Quote with { Currency = "USD" },
        };

        Assert.True(TradingDecisionsService.IsCurrentRowQuote(fresh, now, 10));
        Assert.False(TradingDecisionsService.IsCurrentRowQuote(stale, now, 10));
        Assert.False(TradingDecisionsService.IsCurrentRowQuote(wrongCurrency, now, 10));
    }

    [Fact]
    public async Task ManualPlans_WithoutOptionalPrices_RemainManual_NotDataIssue()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(81, "CNR.TO", "Non-Swing", "BUY", "BUY REPLACEMENT"));
        harness.Plans.Items.Add(ManualPlan(82, "CP.TO", "Non-Swing", "SELL", "REDUCE / ROTATE"));

        var rows = (await harness.Service.GetAsync(UserId, CancellationToken.None)).Rows;
        var cnr = rows.Single(row => row.Symbol == "CNR.TO");
        var cp = rows.Single(row => row.Symbol == "CP.TO");

        Assert.Equal("MANUAL", cnr.DecisionStatus);
        Assert.Equal("Set review level", cnr.ShortNextCondition);
        Assert.Equal("BUY REPLACEMENT", cnr.ManualPlans!.Single().ManualAction);
        Assert.Equal("MANUAL", cp.DecisionStatus);
        Assert.Equal("Review my plan", cp.ShortNextCondition);
        Assert.Equal("REDUCE / ROTATE", cp.ManualPlans!.Single().ManualAction);
    }

    [Fact]
    public async Task StopOnlyPlan_ProjectsMyLevelDistanceAndProtectiveCondition()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(
            84, "FFH.TO", "Non-Swing", "PROTECT", "Protect profits") with
        {
            StopPrice = 2920m,
            StopDirection = TradingDecisionTriggerDirections.Down,
            Currency = "CAD",
            LastQuotePrice = 2996.39m,
            LastQuoteCurrency = "CAD",
            NextCondition = "Protect profits when price falls to C$2,920 or below.",
        });

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "FFH.TO");

        Assert.Equal("PersonalInvalidation", row.TargetTechnicalLevel?.Kind);
        Assert.Equal(2920m, row.TargetTechnicalLevel?.AnchorPrice);
        Assert.Equal(-2.55m, Math.Round(row.TargetTechnicalLevel!.DistancePct!.Value, 2));
        Assert.Equal(TradingDecisionTriggerDirections.Down, row.TargetTechnicalLevel.TriggerDirection);
        Assert.Equal("Watch protective stop at C$2,920", row.ShortNextCondition);
        Assert.Equal(TradingDecisionStatusSources.Personal, row.StatusSource);
    }

    [Fact]
    public async Task NewerPublishedPortfolioAction_ReplacesOlderScanCopy_AndKeepsTheIndependentPlan()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.AdvisoryDecision = Advisory(
            "FFH.TO", "Hold / Overbought Caution — No Add", itemId: 579, DateTime.UtcNow.AddDays(-1));
        harness.Portfolio.Items.Add(Holding(579, "FFH.TO", "Core", "Profit Protection Watch", DateTime.UtcNow));
        harness.Plans.Items.Add(ManualPlan(85, "FFH.TO", "Non-Swing", "PROTECT", "Protect profits") with
        {
            StopPrice = 2920m,
            StopDirection = TradingDecisionTriggerDirections.Down,
        });

        var row = Assert.Single((await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "FFH.TO");

        Assert.Equal("Profit Protection Watch", row.AppAction);
        Assert.Equal("AppAdvisory", row.ActionProvenance);
        Assert.Equal("PersonalInvalidation", row.TargetTechnicalLevel?.Kind);
        Assert.Equal("Protect profits", row.ManualPlans!.Single().ManualAction);
    }

    [Fact]
    public async Task ScanCopyEvaluatedAfterThePublishedAction_Wins_EvenOnOlderEvidence()
    {
        await using var db = Db();
        var harness = Create(db);
        var now = DateTime.UtcNow;
        harness.Opportunities.AdvisoryDecision = Advisory("FFH.TO", "Hold / Risk Review", 579, now.AddHours(-3))
            with { LastSuccessfulEvaluationUtc = now.AddHours(-1) };
        harness.Portfolio.Items.Add(Holding(579, "FFH.TO", "Core", "Profit Protection Watch", now.AddHours(-2)));

        var row = Assert.Single((await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "FFH.TO");

        Assert.Equal("Hold / Risk Review", row.AppAction);
    }

    [Theory]
    [InlineData(-1, "Profit Protection Watch", "Profit Protection Watch")]  // published after the cache: wins
    [InlineData(-3, "Profit Protection Watch", "Hold / Risk Review")]       // published before the cache
    [InlineData(-1, "Hold / Risk Review", "Hold / Risk Review")]            // same action: the cache has the evidence
    public void CachedAction_IsReplacedOnlyByANewerDifferentPublication(
        int publishedHours, string published, string expected)
    {
        var now = DateTime.UtcNow;
        var cached = Advisory("FFH.TO", "Hold / Risk Review", 579, now.AddHours(-2));

        var result = Assert.Single(TradingDecisionApplicationRecommendations.Holdings(
            "FFH.TO", [Holding(579, "FFH.TO", "Core", published, now.AddHours(publishedHours))],
            new FinalActionSnapshotDto([], [cached], now), detail: null, opportunityOwned: true));

        Assert.Equal(expected, result.Action);
    }

    [Theory]
    [InlineData(10, "Stale")]          // a newer session has completed since
    [InlineData(0, "OutOfSession")]    // current: the market is simply closed
    public async Task ManualPlanQuote_OlderThanTheLastCompletedSession_IsStale(int daysOld, string expected)
    {
        await using var db = Db();
        var harness = Create(db);
        var observed = DateTime.UtcNow.AddDays(-daysOld);
        harness.Plans.Items.Add(ManualPlan(88, "XYZ.TO", "Non-Swing", "PROTECT", "Protect profits") with
        {
            StopPrice = 18m,
            StopDirection = TradingDecisionTriggerDirections.Down,
            LastQuoteProviderAtUtc = observed,
            LastQuoteFetchedAtUtc = observed,
        });

        var row = Assert.Single((await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "XYZ.TO");

        Assert.Equal(expected, row.Quote.Freshness);
    }

    [Fact]
    public async Task PlanOnlyTicker_OutsideWatchlistHoldingsAndScans_KeepsItsPersonalMonitoringLevel()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(89, "GONE.TO", "Non-Swing", "PROTECT", "Protect profits") with
        {
            StopPrice = 18m,
            StopDirection = TradingDecisionTriggerDirections.Down,
        });

        var row = Assert.Single((await harness.Service.GetForMonitoringAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "GONE.TO");

        Assert.Contains(row.TechnicalLevels!, level =>
            level.Classification == "UserEnteredPersonal" && level.AnchorPrice == 18m);
    }

    [Fact]
    public async Task RoutineHold_IsExcludedWithoutPlan_ButShownOnThePlanRow()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Portfolio.Items.Add(Holding(505, "RCI-B.TO", "Strategic", "Hold / Catalyst Monitoring", DateTime.UtcNow));

        var without = (await harness.Service.GetAsync(UserId, CancellationToken.None)).Rows;
        Assert.DoesNotContain(without, item => item.Symbol == "RCI-B.TO");

        harness.Plans.Items.Add(ManualPlan(86, "RCI-B.TO", "Non-Swing", "PROTECT", "Protect profits") with
        {
            StopPrice = 54m,
            StopDirection = TradingDecisionTriggerDirections.Down,
        });
        var row = Assert.Single((await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "RCI-B.TO");

        Assert.Equal("Hold / Catalyst Monitoring", row.AppAction);
        Assert.Equal("PortfolioHolding", row.ActionProvenance);
        Assert.True(row.Owned);
        Assert.Equal("Manual", row.Category);
        Assert.Equal("Watch protective stop at C$54", row.ShortNextCondition);
    }

    [Theory]
    [InlineData("SETUP_FAILED", "CONDITION FAILED", "Watch trim level at C$137")]
    [InlineData("APPROACHING", "APPROACHING", "Watch technical level")]
    public async Task TechnicalState_IsLabelledTechnical_AndNeverRenamesThePersonalPlan(
        string monitorState, string status, string nextCondition)
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(87, "CP.TO", "Non-Swing", "TRIM", "Trim on strength") with
        {
            TargetPrice = 137m,
            TargetDirection = TradingDecisionTriggerDirections.Up,
            LastQuoteProviderAtUtc = DateTime.UtcNow,
            LastQuoteMarketState = "REGULAR",
        });
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "cp-technical", UserId = UserId, Symbol = "CP.TO", CompanyName = "CP",
            Exchange = "Tsx", Currency = "CAD", SourceType = TradingDecisionMonitorSourceTypes.Technical,
            LevelKey = "cp-support", LevelKind = "Support", Classification = "VerifiedStructural",
            Label = "Support", LowerPrice = 132m, UpperPrice = 132m, AnchorPrice = 132m,
            PriceBasis = "ListingComparable", TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = new DateOnly(2026, 12, 31),
            PolicyVersion = $"{TradingDecisionMonitorPolicy.PolicyVersion}|test",
            EpisodeKey = "cp", CurrentState = monitorState, PreviousState = monitorState,
            LastObservedPrice = 132m, LastQuoteTimestampUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = Assert.Single((await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows, item => item.Symbol == "CP.TO");

        Assert.Equal(status, row.DecisionStatus);
        Assert.Equal(TradingDecisionStatusSources.Technical, row.StatusSource);
        Assert.Equal(nextCondition, row.ShortNextCondition);
    }

    [Fact]
    public async Task Hide_IsStableAcrossSameDaySnapshotRefresh()
    {
        await using var db = Db();
        var harness = Create(db);
        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None)).Rows.Single(r => r.Symbol == "CAT.TO");

        await harness.Service.HideAsync(UserId, row.RowKey, CancellationToken.None);
        harness.Opportunities.SnapshotId = 88;

        var afterRefresh = await harness.Service.GetAsync(UserId, CancellationToken.None);

        Assert.DoesNotContain(afterRefresh.Rows, r => r.Symbol == "CAT.TO");
        var monitoring = await harness.Service.GetForMonitoringAsync(UserId, CancellationToken.None);
        Assert.Contains(monitoring.Rows, r => r.Symbol == "CAT.TO");
        Assert.Equal(0, afterRefresh.Summary.WatchCandidates);
        var nowDate = TradingCalendar.TorontoDate(DateTime.UtcNow);
        var boardDate = TradingCalendar.IsTradingDay(nowDate, MarketExchange.Tsx)
            ? nowDate
            : TradingCalendar.PreviousTradingDay(nowDate, MarketExchange.Tsx);
        Assert.Equal(boardDate.ToString("yyyy-MM-dd"),
            System.Text.Json.JsonDocument.Parse(
                db.UserPreferences.Single(p => p.PreferenceKey == TradingDecisionsService.HiddenPreferenceKey).PreferenceValue)
                .RootElement.GetProperty("tradingDate").GetString());
    }

    [Fact]
    public void TradingSessionDate_UsesEachListingsExchangeCalendar()
    {
        var observedBoxingDay = new DateTime(2026, 12, 28, 14, 0, 0, DateTimeKind.Utc);

        Assert.Equal(new DateOnly(2026, 12, 28),
            TradingDecisionsService.TradingSessionDate("PG", observedBoxingDay));
        Assert.Equal(new DateOnly(2026, 12, 24),
            TradingDecisionsService.TradingSessionDate("PG.TO", observedBoxingDay));
    }

    [Fact]
    public async Task MonitoredQuote_RecalculatesDistancesWithoutChangingTradingLevelSelection()
    {
        await using var db = Db();
        var harness = Create(db);
        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        var providerAt = DateTime.UtcNow;
        var levelKey = row.PrimaryTechnicalLevel?.LevelKey;
        var state = new TradingDecisionMonitorState
        {
            Symbol = row.Symbol,
            Currency = "CAD",
            LastObservedPrice = 21m,
            LastQuoteTimestampUtc = providerAt,
            LastProcessedAtUtc = providerAt,
        };

        var updated = TradingDecisionsService.WithMonitoredQuote(row, state);

        Assert.Equal(21m, updated.Quote.Price);
        Assert.Equal("TradingDecisionMonitor", updated.Quote.Source);
        Assert.Equal(providerAt, updated.Quote.ProviderPriceAtUtc);
        Assert.Equal(levelKey, updated.PrimaryTechnicalLevel?.LevelKey);
        Assert.Equal(
            Math.Round((updated.PrimaryTechnicalLevel!.AnchorPrice!.Value - 21m) / 21m * 100m, 2),
            Math.Round(updated.PrimaryTechnicalLevel.DistancePct!.Value, 2));
    }

    [Fact]
    public async Task CurrentMonitorQuote_DoesNotReplaceANewerSnapshotQuote()
    {
        var now = new DateTime(2026, 12, 28, 17, 15, 0, DateTimeKind.Utc);
        var state = new TradingDecisionMonitorState
        {
            Symbol = "CABA",
            Currency = "USD",
            LastObservedPrice = 100m,
            LastQuoteTimestampUtc = now.AddMinutes(-5),
        };
        var newerSnapshotQuote = now.AddMinutes(-2);

        await using var db = Db();
        var harness = Create(db);
        var original = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        var row = original with
        {
            Symbol = "CABA",
            PrimaryTechnicalLevel = null,
            Levels = original.Levels with { Currency = "USD" },
            Quote = original.Quote with { Currency = "USD", ProviderPriceAtUtc = newerSnapshotQuote },
        };

        Assert.True(TradingDecisionsService.IsCurrentMonitorQuote(state, row.Symbol, now, 10));
        Assert.False(TradingDecisionsService.ShouldUseMonitoredQuote(row, state, now, 10));
    }

    [Fact]
    public async Task CurrentMonitorQuote_MustMatchListingAndCurrency()
    {
        var now = new DateTime(2026, 12, 29, 17, 15, 0, DateTimeKind.Utc);
        await using var db = Db();
        var original = (await Create(db).Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");
        var row = original with
        {
            Symbol = "CABA",
            PrimaryTechnicalLevel = null,
            Levels = original.Levels with { Currency = "USD" },
            Quote = original.Quote with { Currency = "USD", ProviderPriceAtUtc = now.AddMinutes(-5) },
        };
        var state = new TradingDecisionMonitorState
        {
            Symbol = "CABA",
            Currency = "USD",
            LastObservedPrice = 100m,
            LastQuoteTimestampUtc = now.AddMinutes(-2),
        };

        Assert.True(TradingDecisionsService.ShouldUseMonitoredQuote(row, state, now, 10));
        state.Currency = "CAD";
        Assert.False(TradingDecisionsService.ShouldUseMonitoredQuote(row, state, now, 10));
        state.Currency = "USD";
        state.Symbol = "OTHER";
        Assert.False(TradingDecisionsService.ShouldUseMonitoredQuote(row, state, now, 10));
    }

    [Fact]
    public void CurrentMonitorQuote_RejectsOldOrClosedSessionEvidence()
    {
        var now = new DateTime(2026, 12, 28, 15, 0, 0, DateTimeKind.Utc);
        var state = new TradingDecisionMonitorState
        {
            LastObservedPrice = 100m,
            LastQuoteTimestampUtc = now.AddMinutes(-2),
        };

        Assert.True(TradingDecisionsService.IsCurrentMonitorQuote(state, "CABA", now, 10));
        var old = new TradingDecisionMonitorState
        {
            LastObservedPrice = 100m,
            LastQuoteTimestampUtc = now.AddMinutes(-11),
        };
        Assert.False(TradingDecisionsService.IsCurrentMonitorQuote(old, "CABA", now, 10));
        Assert.False(TradingDecisionsService.IsCurrentMonitorQuote(state, "AVGO.TO", now, 10));
    }

    [Fact]
    public async Task QuoteRefresh_UsesProviderOnly_AndNeverRefreshesTechnicalEvidence()
    {
        await using var db = Db();
        var harness = Create(db);

        var result = await harness.Service.RefreshQuotesAsync(UserId, CancellationToken.None);

        Assert.True(result.QuotesRefreshed);
        Assert.Equal(1, harness.Market.BatchCalls);
        Assert.Equal(0, harness.Opportunities.RefreshCalls);
        Assert.All(result.Rows, row => Assert.Equal("QuoteRefresh", row.Quote.Source));
        Assert.All(result.Rows, row => Assert.Equal("Fresh", row.Quote.Freshness));
    }

    [Fact]
    public async Task ManualPlan_CombinesWithSystemRow_AndHidingSystemKeepsTheManualPlan()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(77, "BUY.TO", "Swing", "SELL", "REDUCE / ROTATE"));

        var board = await harness.Service.GetAsync(UserId, CancellationToken.None);
        var combined = board.Rows.Single(r => r.Symbol == "BUY.TO");

        Assert.True(combined.HasManualPlan);
        Assert.Equal("signal:2", combined.SystemRowKey);
        Assert.Single(combined.ManualPlans!);
        Assert.Equal(1, board.Summary.Buys);
        Assert.Equal(1, board.Summary.ManualPlans);

        await harness.Service.HideAsync(UserId, combined.SystemRowKey!, CancellationToken.None);
        var afterHide = await harness.Service.GetAsync(UserId, CancellationToken.None);
        var manualOnly = afterHide.Rows.Single(r => r.Symbol == "BUY.TO");

        Assert.Equal("Manual", manualOnly.Category);
        Assert.True(manualOnly.HasManualPlan);
        Assert.Equal(0, afterHide.Summary.Buys);
        Assert.Equal(1, afterHide.Summary.ManualPlans);
    }

    [Fact]
    public async Task AuthoritativeAdvisory_IsProjectedWithoutChangingActionCenterEligibility()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.AdvisoryDecision = new FinalActionResultDto(
            "FFH.TO", SignalSources.Portfolio, 579, "Core",
            "Profit Protection Watch", "PROFIT PROTECTION WATCH", "Advisory", "Sell", "hold",
            "INFORMATIONAL", "ma-hold", "Constructive Extended", "Warning — Overbought Run",
            "Hold", "No Gap", "Review protection without selling", "Profitable Core holding is overextended.",
            false, 3000m, "FFH.TO", "CAD", IsActionable: false,
            ReasonCodes: [GateReasons.ProfitProtectionWatch],
            EvidenceAsOfUtc: DateTime.UtcNow.AddHours(-1));
        var before = await harness.Open.GetAsync(UserId, null, CancellationToken.None);

        var board = await harness.Service.GetAsync(UserId, CancellationToken.None);
        var row = board.Rows.Single(item => item.Symbol == "FFH.TO");

        Assert.Equal("Profit Protection Watch", row.AppAction);
        Assert.Equal("Watch", row.Category);
        Assert.Equal("AppAdvisory", row.ActionProvenance);
        Assert.Equal("Do not add; review position", row.ShortNextCondition);
        Assert.Contains("Profitable Core", row.Details.ActionReason);
        Assert.False(row.CandidateIsActionable);
        var after = await harness.Open.GetAsync(UserId, null, CancellationToken.None);
        Assert.Equal(before.Summary.EntryAdd, after.Summary.EntryAdd);
        Assert.Equal(before.Summary.TrimExit, after.Summary.TrimExit);
        Assert.Equal(before.Summary.RiskReview, after.Summary.RiskReview);
        Assert.Equal(before.Summary.TotalOpen, after.Summary.TotalOpen);
    }

    [Theory]
    [InlineData("Hold", "HOLD")]
    [InlineData("Hold / No Chase", "HOLD/NO CHASE")]     // healthy Core/Strategic uptrend
    [InlineData("Hold / Trail Stop", "HOLD/TRAIL STOP")] // healthy Swing uptrend
    [InlineData("Hold / Technical Caution", "HOLD/TECHNICAL CAUTION")]
    [InlineData("Hold / Overbought Caution — No Add", "HOLD/OVERBOUGHT CAUTION — NO ADD")]
    [InlineData("Hold / No Add", "HOLD/NO ADD")]
    public async Task OrdinaryHold_IsNotFloodedIntoTradingDecisions(string action, string actionId)
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.AdvisoryDecision = new FinalActionResultDto(
            "FFH.TO", SignalSources.Portfolio, 579, "Core",
            action, actionId, "Advisory", "Neutral", "hold", "INFORMATIONAL", "ma-hold",
            "Confirmed Constructive", "Uptrend", "Hold", "No Gap", "Hold",
            "Healthy holding.", false, 3000m, "FFH.TO", "CAD", IsActionable: false);

        var board = await harness.Service.GetAsync(UserId, CancellationToken.None);

        Assert.DoesNotContain(board.Rows, row => row.Symbol == "FFH.TO");
    }

    [Fact]
    public async Task ActionableRecommendation_TakesPrecedenceOverAdvisoryProjection()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Open.ExitAction = "EXIT / TAKE PROFIT";
        harness.Opportunities.AdvisoryDecision = new FinalActionResultDto(
            "EXIT.TO", SignalSources.Portfolio, 500, "Swing",
            "Hold / Profit Watch — No Add", "HOLD/PROFIT WATCH — NO ADD", "Advisory", "Neutral",
            "hold", "INFORMATIONAL", "ma-hold", "Constructive Extended", "Warning — Overbought Run",
            "Hold", "No Gap", "Protect", "Advisory context.", false, 20m, "EXIT.TO", "CAD",
            IsActionable: false);

        var rows = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Where(row => row.Symbol == "EXIT.TO").ToList();

        var row = Assert.Single(rows);
        Assert.Equal("EXIT / TAKE PROFIT", row.AppAction);
        Assert.Equal("SignalTracker", row.Source);
    }

    [Fact]
    public async Task ManualOnlyRow_ReusesExistingOpportunityLevels()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(79, "AVGO", "Swing", "ADD", "ADD on Pullback") with
        {
            EntryPrice = 390m,
            TargetPrice = 400m,
            Currency = "USD",
            LastQuotePrice = 397.86m,
            LastQuoteCurrency = "USD",
        });

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "AVGO");

        Assert.Equal(378.66m, row.PrimaryTechnicalLevel?.AnchorPrice);
        Assert.Equal(390m, row.TargetTechnicalLevel?.AnchorPrice);
        Assert.Equal(403m, row.ResistanceTechnicalLevel?.AnchorPrice);
        Assert.Contains(row.TechnicalLevels!, level =>
            level.Kind == "Support" && level.AnchorPrice == 378.66m);
        Assert.Equal("Current", row.TechnicalEvidenceState);
        Assert.NotEmpty(row.Details.ReasonsFor!);
        Assert.NotEmpty(row.Details.ReasonsAgainst!);
        Assert.DoesNotContain(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("not an authoritative app recommendation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ManualSell_UsesSellContextForSupplementaryEvidence()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(
            92, "EXIT.TO", "Swing", "SELL", "SELL / EXIT"));

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "EXIT.TO");

        Assert.Contains(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("My Plan context:", StringComparison.Ordinal)
            && reason.Contains("Price is above", StringComparison.Ordinal));
        Assert.DoesNotContain(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("not an authoritative app recommendation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EnsureTechnicalEvidence_ReusesCurrentOpportunityWithoutReanalysis()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(80, "AVGO", "Swing", "ADD", "ADD on Pullback"));

        var result = await harness.Service.EnsureTechnicalEvidenceAsync(
            UserId, "AVGO", CancellationToken.None);

        Assert.Equal(1, result.ReusedSymbols);
        Assert.Equal(0, harness.Technical.EnsureCalls);
    }

    [Fact]
    public async Task EnsureTechnicalEvidence_AnalyzesManualOnlySymbolWhenOpportunityIsMissing()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Plans.Items.Add(ManualPlan(80, "PMX.TO", "Swing", "BUY", "BUY on retest"));

        var result = await harness.Service.EnsureTechnicalEvidenceAsync(
            UserId, "PMX.TO", CancellationToken.None);

        Assert.Equal(1, result.RebuiltSymbols);
        Assert.Equal(1, harness.Technical.EnsureCalls);
        Assert.Equal("PMX.TO", harness.Technical.LastSymbol);
    }

    [Fact]
    public async Task AdvisoryRowWithManualPlan_KeepsThePlansPersistedTechnicalEvidence()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.AdvisoryDecision = new FinalActionResultDto(
            "FFH.TO", SignalSources.Portfolio, 579, "Core",
            "Profit Protection Watch", "PROFIT PROTECTION WATCH", "Advisory", "Neutral", "hold",
            "INFORMATIONAL", "ma-hold", "Constructive Extended", "Warning — Overbought Run",
            "Hold", "No Gap", "Review protection", "Profitable Core holding.",
            false, 3000m, "FFH.TO", "CAD", IsActionable: false);
        harness.Opportunities.RowsStale = true;
        harness.Plans.Items.Add(ManualPlan(81, "FFH.TO", "Core", "ADD", "ADD on Pullback"));
        harness.Technical.Latest["FFH.TO"] = new TradingDecisionTechnicalEvidenceSnapshotDto(
            "FFH.TO", "FFH.TO", "CA", "CAD",
            TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow, "Succeeded",
            TradingTechnicalEvidenceProjector.PolicyVersion, "hash",
            [
                new TradingDecisionTechnicalLevelDto(
                    "persisted-support", "Support", "VerifiedStructural", "Persisted support",
                    2900m, 2900m, 2900m, "CAD", "FFH.TO", "ListingComparable",
                    0m, 0m, 0m, 5m, true, null, "PM-009 snapshot",
                    TradingTechnicalEvidenceProjector.PolicyVersion,
                    TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow,
                    1m, [], "Monitor the persisted support."),
            ],
            null);

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "FFH.TO");

        Assert.Equal("AppAdvisory", row.ActionProvenance);
        Assert.True(row.HasManualPlan);
        Assert.Contains(row.TechnicalLevels!, level => level.LevelKey == "persisted-support");
        Assert.Equal("Succeeded", row.TechnicalEvidenceState);
    }

    [Fact]
    public async Task ManualOnlyRow_PrefersPersistedComparableSnapshotOverUnderlyingAnalysisBasis()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.SelfMappingUsesUnderlying = true;
        harness.Plans.Items.Add(ManualPlan(80, "AVGO", "Swing", "ADD", "ADD on Pullback"));
        harness.Technical.Latest["AVGO"] = new TradingDecisionTechnicalEvidenceSnapshotDto(
            "AVGO", "AVGO", "US", "USD",
            TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow, "Succeeded",
            TradingTechnicalEvidenceProjector.PolicyVersion, "hash",
            [
                new TradingDecisionTechnicalLevelDto(
                    "persisted-support", "Support", "VerifiedStructural", "Persisted support",
                    390m, 390m, 390m, "USD", "AVGO", "ListingComparable",
                    0m, 0m, 0m, 5m, true, null, "PM-009 snapshot",
                    TradingTechnicalEvidenceProjector.PolicyVersion,
                    TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow,
                    1m, [], "Monitor the persisted support."),
            ],
            null);

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "AVGO");

        Assert.Equal("persisted-support", row.PrimaryTechnicalLevel?.LevelKey);
        Assert.Equal("Succeeded", row.TechnicalEvidenceState);
    }

    [Fact]
    public async Task OwnedSwing_UsesPersonalEntryFallbackBeforeRiskPlanTarget()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Open.ExitAction = "EXIT / TAKE PROFIT";
        harness.Opportunities.RewardRisk = 0.24m;
        harness.Open.ExitContextJson = """
            {
              "finalActionReason":"Technical exit signal evaluated on 2026-12-24.",
              "trendShift":"Active Sell Trigger",
              "trendSetup":"Overbought Weakness Exit",
              "technicalFacts":{
                "priceStructure":{"keyLevelState":"RESISTANCE_TEST","keyLevelRole":"RESISTANCE"}
              }
            }
            """;
        harness.Swing.Rows.Add(RiskRow("EXIT.TO", 14.15m, 16.25m));
        harness.Plans.Items.Add(ManualPlan(78, "EXIT.TO", "Swing", "WATCH", "WATCH for Confirmation") with
        {
            StopPrice = 14.35m,
            TargetPrice = 99m,
        });

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "EXIT.TO");

        Assert.Equal("ManualPlan", row.TargetTechnicalLevel?.Source);
        Assert.Equal(99m, row.TargetTechnicalLevel?.AnchorPrice);
        Assert.Equal("DIRECTION UNVERIFIED", row.DecisionStatus);
        Assert.Equal("EXIT remains active; Target direction unverified; review plan", row.ShortNextCondition);
        Assert.Equal(14.15m, row.Details.SavedRisk.Single().PlannedStop);
        Assert.Equal(99m, row.ManualPlans!.Single().TargetPrice);
        Assert.Contains(row.TechnicalLevels!, level =>
            level.Kind == "Support" && level.AnchorPrice == 18m);
        Assert.Contains(row.TechnicalLevels!, level =>
            level.Kind == "PersonalInvalidation" && level.AnchorPrice == 14.35m);
        Assert.Contains(row.TechnicalLevels!, level =>
            level.Kind == "RiskPlanTarget" && level.AnchorPrice == 16.25m);
        Assert.Contains(row.Details.ReasonsFor!, reason => reason.Contains("Active Sell Trigger"));
        Assert.Contains(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("Price is above", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("New-entry reward/risk", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(row.Details.ExecutionGaps!, gap =>
            gap.Contains("NoValidStop", StringComparison.OrdinalIgnoreCase)
            || gap.Contains("DynamicStopMissing", StringComparison.OrdinalIgnoreCase)
            || gap.Contains("ATR %", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new DateOnly(2026, 12, 24), row.ActionEvidenceSession);
        Assert.NotNull(row.ActionEvaluatedAtUtc);
        Assert.DoesNotContain(row.Details.ReasonsFor!, reason => reason.Contains("evaluated on"));
    }

    [Fact]
    public async Task ConflictingSwingRiskTargets_MakeTargetUnavailable_WithExplicitGap()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Swing.Rows.Add(RiskRow("EXIT.TO", 14.15m, 16.25m));
        harness.Swing.Rows.Add(RiskRow("EXIT.TO", 14.15m, 16.75m) with
        {
            Account = "SECOND_ACCOUNT",
        });

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "EXIT.TO");

        Assert.Null(row.TargetTechnicalLevel?.AnchorPrice);
        Assert.Null(row.TargetTechnicalLevel);
        Assert.Contains(row.Details.ExecutionGaps!, gap =>
            gap.Contains("Multiple active Swing Risk Plan targets conflict", StringComparison.Ordinal));
    }

    [Fact]
    public void AvgoExit_KeepsAuthoritativeActionWhileWaitIsMonitoringOnly()
    {
        var resistance = new TradingDecisionTechnicalLevelDto(
            "avgo-resistance", "ResistanceTarget", "VerifiedStructural", "Resistance",
            15.23m, 15.23m, 15.23m, "CAD", "AVGO.TO", "ListingComparable",
            0.16m, 1.06m, null, 0.45m, true, null, "Current Decision Level",
            "pm029-technical", new DateOnly(2026, 12, 24), DateTime.UtcNow, 1m, [],
            "Review resistance; it is not an automatic exit.");

        var selected = TradingDecisionLevelSelectionPolicy.SelectResistance([resistance]);
        var condition = TradingDecisionLevelSelectionPolicy.ShortNextCondition(
            "WAIT", null, "Exit", false, "CAD", "EXIT / TAKE PROFIT");

        Assert.Same(resistance, selected);
        Assert.Equal("EXIT remains active", condition);
        Assert.Equal("WAIT", TradingDecisionLevelSelectionPolicy.InitialStatus(
            "Exit", false, false, "Current", null));
    }

    [Fact]
    public void BuyTrigger_DoesNotReuseCapturedResistance()
    {
        var resistance = new TradingDecisionTechnicalLevelDto(
            "alab-resistance", "ResistanceTarget", "CapturedThesis", "Resistance",
            207.44m, 207.44m, 207.44m, "USD", "ALAB", "ListingComparable",
            2m, 1m, null, null, true, null, "Current Decision Level",
            "v1", new DateOnly(2026, 12, 29), DateTime.UtcNow, 1m, [], "Review resistance.");
        var support = resistance with
        {
            LevelKey = "alab-support",
            Kind = "Support",
            Classification = "VerifiedStructural",
            Label = "Support",
            AnchorPrice = 195m,
        };

        Assert.Same(support, TradingDecisionLevelSelectionPolicy.SelectTrigger("Buy", [resistance, support], false));
        Assert.Same(resistance, TradingDecisionLevelSelectionPolicy.SelectResistance([resistance, support]));
        Assert.Null(TradingDecisionLevelSelectionPolicy.SelectTrigger("Buy", [resistance], false));
        Assert.Null(TradingDecisionLevelSelectionPolicy.SelectTrigger("Manual", [resistance], false));
    }

    [Fact]
    public void TechnicalAndPersonalLevelSelectors_DoNotOverwriteEachOther()
    {
        var technical = new TradingDecisionTechnicalLevelDto(
            "support", "Support", "VerifiedStructural", "Structural support",
            168.33m, 168.33m, 168.33m, "CAD", "CNR.TO", "ListingComparable",
            -10.58m, -5.91m, -2m, 5m, true, null, "Setup Quality",
            "v1", new DateOnly(2026, 12, 29), DateTime.UtcNow, 1m, [], "Monitor support.");
        var personalEntry = new TradingDecisionTechnicalLevelDto(
            "manual:4:PersonalEntry", "PersonalEntry", "UserEnteredPersonal", "My buy price",
            170m, 170m, 170m, "CAD", "CNR.TO", "Listing",
            -8.91m, -4.98m, null, null, true, null, "ManualPlan",
            null, null, null, null, [], "Monitor my buy price.");
        var personalTarget = new TradingDecisionTechnicalLevelDto(
            "manual:4:PersonalTarget", "PersonalTarget", "UserEnteredPersonal", "My profit target",
            190m, 190m, 190m, "CAD", "CNR.TO", "Listing",
            11.09m, 6.20m, null, null, true, null, "ManualPlan",
            null, null, null, null, [], "Monitor target.");

        Assert.Same(
            technical,
            TradingDecisionLevelSelectionPolicy.SelectTrigger(
                "Manual", [personalEntry, personalTarget, technical], false));
        Assert.Same(
            personalEntry,
            TradingDecisionLevelSelectionPolicy.SelectMyLevel(
                "Manual", [personalTarget, technical, personalEntry]));
        Assert.Equal(
            "PERSONAL LEVEL REACHED",
            TradingDecisionLevelSelectionPolicy.StatusFromState(
                new TradingDecisionRowDto(
                    "row", "row", "ManualPlan", "Manual", "CNR.TO", "CNR", "CNR.TO", false,
                    "Swing", false, "Buy", "No app recommendation", null, "ManualPlan",
                    null, null, null, false, null,
                    new TradingDecisionQuoteDto(178.91m, 0m, "CAD", "REGULAR", null, null, "Fresh", "Test"),
                    new TradingDecisionLevelsDto(null, null, null, null, null, null, null, "CAD", null, "Good", null, null, []),
                    null, null, null, null, null, null, "Normal", 1,
                    new TradingDecisionDetailsDto(null, null, [], [], [], null)),
                new TradingDecisionMonitorState
                {
                    SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
                    CurrentState = TradingDecisionMonitorStates.ZoneTouched,
                },
                false));
    }

    [Fact]
    public void MyLevel_LegacyTargetOnlyRemainsPersonalTarget()
    {
        var targetOnly = new TradingDecisionTechnicalLevelDto(
            "manual:legacy:PersonalTarget", "PersonalTarget", "UserEnteredPersonal",
            "My target level", 542m, 542m, 542m, "USD", "CAT", "Listing",
            0m, 0m, null, null, true, null, "ManualPlan",
            null, null, null, null, [], "Legacy saved target.");

        var selected = TradingDecisionLevelSelectionPolicy.SelectMyLevel("Manual", [targetOnly]);

        Assert.Same(targetOnly, selected);
        Assert.Equal("PersonalTarget", selected!.Kind);
        Assert.Equal(542m, selected.AnchorPrice);
    }

    [Fact]
    public async Task ReachedPersonalLevel_IsIndependentFromTechnicalStatusAndExposedInDetails()
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(91, "CNR.TO", "Non-Swing", "BUY", "BUY Starter Position") with
        {
            EntryPrice = 170m,
            EntryDirection = TradingDecisionTriggerDirections.Down,
            TargetPrice = 190m,
        };
        harness.Plans.Items.Add(plan);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "personal-cnr",
            UserId = UserId,
            Symbol = plan.Symbol,
            CompanyName = plan.CompanyName,
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
            LevelKey = $"manual:{plan.Id}:PersonalEntry",
            LevelKind = "PersonalEntry",
            Classification = "UserEnteredPersonal",
            Label = "My buy price",
            LowerPrice = 170m,
            UpperPrice = 170m,
            AnchorPrice = 170m,
            PriceBasis = "Listing",
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            EvidenceSession = new DateOnly(2026, 12, 29),
            PolicyVersion = TradingDecisionMonitorPolicy.PersonalPolicyVersion,
            EpisodeKey = "personal-cnr-episode",
            CurrentState = TradingDecisionMonitorStates.ZoneTouched,
            LastObservedPrice = 169.9m,
            LastQuoteTimestampUtc = DateTime.UtcNow.AddMinutes(-2),
            ManualPlanId = plan.Id,
            ManualIntent = plan.Intent,
            ManualAction = plan.ManualAction,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.Equal("PERSONAL LEVEL REACHED", row.DecisionStatus);
        Assert.Equal("My buy price reached; review plan", row.ShortNextCondition);
        Assert.Equal("No app recommendation", row.AppAction);
        Assert.NotNull(row.PersonalCondition);
        Assert.Equal("ENTRY REACHED", row.PersonalCondition.DisplayLabel);
        Assert.Equal(170m, row.TargetTechnicalLevel?.AnchorPrice);
    }

    [Fact]
    public async Task LegacyPersonalTargetReached_IsShownAsUnverified()
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(94, "CNR.TO", "Non-Swing", "BUY", "BUY Starter Position") with
        {
            EntryPrice = null,
            TargetPrice = 170m,
        };
        harness.Plans.Items.Add(plan);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "legacy-personal-target",
            UserId = UserId,
            Symbol = plan.Symbol,
            CompanyName = plan.CompanyName,
            Exchange = "Tsx",
            Currency = "CAD",
            SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
            LevelKey = $"manual:{plan.Id}:PersonalTarget",
            LevelKind = "PersonalTarget",
            Classification = "UserEnteredPersonal",
            Label = "My target level",
            LowerPrice = 170m,
            UpperPrice = 170m,
            AnchorPrice = 170m,
            PriceBasis = "Listing",
            TriggerDirection = TradingDecisionTriggerDirections.Up,
            EvidenceSession = new DateOnly(2026, 12, 29),
            PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
            EpisodeKey = "legacy-personal-target-episode",
            CurrentState = TradingDecisionMonitorStates.ZoneTouched,
            LastObservedPrice = 178.91m,
            LastQuoteTimestampUtc = DateTime.UtcNow.AddMinutes(-2),
            ManualPlanId = plan.Id,
            ManualIntent = plan.Intent,
            ManualAction = plan.ManualAction,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.Equal("DIRECTION UNVERIFIED", row.DecisionStatus);
        Assert.Equal("Target direction unverified; review plan", row.ShortNextCondition);
        Assert.Equal("DIRECTION UNVERIFIED", row.PersonalCondition!.State);
        Assert.Contains("Target direction is not recorded", row.PersonalCondition.Reason);
    }

    [Theory]
    [InlineData("ALAB", "BUY", 190)]
    [InlineData("ASTS", "BUY", 23)]
    [InlineData("CAT", "ADD", 542)]
    [InlineData("CNR.TO", "BUY", 170)]
    [InlineData("CP.TO", "SELL", 137)]
    public async Task LegacyTargetOnlyPlans_DoNotClaimAReachedCondition(
        string symbol, string intent, decimal price)
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(94, symbol, "Non-Swing", intent, "Review") with
        {
            EntryPrice = null,
            TargetPrice = price,
        };
        harness.Plans.Items.Add(plan);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = $"legacy-{symbol}",
            UserId = UserId,
            Symbol = symbol,
            SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
            LevelKey = $"manual:{plan.Id}:PersonalTarget",
            LevelKind = "PersonalTarget",
            AnchorPrice = price,
            PolicyVersion = TradingDecisionMonitorPolicy.PolicyVersion,
            CurrentState = TradingDecisionMonitorStates.ZoneTouched,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == symbol);

        Assert.Equal("DIRECTION UNVERIFIED", row.DecisionStatus);
        Assert.NotEqual("PERSONAL LEVEL REACHED", row.DecisionStatus);
        Assert.Equal("DIRECTION UNVERIFIED", row.PersonalCondition?.State);
        Assert.Equal(price, row.TargetTechnicalLevel?.AnchorPrice);
        Assert.Equal(price, row.ManualPlans!.Single().TargetPrice);
    }

    [Theory]
    [InlineData("PersonalEntry", "ENTRY REACHED", "My buy price reached")]
    [InlineData("PersonalTarget", "TARGET REACHED", "Saved personal target reached")]
    [InlineData("PersonalInvalidation", "STOP REACHED", "Personal stop condition reached")]
    public async Task VerifiedPersonalCondition_UsesItsOwnLevelWording(
        string kind, string label, string nextCondition)
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(95, "PMX", "Swing", "BUY", "Review") with
        {
            EntryPrice = kind == "PersonalEntry" ? 190m : null,
            EntryDirection = kind == "PersonalEntry" ? TradingDecisionTriggerDirections.Down : null,
            TargetPrice = kind == "PersonalTarget" ? 190m : null,
            TargetDirection = kind == "PersonalTarget" ? TradingDecisionTriggerDirections.Up : null,
            StopPrice = kind == "PersonalInvalidation" ? 190m : null,
            StopDirection = kind == "PersonalInvalidation" ? TradingDecisionTriggerDirections.Down : null,
        };
        harness.Plans.Items.Add(plan);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = $"verified-{kind}",
            UserId = UserId,
            Symbol = plan.Symbol,
            Currency = plan.Currency,
            SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
            LevelKey = $"manual:{plan.Id}:{kind}",
            LevelKind = kind,
            AnchorPrice = 190m,
            TriggerDirection = kind == "PersonalTarget" ? TradingDecisionTriggerDirections.Up
                : TradingDecisionTriggerDirections.Down,
            PolicyVersion = TradingDecisionMonitorPolicy.PersonalPolicyVersion,
            CurrentState = TradingDecisionMonitorStates.ZoneTouched,
            ManualIntent = plan.Intent,
            LastObservedPrice = 189m,
            LastQuoteTimestampUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.Equal("PERSONAL LEVEL REACHED", row.DecisionStatus);
        Assert.Equal(label, row.PersonalCondition?.DisplayLabel);
        Assert.Contains(nextCondition, row.ShortNextCondition);
    }

    [Fact]
    public async Task InitialSatisfiedStop_IsDisplayedWithoutClaimingANewCrossing()
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(96, "STOP", "Swing", "PROTECT", "Protect") with
        {
            StopPrice = 19m,
            StopDirection = TradingDecisionTriggerDirections.Down,
        };
        harness.Plans.Items.Add(plan);
        db.TradingDecisionMonitorStates.Add(new TradingDecisionMonitorState
        {
            MonitorKey = "initial-stop",
            UserId = UserId,
            Symbol = plan.Symbol,
            Currency = plan.Currency,
            SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
            LevelKey = $"manual:{plan.Id}:PersonalInvalidation",
            LevelKind = "PersonalInvalidation",
            AnchorPrice = 19m,
            TriggerDirection = TradingDecisionTriggerDirections.Down,
            PolicyVersion = TradingDecisionMonitorPolicy.PersonalPolicyVersion,
            CurrentState = TradingDecisionMonitorStates.ConditionSatisfied,
            LastObservedPrice = 18.9m,
            LastQuoteTimestampUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
            ManualIntent = plan.Intent,
        });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.Equal("PERSONAL CONDITION SATISFIED", row.DecisionStatus);
        Assert.Equal("STOP ALREADY SATISFIED", row.PersonalCondition?.DisplayLabel);
        Assert.Contains("no new crossing", row.ShortNextCondition, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no new crossing is claimed", row.PersonalCondition?.Reason);

        // A crossing recovered after an interruption says so in Review.
        var state = await db.TradingDecisionMonitorStates.SingleAsync();
        state.CurrentState = TradingDecisionMonitorStates.ZoneTouched;
        state.LastEventKey = "recovered";
        db.TradingDecisionMonitorEvents.Add(new TradingDecisionMonitorEvent
        {
            EventKey = "recovered", UserId = UserId, Symbol = plan.Symbol,
            ObservedReason = $"{TradingDecisionMonitorPolicy.MonitoringResumedPrefix} stop condition is now met.",
        });
        await db.SaveChangesAsync();

        var recovered = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.StartsWith(TradingDecisionMonitorPolicy.MonitoringResumedPrefix, recovered.PersonalCondition?.Reason);
    }

    [Fact]
    public async Task TechnicalStatus_PreservesCoexistingPersonalConditionForDetailsAndPhase5()
    {
        await using var db = Db();
        var harness = Create(db);
        var plan = ManualPlan(93, "AVGO", "Swing", "ADD", "ADD on Pullback") with
        {
            EntryPrice = 390m,
            EntryDirection = TradingDecisionTriggerDirections.Down,
            Currency = "USD",
            LastQuotePrice = 397.86m,
            LastQuoteCurrency = "USD",
        };
        harness.Plans.Items.Add(plan);
        var initial = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);
        var level = initial.PrimaryTechnicalLevel!;
        var quoteAt = DateTime.UtcNow.AddMinutes(-2);
        db.TradingDecisionMonitorStates.AddRange(
            new TradingDecisionMonitorState
            {
                MonitorKey = "phase7-technical-avgo",
                UserId = UserId,
                Symbol = plan.Symbol,
                CompanyName = plan.CompanyName,
                Exchange = "Nyse",
                Currency = "USD",
                SourceType = TradingDecisionMonitorSourceTypes.Technical,
                LevelKey = level.LevelKey,
                LevelKind = level.Kind,
                Classification = level.Classification,
                Label = level.Label,
                LowerPrice = level.AnchorPrice!.Value,
                UpperPrice = level.AnchorPrice.Value,
                AnchorPrice = level.AnchorPrice.Value,
                PriceBasis = level.PriceBasis,
                Atr = level.Atr,
                TriggerDirection = TradingDecisionTriggerDirections.Down,
                EvidenceSession = level.EvidenceSession!.Value,
                PolicyVersion = $"{TradingDecisionMonitorPolicy.PolicyVersion}|{level.PolicyVersion}",
                EpisodeKey = "technical-avgo-episode",
                CurrentState = TradingDecisionMonitorStates.SupportHeld,
                StateEnteredAtUtc = quoteAt,
                FirstTouchedAtUtc = quoteAt.AddMinutes(-10),
                FirstCrossedAtUtc = quoteAt.AddMinutes(-5),
                LastObservedPrice = 397.86m,
                LastQuoteTimestampUtc = quoteAt,
                LastProcessedAtUtc = quoteAt,
                UpdatedAtUtc = quoteAt,
            },
            new TradingDecisionMonitorState
            {
                MonitorKey = "personal-avgo",
                UserId = UserId,
                Symbol = plan.Symbol,
                CompanyName = plan.CompanyName,
                Exchange = "Nyse",
                Currency = "USD",
                SourceType = TradingDecisionMonitorSourceTypes.ManualPlan,
                LevelKey = $"manual:{plan.Id}:PersonalEntry",
                LevelKind = "PersonalEntry",
                Classification = "UserEnteredPersonal",
                Label = "My add price",
                LowerPrice = 390m,
                UpperPrice = 390m,
                AnchorPrice = 390m,
                PriceBasis = "Listing",
                TriggerDirection = TradingDecisionTriggerDirections.Down,
                EvidenceSession = new DateOnly(2026, 12, 30),
                PolicyVersion = TradingDecisionMonitorPolicy.PersonalPolicyVersion,
                EpisodeKey = "personal-avgo-episode",
                CurrentState = TradingDecisionMonitorStates.ZoneTouched,
                LastObservedPrice = 389.9m,
                LastQuoteTimestampUtc = quoteAt,
                LastProcessedAtUtc = quoteAt,
                ManualPlanId = plan.Id,
                ManualIntent = plan.Intent,
                ManualAction = plan.ManualAction,
                UpdatedAtUtc = quoteAt,
            });
        await db.SaveChangesAsync();

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == plan.Symbol);

        Assert.Equal("SUPPORT HELD", row.DecisionStatus);
        Assert.Equal("PERSONAL LEVEL REACHED", row.PersonalCondition?.State);
        Assert.NotNull(row.IntradayConfirmation);
    }

    [Fact]
    public void ExitWithPhase7Monitoring_KeepsAuthoritativeExitInNextCondition()
    {
        var approaching = TradingDecisionLevelSelectionPolicy.ShortNextCondition(
            "APPROACHING", null, "Exit", false, "CAD", "EXIT / TAKE PROFIT");
        var held = TradingDecisionLevelSelectionPolicy.ShortNextCondition(
            "BREAKOUT HELD", null, "Exit", false, "CAD", "EXIT / TAKE PROFIT");

        Assert.Contains("EXIT remains active", approaching);
        Assert.Contains("watch technical level", approaching);
        Assert.Contains("EXIT remains active", held);
        Assert.Contains("breakout held", held);
    }

    [Fact]
    public async Task StrategicEntry_DoesNotShowSwingOnlyStopGaps()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Open.BuyRole = "Strategic";

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "BUY.TO");

        Assert.Empty(row.Details.ExecutionGaps!);
        Assert.Contains(row.Details.ReasonsAgainst!, reason =>
            reason.Contains("RSI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StaleOpportunityEvidence_IsNotPresentedAsCurrentSupportingOrCounterEvidence()
    {
        await using var db = Db();
        var harness = Create(db);
        harness.Opportunities.RowsStale = true;

        var row = (await harness.Service.GetAsync(UserId, CancellationToken.None))
            .Rows.Single(item => item.Symbol == "EXIT.TO");

        Assert.DoesNotContain(row.Details.ReasonsFor!, reason =>
            reason.StartsWith("Supplementary Opportunity evidence", StringComparison.Ordinal));
        Assert.DoesNotContain(row.Details.ReasonsAgainst!, reason =>
            reason.StartsWith("Supplementary Opportunity evidence", StringComparison.Ordinal));
        Assert.Contains(row.Details.ExecutionGaps!, gap =>
            gap.Contains("Supplementary technical evidence is stale", StringComparison.Ordinal));
        Assert.Equal("Stale", row.TechnicalEvidenceState);
    }

    private static AppDbContext Db()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    internal static (
        TradingDecisionsService Service,
        FakeOpportunityService Opportunities,
        FakeMarketDataProvider Market,
        FakeTradingDecisionPlanService Plans,
        FakeOpenDecisionsService Open,
        FakeSwingTradingService Swing,
        FakeTechnicalEvidenceService Technical,
        FakePortfolioSnapshotService Portfolio) Create(AppDbContext db, IOpenDecisionsService? openDecisions = null)
    {
        var open = new FakeOpenDecisionsService();
        var opportunities = new FakeOpportunityService();
        var market = new FakeMarketDataProvider();
        var plans = new FakeTradingDecisionPlanService();
        var swing = new FakeSwingTradingService();
        var technical = new FakeTechnicalEvidenceService();
        var portfolio = new FakePortfolioSnapshotService();
        var service = new TradingDecisionsService(
            openDecisions ?? open,
            opportunities,
            portfolio,
            new FakeWatchlistSnapshotService(),
            swing,
            plans,
            technical,
            market,
            db,
            NullLogger<TradingDecisionsService>.Instance);
        return (service, opportunities, market, plans, open, swing, technical, portfolio);
    }

    private static FinalActionResultDto Advisory(string symbol, string action, int itemId, DateTime evidenceAt) =>
        new(
            symbol, SignalSources.Portfolio, itemId, "Core", action, action.ToUpperInvariant(), "Advisory",
            "Sell", "hold", "INFORMATIONAL", "ma-hold", "Uptrend", "Neutral", "Hold", "No Gap", "Protect",
            "Scan copy.", false, 20m, symbol, "CAD", EvidenceAsOfUtc: evidenceAt);

    private static PortfolioSummaryDto Holding(
        int id, string symbol, string role, string finalAction, DateTime publishedAt) =>
        new(new PortfolioItemDto(
            id, symbol, $"{symbol} Company", 10m, 10m, "Financials", "Insurance", false, false, null,
            DateTime.UtcNow.AddDays(-30), "OPEN", HoldingRole: role, FinalAction: finalAction,
            FinalActionUpdatedAt: publishedAt), null);

    internal static TradingDecisionPlanDto ManualPlan(
        long id, string symbol, string role, string intent, string action) =>
        new(
            id, symbol, $"{symbol} Company", role, intent, action, null, null, null, "CAD",
            null, null, "Review existing evidence.", null, false, true, null, null, symbol, "CA", "CAD",
            TradingDecisionIdentityStatuses.Verified, null, 20m, 1m, "CAD", "CLOSED",
            DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddDays(-2),
            DateTime.UtcNow.AddHours(-1), null, null, "version");

    private static OpenDecisionDto Decision(long id, string symbol, string action, string bucket) =>
        new(
            id, symbol, "Holding", "Swing", action, action, bucket, bucket == "RiskReview" ? "Urgent" : "Normal",
            "Authoritative reason", "Signal Tracker / EOD", "2026-12-24", DateTime.UtcNow.AddHours(-1),
            false, "Active", "Pending", 20m, "Live", "CurrentValid", 0, false, ["ACTION_REASON"], DateTime.UtcNow.AddHours(-2));

    private static SwingTradeRowDto RiskRow(string symbol, decimal stop, decimal target) =>
        new(
            $"test|TFSA|{symbol}", symbol, $"{symbol} Company", "TFSA", 1, [1],
            "App Signal", DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-10), DateTime.UtcNow.AddDays(-1), 10,
            "Persisted", null, 100m, 100m, false, 20m, "CAD", "Listing",
            20m, DateTime.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), "Stored", "Fixture", 2000m, 0m, 0m,
            stop, target, "Fixed", false, null, null, null, null, [], null, "Unknown", "Advisory", [],
            "Normal", 4, false, null, null, "PlannedStop", null, "Clear");

    internal sealed class FakeOpenDecisionsService : IOpenDecisionsService
    {
        public string? BuyContextJson { get; set; }
        public string? ExitContextJson { get; set; }
        public string ExitAction { get; set; } = "ExitAction";
        public string BuyRole { get; set; } = "Swing";
        public string ExitRole { get; set; } = "Swing";

        public Task<OpenDecisionsResponse> GetAsync(string userId, string? filter, CancellationToken ct = default) =>
            Task.FromResult(new OpenDecisionsResponse(
                new ActionSummaryDto(1, 0, 1, 2, DateTime.UtcNow, DateTime.UtcNow),
                [
                    Decision(1, "EXIT.TO", ExitAction, nameof(DecisionBucket.RiskReview)) with
                    {
                        Role = ExitRole,
                        TechnicalContextJson = ExitContextJson,
                    },
                    Decision(2, "BUY.TO", "BuyAction", nameof(DecisionBucket.EntryAdd)) with
                    {
                        Role = BuyRole,
                        TechnicalContextJson = BuyContextJson,
                    },
                ],
                new ValidationStatusDto("Validated", DateTime.UtcNow, DateTime.UtcNow, 0)));
    }

    internal sealed class FakeOpportunityService : IOpportunityService
    {
        public int SnapshotId { get; set; } = 42;
        public int RefreshCalls { get; private set; }
        public bool SelfMappingUsesUnderlying { get; set; }
        public decimal CurrentPrice { get; set; } = 20m;
        public string Currency { get; set; } = "CAD";
        public decimal? Target { get; set; } = 24m;
        public decimal? CredibleTarget { get; set; } = 22m;
        public decimal? RewardRisk { get; set; } = 2m;
        public bool RowsStale { get; set; }
        public FinalActionResultDto? AdvisoryDecision { get; set; }

        public Task<OpportunitySnapshotDto> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult(Snapshot());

        public Task<OpportunitySnapshotDto> RefreshAsync(string userId, CancellationToken ct = default)
        {
            RefreshCalls++;
            return Task.FromResult(Snapshot());
        }

        public Task<IReadOnlyList<OpportunityScanHistoryDto>> GetHistoryAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<OpportunityScanHistoryDto>>([]);

        public Task<OpportunityDetailDto?> GetDetailAsync(string userId, string symbol, int? snapshotId, CancellationToken ct = default) =>
            Task.FromResult<OpportunityDetailDto?>(null);

        public Task<IReadOnlyList<OpportunityDetailDto>> GetLatestDetailsAsync(
            string userId, CancellationToken ct = default)
        {
            if (AdvisoryDecision is null)
                return Task.FromResult<IReadOnlyList<OpportunityDetailDto>>([]);
            var row = Snapshot().Rows.First(item => item.Symbol == AdvisoryDecision.Symbol);
            return Task.FromResult<IReadOnlyList<OpportunityDetailDto>>(
                [new OpportunityDetailDto(
                    SnapshotId, row,
                    new ScoreResult(
                        ScorePerspective.Swing, "test", 70, 88, 70m, 80m, 100m,
                        ScoreStatus.Verified, ScoreBand.Attractive, [], []),
                    new ScoreResult(
                        ScorePerspective.Strategic, "test", 70, 88, 70m, 80m, 100m,
                        ScoreStatus.Verified, ScoreBand.Attractive, [], []),
                    null,
                    new TradeSetupResult(
                        SetupKind.ValidCandidate, 20m, 18m, 25m, "Fixture", 2m, 10m, 20m, 1m,
                        "CAD", [], null, null, null),
                    [AdvisoryDecision],
                    [],
                    new OpportunityEvidenceDto(
                        "test", "test", "test", "test", null, null, "Fixture", DateTime.UtcNow,
                        DateOnly.FromDateTime(DateTime.UtcNow),
                        TradingCalendar.TorontoDate(DateTime.UtcNow), null, null,
                        null, null, null, "CadConverted", DateTime.UtcNow,
                        "evaluation", DateTime.UtcNow, []))]);
        }

        private OpportunitySnapshotDto Snapshot() =>
            new(
                SnapshotId, "test", "synthetic", DateTime.UtcNow, DateTime.UtcNow,
                TradingCalendar.TorontoDate(DateTime.UtcNow), "Succeeded", null, null,
                new OpportunityUniverseCountsDto(1, 1, 1, 3), false, 0, false, false,
                [OpportunityRow("EXIT.TO", "Avoid"), OpportunityRow("BUY.TO", "ENTRY CANDIDATE"),
                    OpportunityRow("CAT.TO", "BUY WATCH"), OpportunityRow("AVGO", "WATCH"),
                    .. (AdvisoryDecision is null
                        ? Array.Empty<OpportunityRowDto>()
                        : [OpportunityRow(AdvisoryDecision.Symbol, "WAIT FOR PULLBACK")])]);

        private OpportunityRowDto OpportunityRow(string symbol, string candidateAction)
        {
            var score = new OpportunityScoreSummaryDto(72, 100m, "Verified", "Attractive", []);
            var candidate = new OpportunityCandidateDto(
                "Swing", candidateAction, candidateAction, candidateAction == "BUY WATCH" ? "Advisory" : "Entry",
                "ma-confirmed-buy", candidateAction != "BUY WATCH", "CurrentValid", "Fresh", "Candidate reason",
                ["CANDIDATE_REASON"], new OpportunityFitDto("Eligible", [], 2, 10, 8, 10, 15, 5));
            return new OpportunityRowDto(
                symbol, $"{symbol} Company", symbol, SelfMappingUsesUnderlying,
                symbol == "AVGO" ? "NYSE" : "TSX", symbol == "AVGO" ? "USD" : Currency, ["Fixture"],
                symbol == "EXIT.TO" || symbol == AdvisoryDecision?.Symbol, [], [AdvisoryDecision?.Role ?? "Swing"],
                "Swing", "Technology", "Software", "Fixture", score, score,
                new OpportunitySectorHeatDto(1m, 2m, 3m, 2m, "Matched", "Positive", 1, "TEST"),
                new OpportunitySetupDto(
                    "ValidCandidate", 20m, 18m, symbol == "AVGO" ? null : Target, "Resistance", RewardRisk, 10m, 20m, 10m,
                    symbol == "AVGO" ? "USD" : Currency, []),
                new OpportunityRiskDto("Low", 10m, 2m, false, "Risk to stop"),
                new OpportunityFitDto("Eligible", [], 2, 10, 8, 10, 15, 5),
                AdvisoryDecision is not null && symbol == AdvisoryDecision.Symbol
                    ? new OpportunityFinalActionDto(
                        "Single", AdvisoryDecision.FinalAction, AdvisoryDecision.FinalActionId,
                        AdvisoryDecision.Category, AdvisoryDecision.FinalActionClass, false,
                        AdvisoryDecision.EvaluationState, AdvisoryDecision.EvidenceHealth,
                        AdvisoryDecision.Reason, 1, [AdvisoryDecision.FinalAction])
                    : new OpportunityFinalActionDto("None", null, null, null, null, false, null, null, null, 0, []),
                new OpportunityIndicatorsDto(
                    symbol == "AVGO" ? 397.86m : CurrentPrice,
                    1m, 28m, 25m, 0.2m, 19m, 18m, 17m, 1m, 1.2m, 25m, 12m, 18m,
                    "Bull Turn", "Bullish", "Neutral", "None", 1m, 2m),
                new OpportunityFreshnessDto(
                    TradingCalendar.TorontoDate(DateTime.UtcNow), TradingCalendar.TorontoDate(DateTime.UtcNow),
                    DateTime.UtcNow.AddHours(-1), RowsStale, null, null),
                "Ok",
                SetupQuality: new SetupQualityResult(
                    "Poor", SetupQualityCalculator.PolicyVersion, true,
                    symbol == "AVGO" ? "USD" : "CAD", 20m, null, symbol == "AVGO" ? 378.66m : 18m,
                    TradingCalendar.TorontoDate(DateTime.UtcNow).AddDays(-3), 1m, CredibleTarget, "Resistance",
                    symbol == "AVGO" ? null : CredibleTarget,
                    symbol == "AVGO" ? 403m : 22m,
                    TradingCalendar.TorontoDate(DateTime.UtcNow).AddDays(-10), 2m, 1m,
                    TradingCalendar.TorontoDate(DateTime.UtcNow), DateTime.UtcNow.AddHours(-1),
                    ["NoValidStop", "StopOutsideVolatilityBand"]),
                CandidateActions: new OpportunityCandidateActionsDto(candidate, candidate with { Role = "Strategic" }));
        }
    }

    internal sealed class FakePortfolioSnapshotService : IPortfolioSnapshotService
    {
        public List<PortfolioSummaryDto> Items { get; } = [];
        public Task<IReadOnlyList<PortfolioSummaryDto>?> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PortfolioSummaryDto>?>(Items);
        public Task SaveAsync(string userId, IReadOnlyList<PortfolioSummaryDto> data, CancellationToken ct = default) => Task.CompletedTask;
        public Task PatchHoldingRoleAsync(string userId, int itemId, string holdingRole, CancellationToken ct = default) => Task.CompletedTask;
        public Task PatchFinalActionsAsync(string userId, IReadOnlyList<FinalActionSyncItem> items, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpsertItemsAsync(string userId, IReadOnlyList<PortfolioItemDto> items, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveItemAsync(string userId, int itemId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeWatchlistSnapshotService : IWatchlistSnapshotService
    {
        public Task<IReadOnlyList<WatchlistSummaryDto>?> GetLatestAsync(string userId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WatchlistSummaryDto>?>([]);
        public Task SaveAsync(string userId, IReadOnlyList<WatchlistSummaryDto> data, CancellationToken ct = default) => Task.CompletedTask;
    }

    internal sealed class FakeSwingTradingService : ISwingTradingService
    {
        public List<SwingTradeRowDto> Rows { get; } = [];

        public Task<OpenTradesResponse> GetOpenTradesAsync(CancellationToken ct = default) =>
            Task.FromResult(new OpenTradesResponse(
                new OpenTradesSummaryDto(Rows.Count, 0, [], DateTime.UtcNow, false, false), Rows, 2m, "test"));
        public Task<IReadOnlyList<JournalRowDto>> GetJournalAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<JournalRowDto>>([]);
    }

    internal sealed class FakeTradingDecisionPlanService : ITradingDecisionPlanService
    {
        public List<TradingDecisionPlanDto> Items { get; } = [];
        public Task<IReadOnlyList<TradingDecisionPlanDto>> GetActiveAsync(string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionPlanDto>>(Items);
        public Task<IReadOnlyList<TradingDecisionPlanDto>> GetArchivedAsync(string userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TradingDecisionPlanDto>>([]);
        public Task<TradingDecisionPlanDto> CreateAsync(string userId, CreateTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<TradingDecisionPlanDto> UpdateAsync(string userId, long id, UpdateTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<TradingDecisionPlanDto> ReplaceAsync(
            string userId, long id, ReplaceTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task ArchiveAsync(string userId, long id, ArchiveTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<TradingDecisionPlanDto> RestoreAsync(string userId, long id, RestoreTradingDecisionPlanRequest request, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<SeedTradingDecisionPlansResult> ReconcileApprovedAsync(string userId, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task UpdateQuoteSnapshotsAsync(
            string userId, IReadOnlyDictionary<string, StockQuote> quotes, DateTime fetchedAtUtc, CancellationToken ct) =>
            Task.CompletedTask;
    }

    internal sealed class FakeTechnicalEvidenceService : ITradingDecisionTechnicalEvidenceService
    {
        public int EnsureCalls { get; private set; }
        public string? LastSymbol { get; private set; }
        public Dictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto> Latest { get; } =
            new(StringComparer.OrdinalIgnoreCase);
        public Task<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>> GetLatestAsync(
            string userId, IReadOnlyCollection<string> symbols, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, TradingDecisionTechnicalEvidenceSnapshotDto>>(
                Latest.Where(item => symbols.Contains(item.Key)).ToDictionary(
                    item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase));
        public Task<RebuildTradingDecisionTechnicalEvidenceResult> RebuildAsync(
            string userId, IReadOnlyCollection<string> symbols, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<RebuildTradingDecisionTechnicalEvidenceResult> EnsureAsync(
            string userId, string symbol, CancellationToken ct)
        {
            EnsureCalls++;
            LastSymbol = symbol;
            return Task.FromResult(new RebuildTradingDecisionTechnicalEvidenceResult(
                1, 0, 1, 0, []));
        }
    }

    internal sealed class FakeMarketDataProvider : IMarketDataProvider
    {
        public int BatchCalls { get; private set; }
        public Task<Dictionary<string, StockQuote>> GetBatchQuotesAsync(IEnumerable<string> symbols, CancellationToken ct = default)
        {
            BatchCalls++;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Task.FromResult(symbols.ToDictionary(
                symbol => symbol,
                symbol => new StockQuote
                {
                    Symbol = symbol, CurrentPrice = 20.5m, ChangePercent = 1.25m, Currency = "CAD",
                    MarketState = "REGULAR", Timestamp = now, SourcePriceTimestamp = now,
                },
                StringComparer.OrdinalIgnoreCase));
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
}
