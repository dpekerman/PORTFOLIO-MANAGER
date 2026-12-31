# PM-009 — Personal-Level Direction Implementation Report

**Date:** December 31, 2026
**Branch:** `fix/pm-009-pre-market-uat-monitoring`
**Local base:** `develop` at `21fad7c4907102f1eb09fe10411261f72d241cca`
**Implementation scope:** Persisted direction for personal Entry, Target, and Stop conditions
**Operational application:** Not started, replaced, merged, pushed, or deployed

## Executive summary

The PM-009 personal-level monitoring blocker has been implemented locally without guessing direction from plan intent, field name, or quote position.

Each populated personal Entry, Target, and Stop can now have an independent, explicitly confirmed condition:

- **At or above** — persisted as `Up`.
- **At or below** — persisted as `Down`.
- **No direction selected** — the price remains saved, but monitoring remains unverified/disabled.

Legacy plans are not backfilled. Their existing values and notes are preserved. A user can confirm a direction by editing a plan in the existing manual-plan dialog; no new Trading Decisions grid column was added.

The migration is additive, nullable, backward compatible, and generated as:

```text
20261231120444_AddPersonalLevelDirections
```

It was tested against an isolated synthetic PM-009 schema. The operational database was not migrated.

### Readiness decisions

| Area | Decision | Summary |
|---|---|---|
| Local implementation | **GO** | API, database model, monitor semantics, form workflow, regression tests, Playwright workflow, and production builds pass. |
| Source-control integration | **CONDITIONAL GO** | Remote `develop` reconciliation and final independent review remain required. The local branch includes the prior safety remediation and the direction implementation. |
| Operational monitoring | **NO-GO** | No API process/listener was active, the health endpoint was unreachable, current-session quotes were unavailable, and the operational schema has not received the authorized migration. |

No personal-plan or Risk Plan record was changed in the operational database.

---

## 1. Source-control and working-tree status

### Branch

```text
fix/pm-009-pre-market-uat-monitoring
```

### Baseline

```text
develop @ 21fad7c4907102f1eb09fe10411261f72d241cca
```

The locally available:

- Phase 6 functionality.
- Phase 7 intraday confirmation.
- `feature/pm-009-personal-level-ux`.

are included in the local baseline.

Remote freshness was not fetched and remains an integration concern.

### Working-tree state

The branch contains a mixture of staged implementation files and a small set of additional unstaged final changes. No commit was created.

Not performed:

- Remote fetch.
- Merge.
- Push.
- Commit.
- Deployment.
- Operational application restart or replacement.
- Operational migration.

---

## 2. Accepted remediation preserved

The direction implementation preserves the prior accepted safety corrections:

1. No fabricated crossing from an initial observation.
2. No personal reached state without compatible explicit evidence.
3. Entry, Target, and Stop use different status wording.
4. Resistance cannot be duplicated into the technical trigger column.
5. Listing and currency comparability are checked.
6. Technical and personal monitoring remain independent.
7. Phase 7 sustained-hold and volume/confirmation policies remain unchanged.
8. FINAL ACTION remains authoritative and unchanged.

---

## 3. Architecture and data-model decision

## 3.1 Reused existing direction abstraction

The existing monitor model already uses:

```text
TradingDecisionTriggerDirections.Up
TradingDecisionTriggerDirections.Down
```

No new enum or parallel direction abstraction was introduced.

User-facing mappings:

| Persisted value | User-facing label | Comparison |
|---|---|---|
| `Up` | At or above | `current price >= level` |
| `Down` | At or below | `current price <= level` |

## 3.2 Persisted fields

Three nullable string fields were added to `TradingDecisionPlan`:

```text
EntryDirection
TargetDirection
StopDirection
```

Each field is independent of the other two.

### Null semantics

If a personal price is populated and its direction is null:

- The value remains saved.
- The board can still display My Level.
- No personal crossing is generated.
- The board reports the level as direction unverified.
- The edit dialog identifies monitoring as “off — direction unconfirmed.”

## 3.3 Validation

The API permits a saved price with null direction for backward compatibility and user review.

The API rejects:

- Any direction other than Up or Down.
- A direction without a corresponding price.
- A non-positive price.

The frontend sends null for a level whose price was removed.

## 3.4 Monitor target propagation

The personal level DTO now carries the persisted `TriggerDirection`. `TradingDecisionMonitorService` copies that explicit value to the monitor target. The monitor key includes:

- Plan/level identity.
- Price.
- Direction.
- Personal policy version.

Therefore, changing a price or direction creates a new monitor identity. Historical state with an incompatible identity does not populate the current board condition.

## 3.5 Frontend workflow

The existing manual-plan dialog contains a direction selector directly below each populated level:

- Entry monitoring condition.
- Target monitoring condition.
- Stop monitoring condition.

The dialog:

- Requires no inferred default.
- Offers **At or below** and **At or above**.
- Offers “Monitoring off — direction unconfirmed.”
- Persists the selected values through create and edit requests.
- Allows existing plans to be edited and confirmed.
- Adds no Trading Decisions grid column.

---

## 4. Migration

## 4.1 Exact migration

```text
20261231120444_AddPersonalLevelDirections
```

Generated files:

```text
backend/PortfolioManager.Api/Data/Migrations/20261231120444_AddPersonalLevelDirections.cs
backend/PortfolioManager.Api/Data/Migrations/20261231120444_AddPersonalLevelDirections.Designer.cs
backend/PortfolioManager.Api/Data/Migrations/AppDbContextModelSnapshot.cs
```

Generated idempotent script:

```text
artifacts/pm009-personal-level-directions-20261231.sql
```

## 4.2 Schema changes

`TradingDecisionPlans` receives:

| Column | SQL type | Nullable | Default/backfill |
|---|---|---:|---|
| `EntryDirection` | `nvarchar(4)` | Yes | None |
| `TargetDirection` | `nvarchar(4)` | Yes | None |
| `StopDirection` | `nvarchar(4)` | Yes | None |

Constraint:

```text
CK_TradingDecisionPlans_PersonalDirections
```

Rules:

- Direction is null, `Up`, or `Down`.
- Entry direction requires EntryPrice.
- Target direction requires TargetPrice.
- Stop direction requires StopPrice.

## 4.3 Migration safety

- Additive only.
- No table replacement.
- No automatic direction backfill.
- No destructive data update.
- Existing price, intent, notes, and plan metadata remain unchanged.
- Down migration removes the new constraint and nullable columns.

## 4.4 Isolated validation

The incremental migration script was applied twice against an isolated synthetic pre-migration PM-009 schema.

Verified:

- Existing legacy row with Entry, Target, and Stop prices survived.
- All three directions remained null.
- New columns were nullable `nvarchar(4)`.
- A valid `Down` direction persisted.
- Invalid direction `Side` was rejected.
- A direction without a corresponding price was rejected.
- Migration history contained exactly one entry for the migration.
- Second script application was idempotent.
- The isolated database was removed after validation.

The repository’s full historical migration chain cannot initialize a brand-new database because a pre-existing unrelated historical migration references a missing `OptionItems` table. The new incremental migration itself was validated independently and is not the cause of that historical-chain failure.

## 4.5 Operational database

Read-only inspection confirmed:

```text
EntryDirection column count: 0
TargetDirection column count: 0
StopDirection column count: 0
```

The migration was **not** applied to the operational database.

---

## 5. Legacy-plan impact assessment

## 5.1 Read-only active-plan audit

| Metric | Count |
|---|---:|
| Active personal plans | 11 |
| Plans with populated Entry | 4 |
| Plans with populated Target | 4 |
| Plans with populated Stop | 0 |
| Total populated personal levels | 8 |
| Directions available in operational schema | 0 |
| Unresolved direction values before migration/confirmation | 8 |

## 5.2 Active plan details

| Symbol | Intent | Entry | Target | Stop | Currency |
|---|---:|---:|---:|---:|---|
| ALAB | BUY | 190.0000 | — | — | USD |
| ASTS | BUY | 23.0000 | — | — | USD |
| AVGO.TO | WATCH | — | — | — | CAD |
| BDT.TO | SELL | — | — | — | CAD |
| CAT | ADD | — | 542.0000 | — | USD |
| CNR.TO | BUY | — | 170.0000 | — | CAD |
| CP.TO | SELL | — | 137.0000 | — | CAD |
| FFH.TO | PROTECT | 2920.0000 | — | — | CAD |
| LLY | ADD | — | — | — | USD |
| MDA.TO | TRIM | — | 48.0000 | — | CAD |
| RCI-B.TO | PROTECT | 54.0000 | — | — | CAD |

## 5.3 Historical personal stop state

The database contains one historical PM-009 personal stop monitor state:

```text
BDT.TO
LevelKind: PersonalInvalidation
Direction: Down
State: WAIT
Policy: pm009-monitor-v2
AnchorPrice: 83.3500
```

The current active BDT.TO plan has no Stop price. The historical state is not compatible with the new explicit-direction personal policy and is not used as reached evidence.

No currently active plan has a persisted Stop price in the operational audit.

## 5.4 Saved Risk Plan impact

Read-only audit found **24 Risk Plan rows**.

The migration and monitor changes do not alter:

- Risk Plan schema.
- Risk Plan target/stop values.
- Risk Plan target selection.
- Swing stop-loss calculation.
- Swing target calculation.

## 5.5 User confirmation path

For every legacy plan:

1. Open Trading Decisions.
2. Select the plan’s Edit action.
3. Locate the Entry/Target/Stop condition.
4. Select At or below or At or above.
5. Save.
6. Reload/restart confirmation is preserved through API/DB persistence.

No ticker-specific operational record was changed by this implementation.

---

## 6. Monitoring semantics

## 6.1 Approaching

Personal approach is based on actual movement of valid provider observations toward a confirmed threshold:

- At or above: prior and current remain below, and current moved upward.
- At or below: prior and current remain above, and current moved downward.

The condition enters `APPROACHING` without creating an event. If the next valid observation moves away, it returns to `WAIT`.

## 6.2 Initial observation already satisfied

When the first valid observation already satisfies the condition:

- State becomes `CONDITION_SATISFIED`.
- No crossing event is created.
- No Shadow or Live delivery is generated.
- The UI says “already satisfied” and explicitly states that no new crossing is claimed.

This is especially important for personal Stop conditions.

## 6.3 Newly observed crossing

A personal crossing requires:

- Explicit persisted direction.
- Prior valid observed price.
- Advancing provider timestamp.
- Maximum observation gap not exceeded.
- Prior price on the opposite side.
- Current price satisfying the threshold.

Only then is `ZONE_TOUCHED` produced and a manual review event eligible for Shadow delivery.

## 6.4 Unverified direction

Missing or incompatible direction produces:

```text
DIRECTION UNVERIFIED
```

No personal event or delivery is generated.

## 6.5 Stale or incomparable quote

Existing quote validation remains active:

- Correct listing symbol required.
- Correct currency required.
- Regular session required.
- Current exchange session required.
- Provider timestamp must exist and not be in the future.
- Quote age must be within the configured limit or feed-delay rules.
- Repeated timestamps do not advance technical or personal confirmation.

## 6.6 Phase 7

Unchanged:

- 3 distinct observations.
- 10-minute minimum elapsed time.
- 5-minute expected cadence.
- 10-minute maximum confirmation gap.
- ATR approach/confirmation/re-arm multiples.
- Technical versus personal monitor identity and state separation.

---

## 7. Status wording

### New crossing

| Personal level | Status |
|---|---|
| Entry | `ENTRY REACHED` |
| Target | `TARGET REACHED` |
| Stop | `STOP REACHED` |

### Initial already satisfied

| Personal level | Status |
|---|---|
| Entry | `ENTRY ALREADY SATISFIED` |
| Target | `TARGET ALREADY SATISFIED` |
| Stop | `STOP ALREADY SATISFIED` |

### Unresolved legacy condition

```text
DIRECTION UNVERIFIED
```

### Existing technical states

Technical status and wording remain:

- APPROACHING
- TESTING
- CONFIRMATION PENDING
- SUPPORT HELD
- BREAKOUT HELD
- CONDITION FAILED
- DATA ISSUE

No reached wording is used for an Entry as if it were a Target.

---

## 8. Before/after examples

The UAT values below are test cases only. No ticker-specific production rules were added and no operational records were updated.

## 8.1 ALAB — USD 190, At or below

| State | Behavior |
|---|---|
| Before | Intent/field semantics could lead to false legacy interpretation; an initial satisfied observation could appear reached. |
| After | A saved `Down` direction monitors a move from above 190 to 190 or below. A first observation below/equal 190 displays already satisfied without a crossing. |

## 8.2 ASTS — USD 23, At or below

Same downward semantics as ALAB.

## 8.3 CAT — USD 542, At or below

The legacy populated Target can be confirmed as a downward condition. The Target field remains a Target, but its monitoring direction is independent of the field label.

## 8.4 CNR.TO — CAD 170, At or below

The saved Target remains unchanged. Direction must be confirmed in the plan editor. Technical and personal conditions remain independent.

## 8.5 CP.TO — CAD 137, At or above

The saved Target remains unchanged. A user-confirmed `Up` direction monitors a move from below 137 to 137 or above.

## 8.6 Initial stop

If a newly started monitor sees a Stop below/above condition already true:

```text
STOP ALREADY SATISFIED
No new crossing claimed.
```

This is not presented as a newly observed breach event.

---

## 9. Changed files

## 9.1 Backend models and migration

- `backend/PortfolioManager.Api/Data/AppDbContext.cs`
- `backend/PortfolioManager.Api/Data/Migrations/20261231120444_AddPersonalLevelDirections.cs`
- `backend/PortfolioManager.Api/Data/Migrations/20261231120444_AddPersonalLevelDirections.Designer.cs`
- `backend/PortfolioManager.Api/Data/Migrations/AppDbContextModelSnapshot.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionModels.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionMonitorModels.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionPlan.cs`

## 9.2 Backend services

- `backend/PortfolioManager.Api/Services/TradingDecisionLevelSelectionPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionMonitorPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionMonitorService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionPlanService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionsService.cs`

## 9.3 Backend tests

- `backend/PortfolioManager.Tests/TradingDecisionMonitorPolicyTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionMonitorServiceTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionPlanServiceTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionQuoteValidatorTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionsServiceTests.cs`

## 9.4 Frontend

- `frontend/portfolio-manager-ui/src/app/core/models/portfolio.models.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/manual-plan-dialog.component.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/manual-plan-dialog.component.html`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-grid.component.html`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-grid.component.scss`
- `frontend/portfolio-manager-ui/e2e/fixtures/trading-decisions.ts`
- `frontend/portfolio-manager-ui/e2e/trading-decisions.spec.ts`

## 9.5 Reports and migration script

- `artifacts/pm009-personal-level-directions-20261231.sql`
- `docs/pm009-personal-level-ux-results.md`
- `docs/pm009-pre-market-uat-monitoring-implementation-report-2026-12-31.md`
- `docs/PM-009-Personal-Level-Direction-Implementation-Report.md`

---

## 10. Automated regression results

## 10.1 Backend

Relevant backend PM-009, session, and monitoring tests:

```text
Passed: 173
Failed: 0
Skipped: 0
```

Covered:

- Create/edit direction persistence.
- Service restart/reload persistence.
- Entry, Target, and Stop directions.
- Upward and downward crossings.
- All five confirmed UAT examples as deterministic tests.
- Missing legacy direction.
- Saving a populated price without monitoring direction.
- Invalid direction rejection.
- Direction without price rejection.
- Price and direction identity invalidation.
- Initial observation already satisfied.
- Initial satisfied Stop.
- Approaching then crossing.
- Approaching moving away.
- Duplicate provider timestamp.
- Excessive provider gap.
- Stale quote.
- Listing and currency mismatch.
- US/Canadian session handling.
- Independent technical monitoring.
- FINAL ACTION preservation.
- Risk Plan separation.

## 10.2 Angular

Focused Angular tests:

```text
Test files: 3 passed
Tests: 36 passed
```

The tested areas:

- Trading Decisions store.
- Trading Decisions export.
- Automatic application refresh.

## 10.3 Playwright

Complete affected Trading Decisions suite:

```text
92 passed
0 failed
0 skipped
```

Projects:

- `desktop-chrome`
- `tablet`
- `mobile-s21`
- `mobile-s23`

The workflow test verifies:

- Select Entry price.
- Select At or below.
- Save plan.
- Edit plan.
- Reload saved direction.
- Change price.
- Change direction to At or above.
- Update plan.
- Reload and verify persisted value/direction.

## 10.4 Builds

Backend Release:

```text
Succeeded
0 errors
2 existing vulnerability warning categories
```

Angular production:

```text
Succeeded
0 errors
Existing stylesheet-budget warnings
```

## 10.5 Patch validation

```text
git diff --check: passed
```

---

## 11. Operational readiness investigation

## 11.1 Application process and health

At final read-only inspection:

- No `PortfolioManager.Api` process.
- No listener on port 5000.
- `http://localhost:5000/health` returned connection failure and HTTP `000`.

No operational application was started.

## 11.2 Scheduler configuration

One matching scheduled task was found:

```text
PortfolioManagerSwingAlerts
State: Ready
Repetition: PT5M
Start boundary: 2026-12-12 09:30
```

A Ready scheduled task does not prove successful application monitoring and is not treated as such.

## 11.3 Latest completed cycle

Latest persisted completed cycle:

```text
Started: 2026-12-30 21:00:10.2858021 UTC
Completed: 2026-12-30 21:00:12.3876074 UTC
Status: Healthy
Symbols requested: 21
Usable quotes: 0
States evaluated: 59
Transitions: 0
Events: 0
Deliveries: 0
Suppressed ambiguous directions: 0
```

This is a prior closed-session cycle and does not establish today’s regular-session readiness.

## 11.4 US and Canadian session readiness

Code and deterministic tests cover:

- US-listed regular sessions.
- Canadian-listed regular sessions.
- Canadian holiday handling.
- Prior-session quote rejection.
- Current exchange-session provider timestamps.

Live current-session readiness was not established because the API was not running and no fresh current-session quotes were available in the persisted cycle.

## 11.5 Effective Shadow configuration

Source configuration forces:

```text
DeliveryMode = Shadow
LiveDeliveryEnabled = false
```

Persisted delivery records:

```text
Shadow / Previewed: 39
Live: 0
```

The in-process configuration endpoint could not be queried because the API was down. The code path and persisted delivery evidence remain Shadow-only.

---

## 12. Remaining limitations

1. The operational database has not received the migration.
2. All existing active populated personal levels remain direction-unconfirmed until a user edits and saves them.
3. The eight active personal levels will not emit personal crossings until directions are confirmed.
4. The API/listener was not running during verification.
5. No current-session US or Canadian cycle was observed.
6. Remote reconciliation is pending.
7. The repository’s full historical migration chain has an unrelated pre-existing `OptionItems` failure in a blank database; the incremental PM-009 migration was independently validated.
8. Existing NuGet advisory warnings remain.
9. Existing Angular stylesheet-budget warnings remain.

---

## 13. Final readiness decisions

## 13.1 Implementation — GO

The implementation is complete for the scoped local requirement:

- Explicit direction is captured and persisted.
- The database migration is generated and isolated-tested.
- Personal monitoring handles approach, initial satisfied, crossing, stale, and unverified states.
- The complete affected backend, Angular, Playwright, and build validation passes.
- No deferred Phase 5A or profit-management behavior was introduced.

## 13.2 Source-control integration — CONDITIONAL GO

Required before integration:

1. Independent review approval.
2. Remote `develop` reconciliation.
3. Review and acceptance of the migration.
4. Confirm staged/unstaged changes are captured as intended.
5. Re-run targeted backend checks if remote reconciliation changes dependencies.

## 13.3 Operational readiness — NO-GO

Required before any operational monitoring decision:

1. Authorize and apply the reviewed migration.
2. Start or deploy only the approved build.
3. Confirm one healthy application process/listener.
4. Confirm the health endpoint.
5. Confirm exactly one operational scheduler path.
6. Confirm one fresh US and Canadian regular-session cycle.
7. Confirm Shadow mode and disabled Live delivery through the running endpoint.
8. Confirm affected legacy plans are either explicitly confirmed or intentionally unverified.
9. Confirm no Live PM-009 deliveries.

---

## 14. Independent-review decision points

- [ ] Approve nullable `EntryDirection`, `TargetDirection`, and `StopDirection`.
- [ ] Approve reuse of existing `Up`/`Down` monitor constants.
- [ ] Approve no automatic backfill for 8 legacy levels.
- [ ] Approve `CONDITION_SATISFIED` with no event for an initial satisfied observation.
- [ ] Approve `APPROACHING` as movement toward a confirmed condition.
- [ ] Approve explicit prior-observation crossing requirement.
- [ ] Approve monitor identity invalidation after price/direction changes.
- [ ] Approve migration `20261231120444_AddPersonalLevelDirections`.
- [ ] Approve user confirmation through the existing edit dialog.
- [ ] Approve the operational NO-GO until migration and live health checks are complete.

## Final recommendation

Accept the branch for independent integration review as a **complete local implementation**. Do not apply or deploy it operationally yet. The code is tested, but the environment is not ready and the operational migration and legacy direction confirmations remain explicit review/approval steps.
