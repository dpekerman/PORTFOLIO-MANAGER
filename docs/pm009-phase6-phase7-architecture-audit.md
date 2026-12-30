# PM-009 Phase 6/7 Architecture Audit

**Audit date:** 2026-12-28  
**Mode:** read-only repository and local-database inspection  
**Scope:** Phase 6 automatic technical-level discovery and Phase 7 sustained intraday/volume confirmation

## Executive conclusion

**Phase 6 is mostly an integration task, not a new analysis-engine task.** The application already has:

- ad-hoc ticker analysis;
- completed-session filtering;
- daily OHLCV retrieval;
- support/resistance, reclaim/retest and ATR analysis;
- listing/currency identity resolution;
- a PM-009 technical-level projector;
- a persisted five-session technical-evidence snapshot;
- a per-user PM-009 monitoring contract.

The smallest Phase 6 change is to automatically invoke the existing read-only technical-evidence path after a manual plan is saved, without requiring the ticker to be in Portfolio or Watchlist and without publishing FINAL ACTION.

**Phase 7 is primarily a market-data availability and persistence task.** The current PM-009 monitor receives quote snapshots only. It does not receive or persist completed intraday OHLCV candles, cumulative volume observations, or historical same-time-of-day volume. A durable sustained-hold or relative-volume confirmation cannot be built reliably from the current `StockQuote` / five-minute quote snapshot alone.

Phase 6 can be implemented independently. Phase 7 can reuse current verified levels, but should begin with a provider/data-retention spike before state-machine thresholds are approved.

## Capability summary

| Capability | Status | Evidence |
| --- | --- | --- |
| Analyze arbitrary valid ticker | **EXISTING** | [`RsiScannerService`](../backend/PortfolioManager.Api/Services/RsiScannerService.cs) exposes `AnalyzeSymbolsReadOnlyAsync`. |
| Two-year daily OHLCV retrieval | **EXISTING** | [`YahooFinanceService`](../backend/PortfolioManager.Api/Services/YahooFinanceService.cs) requests Yahoo `interval=1d&range=2y`. |
| Completed-session filtering | **EXISTING** | Scanner `completedSessionsOnly`; [`TradingCalendar`](../backend/PortfolioManager.Api/Services/TradingCalendar.cs) supplies last completed/closed session. |
| Support/resistance/retest/ATR evidence | **EXISTING** | [`SetupQualityCalculator`](../backend/PortfolioManager.Api/Services/Opportunities/SetupQualityCalculator.cs), [`ChannelAnalysisService`](../backend/PortfolioManager.Api/Services/ChannelAnalysisService.cs), [`TradingTechnicalEvidenceProjector`](../backend/PortfolioManager.Api/Services/Opportunities/TradingTechnicalEvidenceProjector.cs). |
| Listing/currency comparability | **EXISTING** | [`SecurityAnalysisResolver`](../backend/PortfolioManager.Api/Services/SecurityAnalysisResolver.cs) and PM-009 projector `ListingComparable` / `Analysis` basis. |
| Manual technical-evidence persistence | **EXISTING / UNDERUSED** | [`TradingDecisionTechnicalSnapshot`](../backend/PortfolioManager.Api/Models/TradingDecisionTechnicalSnapshot.cs) and [`TradingDecisionTechnicalEvidenceService`](../backend/PortfolioManager.Api/Services/TradingDecisionTechnicalEvidenceService.cs). Local DB currently has 0 rows. |
| Automatic analysis after manual-plan save | **MISSING** | Manual-plan save reloads the board but does not invoke technical evidence rebuild. |
| Completed intraday candle stream | **PARTIALLY EXISTING** | A scanner recovery helper can request Yahoo 1-minute data for `range=5d`, but only after a closed session and only to reconstruct a bad daily high/low. It is not a reusable intraday service. |
| 5-minute OHLCV candle model/API | **MISSING** | No IMarketDataProvider method and no domain/persistence entity for intraday bars. |
| Cumulative intraday volume in `StockQuote` | **MISSING** | Yahoo response contains `regularMarketVolume`, but `StockQuote` does not carry it and `MapQuoteItem` does not persist it. |
| Historical same-time-of-day volume | **MISSING** | No intraday historical table, no comparable elapsed-session profiles, no same-bucket baseline. |
| Persisted consecutive-candle evidence | **MISSING** | `TradingDecisionMonitorState` keeps current quote/state, not candle history or confirmation counters. |
| Exchange-specific intraday session handling | **EXISTING** | `TradingCalendar` and `TradingDecisionIntradayQuoteValidator` support NYSE/TSX regular sessions, holidays, early closes and provider timestamps. |
| PM-009 five-minute single scheduler | **EXISTING** | `SwingAlertCheckRunner` unions Swing and PM-009 symbols and fetches one batch quote cycle. |
| Authoritative FINAL ACTION separation | **EXISTING** | `ProcessEodConfirmationAsync` creates PM-009 authoritative events from the completed Final Action snapshot; intraday tests never write FINAL ACTION. |

## Phase 6 — existing architecture

### 1. Historical data acquisition

`YahooFinanceService.GetDailyClosesAsync(symbol)` already retrieves:

- approximately two years of daily candles;
- Open / High / Low / Close;
- Volume;
- provider currency;
- source timestamps.

The result is `MarketDailyClose`. The scanner and Opportunity service validate the candle series before technical analysis.

The raw daily series is not stored in a dedicated market-history table. It is fetched into memory during scans/Opportunity refreshes. Derived evidence is persisted in Opportunity and PM-009 snapshots, not raw OHLCV bars.

### 2. Arbitrary ticker analysis

`IRsiScannerService.AnalyzeSymbolsReadOnlyAsync` accepts an arbitrary symbol list. It:

- resolves listing/analysis identity;
- groups symbols by analysis ticker;
- fetches/analyzes in batches;
- does not enrich or persist staged signal lifecycle records in read-only mode;
- supports `completedSessionsOnly=true`.

Therefore, the ticker does not need to exist in Portfolio or Watchlist if the caller passes a valid ticker and identity resolution succeeds.

The current PM-009 evidence service deliberately adds one boundary: `RebuildAsync` only permits symbols belonging to active manual plans. That is a safe ownership/authorization rule and should remain.

### 3. Technical evidence generation

Existing path:

```text
Manual symbol
  -> SecurityAnalysisResolver
  -> IRsiScannerService.AnalyzeSymbolsReadOnlyAsync(... completedSessionsOnly=true)
  -> RsiScanResult
  -> SetupQuality/Channel/PriceStructure evidence
  -> TradingTechnicalEvidenceProjector
  -> TradingDecisionTechnicalLevelDto[]
```

`TradingTechnicalEvidenceProjector` currently produces:

- Current decision Retest/Support/Resistance/Invalidation levels;
- Setup Quality support;
- Setup Quality resistance;
- proposed technical stop;
- credible target where verified.

Every level carries:

- classification;
- price and range;
- listing currency;
- analysis/listing security;
- comparability;
- distance;
- ATR;
- evidence session;
- source and policy version.

### 4. Verified structure and safe failure

`SetupQualityCalculator.ConfirmStructure` rejects:

- no scan or wrong session;
- unverified currency;
- unverified timestamps;
- fewer than five usable bars for its structural check;
- duplicate/session gaps;
- unavailable or reconstructed OHLCV without provenance;
- ATR absence;
- currency mismatch.

It derives the nearest confirmed, unbroken swing support and resistance only from history up to the expected session. It does not fabricate missing levels. This is the right foundation for Phase 6.

### 5. Persistence and invalidation

`TradingDecisionTechnicalSnapshot` persists:

- user and trading symbol;
- analysis identity/currency;
- evidence session;
- computed timestamp;
- evidence version;
- input hash;
- snapshot JSON;
- optional error summary.

`TradingDecisionTechnicalEvidenceService`:

- reuses an identical evidence-session/input hash;
- keeps the latest five snapshots per symbol;
- can return `Unavailable` with an explicit error;
- uses a per-user semaphore to prevent overlapping rebuilds.

Local read-only verification currently shows 0 persisted PM-009 technical snapshots even though 7 active manual plans exist. Current manual evidence therefore depends either on Opportunity reuse or an explicit “Rebuild Technical Evidence” action.

### 6. Gap in Phase 6

The missing integration is workflow automation:

1. Manual plan is created or updated.
2. The store reloads the board.
3. No symbol-specific technical evidence analysis is started.
4. The user must invoke the global rebuild action manually.

### 7. Smallest recommended Phase 6 change

No new database migration is initially required.

Recommended flow:

```text
Manual plan save succeeds
  -> immediately return plan/close dialog
  -> detached async "analyze one symbol" request
  -> if Opportunity exact-row evidence exists: reuse it
  -> else call TradingDecisionTechnicalEvidenceService for this active plan
  -> persist/reuse TradingDecisionTechnicalSnapshot
  -> notify frontend store through normal reload/refresh
```

Required code surfaces:

- extend the existing technical-evidence service with a single-symbol operation;
- add a PM-009 endpoint for that operation;
- invoke it after create/update as a non-blocking store refresh;
- show `Analyzing`, `Unavailable`, `Identity required`, or `Insufficient history`;
- keep manual prices and wording authoritative over personal fields;
- do not await analysis before saving the manual plan.

If a durable background queue is later required, reuse the existing `TradingDecisionTechnicalEvidenceService` and its semaphore rather than introduce another scheduler. A frontend-detached request is sufficient for first delivery, but is not restart-safe. A persisted job table should only be added if UAT demonstrates browser disconnects are material.

### Phase 6 decisions

- **Complexity:** Small to medium.
- **Migration:** none for the first implementation.
- **Major dependency:** identity mapping for CDRs/underlying listings.
- **Main risk:** provider throttling and duplicate requests for popular manual symbols.
- **Acceptance:** valid ticker receives only verified support/resistance/retest evidence; unavailable evidence is explicit; FINAL ACTION and Signal Audit remain unchanged.

## Phase 7 — current intraday capability

### 1. Current quote path

`YahooFinanceService.GetBatchQuotesAsync` uses the Yahoo quote endpoint in batches of up to 50 symbols. It supplies:

- price, day high/low/open, change;
- market state;
- provider timestamp;
- currency;
- instrument metadata.

Yahoo's quote payload requests `regularMarketVolume`, but `StockQuote` has no volume field and `MapQuoteItem` does not map it. PM-009 therefore cannot currently use cumulative session volume.

`SwingAlertCheckRunner` is the single five-minute authority. It unions Swing and PM-009 symbols and fetches one quote batch.

### 2. Existing quote validation

`TradingDecisionIntradayQuoteValidator` verifies:

- quote identity matches the listing;
- currency matches;
- REGULAR market state;
- regular-session window;
- provider timestamp exists;
- timestamp is not future or outside session;
- current listed exchange date;
- maximum age;
- provider timestamp progression for delayed feeds.

`SwingQuoteObservations` stores only:

- latest provider timestamp;
- last advancement;
- last observation;
- sample count;
- age statistics.

It does not store observed prices or volume samples.

### 3. Current PM-009 state machine

The persisted state tracks:

- target and level identity;
- source/classification;
- ATR and direction;
- current/previous state;
- first touched/crossed;
- latest quote/time;
- event and episode identity.

Current transitions:

```text
WAIT
 -> APPROACHING
 -> SUPPORT_TEST / BREAKOUT_TEST
 -> CONFIRMATION_PENDING
 -> INVALIDATED / SETUP_FAILED
 -> WAIT with EpisodeSequence increment on re-arm
```

This is sufficient for quote threshold observation, not for candle confirmation. It has no:

- completed candle sequence;
- confirmed close count;
- minimum/maximum interval timestamps;
- cumulative volume;
- elapsed-session baseline;
- relative-volume metric.

### 4. Verified but limited intraday OHLC capability

`RsiScannerService.RecoverSessionRangeAsync` already calls Yahoo chart with:

```text
interval=1m
range=5d
```

It validates all minute slots for a completed historical session, checks Open/High/Low/Close consistency and reconstructs a daily high/low. It is:

- **EXISTING** for one narrow use case;
- **PARTIALLY EXISTING** as a provider parsing pattern;
- **MISSING** as a reusable intraday candle service;
- **MISSING** as persisted storage.

The code does not prove Yahoo 5-minute interval behavior, historical range availability beyond this 5-day path, or provider limits for repeated live requests.

### 5. Volume status

The scanner can read daily candle volume and computes:

- 20-day average full-session volume;
- current daily volume ratio;
- an intraday full-session volume projection using a fixed 30-minute U-curve.

That is suitable only for the current daily/EOD signal logic. It is not same-time-of-day relative volume:

- no prior-session minute buckets;
- no comparison by elapsed regular-session time;
- no cumulative volume series;
- no stored `regularMarketVolume` on `StockQuote`.

Therefore, current volume is **insufficient for Phase 7 relative-volume confirmation**.

## Proposed Phase 7 confirmation architecture

Recommended data path:

```text
Five-minute Swing/PM-009 scheduler
 -> shared quote batch
 -> quote validation
 -> for APPROACHING/TEST targets only:
      IntradayBarService
        -> provider 1m or validated 5m completed bars
        -> current session + prior comparable sessions
        -> persisted IntradayCandle table/cache
 -> IntradayConfirmationEvaluator
      -> no-look-ahead completed-bar evidence
      -> PM-009 state transition
 -> event/outbox/UI
```

Do not create a second scheduler. Intraday bar acquisition should be conditional:

- all normal targets still use the shared quote;
- bar acquisition runs only for symbols near a level or in a test state;
- one cached result per symbol/session/bucket;
- no parallel duplicate provider calls.

### State semantics

Keep existing authoritative EOD semantics separate.

| State | Meaning |
| --- | --- |
| WAIT | no active condition |
| APPROACHING | quote is within the provisional approach window |
| SUPPORT_TEST | level entered; no completed confirmation yet |
| BREAKOUT_TEST | level reclaimed/broken with quote/buffer evidence |
| CONFIRMATION_PENDING | existing authoritative EOD confirmation pending; do not overload |
| INTRADAY_CONFIRMING | one or more completed candles support the hypothesis, but required persistence is incomplete |
| INTRADAY_CONFIRMED | a technical observation is confirmed for the tested level; not an authoritative BUY/SELL |
| INVALIDATED | completed candle confirms failure |
| WAIT + new episode | re-arm after valid clearance |

`INTRADAY_CONFIRMED` must never update FINAL ACTION or create a “confirmed BUY.” It can create `TECHNICAL REVIEW` events and UI context only.

### Candidate confirmation rules

Numerical thresholds remain pending. Conceptually:

- **Support hold:** completed candle closes at/above support, with allowed wick tolerance expressed in ATR; require a consecutive count or elapsed-bar set.
- **Breakout/reclaim:** completed candle closes at/above the level plus buffer; next completed candle does not invalidate.
- **Failure/invalidation:** completed close through the opposite side by a configured buffer.
- **Relative volume:** current cumulative volume through the same regular-session minute divided by a robust baseline of prior sessions at that minute.
- **No look-ahead:** only candle buckets with end time <= provider observation time are eligible.

Alternative A — quote observations only:

- **Benefit:** no new provider work.
- **Risk:** cannot prove completed-candle support, sustained hold, or volume.
- **Decision:** not sufficient for Phase 7.

Alternative B — provider replay on demand, no persistence:

- **Benefit:** smallest code footprint.
- **Risk:** restarts re-fetch, provider throttling, inconsistent snapshot, expensive prior-day replay.
- **Decision:** acceptable for a short data spike only, not production confirmation.

Alternative C — persisted intraday bars plus recomputed confirmation (recommended):

- **Benefit:** restart-safe, auditable, deterministic replay, no extra monitor-state counters required.
- **Risk:** one new table/migration and retention management.
- **Decision:** recommended for durable Phase 7.

## New persistence recommended for Phase 7

One table is genuinely useful:

```text
IntradayCandles
- Symbol
- Exchange
- Currency
- SessionDate
- IntervalMinutes
- BucketStartUtc
- BucketEndUtc
- Open / High / Low / Close / Volume
- IsComplete
- ProviderTimestampUtc
- Source
- unique key (Symbol, SessionDate, IntervalMinutes, BucketStartUtc, Source)
```

Retention can be short and bounded, for example only what the approved relative-volume lookback needs. Exact retention is a user decision.

The existing `TradingDecisionMonitorState`, event `ReasonsJson`, and `TradingDecisionMonitorEvent` can carry transition results. A separate confirmation-state table may be unnecessary because consecutive evidence can be recomputed from candles and the current state/event episode.

**Migration requirement:** recommended for reliable/restart-safe Phase 7; not required for Phase 6.

## Performance and provider implications

- Yahoo quote batch already supports 50 symbols and remains the first source for liveness.
- Intraday chart is per symbol; do not request candles for every monitored target.
- Restrict candle calls to APPROACHING and test states.
- Cache the current session per symbol and fetch only when a new bucket is due.
- Fetch prior-session baselines once per session, not every five minutes.
- Enforce polite concurrency and timeout/failure isolation.
- Record provider timestamp and source per candle.
- Preserve the existing five-minute scheduler; do not create a second timer.

## Angular / UI implications

Existing Trading Decisions DTOs already carry:

- Trigger/Target/Resistance;
- Status and Next Condition;
- technical evidence details;
- monitor quote timestamps.

Phase 7 should add compact derived fields, not raw candle rows to the main board:

- confirmation kind;
- completed candle count;
- relative-volume status/value if available;
- invalidation/confirmation reason;
- last qualifying candle timestamp.

The existing global refresh and PM-009 store can consume the updated row without page polling. Do not place chart histories in the main response unless a details panel explicitly requests them.

## Testing strategy

### Deterministic unit

- completed versus incomplete candle eligibility;
- close relative to level and ATR tolerance;
- consecutive candle counts;
- breakout and support failure;
- manual direction;
- no-look-ahead filter;
- missing volume;
- stale provider timestamp.

### Historical replay

- run the state machine through stored candle sequences;
- replay a gap-through;
- false breakout;
- wick-only failure;
- support hold/reclaim;
- failed support;
- EOD authoritative action separate from intraday state.

### Persistence/restart

- state/event continuity;
- repeated provider response;
- candle dedupe;
- economic notification dedupe;
- crash between candle insert and state transition;
- no duplicate outbox delivery.

### Market coverage

- TSX and NYSE session dates;
- early closes;
- holidays;
- CDR listing CAD versus underlying USD;
- currency comparability.

### Real-market acceptance

- every confirmation cites completed candles and provider times;
- no incomplete candle changes the state;
- no technical observation is shown as authoritative BUY/SELL;
- missing-volume confirmation remains explicitly unavailable;
- repeated five-minute observations do not create duplicate notifications;
- restart produces the same result when candles are replayed.

## Decisions required

1. Whether Phase 6 starts automatically after manual-plan save or remains an explicit “analyze” action.
2. Whether `INTRADAY_CONFIRMED` should be a displayed technical status or only details/evidence.
3. Yahoo interval: 1-minute aggregation to 5-minute buckets versus a direct 5-minute endpoint spike.
4. Number and definition of prior sessions used for relative-volume baseline.
5. Whether relative volume is required for confirmation or advisory-only.
6. Candle/volume retention duration.
7. Numerical candle count, ATR tolerance and invalidation buffers.
8. Whether CDRs use listing CAD bars only for Phase 7, or underlying bars only as secondary non-comparable evidence.

## Phase relationship

Phase 6 is independently implementable and relatively small because the daily analysis foundation already exists.

Phase 7 has hard data dependencies:

- current code has no reusable persisted intraday OHLCV;
- no same-time volume baseline;
- no completed-candle transition state.

The phases should not be combined into one monolithic change. Complete Phase 6 first, then run a narrow Phase 7 data spike for one US symbol and one CAD listing. The state-machine extension should start only after that spike proves completed candle and volume availability. Both can reuse one shared “technical evidence to PM-009 target” contract, so the shared foundations do not need to be duplicated.
