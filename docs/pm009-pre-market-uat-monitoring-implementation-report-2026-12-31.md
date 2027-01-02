# PM-009 — Pre-Market UAT Monitoring Remediation

**Date:** December 31, 2026
**Branch:** `fix/pm-009-pre-market-uat-monitoring`
**Local baseline:** `develop` at `21fad7c4907102f1eb09fe10411261f72d241cca`
**Delivery mode:** Local implementation and testing only; Shadow mode preserved
**Scope:** Personal-level direction safety, condition-specific status wording, technical-level selection, quote comparability, and regression protection

## Executive decision

| Decision area | Recommendation | Basis |
|---|---|---|
| Local implementation readiness | **NO-GO for complete personal-level monitoring** | The safety remediation builds and passes tests, but legacy personal plans do not contain reliable persisted direction. Explicit direction capture is required before personal-level monitoring can be considered complete. |
| Source-control integration readiness | **CONDITIONAL GO** | The safety patch is locally testable and based on the locally integrated Phase 6, Phase 7, and personal-level UX baseline. Independent review and remote reconciliation are still required. |
| Production monitoring readiness | **NO-GO** | No API listener was active on port 5000 during the final runtime check. The last completed monitoring cycle had no usable quotes, and current-session runtime health could not be established. |

This branch is suitable for independent code review as a **safe suppression and projection remediation**. It is not a complete production monitoring solution because it intentionally does not guess missing personal-level direction.

No commit, merge, push, deployment, migration, or live event simulation was performed.

---

## 1. Source-control status

### Baseline verification

- Local `develop` was clean before implementation.
- The fix branch was created from local `develop`.
- The verified baseline commit was:

```text
21fad7c4907102f1eb09fe10411261f72d241cca
```

- Locally available Phase 6 functionality is integrated into `develop`.
- Phase 7 functionality is integrated into `develop`.
- `feature/pm-009-personal-level-ux` is integrated into `develop`.
- Remote freshness was not fetched and remains unverified.

The cached local Phase 6 branch and its `develop` ancestor have different commit IDs but equivalent approved patch content. This does not remove the requirement for remote reconciliation before merge or deployment.

### Branch state

```text
fix/pm-009-pre-market-uat-monitoring
```

The branch contains uncommitted implementation, test, and report changes only. `develop` was not modified directly.

---

## 2. Scope and exclusions

### Implemented scope

- Correct handling of unknown or unreliable personal-level direction.
- Prevent reached events from initial observations.
- Require a real observed crossing for explicitly directed personal conditions.
- Reject repeated or non-advancing provider observations.
- Distinguish Entry, Target, and Stop status wording.
- Prevent captured resistance from occupying the technical trigger column.
- Preserve personal and technical monitoring independence.
- Prevent quote validation reuse across different currencies.
- Require listing and currency compatibility before using monitored quotes.
- Add backend and Playwright regression coverage.
- Preserve the existing Shadow-only notification configuration.

### Explicitly excluded

- FFH.TO profit-protection escalation.
- Rogers RCI-B.TO profit-protection escalation.
- Core versus Swing threshold changes.
- Overbought or all-time-high position-management behavior.
- PM-024 FINAL ACTION decision-engine audit.
- Phase 5A, 5B, or 5C notification processing.
- Automatic stop changes.
- New trading recommendations.
- Changes to persisted personal plans.
- Changes to saved Risk Plans.
- Changes to portfolio holdings or transactions.
- Database migrations.
- Live email enablement.
- Push, merge, or deployment.

---

## 3. Root-cause analysis

## 3.1 Personal monitoring direction was inferred

### Previous behavior

`TradingDecisionMonitorPolicy` assigned a direction from combinations of:

- `ManualIntent`, such as BUY, ADD, SELL, or TRIM.
- `LevelKind`, such as PersonalEntry or PersonalTarget.

In particular, every supported PersonalTarget was treated as an upward condition, while Entry direction was inferred from intent.

### Why this was unsafe

The persisted plan model contains:

- Intent.
- Manual action.
- Entry.
- Target.
- Stop.
- User notes and next-condition text.

It does **not** contain an explicit, validated monitoring direction for each personal level.

Therefore, the old policy could reinterpret a legacy Target as an upward target even when the user intended it as a pullback or downward condition. That inference is not recoverable from the labels alone.

This caused false or misleading reached states for:

- ALAB 190.
- ASTS 23.
- CAT 542.
- CNR.TO 170.

CP.TO 137 is intended as an upward approach, but the same missing direction field means that it cannot be safely distinguished from a coincidentally similar legacy Target without explicit persisted direction.

### Corrective behavior

The policy now accepts a personal direction only when the monitor target carries an explicit `TriggerDirection` of Up or Down. Missing direction is unresolved.

Unresolved personal levels:

- Do not create monitoring state.
- Do not create events.
- Do not create notification deliveries.
- Are projected as **DIRECTION UNVERIFIED**.
- Do not display a reached condition.

This preserves the saved plan and avoids silently rewriting its meaning.

## 3.2 Initial observations could be treated as reached events

### Previous behavior

The manual-policy branch allowed a touched state to produce a Personal Review event without requiring prior evidence. If the first valid quote was already above or below the level, the event could be described as “already at or above” or “already at or below,” while still entering a reached state.

### Why this was unsafe

An initial observation establishes the starting side of the condition, not a crossing. A restart, refresh, stale quote, or scheduler resume could therefore fabricate the appearance that the condition had just become true.

### Corrective behavior

For explicitly directed personal levels:

- Initial satisfaction does not create an event.
- The prior price and provider timestamp must exist.
- The provider timestamp must advance.
- The elapsed provider gap must be no more than the existing maximum observation gap.
- The prior observation must be on the opposite side of the threshold.
- The current observation must reach or cross the threshold.

An initial valid quote is stored as the baseline but does not claim a crossing.

## 3.3 Status wording conflated condition types

### Previous behavior

All personal `ZONE_TOUCHED` states used generic `PERSONAL LEVEL REACHED` wording. Detail language attempted to infer the condition from level kind and intent, but the grid still exposed a generic reached status.

An Entry could therefore be presented as a Target reached condition or interpreted inconsistently.

### Corrective behavior

The display status now uses condition-specific labels:

| Level kind | Grid label | Detail/next condition |
|---|---|---|
| PersonalEntry | `ENTRY REACHED` | Intent-specific entry wording, such as “My buy price reached” |
| PersonalTarget | `TARGET REACHED` | “Saved personal target reached; review plan” |
| PersonalInvalidation | `STOP REACHED` | “Personal stop condition reached; review plan” |
| Unknown or absent persisted direction | `DIRECTION UNVERIFIED` | “No crossing can be verified” |

The board retains its existing status colors and the authoritative application action remains unchanged.

## 3.4 Technical resistance could replace a BUY technical trigger

### Previous behavior

For BUY and WATCH rows, captured technical evidence could be selected before support and entry-trigger candidates without excluding resistance-like captured levels. This allowed the same resistance price to appear in:

- Technical Level.
- Resistance.

### Corrective behavior

Captured thesis evidence is now eligible as the technical trigger only when its kind is:

- `RetestZone`.
- `Support`.
- `BreakoutReclaim`.

`ResistanceTarget` is never admitted as a technical trigger.

Fallback selection is also restricted to trigger-relevant kinds. If no suitable support, entry, reclaim, or invalidation evidence exists, the technical trigger is null/unavailable rather than copied from resistance.

### ALAB regression

The deterministic ALAB case verifies:

- A `CapturedThesis` resistance at 207.44 is eligible only for Resistance.
- A valid support remains the Technical Level.
- If only resistance exists, no Technical Level is selected.
- The historical price values are test evidence only and are not hardcoded into production logic.

## 3.5 Quote validation cache crossed currency boundaries

### Previous behavior

The monitor reused quote validation by symbol. If a symbol had multiple monitoring targets with different expected currencies, the first target’s validation could be reused for the second target.

### Corrective behavior

Validation is cached by:

- Symbol.
- Expected target currency.

This prevents a valid USD comparison from being reused for a CAD comparison, or vice versa.

Board projection also checks:

- Monitor-state symbol equals row symbol.
- Monitor-state currency equals the applicable level or quote currency.
- The provider observation remains current and within the configured age limit.

---

## 4. Persisted personal-plan audit

Read-only local database inspection found these active plans:

| Symbol | Intent | Entry | Target | Stop | Currency | Local interpretation |
|---|---:|---:|---:|---:|---|---|
| ALAB | BUY | 190.00 | — | — | USD | Direction is not persisted; display as unverified |
| ASTS | BUY | 23.00 | — | — | USD | Direction is not persisted; display as unverified |
| CAT | ADD | — | 542.00 | — | USD | Legacy Target-only; direction is not persisted |
| CNR.TO | BUY | — | 170.00 | — | CAD | Legacy Target-only; direction is not persisted |
| CP.TO | SELL | — | 137.00 | — | CAD | Intended upward condition supplied by UAT, but no safe persisted direction field exists |
| AVGO | — | — | — | — | — | No active AVGO plan was found in the local database |

No personal plan values, intent, or records were modified.

### Historical monitor states

The local database contains prior `pm009-monitor-v2` states for several affected symbols:

- ALAB: PersonalTarget, Up, `ZONE_TOUCHED`.
- ASTS: PersonalTarget, Up, `ZONE_TOUCHED`.
- CAT: PersonalTarget, Up, `ZONE_TOUCHED`.
- CNR.TO: PersonalTarget, Up, `ZONE_TOUCHED`.
- CP.TO: PersonalTarget, Up, `WAIT`.

These states are evidence of prior policy inference, not proof of the intended personal-plan condition. The new projection intentionally ignores old personal states for reached-condition display because their policy version is not the explicit-direction version.

AVGO had historical personal Entry and Target states in the database, but no active AVGO plan was present at the time of the read-only audit. The reported AVGO USD 190 Entry could not be tied to a currently persisted active plan.

---

## 5. Implementation details

## 5.1 Personal policy

Modified:

- `TradingDecisionMonitorPolicy`

Added:

- `PersonalPolicyVersion = "pm009-personal-v3"`.
- Explicit direction-only resolution for personal targets.
- Initial-observation suppression.
- Distinct advancing provider timestamp requirement.
- Maximum-gap protection for personal crossing evidence.
- Opposite-side prior observation requirement.

## 5.2 Target construction

Modified:

- `TradingDecisionMonitorService`

Added or changed:

- Personal targets use the new personal-policy version.
- Ambiguous personal targets are counted separately and do not become normal monitor states.
- Quote validation is separated by symbol and expected currency.
- A service run is not classified as quote-unavailable solely because all personal targets were safely suppressed as ambiguous.

Existing technical confirmation behavior remains independent.

## 5.3 Board projection and wording

Modified:

- `TradingDecisionsService`
- `TradingDecisionModels`
- Angular `TradingDecisionPersonalCondition`
- Trading Decisions grid template

Added:

- `DIRECTION UNVERIFIED` personal-condition state.
- Condition-specific display labels.
- No reached condition from legacy personal states.
- Current quote status now applies to any active monitor state, not only technical states.
- EXIT wording remains authoritative when a personal direction is unverified.
- Monitored quote adoption requires matching symbol and currency.

## 5.4 Technical-level selection

Modified:

- `TradingDecisionLevelSelectionPolicy`

Changes:

- Captured thesis resistance is excluded from technical-trigger selection.
- Generic fallback selection is limited to trigger-relevant kinds.
- Resistance remains selected independently.
- Null technical level is preferred to duplicated resistance.

---

## 6. Files changed

### Backend implementation

- `backend/PortfolioManager.Api/Models/TradingDecisionModels.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionLevelSelectionPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionMonitorPolicy.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionMonitorService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionsService.cs`

### Backend tests

- `backend/PortfolioManager.Tests/TradingDecisionMonitorPolicyTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionMonitorServiceTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionQuoteValidatorTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionsServiceTests.cs`

### Frontend

- `frontend/portfolio-manager-ui/src/app/core/models/portfolio.models.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/trading-decisions-grid.component.html`
- `frontend/portfolio-manager-ui/e2e/trading-decisions.spec.ts`

### Documentation

- `docs/pm009-personal-level-ux-results.md`
- This implementation report.

---

## 7. Before and after behavior

## 7.1 ALAB

| Aspect | Before | After this local patch |
|---|---|---|
| Saved plan | BUY Entry 190 USD | Unchanged |
| Personal direction | Implicitly inferred from stored kind/intent and historical state | `DIRECTION UNVERIFIED` because no explicit direction is persisted |
| Reached status | Could be produced by legacy upward interpretation | Not displayed from legacy evidence |
| New event on refresh/restart | Not safely guaranteed | Suppressed without explicit direction and prior crossing evidence |
| Technical level | Captured resistance could be eligible as trigger | Resistance is excluded; valid support/entry remains independent |

## 7.2 ASTS

| Aspect | Before | After this local patch |
|---|---|---|
| Saved plan | BUY Entry 23 USD | Unchanged |
| Personal direction | Could be treated as inferred | `DIRECTION UNVERIFIED` |
| Initial satisfied quote | Could still appear as a reached state | Baseline only; no crossing event |
| Historical reached state | Upward legacy state existed | Not treated as valid explicit-direction evidence |

## 7.3 CAT

| Aspect | Before | After this local patch |
|---|---|---|
| Saved plan | ADD Target 542 USD | Unchanged |
| Direction | Legacy policy treated Target upward | Unknown; not silently rewritten |
| Reached status | Historical upward `ZONE_TOUCHED` could show reached | `DIRECTION UNVERIFIED` |
| Condition type | Generic personal target wording could be misleading | Target is explicitly called Target when genuinely verified |

## 7.4 CNR.TO

| Aspect | Before | After this local patch |
|---|---|---|
| Saved plan | BUY Target 170 CAD | Unchanged |
| Direction | Legacy policy treated Target upward | Unknown; downward UAT intent is not persisted |
| Reached status | Could be shown when price was above 170 | Not displayed without explicit direction |
| Technical monitoring | Independent technical evidence remains available | Unchanged |

## 7.5 CP.TO

| Aspect | Before | After this local patch |
|---|---|---|
| Saved plan | SELL Target 137 CAD | Unchanged |
| Intended UAT direction | Upward approach | Recognized as UAT input only, not reconstructed into persisted state |
| New status | Previously WAIT or generic reached semantics | `DIRECTION UNVERIFIED` until explicit direction is captured |
| Risk to user | Avoids false downward inference and false reached event | Safe suppression |

## 7.6 AVGO

- The report’s AVGO USD 190 Entry case could not be tied to an active local plan.
- Entry display logic is corrected generically and covered by tests.
- A true personal Entry now displays `ENTRY REACHED`, never `TARGET REACHED`.

---

## 8. Regression coverage

### Backend unit and integration coverage

The relevant PM-009 test suite passed:

```text
Passed: 156
Failed: 0
Skipped: 0
```

Covered behavior includes:

- Explicit downward crossing.
- Explicit upward crossing.
- Initial observation already beyond the threshold.
- Repeated provider timestamp.
- Null provider timestamp.
- Excessive provider gap.
- Ambiguous personal direction suppression.
- Entry, Target, and Stop wording.
- ALAB-style captured-resistance exclusion.
- No technical-level duplication when only resistance exists.
- Technical monitoring independence from ambiguous personal targets.
- Restart-safe personal behavior.
- Restart-safe Phase 7 technical behavior.
- Stale or incompatible quote rejection.
- Listing and currency mismatch rejection.
- US versus Canadian trading-session calendars.
- Quote reuse isolation by currency.
- Authoritative application action preservation.

### Angular unit tests

Focused Angular tests passed:

```text
Test files: 3 passed
Tests: 36 passed
```

The covered areas were:

- Trading Decisions store.
- Trading Decisions export.
- Automatic application refresh.

### Playwright

The initial selected four-device run completed:

```text
16 passed
4 failed
```

The four failures were isolated to the newly added unverified-direction test. They were caused by a deterministic fixture timing race: the test modified the CP.TO row before the fixture’s technical-evidence setup completed. The test was corrected to wait for fixture readiness.

The rerun passed:

```text
Personal condition status tests: 8 passed
Desktop, tablet, Samsung S21, Samsung S23
```

Responsive Trading Decisions checks passed:

```text
4 passed
Desktop, tablet, Samsung S21, Samsung S23
```

### Production builds

Backend Release build:

```text
Build succeeded
0 errors
2 package vulnerability warnings
```

Angular production build:

```text
Application bundle generation complete
0 errors
Existing stylesheet budget warnings
```

---

## 9. Existing-functionality preservation

The implementation does not change:

- Authoritative FINAL ACTION generation.
- FINAL ACTION thresholds.
- Manual-plan persistence.
- Saved Risk Plans.
- Swing stop-loss or target calculations.
- Phase 7 observation count.
- Phase 7 ten-minute hold requirement.
- Phase 7 ATR thresholds.
- Five-minute scheduling cadence.
- Automatic frontend refresh behavior.
- Notification mode.
- Email delivery configuration.
- Portfolio holdings or transactions.

Technical and personal monitoring remain separate:

- An ambiguous personal target does not block a technical event.
- A technical held/failure state retains grid priority.
- Personal details remain independent when a valid explicit-direction state exists.

---

## 10. Runtime and operational evidence

## 10.1 Scheduler

Read-only inspection found one matching scheduled task:

```text
PortfolioManagerSwingAlerts
State: Ready
Last successful task run: 2026-12-30 16:00 local
Next run: 2026-12-31 09:30 local
Repetition: every 5 minutes
Duration: 6 hours 30 minutes
```

This confirms one configured matching task in the inspected scheduler scope. It does not prove an API process was running or that the task reached the application successfully.

## 10.2 Listener uniqueness

No listener on port 5000 and no `PortfolioManager.Api` process were found at final inspection.

The prior process had exited. Therefore:

- Listener uniqueness cannot currently be proven operationally.
- The API is not ready for production monitoring until it is started and health-checked.

## 10.3 Latest completed monitoring cycle

The latest completed local monitor run was:

```text
Started:   2026-12-30 21:00:10 UTC
Completed: 2026-12-30 21:00:12 UTC
Status:    Healthy
Symbols:   21
Usable quotes: 0
States evaluated: 59
Transitions: 0
Events: 0
Ambiguous directions: 0
```

The cycle’s `Healthy` status reflects the closed prior-session condition, not readiness for today’s session.

## 10.4 Quote freshness

Stored quotes for the affected symbols were from December 30 POSTPOST state. They are not fresh for December 31 regular-session monitoring.

The patch correctly rejects:

- Closed-session quotes.
- Quotes from an earlier exchange session.
- Quotes older than the configured limit.
- Quotes with wrong symbol.
- Quotes with wrong currency.
- Provider timestamps that do not advance.

## 10.5 Shadow and Live delivery

Source behavior forces:

```text
DeliveryMode = Shadow
LiveDeliveryEnabled = false
```

Persisted delivery records showed:

```text
39 Shadow / Previewed
0 Live deliveries
```

Because the API was not running during the final check, the effective in-process options endpoint could not be verified. No delivery mode was changed.

---

## 11. Outstanding risks and limitations

## 11.1 Personal direction cannot be completed without explicit persistence

This is the primary remaining limitation.

To enable personal monitoring safely, the product needs an explicit per-level direction captured from the user or derived from an explicitly approved and persisted rule. Options include:

- Add an Up/Down selector to each personal level.
- Add a plan condition type such as “pullback,” “breakout,” or “target.”
- Persist one structured direction per Entry, Target, and Stop.

Any database model change would require a dedicated reviewed migration. It was deliberately excluded from this defect branch.

## 11.2 Existing legacy plans become unverified

ALAB, ASTS, CAT, CNR.TO, and CP.TO will not receive a personal-level crossing event until direction is explicitly available.

This is intentional. The safer failure is no personal alert plus an explicit unverified state, rather than a false reached alert.

## 11.3 Runtime evidence is incomplete

The code and deterministic tests passed, but:

- The API was not running.
- The latest completed monitor cycle contained no usable regular-session quotes.
- Today’s US and Canadian regular-session behavior has not been observed live.
- End-to-end runtime Shadow events were not generated.

No production records were modified to manufacture evidence.

## 11.4 Dependency warnings

Existing NuGet vulnerability warnings were emitted for:

- `Microsoft.AspNetCore.Identity.EntityFrameworkCore`.
- `Microsoft.Bcl.Cryptography`.
- `Microsoft.Extensions.Identity.Core`.

These are outside this branch’s implementation scope but remain outstanding dependency-security work.

## 11.5 Angular build warnings

The production build passed with existing stylesheet-budget warnings. None were introduced in the small grid-template change.

---

## 12. Readiness decisions

## 12.1 Local implementation readiness

### **NO-GO for complete personal-level monitoring**

The branch is **GO** as a safety remediation:

- False personal reached states are suppressed.
- Restart/initial-observation false events are prevented.
- Status wording is corrected.
- Resistance duplication is corrected.
- Tests and builds pass.

It is **NO-GO** as a complete solution because explicit per-level direction is absent and cannot be safely fabricated from current persisted data.

## 12.2 Source-control integration readiness

### **CONDITIONAL GO**

Conditions:

1. Independent code review of the suppression behavior.
2. Confirm that `DIRECTION UNVERIFIED` is acceptable for the five legacy UAT plans.
3. Fetch and reconcile the latest remote `develop`.
4. Resolve any source-control divergence.
5. Re-run the same targeted tests after reconciliation.

No push or merge has occurred.

## 12.3 Production monitoring readiness

### **NO-GO**

Required before production monitoring:

1. Start or deploy the approved API build.
2. Confirm exactly one active application listener/scheduler path.
3. Confirm one healthy five-minute cycle during current regular-session hours.
4. Confirm fresh US and Canadian quote observations.
5. Confirm runtime `Mode = Shadow`.
6. Confirm `LiveDeliveryEnabled = false`.
7. Confirm no Live PM-009 deliveries.
8. Confirm affected personal rows display unverified direction rather than reached.
9. Confirm technical monitoring still produces independent valid state without affecting FINAL ACTION.
10. Independently approve whether explicit direction capture is required before the patch is considered complete.

---

## 13. Independent review checklist

- [ ] Agree that legacy Target labels do not reliably encode direction.
- [ ] Agree that missing direction should suppress personal crossing events.
- [ ] Review the new personal-policy version and monitor-state compatibility.
- [ ] Review initial-observation suppression.
- [ ] Review provider-timestamp advancement and maximum-gap logic.
- [ ] Review Entry/Target/Stop display labels.
- [ ] Review the decision to ignore old personal reached states in projection.
- [ ] Review technical trigger selection and ALAB regression.
- [ ] Confirm FINAL ACTION remains unchanged.
- [ ] Confirm Risk Plans and manual plans remain unchanged.
- [ ] Confirm Phase 7 technical confirmation is unchanged.
- [ ] Confirm Shadow-only behavior.
- [ ] Reconcile remote `develop`.
- [ ] Decide whether explicit direction capture is a blocker for today’s Shadow run.
- [ ] Start the application and verify a fresh current-session cycle.

---

## 14. Final recommendation

Retain the branch for independent review as a **safety-first remediation**, but do not describe personal-level monitoring as fully remediated. The patch prevents the known false reached behaviors and corrects technical-level duplication, while explicitly surfacing the unresolved data requirement.

For today’s session:

```text
Keep Live email disabled.
Keep PM-009 in Shadow mode.
Do not deploy until the API runtime and current-session cycle are healthy.
Do not interpret existing legacy plan direction as verified.
```

The recommended next dedicated implementation is explicit per-level direction capture, including a reviewed data-model decision, persistence, compatibility handling for legacy plans, and user confirmation of ambiguous existing records.
