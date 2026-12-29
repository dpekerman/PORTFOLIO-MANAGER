# PM-009 — First Combined US/Canadian Market Observation

**Date:** December 29, 2026  
**Observed window:** 09:30–09:45 ET  
**Branch:** `feature/pm-009-trading-decisions`  
**Database:** `PortfolioManagerLocal`  
**Mode:** Read-only verification; no refresh, trigger, configuration, scheduler, source, SQL or delivery action was performed.

## Decision

**CONDITIONAL GO for continued Shadow monitoring.**

All three required market-open cycles were present and completed. The 09:35 cycle was fully healthy. The 09:30, 09:40 and subsequent 09:45 cycles were degraded only because KKR.TO's provider quote was stale; the stale CAD quote was safely excluded from both PM-009 and Swing evaluation. No Live delivery, SMTP attempt, FINAL ACTION publication, portfolio mutation, Risk Plan mutation or broker mutation occurred.

The result confirms that snapshot 77 is being consumed with listing-specific evidence dates. US and TSX targets are being monitored simultaneously. Continued monitoring is conditional on KKR.TO quote freshness recovering and on CABA/PG/WMT remaining understood as legitimate scope exclusions, not missing PM-009 target data.

## Execution summary

| Cycle | PM-009 run | Status | Requested | Usable | Levels | Events | Deliveries |
|---|---|---|---:|---:|---:|---:|---:|
| 09:30 | `80` | **Degraded** | 20 | 19 | 55 | 3 | 3 |
| 09:35 | `81` | **Healthy** | 20 | 20 | 55 | 0 | 0 |
| 09:40 | `82` | **Degraded** | 20 | 19 | 55 | 3 | 2 |
| 09:45 follow-up | `83` | **Degraded** | 20 | 19 | 55 | 0 | 0 |

- No missing, failed or incomplete PM-009 run.
- Zero-event cycles were persisted successfully at 09:35 and 09:45.
- Every scheduler log entry identifies the same intended backend:
  - PID `22888`
  - Started `2026-12-29 09:27:42 ET`
  - Executable: `D:\PORTFOLIO-MANAGER\backend\PortfolioManager.Api\bin\Debug\net10.0\PortfolioManager.Api.exe`
- One frontend listener is active on port 4200 as PID `11876`.
- The task has no missed runs; next run continues on the existing five-minute schedule.

## Snapshot 77 consumption

**PASS.**

The application does not store a snapshot foreign key in each PM-009 state, so consumption is proven by the resulting current target identities and levels:

- New AVGO confirmed resistance is `432.73` with evidence session `2026-12-28`. Snapshot 76 still contained the prior `403.00` resistance.
- New AVGO support remains `378.66` with evidence session `2026-12-28`.
- AVGO's current `403.00` key-level/BreakoutReclaim is separately present from snapshot 77.
- AVGO.TO, BCE.TO, CNR.TO, CP.TO, MDA.TO and other Canadian rows are materialized with evidence session `2026-12-24`.
- The first cycle created/updated 55 levels immediately after snapshot 77 completed.

The snapshot-wide TSX `DataAsOfSession = 2026-12-24` did not suppress current US row evidence. PM-009 correctly admitted US levels stamped `2026-12-28`.

## Opportunity universe versus PM-009 target set

Snapshot 77 contains 231 Opportunity rows:

| Market | Opportunity rows | Current rows | Non-current |
|---|---:|---:|---:|
| US | 84 | 83 | 1 |
| TSX | 147 | 144 | 3 |

The four excluded Opportunity rows are:

| Symbol | Market | Reason | Expected? |
|---|---|---|---|
| ANT | US | `NoScan` / insufficient complete history | Yes |
| ATH.TO | TSX | `NoScan` / insufficient complete history | Yes |
| BIP.TO | TSX | `NoScan` / insufficient complete history | Yes |
| BIP-UN.TO | TSX | Stale scan dated `2026-11-30`; expected `2026-12-24` | Yes |

They do not have valid structural evidence and must not enter PM-009 monitoring.

The full Opportunity universe is intentionally not the PM-009 monitoring set. PM-009 selects:

- Actionable open decisions.
- Qualifying Opportunity watch candidates (`BUY WATCH` / `REVERSAL WATCH`).
- Active manual personal levels.
- Hidden UI rows when they still meet the underlying eligibility rules.

Actual current target set:

- **20 requested symbols**
- **55 eligible levels**
- **3 US symbols / 9 levels**
- **17 TSX symbols / 46 levels**
- **51 technical levels**
- **4 personal/manual levels**

## Quote coverage

### 09:40 PM-009

- US: **3/3 requested symbols usable**.
- TSX: **16/17 requested symbols usable**.
- Combined: **19/20 usable**.
- Exclusion: `KKR.TO` only.

### Focused quotes and levels

| Symbol | PM-009 at 09:40 | Listing basis | Technical evidence | Quote evidence |
|---|---|---|---|---|
| AVGO | Monitored | USD / NYSE | Session 2026-12-28; support 378.66; new resistance 432.73; key level 403.00 | 404.77 USD, provider 09:40:19, approximately 2s old |
| AVGO.TO | Monitored | CAD / TSX | Session 2026-12-24; support 14.34; resistance 15.23 | 15.30 CAD, provider 09:40:17, approximately 3s old |
| BCE.TO | Monitored | CAD / TSX | Support 29.64; resistance 31.06; personal target 34.00 | 29.99 CAD, provider 09:40:12, approximately 9s old |
| MDA.TO | Monitored | CAD / TSX | Support 41.57; retest 45.2842; resistance 48.55; personal target 48.00 | 46.68 CAD, provider 09:40:12, approximately 9s old |
| CNR.TO | Monitored | CAD / TSX | Support 168.33; resistance 185.25 | 178.41 CAD, provider 09:40:14, approximately 7s old |
| CP.TO | Monitored | CAD / TSX | Support 125.15; channel support 132.3697; resistance 137.66 | 134.05 CAD, provider 09:40:17, approximately 4s old |
| KKR.TO | Safely excluded at 09:40 | CAD / TSX | Snapshot has one current `CONFLUENCE_ZONE` at 19.9712; no validated support/resistance pair | Last provider quote 09:30:01 at 20.10 CAD; 619s old, exceeding the 10-minute limit |
| MSFT.TO | Swing-only at 09:40 | CAD / TSX | Current Opportunity evidence exists, but it is not in the PM-009 action/manual subset | 32.16 CAD; Swing provider timestamp advanced at 09:39:55, 25s old at processing |
| PG | Not a current PM-009 target | USD / NYSE | Fresh snapshot evidence 2026-12-28, but current candidate action is `WATCH`, not a qualifying PM-009 watch action | 174.42 USD at 09:33:47 |
| WMT | Not a current PM-009 target | USD / NYSE | Fresh snapshot evidence 2026-12-28, but current candidate action is `WATCH / NO CHASE`, not a qualifying PM-009 watch action | 124.10 USD at 09:33:42 |
| CABA | Not a current PM-009 actionable target | USD / NYSE | Fresh snapshot technical evidence 2026-12-28 exists | 0.45425 USD at 09:33:48 |

### CABA scope result

CABA's authoritative `FA:ADD/STAGED ENTRY` record remains Active and its 15:51 EOD publication remains historical evidence. It is absent from the current actionable PM-009 board because the latest EOD attempt is recorded as failed/orphaned and the effective-state policy marks prior recommendations as non-actionable pending successful revalidation. This is conservative and produces no false intraday BUY; it is not a technical date or currency failure.

The prior hidden-row preference includes CABA, PG and WMT decision IDs. PG and WMT are now invalidated, and CABA is non-actionable because of the effective-state gate. The internal monitoring board still uses `includeHidden: true`; no current eligible row was excluded merely because it was hidden.

### Listing identity

**PASS.**

- AVGO used its USD/NYSE listing and prices.
- AVGO.TO, KKR.TO, MSFT.TO and the other `.TO` symbols used CAD/TSX listing prices.
- No US underlying price was substituted for a Canadian listing.
- US technical levels use evidence session `2026-12-28`; TSX technical levels use `2026-12-24`.

## KKR.TO and Swing monitoring

Swing positions monitored: **3** (`AVGO.TO`, `KKR.TO`, `MSFT.TO`).

| Cycle | Usable Swing quotes | Result |
|---|---:|---|
| 09:30 | 2/3 | KKR.TO quote outside the current provider session |
| 09:35 | 3/3 | Healthy |
| 09:40 | 2/3 | KKR.TO 10.3 minutes old |
| 09:45 | 2/3 | KKR.TO 15.4 minutes old |

- Swing alerts raised: `0`.
- Delivery failures: `0`.
- KKR.TO Risk Plan remains: Stop `18.85 CAD`; Target `21.20 CAD`.
- The PM-009 `CONFLUENCE_ZONE 19.9712 CAD` is traceable to snapshot 77's current key-level evidence. It is not a fabricated support/resistance pair and is separately classified from the Swing Risk Plan.
- The 09:40 and 09:45 stale KKR.TO quotes were correctly excluded rather than advancing state or firing alerts.

## Event and notification behavior

Since 09:30:

- New technical events: `6`
- New personal events: `0`
- New Shadow previews: `5`
- New Live deliveries: `0`
- Pending deliveries: `0`
- Total historical events now retained: `22`
- Total Shadow previews retained: `21`

### 09:30

- QSR.TO generated a RetestZone and a Support review from the initial valid observation.
- MFC.TO generated a BreakoutReclaim review.
- All were `TECHNICAL REVIEW`; none was an intraday BUY confirmation.

### 09:40

- AVGO generated one BreakoutReclaim review against the 403.00 key level.
- AVGO.TO generated two equivalent ResistanceTarget events at 15.23 from separate evidence labels.
- PM-009 persisted both monitoring events but produced one AVGO.TO economic Shadow preview. Economic-event consolidation therefore worked.
- No AVGO/AVGO.TO cross-listing consolidation occurred; listings and currencies remained independent.

### Personal wording and precedence

- No personal event occurred, so new wording was **not observed** in this window.
- No Swing alert fired, so Swing precedence was **not exercised**.
- Existing state/history remained intact.

## Safety and mutations

**PASS.**

- Shadow monitoring enabled.
- Live delivery forcibly disabled.
- Live deliveries: `0`.
- Live/SMTP attempts: `0`.
- New Final Action recommendation publications: `0`.
- New AuditLog rows: `0`.
- Portfolio item mutations: `0`.
- Risk Plan mutations: `0`.
- Broker Stop mutations: `0`.
- No monitoring-generated transaction or portfolio change was found.

## Classifications

| Requirement | Result |
|---|---|
| 09:30 / 09:35 / 09:40 runs persisted | **PASS** |
| Single intended backend identity | **PASS** |
| Zero-event run persisted | **PASS** |
| Snapshot 77 consumed | **PASS** |
| US evidence session 2026-12-28 | **PASS** |
| TSX evidence session 2026-12-24 | **PASS** |
| Four non-current rows legitimately excluded | **PASS** |
| Opportunity-to-PM-009 scope reconciliation | **PASS** |
| US and TSX simultaneous monitoring | **PASS** |
| Listing-specific USD/CAD pricing | **PASS** |
| KKR.TO Swing safety and no fabricated structural pair | **PASS** |
| CABA false intraday BUY prevention | **PASS** |
| Personal target preservation | **PASS** |
| Personal event wording | **NOT OBSERVED** |
| Economic duplicate consolidation | **PASS** |
| Swing notification precedence | **NOT OBSERVED** |
| Shadow only / no Live or SMTP | **PASS** |
| No unexpected business mutations | **PASS** |
| Hidden rows independent of visible UI | **PASS** |
| Fully healthy all-cycle combined coverage | **FAIL / safely degraded** |

## Critical anomaly

KKR.TO quote freshness is unstable:

- 09:30: provider session rejected.
- 09:35: accepted.
- 09:40 and 09:45: quote older than ten minutes.

The system behaved safely by excluding KKR.TO rather than using stale CAD data or firing an alert. This is a market-data/provider freshness anomaly, not a scheduler, calendar, currency or technical-level defect.

## Final decision

**CONDITIONAL GO.**

Continue Shadow UAT with these conditions:

1. Continue observing KKR.TO; do not treat the stale quote as usable.
2. Keep CABA technical monitoring non-actionable until the FINAL ACTION effective-state gate is satisfied by a complete authoritative evaluation.
3. Keep PG/WMT excluded unless their current action qualifies for the PM-009 board.
4. Keep Live delivery disabled.
5. Preserve UAT-08 as an open permanent scheduler/snapshot freshness defect to be fixed after today's UAT.
