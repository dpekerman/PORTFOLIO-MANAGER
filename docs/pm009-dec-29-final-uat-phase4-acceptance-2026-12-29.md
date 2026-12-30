# PM-009 — Final Combined-Market UAT and Phase 4 Acceptance

**Audit time:** December 29, 2026, 18:11 ET
**Branch:** `feature/pm-009-trading-decisions`  
**Database:** `PortfolioManagerLocal`  
**Mode:** Strictly read-only; no refresh, trigger, code, SQL, migration, configuration, scheduler, broker, or Live-delivery action.

## Executive decision

**Phase 4: CONDITIONAL ACCEPTANCE.**

The regular session completed, all 79 scheduled five-minute monitoring cycles persisted, EOD completed with terminal states, authoritative December 29 evidence was published, and PM-009 remained Shadow-only with zero Live deliveries. UAT-08, UAT-09, UAT-10 and UAT-11 remain verified defects requiring targeted post-close remediation.

| Area | Decision |
|---|---|
| Phase 4 acceptance | **CONDITIONAL GO** |
| UAT-08–UAT-11 remediation | **GO** |
| Phase 6 — automatic technical levels | **GO after Phase 4 fixes** |
| Simplified Phase 7 — intraday confirmation | **PLANNED after Phase 6** |
| Phase 5 — actionable-only notification policy/safety | **PLANNED** |
| Enhanced Shadow / controlled-email validation | **PLANNED; not authorized yet** |
| Live email activation | **NO-GO** |

## 1. EOD completion

Both US and TSX regular sessions ended. Two scheduled EOD executions occurred today; they did not overlap:

| Run | Started | Completed | Result |
|---|---|---|---|
| 248 | 15:15:33 ET | 16:33:26 ET | `PartialSuccess` |
| 249 | 16:45:09 ET | 16:47:52 ET | `PartialSuccess` |

Both runs:

- Completed Refresh, RSI, Snapshot and Final Action publication.
- Published 59 holdings.
- Were terminal, with no Running/orphaned row.
- Reached legitimate `PartialSuccess` only because ANT, ATH.TO, BIP.TO and BIP-UN.TO lacked current usable evidence.
- Used the same API PID `22888`.

Run 249 completed the Value Screener step and was the final authoritative completed-session pass at 16:47:51 ET. CABA/QSR lifecycle changes from run 248 were intentional EOD changes, not monitoring mutations.

### Opportunity 18:05 result

**COMPLETED.**

- Refresh state started: 18:05:39 ET.
- Snapshot 78 persisted: 18:10:57 ET.
- Schedule recorded: `Succeeded` at 18:11:05 ET.
- Snapshot status: `Partial`, solely because `CAD=X` benchmark history was unavailable.
- 83/84 US rows and 143/147 TSX rows are current for December 29.
- Expected excluded rows: ANT, ATH.TO, BIP.TO (`NoScan`), BEP-UN.TO and BIP-UN.TO (`StaleScan`).
- No FINAL ACTION, portfolio, Risk Plan or broker mutation resulted from the refresh.
- API health remained `200`, and PID `22888` remained the same.

UAT-08 is verified for the asymmetric December 28 calendar case: the scheduler's TSX-global logic skipped a US session because TSX was closed. Today's normal mixed-market execution **PASSED**, but did not test the asymmetric-holiday path that requires remediation.

## 2. Complete monitoring session

Expected cycles: **79**, 09:30–16:00 inclusive.  
Actual completed: **79/79**.

| PM-009 status | Runs |
|---|---:|
| Healthy | 4 |
| Degraded | 75 |
| Failed | 0 |
| Skipped | 0 |
| Missing | 0 |
| Incomplete | 0 |

- 75 runs were zero-event.
- 8 monitoring events and 7 Shadow previews were created.
- 20 requested symbols / 55 eligible levels.
- Normal steady state: 19/20 usable.
- The one close cycle was correctly Healthy with zero usable quotes because all 20 listings were in expected POST/CLOSED state.
- Latest normal regular-session run: 15:55 ET.
- Latest scheduled cycle: 16:00 ET, terminal and correctly classified.
- No process restart or listener conflict occurred.

Swing runs were 79 total:

- 3 Healthy.
- 75 Degraded.
- 1 `QuotesUnavailable` at close.
- 0 failed.
- 0 alerts or delivery failures.

## 3. Snapshot 77 and listing coverage

Intraday PM-009 technical evidence correctly remained:

- US: December 28.
- TSX: December 24.

Snapshot 77 coverage:

- US: 83/84 current.
- TSX: 144/147 current.
- Expected exclusions: ANT, ATH.TO, BIP.TO (`NoScan`) and BIP-UN.TO (stale 2026-11-30).

PM-009 monitored 3 US symbols / 9 levels and 17 TSX symbols / 46 levels. AVGO, AVGO.TO, BCE.TO, MDA.TO, CNR.TO, CP.TO, MSFT.TO and KKR.TO remained listing-specific in USD or CAD. No US-underlying substitution occurred. Hidden UI rows remained eligible independently of visibility.

Snapshot 78 now supplies post-close December 29 evidence for both exchanges. The normal 18:05 run itself worked; UAT-08 still remains for asymmetric-holiday correctness and snapshot metadata semantics.

## 4. KKR.TO

**Classification: PROVIDER ISSUE.**

Provider timestamp progression:

- 09:30:01 ET initial quote.
- No advancement for approximately five hours.
- New timestamp `15:04:35 ET` enabled 2 healthy cycles at 15:05 and 15:10.
- It did not advance again through close and was rejected from 15:15 onward.

Swing stop/target monitoring therefore recovered briefly but was unavailable for most of the session. The stale quote was never used to advance state or fire an alert. No threshold was relaxed and no underlying-US substitution occurred. Other prolonged issues: none. IPO.TO and RUS.TO had transient stale periods and recovered.

KKR.TO's one technical event at 15:05 used the recovered, valid 19.81 CAD quote against 19.9712 CAD support; this was a legitimate five-minute crossing, not fabricated evidence.

## 5. Today's PM-009 event history

| Time | Symbol | Level | Price | Transition | Preview |
|---|---|---|---:|---|---|
| 09:30 | QSR.TO CAD | RetestZone 114.1539 | 114.55 | WAIT → SUPPORT_TEST | 1 |
| 09:30 | MFC.TO CAD | EMA20 58.674 | 58.81 | WAIT → BREAKOUT_TEST | 1 |
| 09:30 | QSR.TO CAD | Support 114.1539 | 114.55 | WAIT → SUPPORT_TEST | 1 |
| 09:40 | AVGO USD | SWING_HIGH 403.00 | 404.77 | APPROACHING → BREAKOUT_TEST | 1 |
| 09:40 | AVGO.TO CAD | Resistance 15.23, 2 evidence sources | 15.30 | APPROACHING → BREAKOUT_TEST | 1 consolidated |
| 14:30 | IPO.TO CAD | Resistance 17.465 | 17.47 | APPROACHING → BREAKOUT_TEST | 1 |
| 15:05 | KKR.TO CAD | Support 19.9712 | 19.81 | APPROACHING → SUPPORT_TEST | 1 |

There were 8 event rows because AVGO.TO and QSR.TO had two rows each, but 7 deliveries.

- AVGO.TO equivalent-resistance consolidation passed.
- QSR.TO RetestZone/Support duplicated one economic support event and failed UAT-10.
- No personal event, re-arm or new episode occurred today.
- First-observation versus crossing wording was correct.
- No Swing precedence case was exercised.
- No false intraday BUY confirmation occurred.

## 6. Authoritative EOD integrity

Today's completed EOD legitimately restored a terminal authoritative state:

- `WCN.TO`: new active `STARTER ENTRY`.
- `AVGO.TO`: `EXIT / TAKE PROFIT` remained active.
- `CABA`: prior `ADD / STAGED ENTRY` invalidated because today's authoritative action became `Hold / Watch for Add`.
- `QSR.TO`: prior `STARTER ENTRY` invalidated because today's authoritative action became `WATCH / NO CHASE`.

Thus today's successful evaluation corrected the CABA/QSR non-actionable state without bypassing safeguards. The final active recommendation count is 2. The UAT-09 defect still exists: a later failed/orphaned attempt can temporarily suppress a prior successful same-session publication; today's successful pass demonstrated recovery, not correction.

## 7. Notification safety

- PM-009 Live deliveries: **0**.
- PM-009 SMTP attempts: **0**.
- PM-009 Shadow previews today: **7**.
- Historical previews were not replayed.
- Operational/EOD emails: **3**, reported separately from PM-009:
  - 09:50 Swing degradation warning.
  - 16:33 scheduled EOD summary.
  - 16:47 scheduled EOD summary.
- No repeated KKR degradation warning; the operation key deduplicated it.

The Swing warning remains explicitly accepted. The two EOD summary emails are ordinary non-PM-009 operational notifications; their usefulness and possible duplication should be reviewed, but they are not PM-009 trading emails or Live activation.

No portfolio item, Risk Plan, broker-stop or unauthorized FINAL ACTION mutation occurred beyond the EOD lifecycle and audit records described above.

Current behavior still notifies routine support/breakout tests. The proposed Phase 5 policy should restrict delivery to actionable confirmations, actionable EXIT/TRIM, material invalidation, personal conditions and important risk events. This is a policy enhancement, not a Phase 4 runtime failure.

## 8. Remaining remediation

### UAT-08 — Mixed-market Opportunity scheduling

- **Root cause:** TSX-global scheduler and snapshot-level freshness semantics.
- **Additional consequence to verify:** 18:05 behavior on today's normal mixed-market day; do not infer failure before the scheduled time.
- **Correction:** derive due/recording health from both exchange calendars; retain listing-level dates.
- **Tests:** TSX holiday/US session, US holiday/TSX session, normal combined day, missed-run catch-up, stale metadata.
- **Migration:** none expected.

### UAT-09 — Authoritative lifecycle

- **Root cause:** latest global failed attempt sets `LastAttemptFailed`, suppressing prior same-session valid publication.
- **Correction:** preserve the latest completed successful symbol/session validation unless later evidence supersedes, contradicts or invalidates that symbol.
- **Tests:** success→orphan same session, missing symbol, contradictory completed result, CABA/QSR/AVGO.TO consumers.
- **Migration:** none expected; coordinate with PM-024.

### UAT-10 — Economic deduplication

- **Root cause:** technical identity includes `LevelKind`, so Support and RetestZone at the same economic anchor differ.
- **Correction:** consolidate equivalent same-symbol/currency/direction/anchor/session/episode evidence while preserving all event rows.
- **Tests:** QSR, AVGO.TO, distinct prices, directions, manual instructions and genuine re-arm.
- **Migration:** none expected.

### UAT-11 — Stale risk visibility

- **Gap:** no per-position visible stale status in Swing UI.
- **Correction:** reuse current warning/status components to show `Quote unavailable/stale` on the affected risk row.
- **Tests:** stale, recovered, after-close expected closure, KKR TSX CAD basis.
- **Migration:** none expected.

## 9. Cross-day notification lifecycle

Current keys include evidence session, so an unchanged setup may receive a new notification after technical evidence rolls forward. Preserve state/episodes but change delivery eligibility to semantic opportunity identity in Phase 5. Genuine re-arm, new actionable FINAL ACTION, materially changed level, invalidation and distinct personal instructions must remain deliverable.

## 10. Phase 4 exit checklist

| Criterion | Result |
|---|---|
| 1. Five-minute scheduler reliability | **PASS** — 79/79 |
| 2. Combined US/Canadian monitoring | **PASS** |
| 3. Listing-specific quote/evidence | **PASS** |
| 4. Frontend automatic refresh | **PASS** — previously verified |
| 5. Stale quote rejection | **PASS** |
| 6. Per-position stale-risk visibility | **FAIL** — UAT-11 |
| 7. Persistent states/events | **PASS** |
| 8. Economic deduplication | **FAIL** — UAT-10 |
| 9. Manual semantics | **PASS / runtime NOT OBSERVED today**; deterministic tests exist |
| 10. Re-arm | **PASS tests / runtime NOT OBSERVED today** |
| 11. Authoritative EOD/lifecycle | **CONDITIONAL** — completed today; UAT-09 remains |
| 12. Shadow/operational notification safety | **PASS** under accepted operational exception |
| 13. Mixed-market Opportunity scheduler | **PARTIAL PASS / VERIFIED design defect** — normal run passed; asymmetric calendars and TSX-global metadata remain open |
| 14. Restart/process ownership | **PASS** |

## 11. Readiness and sequence

1. **Two-day combined-market UAT:** completed.
2. **Phase 4 remediation:** next; resolve UAT-08 through UAT-11.
3. **Phase 6:** automatic technical-level discovery after focused fixes and runtime checks.
4. **Simplified Phase 7:** planned; reuse five-minute observations, existing Status and Next Condition, without advanced candle/volume infrastructure.
5. **Phase 5:** planned actionable-only notification policy, cross-day identity, guarded Live path, stale-queue expiry and restart safety.
6. **Enhanced Shadow validation and controlled email test:** planned and separately authorized.
7. **Live activation:** not authorized.
8. **PM-043 / PM-044:** remain OPEN/DEFERRED and do not block PM-009.

## Final acceptance

- **Phase 4:** **CONDITIONAL ACCEPTANCE; 18:05 runtime verification completed**.
- **UAT remediation:** **GO**.
- **Phase 6:** **CONDITIONAL GO** after Phase 4 fixes.
- **Simplified Phase 7:** **PLANNED**.
- **Phase 5 policy/safety implementation:** **PLANNED**.
- **Enhanced Shadow / controlled email test:** **PLANNED; authorization required**.
- **Live email activation:** **NO-GO**.

Do not repeat another full trading-day Phase 4 UAT solely for testing. Focused tests, a controlled restart, verified scheduler execution and appropriate runtime checks should be sufficient to close Phase 4 after the four corrections.
