# #27 Watchlist Technical Status: defect report (2026-12-02)

Branch: `feature/27-watchlist-technical-status` (uncommitted). Evidence: ELVA.TO EOD scan, trading date 2026-12-02, read from the saved scan snapshot (no live scan).

## Test status
- Backend: 1501 passed, 4 skipped, 0 failed. Angular: 759 passed. Production build OK.
- No code has changed since those runs (only the test script and this report were added), so a full re-run is not needed. Re-run `scripts\run-tests.ps1 -Scope Watchlist` after any defect fix.

## Defects

| ID | Severity | Status | Summary |
|----|----------|--------|---------|
| D1 | High | Fixed (Option C) | Bullish Confirmation shown for ELVA.TO inside a severe downtrend |
| D2 | Medium | Deferred (follow-up) | No breakout/confirmation date available to explain a confirmation |
| D3 | Low | Fixed | No automated tests for link navigation, Swing/Strategic filter persistence, Watchlist sort/filter/export |
| D4 | Low | Deferred (follow-up) | Playwright mocks lack `technicalStatuses`; Watchlist e2e specs not updated |
| D5 | Info | Closed | Stale API build made every row "Not evaluated" (backend restarted; not a code defect) |

### D1: Bullish Confirmation in a severe downtrend
- ELVA.TO: close 5.89 vs SMA50 7.22 (-18%) and SMA200 10.89 (-46%): the `200 > 50 > P` stack the Final Action engine treats as severely bearish.
- Trigger: `PrimaryPatternState = BREAKOUT` (Falling Wedge, close > upper trendline 5.439 + 0.25 x ATR = 5.561). This satisfies `IsStructureConfirmed` (FinalActionEngine.cs:526).
- But close is below the breakout trigger (6.0516) and below EMA20 (5.9295), where it is testing resistance (`RESISTANCE_TEST`).
- Cause: the classifier follows the approved rules literally; the severely bearish MA stack is not in the Bearish mapping, and the confirmation needs only one close.
- Options (each is a policy change, needs approval): (a) treat `200 > 50 > P` as Bearish / Trend Damage; (b) require a close above the breakout trigger; (c) both.
- Add a regression test for ELVA-like evidence once the rule is decided.

### D2: Confirmation date not recoverable
The saved scan keeps only the current pattern state, so the tooltip cannot say when the breakout was confirmed. Fix needs the scanner to store the confirmation session (a scanner/model change, out of scope for #27).

### D3: Test gaps
Covered only by reasoning, not automated tests: far-left link navigation, Swing/Strategic filter persistence, Watchlist sort/filter/visibility/export, CDR currency display.

### D4: E2E mocks (#28 dependency)
Add `technicalStatuses` to the final-actions mock and update Watchlist specs for the new column set.

## Verified OK
- Evidence freshness: scan session = last completed TSX session; classifier returns Data Unavailable unless evidence health is Fresh.
- Sector Heat does not feed Technical Status (no reference in Final Action code).
- Hard-negative precedence over Bullish Confirmation works as specified.
- FINAL ACTION contract and stored Signal Tracker records are unchanged (golden test passes).

## Remaining #28 dependencies
Signal Tracker still reads role-dependent Watchlist FINAL ACTION; stored Watchlist roles and the Add dialog role field remain; unused `updateRole`/`roleClass` in the Watchlist page.
