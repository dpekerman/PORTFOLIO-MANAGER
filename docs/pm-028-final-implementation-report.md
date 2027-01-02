# Backlog #28 — Final Implementation, Remediation and Acceptance Report

**Signal Tracker — Separate Technical Events from Investment Recommendations**

- Branch: `feature/pm-028-signal-tracker-category` — HEAD `88240dc` (baseline `develop` merge of #27b)
- Nothing is committed, pushed, deployed or applied to the live database. The working tree holds uncommitted changes only (index clean).
- Legend: **[AUTO]** verified by automated tests · **[ISOLATED-DB]** verified on an isolated LocalDB copy · **[OWNER]** pending application-owner manual acceptance · **[DEPLOY]** pending production deployment verification · **[DEFERRED]** out of scope.

---

## 1. Executive summary

Phases A–G (previous cycle) and the final remediation D11–D16 are implemented and verified. Two verified defects were corrected (D11, D14), one KPI defect was corrected (D16), and the reproducible acceptance environment was built. No P0/P1 defect attributable to #28 remains open.

| Suite | Baseline (88240dc) | Phases A–G | **Final** |
|---|---|---|---|
| Backend (xUnit) | 1504 pass / 4 skip / 0 fail | 1532 / 4 / 0 | **1545 passed, 4 skipped, 0 failed** |
| Angular (Vitest) | 764 | 770 | **770 passed, 0 failed** |
| Playwright (4 projects, API mocked) | 1065 pass / 179 skip | 1077 / 179 | **1077 passed, 179 skipped, 0 failed** |
| Angular production build | — | OK | **OK** |

**Readiness: GO for development completion.** Remaining gates are owner UI acceptance **[OWNER]** and database deployment / live EOD observation **[DEPLOY]**.

## 2. Resolution of D11–D16

| ID | Status | Resolution |
|---|---|---|
| **D11** Producer isolation | **Defect confirmed and fixed** | New `SignalCaptureCoordinator` runs the two producers in independent try blocks (Section 6). |
| **D12** ELVA.TO fixture | **Fixture not found; deterministic coverage complete** | Search documented (Section 7). Five-session lifecycle test added. |
| **D13** Migration vs real schema | **Verified on isolated copies of the real backup** | EF script and SQL script each applied independently to their own restored copy (Section 8). |
| **D14** Rollback / restoration | **Gap confirmed and fixed** | Rollback now archives all kinds; new Restore script; 11-step scenario passed (Section 9). |
| **D15** Playwright skips | **No #28 regression** | 179 skips are pre-existing and identical at baseline (Section 11). |
| **D16** Unmonitored events / KPIs | **KPI defect confirmed and fixed**; lifecycle behaviour verified | `OpenTechnicalEvents` now counts confirmed-current events only. |

## 3. Verified defects corrected

1. **D11 — a recommendation-capture failure skipped Technical Event capture** in `EodAutomationOrchestratorService` (technical capture ran inside the same `try` after the recommendation capture). Fixed. Technical failures were also only logged; they now degrade the run to PartialSuccess.
2. **D14 — the previous rollback silently turned post-#28 recommendations into Legacy** (it dropped `RecordKind` and archived only Technical Events) and archived few columns. Fixed with full archives and a Restore script.
3. **D16 — the "Technical Events" KPI counted Active events that were awaiting revalidation.** Fixed in `SignalsAuditService.GetSummaryAsync` (`!r.RevalidationRequired`); card tooltip updated.

## 4. Findings that did not require code changes

- **D12:** the #27 classifier needed no change; ELVA-like evidence still classifies as Bearish / Trend Damage (existing `ElvaLike_…` test passes). First-session-bearish creates no event (new explicit test).
- **D15:** no skips, `fixme`, `only`, removed tests, changed project config or weakened assertions were introduced (diff shows additions only).
- **D16 lifecycle:** an event whose symbol leaves Watchlist and Portfolio stays Active-but-unconfirmed ("Revalidation Required"), remains visible, is not invalidated, never appears as an actionable recommendation, and re-adding the symbol does not duplicate it — all already correct; now covered by tests.
- **Historical OptionItems migration failure:** unrelated, documented in Section 16, not repaired.

## 5. Changed files and rationale

**This remediation cycle**

| File | Change |
|---|---|
| `Services/SignalCaptureCoordinator.cs` (new) | Independent producers, targeted EF cleanup, outcome reporting |
| `Services/EodAutomationOrchestratorService.cs` | Uses the coordinator; new `CaptureFailedStep`; `DeriveOverallStatus` → PartialSuccess on capture failure; removed the old private technical wrapper |
| `Services/AwaitingDataRetryService.cs` | Uses the coordinator; failure is reflected in run status / result (`CaptureFailed`) |
| `Services/SignalsAuditService.cs` | Technical Events KPI counts confirmed-current only |
| `database/SQL/28_Rollback_…sql` | Rewritten: full archives, collision refusal, one transaction, documents EF `Down` vs SQL rollback |
| `database/SQL/28_Restore_…sql` (new) | Restores kinds, events, history by identity; idempotent |
| `database/SQL/acceptance/PM028_AcceptanceSeed.sql` (new) | Guarded, idempotent acceptance dataset |
| `scripts/pm028-acceptance.ps1` (new) | Prepare / Reset / Backend / Frontend / Replay / VerifyCounts / Drop with isolation guards |
| `Tests/SignalsAuditServiceTests.Pm028Remediation.cs` (new) | D11, D12, D16 tests |
| `Tests/SignalsAuditServiceTests.Acceptance.cs` (new) | Env-gated acceptance count and EOD replay (inert without `PM028_ACCEPTANCE_CONNECTION`) |
| `signal-tracker-page.component.html` | Technical Events card tooltip (confirmed-current wording) |

**Phases A–G (previous cycle, unchanged here):** `SignalAuditModels.cs`, `AppDbContext.cs`, migration `20261205131310_AddRecordKindAndTechnicalStatusHistory` (+ snapshot), `TechnicalEventProducer.cs`, `FinalActionService.cs` (Portfolio technical status), `SignalsAuditController.cs`, `Program.cs`, `28_AddRecordKindAndTechnicalStatusHistory.sql`, the Signal Tracker Angular feature, models/store/api service, specs, e2e fixtures/mocks.

## 6. Final producer failure-handling architecture

```
EOD pass / Awaiting-Data retry
 └─ FinalActionService.ComputeAsync  (shared evaluation; if this fails nothing can be captured, as before)
     └─ SignalCaptureCoordinator.RunAsync(snapshot, options)
         ├─ try  recommendations  = SignalsAuditService.CaptureAsync     (+ evaluation-failure marker when skipped)
         │   catch → log error, RecordEvaluationFailureAsync, detach ONLY recommendation entities (SignalAuditEvent non-TE, UserPreference)
         └─ try  technical events = TechnicalEventProducer.CaptureAsync  (history + events in ONE SaveChanges)
             catch → log error, detach ONLY TechnicalStatusHistory and TE SignalAuditEvent entities
```

- Each producer runs regardless of the other's result; each re-derives deterministically on the next complete pass (identity: unique episode key, open-identity index, unique history key).
- **No `ChangeTracker.Clear()`**: cleanup is by entity type and kind, so unrelated pending changes (e.g. the run log) survive. Test `D11_FailureCleanup_IsTargeted…` proves this in both directions.
- Not silently swallowed: both failures are logged at Error, returned in `SignalCaptureOutcome`, written to the run log (`ErrorStep=SignalCaptureFailed`, message), and the run is **PartialSuccess**, never Success. The partial-evaluation step keeps its retry meaning (message appended).
- Cancellation is never treated as a producer failure (test).
- The producer still rethrows non-unique database errors; only genuine unique-key violations are treated as "already captured".

Design note: a separate scoped `DbContext` per producer was not adopted because both producers and the services are registered with the shared scoped context; targeted cleanup was the smallest compatible change.

## 7. ELVA.TO and deterministic lifecycle verification

**Search performed (read-only):** all `*.json|*.sql|*.md|*.cs|*.ts|*.txt|*.csv` under the repository (excluding `node_modules`, `obj`, `bin`, `publish`, `.git`) for `ELVA`; `artifacts/` (incl. `pm024-uat`, `pm033-reports`, `pm024-harness-output.json`); `docs/*2026-12-0*`; the only local database backup `artifacts/PortfolioManagerLocal_pre-mho-fix_20261118.bak` (dated 2026-11-18, i.e. before 2026-12-02).
**Result:** no saved 2026-12-02 ELVA.TO scan exists. Hits were: the #27 defect report (numbers only), `pm033-reports/*backfill-dry-run.json` (no technical scan), `pm024-harness-output.json` (unrelated symbol list), and tests. **Limitation:** the original fixture is unavailable; evidence is the #27 report values reproduced in `Pm027TechnicalStatusTests.ElvaLike_…` (synthetic, labelled as such). No market data was manufactured and the classifier was not modified.

**[AUTO] Deterministic five-session test** (`D12_FiveSessionLifecycle_…`): S1 neutral → baseline, 0 events · S2 Bearish/Trend Damage → exactly 1 event, `ConfirmedSessionDate` = S2 · S3 bearish → validated, no duplicate · S4 neutral → event Invalidated · S5 bearish → 2nd event, 1st preserved. The producer wrote no recommendation of any kind (no EXIT); an independent FINAL ACTION recommendation (`OTHER`, STARTER ENTRY) remained Active and unaffected. `D12_ElvaFirstObservedAlreadyBearish_…`: first-observed bearish (and persisting) creates no event.

**[ISOLATED-DB]** The same five sessions were also run through the real producer against SQL Server (`Replay` sessions 1–5): events 0 → 1 → 1 → 1(closed) → 2; re-running session 5 created nothing.

## 8. Migration compatibility results

Environment: private LocalDB instance `PM028Iso` (never the live `localhost` server). The existing backup was restored twice (`PM028Copy`, `PM028Copy2`); the live server/DB name was never referenced as a target.

| Check | Copy 1 — EF script | Copy 2 — SQL script (run twice) |
|---|---|---|
| Starting point | backup at `…AddPm029TradingOpportunities` (56 migrations, 45 signal rows) | same |
| Applied | EF-generated script (also applies pending `AddSymbolDataIssues`) | `28_AddRecordKindAndTechnicalStatusHistory.sql` ×2 |
| Row count / Id range (33–77) / all-column checksum / sum of prices | 45 / identical / `2015605048` / identical | identical |
| New columns | `RecordKind`, `ConfirmedSessionDate` nullable; all NULL (45 rows Legacy) | same |
| New table + indexes (PK, unique `(UserId,Symbol,SessionDate)`, `(UserId,RecordKind,Status)`) | present | present |
| EF history | `…AddRecordKindAndTechnicalStatusHistory` present (58 rows) | present (57 rows) |
| Idempotency | n/a | second run changed nothing |

- **EF compatibility after the SQL path:** `dotnet ef database update` on Copy 2 applied only the pending `20261130225043_AddSymbolDataIssues`; #28 was not re-applied.
- **Schema equivalence:** column definitions and indexes of `SignalAuditEvents`, `TechnicalStatusHistories`, `SymbolDataIssues` compared across both independent copies — **0 differences** (69 lines).
- Existing application queries: `QueryAsync` / `GetSummaryAsync` ran against the migrated acceptance copy (counts test) without error.
- The earlier hand-written pre-#28 fixture rehearsal is superseded by this real-schema verification.
- **[DEPLOY]** Still required: run the same steps against a copy of the *current* production database (the backup used is from 2026-11-18).

## 9. Rollback, restoration and data-integrity results

**Approved rollback method:** `28_Rollback_RecordKindAndTechnicalStatusHistory.sql` (SQL, data-preserving). **EF `Down` differs:** it drops the new columns and the history table with *no* preservation, so it is only acceptable before any #28 data was written. This is stated in the script headers.

Rollback archives (single transaction, refuses if any archive exists): `Archive_PM028_SignalKinds` (Id, UserId, EpisodeKey, RecordKind, ConfirmedSessionDate of **every** row with a kind — recommendations included), `Archive_PM028_TechnicalEvents` (full rows), `Archive_PM028_TechnicalStatusHistories` (full). Restore (`28_Restore_…sql`) re-attaches kinds by (Id, UserId, EpisodeKey), re-inserts events/history with original identity, refuses if an archived Id now belongs to another record, and renames archives `_Restored_<timestamp>`.

**[ISOLATED-DB] 11-step scenario on the real-schema copy:**

| Step | Result |
|---|---|
| 1 Legacy baseline | 45 rows, checksum `2015605048` |
| 2–5 Apply #28; seed 3 Technical Events (one superseded by another), 1 Recommendation with user action + transaction link, 3 history rows | recorded: 4 kinded rows checksum `-1843280927`; history 3 rows checksum `1304043136` |
| 6 Rollback | success |
| 7 After rollback | Legacy checksum unchanged; recommendation row still present with `Actioned`, tx link 33; Technical Events removed; archives 4 / 3 / 3 rows; columns gone |
| collision test | second rollback **refused** ("archive already exists") |
| 8 Reapply #28 | recommendation row temporarily NULL (Legacy) as expected |
| 9 Restore | success; archives renamed |
| 10 Verify | Legacy checksum identical; kinded-row checksum **identical** `-1843280927`; history checksum identical; kinds: NULL 45 / Recommendation 1 / TechnicalEvent 3; **0 duplicate episodes**; supersession link intact |
| 11 Restore again | "no archive found; nothing to do"; row counts unchanged (49 / 3) |

Known recommendations are never left as Legacy after restore. Episode identity, user actions, transaction links, prices, dates and supersession are preserved.

## 10. Exact final automated test results

| Suite | Result |
|---|---|
| Backend full | **Passed 1545, Failed 0, Skipped 4** (total 1549) — baseline 1504/4 (+41 new/rewritten across both cycles; this cycle +13) |
| Angular full | **82 files, 770 tests passed, 0 failed** (baseline 764) |
| Playwright full (desktop-chrome, tablet, mobile-s21, mobile-s23; run on `E2E_PORT=4310`) | **1077 passed, 179 skipped, 0 failed** |
| Angular production build | OK |
| Focused: SignalsAudit/OpenDecisions/PortfolioActions/Pm027/FinalAction | all passed (191 SignalsAudit tests in the last focused run) |
| Isolated-DB: acceptance counts (SQL Server) | passed |
| Isolated-DB: replay sessions 1–5 + repeat | all as expected |

One Angular run during the concurrent baseline Playwright run showed 4 transient failures (CPU contention); the isolated re-run and the final run were fully green.

**Changes versus baseline:** +41 backend tests (isolation, five-session lifecycle, KPI/unmonitored events, producer, filters, enforcement, effectiveness, projection), +6 Angular tests, +3 Playwright tests ×4 projects (+12). Several existing backend tests were rewritten for retired Priority Candidate capture / the actionable-only gate, with unchanged intent; no assertion was weakened.

## 11. Playwright skip explanation (D15)

- Current: 1077 passed / **179 skipped**. Baseline (88240dc, isolated `git worktree`, own port, shared `node_modules` junction, removed afterwards): **1065 passed / 179 skipped**. Difference +12 passed = the 3 new #28 tests × 4 projects; **skipped count identical**.
- The skips are runtime `test.skip(...)` conditions that already exist: phone-only vs desktop/tablet-only layouts (`isPhone`, `HANDSET_PROJECTS`, `info.project.name !== 'desktop-chrome'`), one source-scan test limited to desktop, one screenshot capture requiring `PM029_SCREENSHOTS`, and the intentionally disabled `test.describe.skip('signal effectiveness')` (the effectiveness section is hidden by `showEffectiveness = false`).
- The diff against 88240dc contains **no** added or removed `skip/fixme/only`, no config change, no removed assertion lines.

## 12. Scenarios A–V verification

| Scenario | Evidence |
|---|---|
| A, C, I | TE created on confirmed transition; no recommendation; ELVA-like test; D12 tests **[AUTO]** |
| B, D | Events independent of role/allocation (`Role` null, source `TechnicalAnalysis`) **[AUTO]** |
| E | persistent condition validates only **[AUTO]** + replay S3 **[ISOLATED-DB]** |
| F | recommendation supersession tests (existing) **[AUTO]** |
| G, P | Priority Candidate never created; HOLD/Avoid/Buy Watch added to config → no record **[AUTO]** |
| H, T, U | incomplete/stale/failed evaluation changes nothing; partial failure recovers without loss/duplicates (D11) **[AUTO]** |
| J | reconfirmation creates a new episode, old preserved **[AUTO]** + S5 |
| K, V | Legacy rows retain visibility, performance, My Action, links (checksums) **[AUTO][ISOLATED-DB]** |
| L, M, N | baseline; one observation per symbol across contexts; Watchlist→Portfolio move **[AUTO]** |
| O | SaveAction/Dismiss/candidates rejected for events **[AUTO]** |
| Q | late older session cannot regress **[AUTO]** |
| R | independent reconciliation both directions **[AUTO]** |
| S | no success rate for Technical Events **[AUTO]** |
Dashboard / Action Center / Priority Candidate: `OpenDecisionsServiceTests`, `PortfolioActionsServiceTests`, `action-center.spec.ts`, `awaiting-data.spec.ts`, and Priority Candidate widget tests all pass; both services still filter on the `FA:` prefix and never read `TE:` rows.

## 13. Acceptance environment setup

**Safety:** `scripts/pm028-acceptance.ps1` re-checks the connection string on every action and refuses anything except `(localdb)\*` with a database named `PM028*`; the seed SQL also refuses (verified against a non-PM028 database). The backend is started from a **private publish folder** (no `automation-config.json`, so scheduled automation stays off) with environment overrides: `ConnectionStrings__DefaultConnection` = isolated copy, `EmailNotification__Enabled=false`, `ScannerSettings__EodWindowEnabled=false`, `ASPNETCORE_URLS=http://localhost:5000`. It refuses to start if your normal API is running (single-instance lock) and warns during the 15:00–18:00 ET weekday window (use `-Force` to override). Authentication code is unchanged; sign in with **your normal account** (the copy contains your users; nothing is created, changed or printed).

Prerequisites: SQL Server LocalDB, `sqlcmd`, `dotnet ef`, Node, the backup in `artifacts\`. Run from the repository root in PowerShell:

```powershell
.\scripts\pm028-acceptance.ps1 -Action Prepare        # creates instance PM028Iso, restores PM028Acceptance, applies #28 schema, seeds
.\scripts\pm028-acceptance.ps1 -Action VerifyCounts   # optional: asserts the expected counts below
# stop your normal PortfolioManager.Api first, then:
.\scripts\pm028-acceptance.ps1 -Action Backend        # terminal 1 (http://localhost:5000, isolated DB)
.\scripts\pm028-acceptance.ps1 -Action Frontend       # terminal 2 (http://localhost:4200)
.\scripts\pm028-acceptance.ps1 -Action Replay -Session 1   # terminal 3, repeat with 2..5 (persists to the same PM028Acceptance DB)
.\scripts\pm028-acceptance.ps1 -Action Reset          # back to the starting dataset (repeatable)
.\scripts\pm028-acceptance.ps1 -Action Drop           # remove the acceptance DB and instance when finished
```

The Replay runner writes through the real `TechnicalEventProducer` into `PM028Acceptance`, the same database the Angular app reads, so every result is visible after a Signal Tracker refresh. Freshness: the producer stamps `LastValidatedAtUtc = now`, and the seed uses `SYSUTCDATETIME()`, so replayed and seeded rows are confirmed under the unchanged production freshness rules (one row, ACCR.TO, is deliberately stale).

**Seeded dataset (12 rows; counts verified on SQL Server):**

| Ticker | Category | State | Notes |
|---|---|---|---|
| ACCB.TO | Technical Event | Active, bullish | Bullish Confirmation, confirmed session 3 days ago, technical history baseline |
| ELVA.TO | Technical Event | Active, bearish | Bearish / Trend Damage, price 5.89, reason "Bearish moving-average stack…" |
| ACCI.TO | Technical Event | Invalidated | "Technical condition ended: now Neutral / Consolidating" |
| ACCR.TO | Technical Event | Active but stale | **Revalidation Required** |
| ACCP.TO | Technical Event **and** Recommendation | both Active | same ticker, two categories; recommendation = STARTER ENTRY, Role Core |
| ACCS.TO | Technical Events | one Invalidated (superseded) + one Active bearish | supersession |
| ACCA.TO | Recommendation | Acted | My Action = Actioned, note, linked transaction |
| ACCL.TO | Legacy | Acted | Priority Candidate, Actioned, linked transaction |
| ACCM.TO | Legacy | Invalidated | FINAL ACTION CUT LOSS/EXIT history |
| ACCN.TO | Legacy | Active | Priority Candidate, Pending |

**Expected counts (verified):** KPI cards — Total Signals **12**, Technical Events **4**, Priority Candidate **1**, Entry / Add **2**, Trim / Exit **0**, Actioned **2**, Pending Review **2**. Default view (Status = Active, Category = All) **6** rows. Category Technical Events: All statuses **7**, Active **4**, Revalidation Required **1**, Invalidated **2**. Investment Recommendations (All statuses) **2**. Legacy (All statuses) **3**. All/All **12**.

> **Not performed here:** I could not start the acceptance API because your normal `PortfolioManager.Api` (PID 8936) is running and holds the single-instance lock; I did not stop it. UI execution of this checklist is therefore **[OWNER]**. The UI behaviours are verified by 4-project Playwright tests with a mocked API **[AUTO]**, and the data/counts by the SQL Server-backed acceptance tests **[ISOLATED-DB]**.

## 14. UI acceptance checklist (UI-01 … UI-16)

Navigation: left sidebar, group **Insights → Signal Tracker** (`/signal-tracker`). On the page, open the **Filters** panel (expansion header "Filters"). Filter fields: **Ticker, Category, Signal Type, Source, Investment Role, My Action, Record type, Status, From, To**, **Reset filters**. Default **Status = Active**, **Category = All**. KPI cards: **Total Signals, Technical Events, Priority Candidate, Entry / Add, Trim / Exit, Actioned, Pending Review**. Row badges beside the signal type: **Event / Recommendation / Legacy**. Row buttons: **Record/Edit**, **Dismiss**, **+ Position**, **Close Position**. Header: **Export** → **Export to Excel / Export to CSV**. Row click opens **Signal details**. Start from `-Action Reset` unless noted. ☐ = Pass/Fail.

| ID | Screen | Preconditions | Exact actions | Expected visible result | ☐ |
|---|---|---|---|---|---|
| **UI-01** | Signal Tracker, default view | Backend + Frontend running on the acceptance DB; signed in | Sidebar → Insights → **Signal Tracker** | 7 KPI cards with values 12 / 4 / 1 / 2 / 0 / 2 / 2. Table lists **6** rows (Status Active): ELVA.TO, ACCB.TO, ACCS.TO, ACCP.TO (twice: Event and Recommendation), ACCN.TO (Legacy). Every row shows a category badge. | ☐ |
| **UI-02** | Category filter | UI-01 | Filters → **Category** = Technical Events; then Investment Recommendations; then Legacy; then All. For each also set **Status** = All to see history. | Technical Events: 7 rows (Status All), only Event badges. Investment Recommendations: 2 rows (ACCP.TO, ACCA.TO). Legacy: 3 rows (ACCL.TO, ACCM.TO, ACCN.TO). All/All: 12 rows. Back to defaults restores 6 rows ("Filters (active)" label disappears after **Reset filters**). | ☐ |
| **UI-03** | Bullish Technical Event | Category = Technical Events | Click the **ACCB.TO** row | **Signal details**: Category = *Technical Event*, Signal Type *Bullish Confirmation*, Confirmed session = date 3 days ago, Source *TechnicalAnalysis*, Role *Not Available*, Signal Price 21.40 CAD, **Technical evidence** block (Condition BullishConfirmation, previous NeutralConsolidating, reason, indicators RSI 58.2…). Performance shows Pending/Unavailable (no price history for test tickers; current price Unavailable). No "My action" or Priority-score sections. In the grid row: **My Action = N/A**, no **Record/Edit** and no **Dismiss** button. | ☐ |
| **UI-04** | Bearish Technical Event | same | Click the **ELVA.TO** row | Signal Type *Bearish / Trend Damage*, reason "Bearish moving-average stack (200 > 50 > Price)…", conflict text shown; badge *Event*, neutral tint (not red/green Buy/Sell colour); **no** EXIT/TRIM recommendation text; no Record/Dismiss. | ☐ |
| **UI-05** | Investment Recommendation | Category = Investment Recommendations, Status All | Open **ACCP.TO** (badge *Recommendation*) details; then in the grid click **Record** (dialog), choose a My Action, **Cancel**; open **ACCA.TO** | ACCP.TO: Category *Investment Recommendation*, Signal Type *Starter Entry*, Role Core, Final Action section with rationale "Entry-ready…", Record and Dismiss buttons present. ACCA.TO: My Action *Actioned*, Lifecycle *Acted*, linked-transaction verification line, **Edit** button. Use Cancel (or reset afterwards) so test data is not altered. | ☐ |
| **UI-06** | Same ticker, two categories | Ticker filter = `ACCP`, Status = All | Look at the 2 rows | One *Bullish Confirmation* **Event** row (My Action N/A, no Record/Dismiss) and one **Recommendation** row (My Action Pending, Record + Dismiss). Different categories, signal types and actions; both Active. | ☐ |
| **UI-07** | Legacy records | Category = Legacy, Status = All | Inspect ACCL.TO, ACCM.TO, ACCN.TO; open ACCL.TO details | Badge *Legacy*; original dates, prices (28.71 CAD), Score 78, My Action *Actioned*, note "Followed the score", linked transaction shown; no technical-event fields; nothing invented. | ☐ |
| **UI-08** | Create Position | Category = Technical Events | On ELVA.TO click **+ Position** (tooltip says it does not make the event a recommendation); then **Cancel**. Repeat on a Recommendation row (ACCP.TO). | Dialog **Add Stock to Portfolio** opens with the ticker pre-filled (ELVA.TO / ACCP.TO); nothing is saved before submit; after Cancel the row and counts are unchanged. | ☐ |
| **UI-09** | Lifecycle presentation | Status filter | Status = **Active** → ACCB, ELVA, ACCP(2), ACCS(bearish); **Revalidation Required** (Category Technical Events) → ACCR.TO; **Invalidated** → ACCI.TO and ACCS.TO (older bullish row); view ACCS.TO details | Active rows show an *Active* badge; ACCR.TO shows *Revalidation Required* (and is absent from Active); Invalidated rows show red *Invalidated* with reason ("Technical condition ended…", "Replaced by Bearish / Trend Damage") in details; ACCS bullish row's details reference its replacement. | ☐ |
| **UI-10** | KPI cards | Reset; reload page | Read the cards; click **Technical Events**; click it again; click **Entry / Add** | Technical Events = **4** (ACCR.TO, awaiting revalidation, is **not** counted); clicking filters to Category Technical Events/Active (4 rows), again clears. Entry / Add = **2** and Priority Candidate = **1**, Trim / Exit = **0**, Pending Review = **2**, Actioned = **2** — Technical Events add to none of them. | ☐ |
| **UI-11** | Export | Category = Technical Events, Status = All | Header **Export** → **Export to CSV** (then Excel) | File `signals-audit-<date>.csv`: existing columns in the original order, new last columns **Category** (= "Technical Event") and **Confirmed Session Date**; Legacy rows export `Legacy` and an empty confirmed date; My Action = `N/A` for events; only the filtered rows are exported. | ☐ |
| **UI-12** | Signal Effectiveness | — | Not available in the UI (`showEffectiveness = false`; I did not enable it) | **Automated/API verification only [AUTO]:** `Effectiveness_AggregatesPerRecordKind…` — separate groups per kind, Legacy separate, Technical Events show raw returns only (no direction-adjusted value, no success rate); overlap detection per kind. Mark N/A in the UI. | ☐ |
| **UI-13** | Watchlist | Backend on the copy of your data | Sidebar → **Watchlist** → open the **Technical Status** filter; compare a symbol before/after | #27 technical statuses unchanged and role-neutral; no Buy/Sell recommendation implied by a technical status; Priority Candidates widget on the Dashboard still loads. | ☐ |
| **UI-14** | Dashboard / Action Center | same | Sidebar → **Dashboard** → Action Center widget and Priority Candidates widget | Action Center lists only FINAL ACTION decisions from your data; none of the ELVA.TO/ACC* technical events appear; existing workflows (filters, drill-down to Signal Tracker with `?ticker=`) work. | ☐ |
| **UI-15** | 360px layout | DevTools → Toggle device toolbar → 360 × 780 | Open Signal Tracker; expand **Filters**; set Category; open a row; scroll sideways | Rows render as cards; Category filter usable; Event/Recommendation/Legacy badges readable; details open; Event card shows N/A and no Record/Dismiss; **no horizontal page overflow**. (Playwright already asserts this for the Event view at 360 px **[AUTO]**.) | ☐ |
| **UI-16** | Deterministic EOD processing | `-Action Reset`; Ticker filter = `ACCZ`, Status = All; refresh after each step | Run `-Action Replay -Session N` for N = 1…5 in order | **S1** no row (history baseline only); Technical Events card stays 4. **S2** 1 row *Bearish / Trend Damage*, Active, confirmed 2026-11-24; card 5; default view 7. **S3** still 1 row (validated, no duplicate). **S4** row becomes *Invalidated* ("Technical condition ended: now Neutral / Consolidating"); card 4; default view 6. **S5** a *second* row Active (confirmed 2026-11-27); first stays Invalidated; Status All = 2 rows; card 5. Re-running a session changes nothing. `-Action Reset` returns to the start. | ☐ |

## 15. Practical Signal Tracker user guide

- **Watchlist or Signal Tracker?** Use the **Watchlist** to see the *current* role-neutral technical condition of each stock. Use the **Signal Tracker** to review *what happened over time* and *what you were told to do*.
- **Technical Event:** an objective market event recorded when a stock *changes into* a confirmed technical condition (Bullish Confirmation or Bearish / Trend Damage). It does not depend on your Investment Role, holdings or allocation and is **not** advice.
- **Investment Recommendation:** an actionable FINAL ACTION decision (e.g. Starter Entry, Add, Trim, Exit) that already considers your role, allocation and risk.
- **Legacy:** a record from before the distinction existed. Its category is deliberately not guessed; its history, performance, My Action and links are intact.
- **Active:** the latest completed end-of-day evaluation still supports the record. **Revalidation Required:** the latest evaluation could not confirm it (stale or missing data, or the symbol is no longer monitored); it is kept as history, is not counted as current and is **not** treated as invalidated. **Invalidated:** the condition or recommendation genuinely ended or was replaced.
- **My Action:** use it only on Recommendations/Legacy to record what you decided (Actioned / Partial / Not Actioned) and link the real transaction. Technical Events show **N/A** — you do not accept or reject a market event.
- **Create Position (+ Position):** use it only to record a purchase you actually made; it opens a prefilled form and saves nothing until you submit. A Technical Event is context, never an automatic BUY.
- **Finding opportunities without mistaking them for BUY advice:** filter **Category = Technical Events** to see what changed technically, then check whether a **Recommendation** exists for the same ticker; only the Recommendation is an action to consider.
- **What needs attention today:** default view (Status Active) → rows with **Pending** My Action in Recommendations (Pending Review card), then new Technical Events (Technical Events card) for context; check **Revalidation Required** rows after a data problem.

## 16. Remaining deferred items and known limitations [DEFERRED]

- Support-breach / confirmed-reversal event types (no deterministic #27 status); technical event notifications; historical backfill; event age expiry; advanced effectiveness methodology; FINAL ACTION redesign (#24); holiday-aware `SnapDate` (D7); unused private Priority Candidate helpers in `SignalsAuditService`; existing intentional Playwright skips.
- **Separate defect (not caused by #28):** replaying EF migrations from an empty database fails at **`20260619000000_AddTransactionFields`** — *Microsoft.Data.SqlClient.SqlException 4902: Cannot find the object "OptionItems" because it does not exist or you do not have permissions.* Reproduce: `sqllocaldb create X -s`; create an empty database; `dotnet ef database update --connection "Server=(localdb)\X;Database=Empty;Trusted_Connection=True;TrustServerCertificate=True"` from `backend/PortfolioManager.Api`. Existing databases (created from the SQL scripts / restored backups) are unaffected. Not repaired; existing migration files untouched.
- A `CaptureFailed` EOD run is not retried by the Awaiting-Data retry (only the partial-evaluation step is); the failed producer re-derives on the next complete EOD pass.
- Acceptance UI execution, and any run of the producer on real EOD data, are not performed.

## 17. Deployment prerequisites [DEPLOY]

1. Full backup of the production database.
2. Rehearse the EF or SQL migration on a restored copy of the *current* production database (row counts/checksums of `SignalAuditEvents`; indexes; migration history).
3. Choose one deployment method: `28_AddRecordKindAndTechnicalStatusHistory.sql` (records the history row) **or** the EF migration — never both manually.
4. Rollback method: `28_Rollback_…sql` only (EF `Down` loses data once events exist), followed if needed by re-apply + `28_Restore_…sql`.
5. After deploy: run one real EOD (expect baseline: history rows, no events), a second EOD (expect events only on real transitions); confirm EOD run status.

## 18. Final Git branch and working-tree status

- Branch `feature/pm-028-signal-tracker-category`, HEAD `88240dc` (unchanged); index clean; **all changes uncommitted**.
- About 33 modified tracked files; untracked new files: migration (2), `TechnicalEventProducer.cs`, `SignalCaptureCoordinator.cs`, test files (3), SQL scripts (add, restore, rollback, acceptance seed), `scripts/pm028-acceptance.ps1`, and this report. Generated `test-results/` was removed; the temporary baseline worktree and scratch databases were removed. The private LocalDB instance `PM028Iso` with the `PM028Acceptance` database remains for the owner (`-Action Drop` removes it).
- Changes are limited to the approved scope; no CI configuration, no existing migration files and no live database were touched.

## 19. Final development readiness

**GO (development complete).** All D11–D16 items are resolved or documented; automated suites are green; isolated-database migration, rollback and restoration are verified; no unresolved P0/P1 defect attributable to #28 remains.

## 20. Recommendation for backlog #28 closure

Accept #28 as **development-complete** and close it after: (1) owner execution of the UI-01…UI-16 checklist against the acceptance environment **[OWNER]**, and (2) database deployment and live EOD observation, tracked separately **[DEPLOY]**. The unrelated OptionItems migration defect should be filed as its own backlog item.
