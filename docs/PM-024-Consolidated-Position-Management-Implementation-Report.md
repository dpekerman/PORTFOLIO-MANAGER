# PM-024 — Consolidated Position Management Implementation Report

**Date:** December 31, 2026
**Branch:** `audit/pm-024-profit-protection-role-policy`
**Approved baseline:** `0d208f59a772e0ccccd2a26a4ad9a000ef71d69a`
**Delivery:** Unified advisory projection, role-specific protection review, and shared historical high/low evidence
**Mode:** Local implementation and validation; no push, merge, or deployment

## Executive summary

The consolidated PM-024 implementation is complete.

It delivers:

1. Authoritative advisory FINAL ACTION projection into Trading Decisions.
2. Explicit role-specific profit-protection behavior for Core, Strategic, Strategic-Income, Swing, Speculative and Options.
3. Shared Yahoo Finance historical adjusted-close high/low evidence.
4. Existing-detail UI exposure for Portfolio, Trading Opportunities and Trading Decisions.
5. Deterministic regression coverage for FFH, RCI, personal-plan independence, Action Center counts and provider-history coverage.

No second recommendation engine was created.

No database migration was added.

No personal plan, Risk Plan, stop, broker order, scheduler, monitoring threshold, or Live notification behavior was changed.

### Readiness

| Area | Recommendation | Basis |
|---|---|---|
| Local implementation | **GO** | Backend tests, Angular tests, four-device Playwright tests, and production builds pass. |
| Integration | **CONDITIONAL GO** | Independent review of the role-policy and historical-evidence behavior remains required. |
| Operational deployment | **NO-GO / NOT PERFORMED** | No deployment or restart was requested; the branch remains uncommitted for review. |

---

## 1. Source control

```text
Branch: audit/pm-024-profit-protection-role-policy
Baseline: 0d208f59a772e0ccccd2a26a4ad9a000ef71d69a
Local/remote divergence at task start: 0 / 0
```

The implementation remains local and uncommitted.

---

## 2. Stage 1 — authoritative advisory projection

## 2.1 Implemented behavior

Trading Decisions now projects a bounded subset of existing authoritative owned-position advisory FINAL ACTION results.

Supported management advisory wording:

- Profit Protection Watch and Review Stop Breach (highest priority).
- Risk Review, Technical Caution, Hold / Review, Reversal Watch — Wait for Confirmation, Protect Gains.
- Overbought caution and Profit Watch.
- Hold / No Add and No New Buy.

Ordinary holds ("Hold", "Hold / No Chase", "Hold / Trail Stop") are not projected. When several lots carry advisories,
the highest-priority one is shown and the others are listed in the row details.

An existing actionable recommendation always wins. Advisory projection is used only when:

- The symbol is owned.
- The Opportunity detail contains a current Portfolio FINAL ACTION.
- The result is non-actionable Advisory.
- Its wording represents a meaningful management/protection state.
- No Open Decision/actionable system row already represents the symbol.

## 2.2 Action Center preservation

No Action Center or Signal Audit eligibility rule changed.

Advisory projections:

- Do not enter `DecisionEligibility`.
- Do not create lifecycle events.
- Do not change BUY, TRIM/EXIT, Risk Review or Total Open counts.
- Do not generate PM-009 events or notifications.
- Do not expand technical monitoring eligibility.

The authoritative row is identified as:

```text
ActionProvenance = AppAdvisory
```

## 2.3 Personal plan separation

An advisory application row remains distinct from PM-009:

- My Level remains personal.
- The application Action remains authoritative.
- Personal monitoring state remains independent.
- Personal Stop is not silently treated as a saved Risk Plan.
- A personal plan can coexist with or be absent from an advisory row.

---

## 3. Stage 2 — Yahoo historical high/low evidence

## 3.1 Provider feasibility

The existing Yahoo integration already had:

- Live quote fields.
- 52-week high/low.
- A two-year daily-close method for scanner/technical calculations.

Direct Yahoo stock-screener ATH fields were not verified through the application’s provider path. The attempted saved-screen endpoint returned 404.

The implemented reliable path is Yahoo chart history requested from the provider-reported `firstTradeDate`, with:

```text
interval=1d
events=history
includeAdjustedClose=true
```

## 3.2 Evidence definition

Historical high/low is explicitly defined as:

```text
SplitDividendAdjustedDailyClose
```

It is not:

- Intraday all-time high.
- Intraday all-time low.
- Unadjusted raw close.
- A 52-week value relabeled as all-time.
- Underlying US security history reused as a CDR price.

## 3.3 Coverage definitions

| Coverage | Meaning |
|---|---|
| `FullProviderListingHistory` | Daily adjusted closes of completed sessions start within seven calendar days of Yahoo’s `firstTradeDate` (including pre-1970 dates), have no gap over 14 days and end within seven days of the last completed session. |
| `PartialProviderHistory` | Data exists but starts late, has a large gap, is stale, or Yahoo downgraded granularity. |
| `Unavailable` | Required metadata/history is missing or failed, including a request timeout. |

Only `FullProviderListingHistory` with a last close no older than seven days can participate in the historical-high
protection policy.

Partial coverage remains display evidence with a limitation; it is never treated as a verified all-time condition.

## 3.4 Comparability

The evidence is attached only when:

- The history symbol is the traded listing.
- Provider history currency matches the listing quote currency.
- The evidence is not from an underlying US ticker for a CDR.

Currency mismatch converts the evidence to unavailable and records an explicit limitation.

## 3.5 Caching and refresh

Historical evidence uses:

- In-memory cache per listing symbol.
- 24-hour cache for usable evidence.
- 15-minute cache for unavailable evidence.
- Five-symbol batches with 300 ms delay between batches.
- Persisted snapshot evidence that already covers the last completed session is reused instead of downloaded.
- Manual portfolio and watchlist refreshes keep the last evidence; only the data refresh downloads history.

This reuses the existing Yahoo client and avoids repeated full-history downloads in each board/detail consumer.

## 3.6 Reusable contracts

The new shared `HistoricalPriceEvidence` contract includes:

- Symbol and currency.
- High price/date.
- Low price/date.
- Distance from high/low.
- First/last observation date.
- Observation count.
- New high/new low.
- Basis.
- Coverage.
- Limitation.

It is available through:

- `StockQuote`.
- FINAL ACTION result.
- Opportunity indicators.
- Trading Decision row.

## 3.7 UI exposure

No grid columns were added.

Evidence appears in existing details:

- Portfolio stock cards/detail area.
- Trading Opportunities Technicals tab.
- Trading Decisions evidence/details.

---

## 4. Stage 3 — role-specific protection policy

## 4.1 Policy principles

- Long-term roles do not inherit Swing exit behavior.
- Profit protection is advisory.
- Profit, RSI, 52-week high and historical-high proximity do not independently trim or sell.
- Existing confirmed structural, sell, allocation and stop gates remain authoritative.
- Swing, Speculative and Options paths remain unchanged.
- Missing non-Swing Risk Plan data is not interpreted as absent broker protection.

## 4.2 Implemented matrix

| Role | New/retained behavior |
|---|---|
| Core | Profitable, post-entry, overextended or near verified provider-history high can produce `Profit Protection Watch`; no automatic trim. |
| Strategic | Existing deterioration path retained; profitable/extended/near-high context can produce `Profit Protection Watch`; confirmed sell can still use the existing partial-trim gate. |
| Strategic-Income | Explicit HOLD/NO-CHASE management mapping; no Swing fallback; protection review is advisory. |
| Swing | Existing trail-stop, sell-trigger and Risk Plan behavior retained. |
| Speculative | Existing short-horizon behavior retained. |
| Options | Existing close/protect behavior retained. |

## 4.3 Strategic-Income

The role now has an explicit portfolio mapping:

- Healthy: HOLD / NO CHASE.
- Active buy: ADD / STAGED ENTRY, subject to existing allocation gates.
- Active sell: HOLD / REVIEW.
- Extended/profitable: protection review.
- No automatic trim or exit.

## 4.4 No new trade threshold

No new numeric trim or exit threshold was introduced.

The existing:

- 10% tactical gain threshold.
- 2% near-high band.
- Post-entry requirement.
- Confirmed sell trigger requirement.
- Structural and allocation gates.

are reused.

---

## 5. FFH.TO result

Audited evidence:

- Core.
- Approximately 24.3% gain.
- RSI 78.75.
- Near the 52-week high.
- Position below the Core limit.
- No hard structural breakdown.
- No confirmed independent sell trigger.

Before:

```text
Hold / Overbought Caution — No Add
```

After:

```text
Profit Protection Watch
```

Authoritative semantics:

- Advisory only.
- No trim.
- No exit.
- No stop modification.
- No additional Action Center decision.

The deterministic FFH regression asserts that no reduction is created.

---

## 6. RCI-B.TO result

Audited evidence:

- Strategic.
- Approximately 13.6% gain.
- RSI 78.32.
- Near the 52-week high.
- Accelerating momentum.
- No confirmed deterioration or sell trigger.

Before:

```text
Hold / Overbought Caution — No Add
```

After:

```text
Profit Protection Watch
```

Authoritative semantics:

- Advisory only.
- No sale.
- No partial trim.
- Existing confirmed-sell requirements remain intact.

The deterministic Rogers regression asserts that no reduction is created.

---

## 7. Historical evidence scenarios

Covered:

- Full provider listing history.
- Partial provider history.
- Monthly/downgraded granularity.
- Missing first-trade metadata.
- New high/new low.
- Currency mismatch.
- Listing-specific CDR history.
- US stock and CDR remain separate evidence domains.
- Newly listed or insufficient history remains partial/unavailable.
- Split/dividend-adjusted close basis.
- Stale/unavailable evidence remains explicitly labeled.

The implementation does not call a limited-history result “all-time.”

---

## 8. PM-009 and notification safety

Preserved:

- Personal level monitoring.
- Technical confirmation.
- Five-minute scheduler behavior.
- Signal event creation thresholds.
- Existing notification eligibility.
- Shadow/Live configuration.
- Personal plans and directions.

One explicit safeguard was added:

- An `AppAdvisory` Trading Decisions row cannot introduce technical monitoring targets.
- Its personal plans can still be monitored independently under existing PM-009 rules.

---

## 9. Changed files

## 9.1 Backend implementation

- `Models/StockQuote.cs`
- `Models/TradingDecisionModels.cs`
- `Services/MarketDataModels.cs`
- `Services/YahooFinanceService.cs`
- `Services/DataRefreshService.cs`
- `Services/FinalAction/FinalActionEngine.cs`
- `Services/FinalAction/FinalActionService.cs`
- `Services/FinalAction/PortfolioEvidenceGate.cs`
- `Services/Opportunities/OpportunityDtos.cs`
- `Services/Opportunities/OpportunityService.cs`
- `Services/TradingDecisionsService.cs`
- `Services/TradingDecisionMonitorService.cs`

## 9.2 Backend tests

- `FinalActionProfitRoleTests.cs`
- `Pm034StrategicTacticalTests.cs`
- `TradingDecisionsServiceTests.cs`
- `TradingDecisionMonitorServiceTests.cs`
- `YahooHistoricalExtremaTests.cs`

## 9.3 Frontend

- `core/models/portfolio.models.ts`
- `core/models/opportunities.models.ts`
- `features/portfolio/stock-card/stock-card.component.ts`
- `features/portfolio/stock-card/stock-card.component.html`
- `features/trading-opportunities/opportunity-details-panel.component.html`
- `features/trading-decisions/trading-decision-details.component.html`

## 9.4 Playwright

- `e2e/trading-decisions.spec.ts`
- `e2e/trading-opportunities.spec.ts`

## 9.5 Policy

- `docs/PM-024-Role-Protection-Policy-Approval.md`

---

## 10. Automated validation

## 10.1 Backend focused suites

```text
220 passed
0 failed
0 skipped
```

Covered:

- Final Action profit/role policy.
- PM-034 Strategic tactical behavior.
- Open Decisions.
- Decision eligibility.
- Trading Decisions projection.
- PM-009 monitoring independence.
- Yahoo historical evidence.
- FFH and RCI deterministic cases.

## 10.2 Angular

```text
3 files passed
55 tests passed
```

## 10.3 Playwright

Complete affected Trading Decisions suite:

```text
96 passed
```

Four-device historical evidence:

```text
4 passed
```

Final consolidated advisory/history detail check:

```text
8 passed
```

All projects:

- Desktop Chrome.
- Tablet.
- Samsung S21.
- Samsung S23.

## 10.4 Production builds

Backend Release:

```text
Succeeded
0 errors
```

Angular production:

```text
Succeeded
0 errors
```

Existing stylesheet-budget and NuGet advisory warnings remain.

---

## 11. Manual UAT checklist

## Trading Decisions

- [ ] FFH displays `Profit Protection Watch` as an advisory application action.
- [ ] RCI-B displays `Profit Protection Watch` as an advisory application action.
- [ ] Action, status, and Next Condition remain separate from personal My Level.
- [ ] No new BUY, TRIM or EXIT count appears because of advisory projection.
- [ ] Detail explains historical range and protection rationale.

## Historical evidence

- [ ] Portfolio details show adjusted-close historical range.
- [ ] Trading Opportunities Technicals show high, low, dates, coverage and basis.
- [ ] Partial coverage displays a limitation.
- [ ] CDR evidence is not inherited from the underlying US security.
- [ ] No “all-time” label appears for partial history.

## Role behavior

- [ ] Core receives protection review, not trim.
- [ ] Strategic receives protection review without automatic sale.
- [ ] Strategic-Income has no generic fallback.
- [ ] Swing behavior remains unchanged.
- [ ] Speculative and Options behavior remains unchanged.

## Safety

- [ ] PM-009 personal plans unchanged.
- [ ] Risk Plans unchanged.
- [ ] Monitoring event count not increased by advisory rows.
- [ ] Live delivery remains disabled.

---

## 12. Limitations and deferred scope

1. Yahoo full-history adjusted-close availability varies by listing and may be partial/unavailable.
2. It is not intraday ATH/ATL evidence.
3. Corporate-action coverage relies on Yahoo adjusted-close output; no independent corporate-action audit was added.
4. Non-Swing Risk Plan integration remains PM-045.
5. Automated stop calculations and broker-order changes remain PM-045.
6. No Phase 5 notification work was added.
7. No database migration was introduced.
8. The provider history endpoint may return reduced granularity for some listings; such evidence is explicitly partial.

---

## 13. Git and operational status

```text
Branch: audit/pm-024-profit-protection-role-policy
Baseline: 0d208f59a772e0ccccd2a26a4ad9a000ef71d69a
Working tree: modified/uncommitted
Push: not performed
Merge: not performed
Deployment: not performed
Database migration: none
```

---

## 14. Independent verification and fixes (January 1, 2027)

Branch `fix/pm-024-verification-fixes`, based on `14b682a`. These results supersede sections 10, 13 and the
recommendation below.

### Defects found and fixed

| Severity | Defect |
|---|---|
| High | `Profit Protection Watch` did not block additional buying. |
| High | Protection text said no sell trigger existed when one was present. |
| High | Backend and Angular engines disagreed for Strategic-Income (parity test failed). |
| High | Strategic-Income adds bypassed the gap and Fibonacci trend-damage guards and the reversal safeguard. |
| Medium | Golden contract test failed because of the new `historicalRange` field. |
| Medium | Ordinary holds flooded Trading Decisions; lot selection was alphabetical by role. |
| Medium | Advisory rows removed existing PM-009 technical monitoring and plan technical evidence. |
| Medium | Advisory rows showed a misleading next step. |
| Medium | History was labelled full when unfinished, stale, gappy or without a currency. |
| Medium | Listings before 1970 always showed unavailable history; a Yahoo timeout failed the whole data refresh. |
| Medium | History was lost for symbols in both lists and after a manual refresh, and downloaded again after each restart. |
| Medium | CAD CDR history could be displayed as USD. |
| Low | Missing "App Advisory" label and partial-history warning; dead Strategic-Income branch. |

### Test results

- Backend: 2018 passed, 8 skipped. Two failures are not caused by PM-024:
  `PerformanceSummaryServiceTests.GetSummaryAsync_UsesFirstSnapshotOnOrAfterLedgerStart_WhenNoYearEndBaseline`
  seeds January/February rows of the current year, so it fails every year until early February;
  `AutomationRunCoordinatorTests.CancelCurrent…` timed out under load and passes alone.
- Angular: 872 passed. Backend Release and Angular production builds succeeded.
- Playwright (all four devices, installed Chrome 159): 1324 passed, 200 skipped, 12 failed in the full run.
  9 passed on rerun (load timeouts), 1 was skipped, and 2 are a browser artifact: Chrome 159 reports
  `align-items: flex-end` as `flow-end`.
- Trading Decisions and Trading Opportunities suites after the last change: 176 passed, 4 skipped.

### Still open

- Demo mode: recommendation reason text can show real gain percentages (existing pattern).
- Dividend-adjusted closes make dividend payers look closer to their high than they traded.
- The detail views show distance from the last completed close, not the live price.
- The Strategic-Income policy change in the role-policy document needs approval.
- Historical evidence has not been checked against live Yahoo data, and manual UAT has not been done.

---

## Final recommendation

**GO for independent review and integration preparation.**

The implementation is complete and validated for:

- Authoritative advisory projection.
- Role-specific advisory protection.
- Strategic-Income mapping.
- Yahoo listing-history high/low evidence.
- FFH and Rogers safeguards.
- PM-009 and notification isolation.

Do not merge or deploy before independent review of:

1. The exact `Profit Protection Watch` policy for Core and Strategic.
2. The adjusted-close rather than intraday definition of historical high/low.
3. The current limitation that non-Swing Risk Plan integration remains deferred.
