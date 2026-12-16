# PM-024 â€” FINAL ACTION Decision Engine Audit (2026-12-15)

**Status: DONE / CLOSED â€” implementation accepted 2026-12-15.** All changes are staged on `feature/pm-024-final-action-audit` and remain uncommitted (no commit, push, merge, deploy or migration). The repository has no central backlog file, so this report is the closure record. `Opportunities:SwingStructuralStop:Enabled` stays `false`. No further decision-engine changes are authorized under PM-024; the deferred items in section 5 stay deferred.

Branch `feature/pm-024-final-action-audit` (from the PM-029 tip `6c15fc3`, which carries the unmerged PM-029 commits this audit had to read). Sections 1-5 are the original audit (2026-12-15); section 6 and 7 record the approved follow-up and the final correction. Where they differ, **sections 6 and 7 and the Status column below are final**.

## 1. Decision-authority matrix

| Decision layer | Current authority | Inputs | Output | Consumer | Risk |
|---|---|---|---|---|---|
| EOD FINAL ACTION (Watchlist / Portfolio) | `FinalActionEngine.TranslateForWatchlist` / `TranslateForPortfolio` â†’ `PortfolioEvidenceGate` (`ConditionEntry`, `Apply`) â†’ `FinalActionService.ComputeCoreAsync`; catalog category in `FinalActionCatalog` | Completed-session scan (`RsiScanResult`), role, value-screener, portfolio basis (position limit per role, sector target Â±2 pp, single-currency valuation, lots, planned stops) | `FinalActionResultDto` (label, category, `IsActionable`, `ReasonCodes`, `OriginalAction`, evidence health) | Watchlist/Portfolio pages, Action Center (`OpenDecisionsService`, `PortfolioActionsService`), Signal Tracker, emails | Medium: never reads stop, R/R or Setup Quality (by design) |
| Candidate Action | `FinalActionService.EvaluateCandidate` (same engine and entry gate, role chosen by caller) + Portfolio Fit in `OpportunityService.BuildCandidate` | Same scan/basis; sector of the symbol | `OpportunityCandidateDto` (`IsActionable` = Entry âˆ§ fit available) | Trading Opportunities only; never a Signal Tracker source | **P1 found and fixed (F1)** |
| Setup Quality / market setup | `TradeSetupResolver`, `SetupQualityCalculator` (advisory; policy `pm029-setup-proposal-v1` / `pm029-strategic-structure-v1`) | Staged-RSI stop, ATR, targets, confirmed structure | Kind, Poor/Caution/Good/Unavailable, R values | Opportunities card/grid | Low: never alters scores, FINAL ACTION or stops |
| Intraday Status | Frontend `evaluateIntraday` (`opportunities-logic.ts`), downgrade-only | EOD Candidate Action category, EOD levels, refreshed quote, live technical evidence | Entry Intact / Degraded / Blocked / Unverified / N/A ("Not an entry") | Opportunities grid, details, CSV | Low-Medium: see F4/F5 |
| Risk (Opportunities) | `TradeSetupResolver.AssessRisk` | Original setup + ATR % | Low/Medium/High/Unavailable | Display and filter only; no decision reads it | Low (PM-029 note F3) |
| Portfolio/credit gates | `PortfolioEvidenceGate`: allocation reliability, role-policy ambiguity, position limit (size â‰¥ limit), sector > target + 2 pp, strategic reversal safeguard, stop breach | `SinglePositionLimits`, `AllocationSectorTargets`, valuation check | Replaces Entry with "Hold / No Add", "Add / Needs Review", etc. | All FINAL ACTION consumers | Medium: F1 (fixed) |
| Signal Tracker | `SignalsAuditService.CaptureCoreAsync` (EOD pass only may confirm/invalidate) | FINAL ACTION snapshot, `DecisionEligibility.IsActionable` | Recommendation / Technical Event records, episode lifecycle | Signal Tracker, effectiveness analytics | Low |
| Priority candidates | `PriorityCandidateEligibility` (BUY WATCH and REVERSAL WATCH count as eligible for new-capital *watch*; score â‰¥ 50) | Watchlist decision + score | Eligibility/level | Action Center widget, Analytics | P3: "eligible" â‰  "actionable" |

No margin, credit, buying-power or leverage concept exists anywhere in the backend (grep of all services). Cash is only used as part of the allocation denominator. No credit control was invented.

## 2. Findings

| # | Sev | Finding | Status |
|---|---|---|---|
| F1 | **P1** | The sector-over-target ADD gate never applied to symbols that are not held. `RsiScannerService` never sets `RsiScanResult.Sector` for live scans (only demo data; the stored RSI scan snapshot has a blank sector on 49 of 49 rows). `BuildNewPositionEvidence` (Watchlist) and `BuildCandidateEvidence` (Candidate) used `scan.Sector`, so `SectorExposure` returned "not over" and the gate was dead. Portfolio Fit used the classified sector and correctly said `NoAdd`. Evidence: 2026-12-09 snapshot, SU.TO Strategic candidate = `STARTER ENTRY`, class `ma-confirmed-buy`, `isActionable: true` while Fit = NoAdd, SectorOverTarget (19.6 % vs 15 % target). Existing test masked it by setting `scan.Sector = "Tech"`. | **Fixed** (Candidate + Watchlist; sections 6.1 and 7). Universe row path not changed (F6). |
| F2 | P2 | An Entry-category candidate could be shown without its Setup Quality or the session it was evaluated for (EOD vs intraday provenance unclear). | **Fixed** (details panel text only). |
| F3 | P2 | PM-029 ON: the setup card can show a structural stop while `Risk` (built from the original setup) says no setup. Presentation inconsistency only: no decision path reads `Risk`. With PM-029 OFF both use the same setup. | Documented for PM-029 activation. |
| F4 | P2 | Intraday freshness (30 min, `QUOTE_MAX_AGE_MS`) is measured from the app's fetch time (`quote.timestamp`), not the provider price time; a delayed or halted price fetched a minute ago passes. The constant is a P1-29 implementation value, not configuration and not recorded as an approved policy. | **Fixed** (section 6.2): intraday now tests the provider price time. The 30-minute baseline remains and is documented as an implementation value, not an approved investment threshold. |
| F5 | P2 | Intraday does not test the trading session (pre/after-hours, holiday). It is downgrade-only and keyed to the EOD session date, so it cannot produce or promote an entry; "Entry Intact" can be shown on out-of-session data equal to the EOD price. | **Fixed** (section 6.2): Unverified outside the REGULAR session, without a provider price time, or beyond 30 minutes; still downgrade-only. |
| F6 | P2 | `EvaluateUniverseAsync` (TSX 60-only Strategic rows) has no quote or watchlist, so its sector gate is still blank. Its rows are shown in the details panel only; the Candidate Action (fixed) is the buy-readiness signal. | Deferred (Universe rows are not an authoritative consumer; sector evidence is not required for them). |
| F7 | P2 | Candidate Action is independent of any holding's action by design (#25): a candidate Entry can coexist with the holding's Risk Review / stop breach. | Audited, presentation only (section 6.3): the details panel states that a protective Holding Action stands beside an entry candidate. No engine change; policy question stays deferred. |
| F8 | P3 | Email dedupe (`SignalNotificationTracker`) is in-memory: it resets on restart and a signal that leaves and re-enters Confirmed re-emails (no hysteresis). Signal Tracker itself is not affected (EOD pass only). | Deferred; documented. No hysteresis or persisted dedupe was added. |
| F9 | P3 | Missing sector evidence passes the sector gate silently (no "SectorKnown" requirement). Fit marks this `Review` (SectorUnknown). | **Fixed** (sections 6.1 and 7): a new position with an unknown or unrecognized sector becomes "Add / Needs Review"; a known sector with no configured target is unrestricted and flagged informationally. |
Findings that are **not** defects: Setup Quality / structural stops never alter FINAL ACTION (stated policy); Poor or NotActionable setups are advisory, so a Poor setup cannot become BUY and cannot block an entry; EOD Candidate Action is fixed until the next Opportunities refresh (daily EOD ~23:08 UTC); BUY WATCH / WAIT FOR RECLAIM / WAIT FOR PULLBACK are Advisory in the catalog and Intraday returns "Not an entry" â€” there is **no** promotion mechanism, and none was added.

## 3. PM-029 analysis (questions in section 4 of the brief)
1. Setup card vs Risk: the card uses `displaySetup` (structural stop when the policy is on) while `AssessRisk` and scoring deliberately keep the original `setup`.
2. Presentation inconsistency, not a decision-authority defect: `row.Risk` has no decision consumer; Candidate Action and FINAL ACTION never read a stop (verified by the ON/OFF integration test).
3. A non-entry/advisory opportunity cannot appear actionable: `Candidate.IsActionable` requires catalog category `Entry`; Intraday returns N/A first for non-Entry; PM-029 does not touch either (test: `SwingStructuralStopPolicy_OnlyEnrichesTheSetupâ€¦`, and the new intraday test).
4. Could a Candidate/FINAL ACTION contradict an ineligible entry? Before F1: yes for sector limits on unowned symbols (fixed). Position limit, allocation reliability, role ambiguity and reversal rules already applied.
5. Poor/NotActionable: advisory by policy; not rejected by risk controls, and not meant to be.
6. If PM-029 is activated later: decide whether Risk follows the structural stop; whether Setup Quality should gate Entry candidates (a trading-policy decision); the 30-min staleness policy (F4); the PM-029 shadow findings (608 Poor of 823) mean most structural setups would be Poor.

## 4. Changes made (all staged, none committed)
- `FinalActionService`: `EvaluateCandidate(..., sector)`, `BuildCandidateEvidence`, `BuildNewPositionEvidence` and Watchlist capture of the raw provider quote sector, which `AllocationSectorEvidence` (section 7) matches to the configured sector targets. Sector weights, the gate and Fit share that one vocabulary.
- `OpportunityService.BuildCandidate`: passes the same sector to the gate and to Fit; a candidate is not actionable when Fit is `NoAdd`/`Unavailable` (defensive; redundant once the gate agrees).
- Details panel: Setup Quality beside Entry candidates and EOD-session/"not an order"/"Setup Quality is advisory" provenance text.
- Tests: 3 backend (`Pm025CandidateActionTests`), 2 frontend unit (`opportunity-details-panel.component.spec.ts`, `opportunities-intraday.spec.ts`) in the first pass; the complete list is in sections 6.5, 7.2 and 7.4.

## 5. Deferred policy decisions (still deferred after closure; nothing below is implemented)
Original items 2 (intraday staleness / session check) and 6 (missing sector evidence) were resolved by sections 6.2 and 6.1/7 and are no longer open. Still deferred:
1. Should Setup Quality (Poor/Unavailable) gate an Entry candidate or only annotate it? (Currently annotation only; a Swing entry-readiness policy needs more sessions of evidence.)
3. Advisory promotion (BUY WATCH â†’ entry) intraday: not implemented; a policy would need setup, risk, portfolio gates and freshness.
4. Candidate Entry vs a holding's risk/exit action (F7): presentation note only.
5. Email hysteresis / persisted dedupe (F8), e.g. a 2-scan confirmation or a cooldown â€” thresholds must be approved.
7. Universe row sector (F6).
8. PM-029: Risk alignment and activation.

## 6. Approved follow-up work (2026-12-15, after the F1 review)

### 6.1 Sector classification reliability â€” implemented
- Evidence: the portfolio's sector targets use Yahoo names (Energy, Technology, Financial Services, Healthcare, Consumer Cyclical, Consumer Defensive, Materials, Communication Services, Utilities, Industrials). The provider also returns `Basic Materials` (22 of 221 stored Opportunity rows) and `Real Estate` (no target); 12 rows are unclassified. So a provider sector can silently fail to match a target.
- New `AllocationSectorEvidence.ForNewPosition` (new position only): exact target match first, then a small synonym table (Technology / Information Technology / Tech, Healthcare / Health Care, Financial Services / Financials, Consumer Cyclical / Consumer Discretionary, Consumer Defensive / Consumer Staples, Communication Services / Telecommunication Services, Materials / Basic Materials). Result is a sector name plus an evidence gap: `SectorUnknown` (blank, `N/A`, `Unknown`) or `SectorTargetUnrecognized`.
- `PortfolioEvidenceGate.ConditionAddByPolicy`: a gap turns the Entry into the existing "Add / Needs Review" (reason `ADD_NEEDS_REVIEW_SECTOR_EVIDENCE`), non-actionable. Thresholds, the 2 pp tolerance and position limits are unchanged.
- Preserved exceptions: ETFs and funds (`ETFs & Funds`, `ETF`, `Fund`) have no single-sector target and are exempt; no sector targets configured at all means no sector policy to check; held symbols keep their lots' own sector label; TSX 60 Universe rows are not touched (requireSectorEvidence = false, deferred).
- Fit and the gate use the same resolved sector (`OpportunityService.BuildCandidate`). *Superseded by section 7:* alias translation now also applies to sector weights, so a holding labelled `Basic Materials` counts toward the `Materials` weight, and a known sector with no target (for example Real Estate) is no longer sent to review.

### 6.2 Intraday freshness and session â€” implemented (downgrade-only)
- Audit: stored quotes carry the provider price time (`sourcePriceTimestamp`) on 167/167 Watchlist and 152/152 Portfolio quotes and a provider `marketState` (REGULAR/PRE/POST/POSTPOST/CLOSED, which follows the exchange calendar and holidays). Intraday used the app fetch time for the 30-minute test.
- `evaluateIntraday` now returns Unverified when: the fetch is older than 30 minutes (unchanged); the provider price time is missing; the market state is not `REGULAR` (pre-market, after-hours, closed, weekend, holiday, or unknown); or the provider price is older than 30 minutes. The EOD-session date check remains.
- The 30-minute value stays as a compatibility baseline; its origin (the #29 implementation, p1-29 doc) is now recorded in the code. It is not an approved investment threshold. No promotion path was added: advisory candidates stay "Not an entry".
- Consequence: outside the regular session every Entry-category Swing/Strategic row reads Unverified instead of "Entry Intact"/"Degraded". Approved by the owner on 2026-12-15.
- Backend calendar (`TradingCalendar`, 39 existing tests for holidays, early closes and session boundaries) remains the authority for EOD evidence; the frontend has no calendar of its own and relies on the provider state.

### 6.3 Protective action vs candidate â€” audited, presentation only
- Candidate Action is deliberately independent of any holding's action (#25) and is never a Signal Tracker source. The Opportunities grid shows Candidate Action and Holding Action in separate columns/blocks; before this change nothing said that a protective Holding Action (any `TrimExit` catalog action or Review Stop Breach) outranks a hypothetical entry on the same ticker.
- The details panel now states it when the holding's action is protective and a candidate is an Entry; nothing is overridden, and passive "Trim / Exit Watch" does not trigger the note. Protective SELL/TRIM logic and the Watchlist's `BlocksAdd` rule are unchanged.
- Stored snapshots 58-62 had no owned ticker with both an Entry candidate and a protective Holding Action, so there is no live case yet.

### 6.4 Setup Quality â€” wording only
- The panel now separates: a technical stop (evidence), a valid setup (ATR, risk and reward/risk checks pass), Swing entry readiness (the Candidate Action) and an authorized recommendation (FINAL ACTION). Setup Quality remains advisory; Poor/Unavailable is not a hard blocker.
- Swing entry-readiness policy: the data does not yet demonstrate a need (no Swing Entry candidate in the 5 stored sessions; the only 2 Entry candidates, Strategic PLTR and SU.TO on 9 Dec, were Poor setups, one of them over its sector target - now blocked). Recommend collecting more sessions before proposing a role-specific policy.

### 6.5 Tests added or changed
- Backend (`Pm025CandidateActionTests`): SU.TO over-target Energy (Watchlist and Candidate, both roles, Fit NoAdd); Watchlist/Candidate agreement for every sector evidence state; unknown/unrecognized/placeholder sector â†’ Needs Review; alias matching; Basic Materials/Health Care/Financials, fund exemption, no-policy and blank-sector cases; within-target entry unchanged.
- Frontend: provider-price age boundary (30:00 vs 30:01), stale provider price with a fresh fetch, missing provider price time, PRE/POST/POSTPOST/CLOSED/unknown market state, advisory candidates stay N/A; protective-holding note shown/hidden; entry candidate shows Setup Quality and provenance.
- Existing suites unchanged and green: EOD FINAL ACTION (golden, ownership, strategic-add), PM-029 OFF (`SwingStructuralStopPolicy_OnlyEnrichesTheSetupâ€¦`), Signal Tracker lifecycle.
- Results: backend 1716 passed / 0 failed / 6 skipped (baseline 1704); frontend 88 files, 815 passed; Playwright (trading-opportunities + signal-tracker, run alone with no concurrent backend build) 144 passed, 0 failed, 44 skipped. The three signal-tracker cases that failed earlier under load (table/cards render, old Audit redirect, Invalidated in red) all passed.

### 6.6 Questions raised at the time
All three were answered by the owner on 2026-12-15: Unverified outside REGULAR / without a provider price time is approved; the synonym table is approved with configured target names as the canonical vocabulary (section 7); the deferred items stay deferred.

## 7. Final correction: one sector vocabulary for every comparison (approved 2026-12-15)

Review decisions applied: Intraday Unverified outside REGULAR / without a provider price time / beyond the existing 30-minute baseline (done in 6.2); the synonym table is approved; configured target names are the canonical vocabulary.

### 7.1 What changed
- `AllocationSectorEvidence` is now the only sector-name service: `Canonical(label, targets)` returns the configured target name a label stands for (exact match, then synonym group), otherwise the trimmed label. `SameSector` compares two labels through it. Synonym groups now also list the known single names (Energy, Industrials, Utilities, Real Estate) so a "recognized" sector is distinguishable.
- Reused in every authoritative comparison of a sector with its target:
  - `FinalActionService.SectorExposure` (target lookup and every holding's weight) - used by the ADD gate, Portfolio Fit, Watchlist FINAL ACTION and Candidate Action;
  - `PortfolioActionsService` and `PortfolioActionScoreService` (sector actuals, portfolio need, allocation status);
  - `DashboardService` sector allocation vs targets (rows are merged under the configured target name; unmatched labels keep their own row);
  - `TransactionContextCaptureService` (allocation status at trade time; the recorded sector string is unchanged).
- Each holding is counted once: a single predicate per holding decides membership, so "Basic Materials" 25 % + "Materials" 25 % = 50 % for the Materials target, whichever label the proposed security carries.
- Source labels are never rewritten: portfolio lots, DailySignals and stored decision-at-trade snapshots keep their original sector text; the canonical name exists only inside the comparison.
- Distinct outcomes for a new position: `SectorUnknown` (blank, "N/A", "Unknown") and `SectorTargetUnrecognized` (not a configured target and not a known sector name) become "Add / Needs Review" (non-actionable); `SectorNoTarget` (a known sector with no configured target, for example Real Estate) is informational only (`SECTOR_HAS_NO_TARGET`) and applies no restriction, so no zero-allocation limit was invented. ETFs/funds and "no sector targets configured" stay exempt.
- Thresholds, the 2 pp tolerance, position limits and EOD FINAL ACTION rules are unchanged. PM-029 stays disabled.

### 7.2 Tests
- `Pm025CandidateActionTests`: equivalent labels (Materials / Basic Materials / materials) give the same 50 % weight, the same ADD_BLOCKED_SECTOR_OVER decision and identical Watchlist and Candidate results with no double counting; an owned "Basic Materials" lot counts toward the Materials target; recognized-but-untargeted sector is unrestricted with the informational code; unknown, placeholder and unrecognized sectors need review and are never actionable; synonym and exemption table.
- `PortfolioActionScoreServiceTests`: equivalent labels give identical portfolio-need score and allocation status.
- Results: backend 1720 passed / 0 failed / 6 skipped (baseline 1704); frontend 88 files, 815 passed; Playwright trading-opportunities + signal-tracker 144 passed / 0 failed / 44 skipped.

### 7.3 Remaining
Universe-row sector enrichment, advisory promotion, notification hysteresis, PM-029 activation and Risk alignment remain deferred; no other trading policy changed.


### 7.4 Pre-deployment regression coverage (added at acceptance)
`Pm024SectorNormalizationRegressionTests` (9 tests): the Dashboard sector merge (via the new internal `DashboardService.BuildSectorAllocation`, extracted unchanged from `RebuildAsync` so it can be tested) merges "Basic Materials"/"Materials"/"materials" into one row under the target name, counts each holding once (rows sum to 100 %), keeps unmatched sectors and "Unclassified" as their own rows, and gives a no-target row status `no-target`; transaction-time capture records the same `SectorAllocationStatusAtEntry` for every equivalent label, ignores closed lots, records nothing for a sector without a target, and never rewrites the source sector.

## 8. Closure
PM-024 is DONE / CLOSED as of 2026-12-15. Final verification: backend 1729 passed / 0 failed / 6 skipped; frontend 88 files, 815 passed; Playwright (trading-opportunities + signal-tracker) 144 passed / 0 failed / 44 skipped (run before the test-only additions of section 7.4). Source control: staged only, uncommitted; PM-029 disabled; deferred items unchanged.

