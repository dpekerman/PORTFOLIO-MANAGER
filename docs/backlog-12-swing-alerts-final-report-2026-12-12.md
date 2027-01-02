# Backlog #12 — Final Verification Report (Swing STOP/TARGET Alerts + RSI Email Cleanup)

**Date:** 2026-12-12 **Branch:** `feature/pm-012-swing-alerts` (from `develop`)
**State:** implemented and verified in isolation. Not committed, pushed or deployed. Production monitoring is **disabled** (`SwingAlerts:Enabled` defaults to false). The production scheduled task was **not** registered, and the production database was **not** migrated.

## 1. Recommendation

**Close #12 for development.** Every code, migration, endpoint, scheduler and email requirement below passed in isolation. Live-market quote behavior is the only open item, and it **cannot** be verified on a Saturday. It must be confirmed during the first trading session before the alert limits are trusted. See section 7.

## 2. Requirement-by-requirement result

| # | Requirement | Result | Evidence |
|---|---|---|---|
| C1 | DST-safe Eastern schedule (no fixed UTC offset) | **PASS** | Registered a verification task. Exported XML: `StartBoundary=2026-12-12T09:30:00` (no offset), repeat `PT5M` for `PT6H30M`, Mon–Fri. Next run Monday 09:30 local. |
| C1 | Winter and summer boundaries | **PASS** | 10 runner tests: 09:30 / 09:29 / 08:59 / 16:00 / 16:31 ET in EST and EDT, plus Sunday. The same ET wall-clock times map to 14:30Z in winter and 13:30Z in summer. |
| C2 | EOD reminder independent of RSI | **PASS** | `ShouldSendSwingReminders` needs only a successful refresh. Tests: RSI Failed, NotEligible and Succeeded all send; refresh Failed or empty does not. |
| C3 | Configurable max live quote age (default 10 min) | **PASS** | Boundary: 600 s accepted, 601 s rejected. Config override tested. |
| C3 | Separately configured, verified feed-delay allowance | **PASS** | `SwingAlerts:FeedDelayAllowanceMinutes:{Tsx|Us|Cdr}`, default 0 (no assumed delay). Applies only to its own feed class. |
| C3 | Persisted quote progression | **PASS** | New table `SwingQuoteObservations`. A delayed quote is trusted only after its provider timestamp is seen advancing, across restarts. |
| C3 | Reject frozen / future / wrong-session / mismatched listing or currency | **PASS** | Frozen → "Unchanged". Backwards → "Unverified". Future and previous-session quotes rejected. Listing and currency mismatches rejected. |
| C3 | Unverified/unchanged vs provider failure | **PASS** | Reasons are prefixed `Unavailable`, `Stale`, `Unverified`, `Unchanged`, `Mismatch`. |
| C3 | Record actual quote age | **PASS** | Per-check ages are written to the check log. Per-listing sample count, sum, max and last age are persisted. |
| — | Focused tests | **PASS** | 77 / 77 (`SwingPriceAlertTests`) |
| — | Full backend suite | **PASS** | **1625 passed, 0 failed**, 4 skipped (existing SQL Server-only tests) |
| — | Angular unit tests | **PASS** | 772 / 772 (83 files); `tsc` clean |
| — | Scratch DB migration | **PASS** | Scratch DB built at the previous schema (50 migrations). Application startup applied `AddSwingPriceAlerts`: 3 tables created, `IX_SwingPriceAlerts_IdempotencyKey` is UNIQUE, history advanced. **Production DB still has 0 Swing tables and its last migration is unchanged.** |
| — | Isolated API endpoint | **PASS** | Scratch API on port 5099: no key → 403, bad key → 403, valid DPAPI key → 200 `NotTradingSession` (Saturday); test-email endpoint without JWT → 401. |
| — | Temporary Task Scheduler invocation | **PASS** | Task ran, called the scratch endpoint, log shows `Check returned 200`, result 0. Task and log then removed. |
| — | Controlled Gmail SMTP delivery | **PASS** | See section 4. |
| — | Production monitoring disabled, no prod data touched | **PASS** | No production task registered; production DB and runtime config files unchanged (timestamps verified). |

## 3. Defects found by the verification (and fixed)

1. **Task never started on battery.** Task Scheduler defaults to "don't start on batteries"; the task sat `Queued` on this laptop. Fixed in `setup-swing-alert-task.ps1` with `-AllowStartIfOnBatteries -DontStopIfGoingOnBatteries`. The existing EOD task script has the same default, outside this scope. It is being handled by branch `fix/eod-task-run-on-battery`, per the branch name.
2. **Trigger was not DST-safe.** `New-ScheduledTaskTrigger -At` converts to a fixed UTC instant (`...14:30:00Z`), which drifts an hour at DST. The script now sets an offset-free local `StartBoundary`.
3. **Setup script reported success after "Access is denied".** Registration now fails loudly (`-ErrorAction Stop`).
4. **Existing architectural guard test caught the first design** (market data inside the `Risk` namespace). The alert services were moved to `Services/SwingAlerts`.

## 4. Test-email delivery (scratch only)

Recipients were exactly the two authorized addresses (scratch recipient override). Tickers were `TEST.TO` / `TEST2.TO`, scratch database only, fake quotes and fake clock. Gmail SMTP **accepted** every message.

| Path | Emails | What it proved |
|---|---|---|
| Admin endpoint `POST /api/notification/swing-alert-test` (JWT) via the API | 3: `STOP ALERT! TEST.TO`, `TARGET ALERT! TEST.TO`, `EOD REMINDER — STOP ALERT! TEST.TO` | The UI path, the real formatter and the real mailer |
| Real alert pipeline vs SQL Server scratch DB | 2 immediate (STOP, TARGET) + 2 EOD reminders | Detection → persisted rows → delivery |

Pipeline results:
- Check #1 raised 2 alerts (`ages=[TEST.TO=60s,TEST2.TO=60s]`).
- Check #2, 5 minutes later with the same breach, raised **0**.
- EOD sent **2** reminders. A second EOD run sent **0** (once per session).
- Rows: `delivery=Sent attempts=1 eod=Sent/2026-12-14`.

SMTP acceptance is confirmed by the mailer. **Please confirm the inbox contents** (about 7 messages from sender name "PM Swing Alert VERIFY" / the alert subjects) and check formatting and CAD `C$` rendering visually.

## 5. How to test from the UI

**Configuration → Automation → "Test Swing Alerts"** (Admin only). It sends the three sample emails (STOP, TARGET, EOD reminder for `TEST.TO`) to the registered recipients. It touches no positions, quotes, alert rows or monitoring state, and works while monitoring is disabled. It is a one-click email-format and SMTP check. It is implemented in `automation-tab` and `NotificationApiService.sendSwingAlertTest()`, with endpoint `POST /api/notification/swing-alert-test`.

## 6. Three manual UAT scenarios

1. **Format and delivery (any time):** click **Test Swing Alerts**. Expect 3 emails per recipient with subjects `STOP ALERT! TEST.TO`, `TARGET ALERT! TEST.TO`, `EOD REMINDER — STOP ALERT! TEST.TO`. Bodies are four short lines with a signed `%`. Currency is `C$`.
2. **Live breach (first trading session, after activation):** put a stop slightly above the live price of a real Swing position. Within about 5 minutes (plus quote age) expect exactly one `STOP ALERT!` email, and no repeat on later checks. At EOD expect one `EOD REMINDER`, and none if you record a SELL/trim on that trade first.
3. **Monitoring health:** briefly stop the backend during market hours. Expect (a) the task log showing "backend not reachable", and (b) after 3 degraded checks, or at EOD with no healthy check today, one operational warning email.

## 7. Remaining limitations / pending live-market tests

- **PENDING: real quote age and delay per feed (TSX, US, CDR).** The market is closed, so no live quote could be measured. The 15-minute Yahoo TSX delay is **not assumed**.
  - First session after activation: let monitoring run read-only and read `SwingQuoteObservations` (average and max age per listing).
  - Set `SwingAlerts:FeedDelayAllowanceMinutes:Tsx|Us|Cdr` only from those measured numbers. Config change only, no code.
- **Expected alert latency** = poll interval (up to 5 min) + measured quote age + SMTP. Until measured, treat the figure as "5 min + provider delay". With defaults, a quote older than 10 minutes is rejected as degraded monitoring, not alerted on. If TSX turns out to lag more than 10 minutes, monitoring will report "degraded", never a false alert.
- A quiet, thinly traded stock whose timestamp does not advance is indistinguishable from a frozen quote and fails safe (degraded) once it relies on the delay allowance.
- Not run: the real Yahoo feed, the production task registration (the S4U task needs an elevated shell, so the verification copy differed only in logon type), and a non-loopback caller (covered by the unit test).
- Unchanged from the earlier report: action matching needs a persisted trade episode; only the latest reminder session is stored per alert; a crash between SMTP acceptance and saving "Sent" can cause one duplicate; the PC must be on, awake and the backend running.
- The EOD-only close-price exception (previously approved) is unchanged and accepts only the correct completed session's valid close.
- **Security note:** `appsettings.Development.json` holds the Gmail app password in plaintext. It is git-ignored and not tracked, but it is readable in the working folder. Consider moving it to user-secrets and rotating it.

## 8. Files changed

**Backend:** `Models/SwingPriceAlertModels.cs`, `Services/SwingAlerts/*` (service, runner, formatter, mailer), `AppDbContext`, migration `AddSwingPriceAlerts`, `AutomationController` (`/swing-alert-check`), `NotificationController` (`/swing-alert-test`), `EodAutomationOrchestratorService`, `EmailNotificationService`, `SignalNotificationTracker`, `NotificationRecipientsService` (virtual `GetAll`), `Program.cs`.
**Frontend:** `notification-api.service.ts` (+ spec), `automation-tab` ts/html (one button).
**Scripts:** `scripts/run-swing-alert-check.ps1`, `scripts/setup-swing-alert-task.ps1`.
**Tests:** `SwingPriceAlertTests.cs` (77).

## 9. Activation checklist (separate, explicitly authorized step)

1. `dotnet ef database update` on `PortfolioManagerLocal`.
2. Enable Automation (Configuration → Automation).
3. Set `SwingAlerts:Enabled = true`.
4. Run `scripts\setup-swing-alert-task.ps1` from an elevated shell (registers the S4U task).
5. During the first session, measure quote ages and set the feed-delay allowances.
6. Remove with `Unregister-ScheduledTask -TaskName PortfolioManagerSwingAlerts`.

## 10. Approval

- [ ] Development closure of #12
- [ ] Apply migration to production DB
- [ ] Enable live monitoring and register the scheduled task
