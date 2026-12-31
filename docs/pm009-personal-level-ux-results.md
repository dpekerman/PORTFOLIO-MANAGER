# PM-009 — Final Trading Decisions Usability Remediation

> **December 31 local remediation:** The historical direction assumptions and personal
> reached-state acceptance below are superseded. Saved plans do not record an explicit
> monitoring direction. Personal levels are therefore shown as direction unverified and
> produce no personal crossing events until direction capture is implemented and reviewed.
> Existing plans and historical events are not modified; technical monitoring remains
> independent. This local change is not a deployment or production-readiness approval.

**Date:** December 30, 2026
**Branch:** `feature/pm-009-personal-level-ux`
**Mode:** Dashboard usability remediation; no recommendation, scheduler, threshold, migration or Live-delivery change.

## Executive result

**ACCEPTED for independent review.**

Trading Decisions now keeps application technical levels, personal levels and saved Risk Plan values separate. The ten-column layout is preserved, with `Trigger` renamed `Technical Level` and `Target` renamed `My Level`.

## 1. Existing architecture reviewed

- Existing PM-009 board and `TradingDecisionsService` composition.
- `TradingDecisionLevelSelectionPolicy`.
- Phase 6 automatic technical evidence.
- Phase 7 persisted technical/personal monitor states.
- NgRx Trading Decisions store and responsive Material grid.
- Grid registry, export and column preferences.
- Manual-plan create/edit/archive workflows.
- Opportunity technical-level projector and listing comparability.

No additional dashboard, scheduler, recommendation engine or database table was added.

## 2. Verified root causes

### Technical and personal levels collided

`SelectTrigger` could select personal Entry/Target/Stop, so a user price could replace verified application technical evidence.

`SelectTarget` selected the Risk Plan target before a personal Entry and represented the old generic Target column with mixed semantics.

### UI terminology was overloaded

`Trigger`, `Target`, `Risk Plan · Risk Plan`, generic `Archive plan`, and unsigned distances did not explain what each value represented.

### Personal and technical conditions were independent in monitoring but not equally explained

Phase 7 correctly persisted technical confirmation separately from personal price events, but the board had no concise personal-condition detail label.

## 3. Implemented changes

### Technical Level

The selector now considers only verified comparable application technical levels:

- Retest
- Support
- Reclaim / breakout
- Technical invalidation
- Existing eligible captured technical evidence

When primary technical evidence differs from structural support, structural support appears as a compact secondary line in the same cell. It is not duplicated when it is already primary.

### Resistance

Technical resistance remains independent. A personal price never replaces it.

### My Level

Selection priority:

1. Personal Entry / execution price.
2. Saved personal Target when no Entry exists.
3. Saved Swing Risk Plan target.
4. Dash.

Legacy Target-only plans retain their saved Target values and monitoring semantics. No bulk reinterpretation or write occurred.

### Signed distances

Formula remains:

`(Level − Current Comparable Price) / Current Comparable Price × 100`

Presentation:

- Negative: red.
- Positive: green.
- Rounded zero: neutral `0.00%`.
- Stale, unavailable or non-comparable: dash with muted styling.

Prices remain bold and neutral. Distance colors do not imply trade quality.

### Status

- WAIT / MANUAL: neutral gray.
- APPROACHING / DATA ISSUE: amber.
- TESTING: blue.
- CONFIRMATION PENDING: light green.
- SUPPORT HELD / BREAKOUT HELD / PERSONAL LEVEL REACHED: dark green.
- CONDITION FAILED: red.

A personal reached event is explicitly described as a personal price condition, not technical confirmation and not an authoritative BUY.

### Next Condition

Technical states retain authoritative Action context:

- `EXIT remains active; breakout held`
- `EXIT remains active; watch technical level`

Personal states are explicit:

- `My buy price reached; review plan`
- `My sell price reached; review plan`

### My Plan

My Plan shows only the user's saved action wording. The execution price is shown once under My Level.

### Plan editor

Existing fields remain unchanged. Added:

- Entry helper: “Shown in My Level on Trading Decisions.”
- Target helper: retained as a separate saved/profit target condition.
- Read-only context for current price, structural support, technical resistance and technical trigger.

No fields became mandatory.

### Remove My Plan

The existing archive action is labeled:

`Remove My Plan`

Confirmation wording explicitly preserves:

- application recommendations;
- portfolio holdings;
- Swing Risk Plans.

The implementation still archives and can be restored from Archived Plans.

## 4. Final ten-column layout

Ticker → Action → Price → Technical Level → Resistance → My Level → Status → Next Condition → My Plan → Review.

Sorting uses the same stable internal `trigger` and `target` keys while labels and exports use the approved terminology.

## 5. Reference examples

### CNR.TO

- Technical Level: dynamic verified technical trigger plus structural support.
- My Level: personal Entry first.
- Target remains separately available in details.
- Expected My Level label: `My buy price`.

### CP.TO

- Resistance remains technical.
- My Level uses personal Entry when present; otherwise the saved Target is labeled `Saved personal target`.
- The SELL wording remains unchanged.

### AVGO.TO

- Technical Level: technical trigger/invalidation evidence.
- Structural support: CAD 14.34, distinct from personal stop.
- Resistance: CAD 15.23.
- My Level: Risk Plan target fallback CAD 16.25 when no personal execution Entry exists.
- Authoritative EXIT remains unchanged.

### WCN.TO

- Technical trigger: 251.8908.
- Structural support: 242.8900.
- Resistance: 261.2400.
- Phase 7 event: `BREAKOUT_HELD`.
- Later valid observation: 251.17 at 2026-12-30 18:35 UTC.
- Confirmation ATR: 4.9739; existing invalidation buffer: `0.10 × ATR = 0.49739`.
- Failure boundary: `251.8908 − 0.49739 = 251.39341`.
- 251.17 is below 251.39341, so `SETUP_FAILED` is a **VERIFIED EXPECTED** Phase 7 result, not a price-below-trigger assumption.
- Re-arm boundary for the Up direction is `trigger − 0.25 × ATR = 250.6473`; the failure observation had not yet re-armed.
- FINAL ACTION remained `STARTER ENTRY`.

### WCN resistance distance

- Completed-session Opportunity evidence price: 253.369995.
- Resistance: 261.239990.
- Completed-session distance: approximately +3.11%.
- Grid current-quote distance using 251.04 would be approximately +4.06%.

Both values were mathematically correct for different reference prices. Details now identify the completed-session basis, while the grid remains current quote-based.

## 6. Legacy personal plans

Read-only audit found the following Target-only plans:

| Symbol | Intent | Entry | Target | Stop |
|---|---|---:|---:|---:|
| CNR.TO | BUY | — | 170.00 | — |
| CP.TO | SELL | — | 137.00 | — |
| CAT | ADD | — | 542.00 | — |
| ALAB | BUY | — | 190.00 | — |
| ASTS | BUY | — | 23.00 | — |

No values, intents, directions or episodes were changed. The UI labels these as saved personal targets rather than assuming they are execution Entry values.

## 7. Monitoring verification

**PASS**

- Personal price monitoring does not require three technical observations.
- Technical confirmation retains its existing Phase 7 policy.
- Personal `ZoneTouched` state is represented as `PERSONAL LEVEL REACHED`.
- Personal and technical conditions can coexist; technical state retains grid priority while personal condition remains visible in details.
- Archiving a plan removes it from active target construction while preserving technical monitoring that remains otherwise eligible.
- Authoritative Action, Swing Risk Plans, portfolio positions and transactions remain unchanged.

## 8. Mobile, accessibility and exports

**PASS**

- Responsive card behavior, sticky desktop headers and All Fields control are preserved.
- Secondary support is readable beneath the primary technical level.
- Percentage and status colors are independently scoped.
- `Remove My Plan` is used for tooltip, accessible label and confirmation title.
- CSV/XLSX labels now use `Technical Level`, `My Level`, `My Level Type`, `Structural Support` and `Saved Personal Target`.
- Numeric sorting keeps the stable existing `trigger` and `target` keys.

## 9. Safety

- No migration.
- No scheduler or threshold change.
- No provider or recommendation-engine change.
- No FINAL ACTION, portfolio, transaction, broker or Risk Plan mutation.
- No automatic legacy-plan correction.
- No Phase 5A work.
- PM-009 Live deliveries remain 0.
- Exactly one application-owned port-5000 listener is maintained.

## 10. Automated and runtime validation

- Backend focused Phase 4/6/7/UX tests: **224 passed**.
- Final acceptance subset for personal trigger/provenance/coexistence: **96 passed**.
- Angular focused tests: **89 passed**.
- Broad four-device Trading Decisions/responsive E2E: **191 passed** and **74 intentional project-specific skips** before the final fixture-stability correction.
- Focused final UX E2E: **16 passed** across desktop, tablet, S21 and S23.
- Final personal-condition/contrast subset: **8 passed** across desktop, tablet, S21 and S23.
- Backend Release build: **PASS**.
- Angular production build: **PASS**.
- `git diff --check`: **PASS**.
- Runtime: **200 OK**, one Release listener on port 5000, PM-009 Live deliveries **0**, personal plans updated by the verification run **0**.

## Final acceptance check

### 1. PERSONAL LEVEL REACHED semantics

**PASS / VERIFIED**

`ZoneTouched` is the PM-009 manual-target transition produced only after `IsTouched` succeeds for the resolved personal direction:

- BUY/ADD Personal Entry: downward.
- SELL/TRIM Personal Entry: upward.
- BUY/ADD/SELL/TRIM Personal Target: upward.
- Personal invalidation: downward.

Manual levels have no ATR, so the application approach band is zero. A personal `ZoneTouched` cannot represent entry into an ATR approach window.
The displayed wording uses `LevelKind`: Personal Target becomes “Saved personal target reached,”
Personal Invalidation becomes “Personal stop condition reached,” and only Personal Entry uses intent-specific buy/add/sell/trim wording.

Persisted examples support this:

- CNR.TO BUY legacy Personal Target 170: event at 178.91, above target.
- CAT ADD legacy Personal Target 542: event at 573.6589, above target.
- AVGO TRIM Personal Entry 395: event at 397.93, above trigger.

### 2. Manual balanced evidence and provenance

**PASS after narrow correction**

Manual-only and combined manual/system rows now receive balanced Opportunity evidence using the personal intent:

- BUY/ADD: constructive and cautionary technical context.
- SELL/TRIM/PROTECT: exit-oriented FOR/AGAINST context, including positive momentum as counter-evidence.

`Manual plan is not an authoritative app recommendation` was removed from Reasons AGAINST. The advisory statement is now retained only in:

- row/source evidence provenance;
- details source/provenance text.

### 3. Coexisting personal and technical conditions

**PASS / VERIFIED**

- Technical state continues to have grid priority when active.
- The personal state remains present in the same response as `PersonalCondition`.
- A personal reached event remains persisted in `TradingDecisionMonitorEvents`.
- Future Phase 5 processing can therefore consume both the technical event and personal event without UI priority loss.
- When no active technical condition has priority, `PERSONAL LEVEL REACHED` is the grid status and Next Condition.

### 4. Theme, ancestry and merge readiness

**PASS**

- Distance colors were tested for WCAG 4.5:1 contrast in light and dark theme on desktop, tablet, S21 and S23.
- Status and distance colors remain independent.
- Branch ancestry contains accepted `develop` merge `e445625`, which includes Phase 4, Phase 6, Phase 7 and REM-01–REM-06.
- Correct PR base: `develop`.
- No migration, threshold, scheduler, recommendation-engine or Live-delivery changes.

## Merge decision

**GO**

The focused acceptance concerns are verified and the manual-evidence defect is corrected. The branch is ready for commit/PR review and merge into `develop`.

## 11. Remaining limitations

- My Level is a semantic selection, not a rewrite of saved data.
- Legacy Target-only plans still require the user to choose Entry or leave Target unchanged; the application does not guess.
- Evidence detail remains limited to validated existing inputs.
- Real-world WCN/price behavior remains subject to provider freshness and normal monitoring cycles.

## Decision

**ACCEPTED — GO for merge into `develop`.**

This completes the approved Trading Decisions usability work without changing trading authority. Once merged, Phase 5A can proceed.

No commit, push or merge was performed.
