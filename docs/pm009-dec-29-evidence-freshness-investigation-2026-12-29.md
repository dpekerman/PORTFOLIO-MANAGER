# PM-009 — December 29 Evidence Freshness Investigation

**Investigation date:** Tuesday, December 29, 2026  
**Mode:** Read-only  
**Scope:** Why December 28 Opportunity evidence was not published, listing-specific session reconciliation, supported refresh workflow and immediate action  
**Delivery safety:** Shadow only; Live delivery remains disabled

## Executive result

**The PM-009 target builder is not applying a global date incorrectly.** It evaluates each listing against that listing's own exchange calendar.

There is, however, a real Opportunity scheduler/staleness defect:

1. The Opportunity scheduler uses the **TSX calendar for the entire mixed US/Canadian universe**.
2. December 28 was a TSX holiday but a US trading day.
3. The scheduler therefore did not run at 18:05 ET on December 28.
4. The snapshot-level `DataAsOfSession` and stale flag also use the TSX calendar globally.
5. As a result, the UI can consider a snapshot current on a TSX holiday even though US rows are stale.

The immediate US technical-evidence blocker can be resolved by the existing **Trading Opportunities → Refresh analysis** operation. That operation computes listing-specific completed sessions and does not publish or change FINAL ACTION. It is a business-data write and was not launched during this investigation.

## 1. Why EOD did not publish an Opportunity snapshot

Opportunity analysis is **not part of EOD automation**.

The EOD orchestrator performs:

- Data refresh.
- RSI/EOD signal completion checks.
- Portfolio snapshot and Value Screener observation.
- Final Action evaluation/publication and Signals Audit capture.
- Swing reminder and PM-009 authoritative EOD confirmation processing.

It does not call `IOpportunityService.RefreshAsync` and does not publish `OpportunitySnapshots`.

Trading Opportunities has a separate hosted scheduler:

- `OpportunityRefreshSchedulerService`
- Configured for 18:05 ET, Monday–Friday.
- Persisted status before this investigation:
  - Enabled: `true`
  - Last run date: `2026-12-24`
  - Last run status: `Succeeded`
  - Last run: 2026-12-24 18:08:38 ET

No December 28 Opportunity refresh attempt or snapshot exists.

## 2. Expected completed sessions

At the December 29 pre-market observation:

| Listing exchange | December 28 status | Last completed session |
|---|---|---|
| NYSE/NASDAQ | Trading day | **2026-12-28** |
| TSX | Observed Boxing Day holiday | **2026-12-24** |

This is explicitly represented in the exchange calendar:

- December 28, 2026 is a TSX holiday.
- December 28, 2026 is not an NYSE holiday.
- Existing calendar and quote-validator tests verify that US listings were open on December 28 while TSX/CDR listings were closed.

## 3. Actual target-builder behavior

The PM-009 target builder is correct for listing-specific freshness.

For each `VerifiedStructural` level it:

1. Resolves the row's listing exchange with `TradingCalendar.ExchangeFor(row.Symbol)`.
2. Computes `LastCompletedSession(...)` for that exchange.
3. Requires `level.EvidenceSession` to equal that listing-specific session.

Therefore:

- US rows with `EvidenceSession = 2026-12-24` are now stale and excluded.
- TSX rows with `EvidenceSession = 2026-12-24` remain current and eligible.

The previous readiness report's statement that TSX should require December 28 and that all Canadian technical evidence was stale was incorrect.

### Current TSX technical evidence

The latest snapshot contains current December 24 row evidence for:

| Symbol | Support | Resistance |
|---|---:|---:|
| AVGO.TO | 14.34 CAD | 15.23 CAD |
| BCE.TO | 29.64 CAD | 31.06 CAD |
| CNR.TO | 168.33 CAD | 185.25 CAD |
| CP.TO | 125.15 CAD | 137.66 CAD |
| MDA.TO | 41.57 CAD | 48.55 CAD |
| MSFT.TO | 29.09 CAD | 33.19 CAD |

These levels are not stale merely because the TSX did not trade on December 28.

`KKR.TO` does not have a validated structural support/resistance pair in the snapshot, but it retains its existing Swing Risk Plan Stop 18.85 CAD / Target 21.20 CAD.

### Current US technical evidence

The latest US technical levels remain valid historical levels but are stale for today's PM-009 target build because their evidence session is December 24:

- AVGO: 378.66 support; 403.00 resistance.
- PG: 170.94 support; 175.4077 confluence/retest; 178.24 resistance.
- WMT: 118.28 support; 124.527 reclaim; 126.54 resistance.
- CABA: 0.246 support; 1.22 resistance.

Personal manual levels remain independent of the Opportunity technical session:

- AVGO Entry 390 USD.
- AVGO Target 400 USD.
- BCE.TO Target 34 CAD.
- MDA.TO Target 48 CAD.

## 4. Root cause of the missing refresh

The Opportunity scheduler's due decision is TSX-global:

```text
completed = LastCompletedSession(now, Tsx)
if today is not a TSX trading day: do not run
```

On December 28:

- The due logic returned TSX completed session 2026-12-24.
- The last successful run was also 2026-12-24.
- The calendar date was not a TSX trading day.
- The scheduler did not consider that US exchanges traded.
- It therefore recorded no attempt and published no new snapshot.

The next scheduler run is December 29 at 18:05 ET, which is too late for the 09:30 intraday UAT.

## 5. Snapshot-level staleness defect

The snapshot itself has a single `DataAsOfSession`:

```text
DataAsOfSession = LastCompletedSession(startedAt, Tsx)
```

The API's snapshot `isStale` flag also compares that one value to the TSX completed session.

This causes two related problems:

1. On an all-market snapshot created December 29 pre-market, the top-level display date would still be December 24 because that is TSX's last completed session, even though US rows can contain December 28 evidence.
2. Opening Trading Opportunities on December 29 pre-market does not necessarily trigger the page's automatic refresh because the top-level TSX-based `isStale` flag is false.

This is a metadata/scheduling defect, but it does not mean the rows or PM-009 target builder are globally stamped with the TSX date. Row creation already computes the expected session per exchange, and the target builder validates per listing.

## 6. Supported refresh workflow

The supported user workflow is:

1. Open **Insights → Trading Opportunities**.
2. Select **Refresh analysis**.
3. Wait for the whole-universe single-flight refresh to finish.
4. Confirm the response contains current US rows for December 28 and TSX rows for December 24.
5. Re-read PM-009 target status before the next test cycle.

Underlying supported operation:

- `POST /api/opportunities/refresh`
- Requires the existing Admin/Trader authorization.
- Rejects a concurrent refresh with HTTP 409.

## 7. FINAL ACTION safety

The refresh does **not** publish a new FINAL ACTION bundle to the Action Center.

It calls the preview evaluation path:

- `EvaluatePreviewAsync`
- Scanner preview mode
- Completed sessions only
- No persisted scanner lifecycle changes
- No automatic security-mapping writes

The Opportunity refresh persists:

- A new `OpportunitySnapshots` row.
- `OpportunityRefreshState`.
- A Value Screener snapshot only for universe-only fundamentals when required.

It copies FINAL ACTION values into the Opportunity snapshot for decision support. It does not invoke `PublishPortfolioActionsAsync`.

## 8. Does refresh alone resolve the issue?

### Immediate coverage

**Yes, one successful supported refresh now resolves the immediate December 29 US evidence gap.**

At pre-market time, that refresh should calculate:

- US listings against December 28.
- TSX listings against December 24.

The PM-009 technical target builder should then admit:

- Current US technical targets from the refreshed December 28 evidence.
- Current TSX technical targets from December 24 evidence.
- Existing personal/manual levels.

The refresh may still report partial warnings for symbols with provider/data-quality problems; those symbols must be assessed from the returned snapshot rather than assumed current.

### Permanent reliability

**No, refresh alone does not fix the code defect.**

The following remain:

- Opportunity scheduling skips US-only sessions that fall on a TSX holiday.
- Snapshot-wide `DataAsOfSession` and `isStale` use TSX as the global calendar.
- Page auto-refresh can miss the US-only stale condition.

## Immediate recommended actions

1. Approve one Trading Opportunities **Refresh analysis** operation.
2. Do not manually run EOD, PM-009 monitoring, Live email, or any broker/portfolio operation.
3. After the refresh succeeds, verify:
   - US row evidence dates are December 28.
   - TSX row evidence dates remain December 24.
   - AVGO, PG, WMT and CABA have refreshed December 28 technical evidence.
   - TSX technical targets remain available with December 24 evidence.
   - PM-009 target counts and the next scheduled Shadow cycle include the intended listings.
4. Keep the overall status **NO-GO for full technical UAT until that verification passes**.
5. Track a separate code correction for mixed-market scheduler and snapshot freshness semantics. Do not relax target freshness or calendar rules.

## Approval gate

No refresh has been launched and no business data was written during this investigation.

The next step requires explicit approval to run **Trading Opportunities → Refresh analysis**.
