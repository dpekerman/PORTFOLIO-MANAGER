# PM-024 Package 2: Final Remediation and Independent Review

Report date: 2027-01-01 (environment clock). Branch: `fix/pm-009-trading-decisions-uat-remediation` (HEAD `83eac3b`). Implementer: Claude Sonnet 5.6. Independent reviewer: GPT-5.3-Codex.

> **Update:** limitations 1, 3 and 8 in section 9 are superseded by [PM-024-Package-2-Final-Acceptance-Report.md](PM-024-Package-2-Final-Acceptance-Report.md).

Nothing was committed, pushed or merged. No operational data or database schema changed. Notifications remain Shadow only.

## 1. Summary

- All four approved decisions are handled: advisory rule retained, overnight gap detection and re-arm buffer implemented, Manage Risk button deferred.
- The independent review found **3 real defects** in two passes. All three are fixed.
- A Strategic STARTER ENTRY lifecycle regression was added and passes.
- All automated tests and production builds pass.
- **Restart the backend before UAT.** The API started at 18:38 today predates these changes.

## 2. Independent source-code review

Both passes were static and read-only. The reviewer did not run the application or tests.

### Pass 1: existing Package 1 and Package 2 diff, before new work

| # | Area | Verdict | After remediation |
|---|---|---|---|
| 1 | FINAL ACTION cache/snapshot freshness | **DEFECT** | Fixed |
| 2 | Tracked actionable vs newer holding recommendation | CONCERN (caused by #1) | Fixed with #1 |
| 3 | Multi-account / multi-lot aggregation | PASS | |
| 4 | Advisory classification and deduplication | PASS | |
| 5 | ADD eligibility for existing holdings | PASS | |
| 6 | Legacy plan archival and replacement | **DEFECT** | Fixed in code; index change recommended |
| 7 | Historical plan data preservation | PASS | |
| 8 | Position-management eligibility and authorization | PASS | |
| 9 | Stop-only monitoring and projection | PASS | |
| 10 | Grid and CSV consistency | PASS | |

### Findings

| # | Severity | Finding | Fix and test |
|---|---|---|---|
| F1 | Medium | A published action was compared with the scan copy's **evidence** time instead of its **evaluation** time, so an older published action could win | Compare evaluation times; an "Awaiting Data" copy is compared by its scan time. Test `ScanCopyEvaluatedAfterThePublishedAction_Wins_EvenOnOlderEvidence` |
| F2 | High (reviewer); narrow in practice | Two simultaneous creates could both pass the one-active-plan check, because the unique index also includes role, intent and action | Create, Replace and Restore now check and save one at a time. Test `ConcurrentCreates_ForOneTicker_LeaveOnlyOneActivePlan` |
| F3 | High (pass 2) | 5:4-type splits were not recognised by the new gap guard, so a false gap alert was possible | 6:5, 5:4 and 4:3 are now matched in the monitor. Test case `(84, 31)` |

**Pass 2** covered the new monitoring code: re-arm buffer **PASS**, lock **PASS**, configuration default **PASS**, gap detection **DEFECT** (F3). The F3 fix is verified by tests but was not reviewed a third time.

**Recommended, not done:** change the database unique index to `UserId + Symbol` for active plans. It needs a migration and your approval. The current lock is sufficient only while a single API instance runs.

## 3. Approved decisions

### 3.1 Advisory inclusion: retained

Automatic rows: Profit Protection, Stop Breach, Risk Review, Hold / Review. Routine HOLD, Technical Caution, Overbought and No Add are excluded unless another recommendation or an active plan exists.

**Hold / Review verification.** It is not a generic fallback (the fallback is "Hold"). It is emitted only for:

| Role | Condition |
|---|---|
| Core | Breakdown, Active Sell Trigger, **or a Technical Caution trend** (EMA10 below EMA20, price below SMA50, RSI 35 or higher) |
| Strategic-Income | Active Sell Trigger |

**Nuance for you:** for Core holdings, a Technical Caution trend alone yields "Hold / Review", while Strategic roles label the same evidence "Hold / Technical Caution", which is excluded. No policy was changed. If you want them treated alike, the smallest change is to skip a Core "Hold / Review" when Technical Caution is its only cause. Which cause applies to your current TSU.TO and MRU.TO rows is not stored with the published action and was not determined.

### 3.2 Overnight gap detection

**Behaviour.** Personal price levels keep their monitoring state across sessions. The first valid observation of a new session is compared with the last observation of the immediately preceding exchange session. A crossing raises one Shadow event: "crossed the … condition between trading sessions". Technical levels reset each session as before, and EOD confirmation is unchanged.

**Evidence** (`TradingDecisionMonitorServiceTests`; a new service instance per observation simulates restarts):

| Case | Result | Test |
|---|---|---|
| Gap down and gap up across Dec 31 to Jan 4 (holiday and weekend) | Exactly one event each | `GapThroughPersonalLevel_BetweenSessions_RaisesOneEvent` |
| No previous close | No event | `UnverifiablePriorSession_NeverClaimsAGap` |
| 2:1 and 5:4 split | No event, warning | same |
| A session in between was not observed | No event | same |
| Already triggered plan | No duplicate; new event only after recovery | `TriggeredPlan_StaysTriggeredNextSession_UntilItRecoversThenCanGapAgain` |
| Edited level | No event | `EditedPlan_DoesNotGapAgainstItsPreviousConfiguration` |
| New plan already beyond level | No event | existing `InitialSatisfiedPersonalCondition…` |
| Stale quote, wrong currency or listing, duplicate timestamp | Rejected | existing validator and monitor tests |

**Corporate-action guard.** The quote provider restates the previous close after a split, while a real gap does not change it. If the prior observation and the previous close differ by a split-like ratio, no crossing is claimed and the monitor run records a warning.

### 3.3 Re-arm hysteresis

- A stop at C$2,920 re-arms at or above C$2,934.60. An upward level re-arms at or below `level × (1 − 0.5%)`.
- It affects re-arming only. The level and the first crossing are unchanged.
- **Setting:** `PersonalRearmBufferPercent`, default **0.5**, range 0–5. It is set in Config → Trading Decisions ("Personal re-arm recovery (%)"), in `trading-decision-monitor-config.json`, or in the `TradingDecisionMonitoring` appsettings section. Older saved files keep the default.
- 0 restores the previous behaviour.
- Tests: exact boundaries (`PersonalLevel_RearmsOnlyAfterTheRecoveryBuffer`) and flapping plus a later crossing (`StopOnlyPlan_MonitorsCrossingRearmsAndSurvivesRestart`).
- Two older tests assumed any tick back re-arms and were updated to the approved behaviour.

### 3.4 Manage Risk button

Not restored. Deferred to PM-045; risk functionality elsewhere is untouched.

## 4. Strategic STARTER ENTRY lifecycle regression

`StrategicStarterEntryLifecycleTests` drives the real engine, Signal Tracker capture, Open Decisions, Trading Decisions and intraday monitor. Result: **passed**.

1. The engine produces STARTER ENTRY; a candidate alone is not shown as a confirmed entry.
2. EOD capture creates one recommendation, and Trading Decisions shows the Buy row.
3. A failed support test records SETUP_FAILED and a technical-invalidation event; the authoritative action is unchanged intraday.
4. EOD reassessment on damaged evidence invalidates the recommendation; no confirmation is produced.
5. The next build removes the Buy row; the personal plan is unchanged.

Limits: the intraday step uses a controlled support level, and this is not a real market session. The reward/risk policy was not changed.

## 5. FINAL ACTION consistency

- Trading Decisions reads the existing FINAL ACTION; nothing is recalculated.
- Order per open lot: cached result, otherwise the newer **evaluation** of published action and scan copy (F1).
- Covered by tests for newer published, newer scan copy, routine HOLD on plan rows, and advisory projection.
- Agreement with your live Portfolio page is not yet observed; see section 10.

## 6. ATH terminology

Labels on Trading Decisions, Trading Opportunities and the Portfolio card, and the Profit Protection reason text, now say **adjusted daily close** and state that these are not intraday traded prices. The calculation is unchanged.

## 7. Security advisory assessment

No packages were changed.

| Package (resolved) | Severity | Advisory | Path | Exposure here | Fix |
|---|---|---|---|---|---|
| `Microsoft.Bcl.Cryptography` 10.0.2 | High | [CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg): CPU denial of service on crafted JSON/CBOR | Transitive through `JwtBearer` and EF `SqlServer`; ships with the app | Token and SQL client paths; exploitability here not established | Pin 10.0.16 |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.15 | Moderate | [CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc): passkey processing, authenticated | Direct | Low: no passkey use found | Update to 10.0.16 |
| `Microsoft.Extensions.Identity.Core` 10.0.15 | High / Moderate | [CVE-2026-133289](https://github.com/advisories/GHSA-fq9x-gv3c-8fxr): Identity input normalization; reported by test projects | Through Identity packages | The installed shared runtime is 10.0.16 (patched) | Covered by the update above |

- **Exposure note:** `start-backend.bat` uses the `http` profile, which listens on `0.0.0.0:5000`. Devices on your network can reach the API and its login endpoint.
- **Recommendation:** a separate small PR moving the Identity and EF packages to 10.0.16 and pinning `Microsoft.Bcl.Cryptography` 10.0.16, followed by the full test run. This needs your approval.

## 8. Test and build results

| Command | Result |
|---|---|
| `cd backend\PortfolioManager.Tests; dotnet test --no-restore "-p:OutDir=$env:TEMP\pm-out\"` | **2,074 passed**, 0 failed, 8 skipped |
| `cd frontend\portfolio-manager-ui; npx ng test --watch=false` | **877 / 877** (96 files) |
| `$env:E2E_PORT='4310'; npx playwright test trading-decisions trading-opportunities config-tabs pm009-configuration responsive-cards responsive-overflow smoke` | **498 passed**, 86 skipped, 0 failed (4 devices) |
| `npx ng build --configuration=production` | Succeeded; 6 SCSS budget warnings, as before |
| `cd backend\PortfolioManager.Api; dotnet build -c Release --no-restore` | 0 errors; 2 NuGet advisory warnings |

The F3 fix is backend-only and came after the Playwright run; the backend suite and build were rerun after it.

**Files changed in this round:** `AutomationController`, `AutomationModels`, `TradingDecisionMonitorModels`, `TradingDecisionMonitorPolicy`, `TradingDecisionMonitorService`, `TradingDecisionPlanService`, `TradingDecisionApplicationRecommendations`, `CloseDecisionEffectiveness` (split check made reusable), `PortfolioEvidenceGate` (wording); the Config tab, ATH labels and one model field in the frontend; related tests and one new test file.

## 9. Remaining operational limitations

1. **Outage inside a session:** if observations are more than 10 minutes apart during one session, a crossing in between raises no event, and the status can stay waiting while price is beyond the level. This is the existing Package 1 rule, outside the approved cross-session scope. **Recommended next decision.**
2. **Gap detection needs the previous session:** if monitoring did not run then, the level shows "already satisfied" with no event.
3. Editing a plan (even notes) on a later day starts a new monitoring state.
4. Small stock dividends are not detected as corporate actions; a large special dividend can look like a real gap.
5. A status stays "triggered" while price is inside the 0.5% buffer.
6. The first monitor run after restart can raise one legitimate Shadow gap event from states saved in the previous session.
7. These alerts do **not** replace broker stop orders.
8. The EOD scheduled task republishes the backend from the working folder when source is newer, so it can run **uncommitted** code.

## 10. Updated manual UAT checklist

**First:** restart the backend (`start-backend.bat`) and hard-refresh the browser.

**Immediate visual**

- [ ] FFH.TO and RCI-B.TO show My Level, ↓, distance and "Watch protective stop at…".
- [ ] FFH.TO action matches Portfolio.
- [ ] CP.TO shows "SETUP FAILED / Technical setup"; no split words.
- [ ] Advisory rows are acceptable; decide on the Core "Hold / Review" nuance.
- [ ] Config → Trading Decisions shows "Personal re-arm recovery (%)" = 0.5 and saves.
- [ ] Review details and Portfolio card say "adjusted daily close".
- [ ] Check at phone width.

**Persistence and transactions**

- [ ] Edit a plan, reload, confirm it persists.
- [ ] Open Create Position and Close Position, then **cancel**; holdings unchanged.
- [ ] Export CSV and compare FFH.TO and RCI-B.TO with the grid.

**Market session (Shadow)**

- [ ] A crossing records one event; flapping within 0.5% records no more.
- [ ] Recovery beyond 0.5% shows RE-ARMED; the next crossing records a new event.

**Next session**

- [ ] A level gapped overnight records one "between trading sessions" event.
- [ ] WJX.TO starter candidate is kept, downgraded or removed according to new evidence.
- [ ] Your plans are still present.

## 11. Readiness verdicts

| Area | Verdict | Condition |
|---|---|---|
| Implementation | **GO** | Approved scope complete; automated verification passes |
| Integration | **CONDITIONAL GO** | Your independent acceptance, commit, CI green on PR #106, manual UAT |
| Operational (Shadow) | **CONDITIONAL GO** | Restart the backend; gap and re-arm behaviour not yet observed in a live session |
| Manual UAT | **PENDING** | You and Liz |
| Controlled Live / Real Live notifications | **NOT AUTHORIZED** | |

Package 3 was not started.
