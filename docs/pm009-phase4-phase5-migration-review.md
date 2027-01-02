# PM-009 Phases 4 + 5 — Migration and Post-Application Review

## Applied approval gate

The approved local migration gate completed successfully.

**Migration:** `20261227172922_AddTradingDecisionMonitoring`

- The migration is generated and included in the source tree.
- The migration was applied only to local `PortfolioManagerLocal`.
- The live database has `1` history row for this migration.
- The live database has all four new tables.
- PM-009 monitoring is disabled.
- Live email delivery is disabled.
- No real email was sent.
- No production/live event rows were created.

The requested next stop is complete. A separate approval is still required before enabling Shadow Mode monitoring.

## Safety baseline and backup

Branch verified: `feature/pm-009-trading-decisions`

Fresh full backup:

- Folder: `D:\PORTFOLIO-MANAGER-SQL-BACKUP-ALL\pre-pm009-phase45-20261227-114751`
- File: `PortfolioManagerLocal_20261227-114812_CHECKSUM.bak`
- SHA-256: `04B9A2BA55F190FE33BA169FA1C2BF044947B3A90CBAC347EE192957288498C3`
- `BACKUP DATABASE ... WITH CHECKSUM`: passed.
- `RESTORE VERIFYONLY ... WITH CHECKSUM`: passed.

The existing `backup-local-db.ps1` also produced a full `.bak` and SQL export in the same folder, but that script does not add SQL backup checksums. The dedicated checksum-enabled backup above is the authoritative restore-verifiable artifact for this gate.

## Post-application database audit

Schema verification:

- migration history rows: **1**;
- new tables: **4**;
- generated non-primary indexes: **11**;
- primary-key indexes for the four tables: **4**;
- foreign keys: **1**;
- rowversion columns: **2**;
- existing table alterations: **0**;
- seed/insert migrations: **0**.

New-table row counts after API startup:

| Table | Rows |
| --- | ---: |
| `TradingDecisionMonitorStates` | 0 |
| `TradingDecisionMonitorEvents` | 0 |
| `TradingDecisionMonitorRuns` | 0 |
| `TradingDecisionNotificationDeliveries` | 0 |

Business-data comparison against an isolated restore of the pre-migration checksum backup:

| Domain | Live | Backup | Result |
| --- | ---: | ---: | --- |
| `TradingDecisionPlans` | 5 | 5 | fingerprint match |
| `PortfolioItems` | 167 | 167 | fingerprint match |
| `OptionItems` | 30 | 30 | fingerprint match |
| `WatchlistItems` | 177 | 177 | fingerprint match |
| `CashItems` | 117 | 117 | fingerprint match |
| `TradeEpisodes` | 115 | 115 | fingerprint match |
| `SignalAuditEvents` | 272 | 272 | fingerprint match |
| `DailySignals` | 188 | 188 | fingerprint match |
| `StagedSignals` | 177 | 177 | count match; only 11 normal `UpdatedAt` values advanced |
| `BrokerStopRecords` | 21 | 21 | fingerprint match |
| `TransactionContextSnapshots` | 74 | 74 | fingerprint match |
| `TransactionFinalActionSnapshots` | 7 | 7 | fingerprint match |
| `AutomationRunLogs` | 31 | 31 | fingerprint match |
| `AutomationNotificationRecords` | 222 | 222 | fingerprint match |
| `SwingPriceAlerts` | 1 | 1 | fingerprint match |
| `SwingAlertCheckRuns` | 704 | 704 | fingerprint match |
| `SwingQuoteObservations` | 6 | 6 | fingerprint match |

No business value in `StagedSignals` changed; the 11 differing rows only had later `UpdatedAt` values from normal scanner activity after the backup.

## API startup verification

- API started from the freshly built source using the `http` profile.
- EF reported no additional migration to apply.
- `/api/health` returned `{"status":"ok"}`.
- Background startup completed without a migration/schema error.
- PM-009 monitor state/event/run/delivery tables remained at zero rows.
- The API process was stopped again after verification.

## Phase 4 implementation

### Existing infrastructure reused

- Windows Task Scheduler remains the only intraday scheduler.
- The existing `/api/automation/swing-alert-check` endpoint and five-minute Swing task remain authoritative.
- Swing STOP/TARGET symbols and PM-009 symbols are unioned into one Yahoo batch quote call.
- There is no new hosted polling timer, frontend poller or scheduled task.

### Exchange and quote safety

- `.NE` is now classified as a Canadian/TSX listing.
- Regular sessions use 09:30 ET through the exchange-specific close/early close.
- Dec. 28, 2026 is TSX closed / US open.
- Dec. 29, 2026 is TSX and US open.
- A CDR cannot be triggered from a US-underlying quote while TSX is closed.
- Regular market state, listing identity, listing currency, provider timestamp, stale/frozen/backward progression and exchange session are validated.

### Monitoring sources

Two distinct level classes are monitored:

1. Phase 3 `VerifiedStructural` technical levels on a comparable listing basis.
2. Active owner manual-plan `Entry`, `Target` and `Stop` values.

Manual triggers are always `MANUAL PLAN REVIEW`, never an authoritative BUY or SELL. Exact user wording and `IsIllustrative` are preserved. BCE-style illustrative targets remain visibly unvalidated.

### Manual crossing direction

Only this allowlist is used:

| Plan intent | Level | Direction |
| --- | --- | --- |
| BUY / ADD | Entry | Down |
| BUY / ADD | Target | Up |
| TRIM / SELL | Entry / Target | Up |
| Any supported intent | Stop | Down |
| WATCH | Any level | Suppressed |
| PROTECT | Entry / Target | Suppressed |

Unsupported combinations persist the run reason `ManualTriggerDirectionUnresolved`. Notes and prose are never parsed for direction.

### Deterministic state behavior

States:

- `WAIT`
- `APPROACHING`
- `ZONE_TOUCHED`
- `SUPPORT_TEST`
- `BREAKOUT_TEST`
- `CONFIRMATION_PENDING`
- `SETUP_FAILED`
- `INVALIDATED`

Initial policy parameters are configuration values, not validated constants:

- approach window: `0.50 ATR`;
- confirmation buffer: `0.10 ATR`;
- re-arm clearance: `0.25 ATR`.

Tests cover low/high ATR, approach, repeated touch, gap-through without an intermediate quote, missing samples, stale quotes and re-arm. Product/email copy states that five-minute snapshots may miss brief intraday touches and are not tick-level monitoring.

### EOD confirmation

The existing authoritative EOD orchestrator calls the PM-009 confirmation step directly after successful FINAL ACTION publication/evaluation. It does not depend on a later intraday five-minute cycle, does not call FINAL ACTION itself, and cannot convert WATCH, score, divergence or an intraday touch into a confirmed BUY.

## Phase 5 implementation

### Durable outbox and Shadow Mode

- Every qualifying event has a stable event key and idempotency key.
- Shadow delivery renders and stores the complete preview, then stops before SMTP.
- Live mode remains disabled by configuration.
- Pending live messages use a persisted claim/lease, retry schedule and attempt count.
- SMTP acceptance is `Sent`.
- A known rejection is `Failed` and retryable within the bounded limit.
- A failure after SMTP submission is `Uncertain` and is not blindly retried.
- Restarts resume eligible pending/expired-lease rows, not accepted or uncertain rows.

### Swing / PM-009 notification precedence

Equivalent events are compared by:

- owner and listed symbol;
- currency;
- normalized level;
- direction;
- exchange session / quote window;
- economically equivalent purpose.

Both domain records may persist, but the lower-precedence PM-009 delivery is marked `Suppressed` with `CoveredBySwingAlert:<id>` when an active Swing alert already covers the event. Distinct levels, directions, evidence and episodes are not suppressed.

Observation state and event persistence are committed independently of SMTP or precedence failures. A failed Swing/PM-009 email cannot roll back monitoring state.

### Email content

The renderer includes:

- symbol/company/role/exchange/currency;
- event and severity;
- observed price and Eastern timestamp;
- technical/personal source, level, basis and evidence session;
- illustrative flag and exact manual wording;
- authoritative FINAL ACTION separately;
- next condition;
- five-minute snapshot limitation;
- `MANUAL PLAN REVIEW` disclaimer;
- direct symbol deep link: `/trading-decisions?symbol=<SYMBOL>`.

The Trading Decisions page now accepts that symbol link, switches to `All`, searches for the symbol and expands its exact inline detail row.

## Generated migration

Migration file:

- `backend/PortfolioManager.Api/Data/Migrations/20261227172922_AddTradingDecisionMonitoring.cs`
- designer and `AppDbContextModelSnapshot` updated.

The idempotent SQL script was generated successfully.

### New tables

#### `TradingDecisionMonitorStates`

One row per current owner/listing/source-level/price episode. Includes:

- source technical/manual identity;
- verified level/range, currency, basis and ATR;
- deterministic direction and versioned policy;
- episode/sequence, prior/current state;
- first touch/cross, last quote and provider timestamp;
- authoritative app action and manual-plan wording;
- illustrative flag;
- rowversion.

Unique key: `MonitorKey`. Additional owner/episode and owner/symbol/state indexes.

#### `TradingDecisionMonitorEvents`

Immutable transition history. Includes quote provenance, episode, state transition, severity, exact technical/manual source, app action, manual wording and reasons.

Unique keys: event key and idempotency key. History indexes by owner/symbol/time and owner/episode.

#### `TradingDecisionMonitorRuns`

One health row per 5-minute invocation with requested/usable quote counts, evaluated states, transitions, events, deliveries and suppressed ambiguous directions.

Index: owner/trading date/started time descending.

#### `TradingDecisionNotificationDeliveries`

Durable Shadow/Live outbox linked to an event. Includes unique delivery key, claim/retry/lease fields, status, preview, body hash, provider state and Swing-coverage reason.

Unique key: delivery key. Indexes for event and open/retry status.

### Schema effects

- 4 new tables.
- 11 new indexes.
- 1 foreign key from delivery to immutable event.
- 2 rowversion concurrency columns.
- No existing table columns changed.
- No existing constraints changed.
- No seed or production event insertion.
- Idempotent Up script and generated Down script.

## Verification at migration gate

### Baseline before implementation

- Backend: **1,839 passed, 8 skipped, 0 failed**
- Angular: **857 passed**
- PM-009 Playwright: **52 passed**

### Focused new behavior

- Phase 4/5 focused monitor/outbox/calendar tests: **32 passed**
- Broader consolidated Phase 4/5 + Swing/calendar tests: **136 passed**
- Calendar proves Dec. 28 US open / TSX-CDR closed and Dec. 29 TSX/CDR open.
- Manual trigger tests prove:
  - exact allowlist direction;
  - ambiguous WATCH/PROTECT suppression;
  - illustrative manual target wording;
  - gap-through and missed intermediate observation;
  - repeated-touch dedupe and re-arm;
  - same-day level change creates a new identity.
- Delivery tests prove:
  - Shadow preview with no SMTP;
  - equivalent Swing suppression;
  - distinct event delivery;
  - restart/dedupe key reuse;
  - uncertain provider outcome is preserved;
  - failed provider schedules bounded retry;
  - Swing SMTP/precedence failure does not roll back monitor state/events.
- Shared-cycle test proves Swing and PM-009 consume one unioned quote request.
- EOD tests prove confirmation runs from the completed authoritative workflow with no later intraday cycle.

### Final regression

- Backend: **1,873 passed, 8 skipped, 0 failed**
- Angular: **855 passed**
- Angular production build: passed.
- PM-009 Playwright: **56 passed** across desktop, Pixel Tablet, S21 384 px and S23 360 px.
- PM-009 Configuration Playwright: **8 passed** across the same four viewports.
- `dotnet ef migrations has-pending-model-changes`: **No changes** after generation/rebuild.
- `git diff --check` and cached diff check: passed.

Pre-existing NuGet vulnerability and SCSS budget warnings remain.

## Activation state

Runtime controls are not configured in `appsettings.json`. They use the existing Configuration-page pattern:

- Configuration → Trading Decisions;
- persisted to `trading-decision-monitor-config.json` through `RuntimeStatePaths`;
- `Enabled = false`;
- `DeliveryMode = Shadow` and `LiveDeliveryEnabled = false` are backend-locked read-only values;
- a clearly marked Admin test button sends three synthetic technical/manual/EOD examples to all registered recipients without creating production monitor rows.
- no real email authorization path is active.

The dedicated Configuration → Trading Decisions page now exposes:

- enable/disable Shadow monitoring;
- the provisional 0.50 / 0.10 / 0.25 ATR parameters;
- maximum quote age;
- retry count and retry delay;
- a read-only `Shadow only / Live delivery off` safety banner;
- **Test Trading Decisions Alerts**, which sends three `[TEST]` emails (technical review, illustrative manual-plan review and EOD confirmation sample) to every currently registered recipient.

The test endpoint does not create `TradingDecisionMonitorState`, `TradingDecisionMonitorEvent`, `TradingDecisionMonitorRun` or `TradingDecisionNotificationDelivery` rows. Recipient management remains on Configuration → Alerts.

The schema is now current. Monitoring and delivery remain disabled, so the new tables remain empty and the scheduled task/SMTP behavior is unchanged.

## Live-session readiness

After migration approval and implementation verification:

- Monday, Dec. 28: US-listed Shadow monitoring only; TSX/CDRs must be blocked by listing calendar.
- Tuesday, Dec. 29: TSX/CDR and US Shadow monitoring.
- A valid WAIT/no-event result is acceptable if no real level is reached.
- No synthetic production observation will be inserted to manufacture a trigger.

## Approval checkpoint after migration

No further code should be treated as activation authority.

Completed under the prior approval:

1. Applied `20261227172922_AddTradingDecisionMonitoring` to `PortfolioManagerLocal`.
2. Kept `TradingDecisionMonitoring.Enabled = false`.
3. Verified schema, data, health and zero PM-009 runtime rows.

Next explicit approval required:

1. Authorize Shadow Mode monitoring for Dec. 28 US equities.
2. Authorize Shadow Mode monitoring for Dec. 29 TSX/CDRs and US equities.

No live monitoring activation, real email, staging, commit, push, merge or deployment has occurred.
