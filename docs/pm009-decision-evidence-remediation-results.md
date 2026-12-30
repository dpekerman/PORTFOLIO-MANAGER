# PM-009 — Decision Evidence and Explanation Remediation

**Date:** December 30, 2026
**Branch:** `feature/pm-009-decision-evidence-remediation`
**Mode:** Post-Phase 7 remediation; no recommendation-engine, threshold, scheduler, migration or Live-delivery change.

## Executive result

**ACCEPTED for independent review.**

The Trading Decisions dashboard now separates authoritative provenance, context-sensitive execution gaps, balanced supporting/counter-evidence, technical monitoring state and listing-specific freshness. The main ten-column layout and all App Actions remain unchanged.

The AVGO.TO investigation confirmed that the December 24 recommendation date was the original publication and December 29 was its latest authoritative validation. December 29 technical evidence was current for AVGO.TO even while four unrelated listing-specific rows in the mixed-market Opportunity snapshot were stale.

## Verified reference case — AVGO.TO

| Field | Verified evidence |
|---|---|
| Authoritative App Action | EXIT / TAKE PROFIT |
| Original publication | 2026-12-24 21:37:58 UTC |
| Latest authoritative validation | 2026-12-29 21:47:51 UTC |
| Signal price | CAD 15.065 |
| Latest technical session | 2026-12-29 |
| Latest Opportunity row status | CurrentValid / Fresh |
| Current price | CAD 15.06 |
| Structural support | CAD 14.34 |
| Technical resistance | CAD 15.23 |
| Personal stop | CAD 14.35 |
| Risk Plan target | CAD 16.25 |
| ATR | CAD 0.6191 |
| RSI / RSI signal | 66.85 / 64.38 |
| MACD histogram | 0.2318 |
| Volume ratio | 0.48x |
| Relative strength 20D / 60D | +18.4 / +14.7 pp |
| Snapshot row freshness | Current |

The current Opportunity snapshot contained 231 rows: 227 were on December 29 evidence and four listing-specific rows were stale. AVGO.TO itself was not stale.

## REM-01 — Decision provenance and freshness

**Classification: UX ISSUE**

### Original finding

Trading Decisions showed the December 24 exit provenance while Trading Opportunities showed a December 29/30 evaluation, making the dates look inconsistent.

### Root cause

Both dates were valid but represented different facts:

- `ActionEvidenceSession` / Signal Date: original authoritative publication.
- `LastValidatedAtUtc`: latest successful authoritative validation.
- `TechnicalEvidenceSession`: latest completed Opportunity/technical session.
- Quote timestamp: provider price time, not recommendation validation.

Trading Decisions had all required fields but did not label and display them separately.

### Correction

The expandable details now show:

- Original recommendation session.
- Latest authoritative validation.
- Technical evidence session and evaluation time.
- Quote provider timestamp.

No FINAL ACTION was recalculated or republished.

## REM-02 — Context-aware execution gaps

**Classification: VERIFIED DEFECT**

### Original finding

AVGO.TO EXIT displayed:

- `NoValidStop`
- `DynamicStopMissing`
- `ATR % (no valid setup)`

even though the issue concerned an existing holding with a personal stop and Swing Risk Plan values.

### Root cause

All Opportunity setup diagnostics were copied into every Trading Decisions row without considering action category or role. Scanner/new-entry setup gaps were therefore presented as exit execution gaps.

### Correction

Entry-only diagnostics are suppressed for:

- EXIT / TRIM / risk-review rows.
- Strategic rows that do not use a Swing staged-entry stop.

They remain visible for relevant BUY / ADD / Swing entry cases.

Internal codes are replaced with concise descriptions, including:

- “No verified new-entry stop is available from the scanner.”
- “The scanner-generated dynamic stop is unavailable; review structural, personal or Risk Plan protection before entry.”
- “ATR-based entry risk is unavailable because no valid new-entry setup was produced.”

Genuine unresolved stop evidence and risk-target conflicts remain visible.

## REM-03 — Balanced decision evidence

**Classification: UX ISSUE**

### Original finding

Reasons AGAINST was empty, while positive momentum context could be mistaken for evidence supporting an EXIT.

### Root cause

Existing evidence classification used keyword direction without considering the authoritative action. For example, positive MA structure, RSI, MACD and relative strength were treated as supporting evidence even for an EXIT.

### Correction

The backend now produces action-aware evidence sections from existing validated data:

- Authoritative EXIT reasons remain in Reasons FOR.
- Positive momentum/MA strength, RSI support, MACD and relative strength are counter-evidence to EXIT.
- The same evidence is supporting for a BUY/ADD.
- Negative or weak momentum is counter-evidence for a BUY/ADD.
- Nearby resistance, reward/risk, volume and structural support are qualified in context.
- Poor new-entry reward/risk is explicitly not treated as proof that an existing holding must be sold.
- Low volume is not labeled bearish by itself.
- RSI divergence remains advisory-only evidence.
- Supplementary Opportunity evidence is explicitly dated and separated from original decision provenance.

Example AVGO EXIT counter-evidence includes:

- Price remains above EMA20, SMA50 and SMA200.
- RSI and RSI signal remain constructive.
- MACD histogram is positive.
- Relative strength is positive over 20D and 60D.
- Structural support has not broken.
- Volume below average limits conviction but is not bearish by itself.
- New-entry reward/risk weakness does not independently justify an EXIT.

## REM-04 — Phase 7 monitoring context

**Classification: UX ISSUE**

### Original finding

`WAIT / EXIT remains active` could mask a genuine Phase 7 technical state such as `APPROACHING`.

### Correction

Next Condition now retains the authoritative EXIT and adds the monitoring condition:

| Phase 7 state | EXIT Next Condition |
|---|---|
| APPROACHING | EXIT remains active; watch technical level |
| TESTING | EXIT remains active; technical level is testing |
| CONFIRMATION PENDING | EXIT remains active; await hold confirmation |
| SUPPORT HELD | EXIT remains active; support held |
| BREAKOUT HELD | EXIT remains active; breakout held |
| CONDITION FAILED | EXIT remains active; technical condition failed |

No Phase 7 state changes or confirms FINAL ACTION.

## REM-05 — Price-level distinction

**Classification: EXPECTED + UX ISSUE**

The backend already kept these levels as separate business objects:

- Structural support.
- Technical resistance.
- Personal Entry / Target / Stop.
- Swing Risk Plan Target.
- Scanner-generated levels.

For AVGO.TO:

- CAD 14.34 structural support remains distinct from CAD 14.35 personal stop.
- CAD 15.23 resistance remains distinct from CAD 16.25 Risk Plan target.

The UI terminology was improved to avoid duplicated labels:

- `Saved Risk Plan target`
- `Saved risk`

No values, currencies or listing comparability were changed.

## REM-06 — Trading Opportunities stale status

**Classification: VERIFIED UX DEFECT**

### Original finding

The snapshot-wide `IsStale` flag was set when any row was stale, causing a current AVGO.TO view to appear globally stale.

### Root cause

Snapshot session freshness and listing-specific row freshness were collapsed into one flag:

- The snapshot session was current for December 29.
- Four of 231 rows were stale for their own listing-specific evidence.
- AVGO.TO was current.

### Correction

- Snapshot `IsStale` now represents only the snapshot-wide completed-session baseline.
- A new `StaleRowCount` reports the affected listing-specific rows.
- The UI now distinguishes:
  - `Snapshot stale`
  - `N rows stale`

The page no longer tells the user that the entire snapshot is stale when only selected listings are stale. No refresh threshold or scheduler behavior changed.

## Rendered examples

### AVGO.TO EXIT

**Action:** EXIT / TAKE PROFIT

**Reasons FOR**

- Authoritative technical exit / sell evidence.
- Current resistance-testing context.
- Existing Final Action evidence remains authoritative.

**Reasons AGAINST / Counter-evidence**

- Price remains above the major moving averages.
- RSI and RSI signal remain constructive.
- MACD and relative strength remain positive.
- Structural support has not broken.
- Volume is below average, which limits conviction but is not bearish by itself.
- Poor new-entry reward/risk does not independently require an EXIT.

**Execution gaps**

- Only genuine unresolved stop evidence remains.
- New-entry dynamic-stop and ATR setup gaps are not shown as EXIT blockers.

### System-generated BUY

**Reasons FOR**

- Action-specific authoritative evidence.
- Constructive moving averages, momentum and support where present.

**Reasons AGAINST**

- Nearby resistance, weak momentum or reward/risk where present.

**Execution gaps**

- Relevant new-entry stop/target limitations remain visible for Swing entries.

### Manual-only plan

**Action:** No app recommendation.

Manual Entry, Target and Stop remain personal. Discovered structural levels remain technical evidence. Missing optional personal values are not presented as mandatory application errors.

## Validation

### Automated

- Backend focused remediation/regression: **199 passed**.
- Angular focused tests: **87 passed**.
- Trading Decisions / Trading Opportunities desktop-mobile E2E: **10 passed**.
- Angular production build: **PASS**.
- `git diff --check`: **PASS**.

### Persisted evidence

- AVGO original publication: December 24.
- AVGO latest validation: December 29.
- AVGO row technical session: December 29.
- AVGO row stale: **false**.
- Current snapshot stale-row count: **4 / 231**, not snapshot-wide stale.

### Safety

- No migration.
- No scheduler or threshold change.
- No FINAL ACTION publication or mutation.
- No portfolio, transaction, broker, personal-plan or stop mutation.
- No Phase 5A notification policy or Live delivery implementation.
- Controlled Release build and restart: health **200** with exactly **one** port-5000 application listener.
- PM-009 Live deliveries: **0**.
- A `BDT.TO` manual plan was created/updated concurrently at 2026-12-30 15:39–15:40 UTC from the UI.
  The remediation/tests do not call plan-mutation endpoints; no plan mutation was produced by this implementation.

## Final pre-merge regression verification

### REM-06 consumers

**PASS**

- `OpportunityService` now separates snapshot-wide `IsStale` from listing-specific `Freshness.IsStale` and `StaleRowCount`.
- `OpportunitiesStore` still auto-refreshes when `IsStale` is true for the whole snapshot.
- A current snapshot with one stale listing does not trigger a whole-universe refresh.
- The Opportunity grid still filters individual rows using row freshness.
- `TradingTechnicalEvidenceProjector`, PM-009 level admission and manual evidence reuse exclude stale Opportunity rows.
- Stale supplementary indicators are not emitted as current FOR/AGAINST evidence.
- `PortfolioChangedSinceEvaluation` remains a separate field, chip and refresh reason.
- Existing mixed-market scheduler tests continue to pass for NYSE and TSX listing-specific sessions.

### Phase 7 regression

**PASS**

- DATA ISSUE remains available independently of authoritative EXIT.
- The EXIT Next Condition explicitly retains FINAL ACTION while showing Phase 7 context.
- SUPPORT HELD / BREAKOUT HELD remain technical monitoring states, not authoritative actions.
- Stale current quotes produce DATA ISSUE while historical confirmation evidence remains visible as history.
- Personal Entry/Target/Stop monitor identity and Swing risk alert/outbox regressions remain green.

### Source control

**PASS**

- Branch: `feature/pm-009-decision-evidence-remediation`.
- Branch ancestry contains accepted `develop` merge `e5955e4`, including Phase 4, Phase 6 and Phase 7.
- The proposed PR target is `develop`.
- The work is limited to Opportunity stale presentation, Trading Decisions evidence explanation, directly related tests and this report.
- No migration, scheduler, threshold, provider or unrelated application changes are present.

## Merge decision

**GO**

The focused functionality, Phase 4/6/7 regressions, mixed-market freshness tests, desktop/mobile evidence flows, builds and runtime safety checks pass. The branch is ready for commit/PR review and merge into `develop`.
- Existing Shadow monitoring remains unchanged.

## Remaining limitations

- Balanced evidence explains existing validated inputs; it does not add scoring, weighting or a second recommendation engine.
- Supplementary technical context may qualify the authoritative action but never replaces it.
- Real-world evidence quality depends on the same Opportunity, Scanner and provider freshness safeguards.
- Operational quote/provider issues remain separate from decision evidence.

## Decision

**ACCEPTED — GO for merge into `develop`.**

The verified issues are corrected without changing the dashboard layout, recommendation policy or trading authority. The implementation is ready for the Phase 5A prompt once merged.

No commit, push, merge or Live activation was performed.
