# PM-009 Live Double Validation

**Date:** 2026-12-28  
**Decision:** **GO for backend Shadow UAT at 13:00; CONDITIONAL for frontend auto-refresh UAT.**

## Runtime state

- API healthy: `{"status":"ok"}`.
- HTTPS frontend served successfully at `https://192.168.2.31:4200/`.
- Shadow monitoring remains enabled.
- Live delivery rows: 0.
- Delivery attempts: 0.

## Monitoring / Trading Opportunities eligibility

### PASS

Post-remediation cycles at 11:10, 11:15, 11:20, 11:25, 11:30 and 11:35 completed `Healthy`.

Each cycle:

- requested 24 symbols;
- obtained 9 usable US quotes;
- evaluated 59 levels;
- retained 15 TSX `ClosedSession` exclusions as diagnostic evidence without degrading the run.

Observed US symbols with active states:

- CABA
- KKR
- KO
- KR
- MCD
- MSFT
- PG
- ROL
- WMT

PG and WMT are included with fresh USD quotes and valid persisted levels. CABA is included because it has valid existing Setup Quality support/resistance levels; the remediation did not relax technical-level eligibility.

No FINAL ACTION, RiskPlan, broker-stop or RiskAudit mutations were introduced by monitoring.

## Automatic frontend refresh

### Backend global refresh evidence

The configured interval is 600 seconds for the current user.

The 11:15 global refresh updated both:

- Portfolio snapshot: `2026-12-28 16:15:26.9557665 UTC`;
- Watchlist snapshot: `2026-12-28 16:15:27.3573868 UTC`.

No later portfolio/watchlist snapshot timestamp appeared through 11:35:

- this is not compatible with a continuously visible active page;
- the shared auto-refresh implementation intentionally skips its timer while `document.visibilityState !== 'visible'`.

### Conclusion

- **Trading Decisions subscription fix:** implemented and covered by focused tests.
- **Live backend monitoring:** confirmed and unaffected.
- **Live automatic frontend refresh:** **FAIL** in the observed 11-minute runtime window.

Evidence:

- Baseline at 11:39:32 ET:
  - Portfolio snapshot: 2026-12-28 16:15:26.9557665 UTC;
  - Watchlist snapshot: 2026-12-28 16:15:27.3573868 UTC.
- Check at 11:50:32 ET:
  - both snapshot timestamps were unchanged;
  - no new global refresh had completed during the 600-second window.
- During the same interval, PM-009 backend cycles completed successfully at 11:40, 11:45 and 11:50, each Healthy with 24 requested / 9 usable.

This is a distinct frontend/global-refresh defect. The existing timer is configured for 600 seconds and is connected to `AppRefreshStore`, but the expected `/refresh-all` snapshot side effect did not occur in this runtime session. “Hidden tab” is possible in general because the implementation intentionally filters hidden documents, but it is not sufficient evidence here to claim the test passed or to assume the defect is explained.

The Trading Decisions-specific reload subscription remains implemented, but it depends on the global `lastRefreshedAt` transition. If the global timer/request does not complete, Trading Decisions cannot reload from it.

## 13:00 procedure

1. Keep Trading Decisions as the active visible tab from before 13:00.
2. Do not minimize or switch away from the tab for 10 minutes.
3. Optionally keep a manual-plan dialog open with unsaved text for interaction-state checking.
4. Do not click Refresh Quotes during the interval.
5. Record the provider timestamp before and after the 600-second interval.
6. Verify price/distances/status update and filter/sort/expanded-row/dialog text remain.

## Readiness

**GO** for continuing five-minute backend Shadow monitoring and the 13:00 UAT.

**NO-GO for frontend automatic-refresh acceptance.** Backend Shadow UAT may continue. No code, schema, config, scheduler, email, broker, or FINAL ACTION changes were made during this verification.
