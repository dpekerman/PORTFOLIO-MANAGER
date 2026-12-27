# PM-009 Phase 3 — Technical Watch Levels and Trading Decisions UI

## Summary

Phase 3 is implemented, audited and UAT-verified on `feature/pm-009-trading-decisions`. Existing Phase 1/2 functionality, manual-plan persistence, Final Action, Candidate Action, Setup Quality policy, quote-only Refresh and inline row details were preserved.

Phase 3 adds:

- reusable completed-session technical evidence projection;
- per-level watch evidence with classification, provenance and signed distance;
- immutable/versioned manual-only technical snapshot storage;
- explicit, idempotent technical rebuild separate from ordinary quote refresh;
- compact accessible icon actions;
- unmistakable selected filter states;
- technical evidence in the inline expanded row;
- compact technical level summaries in the grid;
- completed-session/CAD-USD-CDR basis safeguards.

No Phase 4 monitoring, Phase 5 notifications, scheduler, broker order, autonomous trade or new Final Action policy was implemented.

## Safety and migration

### Pre-migration backup

- Backup: `D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-pm009-phase3-20261227-062641\PortfolioManagerLocal_PRE_PM009_PHASE3_FULL.bak`
- SHA-256: `11B20684B39CFE0DF4CBF20279414B0B629DD34D217CB97D7312904F3CC0F65A`
- SQL `RESTORE VERIFYONLY ... WITH CHECKSUM`: passed.

### Applied migration

- `20261227114702_AddTradingDecisionTechnicalSnapshots`

The migration was already applied in the local database before this final audit. It was not rolled back, removed or reapplied; the audit treated the existing schema as immutable.

Creates one additive table:

- owner/symbol/analysis identity;
- completed evidence session;
- computed timestamp;
- status and error summary;
- explicit projector/evidence version;
- deterministic 64-character input hash;
- immutable JSON technical snapshot.

Indexes:

- unique `(UserId, Symbol, EvidenceSession, InputHash)`;
- ordered `(UserId, Symbol, EvidenceSession DESC)`;
- primary key `Id`.

### Post-migration audit

The live database was compared with an isolated restore of the verified pre-migration backup. The only schema additions were:

- table `TradingDecisionTechnicalSnapshots`;
- its primary key;
- the ordered `(UserId, Symbol, EvidenceSession DESC)` index;
- the unique `(UserId, Symbol, EvidenceSession, InputHash)` index;
- migration history row `20261227114702_AddTradingDecisionTechnicalSnapshots`.

No pre-existing table, constraint, trigger or index was altered. The restored baseline and live database had matching row counts and aggregate fingerprints for:

- `TradingDecisionPlans` — 5 rows;
- `PortfolioItems` — 167 rows;
- `OptionItems` — 30 rows;
- `WatchlistItems` — 177 rows;
- `CashItems` — 117 rows;
- `TradeEpisodes` — 115 rows;
- `SignalAuditEvents` — 272 rows;
- `DailySignals` — 188 rows;
- `BrokerStopRecords` — 21 rows;
- `TransactionContextSnapshots` — 74 rows;
- `TransactionFinalActionSnapshots` — 7 rows.

`StagedSignals` retained 177 rows and unchanged market/evaluation values. Eleven rows had later `UpdatedAt` timestamps because normal scanner activity re-evaluated the same values after the backup; this is unrelated to the migration. The technical snapshot table contained zero rows at audit time because all active manual-plan symbols were already represented by Opportunity evidence.

The five active owner plans were unchanged: the four Phase 2 approved records (MDA.TO, BCE.TO, CP.TO, CNR.TO) plus the pre-existing ad-hoc `AVGO.TO / WATCH / WATCH for Confirmation`. No plan was seeded, overwritten, archived or reactivated by Phase 3 or this audit.

## Technical architecture

### Reused evidence

The Phase 3 projector uses existing sources:

- immutable `OpportunitySnapshot` records;
- `SetupQualityCalculator` confirmed support/resistance;
- `TradeSetupResolver` setup entry/stop/target;
- `PriceStructureResult` / Current Decision Level;
- breakout and breakdown trigger evidence;
- ATR and reward/risk;
- RSI divergence only as preserved source evidence, not a new decision gate;
- `SecurityAnalysisResolver` for CDR/listing versus underlying identity;
- existing completed-session scanner and throttling.

No formula was duplicated in Angular. The frontend renders the backend technical-level DTO.

### Per-level contract

Each level carries:

- kind;
- classification;
- label;
- lower/upper/anchor price;
- security symbol and currency;
- listing/analysis price basis;
- absolute, percent and ATR distance;
- comparability and unavailable reason;
- source and policy version;
- evidence session and evaluation timestamp;
- reason codes and next condition.

Classifications:

- `VerifiedStructural`
- `ProvisionalHypothesis`
- `UserEnteredPersonal`
- `Unavailable`

### Support is not automatically a buy zone

An ordinary support level remains `Support`. It is emitted as `RetestZone` only when existing completed-session Current Decision Level state supports a support test/approach and the action context supports an entry/retest.

No synthetic zone, target, stop or range is generated.

### Snapshot reproducibility

For manual-only symbols:

- the projector policy version is explicit;
- the SHA-256 input hash is a normalized digest of listing/analysis identity, completed session, projector policy version, completed-session OHLC, ATR/dynamic stop, weekly/channel/Fibonacci evidence, serialized price structure and the projected level evidence;
- scan runtime (`ScannedAt`) and price-structure calculation runtime (`CalculatedAt`) are not part of the hash, while every evidence field and stable projected level remains included;
- the same input reuses the existing immutable snapshot;
- a materially changed input creates a distinct record;
- a materially changed projector policy version creates a distinct record;
- failed/incomplete rebuilds never overwrite the last successful evidence;
- a per-user single-flight guard rejects a concurrent rebuild instead of racing duplicate inserts;
- bounded recent history prevents unbounded growth;
- repeated rebuilds still perform the bounded read-only scan needed to detect corrected same-session evidence, but avoid duplicate writes.

Focused tests verify:

1. identical completed-session evidence hashes identically and reuses one snapshot (two read-only evaluations, one persisted record);
2. changed same-session OHLC produces a different hash and record;
3. changed projector policy version produces a different hash;
4. failed rebuild leaves the last successful snapshot available;
5. concurrent same-user rebuild is rejected and does not insert a duplicate.

### Quote refresh separation

`Refresh Quotes` remains quote-only and never calls the technical rebuild. It updates comparable signed distances for listing-basis levels without re-evaluating technical evidence.

`Rebuild Technical Evidence` is a separate page action. It skips manual symbols already represented by the latest Opportunity snapshot.

Real audit result: all 5 currently active PM-009 manual plans were present in the latest Opportunity universe, so no unnecessary manual-only market-data scan was required.

## Real technical evidence validation

Evidence session: 2026-12-24.

### AVGO.TO

- Holding action: `Exit / Take Profit`
- Candidate: `WATCH / NO CHASE`
- Setup Quality: `Unavailable`
- Entry: CAD 15.065
- Confirmed support: CAD 14.34
- Confirmed resistance: CAD 15.23
- ATR: CAD 0.6444
- No valid proposed stop/target in the current setup.

The symbol, CAD basis and TSX listing match the stored identity. The completed-session quote was CAD 15.065 with quote timestamp `2026-12-24 17:59:27 UTC`; the fetched copy was recorded at `21:45:06 UTC`, while evidence was evaluated at `23:07:27.8397793 UTC`. The key level was a 95-quality resistance test at CAD 15.23. Signed distance from the quote was `+CAD 0.165` / `+1.10%` / `+0.26 ATR` to resistance and `-CAD 0.725` / `-4.81%` / `-1.13 ATR` to confirmed support. Support/resistance dates were 2026-12-22 and 2026-12-21. No proposed stop/target was accepted because the evidence carried `NoValidStop` / `DynamicStopMissing`. The authoritative action remains unchanged.

### CABA

- Holding action: `Add / Staged Entry`
- Candidate: `REVERSAL WATCH`
- Setup Quality: `Poor`
- Analysis currency: USD
- Entry/reference: USD 0.4246
- Confirmed support: USD 0.246
- Confirmed resistance: USD 1.22
- ATR: USD 0.1006
- No valid proposed stop/target in the current setup.

Identity is CABA / CABA on NYSE in USD, with no CDR conversion. The completed-session quote timestamp was `2026-12-24 18:00:00 UTC`; quote fetch `21:45:06 UTC`; technical evidence `23:07:31.2541173 UTC`. The confirmed support/resistance dates were 2026-12-14 and 2026-12-02. Signed resistance distance was `+USD 0.7954` / `+187.33%` / `+7.91 ATR`; support distance was `-USD 0.1786` / `-42.06%` / `-1.78 ATR`. The proposed stop of USD 0.1941 was rejected as `StopOutsideVolatilityBand` and remains unavailable. No key-level buy zone was invented. The authoritative action is retained even though the setup quality is Poor.

### MDA.TO

- Identity: `MDA.TO` / `MDA.TO`, TSX, CAD; direct listing basis.
- Completed-session quote: CAD 46.33 on 2026-12-24 (`18:00:00 UTC`), evaluated `23:07:36.2963887 UTC`.
- Final Action: `Hold`; Setup Quality: `Unavailable`.
- Current Decision Level: 96-quality support / `APPROACHING_SUPPORT` at CAD 45.2842. Signed distance: `-CAD 1.0458`, `-2.26%`, `-0.53 ATR`.
- Confirmed structure: support CAD 41.57 (2026-12-16), resistance CAD 48.55 (2026-12-21), ATR CAD 1.989.
- The manual intent is trim, so ordinary support is not promoted to a buy/retest zone.
- No accepted stop/target; `NoValidStop` / `DynamicStopMissing`.

### BCE.TO

- Identity: `BCE.TO` / `BCE.TO`, TSX, CAD; direct listing basis.
- Completed-session quote: CAD 30.14 on 2026-12-24 (`18:00:00 UTC`), evaluated `23:07:27.948598Z`.
- Final Action: `Stand By`; Setup Quality: `Unavailable`.
- Confirmed support: CAD 29.64 from 2026-11-19; distance `-CAD 0.50`, `-1.66%`, `-0.96 ATR`.
- Confirmed resistance: CAD 31.06 from 2026-12-11; distance `+CAD 0.92`, `+3.05%`, `+1.76 ATR`.
- The Current Decision Level was a neutral `TRANSITION` / `NONE` confluence. The final audit corrected the projector so this is omitted rather than misclassified as invalidation.
- No accepted stop/target; `NoValidStop` / `DynamicStopMissing`.

### CP.TO

- Identity: `CP.TO` / `CP.TO`, TSX, CAD; direct listing basis.
- Completed-session quote: CAD 133.60 on 2026-12-24 (`18:00:00 UTC`), evaluated `23:05:38.4370449Z`.
- Final Action: `Hold / No Chase`; Setup Quality: `Unavailable`.
- Current Decision Level: 88-quality support / channel rail at CAD 132.3697; distance `-CAD 1.2303`, `-0.92%`, `-0.55 ATR`.
- Confirmed support CAD 125.15 (2026-12-16) and resistance CAD 137.66 (2026-12-04), ATR CAD 2.2372.
- No accepted stop/target; `NoValidStop` / `DynamicStopMissing`. Ordinary support remains support, not a buy zone.

### CNR.TO

- Identity: `CNR.TO` / `CNR.TO`, TSX, CAD; direct listing basis.
- Completed-session quote: CAD 176.68 on 2026-12-24 (`18:00:00 UTC`), evaluated `23:06:02.3097027Z`.
- Final Action: `WAIT FOR PULLBACK`; Setup Quality: `Unavailable`.
- Confirmed support: CAD 168.33 from 2026-10-19; distance `-CAD 8.35`, `-4.73%`, `-2.89 ATR`.
- Confirmed resistance: CAD 185.25 from 2026-07-24; distance `+CAD 8.57`, `+4.85%`, `+2.96 ATR`.
- The Current Decision Level was neutral `TRANSITION` / `NONE` and is not emitted as an invalidation after the audit correction.
- No accepted stop/target; `NoValidStop` / `DynamicStopMissing`. The manual `BUY REPLACEMENT` wording does not create an authoritative application BUY.

### Cross-ticker conclusion

All six identities matched the listing/analysis symbols stored in the completed-session evidence. No CDR mismatched basis occurred in these real rows; CABA correctly remained USD and the five `.TO` rows remained CAD. Board date, completed-session evidence date, quote timestamp and evaluation/fetch timestamps remain distinct. The quote timestamps are from Thursday, December 24, 2026, so they are not represented as live weekend quotes.

## UI implementation

### Compact grid

- selected BUY/All/Exit/WATCH/Manual filter is unmistakable, with filled background and check indicator;
- repetitive row actions are Material icon buttons;
- every icon action has tooltip, `aria-label`, keyboard focus and mobile touch target;
- primary technical level shows type, value/range and distance;
- Next Condition shows a compact multi-line preview;
- row density was reduced without removing critical status/freshness.

### Evidence display

The inline expanded detail row now contains:

- technical level cards;
- kind and classification badges;
- comparable/unavailable distance;
- ATR distance when valid;
- source/policy/evidence session;
- separate Application / Technical / Manual next conditions;
- exact Manual Plan section;
- reasons FOR / AGAINST;
- risk and broker-report provenance.

An unavailable technical state renders:

`No validated level available.`

### Existing functionality preserved

- inline detail row remains immediately below the selected ticker;
- BUY landing and filter preservation;
- daily system hide and manual-plan archive remain separate;
- Set/Edit/Archive/Restore;
- eight plan templates;
- exports;
- existing Add Position and Manage Risk workflow links;
- quote-only Refresh.

### UI audit and remediation

Real light-theme screenshots were captured through the running Playwright application harness and inspected for:

- strong selected-filter styling;
- compact icon-only actions and readable hover/focus tooltips;
- immediate expanded detail placement;
- no clipped desktop text;
- opaque Set My Plan dialog and visible fields/buttons;
- all eight templates and exact wording behavior;
- Pixel Tablet, 384 px S21 and 360 px S23 access and overflow.

The only functional technical-level UI defect found was downstream of the projector: BCE/CNR neutral transition levels could be rendered as `Invalidation`. The projector was corrected to suppress unclassified transition evidence. No layout correction was required: all four device runs completed without page-level horizontal overflow, the card controls remained accessible, and the dialog add/edit/archive/restore flows completed on every viewport.

### Post-approval visual polish

After Phase 3 approval, the following requested UI-only cleanup was applied without changing board behavior:

- page actions moved into one dedicated desktop row directly beneath the title, with consistent 8 px gaps and a 3-column tablet / 1-column handset layout;
- duplicate BUY / Exits / Manual toolbar pills were removed because the summary cards already provide those filters and now expose exact accessible labels;
- `All` and `WATCH` remain in the compact toolbar because they have no dedicated summary card;
- selected summary cards now use a category-colored two-ring selection treatment matching the Signal Tracker interaction model;
- row-action icon buttons use centered 20 px icons and 40 px desktop / 44 px handset targets;
- Review header and actions are center-aligned in a stable 220 px column.
- final grid follow-up added fixed desktop/tablet column widths, a shared top baseline for multi-line cells and 18-22 px horizontal cell padding; the Next Condition line clamp moved to an inner span so the `<td>` retains native table-cell layout and continuous row boundaries; Role labels no longer ellipsize; Review buttons are wrapped in a flex row and vertically centered in each data row with 20 px desktop / 44 px handset targets; no handset card behavior changed.

The final focused PM-009 UI run remained **52 passed, 0 failed** across desktop, Pixel Tablet, S21 384 px and S23 360 px. An additional eight screenshot/alignment checks passed after the selection-ring cleanup.

## Migration and data status

- Phase 3 technical snapshot table initially contains no duplicate rows.
- All active manual plans currently use existing Opportunity evidence.
- No manual-plan, Portfolio, Watchlist, transaction, Signal Tracker or broker record was changed by Phase 3.
- No production seed or startup migration data is included.

## Files changed

### Backend

- `backend/PortfolioManager.Api/Models/TradingDecisionModels.cs`
- `backend/PortfolioManager.Api/Models/TradingDecisionTechnicalSnapshot.cs`
- `backend/PortfolioManager.Api/Data/AppDbContext.cs`
- `backend/PortfolioManager.Api/Data/Migrations/20261227114702_AddTradingDecisionTechnicalSnapshots.cs`
- migration Designer and model snapshot
- `backend/PortfolioManager.Api/Services/ITradingDecisionTechnicalEvidenceService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionTechnicalEvidenceService.cs`
- `backend/PortfolioManager.Api/Services/Opportunities/TradingTechnicalEvidenceProjector.cs`
- `backend/PortfolioManager.Api/Services/Opportunities/OpportunityService.cs`
- `backend/PortfolioManager.Api/Services/TradingDecisionsService.cs`
- `backend/PortfolioManager.Api/Services/ITradingDecisionsService.cs`
- `backend/PortfolioManager.Api/Controllers/TradingDecisionsController.cs`
- `backend/PortfolioManager.Api/Program.cs`
- `backend/PortfolioManager.Api/TradingDecisions.http`
- Phase 3 backend tests under `backend/PortfolioManager.Tests`

### Frontend

- `core/models/portfolio.models.ts`
- `core/services/trading-decisions-api.service.ts`
- `core/store/trading-decisions.store.ts` and spec
- `features/trading-decisions/trading-decisions-page.component.*`
- `features/trading-decisions/trading-decisions-grid.component.*`
- `features/trading-decisions/trading-decision-details.component.*`
- PM-009 fixture/spec/mocks and responsive tests

## Verification

### Backend

- Final full suite after remediation: **1,839 passed, 8 skipped, 0 failed**
- Additional Phase 3 tests cover:
  - ordinary support not promoted to BuyZone;
  - completed-session retest evidence;
  - CDR distance unavailable;
  - deterministic same-session reuse;
  - identical evidence reuse without duplicate persistence;
  - changed same-session OHLC and projector policy create distinct hashes;
  - failed rebuild preserves the last successful snapshot;
  - concurrent same-user rebuild is rejected without a duplicate;
  - neutral transition/confluence evidence is not fabricated as invalidation;
  - CABA-like authoritative action retained with poor/unavailable technical evidence.
- Focused FINAL ACTION, PM-029 Opportunity and Signal Tracker backend regressions: **490 passed, 0 failed**.
- The post-audit `dotnet ef` check could not rebuild because the already-running local API process held `PortfolioManager.Api.exe` (PID 18408). No EF migration/model file changed during the audit; the full backend build used an isolated output directory and passed.

### Angular

- Full suite: **855 passed, 0 failed**
- Production build: passed.
- The post-polish full run used one worker because the first parallel run produced three unrelated 5-second timeouts in existing dialog/reference specs; all 855 passed in the serial rerun.

### Playwright

Focused PM-009:

- **52 passed, 0 failed** across desktop, tablet, S21 384 px and S23 360 px.

Navigation/responsive:

- **166 passed, 74 expected skips, 0 failed** across desktop, tablet, S21 and S23.

Focused Trading Opportunities + Signal Tracker:

- **192 passed, 44 expected skips, 0 failed** across all four device projects.

`git diff --check` and `git diff --cached --check`: passed.

## Screenshots

Current light-theme Phase 3 captures:

- `artifacts/pm009-enhancements-ui/desktop-chrome-buy-landing.png`
- `artifacts/pm009-enhancements-ui/desktop-details.png`
- `artifacts/pm009-enhancements-ui/desktop-manual-plans.png`
- `artifacts/pm009-enhancements-ui/desktop-set-my-plan.png`
- `artifacts/pm009-enhancements-ui/tablet-buy-landing.png`
- `artifacts/pm009-enhancements-ui/mobile-s21-buy-landing.png`
- `artifacts/pm009-enhancements-ui/mobile-s23-buy-landing.png`

All images are synthetic-watermarked application captures.

## Remaining limitations and Phase 4 prerequisites

1. Phase 3 still uses completed-session evidence. It does not continuously update or detect live touches/crosses.
2. Manual-only snapshot rebuild is explicit; there is no scheduler or background Phase 4 monitor.
3. CDR distances remain unavailable when no verified comparable listing/analysis basis exists.
4. A Personal Watch Level distinct from Entry/Target/Stop is not added.
5. The UI screenshots are actual application captures through the Playwright harness but use explicitly watermarked synthetic API fixtures. The authenticated live-user session was not available to this audit, so real rows were validated directly from the local SQL database rather than shown in a captured browser session.
6. Phase 4 requires:
   - validated completed-session level/projector contract;
   - quote observation infrastructure reuse;
   - persisted event/episode identity;
   - touch/cross/failure state machine;
   - restart-safe dedupe;
   - explicit notification gating before Phase 5.

## Phase 4 recommendation

**GO for Phase 4 design/implementation planning, subject to explicit separate approval.**

Phase 3 has no unresolved critical correctness defect in the requested audit. The completed-session projector now rejects unsupported classifications, the InputHash is reproducible across evaluations and sensitive to evidence/policy changes, the migration is additive and audited against a verified restore, and the full backend/Angular/UI regression matrix passes.

Phase 4 remains dependent on its separately approved persisted event/episode identity, quote-observation reuse, touch/cross/failure state machine, restart-safe dedupe and bounded concurrency plan. Notification delivery remains Phase 5 and is not authorized.

## Final stop

Phase 3 implementation, audit, remediation and UAT are complete. Phase 4 monitoring and Phase 5 notifications were not started. No Git stage, commit, push, merge, production deployment or broker action was performed.
