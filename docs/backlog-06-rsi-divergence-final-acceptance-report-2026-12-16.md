# Backlog #6 (PM-006) - RSI Divergence: Final Combined Implementation - Acceptance Report

**Date:** 2026-12-16 | **Branch:** `feature/pm-006-rsi-divergence` (from `develop` @ `e233bde`, PR #97) | **Policy:** `RSI-DIV-1` (experimental, parameters unchanged)
**Status:** Implementation complete and verified in isolated environments. **Publication is OFF by default and has not been enabled anywhere. Backlog #6 is NOT marked complete - it awaits the owner's acceptance of this report.**
**Git:** nothing staged, committed, pushed, merged, rebased, reset, stashed or cleaned. All changes are unstaged working-tree changes.

---

## 0. Executive summary

- RSI-DIV-1 divergences now exist end to end as **Technical Events** (Advisory, non-actionable) behind a single switch, `RsiDivergence:PublishEnabled` (default **false**). With it off there are **zero RSI divergence database reads or writes** (proven by a command-counting test) and every UI element is hidden.
- **Producer ownership is fixed**: the existing `TECH-STATUS-1` producer previously loaded *every* Technical Event for a symbol and would have closed unfamiliar ones ("Technical condition ended"). It is now scoped to its own two types; the new RSI producer is scoped to `TE:RSI_*_DIVERGENCE`. Neither can touch the other's rows. Proven in unit tests (SQLite, real unique indexes) and on a SQL Server catalog restored from the verified backup.
- The existing `SignalAuditEvents` schema is **sufficient: no new table, no migration** (0 pending EF migrations on the restored catalog).
- UI: Signal Tracker (labels + evidence in details), Trading Opportunities (optional hidden-by-default column + details section), Watchlist and Portfolio (evidence chip in the existing technical cell). Dashboard integration is **documented, not built** (would require redesign).
- No trading decision changed: FINAL ACTION, Candidate Action, scores, Setup Quality, stops, Portfolio Fit and PM-029 (still OFF) are untouched; Final Action output was proven identical with publication on and off.
- Full regression: backend **1,789 passed / 7 skipped / 0 failed**, Angular **838 passed**, Playwright **1,169 passed / 191 skipped / 0 failed**.

---

## 1. Verified backups (taken BEFORE any change in this phase)

| Item | Result |
|---|---|
| Previous backups accessible | `2026-12-16_0647_PR97_...` and `2026-12-16_1017_PR97_...` both still contain their `.bak` files |
| New checkpoint (existing `Backup-Phase.ps1`) | `D:\BACKUP CODE AND DATABASE - PHASES\2026-12-16_1103_PR97_pm006-final-phase_pre-persistence-ui\` |
| Database full backup | `database\PortfolioManagerLocal_FULL.bak`, `CHECKSUM` ok, `RESTORE VERIFYONLY` "backup set is valid" |
| Database **COPY_ONLY** backup (required by the prompt) | `database\PortfolioManagerLocal_COPYONLY.bak`, 102,621,184 bytes, `BACKUP ... WITH COPY_ONLY, CHECKSUM` ok, `RESTORE VERIFYONLY ... WITH CHECKSUM` valid |
| Source | `code\` copy including untracked files (confirmed `RsiDivergenceShadowRunner.cs` present), `code\PORTFOLIO-MANAGER.gitbundle` (`git bundle verify`: okay) |
| Git state | `system\initial-unstaged.diff`, `initial-staged.diff` (empty: nothing was staged), `git-status.txt`, `git-commit.txt` |
| Secrets / scheduled tasks / power / config | captured by the script (`secrets\` is clear text: keep local, never upload) |
| Checksums / README / restore scripts | `CHECKSUMS.sha256`, `README.md`, `ISSUES-RESOLVED.txt`, `restore\` |
| Pre-flight | branch `feature/pm-006-rsi-divergence`, HEAD `e233bde`, 18 pre-existing uncommitted entries (earlier phases), 0 staged |

---

## 2. Preserved behaviour (what was NOT changed)

- Legacy `RsiScannerService.DetectRsiDivergence` and the `RsiScanResult.RsiDivergence` field: unchanged (two `private`->`internal` modifiers from an earlier phase only). `RsiDivergenceDetector` is a separate engine.
- RSI-DIV-1 parameters unchanged: 3 bars each side, 5-60 session separation, >=1% price difference, >=3 RSI points, 40/60 zone filter **OFF**, 20 completed-session expiry, structural invalidation = a later **close** beyond the second pivot, no tuning, no reinterpretation of history.
- Dates stay separate everywhere: pivot occurrence (`Pivot1/2`), confirmation (`ConfirmedSessionDate` = `SignalDate`), real capture (`CapturedAtUtc`), structural end (`EpisodeEndedDate`), processing of the end (`StatusChangedAtUtc`).
- Not touched: FINAL ACTION, Candidate Action, Swing/Strategic scores, Setup Quality, stops, Portfolio Fit and sector limits, intraday downgrade rules, existing Signal Tracker records, EOD schedule and notification behaviour. `Opportunities:SwingStructuralStop:Enabled` is not referenced (PM-029 stays OFF). No `appsettings*.json` change.

---

## 3. Technical Event producer ownership (mandatory fix)

**Audit result.** Producers of `SignalAuditEvents`:

| Producer | Rows it manages | Before | After |
|---|---|---|---|
| `SignalsAuditService` (recommendations) | `FA:*` and `PRIORITY_CANDIDATE` only (filters by type prefix/key) | already type-scoped | unchanged |
| `TechnicalEventProducer` (TECH-STATUS-1) | `TE:BULLISH_CONFIRMATION`, `TE:BEARISH_TREND_DAMAGE` | loaded **all** `RecordKind=TechnicalEvent` rows for the user and closed any open row of the symbol that was not the current status's type | query scoped to its own two type keys; its duplicate-detach clause also scoped |
| `RsiDivergenceEventProducer` (RSI-DIV-1, new) | `TE:RSI_BULLISH_DIVERGENCE`, `TE:RSI_BEARISH_DIVERGENCE` | n/a | loads/changes only those types |

Mechanism (existing metadata, no schema change): `SignalTypeCatalog.IsTechStatusType(key)` / `IsRsiDivergenceType(key)`, plus rule-version constants `TECH-STATUS-1` / `RSI-DIV-1`. Recommendation lifecycle logic is not changed. Existing uniqueness and open-episode constraints are preserved.

**Proof (deterministic tests, `RsiDivergencePersistenceTests`):**
- `Tech_status_producer_ignores_rsi_events_when_they_are_the_only_open_events_for_the_symbol` - an open RSI event survives three TECH-STATUS-1 passes whose status is "Neutral" (the case that would have closed it before the fix).
- `Tech_status_producer_never_closes_rsi_divergence_events_and_both_run_on_the_same_symbol_and_session` - both producers create their own row for the same symbol and session; repeated runs of both create nothing new and leave both Active.
- `Rsi_producer_invalidation_and_expiry_never_touch_tech_status_events` - 26 daily RSI runs ending in Expired leave a TECH-STATUS-1 Active row untouched.
- The same coexistence and repeated-run check ran on SQL Server in the scratch catalog (step [10] in section 9).

---

## 4. Persistence design (`SignalAuditEvents`, no new table, no migration)

| Column | RSI-DIV-1 value |
|---|---|
| `SignalType` | `TE:RSI_BULLISH_DIVERGENCE` / `TE:RSI_BEARISH_DIVERGENCE` (registered in `SignalTypeCatalog.TechnicalEvents` and `All`; labels "RSI Bullish Divergence" / "RSI Bearish Divergence") |
| `RecordKind` / `SignalCategory` | `TechnicalEvent` / `Advisory` (never Entry or TrimExit) |
| `Direction` | `Buy` (bullish) / `Sell` (bearish) = **objective technical direction only**, consistent with the existing `TE:` types; analytics treat Technical Events as Neutral; no actionable controls; explicit note stored in the context |
| `Source` / `Origin` / `MyAction` | `TechnicalAnalysis` / `Live` (never `Backfill`) / `N/A` |
| `Symbol`, `AnalysisSymbol`, `Currency` | listing, same listing (CDRs excluded), analysis currency |
| `SignalDate` = `ConfirmedSessionDate` | confirmation session |
| `SignalPrice` / `BasisClose` | close of the confirmation session |
| `CapturedAtUtc` | real processing time (never moved earlier) |
| `RuleVersion` | `RSI-DIV-1` |
| `EpisodeKey` | `RSI-DIV-1\|SYMBOL\|Bullish\|<pivot1 yyyyMMdd>\|<pivot2 yyyyMMdd>` (< 120 chars; unique per user) |
| `Status` / `StatusReason` | Active -> Invalidated ("Close beyond the second pivot") or Expired ("20 completed sessions after confirmation") |
| `EpisodeEndedDate` | **structural** end session |
| `StatusChangedAtUtc` | real time the end was processed |
| `LastValidatedAtUtc` | updated each successful EOD revalidation |
| `ContextJson` | policy, pivot1/pivot2 (date, close, RSI), separation, price/RSI difference, zone flag, confirmation delay, `captureTiming` (`SameSession`/`LateCapture`), `captureLagSessions`, `technicalDirection`, `isActionable=false`, evidence health, reason code `RSI_DIVERGENCE_CONFIRMED`, note |
| First-publication baseline | existing `UserPreferences` row, key `rsiDivergence.publishBaseline` (written only when publication is enabled) |

**Constraints satisfied (verified on SQL Server):** unique `(UserId, EpisodeKey)` = idempotency; filtered unique index `(UserId, Symbol, SignalType, Source) WHERE EpisodeEndedDate IS NULL` = one open episode per symbol and type, so **one open bullish and one open bearish may coexist**; terminal episodes never reopen; no look-ahead (events exist only from the confirmation session); a newer same-direction divergence would end an older open one via `SupersededByEventId` (cannot occur with the close-based rule, defensive code retained).

**Lifecycle rules implemented** (`RsiDivergenceEventProducer`): create only when `ConfirmedSessionDate >= baseline`; a late capture keeps the confirmation date and records the real capture time and lag; invalidation only after confirmation; expiry = 20 **completed trading sessions** after confirmation; the structural end date is stored separately from the processing time; unavailable or unevaluated listings change nothing; a wide look-back (250 sessions) lets a late run still end an open episode; divergences confirmed before the first publication session are never back-filled; no new statuses ("Failed", "Reversed after move") were introduced.

---

## 5. Feature flags and defaults

| Key (section `RsiDivergence`) | Default | Effect |
|---|---|---|
| `PublishEnabled` | **false** | Persists RSI-DIV-1 Technical Events at EOD and enables the evidence endpoint/UI. With false: no RSI DB reads/writes, endpoint returns `enabled:false` with no items, UI hides all divergence elements. |
| `ShadowEnabled` | **false** | Independent file-only shadow report (earlier phase, intact). |
| `OutputDirectory`, `RetentionFiles` (40), `MaxReportBytes` (512 KB), `MaxLedgerEvents` (5,000), `TerminalRetentionDays` (120) | as listed | Shadow file bounds. |

Neither flag was enabled for `PortfolioManagerLocal` or the scheduled EOD task. Binding was proven by test (`RsiDivergence:PublishEnabled=true` via configuration/environment variable `RsiDivergence__PublishEnabled`).

**Can the whole feature be enabled by one controlled configuration change, with no further source edits? Yes** (not performed): set `RsiDivergence__PublishEnabled=true` (environment variable or `appsettings` key `RsiDivergence:PublishEnabled`) for the API process that hosts the EOD run and restart it. No schema change is needed (0 pending migrations), the types are already registered, the EOD hook, evidence endpoint and UI are already shipped dark, and the first enabled EOD run records its own baseline so nothing historical is fabricated. Prerequisites outside configuration: the built frontend and API containing this change must be deployed, and the owner should keep `ShadowEnabled` off unless observation files are wanted.

---

## 6. EOD architecture and example records

```
EOD run (unchanged) -> FinalActionService.ComputeAsync(fresh) -> scans (RsiScannerService, 1 chart request per symbol, unchanged)
     -> SignalCaptureCoordinator (recommendations + TECH-STATUS-1, unchanged)
     -> RunDivergenceShadowStepAsync   (flag ShadowEnabled; file-only)            [own try/catch]
     -> RunDivergencePublishStepAsync  (flag PublishEnabled; RSI events only)     [own try/catch]
          cached evaluation only (TryGetCachedEvaluation): no rescan, no provider call
```
Failures are logged and swallowed (cancellation propagates like other steps); a failed publication detaches only its own pending rows. No email or notification path exists for divergence.

**Example Signal Tracker records** (real scanner data, 16 portfolio symbols, isolated scratch catalog restored from the verified backup; publication baseline seeded to 2025-11-17 for demonstration so already-confirmed divergences appear as late captures; this was the scratch catalog, not live data):

| Symbol | Type | Status | Confirmed | Structural end | EpisodeKey |
|---|---|---|---|---|---|
| CP.TO | `TE:RSI_BEARISH_DIVERGENCE` | Active | 2026-12-08 | - | `RSI-DIV-1\|CP.TO\|Bearish\|20261116\|20261203` |
| CABA | `TE:RSI_BULLISH_DIVERGENCE` | Invalidated | 2026-11-10 | 2026-11-16 | `RSI-DIV-1\|CABA\|Bullish\|20261026\|20261105` |
| BEP-UN.TO | `TE:RSI_BULLISH_DIVERGENCE` | Expired | 2026-10-01 | 2026-10-30 | `RSI-DIV-1\|BEP-UN.TO\|Bullish\|20260915\|20260928` |
| ATD.TO | `TE:RSI_BULLISH_DIVERGENCE` | Invalidated | 2026-09-28 | 2026-09-29 | `RSI-DIV-1\|ATD.TO\|Bullish\|20260909\|20260923` |

11 events in total (all RSI types, 0 recommendations written), each with `CapturedAtUtc` = the real run time (2026-12-16) and `captureTiming = LateCapture`, confirmation dates unchanged. CP.TO context: pivot1 2026-11-16 (close 135.40, RSI 69.5), pivot2 2026-12-03 (close 136.86, RSI 66.1), separation 13 sessions, +1.08% price, -3.42 RSI points, 3-session confirmation delay.

---

## 7. UI implementation summary (existing Angular Material controls; no new page, no new panel)

One shared backend contract (`RsiDivergenceEvidenceDto`, `GET /api/rsi-divergence/evidence?symbols=`; roles Admin/Trader) feeds every consumer; **nothing is calculated in Angular**. Status values: Bullish Divergence, Bearish Divergence, Awaiting Confirmation, Invalidated, Expired, Unavailable, No Divergence; fields include direction, confirmation session, pivot dates/closes/RSI, end session and reason, capture/validation times, rule version, evidence health (Fresh/Stale/Unknown), `isActionable=false`, `kind=TechnicalEvent`.

| Surface | Implementation |
|---|---|
| Signal Tracker | RSI events appear under **Technical Events** through the existing PM-028 model: type label, "Event" kind badge, My Action N/A, no Record/Dismiss controls, never in "Investment Recommendations", sorting/filtering/CSV/pagination unchanged. The details dialog gets an "RSI divergence evidence" block: technical direction, confirmation session, status, rule version, both pivots with RSI, separation, price/RSI difference, capture timing (same session vs late capture with lag), evidence health, and the invalidation/expiry explanation. Pivot prices follow demo-mode masking. |
| Trading Opportunities | Backend DTO `OpportunityRowDto.RsiDivergence` attached at **read time** (never stored in snapshots, never scored). Optional grid column "RSI Divergence" (grid registry, **hidden by default**, sortable, exportable with confirmed session and health) + a details-panel section showing every state, confirmation session, pivots, health, rule version and a "technical event, not a recommendation" note. Scores, Candidate Action, Holding Action untouched (asserted). |
| Watchlist | Chip beside the existing Technical Status cell (shown for confirmed/awaiting/invalidated/expired; No Divergence and Unavailable are hidden here). |
| Portfolio | Chip in the existing Momentum Shift cell; stops, Risk Review and protective actions untouched. |
| Dashboard | **Not integrated** (documented follow-up): no existing technical-intelligence component can show per-symbol divergence without a redesign. |
| Shared | `RsiDivergenceStore` (NgRx signalStore; asks again only when the symbol set changes; remembers "feature off"), `RsiDivergenceApiService`, `RsiDivergenceChipComponent` (outline pill, keyboard-focusable, `role="note"`, tooltip with evidence, demo-mode masking, stale flag). |

Known UI limits: the Watchlist and Portfolio **mobile card views** do not show the chip (those cards do not show Technical Status either); tablet/desktop tables, Signal Tracker and Trading Opportunities (grid/panel) work on 360 px handsets, tablet and desktop (Playwright projects `mobile-s21`, `mobile-s23`, `tablet`, `desktop-chrome`). With the feature off the Trading Opportunities details section is not rendered at all; only if a user manually switches on the (hidden-by-default) "RSI Divergence" column does it show a "—" placeholder.

---

## 8. CDRs and unsupported listings

Unchanged rule: any listing flagged `UsesUnderlyingSecurity`, in the mapping table, a wrapper by name, or whose analysis symbol differs from its listing is **Unavailable ("UnderlyingMappingNotApproved")**: no events, no substitution of the USD underlying, no cross-currency price comparison. Real-data run: BOFA.TO and BRK.TO unavailable; the earlier portfolio replay marked 8 mapped CDRs unavailable. Cboe Canada `.NE` receipts return a single bar from Yahoo (`InsufficientHistory`). The evidence endpoint reports these as Unavailable with a plain-language reason. **No CDR mapping implementation was done.** Separate proposal (needs approval): approved mapping provenance only from persisted reference mappings with who/when/evidence; keep CDR (CAD) and underlying (USD) evidence as two labelled sets, never presenting underlying pivots as CDR prices; compare percentage moves only; require adjusted closes, split/ratio and FX-hedge reconciliation, and fall back to Unavailable on any mismatch.

---

## 9. Database verification (isolated scratch catalog)

- Scratch catalog `PortfolioManager_RsiDivTest_20261216-115041` was **restored from the verified COPY_ONLY backup** and its identity confirmed by the server (`SELECT DB_NAME()`), catalog prefix and an approved-name guard (never `PortfolioManagerLocal`). It was **dropped after verification** (confirmed: no `PortfolioManager_RsiDivTest_*` catalogs remain and the data file is gone; an earlier scratch catalog from the same run was dropped likewise).
- Opt-in test `RsiDivergenceScratchSqlTests` (skipped unless `PM_RSI_SCRATCH_SQL_TESTS=1`, with connection/approved-name variables) passed; output saved to `artifacts\rsi-divergence\scratch-sql-verification.txt`:

| # | Check | Result |
|---|---|---|
| 1 | Scratch identity | connected catalog = scratch name, not `PortfolioManagerLocal` |
| 2 | Schema sufficiency | 0 pending EF migrations; no migration applied |
| 3 | Indexes | filtered open-identity unique index (`... WHERE EpisodeEndedDate IS NULL`) and `(UserId, EpisodeKey)` unique index present |
| 4 | Baseline fingerprint | counts + `CHECKSUM_AGG` for SignalAuditEvents (153), UserPreferences, TechnicalStatusHistories, PortfolioItems, WatchlistItems |
| 5 | `PublishEnabled=false` | fingerprints identical before/after: **zero writes** |
| 6 | Create + duplicate EOD runs | 1 event created, duplicate runs create 0 |
| 7 | Expiry on a late run | structural end = 20th completed session after confirmation; processing time recorded separately |
| 8 | Terminal episodes | never reopened or duplicated |
| 9 | Structural invalidation | ended after confirmation, reason "Close beyond the second pivot" |
| 10 | Cross-producer | TECH-STATUS-1 and RSI-DIV-1 events coexist for one symbol/session; repeated runs of both leave both Active and unique |
| 11 | One open bullish + one open bearish | accepted |
| 12 | Second open episode of the same type / duplicate EpisodeKey | both rejected by SQL Server unique indexes |
| 13 | Late capture | confirmation date unchanged; capture time = real run time (4 sessions later) |
| 14 | Application restart | all pooled connections dropped; 8 stored events read back identically; evidence status resolved |
| 15 | Existing data | fingerprint of every pre-existing row unchanged; only synthetic users' rows added; 0 RSI rows for real users |

- **Live database check:** `PortfolioManagerLocal` unchanged throughout (153 SignalAuditEvents, 0 `TE:RSI%` rows, 0 `rsiDivergence%` preferences, no synthetic users). No migration was applied anywhere. The three scheduled tasks are unchanged.

---

## 10. EOD runtime and Yahoo-request overhead

Measured with real scanner data (16 portfolio symbols, own in-memory Final Action service, scratch SQL Server for publication):

| Item | Result |
|---|---|
| Provider (Yahoo) requests for the scans | 16 (1 chart request per symbol) - identical with the feature on or off |
| **Provider requests added by shadow or publication** | **0** (also 0 additional scanner calls) |
| Shadow step, flag off / on | about 0.7-1.1 ms / 54-77 ms (16 listings, includes file I/O) |
| Publication step, flag off | 0.6 ms (returns before any cache or DB access) |
| Publication, first run (11 inserts + baseline row, SQL Server round trips, JIT) | about 234 ms |
| Publication, repeat runs (1 validated, 10 duplicates, 0 writes of evidence) | 21 ms and 9 ms |
| Detector per listing | about 0.3 ms mean |
| Extra database writes with flag off | 0 |
| Final Action snapshot | byte-identical before/after (asserted in tests and in the real run) |

Estimate (not measured): for about 200 watchlist+portfolio symbols the CPU cost is roughly 60 ms plus three SQL round trips per EOD pass. The scan data is reused from memory (`RsiScanResult.DailyCloseHistory`, `[JsonIgnore]`, about 500 date/close pairs per scan while the result lives).

---

## 11. Regression results (baseline vs final)

| Suite | Baseline (before this phase) | Final | Regression |
|---|---|---|---|
| Backend `dotnet test` | 1,729 passed, 6 skipped | **1,789 passed, 7 skipped, 0 failed** (+60 new; the 7th skip is the opt-in scratch-SQL test, which passed when run) | No |
| Angular unit (`ng test`) | 815 passed | **838 passed** (+23), 0 failed | No |
| Angular production build | OK | OK | No |
| Playwright (4 device projects) | 1,144 passed, 186 skipped, 2 failed (pre-existing tablet failures, load-dependent) | **1,169 passed, 191 skipped, 0 failed** (includes 24 new passes and 4 new intentional phone skips) | No |

Notes: the two tablet scanner-table failures from the earlier baseline are load-dependent and did not recur in this run (they previously passed in isolation 4 times). After the last small UI fix (details section hidden entirely when the feature is off) the Angular unit suite (838 passed), the production build and the affected Playwright suites (`rsi-divergence` + `trading-opportunities`, all four device projects: 96 passed, 8 skipped, 0 failed) were re-run and are green; the full-suite Playwright and full backend runs above preceded only that cosmetic template change and the final two backend tests. FINAL ACTION, Candidate Action, sector-limit, Setup Quality, PM-029-OFF, Signal Tracker, analytics/attribution and EOD tests are part of the backend suite and pass unchanged. No existing test expectation was altered; the only edits to existing specs are (a) one mock `demoStyle` signal added to the details-panel spec's DemoModeStore stub and (b) one catalog assertion in my own shadow test, updated because the types are now registered.

**New automated coverage:** detector (14), shadow producer (12), EOD shadow step and Technical Event semantics (14), persistence/ownership/evidence (20, including config binding and "publication leaves the Final Action evaluation, recommendations and scanner untouched"), scratch SQL (1, opt-in), Angular store/model/chip/panel/column (23), Playwright (7 scenarios x 4 projects: default OFF; Technical Events not recommendations; details evidence for active/invalidated/expired/late capture; every Opportunities state incl. unavailable CDR and no-divergence with scores/actions untouched; Watchlist and Portfolio chips).

---

## 12. Source files changed (all unstaged)

**Modified (28):** `ScannerModels.cs`, `SignalAuditModels.cs`, `PortfolioManager.Api.csproj`, `Program.cs`, `EodAutomationOrchestratorService.cs`, `FinalActionService.cs` (read-only `TryGetCachedEvaluation`), `OpportunityDtos.cs`, `OpportunityService.cs`, `RsiScannerService.cs`, `TechnicalEventProducer.cs`; frontend: `portfolio.models.ts`, `opportunities.models.ts`, `grid-registry.ts`, Portfolio page (ts/html), Signal Tracker details dialog (ts/html), Trading Opportunities grid (ts/html), logic, details panel (ts/html/spec), Watchlist page (ts/html/scss); e2e `signals-audit.ts`, `mock-api.ts`.
**New backend:** `RsiDivergenceDetector.cs`, `RsiDivergenceShadow.cs`, `RsiDivergenceShadowRunner.cs`, `RsiDivergenceEvaluationPlan.cs`, `RsiDivergenceEventProducer.cs`, `RsiDivergenceEvidenceService.cs`, `RsiDivergenceController.cs`; tests `RsiDivergenceDetectorTests`, `RsiDivergenceShadowTests`, `RsiDivergenceEodShadowTests`, `RsiDivergencePersistenceTests`, `RsiDivergenceScratchSqlTests`.
**New frontend:** `rsi-divergence.models.ts` (+spec), `rsi-divergence-api.service.ts`, `rsi-divergence.store.ts` (+spec), `shared/rsi-divergence-chip/` (ts/html/scss/spec), `opportunities-rsi-divergence.spec.ts`; e2e `fixtures/rsi-divergence.ts`, `rsi-divergence.spec.ts`.
**Scripts / docs:** `scripts/rsi-divergence/`, `scripts/rsi-divergence-shadow/` (read-only harnesses incl. `eod-run`), five `docs/backlog-06-*.md` reports (this file included). Generated evidence (git-ignored): `artifacts/rsi-divergence/*` (validation, shadow runs, scratch SQL output).

Key modification detail: `OpportunityService` gained an optional trailing constructor parameter (`IRsiDivergenceEvidenceService? divergence = null`) and `EodAutomationOrchestratorService` two optional trailing parameters; both stay constructible exactly as before.

---

## 13. Unresolved risks and policy questions

1. **Invalidation label.** 64-67% of signals end "Invalidated"; 55% of those first moved >=5% in the signal's direction (round trip) - the label mixes quick failure with reversal. No change made; the owner may later want a split (explicitly out of scope now).
2. **Frequency.** About 1.1 signals per symbol-year (185 per year across 165 symbols). Start with the portfolio+watchlist scope that publication uses and review the Technical Events volume after the observation period before wider rollout.
3. **Legacy vs RSI-DIV-1 differ by design** (legacy: extreme-RSI, >=20-bar swings; RSI-DIV-1: mostly 5-19 bar, any zone). Both are shown under different labels; legacy was not touched.
4. **Evidence for non-monitored symbols.** TSX 60-only opportunities (not in watchlist/portfolio) have no stored events; they read "No Divergence" with health "Unknown". Extending monitoring to them is a follow-up.
5. **Provider window.** Yahoo returns a 2-year window; RSI warm-up can shift tiny RSI values when the window slides (no effect on pivot order observed).
6. **File ledger / shadow** (earlier phase) remains independent and optional.
7. **Not built:** Dashboard integration, mobile card chips for Watchlist/Portfolio, CDR mapping, historical back-fill, notifications/emails.
8. Policy decisions still open: CDR evidence-mapping design; whether to extend publication to the TSX 60 opportunity universe; a post-observation review of the 5-60 spacing and 1% rules.

**Suggested observation plan after acceptance (not performed):** run with `PublishEnabled=true` on a scratch or test instance for 15-20 completed sessions; review events per symbol/week, bullish/bearish balance, status mix and invalidation timing, late captures (should be 0 once daily), idempotency/open-identity diagnostics (must stay 0), Unavailable reasons, runtime and provider-request count (must stay 0 added), and agreement with the legacy detector, before enabling on the production EOD task.

---

## 14. Exact Git working-tree status

Branch `feature/pm-006-rsi-divergence`; **0 files staged**; no commits, nothing pushed or merged; production EOD task, schedule, configuration and live database untouched.

```
 M backend/PortfolioManager.Api/Models/ScannerModels.cs
 M backend/PortfolioManager.Api/Models/SignalAuditModels.cs
 M backend/PortfolioManager.Api/PortfolioManager.Api.csproj
 M backend/PortfolioManager.Api/Program.cs
 M backend/PortfolioManager.Api/Services/EodAutomationOrchestratorService.cs
 M backend/PortfolioManager.Api/Services/FinalAction/FinalActionService.cs
 M backend/PortfolioManager.Api/Services/Opportunities/OpportunityDtos.cs
 M backend/PortfolioManager.Api/Services/Opportunities/OpportunityService.cs
 M backend/PortfolioManager.Api/Services/RsiScannerService.cs
 M backend/PortfolioManager.Api/Services/TechnicalEventProducer.cs
 M frontend/portfolio-manager-ui/e2e/fixtures/signals-audit.ts
 M frontend/portfolio-manager-ui/e2e/support/mock-api.ts
 M frontend/portfolio-manager-ui/src/app/core/models/opportunities.models.ts
 M frontend/portfolio-manager-ui/src/app/core/models/portfolio.models.ts
 M frontend/portfolio-manager-ui/src/app/core/store/grid-registry.ts
 M frontend/portfolio-manager-ui/src/app/features/portfolio/portfolio-page.component.{html,ts}
 M frontend/portfolio-manager-ui/src/app/features/signal-tracker/signal-details-dialog.component.{html,ts}
 M frontend/portfolio-manager-ui/src/app/features/trading-opportunities/opportunities-grid.component.{html,ts}
 M frontend/portfolio-manager-ui/src/app/features/trading-opportunities/opportunities-logic.ts
 M frontend/portfolio-manager-ui/src/app/features/trading-opportunities/opportunity-details-panel.component.{html,spec.ts,ts}
 M frontend/portfolio-manager-ui/src/app/features/watchlist-page/watchlist-page.component.{html,scss,ts}
?? backend/PortfolioManager.Api/Controllers/RsiDivergenceController.cs
?? backend/PortfolioManager.Api/Services/RsiDivergence{Detector,EvaluationPlan,EventProducer,EvidenceService,Shadow,ShadowRunner}.cs
?? backend/PortfolioManager.Tests/RsiDivergence{Detector,EodShadow,Persistence,ScratchSql,Shadow}Tests.cs
?? frontend/portfolio-manager-ui/e2e/fixtures/rsi-divergence.ts
?? frontend/portfolio-manager-ui/e2e/rsi-divergence.spec.ts
?? frontend/portfolio-manager-ui/src/app/core/models/rsi-divergence.models{,.spec}.ts
?? frontend/portfolio-manager-ui/src/app/core/services/rsi-divergence-api.service.ts
?? frontend/portfolio-manager-ui/src/app/core/store/rsi-divergence.store{,.spec}.ts
?? frontend/portfolio-manager-ui/src/app/features/trading-opportunities/opportunities-rsi-divergence.spec.ts
?? frontend/portfolio-manager-ui/src/app/shared/rsi-divergence-chip/
?? docs/backlog-06-rsi-divergence-{audit,eod-shadow,phase-abcd,validation}-report-2026-12-16.md  (+ this report)
?? scripts/rsi-divergence/
?? scripts/rsi-divergence-shadow/
```

**Backlog #6 is not marked complete. Awaiting the owner's review and acceptance of this report.**
