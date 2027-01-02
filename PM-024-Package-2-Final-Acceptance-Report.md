# PM-024 / PM-009: Package 2 Final Acceptance Report

Report date: 2027-01-01 (environment clock). Implementer: Claude Sonnet 5.6. Independent reviewer: GPT-5.3-Codex.

## 1. Repository baseline and working tree

| Item | Value |
|---|---|
| Branch | `fix/pm-009-trading-decisions-uat-remediation` (PR #106) |
| HEAD | `83eac3b`, equal to the remote branch |
| Package 2 and first remediation | Staged, not committed |
| This round | Unstaged changes on top (backend and tests only) |
| Commit, merge, push, deploy | None |
| Database schema, operational holdings, saved plans | Not changed |
| Notifications | Shadow only |

PR #106 does not contain any Package 2 work until you commit and push.

## 2. Approved decisions and results

| Decision | Result |
|---|---|
| Keep advisory inclusion and Core "Hold / Review" | Unchanged |
| Explain significant advisories in Review | Stored reasons are shown. When none is stored, Review now says so; nothing is invented |
| Intraday outage recovery | Implemented |
| Notes-only edits keep monitoring state | Implemented |
| Cached FINAL ACTION freshness | Defect confirmed and fixed (below) |
| Security updates | Recommendation only (section 10) |
| Database safeguard | Recommendation only (section 11) |

**Cache freshness.** The cache lives up to 10 minutes in one process. A headless end-of-day or pre-market run publishes from another process, so a cached action could be older than the published one. A newer publication with a **different** action now wins. Opportunity scan copies are preview evaluations that Portfolio does not show, so the cache still takes precedence over them. The Portfolio page itself can still show the older cached action for up to 10 minutes.

## 3. Intraday recovery event semantics

- **Applies to:** personal plan levels, up and down. Technical levels and EOD confirmation are unchanged, including their 10-minute interruption rule.
- **Condition:** the last valid observation of the same session was on the unmet side, and the first fresh observation after more than 10 minutes meets the level.
- **Event:** one Manual Plan Review event (Shadow), with the text: "Detected after monitoring resumed: … condition is now met. The last observation before the interruption was at HH:mm UTC; the time and price of the crossing are unknown." It appears in the notification preview and in Review.
- **No event:** already triggered plans (until the 0.5% recovery), rejected or duplicate quotes, evidence older than the previous session, new, level-changed or restored plans, and crossings that happened and recovered entirely during the outage.
- **No provable crossing:** a level that is already met shows "already satisfied" instead of waiting.

## 4. Notes-only edit behaviour

**Cause:** the monitor identity included the plan's last-edit date, so editing any field on a later day created a new state.

**Now:** state follows the monitored configuration (plan level, price, direction, currency).

| Change | State |
|---|---|
| Notes or other non-monitoring fields | Kept, armed or triggered |
| Price or direction, including changing it and changing it back | Starts over |
| Replace (new plan) | Starts over |
| Archive then restore | Starts over, with a new episode |

No data migration is needed; existing states are picked up as they are.

## 5. Final independent review

The review was static and read-only: it covered this round's changes plus the previously unreviewed 6:5, 5:4 and 4:3 split matching.

| Item | Verdict |
|---|---|
| Overnight gap detection | PASS |
| Intraday recovery | PASS |
| Corporate-action guard, including 5:4 | PASS, with limitations (section 6) |
| Re-arm hysteresis | PASS |
| Notes-only edits | PASS |
| Duplicate suppression | **DEFECT**, fixed |
| Application restart | PASS |
| Evaluation-time precedence and cache freshness | PASS |
| One-active-plan concurrency | PASS |

**Defects fixed in this round**

| Source | Finding | Fix |
|---|---|---|
| Reviewer, High | Restore kept the old episode, so the next crossing reused a unique event key. In SQL Server the whole monitoring run would fail | Restore and configuration revert start a new episode |
| Own verification | "Approved plans" reconcile could add a second active plan for a ticker that had a different one (Package 1 path, outside the lock) | It now skips that ticker and reports it, and runs under the same lock |
| Own tests | Two states with the same processing time made "latest state" ambiguous | Observation time breaks the tie |

The three fixes above are covered by tests (the third by the revert test) but were made after or outside the review, so they were **not independently reviewed**. The test database is in-memory and does not enforce SQL unique indexes.

## 6. Corporate-action limitations

The guard compares the prior session's last observation with the restated previous close.

- Splits smaller than 6:5 (for example stock dividends) are not detected.
- **Special dividends** and other non-split restatements are not identified; a large one can look like a real gap.
- If the last observation was far from that day's close, a small split can be missed.
- If the last observation was 16–35% away from the close, a genuine gap alert can be suppressed (a warning is recorded).

## 7. Automated test and build results

| Command | Result |
|---|---|
| `cd backend\PortfolioManager.Tests; dotnet test --no-restore "-p:OutDir=$env:TEMP\pm-out\"` | **2,089 passed**, 0 failed, 8 skipped |
| `cd backend\PortfolioManager.Api; dotnet build -c Release --no-restore` | 0 errors; 2 NuGet advisory warnings |
| `cd frontend\portfolio-manager-ui; npx ng test --watch=false` | **877 / 877** (96 files) |
| `npx ng build --configuration=production` | Succeeded |
| `$env:E2E_PORT='4310'; npx playwright test trading-decisions trading-opportunities config-tabs pm009-configuration responsive-cards responsive-overflow smoke` | **498 passed**, 86 skipped, 0 failed (4 devices) |

No frontend code changed in this round.

**New or updated coverage:** outage crossing down and up with duplicates; resume without a crossing; already triggered; rejected observations; met-but-unprovable level; notes-only edit armed (same and next session) and triggered; level and direction revert; restore; cached versus published freshness; recovery text in Review; reconcile duplicate; existing gap, split and hysteresis tests. One policy test that required "no alert after 11 minutes" was updated to the approved behaviour.

## 8. Skipped tests

| Skipped (backend, 8) | Why |
|---|---|
| Account types SQL Server (3) | Opt-in LocalDB integration |
| RSI divergence scratch SQL (2), PM-033 (1), PM-003 (2) | Opt-in; need an isolated restored database |

None covers Trading Decisions, personal-level monitoring, FINAL ACTION or My Plan, so **none is a mandatory acceptance gap**. The 86 Playwright skips are not individually audited; the Trading Decisions workflows run on the device profiles they target.

**Related gap:** no automated test runs personal monitoring against real SQL Server. Recommended with the database task.

## 9. Scheduled deployment findings

Machine time zone: Eastern Standard Time. Nothing was disabled or modified.

| Task | Schedule | Effect on this code |
|---|---|---|
| `PortfolioManagerEodAutomation` | **Every day**, including weekends, 15:15 and 16:45; wakes the PC | **Republishes and restarts** |
| `PortfolioManagerSwingAlerts` | Monday–Friday from 09:30, every 5 minutes until 16:00 | Starts the published build if the API is down; **drives the personal-level monitor** |
| `PortfolioManager-PreMarketAI` | Monday–Friday 06:20 | Runs a separate copy in `D:\AI-portfolio-manager`; not affected by this working folder; sends email |

**EOD task details**

- Script: `D:\PORTFOLIO-MANAGER\scripts\run-eod-automation-trigger.ps1`.
- Source: `backend\PortfolioManager.Api`; output: its `publish` folder.
- Republish condition: any `.cs`, project file or `appsettings*.json` there is newer than `publish\PortfolioManager.Api.dll`.
- If publish succeeds, it **stops the running API, including a `dotnet run` one**, and starts the published build.
- **It can deploy uncommitted or unapproved code.** Committing does not protect against this; checking out a branch also refreshes file times.

**Today:** both runs (16:41, 16:45) failed at `dotnet publish`, and a failure email went to you and Liz. The log does not record why; a running published API holding the files is the likely cause. That process has since been stopped, so the **next run on Saturday January 2 at 15:15 will probably publish this uncommitted code**.

The current published build is dated December 31 16:19, before Package 1. If no other API is running on Monday, the swing-alerts task can start that old build.

**Safe temporary procedure (requires your authorization; administrator PowerShell)**

```powershell
Disable-ScheduledTask -TaskName PortfolioManagerEodAutomation
```

- Keep `PortfolioManagerSwingAlerts` enabled, otherwise Shadow monitoring stops.
- Start the API under test (`start-backend.bat`) before 09:30 Monday, so the task does not start the old published build.
- While disabled, end-of-day capture, snapshots and EOD confirmation do not run. Use the manual run in Config → Automation if needed.

**Restore after acceptance**

1. Merge, update the local branch to the approved commit, and stop the running API.
2. `cd backend\PortfolioManager.Api; dotnet publish -c Release -o publish`
3. `Enable-ScheduledTask -TaskName PortfolioManagerEodAutomation`

**Lasting fix (separate task):** have the task publish only a reviewed, tagged build from its own folder.

## 10. Separate security task and PR

**Verified with `dotnet list package --vulnerable --include-transitive` and the GitHub advisories**

| Package | Resolved | Severity | Patched | Where |
|---|---|---|---|---|
| `Microsoft.Bcl.Cryptography` | 10.0.2 | High ([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)) | 10.0.16 | API (transitive via `JwtBearer` and EF `SqlServer`), tests, all script projects |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | 10.0.15 | Moderate ([GHSA-47j5-f64q-w7xc](https://github.com/advisories/GHSA-47j5-f64q-w7xc)) | 10.0.16 | API (direct), tests, script projects |
| `Microsoft.Extensions.Identity.Core` | 10.0.15 | High ([GHSA-fq9x-gv3c-8fxr](https://github.com/advisories/GHSA-fq9x-gv3c-8fxr)) and Moderate | 10.0.16 | Tests and script projects; the API uses the installed 10.0.16 runtime |

- Version 10.0.16 of the two top-level packages is published. Compatibility with EF Core, SQL client and IdentityModel versions is **not yet verified**; restore, build and the full test run are required. Keep the other EF and ASP.NET packages on the same patch level.

**Exposure**

- `start-backend.bat` uses the `http` profile: `0.0.0.0:5000`, reachable from your network, **without TLS**.
- All 32 controllers use `[Authorize]`. There is no fallback policy, so a new unprotected controller would be open.
- Anonymous endpoints: setup (only while no user exists), setup status, login (rate limit and lockout), refresh and logout (cookie token), three automation endpoints (loopback plus secret), and `/api/health`.
- Swagger UI is enabled in Development, so it is reachable from the network too.

**Recommendation:** update the packages; decide whether LAN access is needed (bind to `localhost` if not, otherwise use HTTPS); disable Swagger for network callers; add a fallback authorization policy; run the full regression.

## 11. Separate database-integrity task

**Goal:** one active plan per user and listing, enforced by the database.

1. **Confirm identity first.** Plans are owned by `UserId`; the listing is `Symbol` (with exchange suffix; a CDR and its underlying differ). Verify that every write path stores the resolver's canonical symbol.
2. **Audit data.** A read-only check earlier in this work found 12 active plans and no duplicate tickers; repeat it before migrating.
3. **Index:** unique on `(UserId, Symbol)` filtered to `IsActive = 1`, replacing the current one that also includes role, intent and action.
4. **Compatibility:** map the violation to the existing conflict error. Replace archives and inserts in one save; verify statement order on SQL Server.
5. **Duplicates:** if any exist, the migration must stop and list them. No automatic archive or delete.
6. **Rollback:** recreate the previous index; no data changes are involved.
7. Keep the application lock, and add a SQL Server integration test.

## 12. Remaining manual UAT checklist

**Before you start**

- [ ] Decide on the EOD task (section 9).
- [ ] Restart the backend; the one running since 18:38 has none of the remediation.

**Visual**

- [ ] FFH.TO and RCI-B.TO show My Level, ↓, distance and "Watch protective stop at…".
- [ ] Recommendations match Portfolio.
- [ ] Action buttons are correct on held and unheld rows; check at phone width.
- [ ] Config → Trading Decisions shows the 0.5% re-arm setting.

**Persistence**

- [ ] Edit only the Notes of a protective plan; status stays as before.
- [ ] Open Create and Close Position, then cancel; holdings unchanged.

**Market session, Monday January 4 (Shadow)**

- [ ] A crossing records one event; movement within 0.5% records no more.
- [ ] Optional: stop the API for more than 10 minutes; a level met meanwhile is marked "Detected after monitoring resumed".
- [ ] A level gapped overnight records one "between trading sessions" event.

## 13. Readiness verdicts

| Area | Verdict | Condition |
|---|---|---|
| Implementation | **GO** | Approved scope complete and verified by tests |
| Integration | **CONDITIONAL GO** | Your acceptance; commit and push; CI green on PR #106; manual UAT |
| Operational (Shadow) | **CONDITIONAL GO** | Handle the EOD task; restart the API; observe a live session |
| Manual UAT | **PENDING** | You and Liz |
| Controlled Live / Real Live notifications | **NOT AUTHORIZED** | |

Package 3, PM-045 and PM-046 were not started.
