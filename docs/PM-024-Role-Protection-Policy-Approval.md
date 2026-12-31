# PM-024 — Role Protection Policy Approval

**Branch:** `audit/pm-024-profit-protection-role-policy`  
**Baseline:** `0d208f59a772e0ccccd2a26a4ad9a000ef71d69a`  
**Policy status:** Implemented in the consolidated PM-024 task per explicit request for one full delivery  
**Scope:** Advisory protection-review behavior only; no new automatic sell rule

## Decision principles

1. Existing authoritative FINAL ACTION remains the only recommendation source.
2. Profit, overbought RSI, 52-week-high proximity and provider-history-high proximity never independently create a trim or exit.
3. Protection review is advisory and never places or changes an order.
4. Existing Swing, Speculative and Options short-horizon behavior is preserved.
5. Saved Risk Plans and personal plans remain separate.
6. Missing non-Swing stop evidence is not interpreted as proof that broker protection is absent.

## Reused evidence and thresholds

No new numeric trim or exit threshold was introduced.

The implementation reuses:

- Existing tactical minimum unrealized gain: **10%**.
- Existing near-high comparison: **within 2%**.
- Existing post-entry evidence requirement.
- Existing FINAL ACTION overextension classifier.
- Existing confirmed sell, structural invalidation, allocation and stop gates.
- Existing `Profit Protection Watch` advisory label.

Historical-high evidence is accepted by the policy only when:

- `Coverage = FullProviderListingHistory`.
- `Basis = SplitDividendAdjustedDailyClose`.
- The evidence currency equals the listing currency.
- The distance from historical high is within the existing 2% proximity band.

## Proposed and implemented matrix

| Role | Healthy / constructive | Extended / profitable | Early deterioration or confirmed warning | Confirmed sell trigger | Trim/exit behavior |
|---|---|---|---|---|---|
| Core | Existing Hold / Add-if-underweight behavior | `Profit Protection Watch` when gain and post-entry overextension/proximity qualify | `Profit Protection Watch` | Existing `Hold / Review`; protection review remains advisory | No automatic trim or exit |
| Strategic | Existing Hold / no-chase behavior | `Profit Protection Watch` when gain and post-entry overextension/proximity qualify | `Profit Protection Watch` | Existing `Consider Partial Trim` only after the existing independent sell evidence and gate | Existing confirmed paths preserved |
| Strategic-Income | Explicit conservative HOLD/NO-CHASE mapping | `Profit Protection Watch` | `Profit Protection Watch` | `Hold / Review` | No automatic trim or exit; no Swing fallback |
| Swing | Existing | Existing `Hold / Trail Stop — No Add` | Existing deterioration path | Existing `Exit / Take Profit` | Unchanged |
| Speculative | Existing | Existing `Hold Spec / Trail Stop — No Add` | Existing deterioration path | Existing `Take Profit / Exit` | Unchanged |
| Options | Existing | Existing trail/protect wording | Existing protection/close path | Existing close/take-profit path | Unchanged |

## FFH.TO — Core

Audited evidence:

- Gain was approximately 24.3%.
- RSI was 78.75.
- Price was approximately 0.15% below the 52-week high.
- Position weight was below the Core limit.
- No confirmed structural breakdown or sell trigger.

Approved outcome:

```text
Profit Protection Watch
```

This is advisory and does not change the underlying HOLD state into a sell, trim, or exit.

## RCI-B.TO — Strategic

Audited evidence:

- Gain was approximately 13.6%.
- RSI was 78.32.
- Price was near the 52-week high.
- No confirmed deterioration or sell trigger.

Approved outcome:

```text
Profit Protection Watch
```

This does not manufacture a sale. A confirmed independent sell trigger would still be required for the existing Strategic partial-trim path.

## Strategic-Income

The role now has an explicit portfolio mapping:

- Constructive trend: HOLD / NO CHASE.
- Active buy trigger: ADD / STAGED ENTRY, subject to existing allocation gates.
- Active sell trigger: HOLD / REVIEW.
- Overextension: HOLD / OVERBOUGHT CAUTION or PROFIT PROTECTION WATCH.
- No automatic trim or exit behavior is introduced.

## Actionable recommendation impact

The policy change:

- May add advisory `Profit Protection Watch`.
- Does not alter Action Center eligibility.
- Does not alter BUY, TRIM/EXIT or Risk Review counts.
- Does not create PM-009 monitoring events or notifications.
- Does not create or change stops or broker orders.

## Deferred

The following remain outside PM-024:

- Non-Swing Risk Plan persistence and integration.
- Automated trailing-stop calculation.
- Portfolio-wide risk monitoring.
- Automatic broker-order changes.
- PM-045 risk-management screens.
- Phase 5A/5B/5C notifications.

## Approval request

The matrix above is the exact implemented role behavior in the consolidated task. Any later change to thresholds, trim eligibility, or non-Swing risk integration requires a separate approval.
