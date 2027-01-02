# PM-009 — Integration and Shadow Readiness Report

**Date:** December 31, 2026
**Branch:** `fix/pm-009-pre-market-uat-monitoring`
**Implementation commit:** `bf417e41cbc3962351da72aea5ace32bb1b198b2`
**Mode:** Controlled local Shadow activation
**Operational application:** Started locally for Shadow UAT; no push, merge, or deployment

## Executive result

The approved PM-009 implementation is committed locally, remotely reconciled, backed up, migrated, and active in controlled local Shadow mode.

### Readiness decisions

| Area | Decision | Basis |
|---|---|---|
| Source-control integration | **CONDITIONAL GO** | Implementation is committed locally and fetch confirmed no remote dependency divergence. The local branch is intentionally ahead of `origin/fix/pm-009-pre-market-uat-monitoring`; no push or merge to `develop` occurred. |
| Operational Shadow readiness | **GO** | One API process/listener, one frontend listener, healthy API endpoint, one configured five-minute scheduler path, verified Shadow-only configuration, and migrated operational schema are present. |
| Live-session validation | **NO-GO / PENDING** | The validation time was pre-market before the 09:30 US/Canadian regular sessions. No current-session five-minute cycle or fresh regular-session quote was available to validate live behavior. |

Live email remains disabled.

No personal plan directions were entered. Liz must confirm the eight populated personal levels through the UI.

---

## 1. Source control

## 1.1 Branch and baseline

```text
Branch: fix/pm-009-pre-market-uat-monitoring
Base: develop @ 21fad7c4907102f1eb09fe10411261f72d241cca
Implementation commit: bf417e41cbc3962351da72aea5ace32bb1b198b2
```

## 1.2 Remote reconciliation

`git fetch --prune origin` completed successfully.

Observed:

- `origin/fix/pm-009-pre-market-uat-monitoring` remained at the local branch’s original baseline.
- No remote-only fix-branch commits needed merging.
- Local `origin/develop` remained reconciled with the verified baseline.
- The implementation commit is local only.

No push or merge was performed.

## 1.3 Change review

The implementation commit contains:

- 28 approved implementation, migration, test, SQL, and documentation files.
- 6,509 insertions and 155 deletions.
- The generated EF migration and reviewed idempotent SQL artifact.
- Backend and Angular direction persistence.
- Monitoring semantics and regression coverage.
- The previously approved safety, status wording, technical selection, and comparability changes.
- No database backup file.
- No secret-bearing configuration.
- No unrelated backlog implementation.

`git diff --cached --check` passed before commit.

## 1.4 Out-of-scope work

Not implemented:

- Phase 5A/5B/5C notifications.
- FFH profit-protection thresholds.
- Rogers profit-protection thresholds.
- PM-024 changes.
- Core versus Swing decision thresholds.
- Any automatic personal-plan updates.
- Any Live email enablement.
- Push or merge into `develop`.

---

## 2. Operational database backup

## 2.1 Target verification

```text
Server: HOME-LAPTOP
Database: PortfolioManagerLocal
```

This is the database used by the application’s local default connection.

## 2.2 Backup

```text
Path: D:\PORTFOLIO-MANAGER\artifacts\PortfolioManagerLocal_pm009_pre-personal-directions_20261231.bak
Size: 112,254,976 bytes
```

The first backup attempt requested compression, which SQL Server Express rejected before producing a backup. No migration was applied after that failure.

A second Express-compatible backup completed successfully without compression.

## 2.3 Backup validation

```text
RESTORE VERIFYONLY: passed
Backup CHECKSUM: valid
Backup SHA-256:
30608834508F8B7864088248EB8A4317C51E979DA6E70D1D8498DADB835E5C28
```

---

## 3. Migration preflight and application

## 3.1 Preflight

Before migration:

| Check | Result |
|---|---:|
| Active personal plans | 11 |
| Populated Entry prices | 4 |
| Populated Target prices | 4 |
| Populated Stop prices | 0 |
| Populated personal levels | 8 |
| Risk Plans | 24 |
| Personal direction columns | 0 |
| Personal direction constraint | 0 |
| Latest applied migration | `20261227172922_AddTradingDecisionMonitoring` |
| Pending migration | `20261231120444_AddPersonalLevelDirections` |

No unexpected pending migration was present.

## 3.2 Applied migration

```text
20261231120444_AddPersonalLevelDirections
```

Applied through EF Core:

```text
dotnet ef database update 20261231120444_AddPersonalLevelDirections
```

The EF process reported:

```text
Applying migration '20261231120444_AddPersonalLevelDirections'.
Done.
```

## 3.3 Schema validation

After migration:

| Check | Result |
|---|---:|
| Direction columns | 3 |
| Columns nullable | 3 |
| Check constraint count | 1 |
| Migration history entry count | 1 |
| Pending migrations | 0 |

Columns:

```text
EntryDirection  nvarchar(4) NULL
TargetDirection nvarchar(4) NULL
StopDirection   nvarchar(4) NULL
```

Constraint:

```text
CK_TradingDecisionPlans_PersonalDirections
```

## 3.4 Backward compatibility

No direction was backfilled:

```text
EntryDirection values:  0 non-null
TargetDirection values: 0 non-null
StopDirection values:   0 non-null
```

All existing personal prices remain present and unmodified.

---

## 4. Data-preservation validation

## 4.1 Personal plan checksum

The checksum was calculated from:

- Plan identity.
- Symbol.
- Intent.
- Entry.
- Target.
- Stop.
- Currency.
- Notes.
- Next condition.

| Measurement | Before | After |
|---|---:|---:|
| Active plans | 11 | 11 |
| Entry count | 4 | 4 |
| Target count | 4 | 4 |
| Stop count | 0 | 0 |
| Personal-plan checksum | `-54385377` | `-54385377` |

## 4.2 Risk Plan preservation

| Measurement | Before | After |
|---|---:|---:|
| Risk Plans | 24 | 24 |
| Risk checksum | `47394706` | `47394706` |

No Risk Plan schema, values, stop logic, or target logic changed.

## 4.3 Migration artifact

Reviewed script:

```text
artifacts/pm009-personal-level-directions-20261231.sql
```

The source migration and script use the same schema operation. The script is idempotent and was tested in an isolated schema before operational application.

---

## 5. Local application activation

## 5.1 Release build

The approved local API Release build succeeded before activation.

Build result:

```text
0 errors
2 existing NuGet advisory warnings
```

## 5.2 API

The application was started from the branch’s Release build:

```text
Process: PortfolioManager.Api.exe
PID at verification: 31936
Listener: 0.0.0.0:5000
Environment: Development
Content root: D:\PORTFOLIO-MANAGER\backend\PortfolioManager.Api
```

Listener checks found:

- Exactly one port-5000 listener.
- Exactly one active `PortfolioManager.Api` process.

## 5.3 API health

The application’s public health route is:

```text
GET /api/health
```

Result:

```json
{"status":"ok"}
```

```text
HTTP 200
```

Swagger also returned HTTP 200.

The protected Trading Decisions and monitor-settings endpoints returned HTTP 401 without an authenticated user session, as expected.

## 5.4 Frontend

The Angular development frontend is active:

```text
URL: http://localhost:4200
PID/listener owner at verification: 15560
```

Verified:

- Frontend root returned HTTP 200.
- `/trading-decisions` returned HTTP 200.
- Development build completed successfully.
- Production build was previously verified.

An authenticated operational board was not opened with a user session; the protected page and API behavior were verified by existing Playwright coverage and HTTP auth challenges.

---

## 6. Scheduler and monitoring path

## 6.1 Scheduler uniqueness

One matching operational scheduler path was found:

```text
Task: PortfolioManagerSwingAlerts
Action: powershell.exe
Script: D:\PORTFOLIO-MANAGER\scripts\run-swing-alert-check.ps1
Base URL: http://localhost:5000
State: Ready
Repetition: PT5M
Start boundary: 2026-12-12 09:30
```

No second matching scheduler or API-hosted five-minute task was found in the inspected scope.

## 6.2 Latest scheduler result

At preflight:

```text
Last run: 2026-12-30 16:00 local
Last task result: 0
Next run: 2026-12-31 09:30 local
```

The `Ready` state is not treated as proof of a successful current-day cycle.

## 6.3 Latest persisted monitor run

```text
Started: 2026-12-30 21:00:10 UTC
Completed: 2026-12-30 21:00:12 UTC
Status: Healthy
Symbols requested: 21
Usable quotes: 0
States evaluated: 59
Transitions: 0
Events: 0
Deliveries: 0
Suppressed ambiguous directions: 0
```

That result belongs to the prior closed session and does not validate today’s regular session.

## 6.4 Effective PM-009 monitor settings

Stable runtime settings file:

```text
C:\Users\dimap\AppData\Local\PortfolioManager\config\trading-decision-monitor-config.json
```

Observed:

```text
Enabled: true
Approach ATR multiple: 0.50
Confirmation ATR multiple: 0.10
Re-arm ATR multiple: 0.25
Maximum quote age: 10 minutes
```

Application source and Program startup force:

```text
DeliveryMode = Shadow
LiveDeliveryEnabled = false
```

Persisted notification deliveries:

```text
Shadow / Previewed: 39
Live: 0
```

No Live delivery was created.

---

## 7. Manual UAT readiness

## 7.1 Direction selectors

The plan editor exposes independent selectors:

- Entry monitoring condition.
- Target monitoring condition.
- Stop monitoring condition.

Options:

- At or below.
- At or above.
- Monitoring off — direction unconfirmed.

The complete four-device Playwright suite verified create, edit, save, change, reload, and persistence of the condition selectors.

## 7.2 Eight existing unconfirmed levels

After migration, the operational database contains:

| Symbol | Intent | Saved level | Field | Direction | Intended UAT confirmation |
|---|---:|---:|---|---:|---|
| ALAB | BUY | USD 190 | Entry | Unverified | At or below |
| ASTS | BUY | USD 23 | Entry | Unverified | At or below |
| CAT | ADD | USD 542 | Target | Unverified | At or below |
| CNR.TO | BUY | CAD 170 | Target | Unverified | At or below |
| CP.TO | SELL | CAD 137 | Target | Unverified | At or above |
| MDA.TO | TRIM | CAD 48 | Target | Unverified | At or above |
| FFH.TO | PROTECT | CAD 2,920 | Entry | Unverified | Confirm protection condition |
| RCI-B.TO | PROTECT | CAD 54 | Entry | Unverified | Confirm protection condition |

No operational plan was modified.

## 7.3 FFH and RCI placement

FFH.TO 2,920 and RCI-B.TO 54 are currently stored in the Entry field.

If Liz determines that these are protective stops, she should review moving each value into the Stop field rather than confirming it as an Entry. The application does not automatically reinterpret or move either value.

## 7.4 ALAB technical-level validation

Latest ALAB technical snapshot:

```text
Evidence session: 2026-12-30
Status: Succeeded
ResistanceTarget / VerifiedStructural: 207.4399
```

No valid support or entry trigger was present in the latest snapshot.

Resulting policy behavior:

- Technical Level: unavailable; resistance is not duplicated.
- Resistance: 207.4399, subject to current technical evidence.
- My Level: USD 190 from the personal plan.

This matches the generic no-duplication rule and does not hardcode ALAB prices.

---

## 8. Automated validation retained

## 8.1 Backend

```text
173 passed
0 failed
0 skipped
```

## 8.2 Angular

```text
3 test files passed
36 tests passed
```

## 8.3 Playwright

Complete affected Trading Decisions suite:

```text
92 passed
0 failed
0 skipped
```

Devices:

- Desktop Chrome.
- Pixel Tablet.
- Samsung S21.
- Samsung S23.

## 8.4 Production builds

- Backend Release: passed.
- Angular production: passed.

Existing package-advisory and stylesheet-budget warnings remain.

---

## 9. Trading-session readiness

## 9.1 Pre-market status

At report time, the regular US and Canadian sessions had not opened.

Pre-market readiness is:

- Local API healthy.
- Local frontend healthy.
- One API listener.
- One frontend listener.
- One five-minute scheduler path configured for the regular-session window.
- Shadow-only delivery.
- Live delivery disabled.
- Migration applied.
- Legacy directions intentionally null.

## 9.2 Live-session validation

Not yet available:

- Fresh US regular-session quote.
- Fresh Canadian regular-session quote.
- Today’s completed five-minute monitor cycle.
- Independent live technical/personal evaluation.
- Live authenticated board refresh after 09:30.
- Current-session FINAL ACTION parity observation.

The scheduled task’s next run is 09:30 local. No event was simulated and no portfolio record was changed to manufacture validation evidence.

---

## 10. Outstanding limitations

1. The local implementation commit is ahead of the remote fix branch and has not been pushed.
2. The application and frontend are running as local Shadow services; this is not a remote deployment.
3. All eight populated personal levels remain unconfirmed until Liz edits and saves them.
4. No regular-session cycle has run since activation.
5. The first current-session cycle is still required to validate fresh US/Canadian quotes.
6. The authenticated Trading Decisions page requires Liz’s local user session; the unauthenticated protected API correctly returns 401.
7. Historical migration-chain initialization from an empty database retains an unrelated pre-existing `OptionItems` failure; it did not affect the approved incremental operational migration.
8. NuGet advisory and Angular stylesheet-budget warnings remain outside this scope.

---

## 11. Final decisions

## 11.1 Integration — CONDITIONAL GO

The patch is committed and remote reconciliation succeeded, but:

- The commit is not pushed.
- Remote review/merge into `develop` remains separate.

## 11.2 Operational Shadow readiness — GO

The local environment is ready for controlled Shadow UAT:

- Verified backup.
- Verified migration.
- Healthy API.
- Healthy frontend.
- One API listener.
- One scheduler path.
- Shadow-only delivery.
- No Live delivery.
- Legacy directions intentionally unverified.

## 11.3 Live-session validation — NO-GO / PENDING

Current regular-session validation cannot be claimed before:

1. 09:30 US/Canadian regular-session opening.
2. A fresh quote for each relevant exchange.
3. At least one successful completed five-minute monitor cycle.
4. Authenticated Trading Decisions observation.
5. Zero Live delivery confirmation.

## Final operational instruction

Keep the local API and frontend running in Shadow mode. Ask Liz to confirm the eight displayed personal-level directions through the existing edit dialog. Do not enable Live email, push, merge, or deploy.
