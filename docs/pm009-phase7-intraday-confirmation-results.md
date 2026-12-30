# PM-009 — Phase 7 Intraday Technical Confirmation

**Date:** December 30, 2026
**Branch:** `feature/pm-009-phase7-intraday-confirmation`
**Mode:** Implementation complete for independent review; no migration, Live delivery, broker, portfolio, transaction or FINAL ACTION mutation.

## Executive result

**CONDITIONAL GO for independent Phase 7 review.**

Phase 7 reuses the existing five-minute PM-009 monitor state machine. A temporary technical touch no longer implies sustained confirmation: eligible support and breakout episodes now require three distinct, advancing provider observations and at least ten elapsed minutes. Only meaningful initial, held and failed transitions create monitor events and Shadow previews.

The implementation is code-complete and deterministic tests pass. Real-market confirmation remains **NOT OBSERVED** because validation ran while the market was closed.

## 1. Existing architecture reviewed

**PASS**

- Existing Swing five-minute shared quote runner.
- PM-009 `TradingDecisionMonitorState`, monitor events, runs and Shadow outbox.
- Quote timestamp, exchange-calendar, listing-currency and freshness validation.
- Existing ATR approach, confirmation, invalidation and re-arm policy.
- Phase 6 automatic technical evidence and manual-plan discovery.
- Trading Decisions Status and Next Condition presentation.
- FINAL ACTION and Signal Audit lifecycle isolation.

No new scheduler, provider, candle store, recommendation engine or dashboard columns were added.

## 2. Root gap

The previous policy could distinguish approach, touch and existing EOD confirmation, but it could not prove that an intraday support hold or breakout persisted across multiple valid provider observations.

The smallest migration-free fix uses existing monitor fields:

- `FirstTouchedAtUtc` stores the first qualifying provider timestamp.
- `FirstCrossedAtUtc` stores the second qualifying provider timestamp.
- `LastQuoteTimestampUtc` stores the latest valid provider timestamp.
- `CurrentState` identifies TESTING, PENDING, HELD or FAILED.
- Eligible technical monitor identities include `pm009-monitor-v2`, evidence identity and session.
- Personal Entry/Target/Stop monitor identities remain byte-for-byte compatible with the Phase 4 key.

## 3. Implementation summary

**PASS**

- Added `SUPPORT_HELD` and `BREAKOUT_HELD`.
- Added `CONFIRMATION PENDING` and `CONDITION FAILED` dashboard wording.
- Kept `SUPPORT_TEST`, `BREAKOUT_TEST` and `APPROACHING` behavior.
- Added first, second and third provider-observation progression.
- Added stale, duplicate, backwards and excessive-gap protection through existing quote validation and policy.
- Added new-session and evidence-identity reset behavior.
- Preserved existing re-arm and episode sequencing.
- Restricted `pm009-monitor-v2` to eligible technical levels; personal and existing non-Phase-7 level identities remain unchanged.
- Prevented old technical v1 timestamp state from satisfying Phase 7 progress or appearing as a current Phase 7 status.
- Reclassified a held condition as `DATA ISSUE` while its supporting quote is stale, while preserving the historical evidence in details.
- Required an observed below-to-beyond transition before an above-resistance price can become a new breakout episode.
- Added a Phase 7 technical-confirmation event type with existing Shadow outbox safety.
- Added detailed confirmation evidence to the existing expandable row details.

No database migration was added.

## 4. Final confirmation and failure rules

**PASS**

### Support holding

- Start with an eligible support/retest technical condition.
- Each qualifying observation must be distinct and provider-timestamp-advancing.
- Qualifying prices remain at or above the applicable support trigger boundary.
- Three qualifying observations are required.
- First-to-latest provider time must be at least ten minutes.
- The initial quote far below/above a level cannot manufacture additional samples.

### Resistance breakout holding

- The quote must be beyond the existing trigger plus the configured confirmation buffer.
- A new breakout requires a prior valid observation below the breakout confirmation boundary and a later valid observation beyond it.
- A ticker that is already above resistance at monitor start remains `WAIT`; it cannot create a breakout event merely by remaining above.
- Three qualifying observations, beginning with the observed breakout, and at least ten elapsed minutes are required.

### Failure

- A valid sample at or below the existing trigger minus the confirmation buffer fails an active sequence.
- Failed conditions display `CONDITION FAILED`.
- Re-arm uses the existing `0.25 × ATR` policy; no new ATR thresholds were invented.

## 5. Observation gap and session boundaries

**PASS**

- Expected scheduler cadence: five minutes.
- A provider-timestamp gap of ten minutes or more interrupts the sequence.
- A duplicate or non-advancing provider timestamp does not advance progress.
- A backwards timestamp does not replace the persisted latest provider timestamp.
- A stale, unavailable, non-comparable or missing in-session quote interrupts an active TESTING/PENDING sequence.
- A held condition remains persisted as historical evidence during stale data, but the board status becomes `DATA ISSUE`.
- Fresh recovery after an interruption starts from a new qualifying sample and cannot inherit elapsed time through the missing cycle.
- A non-qualifying valid sample restarts the sequence.
- A new exchange trading session starts a fresh episode.
- Changed evidence session or level identity creates a new monitor identity.
- A restart preserves progress through persisted monitor state.
- A held condition is not presented as current while its supporting quote is stale; the board shows `DATA ISSUE` and details retain historical evidence.
- Normal 0/4/8/10-minute provider variation remains valid because all consecutive gaps are below ten minutes.

The policy intentionally does not claim continuous price behavior between samples.

## 6. Persistence and restart behavior

**PASS**

- First and second qualifying provider timestamps persist across restart.
- Current state persists the observation stage.
- The third qualifying event creates the held transition.
- Duplicate timestamps do not recreate the confirmation event.
- New episodes receive new episode keys and may establish a genuinely new event.
- No durable queue or migration was introduced.

### Existing-state compatibility

- Old Phase 4 technical histories remain in the database.
- Old technical states cannot participate in Phase 7 target identity, confirmation count or current display.
- A new technical v2 state starts with zero inherited qualifying observations.
- Personal Entry/Target/Stop keys are unchanged, so personal episodes are not reset.
- Existing notification economic identity still consolidates equivalent technical reviews, so an identity upgrade does not create a duplicate Shadow delivery.

## 7. Changed files

**PASS**

Backend:

- `TradingDecisionModels.cs`
- `TradingDecisionMonitorModels.cs`
- `TradingDecisionLevelSelectionPolicy.cs`
- `TradingDecisionMonitorPolicy.cs`
- `TradingDecisionMonitorService.cs`
- `TradingDecisionsService.cs`

Backend tests:

- `TradingDecisionMonitorServiceTests.cs`
- `TradingDecisionNotificationOutboxTests.cs`
- `TradingDecisionsServiceTests.cs`

Frontend:

- `portfolio.models.ts`
- `trading-decision-details.component.ts`
- `trading-decision-details.component.html`
- `trading-decision-details.component.scss`
- `trading-decisions-grid.component.scss`
- `trading-decisions.spec.ts`

## 8. Dashboard before/after

**PASS**

The ten-column grid remains unchanged:

Ticker → Action → Price → Trigger → Resistance → Target → Status → Next Condition → My Plan → Review.

Before Phase 7:

| Status | Next Condition |
|---|---|
| TESTING | Confirm hold |
| PENDING | Await confirmation |

After Phase 7:

| Status | Next Condition |
|---|---|
| APPROACHING | Watch technical level |
| TESTING | Confirm hold |
| CONFIRMATION PENDING | Await further valid observations |
| SUPPORT HELD | Support held; review entry |
| BREAKOUT HELD | Breakout held; review setup |
| CONDITION FAILED | Reassess setup |
| DATA ISSUE | Await fresh comparable quote |

Detailed first/latest provider timestamps, observation count, elapsed-time requirement, observed price and reason remain in expandable details.

## 9. System-generated recommendation example

**PASS**

An authoritative `BUY / START` remains unchanged in Action while Status progresses:

TESTING → CONFIRMATION PENDING → SUPPORT HELD.

The Phase 7 technical confirmation event is a review event, not `AUTHORITATIVE EOD ENTRY`, and cannot publish a confirmed BUY.

## 10. Manual-plan example

**PASS**

A manual-only technical support state can reach `SUPPORT HELD`, while Action remains:

`No app recommendation`

Personal Entry, Target and Stop conditions retain their existing independent state and event semantics.

## 11. Automated test results

**PASS**

- Focused Phase 4–7 backend envelope: **177 passed**.
- Backend Release build: **0 errors**.
- Focused Angular unit tests: **57 passed**.
- Trading Decisions desktop/mobile E2E: **36 passed**.
- Four-device Phase 7 fresh/stale presentation proof: **8 passed**.
- Earlier CI-failure regressions on all devices: **28 passed, 8 intentional skips**.

The eight skips are desktop/tablet skips for four handset-only responsive-card checks: card labels, mobile sort controls, handset overflow and “All fields.” Those checks ran on mobile S21 and S23; none represents an untested Phase 7 requirement.

Deterministic coverage includes:

1. Single support touch.
2. Insufficient elapsed time.
3. Three-observation support hold.
4. Breakout hold.
5. Temporary breakout failure.
6. Held support failure.
7. Duplicate provider timestamp suppression.
8. Stale/unavailable observation suppression.
9. Observation-gap reset.
10. Session/evidence reset.
11. Restart-safe progress.
12. Changed evidence identity.
13. Re-arm/new episode.
14. Existing US/TSX/CDR calendar and currency regression tests.
15. Manual ticker without App Action.
16. Authoritative BUY preservation.
17. WATCH preservation.
18. Personal-plan monitoring regression.
19. Swing alert/outbox regression.
20. Duplicate confirmation notification suppression.
21. Phase 4 and Phase 6 regression envelope.
22. Desktop and mobile presentation.
23. Existing auto-refresh and browser-recovery paths.
24. Backwards timestamp protection.
25. Old technical-state isolation.
26. Legacy personal-state key preservation.
27. Already-above-resistance suppression.
28. Historical held evidence with stale current quote.
29. Missing scheduled quote interruption.

## 12. Runtime verification

**PASS / NOT OBSERVED**

Controlled latest Release restart:

- Health endpoint: **200 OK**.
- Single listener on port 5000: **PASS**.
- Technical-evidence API route: **present**.
- PM-009 monitor enabled: **PASS**.
- Delivery mode: **Shadow, forced**.
- Live delivery enabled: **false**.
- Live deliveries before and after restart: **0**.
- Monitor states before and after restart: **85 / 85**.
- Monitor events before and after restart: **24 / 24**.
- Scheduled Swing monitor task: **Ready, enabled, five-minute interval, 09:30–16:00 weekdays**.
- Latest corrected Release API listener: **running on port 5000 with exactly one owner** (PID 33624 at verification).

Real-market Phase 7 confirmation remains **NOT OBSERVED** because the latest verification occurred before regular market open. No synthetic production confirmation was manufactured.

## 13. Known limitations

**PASS / NOT OBSERVED**

- The three-observation/ten-minute threshold is an initial operating policy, not an empirically optimized trading rule.
- Sampled observations do not prove continuous intraday price behavior or completed candles.
- Intraday volume and relative-volume analysis remain deferred to PM-043.
- Position-building and sleeve tracking remain deferred to PM-044.
- No intraday candle persistence was added.
- Existing unrelated SCSS budget warnings and NuGet vulnerability warnings remain.

Source-control reconciliation:

- `origin/develop` is `fdd1631` and contains merged Phase 4.
- The Phase 6 remote branch is `02adee5`, which is not merged into `develop`.
- The Phase 7 remote branch is based on rebased equivalent Phase 6 commit `39796c4`, which contains `fdd1631`.
- The Phase 6 and Phase 7 remote commits are not ancestry-identical because Phase 6 was rebased for the Phase 7 baseline.
- No Phase 6 or Phase 7 pull request is currently open; PR #51 is the unrelated `develop` → `main` PR.
- Correct sequence: open/merge Phase 6 into `develop`; rebase Phase 7 onto that merged `develop`; obtain approval for the required force-with-lease update; open Phase 7 targeting `develop`.
- Do not target PR #51 or `main`, and do not combine Phase 6 and Phase 7 into one unreviewed PR.

## 14. Notification and FINAL ACTION safety

**PASS**

- PM-009 Shadow mode remains enabled.
- Phase 7 confirmation is a technical review event, not a confirmed BUY.
- Repeated observations in the same held condition do not create duplicate events.
- Existing Swing alert precedence and consolidation remain intact.
- Existing authoritative EOD publication remains the only FINAL ACTION writer.
- No broker, portfolio, transaction, risk-plan or manual-plan mutation was introduced.
- No Phase 5 actionable-only email policy was implemented.

## 15. Readiness for Phase 5

**CONDITIONAL PASS**

The implementation now exposes meaningful `SUPPORT HELD`, `BREAKOUT HELD` and `CONDITION FAILED` transitions suitable for future Phase 5 notification policy decisions.

Before Phase 5:

1. Complete the remote Phase 6 merge and Phase 7 rebase described above.
2. Complete one controlled regular-session Shadow observation cycle.
3. Independently review the Phase 7 policy and report.

## Decision

**Phase 7: CONDITIONAL GO**

The code, persistence, UI, compatibility, FINAL ACTION isolation, Shadow safety and deterministic validation are ready for independent review. The remaining conditional items are remote branch ancestry and ordinary-market Shadow observation, not implementation defects.

No commit, push, merge or Live activation was performed.
