# PM-009 Decision Integrity and UX Remediation

## Scope

This remediation preserves the authoritative FINAL ACTION engine, Phase 4 monitoring state machine, Phase 5 outbox, and all activation gates. It does not add a database schema, run monitoring, or enable email delivery.

## Confirmed defects

| Defect | Correction |
| --- | --- |
| A self-mapping such as `PG -> PG` was treated as an underlying/CDR analysis | Self-mappings are normalized to native listing identity and native exchange/currency. |
| Canadian vendor `ETF` classifications could hide operating-company CDRs such as AVGO, FTNT, KKR, and PYPL | A narrow Canadian-listing heuristic retains genuine funds/indices/trusts as ETFs and identifies named operating companies as CDR-like. |
| Opportunity identity exposed analysis basis without an explicit listing identity | `ListingExchange` and `ListingCurrency` are retained separately. |
| CDR listing prices could fall back to the underlying analysis price when a stored quote was absent | Analysis-basis Opportunity prices are never substituted for a CDR listing quote. |
| The board selected generic current technical evidence rather than the level captured with an authoritative entry signal | Captured support/retest evidence from Signal Tracker is projected as `CapturedThesis`; current evidence remains secondary. |
| A mixed reason list placed execution gaps beside true opposing evidence | Details now separate Reasons FOR, Reasons AGAINST, and Execution Gaps. |
| The board repeated role/management/watch-level prose in wide columns | The grid is now Ticker, Action, Price, Trigger, Target, Distance, Status, Next Condition, My Plan, Review. |

## Decision-level selection policy

1. BUY/ADD prefers a comparable captured signal-time support/retest level for the authoritative decision.
2. The policy then permits current comparable `RetestZone`, support, breakout/reclaim, or explicit personal entry evidence.
3. EXIT/RISK prioritizes explicit personal invalidation, then technical invalidation or support.
4. Targets come only from a comparable explicit personal target or a verified structural Trade Setup target.
5. Provisional, unavailable, or cross-basis levels are never presented as a distance to a listing quote.
6. Ambiguous CDR basis produces `—` for Trigger/Distance and a `DATA ISSUE` status.
7. Manual levels remain personal evidence and cannot replace authoritative FINAL ACTION.

## Status semantics

| Status | Meaning |
| --- | --- |
| `WAIT` | No persisted transition; monitor the selected condition. |
| `TESTING` | A persisted touch/support/breakout state exists; not an authoritative confirmation. |
| `PENDING` | Confirmation is pending. |
| `CONFIRMED` | A matching authoritative EOD entry event was persisted after publication. |
| `FAILED` | A persisted invalidation/setup-failure state exists. |
| `REVALIDATE` | Technical evidence is stale. |
| `DATA ISSUE` | No comparable trigger or basis is defensibly available. |
| `MANUAL` | Personal-plan review only; not an app recommendation. |

## Evidence provenance

- **Captured thesis:** immutable Signal Tracker `technicalFacts.priceStructure` from the FINAL ACTION event.
- **Current technical:** the latest immutable Opportunity/technical snapshot.
- **Personal:** user-entered plan Entry/Target/Stop, explicitly illustrative when marked.
- **Listing quote:** Portfolio/Watchlist stored or quote-refresh value for the listed symbol and currency.
- **Action:** authoritative FINAL ACTION from Signal Tracker; never inferred from the displayed technical level.

## Required regression examples

- `PG`: native USD self-mapping is not a CDR; captured support around US$175.40765 can be selected while the newer setup-quality support remains secondary evidence.
- `MCD.TO`: C$23.91 listing quote must not be compared with US$286-class underlying evidence; Trigger and Distance are unavailable until a defensible CAD basis exists.
- `AVGO.TO`: authoritative Exit / Take Profit provenance remains; `STOP_EVIDENCE_UNVERIFIED` is an Execution Gap, not a trade recommendation or opposing technical conclusion.
- `QSR.TO`: native TSX/CAD evidence remains directly comparable.

## Schema and activation result

No schema change is required for this remediation. No migration was generated or modified. Monitoring, live delivery, and Shadow activation remain unchanged and disabled unless separately authorized.

## Verification review — 2026-12-27

### Verdict

**Conditional approval, not final closure.** The Trading Decisions projection, captured-PG selection, CDR no-cross-basis guard, compact UX, and price-touch semantics have direct evidence. The current persisted Opportunity snapshot predates the remediation, so AVGO.TO still appears as ETF/NotEvaluated until a successful Opportunity refresh. In addition, the CDR fallback is a deterministic instrument heuristic, not a complete provider-verified Canadian CDR registry. Those two points prevent final closure of “all CDRs scored correctly.”

### Core source-diff review

1. [SecurityAnalysisResolver.cs](../backend/PortfolioManager.Api/Services/SecurityAnalysisResolver.cs): a `PG -> PG` self-mapping now resolves as native PG (US/USD) rather than an underlying/CDR relationship.
2. [OpportunityService.cs](../backend/PortfolioManager.Api/Services/Opportunities/OpportunityService.cs): likely Canadian CDR listings are classified as `CDR` before PM-036 scoring. A blank company name remains safe, and names containing ETF/FUND/INDEX/TRUST/UNITS/PORTFOLIO remain ETF. Listing exchange/currency are separated from analysis exchange/currency.
3. [TradingDecisionsService.cs](../backend/PortfolioManager.Api/Services/TradingDecisionsService.cs): captured Signal Tracker levels are projected, unsafe analysis-price quote fallback is blocked, legacy PG self-mappings are normalized read-only, persisted Phase 4/EOD state is mapped to UI status, and reasons are separated.
4. [trading-decisions-grid.component.html](../frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-grid.component.html) and SCSS: compact columns, no action ellipsis, row-aligned actions, Trigger/Target/Distance/Status/My Plan, handset `My Plan` retention.
5. [trading-decision-details.component.html](../frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decision-details.component.html): separate FOR, AGAINST and Execution Gaps, plus captured versus current technical evidence.

No migration or activation file changed.

### CDR scoring path

The PM-036 exclusion is in `OpportunityScoringEngine`: instrument types `ETF`, `MUTUALFUND`, and `CLOSEDENDFUND` return `NotEvaluated / EtfScoringDeferred`. On an Opportunity refresh, `OpportunityService.ResolveInstrumentType` now runs before scoring and returns `CDR` for AVGO.TO, FTNT.TO, KKR.TO and PYPL.TO when the Canadian listing is vendor-labelled ETF and the operating-company name does not contain fund terminology. The scoring engine therefore does not take its ETF early-return branch for those four rows.

The existing real-ETF regression examples BTCC.TO, HUN.TO, TDOC.TO and XGD.TO still resolve to ETF and remain `NotEvaluated`.

Evidence: 109 focused resolver/CDR/decision tests passed, including:

- AVGO.TO / FTNT.TO / KKR.TO / PYPL.TO: resolved `CDR`, and Swing status is not `NotEvaluated`.
- BTCC.TO / HUN.TO / TDOC.TO / XGD.TO: remain `ETF` and retain `EtfScoringDeferred`.
- Unknown/blank Canadian listing identity: does not receive the CDR override.
- PG self-mapping: `UsesUnderlyingSecurity=false`, native US/USD.

Limitation: this is a deterministic heuristic over symbol suffix, vendor type and company-name terms. It is not proof of a complete issuer-verified CDR catalogue. Ambiguous operating-company identities can still need an explicit mapping/reference record rather than automatic CDR certification.

### Actual local-data evidence

Read-only SQL checks used local `PortfolioManagerLocal`, snapshot ID 75 (2026-12-24).

#### PG

- Signal event 300: `FA:STARTER ENTRY`, Strategic, Active.
- Captured quote: **US$176.49**.
- Captured `priceStructure`: **US$175.40765**, `SUPPORT_TEST`, role `SUPPORT`, quality 100, ATR 2.4192875.
- Newer Opportunity structural support: **US$170.94**.
- Existing snapshot incorrectly contains old `usesUnderlying=true`, but symbols are both `PG`; the Trading Decisions read path now normalizes that legacy self-map to native USD/USD.
- A backend test using these exact values proves:
  - selected Trigger = **US$175.40765**;
  - comparable = `true`;
  - distance = **-0.61%**;
  - Target is absent rather than fabricated;
  - status is `WAIT`, not confirmed.

The live UI was not opened because the local API/frontend were stopped during this review. This is end-to-end service projection evidence from an exact-value test plus SQL source evidence, not a browser UAT screenshot.

#### MCD.TO

- Active event 302: `FA:STARTER ENTRY`.
- Technical/captured basis: **USD**, underlying `MCD`, captured level **US$286.4558**.
- Stored listing quote: **C$23.91 CAD**.
- `UsesUnderlying=true`; the level is non-comparable to the listing quote.
- Selection test proves Trigger = `null`; display is `—`; status = `DATA ISSUE`; next condition = “Validate CAD basis”.

#### AVGO.TO

- Active event 290 remains `FA:EXIT/TAKE PROFIT`.
- Signal/listing basis: **C$15.065 CAD**.
- Existing snapshot ID 75 still says `ETF`, Swing `NotEvaluated`, Strategic `NotEvaluated`.
- Therefore the current stored snapshot has not yet exercised the new refresh-time classification. A fresh successful Opportunity refresh is required before claiming the AVGO Opportunity scores were remediated.
- The authoritative Exit / Take Profit event is independent of Opportunity scoring and remains unchanged.
- Its captured resistance evidence is **C$15.23**; `STOP_EVIDENCE_UNVERIFIED` is presented as an Execution Gap, not as opposing evidence or as an additional trade recommendation.

### All-ETF audit of snapshot 75

Rows vendor-classified as ETF were:

- Canadian operating-company candidates: **AVGO.TO, FTNT.TO, KKR.TO, PYPL.TO**.
- Canadian genuine ETFs/funds: **BTCC.TO, CCOE.TO, HUN.TO, TDOC.TO, XCLN.TO, XGD.TO**.
- Other-market funds: **GDX, QQQ, SLV, SMH, SPY, TAN, URA, WEAT**.

The heuristic changes only the four company-name candidates with the `.TO`/`.NE` Canadian suffix; the genuine fund rows remain deferred. This inventory proves the intended PM-036 branch behavior, but it does not prove every Canadian CDR beyond the four examples is issuer-verified.

### Monitoring confirmation semantics

`TradingDecisionMonitorPolicy` only compares five-minute prices with ATR approach/confirmation/rearm thresholds. It does not infer sustained hold, candlestick pattern, or relative-volume confirmation.

- A support/retest touch creates `SUPPORT_TEST` / `TECHNICAL REVIEW`.
- `TESTING` is a monitoring state, not a confirmed BUY.
- `CONFIRMED` is selected on the board only when a matching `AUTHORITATIVE EOD ENTRY` event exists after authoritative EOD publication.
- Intraday quote touch or buffer-cross never generates `CONFIRMED`.
- Local monitoring tables remain empty: 0 Monitor States, 0 Monitor Events, 0 Notification Deliveries.

### Regression results

| Suite | Result |
| --- | --- |
| Full Angular unit suite | **857/857 passed** |
| Angular production build | **Passed** |
| Trading Decisions Playwright, desktop + mobile S23 | **28/28 passed** |
| Focused PM-009/CDR/identity backend suite | **109/109 passed** |
| Full backend suite | **1,884 passed, 8 skipped, 2 failed** |

The two full-backend failures are existing time-of-day-sensitive Signal Tracker lifecycle assertions:

- `Lifecycle_OneTickerFails_OthersAreStillConfirmed_AndTheFailedOneNeedsRevalidation`
- `Lifecycle_CardsRowsAndFiltersAgree_AndStatusSortGroupsByTheDisplayedLabel`

They reproduce when run with the new focused acceptance batch and are outside the modified files. The remediation is therefore green, but the complete backend suite is not fully green in this calendar/session condition and cannot be reported as 100% passing.

### Required actions before final approval

1. Run a successful Trading Opportunities refresh, then verify AVGO.TO no longer has `EtfScoringDeferred`.
2. Review the refreshed snapshot for all CDR rows and require explicit identity mapping where the heuristic cannot prove issuer/security identity.
3. Perform authenticated browser UAT for PG, AVGO.TO and MCD.TO after the API/frontend are restarted.
4. Retain the separate gate for Shadow Mode/live monitoring and real email delivery.
5. Resolve or calendar-stabilize the two unrelated Signal Tracker lifecycle tests if a fully green backend suite is required for closure.
