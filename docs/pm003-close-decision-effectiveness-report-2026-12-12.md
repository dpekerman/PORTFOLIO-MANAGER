# Backlog #3 — Close Decision Effectiveness: Implementation Report

**Branch:** `feature/pm-003-close-decision-effectiveness` (from `develop`) · **Date:** 2026-12-12
**Status:** local implementation and isolated verification complete. **Nothing committed, pushed, merged, deployed or migrated on the live database.**
**Recommendation:** **PASS — #3 can be closed for development** (see §11 for the final-acceptance corrections; deployment, live migration and real-data UAT remain separate).

---

## 0. Approval and safety

| Item | Result |
|---|---|
| Liz's approval of #3 | **Not independently verifiable** — no master backlog file exists in the repo, `docs/`, or the user's Documents/Desktop/Downloads, so nothing shows that Liz approved #3. Implementation proceeded under the **owner's explicit in-chat authorization** only. Liz's approval must not be recorded as given unless authoritative evidence is produced. |
| Pre-implementation DB backup | `artifacts\PortfolioManagerLocal_pre-pm003_20261212.bak` (96.5 MB, copy-only, `RESTORE VERIFYONLY … WITH CHECKSUM` = valid; `artifacts/` is git-ignored) |
| Live database | Read-only. Confirmed after all work: live DB has **no** `TransactionFinalActionSnapshots` table; last applied migration is still `20261212145634_AddSwingPriceAlerts`. |
| Isolated database | Backup restored as `PortfolioManagerPm003Verify` (new files), migration applied, verified, rolled back, then **dropped**. |
| Live market scans / notifications | None. Tests use a fake market-data provider; no Yahoo calls were made. |

## 1. Audit findings (before coding)

**Transaction identity.** `PortfolioItems` rows are **lots**, not positions. A closing event is a `CLOSE` row: its `Shares` is the quantity actually sold, `ClosingPrice` the execution price, `CloseDate` a **date only** (no execution time), `HoldingRole`/`DecisionSourceClosed` live on the row. A partial close edits the original row to `CLOSE` with the sold quantity and auto-creates a **new OPEN row** for the remainder (`PortfolioService.UpdateAsync`), so one economic sale = one CLOSE row; partial closes cannot double count. Multiple accounts/lots produce separate CLOSE rows and are **not merged** (no stable parent id exists to prove they are one execution). Re-opened positions are new rows/episodes. The CLOSE row's role can be corrected later through an audited path (`ApplyRoleCorrectionAsync`), so "historical role" = the row's role.

**Historical prices.** There is **no persisted per-symbol price table**. The only source is `IMarketDataProvider.GetDailyClosesAsync` (Yahoo, 2-year daily series, split-adjusted `close`, not dividend-adjusted, series symbol verified). So coverage = ~2 years back; older closes → *Unavailable*. A rule-based exchange calendar (`TradingCalendar`: TSX/NYSE holidays, early closes, completed-session logic) already exists and is reused.

**Historical FINAL ACTION.** The authoritative persisted evidence is the Signal Tracker table `SignalAuditEvents` (`SignalType = "FA:<id>"`) with `Symbol`, `Role`, `UserId`, `SignalDate` (session), `CapturedAtUtc`, `Origin` (Live / Backfill / InitialBaseline), `EligibilityStatus`, lifecycle (`Status`, `EpisodeEndedDate`). The Final Action engine itself is recomputed on demand and keeps **no** history, so it can never be replayed. Tracker rows exist only for audited actions, so **absence of a row means "unknown", not HOLD**.

**Existing Analytics.** `AnalyticsService.GetDecisionPerformanceAsync` (win rate / avg return by Decision Source) and the Transactions page Analytics tab were kept untouched and extended.

## 2. Historical FINAL ACTION AT TRADE — mechanism and provenance

New additive table **`TransactionFinalActionSnapshots`** (unique index on `TransactionId`): status (`Captured`/`Unavailable`), unavailable reason, FinalActionId + label, evaluation timestamp (`EvaluatedAtUtc`), evaluation session, role at trade, source `SignalAuditEvents.Id` + origin, **execution date** (`ExecutionTimeKnown = false`), **recording time** (`RecordedAtUtc`) kept separate, capture method (`AtRecording` | `HistoricalLink`), rule version.

* **Captured when a closing transaction is recorded**: `PortfolioService.AddAsync` (new CLOSE) and the `OPEN → CLOSE` transition in `UpdateAsync` (incl. the partial-close lot only). Later edits never touch it; capture is idempotent (unique index + existence check).
* **Resolver rules** (`FinalActionAtTradeResolver`, pure): same user and exact listing symbol; **same Role** as the closing row; evaluation session **strictly before** the execution date **and** persisted before Toronto-midnight of that date (a same-day evaluation is never accepted because execution time is unknown); `EligibilityStatus = Verified`; origin Live or InitialBaseline only (**Backfill-origin rows rejected**); evaluation not lapsed (`EpisodeEndedDate`/terminal status before execution); two different actions on the same latest session → `Ambiguous`. Otherwise **Unavailable** with a reason.
* **Immutability / corrections**: snapshot never updated. If the transaction's date, symbol or role is corrected afterwards, the grid shows a `†` and tooltip ("original value kept") — an explicit trail rather than a silent change. Deleting a transaction removes its snapshot.
* **Existing history**: read-only linking via admin endpoint `POST /api/close-decisions/final-action-at-trade/backfill?dryRun=true` (default dry run, never overwrites, **not run on live**).
* **Grid**: optional column **FINAL ACTION AT TRADE** beside *Decision Source — Closed*, hidden by default (existing column selector), sortable, exported, read-only (not in any edit dialog), shown only on CLOSE rows; not an Analytics grouping.

## 3. Close Decision Effectiveness — calculation rules

Endpoint `GET /api/close-decisions/effectiveness?role&period&toDate&customDate&closedFrom&closedTo&groupBy`.

* **Event** = each CLOSE row (actual quantity sold, historical role, listing symbol/currency). Excludes manual/ticker-less rows, non-positive price/qty.
* `PostClosePct = (Future − Exec) / Exec × 100` · `AvoidedPct = −PostClosePct` · `AvoidedValue = (Exec − Future) × QuantitySold` (price-only; no dividends, taxes, costs).
* **Statuses:** Favorable (future < exec), Unfavorable (>), Flat (equal at 4 dp), Pending (horizon not complete), Unavailable (missing/incomparable evidence), Excluded (Custom only: close on/after the evaluation session). Only Favorable/Unfavorable/Flat are in the denominator; no data → **N/A**, never 0%.
* **Sessions:** exchange-calendar sessions (TSX/NYSE by listing), not calendar days. 5D/10D/30D = 5/10/30 completed sessions after the close; **3M = 63, 6M = 126 (approximate, labelled)**. Verified across a weekend + Good Friday (Mon 2026‑03‑30 + 5 sessions = 2026‑04‑07).
* **To Date** is a strict cutoff (`min(ToDate, last completed session)`); a horizon ending after it is **Pending**. **Custom** = every close valued at the latest session on/before the chosen date (also capped by To Date), not a session horizon.
* **Price comparability → otherwise Unavailable (never estimated):** see the corrected policy in §11 (the original ±20% close-vs-sale rule was replaced). Also required: close date is a trading day with a provider bar; target bar exists; provider currency equals the listing currency (NVDA.TO vs NVDA USD can never be compared).
* **Currency:** dollar impact in the listing currency; totals are per currency (`avoidedValueByCurrency`); CAD and USD are never added. Dollar sorting is disabled while both currencies are present.
* **Role filter:** `Swing` = role "Swing"; `Non-Swing` = any other **non-empty** role; roleless rows appear only under *All* (never guessed). Breakdown by Decision Source (`DecisionSourceClosed`) or Role.
* **Performance:** one provider fetch per symbol, cached 15 min server-side; sorting is client-side with no request.

## 4. UI (Transactions → Analytics; no new page/chart)

Existing summary cards/table kept (the table is now wrapped for phones). New **Close Decision Effectiveness** section: Role (All/Swing/Non-Swing), Performance after close (5D/10D/30D/3M/6M/Custom, note that 3M/6M are approximate), Custom date picker (native calendar input, shown only for Custom), To date, Closed from/to (**reuses the page's existing Transaction Date From/To signals**, no duplicate state), Effectiveness by (Decision Source | Role); three metrics with "N of M eligible closes", Eligible/Flat/Pending/Unavailable (+ "not yet observable") counts, per-currency price-only avoided value; breakdown table; **Individual Close Decisions** (Ticker only, Closing Decision Source, Post-close result "−6.2% stock move / +C$420.00 avoided", green/red, Pending/Unavailable shown as status). Default order = worst outcome first (largest rise); `% move` and `$ impact` header sort buttons with `aria-sort`. Money honours demo mode (`dv()` + blur class). Verified at 360/384px (no horizontal overflow), tablet, desktop.

## 5. Files changed

**Backend** — new: `Models/TransactionFinalActionSnapshot.cs`, `Services/FinalActionAtTrade.cs` (resolver, capture, backfill), `Services/CloseDecisionEffectiveness.cs` (calculator + service + DTOs), `Controllers/CloseDecisionsController.cs`, migration `20261212164231_AddTransactionFinalActionSnapshots` (additive: one table + unique index). Modified: `Data/AppDbContext.cs` (+ model snapshot), `Models/Dtos.cs` (`PortfolioItemDto.FinalActionAtTrade`, optional last parameter), `Services/PortfolioService.cs` (capture, DTO enrichment, snapshot cleanup on delete/restore), `Program.cs` (DI).
**Frontend** — new: `core/services/close-decision-api.service.ts`, `core/store/close-decision.store.ts` (+ spec), `core/close-decision-logic.ts`. Modified: `portfolio.models.ts`, `portfolio.store.ts` (keeps the snapshot on edit), `grid-registry.ts` (optional column; grid opts into `respectDefaultHiddenWhenUnsaved` so desktop layout is unchanged), transactions page `.ts/.html/.scss`, `transactions-logic.ts` (+ spec; export column after *Decision Source - Closed*).
**Tests** — `Pm003CloseDecisionTests.cs`, `Pm003IsolatedDatabaseTests.cs`, `e2e/close-decisions-pm003.spec.ts`, `e2e/fixtures/close-decisions.ts`, mock/fixture updates, one existing assertion updated (`business-requirements.spec.ts`: CSV header now includes the new column).

## 6. Test results (initial run — superseded by the final full regression in §11.4)

| Suite | Result |
|---|---|
| Backend xUnit (whole solution) | **1662 passed, 0 failed, 4 skipped** (pre-existing SQL-Server opt-in tests). 37 of the passes are the new `Pm003CloseDecisionTests`. |
| Backend isolated-copy test (`Pm003IsolatedDatabaseTests`, env-gated, skipped elsewhere) | **1 passed** against the restored copy |
| Angular unit (Vitest) | **783 passed, 0 failed** (84 files; includes new store/sorting specs) |
| Playwright (4 projects: desktop-chrome, tablet, mobile-s21, mobile-s23; API mocked) | Full run: **1095 passed, 181 skipped, 4 failed** — the 4 failures were one existing CSV-header assertion made stale by the intentional new export column (one per project). Assertion updated; affected specs re-run: **64 passed, 0 failed**. New spec: **22 passed, 2 skipped** (phone skip for the column chooser). |
| `ng build` / `dotnet build` | succeed, 0 warnings from changed code |

New backend coverage: resolver (before/after execution, same-day, late persistence, role/listing/user mismatch, unverified, backfill origin, lapsed, ambiguous), capture through the real flow (immutability across later EOD events, idempotency, correction flag, OPEN→CLOSE partial lot only, Unavailable), backfill (dry-run/real/second run), SQLite unique-index duplicate prevention, calendar horizons (5/10/30/63/126, weekend + Good Friday), favorable/unfavorable/flat, partial-quantity dollars, Pending, strict To Date, Custom (weekend date, exclusion, To Date cap), missing history/bars/reference bar, non-trading close date, currency mismatch, split re-base, TSX vs US vs CDR, service filters/grouping/zero-eligible N/A/closed range/CAD-USD separation/cache (one fetch per symbol)/user isolation.

## 7. Historical attribution coverage (isolated restored copy of today's data)

Closing transactions: **100**. Attributable (Captured): **5**. Unavailable: **95** — `NoPersistedEvaluation` 86, `EvaluatedAfterTrade` 5, `RoleMismatch` 3, `NotInEffect` 1. Raw output: `artifacts\pm003-isolated-coverage.txt`. Financial rows were fingerprinted before/after backfill (unchanged); backfill idempotent (second run links 0).
This low number is the honest result of the rule that a recommendation must have been persisted before the trade; FINAL ACTION is not historized elsewhere, and the Signal Tracker only records audited actions. It will improve for **new** trades going forward.

## 8. Migration verification

Forward migration applied and **rolled back** (`database update 20261212145634_AddSwingPriceAlerts`) on the isolated restored copy; table created/dropped, 100 CLOSE rows intact. Live database untouched. **To adopt:** run `dotnet ef database update` against the live DB only after your explicit approval; optionally then call the backfill endpoint (dry run first).

## 9. Limitations / decisions to review

1. **Approval not verifiable** in-repo (§0).
2. **Price history = Yahoo, ~2 years, in-memory cached; not persisted.** Closes older than ~2 years, delisted symbols, or provider failures show *Unavailable*. A persisted history store would be a separate backlog item.
3. **Split handling is validate-and-reject**, not adjust: a post-sale split makes that close *Unavailable* (`PriceBasisMismatch`, ±20% tolerance). Dividends/distributions, taxes and costs are excluded (price-only).
4. **Date-only executions:** all closes are treated as time-unknown, so a same-day evaluation never qualifies.
5. **FINAL ACTION history is sparse** (§7); `Backfill`-origin tracker rows are deliberately not trusted.
6. A CLOSE reverted to OPEN and re-closed keeps its original snapshot (flagged `†`); deletion removes it.
7. Analytics loads lazily when the tab opens (provider reads), not at app start — a deliberate deviation from "`onceAuthenticated` first load".
8. The Closed from/to inputs on Analytics share state with the Transactions page filters (intentional reuse).
9. Roleless closes are only in *All*.
10. Pre-existing `NU1902/NU1903` package vulnerability warnings are unrelated and untouched.

## 11. Final acceptance corrections (2026-12-12, after review)

**Verdict: PASS.** No new functionality; no redesign.

### 11.1 Price comparability (replaces the ±20% rule)
* A percentage gap alone is no longer evidence of anything. The sale price is compared with the **same session's own high/low range** (±1% slack). Inside the range = comparable, **however large the intraday move** (a stock that fell 25% in the day still passes).
* Outside the range, or no OHLC range to check: **Unavailable** — never adjusted or estimated:
  * `PriceBasisMismatch` = confirmed-looking split/consolidation: the gap matches a common split ratio (1.5, 2, 3, 4, 5, 8, 10, 15, 20 and inverses, ±12%).
  * `PriceBasisUncertain` = suspicious but inconclusive (not split-like). Distinct reason and UI label.
* Currency mismatch remains a separate hard `CurrencyMismatch` (e.g. NVDA.TO vs USD NVDA).
* **Authoritative corporate-action evidence:** the provider interface exposes only daily OHLC closes, no split/action feed. The split-like label is an inference used only to choose the *reason*; both outcomes are Unavailable. A real corporate-action source is a limitation / future item, not added here.
* New focused tests: large legitimate intraday move passes; real 2:1 split and 1-for-10 consolidation → `PriceBasisMismatch`; out-of-range non-split gap → `PriceBasisUncertain`; no OHLC range → uncertain (or mismatch if split-like); rounding slack boundary.

**Real-data classification of the 100 existing closes** (isolated restored copy; read-only public Yahoo chart requests for the symbols involved; live DB not touched):

| Horizon | Eligible | Pending | Unavailable (reasons) |
|---|---|---|---|
| 5D | 86 | 3 | 11 — `CloseDateNotTradingSession` 5, **`PriceBasisUncertain` 5**, `NoReferenceBar` 1 |
| 30D | 70 | 20 | 10 — `CloseDateNotTradingSession` 5, `PriceBasisUncertain` 4, `NoReferenceBar` 1 |
| 6M | 0 | 95 | 5 — `CloseDateNotTradingSession` 5 |

**`PriceBasisMismatch` (confirmed split-like): 0 of 100.** Suspicious-but-inconclusive (`PriceBasisUncertain`): 5 at 5D (4 at 30D). 5 closes are dated on a non-trading day (data-entry issue, shown as Unavailable, not guessed). Raw output: `artifacts\pm003-price-basis.txt`.

### 11.2 FINAL ACTION coverage and wording
* Accepted as verified: **5 Captured / 95 Unavailable**; snapshots remain immutable, nothing manufactured.
* Grid tooltip for Unavailable now reads: "No historical recommendation evidence was recorded for this trade (<reason>). This is missing evidence, not a HOLD recommendation." (unit-tested). The cell itself shows *Unavailable* in italics.

### 11.3 Documented limitations (not extra scope)
Yahoo daily history is fetched on demand (~2 years, cached 15 min in memory) and **not persisted**; results older than ~2 years become Unavailable and historical analysis may not be perfectly reproducible over time. Persisted price history / a corporate-action feed are future improvements.

### 11.4 Final regression (after all changes, run once more in full)
| Suite | Result |
|---|---|
| Backend xUnit (full solution) | **PASS — 1666 passed, 0 failed, 6 skipped** (4 pre-existing SQL opt-in + 2 new env-gated isolated-DB tests, which passed when run explicitly against the restored copy) |
| Angular unit (Vitest) | **PASS — 784 passed, 0 failed** (84 files) |
| Playwright full suite, 4 projects | **PASS — 1099 passed, 0 failed, 181 skipped** (re-run in full after the CSV-header assertion fix) |
| Financial accounting | No regression: all existing transaction/P&L/cash/risk/swing/signal/Final Action backend tests pass; isolated-copy fingerprint of every transaction row (quantity, cost, price, dates, role, type) was identical before/after backfill; live DB unchanged (no new table, 100 CLOSE rows, last migration still `AddSwingPriceAlerts`). |

Isolated databases were dropped after use. No commits, pushes, merges, deployments or live migrations. Branch `feature/pm-003-close-decision-effectiveness` holds uncommitted working-tree changes only.

### 11.5 Recommendation
**#3 can be closed for development.** Remaining, tracked separately: Liz's sign-off evidence, live migration + optional backfill (dry run first), deployment, real-data UAT, and the two limitations in §11.3.

---

## 10. Manual UAT scenarios

1. **Core metrics.** Transactions → Analytics. Leave Role = All, Period = 5D. Check: three metrics show counts "N of M eligible closes"; Eligible/Flat/Pending/Unavailable line adds up; pick a favorable row (e.g. sold at 50, 5 sessions later 45) and confirm "−10.0% stock move / +$… avoided" equals (50−45)×quantity sold. Switch Role to Swing, then Non-Swing, and confirm the population changes. Toggle *Effectiveness by* Decision Source ↔ Role.
2. **Horizons and cutoffs.** Choose 6M: recent closes show *Pending*, not 0%. Choose Custom, pick a past date: only closes before that date appear; set *To date* earlier than the custom date and confirm the valuation date is capped. Sort the results by `% move` ascending/descending and confirm Pending/Unavailable rows stay last; with both CAD and USD closes present, `$ impact` sorting is disabled and totals are shown per currency.
3. **FINAL ACTION AT TRADE.** Grid → Configure columns → enable *Final Action at Trade* (hidden by default). Record a new Swing close dated today for a ticker that has an earlier audited FINAL ACTION in Signal Tracker with the same role: it shows that action; hovering explains it was recorded before the trade. Record one with no earlier evaluation (or a different role): it shows *Unavailable* with a reason. Later change the position's role/date: the original value stays and a `†` appears. Confirm the column is absent from edit dialogs and is included in CSV/Excel export.
