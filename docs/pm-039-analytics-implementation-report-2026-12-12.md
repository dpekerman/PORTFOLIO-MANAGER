# PM-039 - Analytics: Performance and Close Decision Effectiveness - Implementation Report

Date: 2026-12-12 · Branch: `feature/pm-039-analytics` (from clean `develop`) · Status: implemented, **not committed or pushed**, no migration, no deployment.

## 1. Phase 0 - baseline and audit findings

| Check | Result |
|---|---|
| Backend baseline (`dotnet test`) | 1666 passed, 6 skipped |
| Frontend baseline (`ng test`) | 784 passed |
| Note | The API process was running and locked `bin/`, so backend tests were built with `--artifacts-path artifacts\pm039-build` (deleted afterwards). Runtime is net10.0 although the repo docs say .NET 8. |

Authoritative accounting (confirmed in code, not assumed):
- Realized gain/loss is `(ClosingPrice - AverageCostBasis) x Shares` of a **CLOSE row** (Transactions page `stockGainLoss`). The formula was frontend-only; it is now also expressed once on the server in `TransactionAccounting` and used by every analytics figure.
- A **partial close splits the lot**: `PortfolioService.UpdateAsync` turns the closed quantity into a CLOSE row with its own average cost and leaves the remainder as an OPEN lot. No lot allocation is needed in analytics, and nothing is double counted (proven by a test that closes through the real `PortfolioService`).
- The schema has **no commission/fee field and no FX rate**, so analytics cannot include fees and never converts currency. Currency = `TradingCurrency.Resolve(symbol)` (same as #3).
- Unrealized (Portfolio store) = `(live quote - cost) x shares`; manual holdings use `ManualMarketValue`.
- #3 effectiveness engine (`CloseOutcomeCalculator`, `CloseDecisionEffectivenessService`) and the immutable `TransactionFinalActionSnapshot` were reused unchanged in behaviour.
- **No DB migration is required** and none was created. No FINAL ACTION engine, EOD persistence or backfill was touched.
- No material accounting ambiguity was found, so no stop-and-ask was needed.

## 2. What was built

### Backend
- `Services/PerformanceAnalyticsService.cs` (+ `TransactionAccounting`): `GET /api/analytics/performance` (view Closed/Open/Combined, role, source, ticker, account, currency, from/to, asOf). Returns per-currency totals, per-source rows, all detail rows, filter options and the attribution policy.
- `Models/PerformanceAnalyticsModels.cs`: DTOs.
- `CloseDecisionRowDto` extended (additive, defaulted): `Account`, `EntrySource`, `AgeDays`, `SinceCloseDays`, `FinalActionAtClose` (from the existing snapshot).
- `AnalyticsController`, `Program.cs` registration.

### Frontend
- `features/analytics`: `/analytics` with tabs **Performance** and **Close Decision Effectiveness** (single **Analytics** item in the existing **Insights** menu).
- `shared/analytics-grid`: one reusable Material grid (see section 4) and `AnalyticsFormatService` (formatting + demo masking in one place).
- `core/store/performance-analytics.store.ts` + `performance-analytics-api.service.ts` (NgRx signalStore pattern); Close Effectiveness reuses the existing `CloseDecisionStore`.
- `grid-registry.ts`: four new grids (column selector/handset priorities).
- Two charts: `analytics-bar-chart` + pure view models in `analytics-charts.ts` (no new dependency).
- Portfolio: **+ Position** and **Close Position** in the Actions column (Signal Tracker two-row design).

## 3. Decisions that affect financial correctness

| Topic | Decision |
|---|---|
| Closed trades | One CLOSE row = one closing transaction (the quantity actually closed). Partial sales of one holding count once per sale. "Fully closed positions" is not reported. |
| Source attribution | Closed -> **closing** source; Open -> **entry** source; entry source also shown on closed rows. Combined shows realized and unrealized side by side per source with no blended per-source total (policy text shown in the UI). |
| Win rate vs profitable | Win rate = profitable closing transactions only. For open lots the metric is labelled "Currently profitable", never a win rate. |
| Currency | Totals, footers and charts are per currency; CAD and USD are never added. |
| Unpriced open lots | Shown as "Price unavailable", excluded from totals, counted in the card subtitle. (Portfolio falls back to cost for these; analytics deliberately does not invent a 0 gain.) |
| Manual holdings | Included using the Portfolio's manual valuation rule for reconciliation. |
| Dates | `from/to` filter transaction dates (close date for closed, open date for open). `asOf` is a separate reporting date. |
| Historical valuation | Closed results honour `asOf` (closes after it are excluded). Open/Combined for a past `asOf` return an **explicit limitation** and no open values; current prices are never mixed with a historical date. Holdings/price snapshots good enough to value past holdings were not found. |
| FINAL ACTION | Transactions keeps FINAL ACTION AT TRADE (unchanged). Close Effectiveness shows **Final Action at Close** from the same snapshot; missing evidence is **N/A**, never HOLD. |
| AGE / SINCE CLOSE | Same definitions as Transactions (closed: close - open; open: reference - open; SINCE CLOSE: days since close, null if future/undated). Backend helper + parity test. |
| Options | Out of scope: analytics cover stock transactions (as #3 does). |

## 4. Material grids (screenshot requirement)

Every analytics table is a `mat-table` via `app-analytics-grid` with: matSort (nulls last), global search, **per-column filters** (text contains; numeric `>5`, `<=-2`, `1..10`), `mat-paginator`, **column selector** (`app-grid-column-btn` + GRID_REGISTRY), CSV/Excel export, totals footer, handset cards (`appResponsiveTable` + mobile sort/"show all fields").

Grids: `analytics-performance-sources`, `analytics-performance-details`, `analytics-close-sources` (Decision Source / Role toggle), `analytics-close-details`.

Full-dataset semantics: filtering, sorting, **footer totals and exports operate on the complete filtered set**, not the visible page (tested). Totals sum backend-computed per-row amounts by currency (`sumByCurrency`); no frontend recomputation of P/L. Server data is the full set for the page-level filters; grid-level filters are client-side over it.

## 5. Charts
1. Realized vs Unrealized P/L by Decision Source (one currency at a time, built from the rows of the by-source grid, so grid filters apply; click = filter the grid).
2. Favorable vs Unfavorable closes by Decision Source (built from the rows of the individual-closes grid).

Deferred (as approved): the three other concepts, and any monthly history (no reliable snapshots; nothing fabricated).

## 6. Transactions area
Retained as is: the old Transactions -> Analytics (decision performance + CDE) stays until you accept the new screens and the numbers reconcile. **Cut-over pending your acceptance**: then replace that toggle with a link/redirect to `/analytics` and retire the legacy `decision-performance` block so only one calculation path remains. (The legacy block reports % return only and ignores quantity/currency; it was intentionally not reused.)

## 7. Portfolio actions
- **+ Position**: existing Add Stock dialog prefilled with ticker, company, account, role and decision source; saving always creates a new OPEN lot (history untouched).
- **Close Position**: new `SwingClosePositionService.openForLot(id)` opens the existing Edit Position dialog on exactly the clicked lot (own account, role, quantity); full/partial close, validation and `PortfolioStore.updateItem` unchanged; lot-allocation rules not modified. Not offered for manual, closed or empty lots.
- Visible to users who can write; hidden for others.

## 8. Tests and verification

| Suite | Before | After |
|---|---|---|
| Backend `dotnet test` | 1666 pass / 6 skip | **1678 pass** / 6 skip (+12 `Pm039PerformanceAnalyticsTests`) |
| Frontend `ng test` | 784 pass | **799 pass** (+15: grid logic, charts, `openForLot`, details content) |
| Playwright (4 projects) | - | **1133 passed, 187 skipped, 0 failed** (full suite incl. new `analytics-pm039.spec.ts`, re-run after the Details change) |
| `ng build` | - | success (only pre-existing settings-section SCSS budget warning) |

Backend coverage: partial closes, real partial close through `PortfolioService` (realized 80 + unrealized 60, quantity 100 conserved), multiple accounts, currency separation, filtered totals, source attribution (closing vs entry), open valuation with missing quotes, Combined policy, past `asOf` limitation, transaction vs reporting date independence, AGE/SINCE CLOSE vectors, user scoping, input validation, FINAL ACTION AT CLOSE = Unavailable/no HOLD.

E2E: tabs, Material grids/paginator/footer/column selector (desktop/tablet), cards + mobile controls (handsets), column filter vs totals, Combined chart drill-down, past-date limitation, FINAL ACTION AT CLOSE N/A, no horizontal overflow, Portfolio actions. Defects found and fixed during testing: required-input read before grid init (chart bound to grid), registry columns not defined for a view, zero-width chart buttons, tab labels on 360px.

## 9. Deviations from the prototype
- Real Angular Material components, theme, filter panel pattern, demo masking and grid registry instead of the HTML/JS.
- Prototype's blended per-source "Combined P/L" column is intentionally absent (attribution policy). Its currency selector became per-currency groups.
- Prototype "Details" modal: **restored after review** as a read-only Details dialog (pinned Details column on both detail grids) showing execution, post-close outcome and FINAL ACTION provenance (session, role, evaluated at, correction note; N/A with reason when absent) for Close Effectiveness, and cost/price/P/L/valuation basis/fee-FX note for Performance. No existing transaction-details dialog existed (only notes and an editable Edit Position), so a small read-only Material dialog was added.
- Prototype used illustrative numbers; production values come only from the backend.

## 10. Limitations / follow-ups
- Past-date Open/Combined valuation (needs reliable historical holdings and price snapshots; would be a separate approved change).
- Commissions/fees and FX are not in the data model, so they are not in realized P/L.
- Manual UI acceptance and numerical reconciliation against your live database are still **your step** (the live DB was not touched). Suggested check: Performance -> Closed realized total per currency equals the Transactions page CLOSED "Realized Gain/Loss" total for the same filters.
- Spec note: the full #39 functional prompt was not in the repo (GitHub #39 is an unrelated PR); the implementation follows the prototype and the approved adjustments A-H.

## 11. Files
Backend: `Services/PerformanceAnalyticsService.cs`, `Models/PerformanceAnalyticsModels.cs`, `Services/CloseDecisionEffectiveness.cs`, `Controllers/AnalyticsController.cs`, `Program.cs`, `Tests/Pm039PerformanceAnalyticsTests.cs`.
Frontend: `features/analytics/*`, `shared/analytics-grid/*`, `core/models/analytics.models.ts`, `core/services/performance-analytics-api.service.ts`, `core/store/performance-analytics.store.ts`, `core/store/grid-registry.ts`, `core/models/portfolio.models.ts`, `core/services/swing-close-position.service.ts`, `features/portfolio/*` (page + add-stock dialog), `shared/layout/layout.component.ts`, `app.routes.ts`, specs, and `e2e/` (spec, fixtures `performance.ts`, `close-decisions.ts`, `mock-api.ts`).
