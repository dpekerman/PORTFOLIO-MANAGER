# PM-009 December 28 Remediation Results

**Executed:** 2026-12-28 ET  
**Branch:** `feature/pm-009-trading-decisions`  
**Decision:** **CONDITIONAL GO for December 29 combined US/Canadian Shadow UAT**

## UAT-04 — stale API process ownership

### Root cause

`run-eod-automation-trigger.ps1` and `run-swing-alert-check.ps1` accepted a healthy localhost response without proving a single process owned every port-5000 listener. During a build-aware restart, only one owner could be stopped. An old `dotnet` listener remained on loopback while the updated `PortfolioManager.Api.exe` bound another interface.

### Implementation

- Added `scripts/backend-port-ownership.ps1`.
- Enumerates all IPv4/IPv6 listeners for port 5000.
- Classifies only `PortfolioManager.Api` or `dotnet ... PortfolioManager.Api.dll` processes as application-owned.
- Refuses to terminate unrelated owners.
- Stops every application-owned owner and waits for complete port release.
- Rejects a multi-listener conflict with a clear error.
- `start-backend.bat`, Swing trigger and EOD trigger now use the helper.
- EOD/Swing logs include backend PID, startup time and executable path.

### Evidence

Clean restart produced:

- Backend: one process on `0.0.0.0:5000`, PID 21460, classified Portfolio Manager.
- Frontend: one process on `0.0.0.0:4200`.
- `Assert-NoBackendPortConflict -Port 5000`: pass.
- API health: HTTP 200.

## UAT-05 — economic notification deduplication

### Root cause

Delivery identity used the individual event key. Two valid monitoring events for the same economic action therefore generated two previews:

- AVGO technical Resistance 403 from two evidence identities;
- CABA EOD confirmation from Support and Resistance levels;
- AVGO personal Entry and Target at the same manual level.

### Implementation

The persistent outbox still creates and preserves every monitoring event, but DeliveryKey is now an economic identity:

- Technical: user + listing + currency + event type + level kind/direction + anchor + evidence session + episode.
- Manual: additionally manual plan, intent and wording.
- Authoritative EOD: one identity per listing/currency/action/session/episode, independent of supporting level.

Equivalent events update the existing preview with consolidated evidence instead of adding another delivery. Distinct personal instructions remain separate when instruction, direction or price differs. Delivery-level rowversion uniqueness and the existing monitor gate remain in place.

### Tests

- Equivalent technical Resistance levels → one delivery.
- CABA EOD Support/Resistance → one authoritative delivery.
- Distinct manual instructions → two deliveries.
- Existing Swing precedence unchanged.
- Existing repeated queue idempotency unchanged.

No December 28 event or preview was deleted or rewritten.

## UAT-06 — EOD execution remaining Running

### Root cause

The in-memory coordinator correctly prevents duplicate runs in one process, but on restart it had no record of an abandoned coordinator task. `EvaluationStatusReader` could report a stale heartbeat as Interrupted, while `AutomationRunLogs` remained `Running`.

### Implementation

Added `AutomationRunOrphanRecoveryService`, started at backend initialization:

- reclassifies only stale `Running` records with no completion and heartbeat older than 45 minutes;
- marks them `Failed` with `ErrorStep=OrphanedExecution`;
- records the recovery in AuditLogs;
- never fabricates a completed publication.

Runtime result:

- 15:51 run remains the authoritative publication: `PartialSuccess`, completed 16:30:34 ET, 59 holdings published.
- 17:10 run was automatically changed from stale `Running` to `Failed/OrphanedExecution` on the clean restart.
- It retained the original heartbeat, error evidence and run history.

## UAT-07 — personal price semantics and re-arm

### Verified behavior

Directions remain correct:

- BUY/ADD Entry: Down.
- BUY/ADD Target: Up.
- SELL/TRIM Entry and Target: Up.
- Personal invalidation: Down for non-WATCH plans.

The defect was wording, not direction: generic “zone touched” reasons could imply target achievement without proving a crossing. Event reasons now state whether the personal condition was already true on the first valid observation or crossed after the prior sample.

No threshold or hysteresis change was made.

AVGO:

- current Entry 390 and Target 400 remain distinct conditions;
- the old 395 TRIM Entry/Target represented the same legacy economic level and can consolidate at notification level;
- the 400 target advanced to episode 2 after a valid re-arm. The exact re-arm quote was not persisted, so that specific runtime sample remains NOT OBSERVED;
- unchanged-condition repeated events remain suppressed while the state is triggered.

## Automated verification

- Backend focused tests: **54/54 passed**.
- Notification consolidation, manual direction, re-arm, monitor state, restart-safe evidence and orphan recovery covered.
- Frontend shared refresh/store tests: **29/29 passed**.
- Angular production build: **passed**.
- PowerShell syntax validation: **passed** for the new ownership helper and modified trigger scripts.
- `git diff --check`: **passed**.

Existing NuGet vulnerability warnings remain unrelated and pre-existing.

## Runtime and safety

- No December 28 events/previews were deleted.
- No Shadow preview was replayed on restart.
- No Live records or SMTP attempts exist.
- FINAL ACTION, RiskPlan, broker-stop and portfolio mutation checks remained clean.
- The corrected process model now reaches one binary through localhost, and Angular/scheduler targets match.

## Phase 5 dependencies still deferred

The current backend/UI still deliberately force Shadow and LiveDelivery false. Before any Live test:

- guarded independent Live enable/disable control;
- recipient-limited controlled test endpoint;
- stale queued Live-message expiry;
- production activation review;
- restart/retry/duplicate delivery rehearsal.

## December 29 readiness

**CONDITIONAL GO**

The mandatory fixes are implemented and unit/build verified, with a clean one-listener restart completed. The remaining requirement before TSX open is to verify the first 09:30 CAD quote cycle produces fresh TSX rows and that the scheduled EOD/monitor scripts identify one backend owner.
