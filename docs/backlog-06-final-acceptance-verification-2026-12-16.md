# Backlog #6 (PM-006) - Final Acceptance Verification

**Date:** 2026-12-16 | **Branch:** `feature/pm-006-rsi-divergence` (from `develop` @ `e233bde`) | **Policy:** `RSI-DIV-1`

## VERDICT: Backlog #6 - READY FOR CLOSURE (implementation complete, production activation deferred)

All eight acceptance checks passed on the exact final working tree. `RsiDivergence:PublishEnabled` is **false**, `ShadowEnabled` is **false**, PM-029 structural stop is **OFF**, nothing is staged, committed, pushed, merged or deployed, and the live database was not modified. The backlog status is **not** changed; it waits for the owner's approval of this report.

---

## 1. Full suites on the final tree

| Suite | Result | Notes |
|---|---|---|
| Backend (`dotnet test`, net10.0) | **1,789 passed, 7 skipped, 0 failed** | baseline was 1,729 passed / 6 skipped; +60 new RSI tests |
| Angular unit (`ng test`) | **838 passed (92 files), 0 failed** | baseline 815; +23 |
| Angular production build (`ng build`) | **succeeded** | |
| Playwright (4 device projects: desktop-chrome, tablet, mobile-s21, mobile-s23) | **1,169 passed, 191 skipped, 0 failed** (15.2 min, run alone) | baseline 1,144 passed / 186 skipped / 2 failed |
| RSI-specific backend tests re-run together with the opt-in scratch-SQL test | **61 passed, 0 failed** (60 RSI tests + 1 scratch SQL test) | see check 3 |

**Failures observed and how they were resolved (full transparency).**
- During one verification pass I ran the Angular unit suite and the backend suite *while* the full Playwright run was in progress on the same machine. That overloaded the machine and produced load-dependent timeouts: 3 Angular unit tests (`mobile-table-controls`, `portfolio-actions-widget`, `opportunities-reference-tab`) and 4 Playwright tests (tablet/phone `awaiting-data`, `action-center`, `swing-trading` timing steps). None involve code changed by this backlog.
- The 4 Playwright tests passed when re-run alone (`--last-failed`: 4 passed). I then re-ran **both suites on an otherwise idle machine**: Angular 838/838 and Playwright 1,169 passed / 0 failed. Those clean runs are the figures reported above. The same tablet tests failed once under load in the original baseline and passed in isolation 4 times, so this is a pre-existing load sensitivity, not a regression.

**Skipped scenarios.**
- Backend 7 skipped: the 6 pre-existing opt-in tests (isolated/LocalDB SQL-server integration tests that need explicit environment variables) plus the new opt-in `RsiDivergenceScratchSqlTests`. The new one was **run separately and passed** (check 3).
- Playwright 191 skipped: pre-existing device/viewport-conditional skips plus 4 intentional new ones (the Watchlist and Portfolio chip scenarios are skipped on the two phone projects because the phone card views do not show Technical Status or the chip).

---

## 2. Check-by-check results

| # | Check | Result | Evidence |
|---|---|---|---|
| 1 | Complete suites on the exact final tree | **PASS** | section 1 |
| 2 | `PublishEnabled=false` hides all RSI-DIV-1 UI and causes zero RSI DB operations | **PASS** | `With_publish_disabled_the_producer_never_touches_the_database` counts every EF command through an interceptor: 0 commands, 0 changes, 0 events, 0 preferences. `Evidence_is_empty_and_disabled_when_publication_is_off`: endpoint returns `enabled:false` with no items. `The_eod_publish_step_does_nothing_when_disabled...`: returns before touching the cache or database. Angular: `RsiDivergenceStore` remembers a disabled backend and shows nothing; chip renders nothing without evidence; Trading Opportunities details section is not rendered. Playwright "default OFF" scenario passes on all device projects. On the scratch SQL catalog, fingerprints of every relevant table were identical before and after a disabled run (step [5]). Defaults verified in code (`ShadowEnabled`/`PublishEnabled` are plain `bool`, default false) and no `appsettings*.json` contains these keys. |
| 3 | `PublishEnabled=true` only in isolated tests using the scratch database; events non-actionable; producer ownership isolated | **PASS** | A **fresh** scratch catalog was restored from the verified COPY_ONLY backup, identity confirmed by the server (`SELECT DB_NAME()` = approved scratch name, prefix `PortfolioManager_RsiDivTest_`, never `PortfolioManagerLocal`). All 15 scratch steps passed (identity, 0 pending migrations, filtered + unique indexes, zero writes when off, create/duplicate-run idempotency, late expiry with structural end distinct from processing time, structural invalidation, terminal episodes never reopen, **TECH-STATUS-1 and RSI-DIV-1 coexisting on the same symbol/session with repeated runs of both leaving both Active**, one open bullish + one open bearish accepted, duplicate/second-open rejected by SQL Server, late capture preserves confirmation date, restart persistence, existing data fingerprint unchanged). Output: `artifacts\rsi-divergence\scratch-sql-verification-final.txt`. Events are `RecordKind=TechnicalEvent`, `Advisory`, `MyAction=N/A`, `isActionable=false`; the Buy/Sell field is the technical direction only. The scratch catalog was then **dropped** (no `PortfolioManager_RsiDivTest_*` catalog remains). Live DB afterwards: 153 SignalAuditEvents, **0** `TE:RSI%` rows, **0** `rsiDivergence%` preferences. |
| 4 | No regressions in FINAL ACTION, Candidate Action, sector controls, Swing/Strategic scoring, Setup Quality, Signal Tracker lifecycle | **PASS** | All existing backend suites for these areas pass unchanged within the 1,789 (no expectation altered). Additional proofs: `Publication_leaves_the_final_action_evaluation_recommendations_and_scanner_untouched`; the enabled-vs-disabled shadow comparison of Final Action snapshots (identical); the real-data isolated run (Final Action snapshot byte-identical, 0 added provider requests); Playwright asserts Opportunities scores, Candidate Action and Holding Action are unchanged by divergence evidence; Signal Tracker lifecycle/export/filter Playwright suites pass. PM-029 flag is not referenced and not set. |
| 5 | Every new/modified source file is in the final inventory | **PASS** | section 4 (generated from `git status --untracked-files=all`, 62 entries, plus this report) |
| 6 | Final report updated with the latest results, failures and skips | **PASS** | this document (supersedes the result tables in the earlier acceptance report) |
| 7 | No Dashboard integration, CDR mapping, backfill, notifications or trading-policy changes | **PASS** | none implemented; CDRs remain Unavailable ("UnderlyingMappingNotApproved"); no back-fill (baseline guard tested); no email/notification path; no parameter or policy change |
| 8 | `PublishEnabled=false` and PM-029 OFF | **PASS** | defaults false in code and absent from configuration files; the feature was only ever enabled inside isolated tests, the scratch catalog and in-memory databases |

**Git restrictions:** `git diff --cached` shows **0 staged files**; no commit, push, merge, rebase, reset, stash or clean was run; no deployment; no production database modification; the three `PortfolioManager*` scheduled tasks are unchanged.

---

## 3. What changed vs the earlier acceptance report

- Only verification activity and this report were added in this step; **no source file was modified** after the earlier acceptance report except the already-reported template fix (Trading Opportunities details section fully hidden when the feature is off).
- Added evidence file: `artifacts\rsi-divergence\scratch-sql-verification-final.txt` (git-ignored) and `artifacts\rsi-divergence\final-inventory.txt`.

---

## 4. Final working-tree inventory (all unstaged)

**Modified (28):**
- Backend: `Models/ScannerModels.cs`, `Models/SignalAuditModels.cs`, `PortfolioManager.Api.csproj`, `Program.cs`, `Services/EodAutomationOrchestratorService.cs`, `Services/FinalAction/FinalActionService.cs`, `Services/Opportunities/OpportunityDtos.cs`, `Services/Opportunities/OpportunityService.cs`, `Services/RsiScannerService.cs`, `Services/TechnicalEventProducer.cs`
- Frontend core: `core/models/opportunities.models.ts`, `core/models/portfolio.models.ts`, `core/store/grid-registry.ts`
- Frontend features: `portfolio-page.component.html/.ts`, `signal-details-dialog.component.html/.ts`, `opportunities-grid.component.html/.ts`, `opportunities-logic.ts`, `opportunity-details-panel.component.html/.spec.ts/.ts`, `watchlist-page.component.html/.scss/.ts`
- e2e support: `e2e/fixtures/signals-audit.ts`, `e2e/support/mock-api.ts`

**New (34 before this report):**
- Backend: `Controllers/RsiDivergenceController.cs`; `Services/RsiDivergenceDetector.cs`, `RsiDivergenceEvaluationPlan.cs`, `RsiDivergenceEventProducer.cs`, `RsiDivergenceEvidenceService.cs`, `RsiDivergenceShadow.cs`, `RsiDivergenceShadowRunner.cs`
- Backend tests: `RsiDivergenceDetectorTests.cs`, `RsiDivergenceEodShadowTests.cs`, `RsiDivergencePersistenceTests.cs`, `RsiDivergenceScratchSqlTests.cs`, `RsiDivergenceShadowTests.cs`
- Frontend: `core/models/rsi-divergence.models.ts` (+`.spec.ts`), `core/services/rsi-divergence-api.service.ts`, `core/store/rsi-divergence.store.ts` (+`.spec.ts`), `features/trading-opportunities/opportunities-rsi-divergence.spec.ts`, `shared/rsi-divergence-chip/` (`.ts`, `.html`, `.scss`, `.spec.ts`)
- e2e: `e2e/fixtures/rsi-divergence.ts`, `e2e/rsi-divergence.spec.ts`
- Scripts: `scripts/rsi-divergence/` (`Program.cs`, `RsiDivergenceValidation.csproj`), `scripts/rsi-divergence-shadow/` (`Program.cs`, `EodRun.cs`, `RsiDivergenceShadowAnalysis.csproj`)
- Reports: `docs/backlog-06-rsi-divergence-audit-report-2026-12-16.md`, `...-validation-report-...md`, `...-phase-abcd-report-...md`, `...-eod-shadow-report-...md`, `...-final-acceptance-report-...md`, and this file `docs/backlog-06-final-acceptance-verification-2026-12-16.md`

Total: 28 modified + 35 new = **63 entries** including this report.

---

## 5. Activation (deferred - not performed)

Enabling later needs only the configuration value `RsiDivergence__PublishEnabled=true` on the API process that hosts the EOD run (plus deployment of this build): no schema change (0 pending migrations), no source change, and the first enabled EOD run records its own baseline so nothing historical is fabricated. Recommended before production: a 15-20 session observation on a test instance as described in the acceptance report.

## 6. Remaining deferred items (unchanged, by instruction)

Dashboard integration; CDR underlying mapping; historical back-fill; divergence notifications; mobile card chips for Watchlist/Portfolio; any trading-policy change (including the invalidation-label split).

---

**Backlog #6 - READY FOR CLOSURE (implementation complete, production activation deferred).** Awaiting the owner's approval of this report; the backlog status has not been changed.
