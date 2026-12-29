# PM-009 — Final Phase 4 Remediation Results

**Date:** December 29, 2026  
**Branch:** `feature/pm-009-trading-decisions`  
**Mode:** Read/write remediation explicitly approved by the user; no commit, push, migration, broker action, Portfolio mutation, PM-009 SMTP send or Live activation.

## Executive decision

**Phase 4: ACCEPTED, subject only to normal targeted runtime observation of the next relevant scheduled runs.**

All four outstanding corrections are implemented and verified:

- UAT-08: mixed-market Opportunity scheduling and freshness.
- UAT-09: same-session recommendations survive unrelated failed evaluations.
- UAT-10: equivalent Support/Retest technical evidence produces one delivery.
- UAT-11: Swing Risk Monitor visibly reports stale/unavailable monitoring.

**Phase 6 implementation: GO.**  
**Live email activation: NO-GO.**

No additional full trading-day Phase 4 UAT is required solely for these fixes. Focused tests, the controlled restart, the verified 18:05 Opportunity run and the next ordinary scheduler/runtime checks are sufficient.

## Validation summary

| Validation | Result |
|---|---|
| Focused UAT-08–UAT-11 backend tests | **255 passed** |
| Neighboring Opportunity, Trading Decisions, Final Action and Swing tests | **150 passed** |
| Backend total across focused suites | **405 passed** |
| Angular Swing presenter/store/logic tests | **61 passed** |
| Playwright stale-risk warning, desktop + mobile S23 | **2 passed** |
| Angular production build | **PASS** |
| `git diff --check` | **PASS** |
| Controlled API restart | **PASS** |
| API health / single listener | **200 OK; PID 22272 only** |
| PM-009 Live deliveries | **0** |

Build output retained existing NuGet vulnerability warnings and existing SCSS budget warnings; no package dependency or style budget changes were made.

## UAT-08 — Mixed-market Opportunity scheduler and freshness

### Root cause

- Scheduler due logic, snapshot `DataAsOfSession` and snapshot-level stale status used the TSX calendar globally.
- A single TSX completion watermark could hide a newer completed US session, especially on asymmetric holidays.
- Snapshot reads did not recalculate row expected sessions after time advanced.

### Implementation

- Added independent persisted NYSE/TSX completion watermarks to the existing runtime schedule configuration.
- Scheduler now requires and records both completed exchange sessions.
- A refresh is due when either exchange has a newer completed session.
- Failed attempts do not advance successful watermarks, so the next tick retries.
- Manual or scheduler refreshes update completion watermarks, preventing duplicate refreshes.
- Snapshot `DataAsOfSession` now represents the newest required exchange session.
- Snapshot freshness is derived from listing rows using each row's analysis exchange.
- Existing scheduler, single-flight gate and persistence files are reused; no migration or new scheduler was introduced.

### Files

- `OpportunityScheduleConfig.cs`
- `OpportunityRefreshSchedulerService.cs`
- `OpportunityService.cs`
- `OpportunityRefreshSchedulerTests.cs`

### Acceptance

Tests cover:

- TSX closed / US open.
- US closed / TSX open.
- Current-session completion.
- Failed attempt / retry.
- Successful retry without duplication.
- US stale with TSX current.

The real 18:05 run completed:

- Started: 18:05:39 ET.
- Snapshot 78 persisted: 18:10:57 ET.
- Scheduler recorded success: 18:11:05 ET.
- Snapshot status: `Partial`, only for `CAD=X` benchmark history unavailable.
- 83/84 US and 143/147 TSX rows current for December 29.
- No FINAL ACTION, portfolio, Risk Plan, broker or Live-delivery mutation.

That execution was the pre-remediation normal-day baseline; the asymmetric behavior is verified by deterministic tests against the corrected scheduler.

**Result: VERIFIED PASS with known unrelated benchmark warning.**

## UAT-09 — Authoritative recommendation lifecycle

### Root cause

`FinalActionStatusResolver` treated a later global failed attempt as overriding every prior recommendation, even when a recommendation had already been validated for the current exchange session. Signal Tracker's Active/Revalidation filters used the same global suppression.

### Implementation

- A failed later global attempt now suppresses only a recommendation whose validated session is stale or otherwise unconfirmed.
- A recommendation already validated for the current completed listing session remains `PriorSessionValid`.
- Missing, stale, contradictory, superseded and genuinely invalid evidence remains non-actionable.
- The Signal Tracker Active/Revalidation filter now follows stored symbol validation time rather than a global “latest attempt failed” flag.
- PM-024 consumers remain on the shared Final Action resolver; no PM-009-specific decision logic was added.

### Files

- `FinalActionStatusResolver.cs`
- `SignalsAuditService.cs`
- `FinalActionStatusResolverTests.cs`
- `SignalsAuditServiceTests.cs`
- `SignalsAuditServiceTests.Lifecycle.cs`
- `OpenDecisionsServiceTests.cs`

### Acceptance

Tests cover successful publication followed by a failed same-session attempt, orphan-like incomplete attempts, current BUY/ADD/EXIT/TRIM preservation, stale prior-session suppression, Signal Tracker filtering and CABA/QSR-style lifecycle behavior.

Historical CABA and QSR recommendations invalidated by the valid December 29 EOD result remain invalidated.

**Result: VERIFIED PASS.**

## UAT-10 — Economic-event notification consolidation

### Root cause

The technical notification identity included exact `LevelKind`. QSR.TO's `Support` and `RetestZone` evidence therefore produced separate deliveries at the same economic anchor.

### Implementation

- `Support` and `RetestZone` now share the same `SupportTest` economic identity.
- Monitoring events remain independently persisted.
- Consolidated evidence is appended to the one delivery.
- Symbol, currency, direction, anchor, evidence session and episode remain part of the identity.
- Manual instructions, authoritative EOD actions, different directions, different anchors and new episodes remain distinct.

### Files

- `TradingDecisionNotificationOutboxService.cs`
- `TradingDecisionNotificationOutboxTests.cs`

### Acceptance

Tests cover:

- QSR-style Support + RetestZone consolidation.
- Existing AVGO-style equivalent resistance consolidation.
- Different directions remain separate.
- Distinct manual instructions remain separate.
- New episode remains separate.
- Equivalent evidence survives service restart without duplicate persistence.

**Result: VERIFIED PASS.**

## UAT-11 — Visible stale risk-monitoring warning

### Root cause

The Swing Risk page evaluated the displayed quote with a broader display/evidence policy, but did not expose the scheduler's 10-minute monitoring availability directly.

### Implementation

- Added per-row `MonitoringState`, `MonitoringReason` and `MonitoringAsOfUtc` to the existing Swing response.
- State is derived from the listing quote and persisted scheduler observation using existing 10-minute/feed-delay settings.
- A stale or unavailable open-session quote shows:
  - A summary warning banner.
  - Affected symbols and stale reason.
  - Last provider timestamp.
  - Per-price `Monitoring stale` or `Monitoring unavailable` chip.
- Expected market closure renders without a warning.
- Existing stops, targets, thresholds, tables and operational emails are unchanged.
- No new dashboard, column or data provider was added.

### Files

- `SwingTradingService.cs`
- `swing-trading.models.ts`
- `swing-presenters.ts`
- `risk-monitor-tab.component.ts`
- `risk-monitor-tab.component.html`
- `SwingMonitoringStatusTests.cs`
- Swing presenter and Playwright tests/fixtures.

### Acceptance

Tests cover stale, unavailable, fresh recovery, expected closure, multiple-row display and listing-specific CAD behavior. Desktop and mobile S23 Playwright checks passed.

**Result: VERIFIED PASS.**

## Restart and notification safety

- Existing API was stopped using the application-owned port helper.
- Updated API started as PID `22272`, 18:46:15 ET.
- Exactly one port 5000 listener exists.
- `/api/health` returned `200 {"status":"ok"}`.
- Frontend remains on port 4200.
- Restart created no duplicate Opportunity snapshot.
- Latest snapshot remains 78.
- PM-009 Live deliveries: 0.
- No new FINAL ACTION, portfolio, Risk Plan or broker mutation occurred after the restart.

Operational/EOD emails remain separate from PM-009:

- The existing operational risk warning remains accepted.
- The two December 29 EOD summaries are not PM-009 trading emails; their possible duplication remains an operational review item, not a blocker for Phase 4.

## Remaining runtime verification

No additional full-day UAT is required.

After the four fixes, one ordinary scheduler observation should confirm:

1. The next mixed-market Opportunity schedule uses the stored NYSE/TSX watermarks without duplicate refresh.
2. The first stale Swing quote shows the new warning and clears after recovery.
3. No repeat Live or PM-009 SMTP activity.

An asymmetric-holiday run can be covered deterministically now and should be observed naturally when the next qualifying holiday occurs; it does not block Phase 6 implementation.

## Final decisions

- **Phase 4:** **ACCEPTED with targeted runtime observation remaining**.
- **Phase 6 implementation:** **GO**.
- **Simplified Phase 7:** **PLANNED**.
- **Phase 5 actionable-only policy:** **PLANNED**.
- **Enhanced Shadow / controlled email test:** **PLANNED; separate authorization required**.
- **Live activation:** **NO-GO**.
- **PM-043 / PM-044:** OPEN/DEFERRED; do not block PM-009.

No commit or push was performed.
