# PM-009 Post-Remediation Runtime Verification

**Date:** 2026-12-28  
**Mode:** Read-only runtime verification  
**Decision for 13:00:** **CONDITIONAL GO**

## Summary

The backend remediation is runtime-verified after restart. The 11:10 and 11:15 five-minute cycles remained Healthy, PG/WMT/CABA were added without relaxing the level policy, Shadow delivery remained isolated from SMTP, and the existing state/event stream continued without duplicate rows.

The authenticated browser could not be attached in this unattended session, so the 600-second visual before/after observation, scroll/dialog preservation and displayed timestamp advancement are explicitly **NOT OBSERVED** below. No runtime behavior is inferred from automated tests alone.

## CABA eligibility

### PASS — no eligibility relaxation

The earlier “CABA has no valid monitoring level” assessment inspected only its captured/current decision `priceStructure`, whose state was `NONE / TRANSITION`. That was incomplete evidence.

CABA has two independently valid levels from the persisted Opportunity Setup Quality evidence:

| CABA level | Anchor | Classification | Condition |
| --- | ---: | --- | --- |
| Support | US$0.2460 | VerifiedStructural | listing-comparable USD support |
| Resistance | US$1.2200 | VerifiedStructural | listing-comparable USD resistance |

Eligibility conditions remained unchanged:

- evidence source is `VerifiedStructural`;
- level is listing-comparable;
- currency matches the listed/analysis USD quote;
- anchor is positive;
- evidence session equals the latest completed NYSE session.

At 11:15 ET:

- CABA quote: **US$0.4386**;
- provider timestamp: **11:15:11 ET**;
- state: both levels `WAIT`;
- episode sequence: 1.

The visibility defect, not a new scoring/monitor rule, caused inclusion:

- old hidden preference contained `signal:304` for CABA;
- the monitor now uses an unfiltered internal board;
- CABA therefore retained its valid pre-existing setup levels.

Quote retrieval and monitoring are separate:

- a quote can be usable even when a symbol has no eligible level;
- a level becomes a monitoring target only after the existing technical/manual eligibility checks pass.

## PG and WMT

### PASS

At 11:15 ET:

| Symbol | Quote | Provider time | Valid levels | Current state |
| --- | ---: | --- | --- | --- |
| PG | US$176.1005 | 11:15:10 | Retest 175.4077, support 170.94, resistance 178.24 | Retest `APPROACHING`; others `WAIT` |
| WMT | US$124.7850 | 11:15:11 | Reclaim 124.527, support 118.28, resistance 126.54 | Reclaim `BREAKOUT_TEST`; others `WAIT` |

WMT created one new `TECHNICAL REVIEW` event at 11:15:13 ET because the fresh quote entered its reclaim level. This is a technical test state, not a confirmed BUY.

No unrelated symbol became eligible without a valid `VerifiedStructural` or explicit personal level.

## Monitoring continuity after restart

### PASS

- API health: `{"status":"ok"}`;
- API listener: port 5000;
- Angular listener: port 4200 (`https` configuration);
- scheduler 11:15 completed with result 0; next run 11:20;
- 11:10 run: `Healthy`, 24 symbols requested, 9 usable, 59 levels, 0 events/deliveries;
- 11:15 run: `Healthy`, 24 symbols requested, 9 usable, 59 levels, 1 transition, 1 event, 1 Shadow preview;
- expected TSX `ClosedSession` exclusions remain in diagnostic detail but no longer degrade the run;
- state count: 24;
- maximum episode sequence: 1;
- no observed duplicate episode/event.

The four pre-restart events remained unchanged and the new WMT event has its own persisted Shadow preview.

## Notification and business safety

### PASS

- notification deliveries: Shadow previews only;
- Live-mode rows: 0;
- delivery attempts: 0;
- SMTP sent/provider message IDs: 0;
- FINAL ACTION status changes since 09:30: 0;
- RiskPlan updates: 0;
- broker-stop updates: 0;
- RiskAudit events: 0.

## Frontend 600-second automatic refresh

### NOT OBSERVED

Read-only code and automated evidence confirms the wiring:

- persisted user setting: `appRefreshSeconds=600`;
- global refresh completion is the trigger;
- Trading Decisions reload uses normal `GET /api/trading-decisions`;
- no new timer or redundant quote-provider call was added;
- normal GET can merge a fresh validated PM-009 quote/state;
- `TradingDecisionsStore` updates only response data, preserving filter, sort, search, selection and dialog-owned form state.

The required authenticated 600-second browser observation was not captured because desktop visibility was unavailable in this unattended session. Therefore the following remain unverified at runtime:

- displayed price/timestamp before and after the interval;
- distance/status/Next Condition repaint;
- actual GET request timestamp;
- scroll position, expanded row and unsaved dialog-field preservation.

This is not a backend or automated-test failure; it is an explicit evidence gap.

## 13:00 checklist

Before 13:00:

1. Leave Trading Decisions open.
2. Leave one row expanded.
3. Select a non-default filter/sort without changing records.
4. Open a manual-plan dialog, enter temporary text, and do not save.
5. Record the current provider timestamp and scroll position.
6. Do not click Refresh Quotes during one complete 10-minute interval.
7. After the shared-refresh progress completes, verify price/timestamp/distances/status/Next Condition changed or remained logically current, and that the dialog text, row expansion, filter, sort and scroll position remain.

## Readiness

**CONDITIONAL GO** for the 13:00 checkpoint and December 29 TSX/CDR UAT:

- Backend eligibility, restart continuity, state persistence, closure classification and notification safety are runtime-verified.
- Final GO for the UI refresh defect requires the one 600-second authenticated observation above.
- If the UI values do not change or user interaction state is disturbed, stop and report the timestamp/network evidence before further remediation.
