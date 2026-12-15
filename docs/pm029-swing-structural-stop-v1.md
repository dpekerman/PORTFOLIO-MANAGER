# PM-029 Swing structural stop - policy `pm029-swing-structural-stop-v1`

**Status: implemented, INACTIVE (default off). Production activation is not approved.** It is an early prerequisite of PM-024.

## What it does
The Swing market setup (`TradeSetupResolver.Resolve`) takes its stop only from the scanner `DynamicStopLoss`, which exists only for RSI-staged oversold/overbought signals. A Neutral-RSI candidate (for example AVGO, WDC, ROL) therefore had `NoValidStop; DynamicStopMissing` even with valid confirmed support.

With the policy on, a **missing** staged stop may be replaced by the nearest confirmed, unbroken swing low below entry (`SetupQualityCalculator.ConfirmStructure` -> `ChannelAnalysisService.ConfirmedSwingLevels`, computed once per evaluation and shared by Swing, Strategic and the explanation).

## Precedence
1. Valid staged RSI `DynamicStopLoss` - unchanged; source `Staged RSI`.
2. No staged stop -> confirmed swing low as the proposed evaluation stop; source `Structural Swing Low`.
3. A staged stop that exists but is rejected (at/above entry, outside the volatility band, excessive risk) is **never** replaced; its original reason is kept.
4. No defensible level -> `Unavailable` with `NoValidStop; DynamicStopMissing; StructuralStopUnavailable`.

No percentage stop, ATR multiplier, buffer below support, Fibonacci stop or new pivot engine is used. A valid structural stop does not make a candidate an Entry recommendation.

## Existing controls (unchanged)
Stop > 0 and below entry; 0.5-4.0 ATR; entry-to-stop risk <= 15 %; verified, session-aligned, same-currency structural history; fresh scan; valid structural target; existing Market R / Conservative R and Setup Quality thresholds. Insufficient reward/risk keeps its `NotActionable` / `Poor` classification; an out-of-band stop is graded `Poor` exactly as an out-of-band RSI stop already was. Entry-to-stop % is not position-sizing risk.

## Limitations of a stop at confirmed support
The level is an invalidation level for evaluating a new setup, not a broker order. A stop exactly at support can be hit by ordinary fluctuation and can fill below the level on a gap (slippage). The 15 % / 0.5-4 ATR limits bound the distance but do not remove either effect. Shadow results show a large share of confirmed lows are closer than 0.5 ATR.

## Contracts
`TradeSetupResult`, `OpportunitySetupDto` and `SetupQualityResult` gain trailing optional `StopSource`, `StructuralLevel` (and `PolicyVersion` on the setup). Snapshots stored before this change deserialize with these null (tested). No database migration. `row.Risk` and scoring keep using the original setup.

## Activation and rollback
- Activate: `Opportunities:SwingStructuralStop:Enabled = true` (configuration), then refresh Opportunities. Default is off.
- Rollback: set it to `false` (or remove it) and refresh; the next snapshot is identical to the pre-change output. Stored snapshots made while on keep their extra fields; they are display-only.
- Code rollback: revert the commit; no schema change to undo.

## Shadow validation
`SwingStructuralStopShadowTests` (opt-in via `PM029_SHADOW_SNAPSHOTS` / `PM029_SHADOW_OUT`) replays stored `OpportunitySnapshots` through both policies. See the generated report next to this file.

## Input to PM-024 (not fixed here)
- With the policy on, the setup card can show a structural stop while `row.Risk` (`TradeSetupResolver.AssessRisk`) still reports `Unavailable` / ATR-only basis, because Risk and scoring deliberately keep the original setup. This inconsistency is documented for PM-024; it is intentionally out of Phase B scope.
- Structural stops are never read by Risk, Candidate Action, FINAL ACTION or RiskPlans. A valid setup is labelled 'Valid candidate' (analysis only), never a BUY; Candidate Action and Intraday Status ('Not an entry' for non-entry actions) are unaffected.
- Upper channel rail / open-gap evidence is not stored per session (TechnicalChannels is a latest-value upsert: 5 rails, 0 gaps on 2026-12-15), so a fuller target comparison needs a live recomputation from daily bars, which requires approval for market-data access.

