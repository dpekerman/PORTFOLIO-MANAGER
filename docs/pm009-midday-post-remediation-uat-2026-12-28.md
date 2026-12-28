# PM-009 Midday Post-Remediation UAT

**Executed:** 2026-12-28 13:39–13:42 ET  
**Decision:** **GO** for continued Shadow monitoring through market close and the 18:30 EOD audit.

## 1. Monitoring continuity

| Check | Result |
| --- | --- |
| 11:10–13:40 expected 5-minute cycles | 31 expected / 31 persisted; no missing PM-009 run |
| Session totals since 09:30 | 51 runs, 9 events |
| Post-remediation since 11:10 | 31 runs, 5 new events |
| Latest run | 13:40:12 ET completed Healthy at 13:40:20 ET |
| Planned restart | New API process started 13:22:14 ET |

The 12:20–13:35 window used the stale localhost process. Runs continued, but coverage fell to 21/6 and later 22/7, and expected TSX exclusions were classified Degraded by the old binary. This was restart/process ownership, not a scheduler outage. The stale listener was removed before the 13:40 run.

At 13:40: **Healthy, 27 symbols requested, 10 usable quotes, 74 levels evaluated, 0 events/deliveries**. The count increased from the 24/9 baseline because the manual-plan evidence fix activated valid AVGO and other existing Opportunity levels; no policy threshold was relaxed.

## 2. Fix validation

### UAT-01 — eligibility

**PASS.**

- PG quote 175.93; Retest 175.4077 is `APPROACHING`.
- WMT quote 124.81; Reclaim 124.527 is `CONFIRMATION_PENDING`.
- CABA quote 0.4408; Support 0.246 and Resistance 1.22 are `WAIT`.
- AVGO quote 400.83; manual Entry 390 / Target 400, technical Support 378.66 / Resistance 403.
- The old 12/24 hidden-row preference still exists but no longer affects target generation.
- 13:40 coverage is 27/10/74, with changes explained by reused valid manual-symbol Opportunity levels.

### UAT-02 — automatic frontend refresh

**PARTIAL / visual NOT OBSERVED.**

Runtime backend evidence confirms the global refresh now completed:

- Portfolio snapshot advanced to 13:37:05 ET.
- Watchlist snapshot advanced to 13:37:06 ET.
- PM-009 monitor quotes advanced independently at 13:35 and 13:40.

The Trading Decisions refresh is explicitly included in the global progress and completion gate. No authenticated browser capture was available to prove filter/sort/expanded-row/scroll/unsaved-dialog preservation in this checkpoint.

### UAT-03 — health classification

**PASS after full restart.**

13:40 is Healthy with 17 expected closed-session Canadian exclusions retained in diagnostic evidence. No genuine open-session US failure was suppressed.

## 3. Intraday behavior

- MSFT: `SUPPORT_TEST`.
- KO: `CONFIRMATION_PENDING`.
- MCD: Reclaim and Resistance `CONFIRMATION_PENDING`.
- ROL: Resistance `CONFIRMATION_PENDING`.
- WMT: `CONFIRMATION_PENDING`.
- PG: `APPROACHING`.
- CABA: `WAIT`.
- AVGO: Personal Entry/Target `ZONE_TOUCHED`; technical Resistance `APPROACHING`.

Five post-remediation events were created: WMT, MCD and three AVGO manual-level events. All remain episode 1; no duplicate event was created for an unchanged condition. No `AUTHORITATIVE EOD ENTRY` exists. No re-arm was observed.

## 4. Safety

- 9 Shadow previews; 0 Live deliveries; 0 attempts.
- 0 FINAL ACTION, RiskPlan, broker-stop, RiskAudit or portfolio-related audit mutations since 11:10.
- Existing pre-remediation events/states remained present after restart.

## Remaining items

- Visual UI preservation evidence remains **NOT OBSERVED**.
- No live email, sustained-hold, or relative-volume confirmation is assumed.
- Continue to 18:30 EOD audit, using the 13:40 Healthy run as the post-restart baseline.
