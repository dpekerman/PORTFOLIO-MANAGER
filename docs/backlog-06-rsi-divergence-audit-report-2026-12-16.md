# Backlog #6 - RSI Divergence Detection & Integration: Phase 0-1 Report

Date: 2026-12-16 | Status: **OPEN - awaiting owner approval of detection policy (no production code changed)**

## 1. Backups (Phase 0) - VERIFIED
- Folder: `D:\BACKUP CODE AND DATABASE - PHASES\2026-12-16_0647_PR97_pm024-final-action_pre-backlog6-rsi-divergence\`
- Created with the existing `Backup-Phase.ps1` (same procedure as earlier backups).
- Database `PortfolioManagerLocal` (instance `localhost`): `database\PortfolioManagerLocal_FULL.bak`, 99,868,672 bytes (~95 MB). `BACKUP ... WITH CHECKSUM` ok; `RESTORE VERIFYONLY ... WITH CHECKSUM`: "The backup set on file 1 is valid."
- Source: `code\` (1,437 files, excludes node_modules/bin/obj/dist/.git/artifacts) + `code\PORTFOLIO-MANAGER.gitbundle` (all refs; `git bundle verify`: okay). Critical files present (`Program.cs`, `package.json`).
- Also captured: user secrets, LocalAppData config, env vars, scheduled tasks XML, power config (`secrets\` is clear text - keep local, never upload).
- `CHECKSUMS.sha256`: 1,539 entries. README.md, ISSUES-RESOLVED.txt, `restore\` scripts included.
- Initial state: tree clean, nothing staged/untracked, so `system\initial-staged.diff` and `initial-unstaged.diff` are empty (HEAD recorded in `system\git-commit.txt`).
- Note: wake-timer/power exports may be incomplete if the shell was not elevated (not verified).

## 2. Branch
- Baseline: `develop` @ `e233bde` (merge of PR #97, PM-024 final action audit). PM-024 is included.
- PM-029 swing-structure policy commits (`cc9aa3c`, `4759692`) are on `develop` (policy inactive); the other `feature/pm-029-*` branches remain separate.
- Branch created locally from `develop`: **`feature/pm-006-rsi-divergence`**. The prompt's `pm-032` suggestion was dropped: the item is #6, and `PM-032` already exists in the repo as a different feature (simplified risk management; `Pm032SimpleRiskTests.cs`).
- Nothing staged, committed, merged or pushed.

## 3. Baseline regression (Phase 1) - clean working tree
| Suite | Result |
|---|---|
| Backend (`dotnet test`, net10.0) | 1,729 passed, 6 skipped, 0 failed |
| Angular unit (`ng test`) | 88 files, 815 passed, 0 failed |
| Angular build (`ng build`) | succeeded |
| Playwright (all projects, port 4310) | 1,144 passed, 186 skipped, **2 failed** |

Pre-existing failures (tree unchanged, so not caused by this work), both `[tablet]` in `e2e\responsive-cards-pages.spec.ts`:
- `:139` scanner table renders as cards or table depending on viewport
- `:158` scanner cards fit the viewport / no sideways scroll

Recommend a separate item for these; they are not touched by #6. EOD scanner / FINAL ACTION tests are within the backend suite above.

## 4. Audit findings
Existing / reusable:
- RSI(14) series: `RsiScannerService.CalculateRsiSeries` (private; a duplicate exists in `OptionService`). Do not add a third engine - extract/share.
- **Existing divergence logic**: `RsiScannerService.DetectRsiDivergence` (line ~1086) returns Bullish/Bearish/None into `RsiScanResult.RsiDivergence`, surfaced in `portfolio.models.ts` (`RsiDivergence`). It is display-only, not a Technical Event, and has no provenance.
- Pivot helpers: `ChannelAnalysisService.IsPivotLow/IsPivotHigh`.
- Technical Events: `TechnicalEventProducer` (rule `TECH-STATUS-1`, `SignalTypeCatalog`, `SignalAuditEvents` with `RecordKind=TechnicalEvent`). It consumes #27 `TechnicalStatusDto`, baseline-first, no back-dating, idempotent per session, single SaveChanges.
- PM-029 stop policy: `Opportunities:SwingStructuralStop:Enabled` stays false. EOD: `RsiSnapshotService`, `RsiAlertBackgroundService`.

Gaps in the existing detector (must not be promoted to authoritative as is):
1. Fixed thresholds (RSI >=70 / <=30 extremes only, min 20 / max 60 bars apart) were never formally approved.
2. Pivot test is a 1-bar neighbour check, so confirmation lag is only 1 bar and noise-prone; occurrence and confirmation dates are not distinguished.
3. Price pivots use intraday high/low while RSI uses closes; correspondence between price and RSI pivots is not validated.
4. No listing/currency/split-adjustment handling, no calculation version, no lifecycle (Pending/Confirmed/Invalidated/Expired).

## 5. Policy decisions required (implementation BLOCKED until approved)
Proposed values (not implemented):
| Parameter | Proposal |
|---|---|
| Pivot width | 3 completed daily bars each side (confirmed 3 sessions after occurrence) |
| Price basis | Daily close for price pivots, same series as RSI(14) |
| Pairing | Two consecutive same-type pivots, 5-60 sessions apart |
| RSI correspondence | RSI pivot within +/-1 bar of the price pivot |
| Minimum magnitude | Price move >= 1% and RSI difference >= 3 points |
| RSI zone | Bullish: first RSI pivot <= 40; Bearish: >= 60 (not strict 30/70) |
| States | Pending (second pivot formed, awaiting width), Confirmed, Invalidated (price exceeds the second pivot or RSI breaks), Expired (e.g. 20 sessions after confirmation) |
| Event types | "RSI Bullish Divergence" / "RSI Bearish Divergence" as Technical Events only |
| Version | `RSI-DIV-1` stored with evidence (pivot dates, values, confirmation date) |

No-look-ahead rule: a pivot occurring on Dec 8 with width 3 is first recorded as confirmed on its confirmation session (Dec 11), never on Dec 8.

Also need approval:
- Whether to replace/retire the existing `DetectRsiDivergence` display field (recommend: keep as is, then migrate to the new engine in a follow-up).
- **Migration**: durable history probably needs one new table (or reuse `SignalAuditEvents` with evidence JSON - preferred, no migration). Decision needed; no migration applied to any database.

## 6. Changes made
- Source files changed: **none**. Added only this report. Branch rename is local.
- No git staging/commit/push/merge, no deployment, no live DB change, no migration, no notifications. PM-029 flag remains OFF; FINAL ACTION untouched.

## 7. Planned implementation after approval
1. Extract a shared RSI series and pivot utility (single engine, reused by scanner, options and the new detector).
2. `RsiDivergenceDetector` (pure, deterministic, versioned) plus unit tests for all Phase 6 cases.
3. Hook into `TechnicalEventProducer` / EOD pass (no new scheduler or Yahoo calls), idempotent per session.
4. Angular: optional column and details in Trading Opportunities, Technical Events in Signal Tracker, evidence in Watchlist/Portfolio. No score, stop or FINAL ACTION changes.
5. Re-run the same suites and report before/after, EOD runtime and extra DB writes.

## 8. Git status
Branch `feature/pm-006-rsi-divergence`; one untracked file (this report); nothing staged.
