# PM-009 Essential UAT and Shadow Mode Readiness

**Review date:** 2026-12-27  
**Branch:** `feature/pm-009-trading-decisions`  
**Decision:** **Conditional GO for a controlled US-equity Shadow observation on December 28, 2026.** This does **not** authorize activation; the user must explicitly enable Shadow Mode after the preflight below.

No migration, broker action, FINAL ACTION change, monitoring activation, real-email activation, commit, push, merge or deployment was performed.

## 1. Essential fixes

### AVGO.TO EXIT versus WAIT

**Root cause:** `TradingDecisionLevelSelectionPolicy` supplied `WAIT` whenever no PM-009 state existed, and the EXIT row then displayed the generic phrase `Protect position`. `WAIT` was a monitoring state, but the UI did not explain that it did not cancel or postpone `EXIT / TAKE PROFIT`. The manual plan `WATCH for Confirmation` remained a separate user-owned plan.

**Correction:**

- The grid labels the badge value as a **Monitoring state**.
- For `EXIT / TAKE PROFIT`, `WAIT` now displays `EXIT remains active`.
- The Action column continues to display `EXIT / TAKE PROFIT`.
- `WATCH for Confirmation` remains only in My Plan.
- Trigger remains the relevant support/invalidation evidence; Resistance/Distance is no longer mistaken for the exit target.
- A price touch cannot produce `CONFIRMED`. That status still requires a matching authoritative EOD entry event.

Local AVGO evidence:

- FINAL ACTION event 290: `FA:EXIT/TAKE PROFIT`, Active, CAD.
- Listing quote: approximately C$15.065.
- Captured/resistance reference: C$15.23.
- Local risk target: C$16.25.
- Local planned stop: C$14.15.
- Manual plan: `WATCH for Confirmation`, CAD, Next Condition `observing`.

The result is an authoritative EXIT with a `WAIT` monitoring state, not a WAIT trading recommendation.

### Swing Risk Plan target integration

Trading Decisions now reads the active `SwingTradeRowDto.TargetPrice` already supplied by Swing Risk Management. It creates a read-only `Risk Plan` target and does not write or duplicate the risk record.

Selection order:

1. One applicable active Swing Risk Plan target.
2. For a new non-owned candidate, a validated technical Trade Setup target.
3. For a manual-only row, its explicit personal target.
4. More than one distinct active risk target: Target is unavailable and Details reports `MultipleRiskPlanTargets`.

The actual stop remains in `Saved Risk`; it is not replaced by technical support or broker-stop state. A manual plan target cannot replace a Risk Plan target on a system row.

Read-only local associations verified:

| Holding | Open episode | Risk Plan stop | Risk Plan target |
| --- | --- | ---: | ---: |
| AVGO.TO / TFSA_L_TD | `A85D14B7...` | C$14.15 | C$16.25 |
| KKR.TO / TFSA_L_TD | `39D97819...` | C$18.85 | C$21.20 |

A third active Swing position, MSFT.TO / TFSA_D_TD, also has a matching open-episode C$28.75 stop and C$34.50 target.

### Resistance / Distance

The grid now uses:

`Ticker → Action → Price → Trigger → Distance → Resistance / Distance → Target → Status → Next Condition → My Plan → Review`

Resistance selection requires:

- `ResistanceTarget`;
- verified structural or captured-thesis evidence;
- a comparable listing quote/currency;
- an existing positive level.

For a comparable current reference, the display shows the resistance and its percentage distance. Non-comparable CAD/USD values display `—`.

### Evidence and labels

- `RESISTANCETARGET` is rendered as `Resistance`.
- Duplicate technical levels are consolidated visually by kind/price/currency while all source names remain visible in Details.
- `NoValidStop`, `DynamicStopMissing`, `StructuralStopUnavailable`, `StopOutsideVolatilityBand` and `ATR % (no valid setup)` are Execution Gaps.
- A statement that a rule was evaluated is Rule provenance, not Reasons FOR.
- Context-derived trend/setup/price-structure facts supply substantive supporting evidence.
- Opposing evidence is action-aware: Overbought or Active Sell Trigger evidence supports an EXIT rather than being mislabeled as evidence against the EXIT.
- `Confirmed app entries` is renamed `App entry decisions`.
- `DATA ISSUE` uses a non-truncated full-width badge.

## 2. Changed files

### Backend

- `Models/TradingDecisionModels.cs`: Resistance DTO and target metadata contract.
- `Services/TradingDecisionLevelSelectionPolicy.cs`: Risk Plan target precedence, comparable resistance selection, EXIT-specific next condition.
- `Services/TradingDecisionsService.cs`: Risk Plan integration, ambiguity protection, resistance projection, evidence categorization, persisted-state presentation.
- `Tests/TradingDecisionsServiceTests.cs`: exact PG, MCD, AVGO EXIT/WAIT, Risk Plan precedence, conflicting-target and evidence-gap regressions.

### Frontend

- `core/models/portfolio.models.ts`: Risk Plan/resistance fields and sort contract.
- `core/store/grid-registry.ts`: final requested column order.
- `core/store/trading-decisions.store.ts`: resistance sorting.
- `features/trading-decisions/trading-decisions-grid.component.*`: compact column, monitoring-state label, target source, aligned columns/actions.
- `features/trading-decisions/trading-decision-details.component.*`: provenance, deduplicated levels, readable evidence labels, Risk Plan presentation.
- `features/trading-decisions/trading-decision-summary-cards.component.html`: renamed BUY card note.
- `e2e/fixtures/trading-decisions.ts`: deterministic Resistance and Risk Plan display fixtures.

## 3. Verification

| Check | Result |
| --- | --- |
| Focused backend decision/CDR/identity/evidence/Phase 4/5 matrix | **146/146 passed** |
| Decision/monitor safety subset after final edits | **39/39 passed** |
| Full Angular unit suite | **857/857 passed** |
| Trading Decisions Playwright desktop + mobile S23 | **28/28 passed** |
| Screenshot-specific desktop + mobile rerun | **2/2 passed** |
| Angular production build | **Passed** |
| `git diff --check` | **Passed** |
| API startup | **HTTP 200 from `/api/health`** |

The earlier full backend run remains **1,884 passed / 8 skipped / 2 failed**. The two failures are the previously reported Signal Tracker lifecycle tests and reproduce outside the changed PM-009 path; they are not blockers for this reduced readiness assessment.

### Screenshots

- [Desktop board](../artifacts/pm009-enhancements-ui/desktop-chrome-buy-landing.png)
- [Desktop EXIT details](../artifacts/pm009-enhancements-ui/desktop-details.png)
- [Mobile S23 board](../artifacts/pm009-enhancements-ui/mobile-s23-buy-landing.png)
- [Mobile S23 manual plans](../artifacts/pm009-enhancements-ui/mobile-s23-manual-plans.png)

Screenshots are deterministic synthetic evidence and carry `SYNTHETIC | NOT PRODUCTION`.

## 4. Minimum Shadow readiness audit

### 4.1 Migration and startup

- `20261227172922_AddTradingDecisionMonitoring` exists in local `__EFMigrationsHistory`.
- Monitoring tables remain at:
  - `TradingDecisionMonitorStates`: 0
  - `TradingDecisionMonitorEvents`: 0
  - `TradingDecisionNotificationDeliveries`: 0
  - `TradingDecisionMonitorRuns`: 0
- The API started locally and `/api/health` returned HTTP 200. It was stopped after verification.

### 4.2 Five-minute Swing automation

The existing Windows task `PortfolioManagerSwingAlerts` is:

- State: `Ready`;
- Schedule: weekdays from 09:30 ET;
- Repetition: `PT5M`;
- Duration: `PT6H30M`;
- Multiple instances: `IgnoreNew`;
- Script: `scripts/run-swing-alert-check.ps1`;
- Next scheduled start observed: December 28, 2026 at 09:30.

The monitor reuses that cycle. No new scheduler was added.

### 4.3 US/TSX session and quote freshness

The shared cycle permits a PM-009 run when the applicable market day is open and the regular market-hours gate passes. Quote validation is listing-specific:

- quote symbol must match the traded listing;
- listing currency must match the level currency;
- provider market state must be `REGULAR`;
- timestamp must be inside the listed security's session;
- provider timestamp cannot be future or from another session;
- base maximum age is **10 minutes**;
- configured feed-delay progression checks are applied after the base-age policy;
- stale, closed-session, missing-timestamp and non-advancing delayed quotes are rejected.

For December 28, US-listed targets can be observed. TSX/CAD CDRs are rejected as out of session because the TSX holiday is closed.

### 4.4 State isolation

The PM-009 monitor service writes only:

- `TradingDecisionMonitorStates`;
- `TradingDecisionMonitorEvents`;
- `TradingDecisionMonitorRuns`.

Outbox records are written by the PM-009 outbox service only. The monitor service does not write `SignalAuditEvents`, FINAL ACTION records, RiskPlans, BrokerStopRecords or transactions.

### 4.5 Delivery safety

The persisted PM-009 config file contains:

```json
{
  "enabled": false,
  "approachAtrMultiple": 0.5,
  "confirmationAtrMultiple": 0.1,
  "rearmAtrMultiple": 0.25,
  "maxQuoteAgeMinutes": 10,
  "maxDeliveryAttempts": 5,
  "retryDelayMinutes": 5
}
```

At runtime, `TradingDecisionMonitorOptions.LoadFromFile` and `Program.cs` force `DeliveryMode=Shadow` and `LiveDeliveryEnabled=false`. No real PM-009 email can be delivered from the current code configuration.

### 4.6 Run/evidence inspection during activation

Use the authenticated endpoint:

- `GET /api/trading-decisions/monitor-status`

It reports enabled state, mode, live-delivery lock, state/event/preview counts, pending deliveries and the latest run.

For local DBA review, inspect:

```sql
SELECT TOP 20 * FROM TradingDecisionMonitorRuns ORDER BY StartedAtUtc DESC;
SELECT TOP 100 * FROM TradingDecisionMonitorEvents ORDER BY CreatedAtUtc DESC;
SELECT TOP 100 * FROM TradingDecisionNotificationDeliveries ORDER BY CreatedAtUtc DESC;
SELECT * FROM TradingDecisionMonitorStates ORDER BY UpdatedAtUtc DESC;
```

Suppression details are carried in run warnings/detail, event reasons and delivery `CoveredBySwingAlert` / status/error fields.

## 5. GO / NO-GO

### December 28 US equities

**Conditional GO for controlled Shadow activation.**

Conditions immediately before activation:

1. Explicitly enable Trading Decisions Shadow monitoring from Configuration.
2. Confirm API and frontend are running.
3. Confirm `GET /api/trading-decisions/monitor-status` shows enabled Shadow, live delivery off.
4. Observe the first scheduled five-minute run and verify a `TradingDecisionMonitorRun` record is Healthy.
5. Stop after the approved US session; no broker or email action.

### TSX/CDR session

**No action on December 28 because TSX is closed.** A fresh Opportunity refresh and CDR-snapshot review are still required before the December 29 TSX/CDR observation. The current stored AVGO snapshot is pre-remediation and still reports ETF/NotEvaluated until refresh.

### Broader/final closure

**NO-GO for final closure or real delivery** until authenticated real-row UAT, fresh CDR snapshot verification and the two unrelated Signal Tracker lifecycle failures are separately reviewed.
