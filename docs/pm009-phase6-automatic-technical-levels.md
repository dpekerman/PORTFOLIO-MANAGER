# PM-009 — Phase 6 Automatic Technical-Level Discovery

**Date:** December 29, 2026  
**Branch:** `feature/pm-009-phase6-automatic-levels`  
**Mode:** Implementation complete; no migration, scheduler, broker, portfolio, FINAL ACTION or Live-email change.

## Executive result

**Phase 6: ACCEPTED.**

A manual-plan save now triggers single-symbol technical-evidence discovery automatically. Existing current Opportunity evidence is reused; otherwise the existing read-only scanner, daily OHLCV, Setup Quality, price-structure logic and technical projector are used. The plan saves first, analysis runs without blocking the save, and the affected board row reloads when evidence is available.

No additional user action is required for the normal save path.

## Before / after

Representative deterministic acceptance flow:

| State | App Action | Price | Support | Resistance | Next Condition |
|---|---|---:|---:|---:|---|
| Before save/analysis | `No app recommendation` | 100.00 CAD | — | — | Review personal plan |
| After automatic analysis | `No app recommendation` | 100.00 CAD | 96.00 CAD | 105.00 CAD | Monitor verified technical levels |

The result was verified through the Trading Decisions desktop and mobile E2E fixture. Personal Entry/Target/Stop values and authoritative App Action remain unchanged.

## Architecture reused

- `IRsiScannerService.AnalyzeSymbolsReadOnlyAsync(... completedSessionsOnly=true)`.
- Existing Yahoo daily OHLCV and listing/analysis identity resolution.
- Setup Quality support/resistance/ATR and price-structure evidence.
- `TradingTechnicalEvidenceProjector`.
- Existing `TradingDecisionTechnicalSnapshot` persistence and five-row history retention.
- Existing PM-009 board and `TradingDecisionMonitorService` target builder.
- Existing NgRx `TradingDecisionsStore` and API-service pattern.

No new recommendation engine, scheduler, polling timer or database schema was introduced.

## Implementation behavior

### Backend

- Added `POST /api/trading-decisions/technical-evidence/{symbol}`.
- The endpoint is restricted to the authenticated owner and an active manual plan.
- Existing current Opportunity evidence is reused when it is comparable and verified.
- Otherwise the service:
  1. Resolves the listing/analysis identity.
  2. Calculates the latest completed session for that identity.
  3. Reuses a current persisted snapshot with matching symbol/session/identity.
  4. Runs one-symbol completed-session read-only analysis if no current snapshot exists.
  5. Persists technical levels using the existing snapshot table.
- A per-user/per-symbol semaphore prevents duplicate concurrent analysis.
- Failed or insufficient analysis returns an unavailable result without failing or rolling back the manual plan.
- Existing old snapshots are marked `Stale` at board-read time.
- Comparable persisted technical levels are automatically eligible for the next normal PM-009 cycle.
- On every existing Trading Decisions page load/global refresh, stale or missing manual-only evidence is recovered automatically.
- Recovery is sequential per affected symbol and skips symbols already pending.
- Provider failures persist an `Unavailable` snapshot and are retried only after a 30-minute backoff, preventing provider requests on every five-minute refresh.

### Frontend

- Create and update flows save the manual plan first.
- The store then starts `ensureTechnicalEvidence(symbol)` as detached asynchronous work.
- Duplicate requests for the same pending symbol are suppressed.
- A concise source note shows:
  - `Analyzing technical evidence for XYZ…`
  - `Technical evidence for XYZ is available.`
  - or `Technical evidence for XYZ is currently unavailable. The manual plan remains saved.`
- Completion reloads the board without resetting filters, selection or sort.
- The ten-column grid and existing details workflow are unchanged.
- Next board load/global refresh automatically rechecks stale or missing manual-only evidence, including after browser close/reopen.

## Authority and safety

- No FINAL ACTION is published or modified.
- No Signal Audit lifecycle write is made by preview analysis.
- No manual plan, personal price, Swing Risk Plan or broker order is changed.
- No portfolio/transaction is created.
- Discovered technical resistance is not converted into a personal target.
- Shadow monitoring remains enabled and PM-009 Live delivery remains disabled.
- US/TSX/CDR identity and currency comparability safeguards remain unchanged.
- No migration was applied or required.

## Files changed

### Backend

- `TradingDecisionsController.cs`
- `ITradingDecisionsService.cs`
- `ITradingDecisionTechnicalEvidenceService.cs`
- `TradingDecisionTechnicalEvidenceService.cs`
- `TradingDecisionsService.cs`

### Frontend

- `trading-decisions-api.service.ts`
- `trading-decisions.store.ts`
- `trading-decisions.store.spec.ts`
- Trading Decisions Playwright fixtures and specification.

### Tests

- `TradingDecisionTechnicalEvidenceServiceTests.cs`
- `TradingDecisionsServiceTests.cs`
- `TradingDecisionMonitorServiceTests.cs`
- Trading Decisions store and E2E specifications.

## Verification

| Validation | Result |
|---|---|
| Combined Phase 4 + Phase 6 backend envelope | **420 passed** |
| Trading Decisions store + related Swing frontend tests | **78 passed** |
| Phase 6 lifecycle desktop E2E (save, reopen, stale-day) | **3 passed** |
| Phase 6 lifecycle mobile S23 E2E (save, reopen, stale-day) | **3 passed** |
| Angular production build | **PASS** |
| `git diff --check` | **PASS** |
| API health after controlled restart | **200 OK** |
| Swagger route `/api/trading-decisions/technical-evidence/{symbol}` | **Present** |
| FINAL ACTION writes caused by restart/route verification | **0** |
| PM-009 Live deliveries | **0** |

Focused tests cover:

- automatic create analysis;
- automatic update analysis;
- non-blocking save on provider failure;
- current cache reuse without provider request;
- stale cache refresh;
- concurrent same-symbol coalescing;
- later recovery;
- existing Opportunity evidence reuse;
- US and TSX listing/currency independence;
- persisted snapshot preference over non-comparable underlying evidence;
- monitoring-target admission;
- personal/Swing level preservation;
- no Level fabrication when evidence is unavailable.
- 30-minute provider-failure backoff.
- browser-close/reopen recovery.
- next-load stale manual-only evidence recovery.

## Remaining limitations

1. Recovery uses the existing frontend load/global-refresh path rather than a durable job queue. If the browser closes during analysis, the in-flight request may stop, but the next Trading Decisions open/refresh automatically retries; a persisted 30-minute unavailable backoff prevents repeated provider calls.
2. Automatic analysis requires a provider response with sufficient completed-session history. Insufficient evidence remains explicitly unavailable.
3. CDR/underlying analysis remains separate from listing comparability; those levels are preserved as analysis evidence but are excluded from listing-level monitoring unless comparable.
4. No advanced intraday candle or relative-volume confirmation is included.

## Phase 4 ancestry

`feature/pm-009-phase6-automatic-levels` contains commit `e76a3cd` (`Phase 4 complete — ready for Phase 6`) as an ancestor. All four accepted Phase 4 remediations are included in this branch.

## Decisions

- **Phase 6:** **ACCEPTED**.
- **Simplified Phase 7:** **GO for separate implementation** using existing five-minute observations, Status and Next Condition.
- **Phase 5 actionable-only notifications:** remains planned.
- **Live email activation:** **NO-GO**.
- **Migration required:** No.
- **Additional authorization required:** None for the implemented Phase 6 scope.

No commit or push was performed.
