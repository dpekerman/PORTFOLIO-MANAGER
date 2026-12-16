# Backlog #6 (PM-006) - RSI Divergence: Detector, Validation and Persistence Review

Date: 2026-12-16 | Branch: `feature/pm-006-rsi-divergence` (from `develop` @ `e233bde`) | Policy: `RSI-DIV-1` (experimental)
Status: **Detector implemented and validated read-only. No events published. Awaiting owner review of the results below.**

## 1. Safeguards honoured
Nothing staged, committed, pushed, merged, reset, stashed or cleaned. No deployment, no migration, no live-database write (the only DB access was a read-only `SELECT` of watchlist symbols). No notifications. `Opportunities:SwingStructuralStop:Enabled` untouched (false). Backup folder unchanged. The running API (PID 10968) was left alone; tests were built to a temporary output directory (since removed).

## 2. Baseline test follow-up
The two tablet Playwright failures (`responsive-cards-pages.spec.ts:139` and `:158`) **passed** in 4 isolated runs (by name and by line) and in a whole-file tablet run (8 passed). They only failed in the full parallel suite, so they are **non-deterministic / load-dependent**, not caused by this work. No responsive UI was changed. Recommend a separate item.

## 3. Implementation (source diff summary)
| File | Change |
|---|---|
| `backend/PortfolioManager.Api/Services/RsiDivergenceDetector.cs` | **New.** Pure, deterministic detector `RsiDivergenceDetector.Detect(...)`, policy `RSI-DIV-1`. |
| `backend/PortfolioManager.Api/Services/RsiScannerService.cs` | 2 modifiers only: `CalculateRsiSeries` and `DetectRsiDivergence` `private` -> `internal`. Bodies unchanged, so legacy output is identical. |
| `backend/PortfolioManager.Api/PortfolioManager.Api.csproj` | `InternalsVisibleTo` for the validation harness. |
| `backend/PortfolioManager.Tests/RsiDivergenceDetectorTests.cs` | **New.** 14 deterministic tests. |
| `scripts/rsi-divergence/` (`Program.cs`, `.csproj`) | **New.** Read-only point-in-time validation harness (public Yahoo daily charts only). |
| `docs/backlog-06-...-audit-report-2026-12-16.md`, this file | Reports. |
Output data (untracked/ignored): `artifacts/rsi-divergence/symbols.txt`, `validation.json`.

Reuse: the detector calls the scanner's existing Wilder RSI(14) series (no third RSI engine). The legacy detector is retained unchanged and still feeds `RsiScanResult.RsiDivergence`; the new engine is separate and labelled (`RSI-DIV-1`), so legacy output is never reinterpreted.

## 4. RSI-DIV-1 definition (as implemented)
- **Pivot width 3 = three completed bars on EACH side.** Strict comparison on daily closes; equal closes never form a pivot. A pivot at session i is knowable only at i+3: **confirmation delay is exactly 3 completed sessions** (3-6 calendar days). Occurrence date and confirmation date are stored separately.
- RSI of a pivot = extreme of RSI(14) over i-1..i+1 (one-bar price/RSI correspondence tolerance).
- Pairing: each confirmed pivot is paired only with the immediately preceding confirmed pivot of the same type, 5-60 bars earlier (prevents overlapping pairs).
- Bullish: lower close >=1% and higher RSI by >=3. Bearish: mirror. Equal values rejected.
- Zone (bullish second-pivot RSI <40, bearish >60) computed and reported (`InZone`), **optional filter, default off**.
- Lifecycle as of the last bar: **Pending** (second pivot has >=1 but <3 confirming bars; never publishable), **Confirmed**, **Invalidated** (a later close beyond the second pivot), **Expired** (20 completed sessions after confirmation, not after the pivot). **Unavailable** is returned for insufficient/invalid history (non-positive close, non-increasing dates) - nothing is guessed.
- Identity: `RSI-DIV-1|Bullish|<pivot1 date>|<pivot2 date>`.
- Only completed sessions are used (harness drops the in-progress bar). CDR/cross-listing safety: a listing with insufficient history is Unavailable.

**No-look-ahead proof:** unit test replays every prefix of a series and asserts the signals confirmed equal exactly those with confirmation date <= that prefix's last date; the harness repeated this on 4,897 prefixes across 165 real symbols: **0 violations**.

## 5. Read-only point-in-time validation (real Yahoo daily data, 2y; last 252 sessions)
Universe: 167 watchlist symbols + 6 CDR probes = 173. Analysed 165. **Missing/failed:** 0 fetch failures; 8 insufficient history (ATH.TO, NG.TO, and all six `.NE` CDR probes - Yahoo returns a single bar for Cboe Canada CDRs, so they are Unavailable, not fabricated); 0 invalid bars. No future returns were used; no thresholds were tuned.

| Variant (confirmed in last 252 sessions) | Bullish | Bearish | Total |
|---|---|---|---|
| **RSI-DIV-1 baseline** | 92 | 93 | **185** |
| + zone filter 40/60 | 91 | 92 | 183 |
| no min price difference (1%) | 130 | 150 | 280 |
| no min RSI difference (3) | 221 | 227 | 448 |
| separation 1-250 (no 5-60 limit) | 94 | 99 | 193 |
| pivot width 2 | 56 | 68 | 124 |
| pivot width 4 | 94 | 100 | 194 |
| pair with ALL earlier pivots in range | 1,304 | 1,899 | 3,203 |

Findings:
- **Frequency:** 1.12 signals per symbol-year; 116 of 165 symbols had >=1, max 4 (BGS, NOK, VRT, SMH). US 78 symbols: 46 bull / 50 bear; Canada 87 symbols: 46 / 43. Not excessive and not sparse, but about 185 events per year across the watchlist (about 0.7 per trading day) is still enough to be noisy if all are surfaced.
- **Lifecycle (state as of the latest bar):** of 185, 11 Confirmed (still active), 119 Invalidated, 55 Expired; 3 Pending. **64% were invalidated within 20 sessions** by a close beyond the second pivot - the "price keeps going" outcome is common (expected: divergences often fail). The invalidation rule is a policy choice worth your review.
- **Thresholds:** RSI >=3 is by far the most selective (removing it multiplies events 2.4x); the 1% price rule matters moderately (1.5x); width 2 vs 4 vs 3 changes counts by 33% / 5%; the 5-60 separation barely binds (4%).
- **Zone filter:** nearly non-binding (183 of 185 baseline signals already fall inside the zones), so it adds little as a mandatory filter on this data. Surprising enough to review before making it mandatory.
- **Duplicates/overlap:** consecutive-pivot pairing is essential - pairing with every earlier pivot would create about 17x more (overlapping) signals. The baseline produced unique ids with no duplicate pairs.
- **Delays:** median 3 sessions, max 3 (median 5, max 6 calendar days). By construction there is no earlier detection.
- **Versus legacy:** legacy found 78 episodes (60 symbols, 1,191 symbol-days active). Only **9 of 185** RSI-DIV-1 signals coincide with a legacy signal in the same direction near the same time; 176 are new, and most legacy signals are not reproduced. The two methods are materially different (legacy needs RSI >=70 / <=30 extremes and 20-60 bars between peaks on high/low; RSI-DIV-1 is close-based with no extreme-RSI requirement). **This is an unexpected scale of difference - per your instruction, event publication stays blocked pending your review.**
- **Examples (US/CA):** AEM.TO bullish: pivots 2026-05-05 (243.20, RSI 29.2) and 2026-05-19 (238.35, RSI 33.2), confirmed 2026-05-22. ABX.TO bearish: 2026-01-14 (69.34, RSI 77.8) and 2026-01-28 (71.86, RSI 74.7), confirmed 2026-02-02. AMAT bullish: 2026-11-05 (319.25, RSI 25.9) and 2026-11-20 (302.63, RSI 30.8), confirmed 2026-11-25. ACHR bullish: 2026-06-29 (4.68, RSI 33.9) and 2026-07-17 (4.44, RSI 37.0), confirmed 2026-07-22. CDR probes: Unavailable.

## 6. Persistence design review (no code written, no migration)
Existing `SignalAuditEvents` + PM-028 lifecycle is sufficient **without a new table**:
| Need | Existing support |
|---|---|
| Unique identity / idempotency | unique `(UserId, EpisodeKey)`; key = `RSI-DIV-1\|symbol\|dir\|pivot1\|pivot2` fits the 120-char limit |
| Bullish/bearish classification | `SignalType` key (new catalog entries, code only) + `Direction` |
| Confirmation session | `ConfirmedSessionDate` (date) |
| Pivot dates and evidence | `ContextJson` (pivot dates/closes/RSI values, magnitudes, zone flag) |
| Calculation version | `RuleVersion` (40 chars) = `RSI-DIV-1` |
| Expiry/invalidation | `Status` (Active/Expired/Invalidated), `StatusReason`, `EpisodeEndedDate` |
| Provenance, no look-ahead | `Origin` (Live vs Backfill), `CapturedAtUtc`, `RecordKind=TechnicalEvent`; never backfilled as live |
| Separation from recommendations | `RecordKind` (TechnicalEvent vs Recommendation) |
Constraints to handle in a future producer: the filtered unique index `(UserId, Symbol, SignalType, Source) WHERE EpisodeEndedDate IS NULL` allows one open episode per type/symbol, so a newer pivot pair must end (supersede) the older open one; a separate divergence producer (not `TECH-STATUS-1`) fed by the existing EOD pass is needed, with no new scheduler or Yahoo calls (it can reuse the history the EOD scan already fetches).

## 7. Verification
| Suite | Before | After | Regression |
|---|---|---|---|
| Backend (`dotnet test`) | 1,729 passed, 6 skipped | **1,743 passed, 6 skipped** (+14 new) | No |
| Angular unit / build / Playwright | 815 / OK / 1,144 passed, 2 flaky tablet | not re-run: no frontend file changed | No |
FINAL ACTION, Candidate Action, sector and PM-029 flag tests are part of the backend suite and pass unchanged; production code paths for them were not edited (the only edits to existing source are two `private`->`internal` modifiers and one `InternalsVisibleTo` line). Performance: the detector is O(n) per symbol on bars the EOD scan already holds - no new Yahoo calls and no database writes at present (nothing is wired in). The harness took about 1 minute for 173 symbols (300 ms throttle, 1 chart request each).

## 8. Open decisions for the owner
1. Are 185 events/year, with 64% invalidated within 20 sessions, and only 9/185 overlap with legacy acceptable, or should thresholds/invalidation be revisited (no tuning on returns done)?
2. Keep the zone filter optional/off (it is nearly non-binding), or drop it?
3. Approve the persistence design above and a separate producer, then a limited rollout (e.g. portfolio holdings first, not the whole watchlist).
4. Handling of CDR listings (`.NE`): Unavailable with current Yahoo data; map to the underlying analysis symbol via the existing resolver in a follow-up.

## 9. Deferred (not implemented, pending review)
Event publication/producer, Signal Tracker / Trading Opportunities / Watchlist / Portfolio / Dashboard UI integration and related Angular/Playwright tests.

## 10. Git status
Branch `feature/pm-006-rsi-divergence`; nothing staged. Modified: `PortfolioManager.Api.csproj`, `RsiScannerService.cs`. Untracked: `RsiDivergenceDetector.cs`, `RsiDivergenceDetectorTests.cs`, `scripts/rsi-divergence/`, the two reports. No commits, nothing pushed.
