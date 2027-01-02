# P1 — #29 Intraday Status Correction (2026-12-02)

Branch: `feature/p1-29-intraday-status-correction` (from `develop`, nothing committed or pushed).

## What was corrected
`Valid` only meant "support not broken", so HON showed green while the live Watchlist said WAIT FOR PULLBACK.
Intraday Status (Swing and Strategic tabs, visible by default) now answers: *is yesterday's EOD entry still worth considering at the latest price?*

| Status | Meaning |
| --- | --- |
| Entry Intact | Quote verified, no stop/support/Fib-swing-low breach, live evidence complete, no live warning |
| Degraded | Setup intact, but live technical evidence no longer supports a new entry |
| Blocked | Verified EOD stop, support or Fibonacci swing low breached |
| Unverified | Quote missing/stale, EOD levels/currency unverified, or live technical evidence missing/stale/incomplete |
| N/A | EOD Candidate Action is not an entry |

Precedence: **Blocked → Unverified → Degraded → Entry Intact** (a breach is never hidden by missing live evidence).

Live warnings reuse facts the Final Action engine already uses (no new thresholds, no new engine):
active structural damage; `Constructive Extended` / `Warning — Overbought Run`; holding or failed gap-up; active resistance
without breakout; weak momentum (Declining/Warning/Breakdown/Sell/Bearish); severely bearish MA stack (`200 > 50 > P`);
live Buy Score below the engine's existing entry minimum (4/5, which is what applies to HON at 3/5).

Not changed: the live Watchlist Final Action label is **not** copied or carried; EOD Candidate Action, Holding Action, Signal Tracker,
backend, DB, and Final Action are untouched. Live evidence can only downgrade, never promote. CDRs keep CAD listing price vs CAD
levels; USD underlying evidence is labelled in the reason.

Files: `opportunities-logic.ts` (evaluation, evidence builder), `opportunities.models.ts` (statuses), `trading-opportunities-page.component.ts`
(feeds live evidence from the existing watchlist/portfolio technical facts and `FinalActionStore`), grid/details-panel templates
(chip colours, wording), `opportunities-intraday.spec.ts`.

## Tests
- `ng build`: passed. `ng test`: 81 files / 755 tests passed (includes the updated intraday spec: Degraded HON-style, Blocked,
  Unverified, Entry Intact, N/A, Swing vs Strategic, quote refresh without EOD change, CDR currency, sort/filter/export; #25/#26 specs unchanged).

## Remaining limitations
- Symbols with no live technical facts (not on watchlist/portfolio, or Final Action not yet loaded) show **Unverified**, by design.
- The Buy Score < 4 rule mirrors the engine's entry minimum; Degraded does not distinguish Swing vs Strategic beyond each tab's EOD candidate.
- Previously saved filter selections of `Valid` are dropped automatically (no longer a valid option).
- Backend technical evidence only refreshes on app refresh / Final Action reload; the quote can be newer than the technical facts.

## How to test manually
1. **HON case:** Insights → Trading Opportunities → Swing/Strategic. HON (EOD STARTER ENTRY) should show amber **Degraded**; hover to see
   EOD Candidate Action, reason (e.g. "live Buy Score is 3/5…"), latest price + time, and the support/stop level. Candidate Action stays STARTER ENTRY.
2. **Filter/sort/export:** Use the Intraday Status filter (Entry Intact / Degraded / Blocked / Unverified / N/A), sort the column, and export CSV;
   the column and values follow the active tab. Rows with WATCH/WAIT/AVOID candidates stay N/A.
3. **Refresh + CDR:** Refresh prices; status updates without Candidate Action changing. Open a CDR (e.g. `.TO` underlying USD): the tooltip stays CAD
   price vs CAD levels and names the USD underlying in the Degraded reason; with a stale quote (>30 min) it shows Unverified.

Automated: `cd frontend\portfolio-manager-ui; npx ng test --watch=false`
