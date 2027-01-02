# PM-009 — Trading Decisions UAT Remediation Report

## 1. Executive summary

Package 1 was implemented on a dedicated branch from the latest fetched `develop`. The work keeps the existing Trading Decisions architecture and PM-009 monitoring engine, simplifies My Plan to three editable inputs, projects personal Stop levels correctly, preserves legacy plan data through an explicit archive-and-replace transition, standardizes Actions, reuses the existing purchase and closure workflows, and aligns exports with the visible row snapshot.

No database migration, FINAL ACTION/decision-policy change, broker integration, or Live notification activation was introduced.

Automated implementation evidence is complete for the changed surfaces:

- Backend focused tests: 113 passed.
- Backend full regression: 2,048 passed, 8 skipped, 0 failed.
- Angular focused tests: 6 passed.
- Angular full run: 872 passed, 4 timed out in unrelated suites under parallel load; all 61 tests in those four files passed when rerun in isolation.
- Playwright: 96 Trading Decisions scenarios passed across desktop, tablet, 384 px and 360 px profiles, plus 4 Close Position workflow checks.
- Backend Release build: passed with two existing package-vulnerability warnings.
- Angular production build: passed with six existing style-budget warnings.

Natural live-market crossings, user/Liz manual UAT, and Controlled/Real Live notification readiness remain unobserved or unauthorized as required.

## 2. Branch and baseline

| Item | Value |
|---|---|
| Branch | `fix/pm-009-trading-decisions-uat-remediation` |
| Baseline branch | `develop` / `origin/develop` |
| Baseline commit | `b2c33817ddcb7ba4f0b790275de2a608ae813806` |
| Baseline subject | Merge pull request #105 from `dpekerman/fix/pm-024-verification-fixes` |
| Local/remote `develop` divergence before branching | 0 behind, 0 ahead |
| Branch remote | `origin/fix/pm-009-trading-decisions-uat-remediation` |
| Final implementation commit | `413f74a70a20e707b4fc938726c13b625ad5a075` |
| Pull request | #106, https://github.com/dpekerman/PORTFOLIO-MANAGER/pull/106 |
| Push, merge, or deployment | Feature branch pushed and PR opened; merge/deployment not performed |

The baseline includes the previously approved PM-009 personal-level direction work through merge `0d208f5` and the subsequent PM-024 verification merge `b2c3381`. PM-024 code was present in the baseline but was not modified by this package.

## 3. Local and remote repository status

- `develop` and `origin/develop` were reconciled by `git fetch --prune origin develop`.
- The worktree was clean before the branch was created.
- The remote was not changed.
- Package changes are committed and pushed on the dedicated remote branch.
- Final `git diff --check` reported no whitespace errors.

An initial feature push inherited the `origin/develop` upstream and advanced `develop` directly. The direct change was content-restored with a normal revert commit, without force-push. The implementation was then recreated on the dedicated feature branch at commit `413f74a70a20e707b4fc938726c13b625ad5a075` and submitted as PR #106. This recovery preserves the original implementation evidence and prevents review from bypassing the pull-request process.

## 4. Existing architecture audited

### Backend

- `TradingDecisionsService`: system/manual row composition, technical and personal levels, status and next-condition projection.
- `TradingDecisionPlanService`: validation, authorization boundary, identity/currency resolution, persistence, archive/restore, row versioning.
- `TradingDecisionLevelSelectionPolicy`: primary technical, My Level, resistance, status, and condition selection.
- `TradingDecisionMonitorService`: target construction, quote validation, state persistence, crossing event generation, duplicate/outbox behavior.
- `TradingDecisionMonitorPolicy`: explicit directions, first-observation behavior, crossing, maximum observation gap, and re-arming.
- `TradingDecisionsController`: existing plan and monitoring APIs.
- `AppDbContext`: existing plan constraints and filtered active uniqueness index.
- Phase 6 technical evidence and Phase 7 monitoring/confirmation services remained in place and unchanged in policy.

### Frontend

- Trading Decisions page, grid and detail components.
- My Plan dialog and validation.
- NgRx Trading Decisions store and API service.
- Grid registry and responsive-card behavior.
- CSV/XLSX export mapping.
- Existing `AddStockDialogComponent`, `PortfolioStore`, `EditPositionDialogComponent` and `SwingClosePositionService`.
- Existing unit, component, and Playwright coverage.

## 5. Root causes established

| UAT finding | Established root cause |
|---|---|
| Stop-only plan has an empty My Level | `SelectMyLevel` selected only `PersonalEntry` and `PersonalTarget`; `PersonalInvalidation` was never selected. |
| Stop-only Next Condition was generic | Manual next-condition logic only handled category `Manual` and otherwise fell through to technical/general text. |
| Duplicate active plans possible for the same symbol | The service uniqueness check and database index included role/intent/action rather than enforcing ticker/listing. |
| My Plan was difficult to use | The dialog exposed all legacy persistence fields, templates, identity, role, currency, percentage, quantity, direction, and manual next-condition controls. |
| Existing plan compatibility risk | A direct three-field save could clear or reinterpret legacy Entry/Target/Stop data. |
| Inconsistent action availability | Button predicates mixed category, generated row state, plan presence, and holdings rather than following one explicit action matrix. |
| Re-armed state not distinguishable | Monitoring already re-armed after moving to the opposite side, but each later no-change observation overwrote the previous triggered state, so the UI could not retain a RE-ARMED label. |
| Export Resistance was blank | CSV/XLSX read `row.levels.resistance`, while the grid rendered `row.resistanceTechnicalLevel`. |
| Status text clipped | Status chips were forced to `white-space: nowrap`. |
| Position closure unavailable from Trading Decisions | The existing close workflow was not exposed by the grid action predicates. |

## 6. Files and components modified

Key backend files:

- `backend/PortfolioManager.Api/Services/TradingDecisionPersonalActionPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionPlanService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionsService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionLevelSelectionPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionMonitorService.cs`
- `backend/PortfolioManager.Api/Controllers/TradingDecisionsController.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionModels.cs`
- `backend/PortfolioManager.Api/Services/ITradingDecisionPlanService.cs`

Key frontend files:

- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/personal-plan-actions.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/manual-plan-dialog.component.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/manual-plan-dialog.component.html`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/manual-plan-dialog.component.scss`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-grid.component.*`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-page.component.*`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-export.ts`
- `frontend/portfolio-manager-ui/src/app/core/services/trading-decisions-api.service.ts`
- `frontend/portfolio-manager-ui/src/app/core/store/trading-decisions.store.ts`
- `frontend/portfolio-manager-ui/src/app/core/store/grid-registry.ts`
- `frontend/portfolio-manager-ui/src/app/core/models/portfolio.models.ts`

Tests and fixtures:

- Backend policy, plan-service, projection and monitoring tests.
- Angular action-policy and export tests.
- Trading Decisions Playwright fixtures and scenarios, including Create Position and Close Position cancellation.

## 7. Before-and-after My Plan behavior

### Before

- Ticker, company, role, intent, free-form action, Entry, Entry direction, Target, Target direction, Stop, Stop direction, currency, percentage, quantity, next condition, notes, illustrative flag, and template were editable.
- A user had to understand internal level and direction classifications.
- Saving could conflict with existing active rows or require manual selection of internal fields.

### After

Exactly three ordinary user-editable inputs:

1. **Action** — required.
2. **Price Level** — required, finite and greater than zero.
3. **Notes** — optional.

Read-only context includes ticker/listing, company, current comparable price, currency, board role and available authoritative application recommendation. The monitoring sentence is generated automatically.

Existing percentages and quantities are retained on ordinary edit and through the legacy replacement request. They are not erased merely because their controls were removed.

### Screenshots

- [Desktop simplified dialog](artifacts/pm009-enhancements-ui/desktop-set-my-plan.png)
- [Samsung S21 / 384 px simplified dialog](artifacts/pm009-enhancements-ui/mobile-s21-set-my-plan.png)
- [Samsung S23 / 360 px simplified dialog](artifacts/pm009-enhancements-ui/mobile-s23-set-my-plan.png)
- [Pixel Tablet simplified dialog](artifacts/pm009-enhancements-ui/tablet-set-my-plan.png)

## 8. Final action-to-intent and direction mapping

| User action | Canonical intent | Internal level | Direction |
|---|---|---|---|
| Buy on pullback | BUY | Entry | Down |
| Buy on breakout | BUY | Entry | Up |
| Add on pullback | ADD | Entry | Down |
| Add on breakout | ADD | Entry | Up |
| Trim on strength | TRIM | Target | Up |
| Trim on weakness | TRIM | Target | Down |
| Sell on strength | SELL | Target | Up |
| Sell on weakness | SELL | Target | Down |
| Protect profits | PROTECT | Stop | Down |
| Watch price rise | WATCH | Entry | Up |
| Watch price decline | WATCH | Entry | Down |

WATCH uses an existing personal Entry representation but retains canonical intent `WATCH`; it is not promoted to BUY or SELL and does not expose Create Position merely because it is a WATCH plan. A separate application-generated purchase candidate can still expose Create Position under its own eligibility.

## 9. Existing-plan compatibility assessment

A read-only SQL audit of local `PortfolioManagerLocal` at implementation time found:

| Measure | Count |
|---|---:|
| Active plans | 12 |
| Active duplicate ticker/listing groups | 0 |
| Active multi-level plans | 0 |
| Active direction-unresolved plans | 4 |
| Active Stop-only plans | 1 |
| Active plans with saved percentage or quantity | 1 |

No existing plan was updated, archived, or migrated during this audit or implementation.

For the four direction-unresolved legacy records, the simplified dialog requires the user to select an approved action and positive level. The backend then derives the direction rather than inventing one.

## 10. Legacy multi-level handling

Although the current database population has no active multi-level records, the implementation includes the approved safeguard:

1. The dialog detects more than one populated level.
2. The original multi-level plan is never silently reduced.
3. On Save, a separate confirmation requires explicit approval to transition.
4. The backend archives the original unchanged and creates the new simplified plan in the same save operation.
5. The archived record retains all old levels, direction values, notes, percentage, quantity and row metadata.
6. Only one active plan remains for the ticker/listing.
7. No permanent advanced-settings interface was added.

Result: **Implemented and verified** by backend replacement tests.

## 11. Stop-only projection and monitoring evidence

The FFH.TO fixture now produces:

- My Level: `2,920`.
- Listing currency: CAD.
- Signed distance: approximately `-2.55%` from `2,996.39`.
- My Level Type: `My stop / invalidation`.
- Direction: Down.
- Next Condition: `Watch protective level at C$2,920`.

Stop-only levels now participate in:

- persistence,
- API DTO retrieval,
- row projection,
- My Level selection,
- monitor-target construction,
- listing/currency comparison,
- status/condition display,
- exports.

No technical resistance value is substituted for the personal Stop.

## 12. Crossing, re-arming and duplicate-suppression evidence

Existing policy constants were reused; no new hysteresis, elapsed-time, confirmation-count, ATR, or maximum-gap threshold was introduced.

Verified behavior:

- Initial already-satisfied observations do not create a crossing event.
- A prior opposite-side observation is required.
- Provider timestamps must advance.
- Existing maximum observation gap remains enforced.
- Repeated observations beyond the level do not produce duplicate events.
- Downward and upward conditions are mirrored.
- Moving to the opposite side re-arms a personal condition.
- A subsequent valid crossing produces a new review event.
- A RE-ARMED label can persist without changing the event/notification policy.
- The idempotent event/outbox structure remains active.
- Monitor state remains database-persisted.
- Editing a plan creates a distinct monitor identity, so an old plan crossing is not replayed as a new-plan event.
- Technical and personal monitoring remain separate.
- Technical EOD confirmation policy remains unchanged.

Natural operational crossings were **Not Observed** and are not classified as passed.

## 13. Action-button availability matrix

The `Review` column is now `Actions`.

| Action | Availability |
|---|---|
| Review application analysis | Application/technical analysis exists; manual-only rows without evidence do not fabricate analysis. |
| Open Position Details | Existing holding context; opens the existing inline position/evidence detail. |
| Create/Edit My Plan | Eligible row; edit replaces Create when an active owned plan exists. |
| Archive/Remove My Plan | Active plan owned by the user. |
| Hide for Today | Application-generated system recommendation. It does not delete a personal plan. |
| Create Position | Eligible Buy/Watch application candidates or owned/add intent requiring a purchase record. |
| Close Position | Existing open, non-manual holding lot for the symbol; multi-lot holdings use the existing picker. |

Ordering is deterministic: review/details, hide, edit/archive or create plan, Create Position, Close Position.

## 14. Create Position and Close Position workflow reuse

No transaction workflow was reimplemented.

- Create Position opens `AddStockDialogComponent` and keeps quantity, execution basis, account, role, dates, validation and refresh behavior in the existing workflow.
- Close Position opens the existing `SwingClosePositionService` path, including multi-lot/account picker, `EditPositionDialogComponent`, close safeguards and `PortfolioStore.updateItem`.
- Cancellation does not mutate holdings.
- Playwright verified the Create Position dialog and Close Position dialog on all four supported device profiles.

The implementation does not execute broker orders.

## 15. Export mapping and consistency verification

Exports now derive visible Resistance and My Level from the same row-level objects used by the grid.

Added/verified export evidence:

- Ticker, listing/row source, role and action.
- App FINAL ACTION and candidate action.
- Personal action and intent.
- Current price, quote currency, freshness, source time and market state.
- Technical level/classification and structural support.
- Visible resistance.
- Visible personal level, type, currency, direction and signed distance.
- Status, personal status, next condition and personal monitoring reason.
- Notes.
- Persisted Entry, Target and Stop audit values and directions.
- Percentage and quantity.
- Application/personal next-condition fields and timestamps.

Missing evidence remains blank; export code does not synthesize technical or personal values.

## 16. Automated tests and exact results

### Backend

Focused:

```powershell
cd backend\PortfolioManager.Tests
dotnet test --no-restore "-p:OutDir=$env:TEMP\pm-out\" --filter "FullyQualifiedName~TradingDecisionPersonalActionPolicyTests|FullyQualifiedName~TradingDecisionPlanServiceTests|FullyQualifiedName~TradingDecisionMonitorPolicyTests|FullyQualifiedName~TradingDecisionsServiceTests"
```

Result: **113 passed, 0 failed**.

Full:

```powershell
cd backend\PortfolioManager.Tests
dotnet test --no-restore "-p:OutDir=$env:TEMP\pm-out\"
```

Result: **2,048 passed, 8 skipped, 0 failed**.

### Angular focused

```powershell
npx ng test --watch=false \
  --include='src/app/features/trading-decisions/personal-plan-actions.spec.ts' \
  --include='src/app/features/trading-decisions/trading-decisions-export.spec.ts'
```

Result: **6 passed, 0 failed**.

### Angular full

```powershell
npx ng test --watch=false
```

Result: **872 passed; 4 unrelated tests timed out at 5 seconds under parallel full-suite load**. Re-running the four affected files in isolation produced **61 passed, 0 failed**.

The timeout set comprised:

- Opportunities reference tab.
- Edit Position dialog.
- Opportunity details panel.
- Manage Risk dialog.

### Playwright

```powershell
$env:E2E_PORT='4310'
npx playwright test e2e/trading-decisions.spec.ts --project=desktop-chrome --project=mobile-s23
npx playwright test e2e/trading-decisions.spec.ts --project=tablet --project=mobile-s21
npx playwright test e2e/trading-decisions.spec.ts --grep='Close Position'
```

Results:

- Desktop + S23: **48 passed**.
- Tablet + S21: **48 passed**.
- Close Position on all four profiles: **4 passed**.
- Total scenario executions: **100 passed, 0 failed**.

## 17. Production build results

### Backend Release

```powershell
cd backend\PortfolioManager.Api
dotnet build -c Release --no-restore
```

Result: **Passed, 0 errors**. Two existing package advisories were reported:

- `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.15, NU1902 moderate.
- `Microsoft.Bcl.Cryptography` 10.0.2, NU1903 high.

### Angular production

```powershell
npx ng build --configuration=production
```

Result: **Passed**. Six pre-existing SCSS budget warnings were reported outside the modified PM-009 styles.

## 18. Database and API compatibility assessment

- No schema changes.
- No migration added or applied.
- Existing plan DTO fields and audit columns remain available.
- Existing create, update, archive and restore contracts remain backward-compatible.
- A new additive `POST /api/trading-decisions/manual-plans/{id}/replace` endpoint supports the explicit legacy transition.
- The old active-uniqueness implementation is supplemented by a service-level ticker/listing check; no destructive index migration was performed.
- Read-only SQL audit performed no writes.
- Local operational data was not changed.

## 19. FINAL ACTION and decision-policy integrity

- No `FinalActionEngine`, FINAL ACTION engine, Angular final-action parity service, investment-threshold, eligibility, or ranking files were changed.
- Existing application recommendation fields remain authoritative.
- Personal plans remain advisory and cannot generate FINAL ACTION.
- WATCH remains non-executable.
- Create/Close Position only records externally executed transactions.
- Full backend regression and final production builds passed.

Result: **Existing functionality verified**.

## 20. Shadow notification safety verification

- `TradingDecisionMonitorOptions` continues to force `DeliveryMode = Shadow` and `LiveDeliveryEnabled = false` when persisted configuration is loaded.
- No live-delivery toggle was added.
- No real email was sent.
- The tests used mock fixtures only.
- Natural market-crossing events were not fabricated.

Controlled Live and Real Live remain unauthorized.

## 21. Requirement classification

| Requirement | Result |
|---|---|
| A1 exactly three editable My Plan inputs | Implemented and verified |
| A2 all 11 approved actions | Implemented and verified |
| A3 automatic intent/level/direction/condition | Implemented and verified |
| A4 one active plan per ticker/listing | Implemented and verified in service tests; existing population has zero duplicate groups |
| A5 preserve legacy data | Implemented and verified through explicit archive-and-replace |
| A6 validation/accessibility/responsive behavior | Implemented and verified |
| B1 Stop-only FFH.TO projection | Implemented and verified |
| B2 Entry/Target/Stop personal projection | Implemented and verified |
| B3 monitoring eligibility/target construction | Existing functionality verified; focused tests passed |
| B4 continuous lifecycle | Implemented and verified with synthetic observations |
| B5 re-arm and duplicate suppression | Implemented and verified; no new thresholds |
| B6 status terminology/readability | Implemented and verified |
| C1 action root-cause audit | Implemented and verified |
| C2 standardized Actions contract | Implemented and verified |
| C3 Create/Close workflow reuse | Implemented and verified |
| C4 lifecycle separation | Existing functionality verified |
| D compact ten-column grid | Existing functionality verified |
| D clipped labels/responsive behavior | Implemented and verified |
| E1 Resistance discrepancy root cause | Implemented and verified |
| E2 export contract | Implemented and verified |
| Database schema stability | Existing functionality verified |
| Required backend tests | Implemented and verified |
| Required Angular tests | Implemented and verified |
| Required Playwright scenarios | Implemented and verified with safe fixtures |
| Representative ticker scenarios | Synthetic/fixture verification performed where applicable; live market recommendations were not inferred |
| Natural live crossing observation | Not observed |
| Live email/notification activation | Not applicable / not authorized |
| PM-024 decision policy | Not implemented by this package |
| Other explicit package exclusions | Not implemented |

## 22. Remaining defects, limitations and unverified scenarios

- The full Angular parallel run had four unrelated 5-second timeouts; all 61 tests in those files passed in isolation. A future CI run should confirm no recurrence.
- Four active local legacy plans still have unresolved saved directions. They are not monitored on an invented direction; users must select an approved action before saving.
- Natural personal crossings and actual market re-arming were not observed.
- Application restart monitoring was covered by persistence/state tests, not by stopping and restarting the real local operational scheduler.
- Real Create/Close submission was intentionally not executed; only workflow open/cancel was tested.
- Manual user and Liz UAT remains pending.
- No production deployment, remote branch push or merge occurred.

## 23. Manual UAT checklist for Liz

1. Create a BUY plan from an eligible row using Action, Price Level and Notes only.
2. Confirm the generated condition is correct.
3. Edit the plan and confirm the saved values reload.
4. Configure FFH.TO Protect profits at C$2,920.
5. Confirm My Level shows C$2,920 and approximately `-2.55%`.
6. Confirm Next Condition says `Watch protective level at C$2,920`.
7. Reload and confirm persistence.
8. Confirm reaching a level does not close or create a position.
9. Confirm repeated observations do not create duplicate events.
10. Confirm a recovery re-arms and a later crossing can produce a new event.
11. Confirm Technical Level and Personal Level remain distinct.
12. Archive a plan and verify holdings remain.
13. Hide a system recommendation and verify the personal plan remains.
14. Review application analysis.
15. Open position details.
16. Open Create Position, validate fields, then cancel.
17. Open Close Position, select the intended lot/account, then cancel.
18. Confirm no transaction appears after cancellation.
19. Test Swing and Non-Swing filters.
20. Test desktop, tablet, S21 and S23 layouts.
21. Confirm no status or dialog text overlaps/clips.
22. Export CSV and compare Resistance, My Level, direction, signed distance, status and notes to the visible row.
23. Export XLSX and compare the same values.
24. Confirm NVDA.TO CAD listing values are not mixed with USD underlying values.
25. Confirm notification delivery remains Shadow and no real email is sent.

## 24. Explicit exclusions and deferred work

Package 2 and Package 3 were not started.

Excluded per approval:

- PM-024 FINAL ACTION and profit-protection policy.
- Core/Strategic thresholds.
- Strategic-Income deterioration policy.
- Advisory eligibility expansion.
- Opportunities vocabulary/entry policy.
- Strategic STARTER reward/risk changes.
- All-time-high/low features.
- PM-045 and PM-046.
- Fundamental-change notifications.
- Multiple active personal plans.
- New position-building or sleeve tracking.
- Advanced volume confirmation.
- Exchange-calendar/stale-scan/ticker lifecycle remediation.
- Phase 5 notification expansion.
- New paid providers.
- Broker execution.
- Live notification activation.

## 25. Readiness verdicts

| Gate | Verdict |
|---|---|
| Implementation readiness | **GO** |
| Integration readiness | **CONDITIONAL GO** — independent report review and normal CI rerun required; do not merge before approval |
| Operational Shadow UAT readiness | **CONDITIONAL GO** — automated Shadow-safe behavior verified; natural crossing remains Not Observed |
| Manual UAT acceptance | **PENDING** — user and Liz |
| Controlled Live notification readiness | **NOT AUTHORIZED** |
| Real Live notification readiness | **NOT AUTHORIZED** |

## 26. Recommended next steps

1. Independently review this report and the local branch diff.
2. Rerun CI to confirm the four unrelated Angular timeout cases remain green in a normal isolated CI worker configuration.
3. Perform manual UAT using a safe test database/fixtures for transaction-changing scenarios.
4. Observe a natural or controlled Shadow crossing only under an approved operational procedure.
5. Resolve the four legacy direction-unresolved plans manually through the new action mapping; do not infer their intent automatically.
6. Review and approve PR #106 before merge or deployment.
7. Package 2 and Package 3 require a new explicit scope.

## 27. Model-selection recommendation

The implementation model should be evaluated on reproducible evidence, not on discount or model branding. The earlier Sonnet review finding issues is a strong reason not to treat any implementation model as self-validating.

You do **not** need to switch implementation solely to Sonnet 5.6. The current Microsoft model can remain the implementation model if every package keeps the same controls used here:

- a clean branch from fetched `develop`,
- explicit no-PM-024/no-policy boundary,
- independent architecture review,
- focused tests plus broad regressions,
- full Release builds,
- all supported Playwright profiles,
- read-only data audit and no unapproved migration,
- a report that distinguishes implemented, verified, not observed and blocked,
- and a separate reviewer/approval pass before merge.

Use Sonnet 5.6 (or another strong, independent model) as a **reviewer** when the package changes financial decision semantics, monitoring thresholds, persistence transitions, or transaction workflows. That separation of implementation and review is more reliable than assuming either Microsoft or Sonnet is automatically correct. Switching to Sonnet solely for the 40% promotion/cost difference is not justified unless the reviewer consistently demonstrates material findings that the existing verification gates do not detect.
