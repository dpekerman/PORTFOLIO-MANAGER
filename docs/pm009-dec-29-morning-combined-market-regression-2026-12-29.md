# PM-009 — Morning Combined-Market Regression Audit

**Date:** December 29, 2026  
**Observed through:** 10:30 ET  
**Branch:** `feature/pm-009-trading-decisions`  
**Database:** `PortfolioManagerLocal`  
**Mode:** Strictly read-only; no refresh, manual trigger, code, SQL, configuration, scheduler or delivery action was performed.

## 10:45 policy reconciliation

The operational warning email is now explicitly accepted as an exception to the original zero-SMTP criterion:

- It is an existing risk/operations warning, not a PM-009 trading email.
- It notified the user that KKR.TO risk monitoring could not be evaluated.
- PM-009 Live delivery remains disabled.

With that exception accepted, the current decision is **CONDITIONAL GO for continued Shadow UAT**, with no suppression of the risk-warning system and no code/configuration change.

The CABA wording in this report is corrected below: `REVERSAL WATCH` is an accepted action ID. CABA's Opportunity candidates are excluded because both scores are below the shared watch threshold of `50` (Swing `13`, Strategic `15`), not because the action name itself is ineligible.

## Executive result

**Original strict-criterion result: NO-GO. Revised operational-policy result after accepting the risk-warning exception: CONDITIONAL GO.**

PM-009 monitoring itself remained operational and safely rejected stale KKR.TO data, but the existing sustained-degradation operational-warning path sent one email at 09:50 ET. This was not a PM-009 Live delivery, but it was an SMTP attempt and violates the explicit safety criterion of zero SMTP attempts.

Technical monitoring evidence is otherwise intact:

- All 13 expected cycles from 09:30 through 10:30 persisted.
- Snapshot 77 continues to supply US evidence from December 28 and TSX evidence from December 24.
- 20 symbols / 55 levels are eligible.
- At 10:30, 19 symbols were usable and KKR.TO was the only stale PM-009 exclusion.
- No PM-009 Live delivery, FINAL ACTION publication, portfolio mutation, Risk Plan mutation or broker mutation occurred.

The already-sent operational email remains a documented exception and not a PM-009 Live delivery. Without that exception, the zero-SMTP acceptance criterion fails; with the exception, continued technical Shadow UAT is acceptable.

## 1. Monitoring health

### Cumulative PM-009 execution

Expected cycles from 09:30 through 10:30 inclusive: **13**  
Actual completed cycles: **13**

| Status | Count |
|---|---:|
| Healthy | 1 |
| Degraded | 12 |
| Failed | 0 |
| Skipped | 0 |
| Missing | 0 |
| Incomplete | 0 |

Run IDs are `80` through `92`.

- 09:35 was the only fully healthy cycle: **20 requested / 20 usable**.
- All other cycles were **20 requested / 19 usable**.
- The only degraded reason was `KKR.TO` stale.
- 11 cycles were zero-event runs and persisted successfully.
- No run remained `Running`.

Latest completed execution:

- Run `92`
- Started: 10:30:24.896 ET
- Completed: 10:30:31.776 ET
- Status: `Degraded`
- 20 requested, 19 usable, 55 levels, 0 events, 0 deliveries.

### Process ownership

Every scheduler log entry identifies one intended backend:

- PID: `22888`
- Started: 2026-12-29 09:27:42 ET
- Executable: `D:\PORTFOLIO-MANAGER\backend\PortfolioManager.Api\bin\Debug\net10.0\PortfolioManager.Api.exe`

One frontend process is active on port 4200:

- PID: `11876`

No stale/conflicting backend listener is present.

### Current coverage

- US: 3 symbols, 9 levels.
- TSX: 17 symbols, 46 levels.
- Combined: 20 symbols, 55 levels.
- Usable at 10:30: 19 symbols.
- Stale/rejected: 1 symbol, `KKR.TO`.
- US evidence session: `2026-12-28`.
- TSX evidence session: `2026-12-24`.

No unexpected exchange-calendar or listing-currency mismatch was found.

## 2. KKR.TO quote freshness

### Classification

**PROVIDER ISSUE** with a possible low-activity/provider-cache cause.  
**No verified application quote-retrieval defect**.

### Timestamp progression

- 09:30 provider timestamp: `2026-12-29 09:30:01 ET`
- 09:35 provider timestamp: still `09:30:01 ET`
- 10:30 provider timestamp: still `09:30:01 ET`

At 09:35, KKR.TO was accepted only because that unchanged quote was 321 seconds old and still below the 10-minute maximum. The quote did **not** refresh; it merely remained inside the limit.

At 09:40:

- Quote age: 619 seconds / 10.3 minutes.
- Safely rejected.

At 10:30:

- Quote age: 3,623 seconds / 60.4 minutes.
- Safely rejected.

`SwingQuoteObservations` has 57 samples, but the provider timestamp has not advanced since 09:30.

### Retrieval path

The shared Swing/PM-009 path:

1. Builds Swing positions plus PM-009 targets.
2. Deduplicates the symbols.
3. Calls `GetBatchQuotesAsync` once per cycle.
4. Supplies the same quotes to Swing and PM-009.

`GetBatchQuotesAsync` performs a fresh Yahoo v7 request each cycle; quote responses are not cached by the application. The TSX fallback only adds missing `.TO` symbols. The application therefore continued to request KKR.TO every five minutes.

Other Canadian quotes advanced, including:

- AVGO.TO: latest provider timestamp 10:29:43 ET.
- MSFT.TO: latest provider timestamp 10:27:36 ET.
- Other monitored TSX symbols advanced throughout the hour.

This isolates the issue to KKR.TO's upstream provider feed or the symbol's low/no-trade behavior, not the shared batch mechanism.

### Current KKR.TO risk coverage

- Swing Risk Plan: Stop `18.85 CAD`; Target `21.20 CAD`.
- Current Swing monitoring: **cannot evaluate KKR.TO** after 09:35 because the quote is stale.
- PM-009 KKR.TO target: one current `CONFLUENCE_ZONE 19.9712 CAD`, not a fabricated support/resistance pair.
- The system safely excludes KKR.TO from transitions and alerts while stale.
- No KKR.TO alert was raised.

### User indication

There is no dedicated in-app per-position “risk monitoring stale” indicator found in the current UI.

The backend did:

- Persist a degraded `SwingAlertCheckRun` every affected cycle.
- Add the quote age and stale reason to the run detail.
- After three nonhealthy checks, send a sustained-degradation operational warning.

That warning was sent at 09:50 ET and caused the zero-SMTP acceptance failure.

### Smallest safe operational response

Do not relax the 10-minute limit, substitute the US underlying, or fabricate a timestamp. If this UAT must retain a strict zero-SMTP rule, stop relying on the current operational-email path until an approved configuration/code gate is added.

For KKR.TO risk visibility specifically, continue the current safe exclusion and use an independent broker/manual check if an active position decision is being considered. No automated remediation is supported by this audit.

## 3. Opportunity evidence and UAT-08

**VERIFIED PASS for continued snapshot 77 consumption.**  
**VERIFIED DEFECT remains for UAT-08.**

- US PM-009 technical evidence remains `2026-12-28`.
- TSX PM-009 technical evidence remains `2026-12-24`.
- Valid technical targets did not disappear.
- Four unsupported Opportunity rows remain excluded:
  - ANT: insufficient US history.
  - ATH.TO: insufficient TSX history.
  - BIP.TO: insufficient TSX history.
  - BIP-UN.TO: stale since 2026-11-30.
- Snapshot-wide `DataAsOfSession` remains TSX-global at 2026-12-24.
- Row-level dates remain listing-specific and are correctly used by the PM-009 target builder.
- The global metadata defect did not override US row evidence in monitoring.

UAT-08 remains:

- Opportunity scheduler due logic uses the TSX calendar for a mixed-market universe.
- Snapshot-level date and stale metadata use the TSX calendar globally.
- The approved 09:13 manual refresh is a temporary recovery, not a permanent fix.

## 4. Reduced US PM-009 coverage

Yesterday: 10 US symbols  
Today: 3 US symbols

| Previously monitored symbol | Previous source | Current Opportunity / authoritative state | Today | Reason |
|---|---|---|---|---|
| AVGO | Technical + manual | `WAIT FOR PULLBACK`; current manual Entry 390 and Target 400 | Included | Active manual plan plus current technical levels |
| CABA | Authoritative holding action + technical | Active `ADD / STAGED ENTRY`, but effective state blocked by latest failed EOD attempt | Excluded | Effective-state gate, not stale technical evidence |
| KKR | Opportunity technical | `WATCH` | Excluded | Does not meet the PM-009 watch-action whitelist; KKR.TO is the Canadian listing/risk position |
| KO | Opportunity technical | `BUY WATCH` | Included | Qualifying watch candidate |
| KR | Opportunity technical | `WAIT FOR PULLBACK` | Excluded | Setup/action deterioration; not `BUY WATCH` / `REVERSAL WATCH` |
| MCD | Opportunity technical | `WATCH / NO CHASE` | Excluded | Setup/action deterioration; non-qualifying action |
| MSFT | Opportunity technical | `WATCH` | Excluded | Non-qualifying watch action |
| PG | Opportunity technical | `WATCH`; previous authoritative action invalidated Dec 28 | Excluded | Current action no longer qualifies |
| ROL | Opportunity technical | `WATCH` | Excluded | Current action no longer qualifies |
| WMT | Opportunity technical | `WATCH / NO CHASE`; previous authoritative action invalidated Dec 28 | Excluded | Current action no longer qualifies |
| NVO | Not in prior set | `BUY WATCH` | Included today | Newly qualifying watch action |

**Conclusion:** The reduction is primarily legitimate eligibility/setup deterioration plus the CABA lifecycle-gate effect. No evidence shows a general US listing/calendar/currency regression.

Hidden UI visibility is not the cause. PG and WMT's prior hidden preference does not override current action eligibility, and PM-009 continues to use the unfiltered internal board.

## 5. CABA authoritative effective state

### Classification

**VERIFIED DEFECT in effective-state lifecycle semantics.**

December 28 facts:

1. Run `246` completed as `PartialSuccess` at 16:30:34 ET and validated/published 59 holdings, including CABA.
2. CABA was still Active and LastValidated at `2026-12-28 16:30:21 ET`.
3. Run `247` started later, reached `SignalsAuditCaptured`, then became orphaned and was recovered as Failed.
4. The later failed run did not replace, supersede or contradict CABA's Final Action record.
5. It did set global `signalsAudit.settings.lastEodEvaluationComplete = false` and `lastEodEvaluationUtc` to the later failed attempt.
6. `EvaluationStatusReader` exposes any later incomplete attempt as `LastAttemptFailed`.
7. `FinalActionStatusResolver` then marks prior recommendations non-actionable before checking that the earlier successful validation belongs to the same completed exchange session.

### Current impact

Three active FINAL ACTION records exist:

- CABA: `ADD/STAGED ENTRY`
- AVGO.TO: `EXIT/TAKE PROFIT`
- QSR.TO: `STARTER ENTRY`

The global failed-attempt gate can affect all active records. AVGO.TO and QSR.TO still receive PM-009 technical monitoring through other valid Opportunity/manual board paths. CABA's fallback candidates are valid `REVERSAL WATCH` action IDs, but their scores are `13` and `15`, below the required watch score of `50`; therefore neither can enter the PM-009 board.

### Assessment

The gate is conservative and prevents false trading recommendations, but it is over-broad for same-session mixed outcomes. A failed later run should not erase the usability of a completed earlier successful publication for the same symbol and completed session unless it supplies contradictory evidence or explicitly supersedes that symbol.

**Recommended after market close:** preserve the latest completed successful evaluation per symbol/session and do not let a later failed global attempt invalidate it solely by recency. Add focused tests for:

- Successful run followed by orphaned same-session run.
- Successful session publication with a later failed global run.
- Genuinely failed/missing symbol evidence.
- Contradictory later completed publication.

No bypass or policy change is recommended during today's UAT.

## 6. December 28 remediation regression

| Item | Result | Evidence |
|---|---|---|
| UAT-01 hidden-row eligibility | **VERIFIED PASS** | Monitoring continues to use the unfiltered internal board; no active eligible row was excluded only for being hidden. |
| UAT-02 frontend refresh | **VERIFIED PASS** | Portfolio snapshot refreshed to 10:27:52 ET; Trading Decisions remains part of the global refresh path. |
| UAT-03 closure classification | **VERIFIED PASS** | TSX and US session dates remain listing-specific; the only current degradation is genuine KKR.TO stale quote. |
| UAT-04 process ownership | **VERIFIED PASS** | One current API PID `22888`, same PID in every scheduler log. |
| UAT-05 economic consolidation | **PARTIAL / VERIFIED DEFECT** | AVGO.TO equivalent-resistance consolidation passed; QSR.TO support/retest produced redundant previews. |
| UAT-06 lifecycle/orphan recovery | **VERIFIED PASS + NEW DEFECT** | Orphan recovered safely, but the later global failure incorrectly blocks prior same-session recommendations. |
| UAT-07 personal semantics | **VERIFIED PASS / NOT OBSERVED** | No personal regression event today; existing direction/re-arm rules remain intact and no false personal event occurred. |

## 7. Event and notification quality

Incremental window since 09:30:

- 6 monitoring events.
- 5 PM-009 Shadow previews.
- 0 personal events.
- 0 Live deliveries.
- 0 false confirmed BUY events.
- 11 zero-event runs.

### Events

| Time | Symbol | Event | Level / price | Transition |
|---|---|---|---|---|
| 09:30:22 | QSR.TO | Technical Review | RetestZone 114.1539; observed 114.55 | WAIT → SUPPORT_TEST |
| 09:30:22 | MFC.TO | Technical Review | EMA20 58.674; observed 58.81 | WAIT → BREAKOUT_TEST |
| 09:30:22 | QSR.TO | Technical Review | Support / confluence 114.1539; observed 114.55 | WAIT → SUPPORT_TEST |
| 09:40:20 | AVGO | Technical Review | SWING_HIGH 403.00; observed 404.77 | APPROACHING → BREAKOUT_TEST |
| 09:40:20 | AVGO.TO | Technical Review | Confirmed resistance 15.23; observed 15.30 | APPROACHING → BREAKOUT_TEST |
| 09:40:20 | AVGO.TO | Technical Review | SWING_HIGH resistance 15.23; observed 15.30 | APPROACHING → BREAKOUT_TEST |

All wording correctly states that the five-minute observation was already at/beyond the level and that exact touch time is unavailable for a skipped intermediate sample.

### QSR.TO consolidation finding

**VERIFIED DEFECT relative to the one-economic-episode requirement.**

The two QSR.TO previews:

- Same symbol, CAD listing and session.
- Same direction.
- Same anchor `114.1539`.
- Same episode sequence `1`.
- Same observation price and timestamp.
- One is `RetestZone`; the other is `Support / CONFLUENCE_ZONE`.
- The Support row carries `BUY WATCH`; the RetestZone row does not.

The current economic key includes `LevelKind`, so they produced separate deliveries. These are distinct evidence representations of the same support area and actionable opportunity episode, not two independent economic events. Under the proposed policy, one notification should contain both evidence sources.

### AVGO.TO consolidation

**VERIFIED PASS.**

Two equivalent ResistanceTarget events at 15.23 from separate labels produced one Shadow preview. Existing UAT-05 consolidation remains effective for exact same-level/kind duplicates.

### Canadian personal and Swing monitoring

- BCE.TO personal Target 34.00 remained active.
- MDA.TO personal Target 48.00 remained active.
- No personal transition or delivery occurred.
- AVGO.TO, KKR.TO and MSFT.TO remained in the three-position Swing monitor.
- KKR.TO was unavailable after its quote aged past ten minutes.
- Swing alerts: 0.
- Re-arm: no new re-arm event observed today.

## 8. Cross-day notification lifecycle

No event was generated solely because the calendar date changed.

Observed events were:

- Initial valid observations entering a test state.
- Or genuine crossing from APPROACHING to BREAKOUT_TEST.

However, the current identity includes `EvidenceSession` and episode sequence. When a new completed evidence session creates a new structural level key, a continuing technical setup can become a new episode even if the economic opportunity is unchanged. Current behavior is therefore not yet guaranteed to meet the proposed “one actionable notification per meaningful opportunity episode, not per day.”

The current morning run also exposed the narrower QSR same-cycle dedupe gap. Cross-day continuation should be tested after a full-session evidence rollover with unchanged setup.

## 9. Safety

### PM-009 delivery safety

- PM-009 mode: Shadow.
- Live PM-009 deliveries: `0`.
- Pending PM-009 deliveries: `0`.
- No PM-009 SMTP attempt.

### Operational email safety

**VERIFIED EXCEPTION ACCEPTED.**

One operational Automation email was sent:

- Operation key: `swing-monitor-degraded:2026-12-29`
- Created: 09:50:25 ET
- Sent: 09:50:37 ET
- Trigger: three consecutive nonhealthy Swing checks.

This is separate from PM-009 Live delivery. Under the original criterion it was an SMTP-criterion failure; under the accepted 10:45 policy it is a required operational risk warning and is permitted.

Because the operation key is day-scoped and deduplicated, no additional identical warning is expected today, but that does not erase the acceptance failure.

### Business-data safety

- No FINAL ACTION recommendation write.
- No AuditLog write.
- No portfolio item mutation.
- No Risk Plan mutation.
- No broker-stop mutation.
- Historical events and previews remain intact.

## 10. Findings by action priority

### 1. Operational policy

1. **Operational warning email is accepted as an explicit exception.**
   - One warning email was sent at 09:50.
   - Do not disable the monitoring warning path during UAT.
   - Keep PM-009 trading emails in Shadow.

### 2. Fix after market close

1. **UAT-08:** mixed-market Opportunity scheduler and snapshot freshness semantics.
2. **CABA lifecycle gate:** a later failed global EOD execution should not erase usability of an earlier successful publication for the same symbol/session.
3. **QSR-equivalent technical dedupe:** Support and RetestZone at the same economic support anchor should consolidate.
4. **Swing stale-data UI visibility:** expose a direct risk-row monitoring status rather than relying primarily on operational email/database records.

### 3. Continue observing

1. KKR.TO provider timestamp and quote recovery.
2. KKR.TO stop/target availability and any real Swing transition.
3. Personal Entry/Target events, re-arm and distinct-instruction behavior.
4. AVGO.TO and CABA listing independence.

### 4. Deferred enhancements

1. One notification per meaningful cross-day opportunity episode.
2. Provider fallback/alternate quote strategy, only after explicit approval and policy review.
3. Broader CABA and FINAL ACTION lifecycle replay tests.

## Final decision

**CONDITIONAL GO with the operational-risk email exception explicitly accepted.**

Technical Shadow monitoring is functioning, PM-009 Live delivery remains disabled, and KKR.TO is safely excluded while stale. The 09:50 operational warning is retained as an accepted risk-safety notification, not a PM-009 trading email.

Continue observing with KKR.TO quote freshness, CABA effective state and QSR deduplication as active conditions. Keep UAT-08 through UAT-11 for after-market remediation.
