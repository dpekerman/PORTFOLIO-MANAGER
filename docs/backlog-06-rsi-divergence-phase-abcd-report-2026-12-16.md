# Backlog #6 (PM-006) - RSI-DIV-1: Invalidation Analysis, Legacy Comparison and Portfolio Shadow Producer

Date: 2026-12-16 | Branch: `feature/pm-006-rsi-divergence` | Policy `RSI-DIV-1` (experimental, parameters unchanged)
Status: **Phases A-D complete. Shadow only: nothing persisted or published. Backlog #6 is NOT complete - awaiting owner review.**

## 0. Safeguards
No `git add` / commit / push / merge / reset / stash / clean. No deployment, migration, notification or live-database write (the only DB access was read-only `SELECT`s of symbol lists). Backups untouched. Parameters were not tuned; no future-return optimisation. Angular, live publication, notifications and migrations were not implemented, as instructed. `Opportunities:SwingStructuralStop:Enabled` is untouched.

## 1. Source changes (all unstaged)
| File | Change |
|---|---|
| `Services/RsiDivergenceDetector.cs` | New (previous phase): the RSI-DIV-1 detector. |
| `Services/RsiDivergenceShadow.cs` | **New.** `RsiDivergenceShadow.Evaluate` (proposed Technical Event records, in memory) and `RsiDivergenceShadowLedger` (idempotency / lifecycle / open-identity model of `SignalAuditEvents`). |
| `Models/ScannerModels.cs` | `RsiScanResult` gets a `[JsonIgnore]` in-process property `DailyCloseHistory` (never serialized). |
| `Services/RsiScannerService.cs` | Fills `DailyCloseHistory` from candles the scan already has (no extra provider call); plus the earlier `private`->`internal` on two methods. Legacy output unchanged. |
| `PortfolioManager.Api.csproj` | `InternalsVisibleTo` for the two script harnesses. |
| `PortfolioManager.Tests/RsiDivergenceDetectorTests.cs`, `RsiDivergenceShadowTests.cs` | 14 + 12 new tests. |
| `scripts/rsi-divergence/`, `scripts/rsi-divergence-shadow/` | Read-only validation / analysis harnesses. |
| `docs/backlog-06-*.md` | Reports. |
Generated (ignored) data: `artifacts/rsi-divergence/phase-abc.json`, `phase-abc.events.json` (proposed events, file-only), symbol lists.

## 2. Phase A - the 64% invalidation rate
Data: 165 analysed watchlist symbols, last 252 sessions, re-fetched today (counts differ by one from the previous run because one more session closed: **185 signals = 120 Invalidated, 55 Expired, 10 still Confirmed**).

**Exact rules (code):**
- Bullish: after the confirmation session, the first **close strictly below the second pivot's close** within the next 20 sessions invalidates. Bearish: first close strictly above. No tolerance, **closing prices only (no intraday extremes)**.
- Expiry: 20 completed sessions **after confirmation** (`ConfirmationIndex + 20`), not after the pivot.
- Invalidation is checked only from the session after confirmation, so a signal cannot be invalidated before it is knowable. Integrity checks over all 185 signals: invalidated at/before confirmation **0**; expired not exactly 20 sessions after confirmation **0**; active with >=20 sessions elapsed **0**.

**Findings (lifecycle only - not trading outcome):**
| Measure | Result |
|---|---|
| Direction | bullish 59 invalidated / 26 expired; bearish 61 / 29 (symmetrical) |
| Sessions from confirmation to invalidation | day 1: 21, day 2: 12, day 3: 11, days 4-5: 26, days 6-10: 30, days 11-20: 20; **median 5** |
| Price moved in the signal's favour first (max close move from the second pivot, before invalidation) | <1%: 27 (22%), 1-3%: 12, 3-5%: 15, **>=5%: 66 (55%)** |
| Breach depth at the invalidating close | <0.5%: 25, 0.5-1%: 12, 1-2%: 30, **>=2%: 53 (44%)** |
| Descriptive: deepest close beyond the pivot within 20 sessions (all 185) | >=1%: 117, >=2%: 109, >=3%: 101 |
| All 55 expired signals | rose >=5% from the second pivot before expiring |

**Interpretation:** invalidation is *not* a hair-trigger. Most breaches are decisive (44% >=2% beyond the pivot) and the median is 5 sessions. But for 55% of invalidated signals price first moved >=5% in the signal's direction and later round-tripped through the pivot, so **"Invalidated" mixes two different situations**: (a) quick structural failure (about 22% failed with <1% favourable move; 37% invalidated within 3 sessions), and (b) a favourable move that later reversed within 20 sessions. The close-beyond-pivot rule is a clean, no-look-ahead *structural* test, but it does not by itself mean "the divergence produced no useful reversal". Lifecycle status must stay separate from outcome evaluation (which I have not done). **No policy change made.** Possible later options for the owner: split the label (e.g. "Failed" vs "Reversed after move"), a minimum-breach tolerance, or a different expiry - all untested policy decisions.

## 3. Phase B - legacy vs RSI-DIV-1 (identical 165 symbols, 252 sessions)
Legacy was replayed point-in-time on every session (40,452 checks; my diagnostic copy of its peak logic agrees with the real `DetectRsiDivergence` on **all** of them, 0 mismatches). A legacy "signal" = one distinct RSI-peak pair.

| | Bullish | Bearish | Total |
|---|---|---|---|
| Legacy | 25 | 56 | **81** |
| RSI-DIV-1 | 92 | 93 | **185** |

- **Matches:** exact pivot-pair 2, same second pivot 2, within +/-3 bars 2 (AEM.TO bearish 2026-01-28/03-02, TTD bullish 2026-02-27/03-27). The earlier "9 of 185" used a loose "legacy active near the signal" test; the strict pivot-based measure is **2**.
- **Legacy only: 79.** **RSI-DIV-1 only: 183.**
- Why legacy signals are not reproduced: 41 - another confirmed pivot lies between the legacy pair (legacy skips intermediate peaks, RSI-DIV-1 pairs consecutive pivots); 28 - the second RSI-peak bar is not a 3-bar close pivot (price/RSI pivot misalignment); 9 - the same for the first peak; 1 - below the 1% / 3-point magnitudes; 0 for spacing or direction.
- Why RSI-DIV-1 signals are not in legacy: **176 of 183 have pivot spacing under 20 bars**, which legacy forbids by design (minBars 20); 106 have a pivot RSI outside legacy's 30/70 extreme zones (100 have both).
- Look-ahead: legacy treats an RSI peak as known one bar later (1-bar lag, no price-pivot alignment); RSI-DIV-1 waits 3 bars. Nothing was rejected "for look-ahead" per se; the 3-bar rule is simply stricter.
- Representative disagreements: AAPL bearish legacy 2026-06-02 (315.20, RSI 73.6) -> 2026-07-17 (333.74, RSI 71.6), known 2026-07-20, rejected because other pivots lie between; ADDYY bullish 2025-11-20 (86.58, RSI 25.2) -> 2026-01-23 (85.03, RSI 29.7), same reason; ACHR bullish legacy 2026-10-22 -> 2026-11-20 (2.91, RSI 28.3), second RSI trough is not a close pivot. RSI-DIV-1 examples: AEM.TO bullish 2026-05-05 (243.20, RSI 29.2) -> 2026-05-19 (238.35, RSI 33.2), confirmed 2026-05-22; AMAT bullish 2026-11-05 -> 2026-11-20, confirmed 2026-11-25.

**Conclusion:** the two detectors are not inconsistent versions of one idea. Legacy is a **slow, extreme-RSI (>=70/<=30), >=20-bar swing** detector (81 signals, bearish-heavy); RSI-DIV-1 is a **short-term (mostly 5-19 bars), any-zone** detector (185 signals, balanced). Legacy is not a subset. Legacy output was not changed or removed.

## 4. Phase C - portfolio-only shadow producer
- **Design:** `Evaluate(listing, asOf)` -> proposed records shaped like `SignalAuditEvents` rows (`SignalType` `TE:RSI_BULLISH_DIVERGENCE` / `TE:RSI_BEARISH_DIVERGENCE`, `Direction` Buy/Sell = technical direction only, `Source` TechnicalAnalysis, `Origin` SHADOW, `RuleVersion` RSI-DIV-1, `SignalDate` = `ConfirmedSessionDate` = confirmation session, evidence in `ContextJson`, `EpisodeKey` `RSI-DIV-1|SYMBOL|Direction|pivot1|pivot2`). The catalog (`SignalTypeCatalog`) is **not** modified, so no existing list or filter changes. Reuses the same scan data (`RsiScanResult.DailyCloseHistory`); no new scheduler, no new provider calls. It is not yet wired into the scheduled EOD run (a one-call hook, deferred as it would add EOD work before approval).
- **Idempotency:** unique episode key; facts are written once; a repeated evaluation is a duplicate; a late retry for an older session is ignored; terminal states never reopen; signals confirmed before the shadow baseline are not fabricated.
- **Supersession:** an older same-direction episode would end (Status Invalidated, reason "Superseded", `SupersededByEpisodeKey`, evidence untouched) when a newer one confirms. In practice this cannot occur with the close-based rule: a newer pair needs a lower low (bullish) / higher high (bearish) than the older second pivot, which already invalidates the older signal before the newer one is confirmed. Result: 0 supersessions and 0 open-identity violations (the filtered unique index `(UserId, Symbol, SignalType, Source) WHERE EpisodeEndedDate IS NULL` is respected). The defensive code stays.
- **CDRs / wrappers:** listings in the mapping table, flagged as wrappers, or whose analysis symbol differs are **Unavailable ("UnderlyingMappingNotApproved")**; the underlying is never substituted.

**Shadow replay (current open portfolio, 42 symbols, daily replay over 252 sessions):**
| Item | Result |
|---|---|
| Covered | 33 of 42 |
| Unavailable | 8 CDR/mapped (BOFA.TO, BRK.TO, IBM.TO, NFLX.TO, NOVO.TO, NVDA.TO, SPGI.TO, UBER.TO) + NG.TO insufficient history; 0 fetch failures |
| Proposed events | **28** (15 bullish, 13 bearish) across 18 symbols; 0.85 per covered symbol-year |
| Status | 3 Active, 18 Invalidated, 7 Expired |
| Idempotency | each evaluation delivered twice and the whole replay run twice: 28 created once, **0 created on the second replay**, 0 duplicates stored |
| Lifecycle updates | 25 (Active -> ended) |
| Supersession / open-identity violations | 0 / 0 |
| EOD cost | detector 0.58 ms mean per symbol evaluation (max 137 ms, JIT warm-up); 30 ms for the whole portfolio's latest session; 0 extra provider calls; 0 database writes |
Symbols with events: ATD.TO, BCE.TO, BDT.TO(3), BEP-UN.TO, CABA(3), CP.TO, ELVA.TO, ENB.TO(2), FFH.TO, HUN.TO, KEY.TO, MDA.TO, PSLV.TO, SPPP.TO(3), T.TO(3), TOU.TO, TRP.TO(2), TSU.TO.

## 5. Phase D - tests
| Suite | Before | After | Regression |
|---|---|---|---|
| Backend | 1,729 passed, 6 skipped | **1,755 passed, 6 skipped, 0 failed** (+26: 14 detector, 12 shadow) | No |
| Angular unit / build / Playwright | 815 / OK / 1,144 passed | not re-run - no frontend file changed | No |
FINAL ACTION, Candidate Action, sector gates and PM-029 flag tests are in the backend suite and pass unchanged; none of those code paths were edited. New tests cover: pivot timing, 3-session confirmation, no look-ahead on every prefix, pending, expiry/invalidation, thresholds, invalid data, CDR/unavailable, duplicate and repeated EOD evaluation, no baseline fabrication, late retry, lifecycle never reopening, and random-walk idempotency / open-identity invariants. The previous tablet Playwright failures were shown to be load-dependent (pass in isolation) and are unrelated.

## 6. Remaining policy questions
1. Should "Invalidated" be split (quick structural failure vs reversal after a favourable move) before any publication? (No change made.)
2. Is the short-term character of RSI-DIV-1 (95% of signals spaced <20 bars) what you want, versus legacy's slow extreme-zone swings? Both can coexist if clearly labelled.
3. Approve hooking the shadow producer into the existing EOD scan output (file/log only) for a multi-week shadow period before any `SignalAuditEvents` write?
4. CDR evidence mapping design (approval needed before any underlying substitution).
5. Whether 5-60 spacing and the 1% rule stay as provisional.

## 7. Git status
Branch `feature/pm-006-rsi-divergence`. Nothing staged, nothing committed or pushed. Modified: `PortfolioManager.Api.csproj`, `ScannerModels.cs`, `RsiScannerService.cs`. Untracked: `RsiDivergenceDetector.cs`, `RsiDivergenceShadow.cs`, two test files, `scripts/rsi-divergence/`, `scripts/rsi-divergence-shadow/`, the `docs/backlog-06-*.md` reports.
