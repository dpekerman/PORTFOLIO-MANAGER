# PM-024 Package 2: Decision Quality, FINAL ACTION Integration and PM-009 Carryover

Report date: 2027-01-01 (environment clock). Implementer: Claude Sonnet 5.6 (Package 1 was implemented by the Microsoft `mai-code-2` model).

> **Update:** the monitoring gaps in F.6, the ATH labels in G and the verdicts in K are superseded by [PM-024-Package-2-Final-Remediation-and-Independent-Review-Report.md](PM-024-Package-2-Final-Remediation-and-Independent-Review-Report.md).

## A. Executive summary

**Overall result:** the authorized Package 2 work is implemented and passes automated verification. It is **uncommitted**, and manual UAT has not been done. No decision thresholds, investment policy, database schema, notification mode or live delivery changed.

**Major defects resolved**

- Protective-stop plans now project My Level, direction and a concrete Next Condition.
- Trading Decisions now reads the authoritative holding FINAL ACTION instead of relying on the older copy inside the opportunity snapshot.
- Plan rows now show the application recommendation when one exists.
- Technical and personal statuses are labelled separately; mid-word status wrapping is fixed.
- Create, Close and Position Details actions follow holdings, not the recommendation.
- Eight defects found in Package 1 while reviewing it (section C.10).

**Existing functionality verified, not rewritten:** Strategic starter entry, role-aware HOLD, ADD paths, Strategic-Income mapping, historical high/low evidence.

**Blockers:** none for code. Before UAT, **restart the backend API**. The process on port 5000 is still running pre-Package-1 code.

**Needs your approval:** the narrower advisory rule (section E) and two monitoring policy gaps (section F.6).

**Next steps:** restart the API, run the checklist in section L, have an independent reviewer look at the diff, then commit and push (this updates PR #106).

## B. Repository governance

| Item | Value |
|---|---|
| Branch | `fix/pm-009-trading-decisions-uat-remediation`. Your instruction was to keep all three packages here, so `fix/pm-024-decision-quality-integration` was **not** created |
| Baseline (merge base with `develop`) | `b2c33817ddcb7ba4f0b790275de2a608ae813806` |
| HEAD | `83eac3b` (equal to `origin/` feature branch) |
| `origin/develop` | `62756bb`. It holds an accidental direct push and its revert, with **zero net content difference** from the baseline |
| Package 1 status | In PR #106, **not merged**. CI was green on `83eac3b` |
| Earlier PM-024 work | `audit/pm-024-profit-protection-role-policy` (tip `14b682a`) is an ancestor of HEAD. Advisory projection, role protection, historical high/low and Strategic-Income were already merged through PR #105 |
| Package 2 commit | None. Changes are in the working tree; nothing was committed, pushed, merged or deployed |

**Files modified (17) and added (2 code files, plus this report)**

- Backend: `Models/TradingDecisionModels.cs`, `Services/TradingDecisionsService.cs`, new `Services/TradingDecisionApplicationRecommendations.cs`.
- Backend tests: `TradingDecisionsServiceTests.cs`, `TradingDecisionMonitorServiceTests.cs`, `TradingDecisionPlanServiceTests.cs`.
- Frontend: `portfolio.models.ts`; in `features/trading-decisions`: grid (ts/html/scss), details (ts/html/scss), manual-plan dialog (ts/html), export and its spec, new `trading-decision-status.ts`.
- E2E: `e2e/trading-decisions.spec.ts`.

## C. Package 1 carryover remediation

Before screenshots are your UAT captures. After screenshots use synthetic data and are in `artifacts\pm009-enhancements-ui\`.

Operational status for every item below: **not yet observed on your running app** (API restart required).

### C.1 FFH.TO and RCI-B.TO My Level

- **Evidence:** saved stops C$2,920 and C$54 did not appear in My Level.
- **Root cause:** the database values are correct (`PROTECT`, stop only, direction Down). The running API predates Package 1, while the UI is new: `/manual-plans/0/replace` returns 404 there.
- **Correction:** restart required. The projection itself is covered by `StopOnly` tests, with no ticker-specific code.
- **Expected:** C$2,920 at about −2.55% (price C$2,996.39) and C$54 at about −3.64% (price C$56.04), marked ↓. Distance is `(level − price) / price`.

### C.2 Protective stop Next Condition

- **Evidence:** "Await setup" and "Review my plan" were shown.
- **Root cause:** the generic fallbacks did not read the persisted personal level.
- **Correction:** the text is derived from the saved level and direction, for example "Watch protective stop at C$2,920". An active EXIT keeps the prefix "EXIT remains active". The technical condition stays in the tooltip.
- **Verification:** backend tests.

### C.3 Resistance availability

- **Finding:** blank is correct for both. The evidence reports `ConfirmedResistanceUnavailable`. FFH.TO has no key level; the RCI-B.TO key level is **support**; both trade near 52-week highs.
- **Correction:** none. No resistance is fabricated, and stops or all-time highs are not used as resistance.

### C.4 Monitoring eligibility, crossing and re-arming

- **Finding:** stop-only plans already build a monitoring target with listing and currency validation.
- **Added test:** `StopOnlyPlan_MonitorsCrossingRearmsAndSurvivesRestart`.
- **Behaviour:** one event per crossing; no duplicate while beyond the level; re-arm on recovery; state survives restart; Shadow only.
- **Gaps:** see F.6. A real market crossing was **Not Observed**.

### C.5 Status wrapping

- **Root cause:** Package 1 set `overflow-wrap: anywhere` on the status chip.
- **Correction:** words no longer break and the column is 140px. A Playwright test checks it.

### C.6 CP.TO technical versus personal status

- **Finding:** `CONDITION FAILED` came from the application's **technical** setup (`SETUP_FAILED`), not from the Sell-on-strength plan at C$137.
- **Correction:** it now reads **SETUP FAILED** with the caption "Technical setup"; personal states are captioned "My plan". "APPROACHING" is credited to the plan only when the plan is the source. A new additive field, `statusSource`, drives this. Monitoring semantics are unchanged.

### C.7 Action-button availability

| Action | Behaviour now |
|---|---|
| Review Analysis | Shown when there is analysis, a holding or saved risk data |
| Create / Edit / Archive My Plan | By active plan |
| Hide for Today | System recommendations only; never hides a personal plan |
| Position Details | Any open lot. Opens the Review panel at a new "Your position" section listing lots by account |
| Create Position | Every row. It records an externally executed purchase |
| Close Position | Any eligible open lot, regardless of recommendation; uses the existing lot selection |

**Deviation:** no stand-alone position-details workflow exists (Portfolio and Transactions have no symbol filter), so it is shown inside Review.

**Flag:** Package 1 removed the "Manage Risk" (shield) button from this grid. It is in neither approved action list, so it was not restored. Tell me if you want it back.

### C.8 Export consistency

- Status now matches the grid label; a **Status Source** column was added.
- "Personal Status" holds only the personal state (it previously could contain the technical status).
- Entry, Target, Stop and the other audit columns are kept.

### C.9 Remaining visual items

The three-input dialog, one active plan per listing, Swing/Non-Swing filters, persistence after reload and responsive layouts pass Playwright on desktop, tablet, S21 and S23. Your visual acceptance is still pending.

### C.10 Package 1 defects found during review

1. Status words wrapped mid-word.
2. Character-set trimming turned "trim level" into "rim level" and "add level" into "dd level".
3. A removed guard made plan rows show "Review my plan", hiding technical or "EXIT remains active" text.
4. "Approaching" text could describe a technical approach as personal.
5. Export status differed from the grid.
6. Custom legacy action wording (for example "TRIM 25%") was overwritten in place. It is now archived and replaced, with confirmation.
7. Close Position was hidden on some held rows, and Create Position was limited to Buy/Watch rows.
8. The Manage Risk button was removed (see C.7).

## D. Authoritative decision architecture

- **Source of truth:** `FinalActionService` (backend). No new engine and no frontend recalculation.
- **Read order per open lot:** the cached FINAL ACTION result for that lot; otherwise the newer of the published portfolio snapshot and the copy in the opportunity detail. The read never triggers a scan or a provider call.
- **Portfolio:** holding management. **Trading Opportunities:** new capital (BUY/ADD entry). **Trading Decisions:** compact action board.
- **Holding versus entry:** a holding HOLD and an entry WAIT or NO ADD can both be correct and are not forced to match.
- **Root cause of the FFH.TO mismatch:** the opportunity snapshot (pre-PM-024) said "Hold / Overbought Caution — No Add" while the newer portfolio snapshot said "Profit Protection Watch".
- **Tracked actionable rows** keep their recommendation. If the current Portfolio FINAL ACTION differs, Review shows it with its timestamp.
- **Watchlist results** apply only to symbols that are not held.
- **Several lots:** the most significant result is the primary one; other advisory lots are listed in Review.
- Manual rows pass the application action into the monitor target for information only.

## E. Advisory inclusion

**Added automatically without a plan:** holding advisories for **Profit Protection**, **Stop Breach**, **Risk Review** and **Hold / Review**.

**Not added automatically:** Technical Caution, Overbought, No Add and routine HOLD. These still appear on Portfolio, and on any row that has your plan.

| On your current data (50 held symbols) | Rows |
|---|---|
| Previous (PM-024) rule | 20: 15 showing only "Hold / Technical Caution" (BCE, BOFA, CCOE, CM, DE.V, ELVA, HPS-A, MFC, NVDA, OTEX, PSLV, PYPL, RGSI, TOU, TSU) |
| New rule | 5: FFH.TO (Profit Protection), CABA and UBER.TO (Risk Review), TSU.TO and MRU.TO (Hold / Review) |

**Approval needed:** this narrows a list PM-024 had approved, following requirement 7.1. To revert, change one predicate (`IsManagementAdvisory`).

- Every active personal plan stays visible, with the application recommendation where one exists, including routine HOLD.
- BUY, ADD, SELL, EXIT, TRIM, REDUCE and BUY WATCH ranking are unchanged.
- One row per listing and decision context.
- Advisories are `IsActionable = false`: no order, plan, monitoring target or notification is created from them.

## F. Existing policy verification

1. **Strategic starter entry:** preserved. The STARTER ENTRY conditions in `FinalActionEngine` have **no reward/risk gate**. WJX.TO currently shows a watchlist STARTER ENTRY. Candidate and confirmed entry remain distinct. Behaviour across intraday, EOD and next session was **Not Observed**, and no dedicated lifecycle test was added.
2. **HOLD with large losses:** preserved; no loss threshold. Current data: CABA "Hold / Risk Review"; TSU.TO Caution/Review; UBER.TO held "Risk Review" (the separate watchlist entry says "WAIT FOR RECLAIM"); ELVA.TO, HPS-A.TO and CCOE.TO "Technical Caution". CCOE is not in the opportunity snapshot. A HOLD here is **not** proof that the investment thesis is intact; no thesis validation exists (PM-046).
3. **ADD on weakness:** existing paths are Add / Staged Entry, Add on Pullback, reversal-confirmation safeguards and ADD blocks in `PortfolioEvidenceGate`. A held instrument is not blocked merely for being held. IBM.TO is currently a Strategic "Hold". No historical IBM price claim was verified.
4. **Strategic-Income:** explicit mapping produces "Hold", "Hold / No Chase" and "Hold / Technical Caution". It never falls back to Swing exits. Covered by `StrategicIncome_HasExplicitLongTermMapping_AndNeverInheritsSwingExit`.
5. **Limitations:** no dividend or fundamental-deterioration rules exist for Strategic-Income.
6. **Gaps that need approval (not implemented)**

| | Re-arm without hysteresis | Gap through a level between sessions |
|---|---|---|
| Existing behaviour | Any tick back across the level re-arms | A new session clears the last observation |
| Evidence | `IsOutsidePersonalCondition` | `ResetForNewSessionIfNeeded` |
| Why insufficient | Price flapping around a level creates repeated episodes | A stop gapped overnight shows "already satisfied" and raises **no event** |
| Smallest change | Require an approved minimum recovery before re-arming | Keep the previous session's armed state for personal levels |
| Affected | All roles with personal plans | All roles with personal plans, most important for stops |
| Regression cases | Flapping, restart, plan edit | Gap down, gap up, first observation of a new plan |

The second gap matters most: do not rely on these plans as a substitute for broker stop orders.

## G. ATH evidence (existing, from PR #105)

- **Provider:** Yahoo `v8/finance/chart`. The integration consumes no direct all-time-high field; the high is **derived** from daily adjusted closes since the first trade date.
- **Basis:** `SplitDividendAdjustedDailyClose`. This is a closing high, **not** an intraday high.
- **Coverage:** `FullProviderListingHistory`, `PartialProviderHistory` (late start, gaps over 14 days, stale tail, non-daily data) or `Unavailable`.
- **Labels:** "All-time closing high" only with full coverage; otherwise "Highest close in available history". The 52-week high is a separate quote field.
- **Contract (`HistoricalPriceEvidence`):** symbol, currency, basis, coverage, high and low with dates and distances, first and last dates, observation count, new high/low flags, limitation.
- **Distance:** `(last completed close − high) / high × 100`; zero or negative for the high. It is not recalculated from the live quote.
- **Currency and CDRs:** retrieved per listing symbol; a currency mismatch is marked Unavailable, so a US underlying's high is not presented for a CAD CDR.
- **ATL:** available in the same contract. No ATL policy exists.
- **Shown in:** Portfolio card, Trading Opportunities details, Trading Decisions Review. No new column or dashboard.
- **Performance:** 5 symbols per batch with 300 ms delay; symbols already covering the last completed session are not downloaded again; not part of the five-minute monitor.
- **Policy:** a full-coverage high within 2% can support the non-executable "Profit Protection Watch" for a profitable long-term holding. It never creates SELL, TRIM, a stop, a plan or a notification.
- **Not observed:** live NVDA and NVDA.TO evidence was not checked this session. The current opportunity snapshot predates PM-024, so this evidence appears after the next scan.

## H. Testing and compatibility

| Command | Result |
|---|---|
| `cd backend\PortfolioManager.Tests; dotnet test --no-restore "-p:OutDir=$env:TEMP\pm-out\"` | 2,057 passed, 0 failed, 8 skipped (3 m 7 s) |
| Same with `--filter "FullyQualifiedName~TradingDecision"` | 185 passed |
| `cd frontend\portfolio-manager-ui; npx ng test --watch=false` | 877 / 877 passed (96 files) |
| `$env:E2E_PORT='4310'; npx playwright test` for trading-decisions, responsive-cards and trading-opportunities (4 devices) | 290 passed, 78 skipped, 0 failed |
| `npx ng build --configuration=production` | Succeeded; 6 pre-existing SCSS budget warnings |
| `dotnet build -c Release --no-restore` | 0 errors; 2 pre-existing NuGet advisories (`Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.15 moderate, `Microsoft.Bcl.Cryptography` 10.0.2 high) |

- **Database:** no schema change, no migration, no writes to your data.
- **API:** one additive nullable field (`statusSource`).
- **Performance:** in-memory read of already-loaded snapshots; no new provider calls. Live refresh time was not benchmarked.
- **Notifications:** configuration still forces Shadow with live delivery disabled. No email was sent.

## I. Requirements traceability

Classes: **IV** implemented and verified (automated); **EV** existing functionality verified; **OU** implemented or existing, operationally unverified.

| Requirement | Class |
|---|---|
| 4.1 Stop projection | IV, OU |
| 4.2 Next Condition | IV, OU |
| 4.3 Missing resistance | EV |
| 4.4 Stop monitoring lifecycle | EV (test added); market crossing Not Observed |
| 4.4 Re-arm / hysteresis policy | Gap documented; **not implemented** pending approval |
| 4.5 Status labels | IV |
| 4.6 Action buttons | IV (Position Details inside Review) |
| 4.7 Visual and usability | IV; your visual UAT pending |
| 4.8 Export | IV |
| 5 FINAL ACTION consistency and freshness | IV, OU |
| 6 Page responsibilities | EV (Portfolio, Opportunities); IV (Trading Decisions) |
| 7.1 Advisory criteria | IV; approval requested |
| 7.2, 7.5 Plans, precedence, deduplication | IV |
| 7.3, 7.4 Actionable and advisory semantics | EV |
| 8 Recommendation versus My Plan | IV |
| 9 Strategic entry lifecycle | EV for policy; session lifecycle Not Observed |
| 10 HOLD with losses | EV |
| 11 ADD on weakness | EV (audit) |
| 12 Strategic-Income | EV |
| 13 ATH / ATL evidence | EV; live provider check Not Observed |
| 14, 15 Governance and exclusions | Complied |
| 16 Compatibility | IV; live performance not measured |
| 17 Tests | IV, using new tests and existing suites; no new starter-lifecycle test |
| 19 Market-session and next-session | Not Observed |
| Package 3, Live notifications | Not applicable |

**Regression instruments (section 18)**

| Instruments | How covered |
|---|---|
| FFH.TO, RCI-B.TO | Saved plans and snapshots read; automated tests |
| CP.TO | Technical evidence read; label tests |
| WJX.TO, IBM.TO, CABA, TSU.TO, BCE.TO, T.TO | Current recommendation or role read only |
| MDA.TO, CNR.TO | Synthetic E2E fixtures |
| ALAB, ASTS, CAT, AVGO | Shared logic tests only; include in manual UAT |
| NVDA, NVDA.TO | Shared evidence tests only; Not Observed live |

No saved plan was modified.

## J. Deferred backlog

The repository has no master backlog file. PM-043 and PM-044 are already used; PM-045 appears in PM-024 documents; PM-046 appears only in the task prompts and the Package 1 report.

- **PM-045:** portfolio-wide risk management, stop policy, Non-Swing Risk Plan integration.
- **PM-046:** fundamental and thesis monitoring, dividend and recovery models.
- **Unnumbered:** fundamental and thesis change notifications.
- **Package 3:** exchange calendars, stale scans, ticker lifecycle.
- **PM-009:** remaining notification phases; PM-043 volume confirmation; PM-044 sleeves.
- **New proposals:** the two monitoring gaps in F.6.

## K. Readiness verdicts

| Area | Verdict | Condition |
|---|---|---|
| Package 1 carryover | **CONDITIONAL GO** | API restart and visual check |
| Package 2 implementation | **CONDITIONAL GO** | Approve the advisory rule; independent review |
| Integration | **CONDITIONAL GO** | Commit, CI green, independent review, manual UAT |
| Operational Shadow UAT | **CONDITIONAL GO** | Restart the API |
| Manual UAT acceptance | **PENDING** | You and Liz |
| Controlled Live notifications | **NOT AUTHORIZED** | |
| Real Live notifications | **NOT AUTHORIZED** | |

Package 2 was implemented and self-tested by the same model. That is not an independent review; please have another reviewer check the FINAL ACTION read-through, advisory filter and legacy-replacement paths.

## L. Manual UAT checklist

**First:** stop the old backend and start it again (`start-backend.bat`), then hard-refresh the browser.

**Immediate visual**

- [ ] Trading Decisions: FFH.TO and RCI-B.TO show My Level, ↓, distance and "Watch protective stop at…".
- [ ] FFH.TO action matches Portfolio.
- [ ] CP.TO shows "SETUP FAILED / Technical setup"; no word splits in Status.
- [ ] Advisory list is acceptable (5 expected on current data).
- [ ] Held rows show Position Details, Create Position and Close Position.
- [ ] Check at phone width.

**Persistence and transactions**

- [ ] Edit a plan, reload, confirm it persists.
- [ ] Open Create Position and Close Position, then **cancel**; holdings unchanged.
- [ ] Export CSV and compare FFH.TO and RCI-B.TO with the grid.

**Market session (Shadow)**

- [ ] A real crossing records one Shadow event, with no duplicate.
- [ ] Recovery re-arms the plan.

**Next session**

- [ ] WJX.TO starter candidate is kept, downgraded or removed according to new evidence.
- [ ] Your plans are still present.

**Evidence quality**

- [ ] After a scan, NVDA and NVDA.TO show their own currency and a correct high label.
- [ ] A recently listed or partial-history symbol says "Highest close in available history".
