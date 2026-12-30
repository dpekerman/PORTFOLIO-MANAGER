# PM-009 Trading Decisions — Phase 1, Phase 2 and Pre–Phase 3 Enhancements

## Summary

PM-009 is implemented on `feature/pm-009-trading-decisions` through Phase 2 and the separately approved pre–Phase 3 UI/UAT enhancement tranche. No Phase 3 automatic technical levels, Phase 4 intraday monitoring, Phase 5 email, broker-order functionality, production deployment, Git staging/commit/push/merge, or trading-policy changes were performed.

The feature is:

- an independently routed `Insights -> Trading Decisions` page;
- a backend-composed board of authoritative Action Center decisions and advisory Trading Opportunities candidates;
- a persistent, owner-scoped manual-plan feature with four verified initial plans;
- a compact responsive Material grid with details, filtering, sorting, column selection, exports and existing workflow links;
- full-width details rendered as an expandable `mat-table` detail row directly under the selected ticker, not after the grid;
- a quote-only refresh that never recomputes FINAL ACTION or technical evidence.

## Status at a glance

| Area | Status |
|---|---|
| Phase 1 standalone board | Complete |
| Phase 2 persistent manual plans | Complete |
| Four approved owner plans | Complete, 4 active |
| Pre–Phase 3 BUY landing / filter preservation | Complete |
| Set My Plan / Edit My Plan and 8 templates | Complete |
| CSV / XLSX export | Complete |
| Existing Add Position / Manage Risk workflow links | Complete where existing safe context is available |
| Light-theme desktop/tablet/mobile UAT | Complete |
| Personal Watch Level field/migration | Deferred; requires separate approval |
| Phase 3/4/5 | Not started |

## Phase 1 implemented

### Backend read model

- Added an authenticated `/api/trading-decisions` read model composed by the backend.
- Reused `OpenDecisionsService` for authoritative Entry/Add and Trim/Exit/Risk Review rows.
- Reused the latest immutable Trading Opportunities snapshot for Candidate Action, setup/structure evidence and qualifying BUY WATCH / REVERSAL WATCH rows.
- Kept Final Action, Candidate Action and WATCH provenance distinct.
- Added a quote-only `POST /api/trading-decisions/refresh-quotes`.
- Added daily system-row hiding with stable source identity and Toronto board date.
- Preserved source action, technical session and quote timestamps as separate evidence.
- Added no database schema in Phase 1.

### Frontend board

- Added the lazy-loaded Insights route and navigation.
- Added exactly three summary cards in the order BUYs, Exits and Manual Plans.
- Added sorting, search, category/role filters, 10/20/All limits, configurable columns, row selection and responsive cards.
- Added expanded reasons/evidence/levels/next-condition/risk details in a multi-template table row immediately following the selected data row. Collapse removes only that detail row, including in handset card mode.
- Used demo masking for displayed financial values.
- Kept the Dashboard unchanged.

## Phase 2 implemented

### Persistence and API

Added the `TradingDecisionPlan` entity with:

- authenticated `UserId`;
- listed symbol/company and analysis identity fields;
- Swing / Non-Swing role;
- BUY / ADD / SELL / TRIM / PROTECT / WATCH intent;
- exact Manual Action;
- optional entry, target, stop, percentage and quantity;
- currency, next condition, notes and illustrative status;
- active/archive lifecycle;
- relationship key and optional related-plan identity;
- quote snapshot/provenance fields;
- created/updated timestamps;
- SQL Server rowversion.

API operations:

- `GET /api/trading-decisions/manual-plans`
- `POST /api/trading-decisions/manual-plans`
- `PUT /api/trading-decisions/manual-plans/{id}`
- `POST /api/trading-decisions/manual-plans/{id}/archive`
- `POST /api/trading-decisions/manual-plans/{id}/restore`
- `POST /api/trading-decisions/manual-plans/reconcile-approved`

All reads and mutations are scoped to the authenticated owner. The approved-plan reconciliation additionally checks a verified owner identity stored outside source control in local user-secrets; Admin authentication alone is insufficient.

### Data integrity

- Active uniqueness is `(UserId, Symbol, Role, Intent, ManualAction)` with an `IsActive = 1` filtered unique index.
- Swing and Non-Swing plans of the same ticker can coexist legitimately.
- Stale rowversion returns conflict.
- Archive preserves history.
- Restore checks concurrency and active duplicates.
- No manual-plan operation writes Portfolio, Watchlist, transactions, Signal Tracker or broker records.

### Four approved initial plans

Verified for the intended local data owner:

| Ticker | Intent | Manual action | Target | Other |
|---|---|---|---:|---|
| MDA.TO | TRIM | TRIM 25% | CAD 48.00 | 25% |
| BCE.TO | TRIM | TRIM ON STRENGTH | CAD 34.00 | Illustrative/unvalidated |
| CP.TO | SELL | REDUCE / ROTATE | Not set | Rotation source |
| CNR.TO | BUY | BUY REPLACEMENT | Not set | Rotation replacement |

CP.TO and CNR.TO are linked. Reconciliation was rerun and produced `0 created`, `4 unchanged`, `0 issues`. The other local user has zero PM-009 manual plans.

### Board integration

- Manual-only rows and combined system/manual rows are composed on the backend.
- A manual BUY never increments the confirmed App BUY count.
- Manual Plans count is active plan entities, not visual row count.
- Combined rows preserve system and manual identities/actions.
- `Hide system for today` and `Archive plan` are distinct operations and preserve the unaffected source.
- Quote-only Refresh includes manual-plan symbols even when they are not held or watched.
- Signed distances to user-entered Entry/Target/Stop are calculated only from comparable listing-quote/manual-level currency.

## Pre–Phase 3 enhancements implemented

### BUY default landing and state preservation

- Fresh Trading Decisions navigation selects BUYs.
- Only confirmed application Entry/Add rows are initially visible.
- WATCH and manual-only BUY rows are excluded.
- The exact empty state is:
  - `No confirmed application BUY decisions for this board date.`
- Refresh Quotes, sorting, Details, row limit, create/edit/archive/restore and in-page board reload preserve the current user-selected filter.
- Full filtered/sorted matches are retained separately from the visible Top 10/20 projection for export.

### Set My Plan / Edit My Plan

The manual-plan dialog now supports:

1. BUY Starter Position
2. ADD on Pullback
3. TRIM Partial / On Strength
4. SELL / EXIT
5. PROTECT / Hold + Raise Stop
6. WATCH for Confirmation
7. REDUCE / ROTATE
8. CUSTOM

Templates are presentation conveniences: they fill only canonical Intent and Manual Action. They never invent quantity, percentage, prices, stops or targets.

System rows without a plan expose `Set My Plan`; existing plans expose `Edit plan`. The dialog pre-fills ticker/company, role, currency and authoritative app context. The application FINAL ACTION remains read-only and unmodified.

### Details and provenance

- Application and manual Next Conditions are returned and displayed independently.
- Details identify ticker/company, role, currency and underlying analysis symbol where available.
- Manual plans display exact action/intent, sizing, personal Entry/Target/Stop, signed distances, notes, identity status, relation and timestamps.
- Technical levels remain “Not available” when absent; no Phase 3 calculation is performed.
- Existing/proposed/broker-reported risk evidence remains explicitly labeled.
- Board date, action time, technical evidence time, provider quote time/fetch time and manual updated time remain separate.

### CSV / XLSX export

- Added CSV and XLSX toolbar actions.
- Export uses the complete current filtered/sorted match set, not only the displayed 10/20 rows.
- Includes system/manual provenance, prices, currencies, quote/freshness, levels, plan sizing and timestamps.
- Added a workbook `About` sheet with board date, filter, role, search and row count.
- Demo Mode blocks export.
- Text beginning with spreadsheet formula characters is neutralized; numeric values remain numeric.
- Missing/unverified values remain blank rather than being represented as valid prices.

### Existing trade workflow links

- BUY/WATCH rows can open the existing Add Stock dialog with symbol/company/role prefilled.
- Opening the dialog saves nothing; a normal explicit user submission is still required.
- Owned rows with verified saved account/risk context can open the existing Manage Risk dialog.
- No direct close/order workflow was invented. Exit rows continue through existing Portfolio/Swing review surfaces when their lot/account identity is not safely available on the board.

### Light theme and devices

- The feature uses existing global Material/theme tokens and was UAT captured in light mode.
- Desktop, Pixel Tablet, Samsung S21 384 px and Samsung S23 360 px were tested.
- The Set/Edit dialog, manual/combined row actions, All Fields, archive/restore and exports remain reachable without page overflow.

## Database and backup record

### Phase 2 pre-migration backup

- `D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-pm009-phase2-20261226-180915\PortfolioManagerLocal_PRE_PM009_PHASE2_FULL.bak`
- SHA-256: `E32D6F41547C129C4DABB2A63D17B3495709AC4489CA9039001FDFC3E0C46B73`
- `RESTORE VERIFYONLY ... WITH CHECKSUM`: passed.

### Migration

- Applied to `PortfolioManagerLocal`:
  - `20261226232749_AddTradingDecisionPlans`
- Verified:
  - table exists;
  - rowversion exists;
  - active filtered unique index includes Role;
  - owner/active/update and relationship indexes exist;
  - price/sizing check constraints exist;
  - migration history contains the migration;
  - EF reports no pending model changes.

No additional schema change was required for the pre–Phase 3 enhancement tranche. A distinct `PersonalWatchLevel` field remains deferred because it is not equivalent to Entry, Target or Stop; adding it requires explicit approval, a fresh backup and a generated EF migration.

## Files changed

### Backend

- `backend/PortfolioManager.Api/Controllers/TradingDecisionsController.cs`
- `backend/PortfolioManager.Api/Data/AppDbContext.cs`
- `backend/PortfolioManager.Api/Data/Migrations/20261226232749_AddTradingDecisionPlans.cs`
- `backend/PortfolioManager.Api/Data/Migrations/20261226232749_AddTradingDecisionPlans.Designer.cs`
- `backend/PortfolioManager.Api/Data/Migrations/AppDbContextModelSnapshot.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionModels.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionPlan.cs`
- `backend/PortfolioManager.Api/Program.cs`
- `backend/PortfolioManager.Api/Services/ITradingDecisionsService.cs`
- `backend/PortfolioManager.Api/Services/ITradingDecisionPlanService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionsService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionPlanService.cs`
- `backend/PortfolioManager.Api/TradingDecisions.http`
- `backend/PortfolioManager.Tests/TradingDecisionsServiceTests.cs`
- `backend/PortfolioManager.Tests/TradingDecisionPlanServiceTests.cs`

### Frontend

- `frontend/portfolio-manager-ui/src/app/app.routes.ts`
- `frontend/portfolio-manager-ui/src/app/shared/layout/layout.component.ts`
- `frontend/portfolio-manager-ui/src/app/core/models/portfolio.models.ts`
- `frontend/portfolio-manager-ui/src/app/core/services/trading-decisions-api.service.ts`
- `frontend/portfolio-manager-ui/src/app/core/store/grid-registry.ts`
- `frontend/portfolio-manager-ui/src/app/core/store/trading-decisions.store.ts`
- `frontend/portfolio-manager-ui/src/app/core/store/trading-decisions.store.spec.ts`
- `frontend/portfolio-manager-ui/src/app/features/trading-decisions/` (page, routes, summary cards, grid, details, Add/Edit dialog, Archived dialog, export helper/spec)
- `frontend/portfolio-manager-ui/e2e/fixtures/trading-decisions.ts`
- `frontend/portfolio-manager-ui/e2e/trading-decisions.spec.ts`
- `frontend/portfolio-manager-ui/e2e/responsive-cards-pages.spec.ts`
- `frontend/portfolio-manager-ui/e2e/support/mock-api.ts`
- `frontend/portfolio-manager-ui/e2e/support/routes.ts`

## Tests and UAT

### Backend

- Full final suite: **1,830 passed, 8 skipped, 0 failed**
- PM-009 focused tests cover:
  - system + WATCH composition;
  - quote-only refresh;
  - daily stable hide;
  - manual-only and combined rows;
  - owner isolation;
  - duplicate roles/intent/action;
  - archive/restore;
  - stale concurrency;
  - owner-only approved reconciliation;
  - idempotency;
  - archived-plan preservation;
  - CP/CNR relation.

### Angular

- Full unit suite: **854 passed, 0 failed**
- Production `ng build --configuration production`: passed.
- New tests cover:
  - BUY fresh navigation;
  - no-BUY empty result;
  - filter/sort preservation;
  - manual + combined filtering;
  - export formula neutralization;
  - plan lifecycle state.

### Playwright

Final focused PM-009 enhancement matrix:

- **48 passed, 0 failed** across desktop, Pixel Tablet, S21 384 px and S23 360 px.

Navigation/responsive regressions:

- **166 passed, 74 expected skips, 0 failed** across the same four projects.

Covered:

- fresh BUY landing;
- WATCH/manual exclusion from BUY;
- exact empty BUY state;
- Exits remaining selected after Refresh;
- all eight templates;
- CUSTOM exact wording;
- Add/Edit/Archive/Restore;
- Manual card count 4 and filtered rows;
- combined identities/actions;
- daily system hide;
- CSV/XLSX download;
- existing Add Position prefill/no-save behavior;
- no overflow;
- card/table responsive behavior;
- light-theme screenshots.

### Existing warnings

Build/test output retains pre-existing NuGet vulnerability warnings and unrelated SCSS budget warnings. No new PM-009 SCSS budget warning was introduced.

## Requirement matrix

| Requirement | Status | Implementation | Verification |
|---|---|---|---|
| Default BUY landing | Complete | Fresh store page visit selects Buy; response processing does not reset it | Unit + 4-device Playwright |
| BUY excludes WATCH/manual BUY | Complete | Backend category + Manual source separation | Unit + Playwright |
| Exact BUY empty state | Complete | Grid message supplied by page based on Buy filter | Unit + Playwright |
| All/BUY/Exit/WATCH/Manual filters | Complete | Existing store filters preserved through mutations | Unit + Playwright |
| Search/sort/10-20-All | Complete | Existing store/grid; matching rows separate from display limit | Playwright + responsive suite |
| Inline row expansion | Complete | `multiTemplateDataRows` full-width detail row immediately after selected row; mobile card stays attached to that row | 4-device Playwright + screenshot |
| Persistent manual plans | Complete | EF entity/service/controller | 1,830 backend suite |
| Four approved plans | Complete | Owner-restricted idempotent reconciliation | SQL verification + backend tests |
| Set/Edit plan | Complete | Material Signal Forms dialog | 4-device Playwright |
| Eight templates | Complete | UI-only intent/action templates | 4-device Playwright |
| Archive/Restore | Complete | Lifecycle service + archived dialog | 4-device Playwright |
| Combined rows | Complete | Backend stable match by symbol/role + distinct identities | Backend/store + Playwright |
| Separate Next Conditions | Complete | Application/manual DTO/UI fields | Backend + E2E details |
| CAD/USD/CDR handling | Complete for current evidence | Stored listing/analysis identity and quote basis | Real snapshot smoke + backend tests |
| Quote-only Refresh | Complete | Batched board quote request only | Backend + 4-device E2E |
| CSV/XLSX | Complete | Shared `xlsx` and safe export helper | Unit safety + E2E downloads |
| Existing trade workflow | Complete where safely supported | Add Stock prefill / Manage Risk reuse | 4-device Add Position no-save E2E |
| Demo masking | Complete | Existing DemoModeStore; export disabled in demo mode | Existing pattern + UI code/UAT |
| Responsive support | Complete | Desktop, tablet, S21 384, S23 360 | 214 focused regression passes |
| Personal Watch Level | Deferred | Not equivalent to current Entry/Target/Stop; requires separate schema decision | Explicitly reported |
| Phase 3 levels/intraday | Not started | Out of scope | N/A |

## Screenshots

All screenshots are current light-theme application captures with synthetic, watermarked fixtures:

- `artifacts/pm009-enhancements-ui/desktop-chrome-buy-landing.png`
- `artifacts/pm009-enhancements-ui/desktop-details.png`
- `artifacts/pm009-enhancements-ui/desktop-set-my-plan.png`
- `artifacts/pm009-enhancements-ui/desktop-add-manual-plan.png`
- `artifacts/pm009-enhancements-ui/desktop-manual-plans.png`
- `artifacts/pm009-enhancements-ui/tablet-buy-landing.png`
- `artifacts/pm009-enhancements-ui/tablet-manual-plans.png`
- `artifacts/pm009-enhancements-ui/mobile-s21-buy-landing.png`
- `artifacts/pm009-enhancements-ui/mobile-s21-manual-plans.png`
- `artifacts/pm009-enhancements-ui/mobile-s23-buy-landing.png`
- `artifacts/pm009-enhancements-ui/mobile-s23-manual-plans.png`

## Remaining limitations

1. A separate Personal Watch Level is not present; Entry, Target and Stop remain distinct and no field was repurposed. A later approval requires a new verified backup and EF migration.
2. The board does not invent a direct close-position/order workflow when account/lot context is insufficient. It opens/references existing supported position and risk-management flows only.
3. Existing package vulnerability warnings and unrelated SCSS budget warnings remain.
4. All captured screenshots use synthetic fixtures and are not production evidence of market prices.

## Final stop

Phase 1, Phase 2 and the approved pre–Phase 3 enhancement/UAT tranche are complete. Phase 3 automatic technical levels, Phase 4 intraday monitoring and Phase 5 notifications remain unstarted and require separate approval.

No Git stage, commit, push, merge or deployment was performed.
