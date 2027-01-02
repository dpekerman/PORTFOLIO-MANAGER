# Backlog #6 (PM-006) - RSI-DIV-1 EOD Shadow Integration and Technical Event Readiness

Date: 2026-12-16 | Branch: `feature/pm-006-rsi-divergence` | Policy `RSI-DIV-1` (parameters, 40/60 filter OFF, structural invalidation and 20-session expiry all unchanged)
Status: **Shadow hook implemented, default OFF, file-only. Nothing published or persisted. Stopped for acceptance. Backlog #6 is NOT complete.**

## 0. Safeguards and backup
- Verified backup `2026-12-16_0647_PR97_...` still accessible (database `.bak` present). Because the working tree had changed, a **new** verified backup was taken: `D:\BACKUP CODE AND DATABASE - PHASES\2026-12-16_1017_PR97_pm006-rsi-divergence-wip_pre-eod-shadow\` (database 102,621,184 bytes with `CHECKSUM` + `RESTORE VERIFYONLY` valid, code copy including the new untracked files, unstaged diff, checksums). `secrets\` there is clear text: keep local.
- No `git add`, commit, push, merge, rebase, reset, stash or clean. No deployment, migration, notification, live-database write or change to the production EOD task/schedule. The shadow flag was only enabled in an isolated test run (own in-memory database and a test output folder).

## 1. EOD integration architecture
```
EOD run (existing) -> FinalActionService.ComputeAsync(fresh)  -> scans (RsiScannerService, 1 chart request/symbol, unchanged)
                         |                                         \-> RsiScanResult.DailyCloseHistory (in-process, [JsonIgnore], built from candles already fetched)
                         v
              SignalCaptureCoordinator (existing, unchanged)
                         v
   RunDivergenceShadowStepAsync  (new, own try/catch, after capture)
        if RsiDivergence:ShadowEnabled == false  -> return immediately (no cache read, no I/O)
        else finalActions.TryGetCachedEvaluation(owner)   (cache read only; never scans)
             -> RsiDivergenceShadowRunner -> RsiDivergenceShadow.Evaluate (RSI-DIV-1 detector) -> in-memory ledger
             -> local files only: artifacts\rsi-divergence-shadow\{baseline.json, ledger.json, rsi-divergence-shadow-<session>.json}
```
- Scope: open portfolio holdings. No separate scheduler, no extra provider request, no database/table/migration, no email.
- A shadow exception returns `Skipped("Failed")` and is logged; only cancellation propagates (same as other EOD steps). A missing cache entry skips the step instead of rescanning. Incomplete EOD evaluations (`IsEvaluationComplete` false) do not advance the shadow.
- Reused existing pieces: scanner candles and RSI series, `TradingCalendar`, the EOD evaluation bundle, `RsiDivergenceDetector` (separate from the legacy `DetectRsiDivergence`, which is untouched).

## 2. Changed files (all unstaged)
| File | Change |
|---|---|
| `Services/RsiDivergenceDetector.cs` | New (earlier phase). |
| `Services/RsiDivergenceShadow.cs` | New. Proposed-event contract, `Evaluate`, in-memory `RsiDivergenceShadowLedger` (state export/restore, pruning). |
| `Services/RsiDivergenceShadowRunner.cs` | **New this phase.** Options, runner interface, file output, baseline, retention, size cap. |
| `Services/EodAutomationOrchestratorService.cs` | Optional trailing constructor parameter `IRsiDivergenceShadowRunner? divergenceShadow = null`; one call after signal capture; new static `RunDivergenceShadowStepAsync`. |
| `Services/FinalAction/FinalActionService.cs` | Read-only accessor `TryGetCachedEvaluation` (interface default returns null). **No decision logic changed.** |
| `Models/ScannerModels.cs`, `Services/RsiScannerService.cs` | `[JsonIgnore] DailyCloseHistory` filled from existing candles; earlier `private`->`internal` on two methods. |
| `Program.cs` | Registers the options (bound from `RsiDivergence`) and the runner. |
| `PortfolioManager.Api.csproj` | `InternalsVisibleTo` for the script harnesses. |
| Tests | `RsiDivergenceDetectorTests` (14), `RsiDivergenceShadowTests` (12), **`RsiDivergenceEodShadowTests` (14 new)**. |
| `scripts/rsi-divergence`, `scripts/rsi-divergence-shadow` (incl. `eod-run` mode) | Read-only harnesses. |
No `appsettings*.json` change: the default is "false" in code. `Opportunities:SwingStructuralStop:Enabled` is not referenced or changed (still OFF).

## 3. Feature flag configuration
Section `RsiDivergence` (class `RsiDivergenceShadowOptions`):
| Key | Default | Meaning |
|---|---|---|
| `ShadowEnabled` | **false** | Master switch. Enable only for an isolated run, e.g. env var `RsiDivergence__ShadowEnabled=true`. Do **not** set it on the production EOD task. |
| `OutputDirectory` | `<repo>\artifacts\rsi-divergence-shadow` (two levels above the API content root) | Local output folder. |
| `RetentionFiles` | 40 | Session reports kept; older deleted. |
| `MaxReportBytes` | 524,288 | Report size cap (events trimmed, `truncated: true`). |
| `MaxLedgerEvents` / `TerminalRetentionDays` | 5,000 / 120 | Bounds the file ledger. |
Files are written atomically (temp + move). Output contains symbols, sessions, closes and RSI only - no account/user identifiers, credentials or position values (asserted by a test).

## 4. Technical Event semantics (corrected and tested)
Proposed events now carry explicit `RecordKind = TechnicalEvent`, `TechnicalDirection` (Bullish/Bearish) and `IsActionable = false`. The schema's `Direction` Buy/Sell is only the objective technical-direction field (as for the existing `TE:` types) and cannot make an event actionable: category is `Advisory` (never Entry/TrimExit), the type key is `TE:`-prefixed (never `FA:`), and the type is not registered in `SignalTypeCatalog` (so no existing list, filter or analytic changes). Dates: `SignalDate` = `ConfirmedSessionDate` = the confirmed session; `Pivot1Date`/`Pivot2Date` are the historical occurrences; `CapturedAtUtc` is the real processing time; `CaptureLagSessions` > 0 marks a late capture (`Origin = SHADOW_LATE`) and the signal date is **never** moved. First-capture time is preserved across repeated evaluations. Covered by deterministic tests.

## 5. Shadow output example (isolated run, real scanner data, 16 portfolio symbols)
Demonstration run with a test-only seeded baseline (so an already-confirmed divergence is shown as a late capture):
```json
{ "schema":"rsi-div-shadow-1", "policy":"RSI-DIV-1", "mode":"SHADOW_FILE_ONLY", "published":false, "scope":"Portfolio",
  "session":"2026-12-15", "providerRequests":0, "databaseWrites":0, "listingsRequested":16,
  "listings":[ {"symbol":"ARE.TO","analysisSymbol":"ARE.TO","currency":"CAD","state":"Evaluated","evidenceHealth":"Fresh","asOfSession":"2026-12-15","bars":502},
               {"symbol":"BOFA.TO","state":"Unavailable","reason":"UnderlyingMappingNotApproved","evidenceHealth":"Fresh"} ],
  "diagnostics":{"duplicatesIgnored":1,"baselineSkipped":0,"duplicateEpisodeKeysInRun":0,"supersededEpisodes":0,"openIdentityViolations":0,"lateCaptures":1,"truncated":false},
  "events":[ {"symbol":"CP.TO","recordKind":"TechnicalEvent","technicalDirection":"Bearish","isActionable":false,
     "signalType":"TE:RSI_BEARISH_DIVERGENCE","direction":"Sell","signalDate":"2026-12-08","confirmedSessionDate":"2026-12-08",
     "pivot1Date":"2026-11-16","pivot2Date":"2026-12-03","capturedAtUtc":"2026-12-16T15:25:21Z","captureLagSessions":5,"origin":"SHADOW_LATE",
     "ruleVersion":"RSI-DIV-1","episodeKey":"RSI-DIV-1|CP.TO|Bearish|20261116|20261203","status":"Active",
     "context":{"pivot1":{"close":135.40,"rsi":69.53},"pivot2":{"close":136.86,"rsi":66.11},"separation":13,"priceDiffPct":1.08,"rsiDiff":3.42,"confirmationDelaySessions":3} } ] }
```
Files: `artifacts\rsi-divergence\shadow-test-run\` (first-run baseline, no event) and `shadow-test-run-demo\`.

## 6. Idempotency, lifecycle and integrity results
- Repeating the same session 3 times (unit) and twice with real data: 1 created, then 0 created (duplicates counted, none stored); report file is replaced, `runCount` increments, no second row, first `capturedAtUtc` preserved.
- Baseline: divergences confirmed before the first shadow session are skipped (`baselineSkipped`), never fabricated. Stale/older-session retries ignored. Terminal episodes never reopen. Open-identity violations: 0. Supersession: 0 (cannot occur with the close-based rule: a newer same-direction pair needs a lower low/higher high, which already invalidates the older signal first).
- Bullish and bearish keep separate `SignalType` and `EpisodeKey`s. No legacy event is reassigned to RSI-DIV-1 (separate type, version and key).

## 7. EOD overhead and provider calls (isolated real run, 16 symbols)
| Item | Result |
|---|---|
| Provider requests during the scan phase (unchanged behaviour) | 16 (1 chart request per symbol) |
| Provider requests added by the shadow step | **0** (also 0 additional scanner calls) |
| Shadow step, flag OFF | 0.7 ms (returns immediately) |
| Shadow step, flag ON | about 71-77 ms for 16 listings (runner 55-59 ms, including JIT and file I/O); about 0.3 ms per listing evaluation; rerun about 12 ms |
| Database writes | 0 (`SignalAuditEvents` rows 0, change tracker clean) |
| Memory | `DailyCloseHistory` retains about 500 bars (date + close) per scanned symbol while the scan result is alive; negligible |

## 8. Regression results
| Check | Result |
|---|---|
| Backend full suite | **1,769 passed, 6 skipped, 0 failed** (baseline 1,729 + 40 new). FINAL ACTION, Candidate Action, PM-024 sector and PM-029 flag tests unchanged and passing. |
| Shadow enabled vs disabled | Final Action snapshot JSON identical (two independent rigs and before/after on one rig), same scanner call counts, 0 Signal Tracker rows. |
| Disabled mode | No cache read, no file or directory created, 0 provider/DB activity (tests). |
| Shadow failure / cancellation | Failure returns `Skipped("Failed")` without throwing; cancellation propagates. |
| Angular unit / build / Playwright | Not re-run: no frontend source or API contract changed (`DailyCloseHistory` is `[JsonIgnore]`, asserted by a test). |
| Existing Signal Tracker records, EOD snapshots | Unmodified (no code path touches them; verified by zero DB writes). |

## 9. Unresolved lifecycle and persistence risks (for the future live producer)
1. **TECH-STATUS-1 would close RSI-DIV events.** `TechnicalEventProducer` loads every `RecordKind = TechnicalEvent` event for a symbol and invalidates any open one whose type is not the current technical status ("Technical condition ended"). RSI-DIV events stored in `SignalAuditEvents` would be closed on the next pass unless that producer is first scoped to its own rule version. This must be fixed (with tests) before any persistence.
2. **Signal type registration.** `SignalTypeCatalog.Find` returns null for unregistered types; registering the two types changes Signal Tracker filters, labels and analytics and needs a separate reviewed change (and Angular labels).
3. **End dates on late runs.** The existing lifecycle stamps `EpisodeEndedDate` with the processing day; for RSI-DIV the structural end session should be used while `StatusChangedAtUtc` keeps the real time, to avoid backdating.
4. **Provider history window.** Yahoo returns a 2-year window; RSI warms up from the window start, so identical sessions can show tiny RSI differences when the window slides (does not affect pivot ordering in tests; to be observed).
5. **Same-session divergences in different exchanges** (TSX vs US) use per-listing sessions; the report session is the latest one.
6. **File ledger corruption** is quarantined as `ledger.json.corrupt`; a fresh ledger would re-propose still-open signals as new captures (flagged late). Acceptable for shadow only.

## 10. Persistence design (documentation only - not implemented)
Target table `SignalAuditEvents`, one row per episode, no new table or migration expected:
| Column | Value |
|---|---|
| `Symbol` / `AnalysisSymbol` / `Currency` | listing / same listing (CDRs excluded) / analysis currency |
| `SignalType` / `SignalCategory` / `Direction` | `TE:RSI_BULLISH_DIVERGENCE` or `TE:RSI_BEARISH_DIVERGENCE` / `Advisory` / Buy-Sell technical direction |
| `RecordKind` / `Source` / `MyAction` | `TechnicalEvent` / `TechnicalAnalysis` / `N/A` |
| `SignalDate` = `ConfirmedSessionDate` | confirmation session |
| `SignalPrice` / `BasisClose` | close of the confirmation session |
| `CapturedAtUtc` | actual processing time (never backdated) |
| `Origin` | `Live`; late capture recorded as `captureLagSessions` in `ContextJson`; never `Backfill` |
| `RuleVersion` | `RSI-DIV-1` |
| `EpisodeKey` | `RSI-DIV-1\|SYMBOL\|Direction\|pivot1\|pivot2` (under 120 chars; unique per user) |
| `Status` / `StatusReason` / `EpisodeEndedDate` | Active -> Invalidated or Expired; reason text; structural end session |
| `ContextJson` | pivots (dates, closes, RSI), separation, magnitudes, zone flag, policy, capture lag |
| `LastValidatedAtUtc` | updated on each successful EOD revalidation |
Constraints satisfied: unique `(UserId, EpisodeKey)` gives idempotency; the filtered unique index `(UserId, Symbol, SignalType, Source) WHERE EpisodeEndedDate IS NULL` allows one open Bullish and one open Bearish per symbol; terminal states never reopen (`RecommendationLifecycle`); supersession uses `SupersededByEventId` (not expected to occur). Prerequisites: risks 1-3 above, plus approval. Not implemented here.

## 11. CDR handling and separate proposal (no mapping implemented)
Behaviour now: any listing flagged `UsesUnderlyingSecurity`, in the mapping table, a wrapper by name, or whose analysis symbol differs is `Unavailable ("UnderlyingMappingNotApproved")`; the USD underlying is never substituted (tests + real run: BOFA.TO and BRK.TO unavailable; earlier portfolio replay: 8 mapped CDRs unavailable). Cboe Canada `.NE` CDRs return one bar from Yahoo and are `InsufficientHistory`.
Proposal for a separate approval:
- **Mapping provenance:** use only persisted reference mappings (`SecurityAnalysisMappings`, source USER/REFERENCE) with who/when/evidence recorded; AUTO "needs user input" rows are never used.
- **Underlying vs CDR evidence:** store two evidence sets - the CDR's own listing history when sufficient (preferred) and the underlying's - and label an event "underlying-derived" with both symbols; never present underlying pivots as CDR prices.
- **Currency and listing:** keep CAD (CDR) and USD (underlying) separate; compare only percentage moves, never prices across currencies; the event's `SignalPrice` stays in the traded listing's currency.
- **Corporate actions / pricing:** require adjusted closes for both, detect splits/ratio changes in the CDR ratio, and mark Unavailable on any unreconciled adjustment or hedge-ratio change; FX effects (unhedged vs CAD-hedged) must be explicit.
No CDR mapping implementation is authorized or done in this phase.

## 12. Future observation plan (about 15-20 completed sessions; NOT yet performed)
Not run now and no background monitoring is required or scheduled. When approved: run the isolated shadow (flag on, separate output folder) after each completed EOD for about 15-20 sessions and review: (a) events per symbol and per week (excessive or sparse), (b) bullish/bearish balance and distribution by market, (c) status mix and invalidation timing, (d) late captures (should be 0 once running daily), (e) duplicate/idempotency and open-identity diagnostics (must stay 0), (f) Unavailable reasons by symbol, (g) runtime per EOD and provider request count (must stay 0 added), (h) agreement with the legacy detector, (i) any session where shadow failed (EOD must be unaffected). Acceptance gate: owner review of the aggregate report before any persistence or UI.

## 13. Git status (exact)
Branch `feature/pm-006-rsi-divergence`; **nothing staged**, no commits, nothing pushed.
Modified: `Models/ScannerModels.cs`, `PortfolioManager.Api.csproj`, `Program.cs`, `Services/EodAutomationOrchestratorService.cs`, `Services/FinalAction/FinalActionService.cs`, `Services/RsiScannerService.cs`.
Untracked: `Services/RsiDivergenceDetector.cs`, `Services/RsiDivergenceShadow.cs`, `Services/RsiDivergenceShadowRunner.cs`, `RsiDivergenceDetectorTests.cs`, `RsiDivergenceShadowTests.cs`, `RsiDivergenceEodShadowTests.cs`, `scripts/rsi-divergence/`, `scripts/rsi-divergence-shadow/`, and the four `docs/backlog-06-*.md` reports.
