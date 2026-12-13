# PM-039 - Manual UAT checklist

Backup before testing: `artifacts\PortfolioManagerLocal_pre-pm039_20261212.bak`. No migration. Restart API and `ng serve`, hard-refresh the browser. Test Portfolio actions on a test position, or cancel before saving.

Legacy **Transactions -> Analytics stays in place** until section 6 passes.

## 1. Performance (Insights -> Analytics -> Performance)
- [ ] Default view is **Closed**; summary shows realized P/L and win rate per currency (CAD and USD never added).
- [ ] **Open** shows unrealized P/L and "Currently profitable" (not a win rate); lots without a live price say "Price unavailable" and are listed in the card subtitle, not counted as 0.
- [ ] **Combined** shows realized and unrealized side by side; the per-source table has **no** blended combined column; policy text is visible.
- [ ] Filters (role, source, ticker, account, currency, transaction from/to) change cards, grids and chart together.
- [ ] Reporting date in the past + Open/Combined shows the limitation message; Closed excludes closes after that date.
- [ ] Grids: sort, per-column filter (`>0`, `1..10`, text), pagination, Columns selector, CSV/Excel export, mobile cards.
- [ ] With a column filter applied and more than one page, the footer total equals the sum of **all** filtered rows (not the page); export contains all filtered rows.
- [ ] Chart bar click filters the by-source grid; chart rows match the grid rows.
- [ ] **Details** on a row shows account, role, dates, AGE, SINCE CLOSE, sources, cost, price, P/L, valuation basis and the fee/FX note.
- [ ] Demo mode masks amounts in cards, grids, chart, details and exports.

## 2. Close Decision Effectiveness
- [ ] Results for the same role/horizon/dates equal Transactions -> Analytics -> Close Decision Effectiveness (favorable %, counts, avg avoided decline, avoided value per currency).
- [ ] Horizon 5D/10D/30D/3M/6M/Custom, evaluation-to date, closed from/to behave as before.
- [ ] Summary grid switches Decision Source / Role.
- [ ] Individual closes grid: Account, Role, AGE, SINCE CLOSE, closing and entry source, **Final Action at Close**, Close Price, **Last Price** (right of Close Price), Price at Evaluation, post-close %, Avoided $, **Diff $ vs Last Price**, outcome.
- [ ] **Last price reconciliation (TSLA.TO case):** Last Price equals Transactions Last Price; **Diff $ vs Last Price equals Transactions DIFF $** ((close - last) x qty). Avoided $ equals it only when evaluating on the latest session (Custom + today); with 5D it uses the 5th-session close (UAT: 34.81 -> -$925 vs last 30.08 -> +$1,440; both verified).
- [ ] Post-close % colour: a rise after the sale is red (unfavorable), a fall is green.
- [ ] Older trades show **N/A** (never HOLD). A trade with a recorded snapshot shows its action.
- [ ] **Details** shows execution, post-close outcome (with "not a realized result") and FINAL ACTION provenance (session, role, evaluated at, corrected-after-capture note).
- [ ] Chart (favorable vs unfavorable by closing source) agrees with the grid; clicking filters it.

## 3. Portfolio actions
- [ ] **+ Position** opens Add Stock prefilled (ticker, company, account, role, decision source); saving adds a **new lot**, old lots unchanged.
- [ ] Adding to an already-held ticker keeps both lots in Portfolio and Transactions.
- [ ] **Close Position** opens the existing Edit Position dialog on that exact lot (right account, role, quantity).
- [ ] Partial close: closed quantity appears as a CLOSE row, remainder stays OPEN, cost basis unchanged.
- [ ] Full close: lot becomes CLOSE; cash link and FINAL ACTION AT TRADE behave as before.
- [ ] Buttons hidden for read-only users and for manual/closed lots; phone layout usable at 360 px.

## 4. FINAL ACTION
- [ ] Transactions still shows **FINAL ACTION AT TRADE** (column selector) unchanged.
- [ ] The same closed trade shows the same action at Close in Analytics.
- [ ] No inferred HOLD anywhere; no new historical values were backfilled.

## 5. Numerical reconciliation (record the numbers)
| Check | Analytics | Source screen | Match |
|---|---|---|---|
| Closed realized P/L per currency, same filters | | Transactions CLOSED -> Realized Gain/Loss total | |
| Closing transaction count | | Transactions CLOSED row count | |
| Open unrealized P/L per currency | | Portfolio gain/loss for the same open lots (same time) | |
| Combined = realized + unrealized | | calculated | |
| Partial-close holding (pick one): closed qty x (close - cost) + open qty x (price - cost) | | manual calc | |
| Per account (one account filter) | | Transactions/Portfolio account filter | |
| CDE counts and favorable % | | Transactions -> Analytics (legacy) | |
| Missing quotes | listed as unpriced | Portfolio price blank | |

Known, documented differences: unpriced open lots are excluded (Portfolio falls back to cost); fees/commissions and FX are not in the data; options are out of scope; past-date open valuation is not supported.

## 6. Sign-off (needed before cutover)
- [ ] Sections 1-5 pass with real data.
- [ ] Then: replace Transactions -> Analytics with a link/redirect to `/analytics` and retire the legacy decision-performance block (separate approved step).
