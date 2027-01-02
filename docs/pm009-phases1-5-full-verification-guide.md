# PM-009 Phases 1–5 — Full Verification Guide

## Purpose

This guide verifies the complete Trading Decisions workflow from board composition through technical/manual monitoring and Shadow notifications.

Current approved state:

- Phase 3 remains unchanged and functional.
- Phases 4/5 code is present.
- `20261227172922_AddTradingDecisionMonitoring` is applied to local `PortfolioManagerLocal`.
- Trading Decisions monitoring `Enabled = false`.
- `DeliveryMode = Shadow`.
- `LiveDeliveryEnabled = false`.
- No monitoring, scheduled-task modification or email activation is included in this guide.

## 0. Safety preconditions

### 0.1 Database backup

Before any local activation/change:

```powershell
Set-Location D:\PORTFOLIO-MANAGER
.\scripts\backup-local-db.ps1
```

For a checkpointed Phase 4/5 activation, also use a checksum-enabled full backup and verify:

```powershell
sqlcmd -S localhost -E -C -Q "BACKUP DATABASE [PortfolioManagerLocal] TO DISK='D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-shadow-<timestamp>.bak' WITH FORMAT, CHECKSUM, STATS=10;"
sqlcmd -S localhost -E -C -Q "RESTORE VERIFYONLY FROM DISK='D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-shadow-<timestamp>.bak' WITH CHECKSUM"
Get-FileHash 'D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-shadow-<timestamp>.bak' -Algorithm SHA256
```

Expected: backup and verify succeed; SHA-256 is recorded.

### 0.2 Confirm activation remains safe

Open **Configuration → Trading Decisions**.

Expected:

- enable toggle is off;
- mode displays `SHADOW ONLY`;
- the page states live delivery is off;
- settings persist through the runtime-state configuration file rather than `appsettings.json`.

### 0.3 Confirm schema

```sql
SELECT MigrationId, ProductVersion
FROM __EFMigrationsHistory
WHERE MigrationId = '20261227172922_AddTradingDecisionMonitoring';

SELECT name
FROM sys.tables
WHERE name IN (
  'TradingDecisionMonitorStates',
  'TradingDecisionMonitorEvents',
  'TradingDecisionMonitorRuns',
  'TradingDecisionNotificationDeliveries'
)
ORDER BY name;
```

Expected: one migration row and four table names.

## 1. Verify Phase 1 — Trading Decisions board

Start the frontend and backend normally.

```powershell
Set-Location D:\PORTFOLIO-MANAGER\backend\PortfolioManager.Api
dotnet run --launch-profile http
```

```powershell
Set-Location D:\PORTFOLIO-MANAGER\frontend\portfolio-manager-ui
npx ng serve
```

Open **Insights → Trading Decisions**.

Verify:

1. BUYs is the fresh-navigation default.
2. Exactly three summary cards remain:
   - green BUYs;
   - red Exits;
   - blue Manual Plans.
3. `Refresh Quotes` changes quote/freshness fields without changing App FINAL ACTION categories/counts.
4. System `Remove for today` hides only for the Toronto trading date.
5. The compact grid filters, sorts and column selector still work.
6. Expanded details appear immediately below the selected row.
7. No broker order, Portfolio transaction or Watchlist item is created.

Database safety check:

```sql
SELECT COUNT(*) FROM PortfolioItems;
SELECT COUNT(*) FROM WatchlistItems;
SELECT COUNT(*) FROM TradingDecisionPlans;
SELECT COUNT(*) FROM BrokerStopRecords;
```

Compare with the pre-check baseline; opening or refreshing the board must not create rows in these tables.

## 2. Verify Phase 2 — Persistent manual plans

### 2.1 Approved records

Use the Manual Plans card and confirm the expected active plans:

| Symbol | Expected wording | Expected level |
| --- | --- | --- |
| MDA.TO | TRIM 25% | C$48.00 target |
| BCE.TO | TRIM ON STRENGTH | C$34.00 illustrative target |
| CP.TO | REDUCE / ROTATE | no invented level |
| CNR.TO | BUY REPLACEMENT | no invented level |
| AVGO.TO | WATCH for Confirmation | pre-existing ad-hoc plan, if still active |

The four approved CP/CNR rotation plans remain persistent. BCE is visibly illustrative/unvalidated.

### 2.2 CRUD

Verify:

1. Add Ad-hoc accepts a ticker without a price.
2. Edit changes wording/level/notes and preserves rowversion.
3. Archive removes the active plan and does not affect a system row.
4. Restore returns the archived plan.
5. Reload and restart preserve active plans.
6. A manual BUY does not increment confirmed App BUY count.
7. CP and CNR remain related as one rotation idea.
8. Another user cannot see or edit the verified owner's plans.

Do not use C or C++ broker/portfolio actions.

## 3. Verify Phase 3 — Technical watch evidence

For a row with available evidence:

1. Expand the row.
2. Confirm each technical level shows:
   - kind/classification;
   - level/range;
   - CAD/USD basis;
   - signed absolute/%/ATR distance;
   - evidence session/source/policy;
   - next condition.
3. Confirm ordinary support is displayed as `Support`, not a fabricated buy zone.
4. Confirm stale/missing/identity-mismatched evidence says `Unavailable`.
5. Confirm CDR/underlying basis mismatch produces no comparable distance.
6. Confirm `Rebuild Technical Evidence` is separate from `Refresh Quotes`.
7. Confirm a poor technical setup does not erase or downgrade authoritative FINAL ACTION.

### Real Phase 3 spot checks

Use the last completed session data, not a current weekend quote:

- AVGO.TO: Exit / Take Profit remains authoritative.
- CABA: Add / Staged Entry remains authoritative even with Poor setup.
- MDA.TO: manual trim remains separate from app evidence.
- BCE.TO: illustrative target remains unvalidated.
- CP.TO / CNR.TO: no invented target/stop.

## 4. Verify Phase 4 — Intraday monitoring (Shadow Mode)

## Approval gate

Do not perform this section until Shadow Mode monitoring is explicitly approved.

When approved:

1. Take a new checksum backup.
2. In **Configuration → Trading Decisions**, set:
   - Enable Trading Decisions Shadow monitoring = on;
   - leave delivery mode as Shadow;
   - live delivery remains locked off.
3. Keep `EmailNotification.Enabled` unchanged.
4. Restart the backend.
5. Keep the existing five-minute Swing task as the sole scheduler authority.
6. Do not create a second task.

### 4.1 Scheduler/state safety

Verify the existing task status without modifying it:

```powershell
Get-ScheduledTask -TaskName PortfolioManagerSwingAlerts -ErrorAction SilentlyContinue
Get-ScheduledTaskInfo -TaskName PortfolioManagerSwingAlerts -ErrorAction SilentlyContinue
```

Expected: if present, the task remains the existing 5-minute authority. Never register/update/unregister it for this verification unless separately instructed.

Read PM-009 monitor health:

```http
GET /api/trading-decisions/monitor-status
```

Expected:

- `Enabled = true`;
- `Mode = Shadow`;
- `LiveDeliveryEnabled = false`;
- latest run appears;
- PM-009 event/delivery counts are visible.

### 4.2 Quote-cycle checks

For one successful five-minute cycle verify:

- Swing and PM-009 symbols are observed in one shared run;
- quote provider timestamps advance;
- listing currency matches;
- TSX/CDR and US exchange sessions are evaluated separately;
- stale, delayed, future or mismatched quotes do not advance a trigger state.

SQL:

```sql
SELECT TOP (20) *
FROM TradingDecisionMonitorRuns
ORDER BY StartedAtUtc DESC;

SELECT TOP (50) Symbol, CurrentState, TriggerDirection, LastObservedPrice,
       LastQuoteTimestampUtc, SourceType, Classification, PolicyVersion,
       ManualAction, IsIllustrative
FROM TradingDecisionMonitorStates
ORDER BY UpdatedAtUtc DESC;
```

### 4.3 Monday, December 28, 2026 — US equities

Expected:

- TSX/CDRs are closed.
- US-listed equities can be monitored from 09:30–16:00 ET.
- `.NE` symbols remain ineligible even if the US underlying trades.
- US symbols can create technical/personal events only when their own valid listing quote qualifies.

If no level is reached, `WAIT` / no-event is a passing result. Do not manufacture a trigger.

### 4.4 Tuesday, December 29, 2026 — TSX/CDRs and US equities

Expected:

- TSX and US listed sessions are eligible during 09:30–close ET.
- `.NE` and `.TO` levels use CAD listing quotes.
- US-underlying prices do not create CDR events.

### 4.5 Deterministic state acceptance

The automated suite covers:

- approach/touch;
- repeated touch suppression;
- support test;
- breakout test and false breakout;
- gap-through;
- missing intermediate sample;
- low/high ATR;
- stale/future/frozen/backward quote;
- manual Entry/Target/Stop;
- ambiguous direction suppression;
- currency/identity mismatch;
- re-arm;
- restart/concurrency;
- no FINAL ACTION/Portfolio/Watchlist/transaction/broker mutation.

Review:

```sql
SELECT EventType, Severity, Symbol, PreviousState, CurrentState,
       TriggerDirection, ObservedPrice, QuoteTimestampUtc,
       Classification, ManualAction, IsIllustrative, ApplicationFinalAction
FROM TradingDecisionMonitorEvents
ORDER BY CreatedAtUtc DESC;
```

Expected:

- technical and `MANUAL PLAN REVIEW` events are distinct;
- manual events never become authoritative BUY/SELL;
- EOD authoritative entry events are separate and created from normal EOD evaluation.

## 5. Verify Phase 5 — Email previews and deduplication

Before any production/live event:

1. Confirm the two registered recipients in **Configuration → Alerts**.
2. Click **Configuration → Trading Decisions → Test Trading Decisions Alerts**.
3. Confirm three clearly marked `[TEST]` emails arrive:
   - technical review;
   - illustrative manual-plan review;
   - authoritative EOD-entry sample.
4. Confirm this test creates no PM-009 monitor state/event/delivery row.

### 5.1 Shadow preview

With Shadow Mode:

```sql
SELECT EventId, DeliveryKey, Mode, EventType, Severity, Status,
       CoveredBySwingAlert, AttemptCount, SentAtUtc
FROM TradingDecisionNotificationDeliveries
ORDER BY CreatedAtUtc DESC;
```

Expected:

- `Mode = Shadow`;
- `Status = Previewed` or `Suppressed`;
- `AttemptCount = 0`;
- `SentAtUtc IS NULL`;
- no SMTP call.

Open the stored `PreviewHtml` for the event and verify:

1. Exact symbol/company/role/exchange/currency.
2. Observed price and ET timestamp.
3. Level and evidence session.
4. Manual wording and illustrative flag.
5. Application FINAL ACTION shown separately.
6. Five-minute snapshot limitation.
7. `MANUAL PLAN REVIEW` disclaimer.
8. Direct `/trading-decisions?symbol=...` link opens and expands the row.

### 5.2 Swing precedence

For an economically equivalent Swing STOP/TARGET and PM-009 event:

- both domain event rows may exist;
- one email delivery wins;
- the PM-009 delivery is `Suppressed`;
- `CoveredBySwingAlert` points to the Swing alert.

For distinct prices/directions/episodes, no suppression is expected.

### 5.3 Failure isolation

Simulate only in automated tests or a scratch environment:

- SMTP failure;
- uncertain post-submit outcome;
- restart during delivery;
- concurrent dispatcher claim.

Expected:

- `Failed` rows schedule a bounded retry;
- `Uncertain` rows are not blindly retried;
- monitoring state/events remain committed;
- no duplicate message for the same event identity.

### 5.4 Controlled real-email gate

Do not perform until a separate approval.

When approved:

1. Enable one approved category only.
2. Set the existing authorized recipient.
3. Send one clearly marked controlled event.
4. Verify provider acceptance, body and deep link.
5. Reprocess the same event and verify no duplicate.
6. Verify `Sent` / `Uncertain` / `Failed` handling.
7. Stop after the controlled test.

## 6. Full automated verification

Backend:

```powershell
Set-Location D:\PORTFOLIO-MANAGER\backend\PortfolioManager.Tests
dotnet test "-p:OutDir=$env:TEMP\pm-out\"
```

Frontend:

```powershell
Set-Location D:\PORTFOLIO-MANAGER\frontend\portfolio-manager-ui
npm test -- --run --maxWorkers=1
npm run build
npx playwright test e2e/trading-decisions.spec.ts `
  --project=desktop-chrome --project=tablet --project=mobile-s21 --project=mobile-s23
```

Focused regressions:

- Trading Opportunities / FINAL ACTION;
- Signal Tracker;
- Swing STOP/TARGET;
- Automation;
- email/outbox;
- calendar/CDR;
- navigation/responsive.

## 7. Final acceptance checklist

- [ ] Phases 1–3 behavior unchanged.
- [ ] Migration present and applied only to local DB.
- [ ] Existing business counts/fingerprints match backup except documented normal timestamps.
- [ ] New PM-009 tables are empty before Shadow activation.
- [ ] Manual triggers preserve exact wording and illustrative flag.
- [ ] Ambiguous manual direction is suppressed with an explicit reason.
- [ ] Five-minute monitoring limitation is visible.
- [ ] EOD confirmation runs independently of intraday cycles.
- [ ] Shadow delivery makes no SMTP call.
- [ ] Swing/PM-009 duplicate precedence is correct.
- [ ] No broker/Portfolio/Watchlist/transaction mutation.
- [ ] No Git stage/commit/push/merge/deploy.

## 8. Stop points

Stop and review:

1. after any migration/business-data mismatch;
2. before enabling Trading Decisions Shadow monitoring from Configuration;
3. after Dec. 28 US Shadow observations;
4. after Dec. 29 TSX/CDR Shadow observations;
5. before any real email;
6. after any uncertain provider outcome.

Current next action: request separate approval for Shadow Mode after reviewing the post-migration results and this guide.
