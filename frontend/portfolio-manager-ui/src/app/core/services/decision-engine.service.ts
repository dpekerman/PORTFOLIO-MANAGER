/**
 * Shared Decision Engine — v2
 * ───────────────────────────
 * Implements the full rule specification:
 *  - BottomHalfClose / TopHalfClose gating on Active Buy/Sell Trigger
 *  - Direction-aware volume (high vol alone cannot force buy or sell)
 *  - Waterfall safety: blocks ABT when RSI still below RSI9EMA and vol < 1.3x
 *  - RSI overbought (> 65) → "Warning — Overbought Run" unless bearish candle confirms
 *  - Role-specific final actions per Watchlist / Portfolio
 *  - Debug output per ticker via console.debug
 */

import { Injectable } from '@angular/core';
import { PriceStructureResult, RsiScanResult } from '../models/portfolio.models';

export type WatchlistEntryStatus =
  | 'ENTRY CANDIDATE'
  | 'STARTER ENTRY'
  | 'BUY WATCH'
  | 'REVERSAL WATCH'
  | 'WATCH / NO CHASE'
  | 'WAIT FOR PULLBACK'
  | 'WAIT FOR REVERSAL'
  | 'WAIT FOR RECLAIM'
  | 'AVOID'
  | 'WATCH';

export interface WatchlistEntryContext {
  role: string | null;
  rsi: number | null;
  buyScore: number | null;
  trendSetup: string | null;
  momentumShift: string | null;
  momentumState: string | null;
  maStructure: string | null;
  priceStructure: PriceStructureResult | null;
  chaseRisk?: boolean;
  /** A gap-up that is holding (Strong or Weak): chasing it is the risk. A Failed gap is not a chase risk. */
  gapChase?: boolean;
  /** The gap-up faded (Gap Up - Failed): no entry is confirmed while it stands, but it does not mean the price is extended. */
  gapFailed?: boolean;
  trendDamage?: boolean;
  valueTrap?: boolean;
}

export interface WatchlistEntryDecision {
  finalAction: WatchlistEntryStatus;
  finalActionReason: string;
  hasHardStructuralNegative: boolean;
  hardNegativeReason: string | null;
  priceStructureState: string;
  momentumState: string;
  maStructure: string;
  buyScore: number | null;
  role: string;
  entryBlockedByResistance: boolean;
  entryBlockedByHardNegative: boolean;
  entryBlockedByMomentum: boolean;
  entryBlockedByRoleConfirmation: boolean;
}

export function evaluateWatchlistEntry(context: WatchlistEntryContext): WatchlistEntryDecision {
  const structure = context.priceStructure;
  const levelState = structure?.keyLevelState ?? 'NONE';
  const patternState = structure?.primaryPatternState ?? 'NONE';
  const patternType = structure?.primaryPatternType ?? 'NONE';
  const role = context.role ?? 'Strategic';
  const momentum = context.momentumState ?? context.momentumShift ?? 'Neutral';
  const buyScore = context.buyScore;
  const hardLevelStates = [
    'FAILED_BREAKOUT',
    'BREAKOUT_FAILED',
    'SUPPORT_BROKEN',
    'BREAKDOWN_CONFIRMED',
    'CHANNEL_BROKEN',
    'CHANNEL_SUPPORT_BROKEN',
    'WEDGE_BREAKDOWN',
    'TIGHT_WEDGE_BREAKDOWN',
    'RISING_WEDGE_BREAKDOWN',
    'TIGHT_RISING_WEDGE_BREAKDOWN',
  ];
  const hardNegative =
    structure?.hasHardStructuralNegative === true ||
    hardLevelStates.includes(levelState) ||
    patternState === 'CHANNEL_BROKEN' ||
    (patternState === 'BREAKDOWN' && patternType.includes('WEDGE'));
  const hardNegativeReason = hardNegative
    ? levelState !== 'NONE' && hardLevelStates.includes(levelState)
      ? levelState
      : `${patternType}_${patternState}`
    : null;
  const declining = [
    'Declining',
    'Warning',
    'Breakdown',
    'Active Sell Trigger',
    'Bearish Shift',
  ].some((state) => momentum.includes(state));
  const accelerating = momentum.includes('Accelerating') || momentum === 'Active Buy Trigger';
  const positive =
    accelerating ||
    momentum.includes('Positive') ||
    momentum.includes('Bullish Shift') ||
    momentum === 'Uptrend';
  const resistance =
    structure?.keyLevelRole === 'RESISTANCE' &&
    ['RESISTANCE_TEST', 'APPROACHING_RESISTANCE', 'BREAKOUT_WATCH'].includes(levelState);
  const confirmedConstructive =
    ['BREAKOUT_CONFIRMED', 'SUPPORT_RECLAIM', 'BOUNCE_CONFIRMED'].includes(levelState) ||
    patternState === 'BREAKOUT';
  const supportConstructive =
    structure?.keyLevelRole === 'SUPPORT' &&
    ['SUPPORT_TEST', 'SUPPORT_RECLAIM', 'BOUNCE_CONFIRMED', 'APPROACHING_SUPPORT'].includes(
      levelState,
    );
  const compression =
    patternType.includes('FALLING_WEDGE') &&
    ['DEVELOPING', 'TIGHTENING', 'NEAR_APEX'].includes(patternState);
  const severelyBearishMa = context.maStructure === '200 > 50 > P';
  // Confirmed structural damage outranks a gap-driven "extended" reading: a damaged trend is never extended.
  const damaged = context.trendDamage === true || severelyBearishMa;
  const trendExtended =
    context.chaseRisk === true ||
    context.trendSetup === 'Constructive Extended' ||
    context.momentumShift === 'Warning — Overbought Run';
  const extended = trendExtended || (context.gapChase === true && !damaged);
  const gapFailed = context.gapFailed === true;
  const acceptableMa =
    !context.maStructure ||
    context.maStructure.startsWith('P >') ||
    context.maStructure === '50 > P > 200';
  const oversold = context.rsi !== null && context.rsi <= 35;
  const earlyReversal =
    oversold &&
    (positive ||
      context.trendSetup === 'Oversold Reversal Watch' ||
      context.trendSetup === 'Early Reversal');
  const roleAllowsStarter = ['Core', 'Strategic', 'Strategic-Income'].includes(role);
  const roleNeedsMoreConfirmation =
    role === 'Swing' || role === 'Speculative' || role === 'Options';

  let finalAction: WatchlistEntryStatus;
  let finalActionReason: string;
  if (hardNegative) {
    finalAction =
      declining || severelyBearishMa || (buyScore !== null && buyScore <= 2)
        ? 'AVOID'
        : 'WAIT FOR RECLAIM';
    finalActionReason = `${hardNegativeReason} remains active; constructive indicators cannot override confirmed structural damage.`;
  } else if (resistance) {
    finalAction = 'WATCH / NO CHASE';
    finalActionReason = 'Price is at active resistance without a confirmed breakout.';
  } else if (extended) {
    finalAction = resistance ? 'WATCH / NO CHASE' : 'WAIT FOR PULLBACK';
    finalActionReason = trendExtended
      ? 'Trend may be healthy, but current price location is extended for a new entry.'
      : 'Price gapped up and the gap is holding; do not chase it for a new entry.';
  } else if (declining) {
    finalAction = context.trendDamage ? 'WAIT FOR RECLAIM' : 'WAIT FOR REVERSAL';
    finalActionReason = 'Momentum is declining and reversal confirmation is not complete.';
  } else if (
    !gapFailed &&
    confirmedConstructive &&
    accelerating &&
    (buyScore ?? 0) >= 4 &&
    acceptableMa &&
    !context.trendDamage &&
    !context.valueTrap
  ) {
    finalAction =
      role === 'Speculative' && !structure?.keyLevelState.includes('BREAKOUT')
        ? 'BUY WATCH'
        : 'ENTRY CANDIDATE';
    finalActionReason =
      'Structure and momentum are confirmed with a strong Buy Score and acceptable MA structure.';
  } else if (
    !gapFailed &&
    roleAllowsStarter &&
    (buyScore ?? 0) >= 4 &&
    (confirmedConstructive || supportConstructive) &&
    positive &&
    acceptableMa
  ) {
    finalAction = 'STARTER ENTRY';
    finalActionReason =
      'Constructive support and momentum allow a staged initial position for this role.';
  } else if (
    !gapFailed &&
    (buyScore ?? 0) >= 4 &&
    (supportConstructive || compression || confirmedConstructive) &&
    !context.trendDamage
  ) {
    finalAction = 'BUY WATCH';
    finalActionReason =
      'The setup is promising, but one or more entry confirmations are still missing.';
  } else if (earlyReversal) {
    finalAction = 'REVERSAL WATCH';
    finalActionReason =
      'Oversold conditions are improving, but bullish structure is not yet confirmed.';
  } else if (context.trendDamage || severelyBearishMa) {
    finalAction = buyScore !== null && buyScore <= 2 ? 'AVOID' : 'WAIT FOR RECLAIM';
    finalActionReason = 'Damaged trend or MA structure requires a confirmed recovery before entry.';
  } else if (positive && acceptableMa) {
    finalAction = 'WAIT FOR PULLBACK';
    finalActionReason =
      'The trend is constructive but there is no attractive current decision level.';
  } else {
    finalAction = 'WATCH';
    finalActionReason = 'No meaningful confirmed entry setup is active.';
  }

  return {
    finalAction,
    finalActionReason,
    hasHardStructuralNegative: hardNegative,
    hardNegativeReason,
    priceStructureState: levelState !== 'NONE' ? levelState : `${patternType}_${patternState}`,
    momentumState: momentum,
    maStructure: context.maStructure ?? 'Unavailable',
    buyScore,
    role,
    entryBlockedByResistance: resistance,
    entryBlockedByHardNegative: hardNegative,
    entryBlockedByMomentum: declining,
    entryBlockedByRoleConfirmation: roleNeedsMoreConfirmation && finalAction === 'BUY WATCH',
  };
}

function deriveMaStructure(result: RsiScanResult): string | null {
  const price = result.currentPrice;
  const sma50 = result.sma50Price ?? 0;
  const sma200 = result.sma200 ?? 0;
  if (price <= 0 || sma50 <= 0 || sma200 <= 0) return null;
  if (price > sma50 && sma50 > sma200) return 'P > 50 > 200';
  if (price > sma200 && sma200 > sma50) return 'P > 200 > 50';
  if (sma200 > price && price > sma50) return '200 > P > 50';
  if (sma50 > price && price > sma200) return '50 > P > 200';
  return sma50 > sma200 ? '50 > 200 > P' : '200 > 50 > P';
}

export type TrendSetup =
  | 'Waterfall / Falling Knife'
  | 'Oversold Reversal Watch'
  | 'Constructive Extended'
  | 'Quality Trend Entry'
  | 'Confirmed Constructive'
  | 'Early Reversal'
  | 'Cooling'
  | 'Technical Caution'
  | 'Neutral / No Setup'
  | 'Overbought-Weak'
  | 'Overbought-Resetting'
  | 'Reclaim';

export type MomentumShift =
  | 'Active Buy Trigger'
  | 'Active Sell Trigger'
  | 'Warning'
  | 'Warning — Overbought Run'
  | 'Bullish Shift'
  | 'Bearish Shift'
  | 'Breakdown'
  | 'Consolidation / Dip-Buy'
  | 'Uptrend'
  | 'Neutral / Weakening'
  | 'Neutral';

export type BaseAction =
  | 'Confirmed Buy Signal'
  | 'Confirmed Sell Signal'
  | 'Early Buy Watch'
  | 'Early Sell Watch'
  | 'Watch / Do Not Chase'
  | 'Avoid / Wait'
  | 'Reduce / Review'
  | 'Buy / Accumulate'
  | 'Hold Longs'
  | 'Stand By';

// ── Gap Status ────────────────────────────────────────────────────────────────
export type GapStatus = 'No Gap' | 'Gap Up - Strong' | 'Gap Up - Weak' | 'Gap Up - Failed';

export interface GapResult {
  status: GapStatus;
  /** -2 = Failed, 0 = No Gap, +1 = Weak, +2 = Strong */
  score: number;
  gapPct: number;
}

export function calcGapStatus(
  openPrice: number,
  previousClose: number,
  close: number,
  high: number,
  low: number,
): GapResult {
  if (!previousClose || previousClose <= 0) return { status: 'No Gap', score: 0, gapPct: 0 };
  const gapPct = ((openPrice - previousClose) / previousClose) * 100;
  const range = high - low;
  const closeLocation = range > 0 ? (close - low) / range : 0.5;

  if (gapPct < 1.5) return { status: 'No Gap', score: 0, gapPct };
  if (close > openPrice && closeLocation >= 0.7)
    return { status: 'Gap Up - Strong', score: 2, gapPct };
  if (close >= openPrice && closeLocation >= 0.5 && closeLocation < 0.7)
    return { status: 'Gap Up - Weak', score: 1, gapPct };
  if (close < openPrice && closeLocation <= 0.4)
    return { status: 'Gap Up - Failed', score: -2, gapPct };
  // Default for gaps that don't neatly match above (e.g. gap with mixed close)
  if (gapPct >= 1.5) return { status: 'Gap Up - Weak', score: 1, gapPct };
  return { status: 'No Gap', score: 0, gapPct };
}

export interface DecisionDebug {
  page: string;
  role: string | null;
  rsi14: number;
  rsi9Ema: number | null;
  close: number;
  dayHigh: number;
  dayLow: number;
  normalizedClose: number;
  topHalfClose: boolean;
  bottomHalfClose: boolean;
  ema9: number;
  ema10: number;
  ema20: number;
  sma20: number;
  sma50: number;
  volume: number;
  highVolume: boolean;
  macdHistogram: number;
  prevMacdHistogram: number;
  macdImproving: boolean;
  macdWeakening: boolean;
  oversoldContext: boolean;
  overboughtContext: boolean;
  trendSetupMatchedRule: string;
  momentumShiftMatchedRule: string;
  baseActionMatchedRule: string;
  finalActionMatchedRule: string;
}

export interface DecisionResult {
  trendSetup: TrendSetup;
  trendSetupReason: string;
  momentumShift: MomentumShift;
  momentumShiftReason: string;
  baseAction: BaseAction;
  baseActionReason: string;
}

export interface PageDecision extends DecisionResult {
  finalAction: string;
  hoverDescription: string;
  finalActionClass: string;
  trendSetupClass: string;
  momentumShiftClass: string;
  gapStatus: GapStatus;
  gapScore: number;
  gapPct: number;
  finalActionReason?: string;
  watchlistDiagnostics?: WatchlistEntryDecision;
}

const ROLE_VALUES = [
  'Core',
  'Strategic',
  'Strategic-Income',
  'Swing',
  'Speculative',
  'Options',
] as const;
export type InvestmentRole = (typeof ROLE_VALUES)[number];

/** Optional Value Screener context for enhanced Watchlist FINAL ACTION logic. */
export interface WatchlistValueContext {
  /** 0–10 score from Value Screener */
  valueScore?: number | null;
  /** True if ActionTrigger = 'ValueTrapWarning' */
  valueTrapWarning?: boolean;
  /** 0–5 buy signal score */
  buyScore?: number | null;
}

/**
 * Optional portfolio-item context for account-specific rule overrides.
 * Passed to `translateForPortfolio` when item metadata is available.
 */
export interface PortfolioItemContext {
  /** Full account label, e.g. "Corp_TD", "TFSA_RBC". Rule matches if contains "TFSA". */
  accountType?: string | null;
  /** Unrealized gain as a percentage, e.g. 22 = +22%. */
  unrealizedGainPct?: number | null;
  /** Calendar days since the position was opened. */
  holdingDays?: number | null;
  /**
   * % distance of current price from the 52-week high.
   * e.g. -2 means "within 2% below the 52W high". >= -2 means near/at the high.
   */
  distanceFrom52WeekHighPct?: number | null;
  /**
   * Position market value as % of the total portfolio grand total.
   * e.g. 3.5 means the position represents 3.5% of the portfolio.
   */
  positionSizePct?: number | null;
  /**
   * Percentage of this ticker's total original shares that were closed via
   * Risk Control decisions. e.g. 25 = 25% was Risk-Control-closed.
   * When > 0, profit-taking trim actions are replaced with acknowledgment actions.
   */
  riskControlClosePct?: number | null;
  /**
   * The stored decision source for the current position row.
   * e.g. "Risk Control - Trim" indicates the trim was already executed.
   */
  decisionSource?: string | null;
}

/** Pure decision rules engine — plain service, not a store: no state, only calculations. */
@Injectable({ providedIn: 'root' })
export class DecisionEngineService {
  calculateDecision(r: RsiScanResult, role?: string | null, page = 'Unknown'): DecisionResult {
    const ctx = this.buildContext(r);
    const trendSetup = this.calcTrendSetup(r, role ?? null, ctx);
    const trendSetupReason = this.trendSetupReason(trendSetup, r);
    const momentumShift = this.calcMomentumShift(r, ctx, trendSetup);
    const momentumShiftReason = this.momentumShiftReason(momentumShift, r);
    const baseAction = this.calcBaseAction(momentumShift, trendSetup);
    const baseActionReason = baseAction;

    const debug: DecisionDebug = {
      page,
      role: role ?? null,
      rsi14: r.rsi,
      rsi9Ema: r.rsiSignalAvailable ? (r.rsiSignal ?? null) : null,
      close: r.currentPrice,
      dayHigh: ctx.dayHigh,
      dayLow: ctx.dayLow,
      normalizedClose: ctx.normalizedClose,
      topHalfClose: ctx.topHalfClose,
      bottomHalfClose: ctx.bottomHalfClose,
      ema9: r.ema9Price ?? 0,
      ema10: r.ema10Price ?? 0,
      ema20: r.ema20Price ?? 0,
      sma20: r.sma20Price ?? 0,
      sma50: r.sma50Price ?? 0,
      volume: r.volume ?? 0,
      highVolume: ctx.highVolume,
      macdHistogram: r.macdHistogram,
      prevMacdHistogram: r.macdHistogram - r.macdHistDelta,
      macdImproving: ctx.macdImproving,
      macdWeakening: ctx.macdWeakening,
      oversoldContext: ctx.oversoldContext,
      overboughtContext: ctx.overboughtContext,
      trendSetupMatchedRule: trendSetup,
      momentumShiftMatchedRule: momentumShift,
      baseActionMatchedRule: baseAction,
      finalActionMatchedRule: '(computed per page)',
    };
    console.debug(`[DecisionEngine] ${r.symbol}`, debug);

    return {
      trendSetup,
      trendSetupReason,
      momentumShift,
      momentumShiftReason,
      baseAction,
      baseActionReason,
    };
  }

  translateForRsiScanner(r: RsiScanResult): PageDecision {
    const dec = this.calculateDecision(r, null, 'RSI Scanner');
    const gap = calcGapStatus(
      r.openPrice ?? 0,
      r.previousClose ?? 0,
      r.currentPrice,
      r.dayHigh ?? 0,
      r.dayLow ?? 0,
    );
    let finalAction: string = dec.baseAction;
    finalAction = this.applyGapRules(finalAction, gap, null, null);
    finalAction = this.applyFibonacciModifier(finalAction, r, null);
    return {
      ...dec,
      finalAction,
      hoverDescription: dec.momentumShiftReason,
      finalActionClass: this.baseActionClass(dec.baseAction),
      trendSetupClass: this.trendSetupClass(dec.trendSetup),
      momentumShiftClass: this.momentumShiftClass(dec.momentumShift),
      gapStatus: gap.status,
      gapScore: gap.score,
      gapPct: gap.gapPct,
    };
  }

  translateForWatchlist(
    r: RsiScanResult,
    role: string | null,
    valueCtx?: WatchlistValueContext,
  ): PageDecision {
    const dec = this.calculateDecision(r, role, 'Watchlist');
    const effectiveRole = (role ?? 'Strategic') as InvestmentRole;
    const buyScore = valueCtx?.buyScore ?? this.calcBuyScore(r);
    const valueTrapWarning = valueCtx?.valueTrapWarning ?? false;
    const valueScore = valueCtx?.valueScore ?? null;

    const isValueTrap = valueTrapWarning || (valueScore !== null && valueScore < 5);
    const gap = calcGapStatus(
      r.openPrice ?? 0,
      r.previousClose ?? 0,
      r.currentPrice,
      r.dayHigh ?? 0,
      r.dayLow ?? 0,
    );
    const maStructure = deriveMaStructure(r);
    const watchlistDecision = evaluateWatchlistEntry({
      role: effectiveRole,
      rsi: r.rsi,
      buyScore,
      trendSetup: dec.trendSetup,
      momentumShift: dec.momentumShift,
      momentumState: dec.momentumShift,
      maStructure,
      priceStructure: r.priceStructure,
      chaseRisk: !!r.chaseRisk,
      gapChase: gap.status === 'Gap Up - Strong' || gap.status === 'Gap Up - Weak',
      gapFailed: gap.status === 'Gap Up - Failed',
      trendDamage: r.fibZone === 'Trend Damage',
      valueTrap: isValueTrap,
    });
    const finalAction = watchlistDecision.finalAction;

    return {
      ...dec,
      finalAction,
      hoverDescription: watchlistDecision.finalActionReason,
      finalActionClass: this.finalActionClass(finalAction),
      trendSetupClass: this.trendSetupClass(dec.trendSetup),
      momentumShiftClass: this.momentumShiftClass(dec.momentumShift),
      gapStatus: gap.status,
      gapScore: gap.score,
      gapPct: gap.gapPct,
      finalActionReason: watchlistDecision.finalActionReason,
      watchlistDiagnostics: watchlistDecision,
    };
  }

  /** Computes 0-5 buy score from RSI scan result. */
  private calcBuyScore(r: RsiScanResult): number | null {
    if (!r) return null;
    const close = r.currentPrice;
    const ema9 = r.ema9Price ?? 0;
    const rsi = r.rsi;
    const rsiSig = r.rsiSignal ?? rsi;
    const macdImproving = r.macdHistDelta > 0;
    const dayH = r.dayHigh > 0 ? r.dayHigh : close;
    const dayL = r.dayLow > 0 ? r.dayLow : close;
    const range = dayH - dayL;
    const closeLocation = range > 0 ? (close - dayL) / range : 0.5;
    const vol = r.volumeRatio ?? 0;

    const c1 = ema9 > 0 && close > ema9;
    const c2 = rsi > rsiSig; // always compare RSI14 vs RSI9EMA
    const c3 = macdImproving;
    const c4 = closeLocation >= 0.5;
    const c5 = vol >= 1.0;
    return [c1, c2, c3, c4, c5].filter(Boolean).length;
  }

  translateForPortfolio(
    r: RsiScanResult,
    role: string | null,
    isOwned: boolean,
    context?: PortfolioItemContext,
  ): PageDecision {
    const dec = this.calculateDecision(r, role, 'Portfolio');
    const effectiveRole = (role ?? 'Strategic') as InvestmentRole;
    let rawAction = this.portfolioFinalAction(dec, effectiveRole, isOwned, r);

    // ── TFSA Profit-Taking Override ──────────────────────────────────────────
    // Fires before role-based action when ALL conditions are met:
    //   account contains "TFSA" AND unrealized gain ≥ 20%
    //   AND holding period ≤ 6 months AND RSI14 ≥ 65
    //   AND current price ≥ analyst target
    if (this.tfsaProfitTakeTriggered(r, context)) {
      rawAction = 'Take Partial Profit / No Chase';
    }

    // ── Profit-Taking Rules (Rules 1-10) ─────────────────────────────────────
    // These override the role-based action when the position has gained significantly
    // and is near or at its 52-week high, or when a sell trigger fires.
    const profitAction = this.profitTakingAction(dec, context);
    if (profitAction) {
      rawAction = profitAction;
    }

    // ── Risk Control Trim Acknowledgment ─────────────────────────────────────
    // User already trimmed — show "Hold Runner" (not the trim action).
    if (context?.decisionSource === 'Risk Control - Trim') {
      rawAction = 'Hold Runner';
    }

    // ── Risk Control Close Acknowledgment ────────────────────────────────────
    // If Risk Control closes were already executed for this ticker, replace any
    // trim/sell profit-taking action with an acknowledgment of what was done.
    if (profitAction && context?.riskControlClosePct != null && context.riskControlClosePct > 0) {
      rawAction = this.riskControlAdjustedAction(profitAction, context.riskControlClosePct);
    }

    const gap = calcGapStatus(
      r.openPrice ?? 0,
      r.previousClose ?? 0,
      r.currentPrice,
      r.dayHigh ?? 0,
      r.dayLow ?? 0,
    );
    let finalAction = this.accumulateStarterGuard(
      rawAction,
      dec.trendSetup,
      dec.momentumShift,
      r.changePercent ?? 0,
    );
    finalAction = this.applyGapRules(finalAction, gap, null, null);
    finalAction = this.applyFibonacciModifier(finalAction, r, role);
    if (effectiveRole === 'Strategic-Income') {
      finalAction = this.guardStrategicIncomeAdd(finalAction, dec.baseAction, gap, r, role);
    }
    return {
      ...dec,
      finalAction,
      hoverDescription: this.portfolioHover(dec, effectiveRole, isOwned, context),
      finalActionClass: this.finalActionClass(finalAction),
      trendSetupClass: this.trendSetupClass(dec.trendSetup),
      momentumShiftClass: this.momentumShiftClass(dec.momentumShift),
      gapStatus: gap.status,
      gapScore: gap.score,
      gapPct: gap.gapPct,
    };
  }

  /**
   * TFSA profit-taking rule.
   * Returns true when the position is in a TFSA account, has appreciated ≥20%,
   * was held ≤ 6 months, RSI14 ≥ 65, and price has reached/exceeded analyst target.
   */
  private tfsaProfitTakeTriggered(
    r: RsiScanResult,
    context: PortfolioItemContext | undefined,
  ): boolean {
    if (!context) return false;
    const account = (context.accountType ?? '').toUpperCase();
    if (!account.includes('TFSA')) return false;
    if ((context.unrealizedGainPct ?? 0) < 20) return false;
    if ((context.holdingDays ?? Infinity) > 183) return false; // 6 calendar months ≈ 183 days
    if (r.rsi < 65) return false;
    if (!r.analystTargetPrice || r.analystTargetPrice <= 0) return false;
    if (r.currentPrice < r.analystTargetPrice) return false;
    return true;
  }

  /**
   * Profit-Taking Rules 1–10.
   *
   * Evaluated after role-based logic and TFSA override. Returns the matching
   * profit-taking action string, or null if no rule fires.
   *
   * Priority ordering (highest gain + sell trigger = highest priority):
   *   Rule 10 > Rule 7 > Rule 6 > Rule 5 > Rule 9 > Rule 4 > Rule 3 > Rule 2 > Rule 8 > Rule 1
   */
  private profitTakingAction(
    dec: DecisionResult,
    context: PortfolioItemContext | undefined,
  ): string | null {
    if (!context) return null;

    const pnl = context.unrealizedGainPct ?? 0;
    const dist52H = context.distanceFrom52WeekHighPct ?? null;
    const posSize = context.positionSizePct ?? 0;
    const ms = dec.momentumShift;
    const nearHigh = dist52H !== null && dist52H >= -2;

    // ── Sell-trigger momentum rules (Rules 8-10) take precedence over 52W high rules ──

    // Rule 10: ≥50% gain + Active Sell Trigger → Sell Majority
    if (pnl >= 50 && ms === 'Active Sell Trigger') {
      return 'Sell Majority / Keep Small Runner';
    }

    // Rule 9: ≥30% gain + Active Sell Trigger + position ≥ 2% → Trim 33-50% + trail
    if (pnl >= 30 && ms === 'Active Sell Trigger' && posSize >= 2) {
      return 'Trim 33–50% / Trail Remainder';
    }

    // Rule 8: ≥20% gain + Active Sell Trigger → Partial profit
    if (pnl >= 20 && ms === 'Active Sell Trigger') {
      return 'Take Partial Profit / Protect Gain';
    }

    // ── 52-week high proximity rules (Rules 1-7) ──

    // Rule 7: ≥50% gain, near 52W high, large position
    if (pnl >= 50 && nearHigh && posSize >= 4) {
      return 'Sell 50% / Keep Runner / Rebuy on Pullback';
    }

    // Rule 6: ≥50% gain, near 52W high, medium position
    if (pnl >= 50 && nearHigh && posSize >= 2 && posSize < 4) {
      return 'Trim 33–50% / Keep Runner';
    }

    // Rule 5: ≥50% gain, near 52W high, small position
    if (pnl >= 50 && nearHigh && posSize < 2) {
      return 'Trim 25% / Keep Runner';
    }

    // Rule 4: 30-50% gain, near 52W high, large position
    if (pnl >= 30 && pnl < 50 && nearHigh && posSize >= 4) {
      return 'Trim 25–40% / Hold Runner';
    }

    // Rule 3: 30-50% gain, near 52W high, medium position
    if (pnl >= 30 && pnl < 50 && nearHigh && posSize >= 2 && posSize < 4) {
      return 'Trim 20–33% / Hold Runner';
    }

    // Rule 2: 30-50% gain, near 52W high, small position
    if (pnl >= 30 && pnl < 50 && nearHigh && posSize < 2) {
      return 'Trim 10–20% / Hold Runner';
    }

    // Rule 1: ≥20% gain, near 52W high (catch-all for moderate gains near high)
    if (pnl >= 20 && nearHigh) {
      return 'Profit Watch / No Add / Trail Stop';
    }

    return null;
  }

  /**
   * Replaces a profit-taking trim/sell action when Risk Control closes were already executed.
   * Returns a descriptive string reflecting the actual executed action percentage.
   */
  private riskControlAdjustedAction(originalAction: string, closePct: number): string {
    const isTrimOrSell = ['Trim', 'Sell', 'Take Partial'].some((t) => originalAction.includes(t));
    if (!isTrimOrSell) return originalAction;
    const pct = Math.round(closePct);
    if (closePct >= 50) return `Risk Control: ${pct}% Closed — Hold or Exit Remaining`;
    if (closePct >= 25) return `Risk Control: ${pct}% Closed — Hold Runner`;
    return `Risk Control Started: ${pct}% Closed — Monitor Position`;
  }

  private buildContext(r: RsiScanResult) {
    const close = r.currentPrice;
    const rsi = r.rsi;
    const sig = r.rsiSignal ?? rsi;

    let dayHigh = r.dayHigh > 0 ? r.dayHigh : 0;
    let dayLow = r.dayLow > 0 ? r.dayLow : 0;

    if (dayHigh === 0 || dayLow === 0) {
      const chgPct = r.changePercent ?? 0;
      if (chgPct > 1.0) {
        dayHigh = close;
        dayLow = close * (1 - (Math.abs(chgPct) / 100) * 1.5);
      } else if (chgPct < -1.0) {
        dayLow = close;
        dayHigh = close * (1 + (Math.abs(chgPct) / 100) * 1.5);
      } else {
        dayHigh = close;
        dayLow = close;
      }
    }

    const range = dayHigh - dayLow;
    let normalizedClose: number, topHalfClose: boolean, bottomHalfClose: boolean;
    if (range > 0) {
      normalizedClose = (close - dayLow) / range;
      topHalfClose = normalizedClose > 0.5;
      bottomHalfClose = normalizedClose <= 0.5;
    } else {
      normalizedClose = 0.5;
      topHalfClose = false;
      bottomHalfClose = false;
    }

    const vol = r.volumeRatio ?? 1;
    const highVolume = vol >= 1.3;
    const macdImproving = r.macdHistDelta > 0;
    const macdWeakening = r.macdHistDelta < 0;
    const oversoldContext = rsi < 35 || (r.status === 'Confirmed' && r.scanType === 'Oversold');
    const overboughtContext = rsi > 65 || (r.status === 'Confirmed' && r.scanType === 'Overbought');

    return {
      dayHigh,
      dayLow,
      range,
      normalizedClose,
      topHalfClose,
      bottomHalfClose,
      vol,
      highVolume,
      macdImproving,
      macdWeakening,
      oversoldContext,
      overboughtContext,
      sig,
    };
  }

  private calcTrendSetup(
    r: RsiScanResult,
    role: string | null,
    ctx: ReturnType<DecisionEngineService['buildContext']>,
  ): TrendSetup {
    const rsi = r.rsi,
      sig = ctx.sig,
      close = r.currentPrice;
    const sma50 = r.sma50Price ?? 0,
      ema9 = r.ema9Price ?? 0,
      ema10 = r.ema10Price ?? 0,
      ema20 = r.ema20Price ?? 0;
    const rsiAvail = r.rsiSignalAvailable;

    // ─ Overbought-Pullback 3-state: fires when RSI cooling from extended territory (55–70)
    // and the stock shows signs of a pullback from overbought conditions.
    if (rsi > 55 && rsi <= 70 && ema10 > 0 && ema20 > 0) {
      const pullbackIndicators =
        ctx.macdWeakening || (ema9 > 0 && close < ema9) || ema10 < ema20 * 1.005;
      if (pullbackIndicators) {
        const bs = this.calcBuyScore(r);
        const cl = ctx.normalizedClose;
        const priceBelowEma9 = ema9 > 0 && close < ema9;
        if (bs !== null) {
          if (bs <= 2 || priceBelowEma9 || cl < 0.5) return 'Overbought-Weak';
          if (bs === 3) return 'Overbought-Resetting';
          if (bs >= 4) return 'Reclaim';
        }
      }
    }

    if (rsi < 35 && rsiAvail && rsi < sig && sma50 > 0 && close < sma50)
      return 'Waterfall / Falling Knife';
    if (rsi < 35 && rsiAvail && rsi >= sig) return 'Oversold Reversal Watch';
    if (ema10 > 0 && ema20 > 0 && sma50 > 0 && ema10 > ema20 && close > sma50 && rsi > 70)
      return 'Constructive Extended';
    // Quality Trend Entry: Core / Strategic / Swing in RSI 50–65 with healthy trend
    const isQualityRole = role === 'Core' || role === 'Strategic' || role === 'Swing';
    if (
      isQualityRole &&
      ema10 > 0 &&
      ema20 > 0 &&
      sma50 > 0 &&
      ema10 > ema20 &&
      close > sma50 &&
      rsi >= 50 &&
      rsi <= 65
    )
      return 'Quality Trend Entry';
    if (ema10 > 0 && ema20 > 0 && sma50 > 0 && ema10 > ema20 && close > sma50 && rsi <= 70)
      return 'Confirmed Constructive';
    if (
      ema10 > 0 &&
      ema20 > 0 &&
      sma50 > 0 &&
      ema10 > ema20 &&
      close < sma50 &&
      rsi >= 30 &&
      rsi <= 55
    )
      return 'Early Reversal';
    if (ema10 > 0 && ema20 > 0 && sma50 > 0 && ema10 < ema20 && close > sma50) return 'Cooling';
    if (ema10 > 0 && ema20 > 0 && sma50 > 0 && ema10 < ema20 && close < sma50 && rsi >= 35)
      return 'Technical Caution';
    return 'Neutral / No Setup';
  }

  private trendSetupReason(ts: TrendSetup, r: RsiScanResult): string {
    switch (ts) {
      case 'Waterfall / Falling Knife':
        return `Deeply oversold (RSI ${r.rsi.toFixed(1)}) with RSI still below signal line and price below SMA50. Selling active — avoid.`;
      case 'Oversold Reversal Watch':
        return `RSI ${r.rsi.toFixed(1)} crossed above signal from oversold. Potential reversal — watch for candle confirmation.`;
      case 'Constructive Extended':
        return `Trend intact (EMA10>EMA20, price>SMA50) but RSI ${r.rsi.toFixed(1)}>70. Extended — do not chase.`;
      case 'Quality Trend Entry':
        return `Core/Strategic: healthy uptrend, RSI ${r.rsi.toFixed(1)} in 50-65 constructive zone. Suitable for staged entry.`;
      case 'Confirmed Constructive':
        return `EMA10>EMA20, price above SMA50, RSI ${r.rsi.toFixed(1)} — trend intact and not extended.`;
      case 'Early Reversal':
        return `Short-term momentum turning up (EMA10>EMA20) but price still below SMA50. Watch for reclaim.`;
      case 'Cooling':
        return `Short-term momentum fading (EMA10<EMA20), price still above SMA50. Pause on new buying.`;
      case 'Technical Caution':
        return `EMA10<EMA20 and price<SMA50. RSI above 35 — no panic, but technically weak.`;
      case 'Overbought-Weak':
        return `Overbought Pullback – Weak: BuyScore low, price below EMA9 or weak close. Stand by — no new buying.`;
      case 'Overbought-Resetting':
        return `Overbought Resetting: BuyScore moderate, price near EMA9. Watch for confirmation before entering.`;
      case 'Reclaim':
        return `Reclaim: BuyScore strong, price above EMA9, RSI constructive, MACD improving. Accumulate starter position.`;
      default:
        return 'Insufficient indicator data for setup classification.';
    }
  }

  private calcMomentumShift(
    r: RsiScanResult,
    ctx: ReturnType<DecisionEngineService['buildContext']>,
    ts: TrendSetup,
  ): MomentumShift {
    const rsi = r.rsi,
      sig = ctx.sig,
      close = r.currentPrice;
    const ema9 = r.ema9Price ?? 0,
      ema10 = r.ema10Price ?? 0,
      ema20 = r.ema20Price ?? 0,
      sma20 = r.sma20Price ?? 0,
      sma50 = r.sma50Price ?? 0;
    const {
      topHalfClose,
      bottomHalfClose,
      highVolume,
      macdImproving,
      macdWeakening,
      oversoldContext,
      overboughtContext,
      vol,
    } = ctx;
    const rsiAvail = r.rsiSignalAvailable;

    // 1. Active Buy Trigger: OversoldContext AND TopHalfClose AND (HighVol OR MACDImproving)
    //    Safety: Waterfall + RSI below signal + low volume → block
    const waterfallBlock =
      ts === 'Waterfall / Falling Knife' && rsiAvail && rsi < sig && !highVolume;
    if (oversoldContext && topHalfClose && (highVolume || macdImproving) && !waterfallBlock)
      return 'Active Buy Trigger';

    // 2. Active Sell Trigger: OverboughtContext AND BottomHalfClose AND bearish confirmation.
    //    Volume alone is not confirmation: a high-volume breakout day can close low in its range while RSI is still rising.
    //    Confirmation = MACD weakening, or high volume with RSI at/below its signal line.
    if (
      overboughtContext &&
      bottomHalfClose &&
      (macdWeakening || (highVolume && rsiAvail && rsi <= sig))
    )
      return 'Active Sell Trigger';

    // 3. Warning (oversold, knife still falling)
    if (rsi < 35 && rsiAvail && rsi < sig) return 'Warning';

    // 4. Bullish Shift
    if (rsi < 35 && rsiAvail && rsi >= sig) return 'Bullish Shift';

    // 5. Bearish Shift
    if (rsi > 65 && rsiAvail && rsi <= sig) return 'Bearish Shift';

    // Overbought but no bearish candle confirmation → Warning — Overbought Run
    if (overboughtContext) return 'Warning — Overbought Run';

    // 6. Breakdown
    if (ema9 > 0 && close < ema9 && rsi < 40) return 'Breakdown';

    // 7. Consolidation / Dip-Buy — full spec rule
    //    Close > SMA50, EMA10 > EMA20, RSI 40–55, |Close – SMA20|/SMA20 ≤ 1%,
    //    CloseLocation ≥ 0.50, VolumeRatio20 ≥ 1.2
    if (
      sma50 > 0 &&
      close > sma50 &&
      ema10 > 0 &&
      ema20 > 0 &&
      ema10 > ema20 &&
      rsi >= 40 &&
      rsi <= 55 &&
      sma20 > 0 &&
      Math.abs(close - sma20) / sma20 <= 0.01 &&
      topHalfClose &&
      vol >= 1.2
    )
      return 'Consolidation / Dip-Buy';

    // 8. Uptrend – requires short-term confirmation, not just price > SMA50 + RSI > 50
    if (
      ema9 > 0 &&
      close > ema9 &&
      rsi >= 50 &&
      rsi <= 65 &&
      rsiAvail &&
      rsi > sig &&
      macdImproving
    )
      return 'Uptrend';

    // 9. Neutral / Weakening – price above SMA50 but short-term confirmation fails
    if (sma50 > 0 && close > sma50 && rsi >= 50 && rsi <= 65) return 'Neutral / Weakening';

    return 'Neutral';
  }

  private momentumShiftReason(ms: MomentumShift, r: RsiScanResult): string {
    switch (ms) {
      case 'Active Buy Trigger':
        return 'Buyers confirmed: candle closed in upper half of range from oversold with volume or MACD improvement. High-probability entry.';
      case 'Active Sell Trigger':
        return 'Distribution confirmed: candle closed in lower half of range from overbought with volume or MACD weakening. Bearish reversal in progress.';
      case 'Warning':
        return `RSI ${r.rsi.toFixed(1)} deeply oversold but still below signal line — waterfall selling may continue. Avoid entry.`;
      case 'Warning — Overbought Run':
        return `RSI ${r.rsi.toFixed(1)} elevated/overbought but candle has NOT confirmed bearish reversal (no bottom-half close + confirmation). Extended — do not chase.`;
      case 'Bullish Shift':
        return `RSI ${r.rsi.toFixed(1)} crossed above signal from oversold. Selling pressure easing — watch for candle confirmation.`;
      case 'Bearish Shift':
        return `RSI ${r.rsi.toFixed(1)} crossed below signal from overbought. Buying momentum fading — watch for follow-through.`;
      case 'Breakdown':
        return 'Price broke below EMA9 with RSI fading below 40. Short-term structure deteriorated. Defensive risk.';
      case 'Consolidation / Dip-Buy':
        return 'Price near 20-day SMA, RSI 40-50, volume elevated. Institutional dip-buy zone confirmed.';
      case 'Uptrend':
        return 'Short-term trend healthy — price above EMA9, RSI constructive, MACD improving. Hold existing. No new chase.';
      case 'Neutral / Weakening':
        return 'Price above SMA50 but short-term confirmation signals missing (EMA9, RSI9EMA or MACD). Stand by.';
      default:
        return 'RSI neutral zone. No directional confirmation. Stand by.';
    }
  }

  private calcBaseAction(ms: MomentumShift, ts: TrendSetup): BaseAction {
    switch (ms) {
      case 'Active Buy Trigger':
        return 'Confirmed Buy Signal';
      case 'Active Sell Trigger':
        return 'Confirmed Sell Signal';
      case 'Bullish Shift':
        return 'Early Buy Watch';
      case 'Bearish Shift':
        return 'Early Sell Watch';
      case 'Warning':
        return 'Avoid / Wait';
      case 'Warning — Overbought Run':
        return 'Watch / Do Not Chase';
      case 'Breakdown':
        return 'Reduce / Review';
      case 'Consolidation / Dip-Buy':
        return 'Buy / Accumulate';
      case 'Uptrend':
        return 'Hold Longs';
      case 'Neutral / Weakening':
        return 'Stand By';
      default:
        return 'Stand By';
    }
  }

  private accumulateStarterGuard(
    action: string,
    ts: TrendSetup,
    ms: MomentumShift,
    changePercent: number,
  ): string {
    if (action !== 'Accumulate Starter') return action;
    const overbought =
      ts === 'Constructive Extended' ||
      ts === 'Overbought-Weak' ||
      ts === 'Overbought-Resetting' ||
      ms === 'Warning \u2014 Overbought Run' ||
      changePercent > 5;
    return overbought ? 'Watch / No Chase' : action;
  }

  /**
   * Apply Gap Status rules to the final action.
   * - Gap Up - Failed: blocks Buy/Add/Accumulate Starter → 'Watch / Gap Risk'
   * - Gap Up - Weak: caps at Watch / Starter Only
   * - Gap Up - Strong: confirms but does not create a buy by itself
   * - Gap Up - Follow-Through (Strong + BuyScore >= 4 + ValueScore >= 5): allowed to proceed
   */
  private applyGapRules(
    action: string,
    gap: GapResult,
    buyScore: number | null,
    valueScore: number | null,
  ): string {
    if (gap.status === 'No Gap') return action;

    const isBuyAction = [
      'Confirmed Buy Signal',
      'Buy / Accumulate',
      'Accumulate Starter',
      'Early Buy Watch',
      'Watch / Starter OK',
    ].includes(action);

    if (gap.status === 'Gap Up - Failed') {
      // Blocks all buy/add/accumulate starter actions
      if (isBuyAction) return 'Watch / Gap Failed — No Buy';
      return action;
    }

    if (gap.status === 'Gap Up - Weak') {
      // Caps aggressive buy actions; Watch/Starter only
      if (['Confirmed Buy Signal', 'Buy / Accumulate'].includes(action)) {
        return 'Watch / Starter Only (Gap Weak)';
      }
      return action;
    }

    if (gap.status === 'Gap Up - Strong') {
      // Follow-Through: requires BuyScore >= 4 AND ValueScore >= 5 for full buy
      const hasFollowThrough = (buyScore ?? 0) >= 4 && (valueScore === null || valueScore >= 5);
      if (!hasFollowThrough && ['Confirmed Buy Signal', 'Buy / Accumulate'].includes(action)) {
        return 'Watch / Gap Strong (Confirm Setup)';
      }
      return action;
    }

    return action;
  }

  /**
   * Fibonacci Action Modifier (V1).
   * Uses Fib levels as supporting context to upgrade/downgrade an existing action.
   * Does NOT replace the existing RSI/momentum engine — only refines it.
   */
  /**
   * Strategic-Income used the gap- and Fibonacci-guarded base action before it had its own mapping.
   * Its role labels must not turn an add those guards stopped into an actionable one.
   */
  private guardStrategicIncomeAdd(
    action: string,
    baseAction: BaseAction,
    gap: ReturnType<typeof calcGapStatus>,
    r: RsiScanResult,
    role: string | null,
  ): string {
    if (action !== 'Add / Staged Entry' && action !== 'Add on Pullback') return action;
    const guarded = this.applyFibonacciModifier(
      this.applyGapRules(baseAction, gap, null, null),
      r,
      role,
    );
    const blocked =
      guarded === 'Wait' ||
      guarded === 'Avoid / Trend Damage' ||
      guarded === 'Watch / Starter Only (Gap Weak)' ||
      guarded.startsWith('Watch / Gap');
    return blocked ? 'Hold / No Add' : action;
  }

  private applyFibonacciModifier(action: string, r: RsiScanResult, role: string | null): string {
    const fib61_8 = r.fib61_8 ?? 0;
    const fib78_6 = r.fib78_6 ?? 0;
    const fib50 = r.fib50 ?? 0;
    const fib38_2 = r.fib38_2 ?? 0;

    if (!fib61_8) return action; // Fib not calculable — no modification

    const price = r.currentPrice;
    const zone = r.fibZone ?? '';
    const status = r.fibStatus ?? '';
    const rsiImproving = (r.rsiDelta1D ?? 0) > 0;
    const trendAligned = r.trendSetup200 === 'Trend-Aligned';
    const bullTurn = (r.trendShift ?? '').includes('Bull Turn');
    const sma200 = r.sma200 ?? 0;
    const aboveSma200 = sma200 > 0 && price > sma200;

    const isStrategicOrCore = role === 'Strategic' || role === 'Core';
    const isSwingTactical = role === 'Swing' || role === 'Speculative';

    // ── Downgrade rules (highest priority, prevent bad entries) ──────────────

    // Still falling + below 61.8 → WAIT
    if ((r.trendShift ?? '').includes('Still Falling') && price < fib61_8) {
      if (['Confirmed Buy Signal', 'Buy / Accumulate', 'Accumulate Starter'].includes(action))
        return 'Wait';
    }

    // Below 78.6 + RSI delta falling → AVOID / TREND DAMAGE
    if (price < fib78_6 && (r.rsiDelta1D ?? 0) < 0) {
      if (
        [
          'Confirmed Buy Signal',
          'Buy / Accumulate',
          'Accumulate Starter',
          'Early Buy Watch',
          'Watch / Starter OK',
        ].includes(action)
      )
        return 'Avoid / Trend Damage';
    }

    // BUY CANDIDATE + price below 78.6 + RSI momentum weak → WAIT
    if (action === 'Buy / Accumulate' && price < fib78_6 && !rsiImproving) return 'Wait';

    // ── Upgrade rules ─────────────────────────────────────────────────────────

    // WATCH → ACCUMULATE STARTER: Value Zone + RSI improving
    if (
      (action === 'Watch / Starter OK' || action === 'Early Buy Watch') &&
      (zone === 'Value Zone' || zone === 'Key Fib Support') &&
      rsiImproving
    ) {
      return isStrategicOrCore ? 'Accumulate Starter' : action;
    }

    // ACCUMULATE STARTER → ACCUMULATE: Bull Turn + Reclaimed 61.8
    if (action === 'Accumulate Starter' && bullTurn && status === 'Reclaimed 61.8')
      return 'Buy / Accumulate';

    // Price in 50-61.8 Value Zone + RSI Delta > 0 + above SMA200 → ACCUMULATE
    if (
      fib50 > 0 &&
      price >= fib61_8 &&
      price <= fib50 &&
      rsiImproving &&
      aboveSma200 &&
      (action === 'Accumulate Starter' || action === 'Watch / Starter OK')
    ) {
      return isSwingTactical ? 'Buy / Accumulate' : 'Accumulate Starter';
    }

    // Bull Turn + Reclaimed 61.8 + above SMA200 → BUY / ACCUMULATE CANDIDATE
    if (bullTurn && status === 'Reclaimed 61.8' && aboveSma200) {
      if (['Accumulate Starter', 'Watch / Starter OK', 'Early Buy Watch'].includes(action))
        return isSwingTactical ? 'Buy / Accumulate' : 'Accumulate Starter';
    }

    // For Strategic/Core: strong Fib setup → keep as conservative accumulate
    if (isStrategicOrCore) {
      if (
        (zone === 'Value Zone' || zone === 'Key Fib Support') &&
        bullTurn &&
        aboveSma200 &&
        ['Watch / Starter OK', 'Stand By'].includes(action)
      ) {
        return 'Accumulate Starter';
      }
    }

    // For Swing/Tactical: strong Fib + Bull Turn → BUY CANDIDATE
    if (isSwingTactical) {
      if (
        bullTurn &&
        (zone === 'Value Zone' || zone === 'Key Fib Support' || status === 'Reclaimed 61.8') &&
        ['Watch / Starter OK', 'Accumulate Starter'].includes(action)
      ) {
        return 'Buy / Accumulate';
      }
    }

    return action;
  }

  private watchlistFinalAction(
    dec: DecisionResult,
    role: InvestmentRole,
    r?: RsiScanResult,
  ): string {
    const { trendSetup: ts, momentumShift: ms, baseAction: ba } = dec;

    // ── Priority 1: Hard risk rules ──────────────────────────────────────────
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Avoid / Wait';
    if ((ts === 'Technical Caution' || ms === 'Breakdown') && ms !== 'Active Buy Trigger')
      return role === 'Swing' ? 'Avoid / Wait' : 'Wait / Technical Caution';
    if (ms === 'Active Sell Trigger')
      return role === 'Swing' || role === 'Options' || role === 'Speculative'
        ? 'Avoid / Short Watch'
        : 'Avoid New Buy / Review';

    // ── Overbought Pullback 3-state ──────────────────────────────────────────
    if (ts === 'Overbought-Weak') return 'Stand By / No Add';
    if (ts === 'Overbought-Resetting') return 'Watch / Starter Only';
    if (ts === 'Reclaim') return 'Accumulate Starter / Small Starter Only';

    // ── Priority 2: Extension / no-chase rules ───────────────────────────────
    if (ms === 'Warning — Overbought Run') return this.translateWatchDoNotChase(role, ms);
    if (ts === 'Constructive Extended') return this.translateWatchDoNotChase(role, ms);

    if (ba === 'Hold Longs') return this.translateHoldLongsForWatchlist(role, ts, ms, r);
    if (ba === 'Watch / Do Not Chase') return this.translateWatchDoNotChase(role, ms);

    switch (role) {
      case 'Core':
        return this.coreWatchlistAction(ts, ms, ba, r);
      case 'Strategic':
        return this.strategicWatchlistAction(ts, ms, ba, r);
      case 'Swing':
        return this.swingWatchlistAction(ts, ms, ba, r);
      case 'Options':
        return this.optionsWatchlistAction(ts, ms, ba);
      case 'Speculative':
        return this.speculativeWatchlistAction(ts, ms, ba);
      default:
        return ba;
    }
  }

  private translateHoldLongsForWatchlist(
    role: InvestmentRole,
    ts: TrendSetup,
    ms: MomentumShift,
    r?: RsiScanResult,
  ): string {
    const rsi = r?.rsi ?? 0;
    switch (role) {
      case 'Core':
      case 'Strategic':
        if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
          if (rsi >= 50 && rsi <= 64.99) return 'Accumulate Starter';
          if (rsi >= 65 && rsi < 70) return 'Hold / No Chase / Profit Watch';
          if (rsi >= 70) return 'No Chase / Extended / Profit Watch';
        }
        return ts === 'Quality Trend Entry' ? 'Accumulate Starter' : 'Watch / Starter OK';
      case 'Swing':
        if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
          if (rsi >= 65) return 'No Chase / Profit Watch';
          if (rsi > 60) return 'Watch / Starter Only';
        }
        return 'Watch / No Chase';
      case 'Options':
        return 'Call Watch / Entry OK';
      case 'Speculative':
        return 'Watch / Small Entry OK';
      default:
        return 'Watch / No Chase';
    }
  }

  private translateWatchDoNotChase(role: InvestmentRole, _ms: MomentumShift): string {
    switch (role) {
      case 'Core':
      case 'Strategic':
        return 'Watch / Do Not Chase';
      case 'Swing':
        return 'No Chase / Extended';
      case 'Options':
        return 'Call Watch / Extended';
      case 'Speculative':
        return 'No Chase / Trim Watch';
      default:
        return 'Watch / Do Not Chase';
    }
  }

  private coreWatchlistAction(
    ts: TrendSetup,
    ms: MomentumShift,
    ba: BaseAction,
    r?: RsiScanResult,
  ): string {
    const rsi = r?.rsi ?? 0;
    // Quality Trend Entry + Uptrend: RSI-gated accumulation
    if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
      if (rsi >= 50 && rsi <= 64.99) return 'Accumulate Starter';
      if (rsi >= 65 && rsi < 70) return 'Hold / No Chase / Profit Watch';
      if (rsi >= 70) return 'No Chase / Extended / Profit Watch';
    }
    // Consolidation / Dip-Buy
    if (ms === 'Consolidation / Dip-Buy') return 'Accumulate on Pullback';
    if (ts === 'Confirmed Constructive' && ms === 'Uptrend') return 'Watch / Starter OK';
    if (ms === 'Active Buy Trigger') return 'Buy Candidate';
    if (ms === 'Bullish Shift') return 'Core Add Watch';
    if (ts === 'Cooling') return 'Watch / No New Buy';
    return ba;
  }

  private strategicWatchlistAction(
    ts: TrendSetup,
    ms: MomentumShift,
    ba: BaseAction,
    r?: RsiScanResult,
  ): string {
    const rsi = r?.rsi ?? 0;
    // Quality Trend Entry + Uptrend: RSI-gated accumulation
    if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
      if (rsi >= 50 && rsi <= 64.99) return 'Accumulate Starter';
      if (rsi >= 65 && rsi < 70) return 'Hold / No Chase / Profit Watch';
      if (rsi >= 70) return 'No Chase / Extended / Profit Watch';
    }
    // Consolidation / Dip-Buy
    if (ms === 'Consolidation / Dip-Buy') return 'Accumulate on Pullback';
    if (ts === 'Confirmed Constructive' && ms === 'Uptrend') return 'Watch / Starter OK';
    if (ms === 'Active Buy Trigger') return 'Buy Candidate / Staged Entry';
    if (ms === 'Bullish Shift') return 'Early Buy Watch';
    if (ts === 'Cooling') return 'Watch / No Entry';
    return ba;
  }

  private swingWatchlistAction(
    ts: TrendSetup,
    ms: MomentumShift,
    ba: BaseAction,
    r?: RsiScanResult,
  ): string {
    const rsi = r?.rsi ?? 0;
    const close = r?.currentPrice ?? 0;
    const sma50 = r?.sma50Price ?? 0;
    const ema10 = r?.ema10Price ?? 0;
    const ema20 = r?.ema20Price ?? 0;
    const ctx = r ? this.buildContext(r) : null;
    const closeLocation = ctx?.normalizedClose ?? 0;

    // Priority: Consolidation / Dip-Buy for Swing (best entry setup)
    if (
      ms === 'Consolidation / Dip-Buy' &&
      (ts === 'Quality Trend Entry' || ts === 'Confirmed Constructive') &&
      rsi >= 40 &&
      rsi <= 55 &&
      sma50 > 0 &&
      close > sma50 &&
      ema10 > ema20 &&
      closeLocation >= 0.5
    )
      return 'Buy Pullback Trade / Starter Only';

    // Quality Trend Entry + Uptrend: stricter RSI gates for Swing
    if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
      if (rsi >= 50 && rsi <= 60 && closeLocation >= 0.5) return 'Buy Trade / Starter Only';
      if (rsi > 60 && rsi < 65) return 'Watch / Starter Only';
      if (rsi >= 65) return 'No Chase / Profit Watch';
    }

    if (ms === 'Active Buy Trigger') return 'Buy Trade / Starter Only';
    if (ms === 'Bullish Shift') return 'Starter Buy Watch';
    if (ms === 'Consolidation / Dip-Buy') return 'Buy Pullback Trade / Starter Only';
    if (ts === 'Cooling') return 'No Entry / Wait';
    if (ms === 'Breakdown') return 'Avoid / Wait';
    return ba;
  }

  private speculativeWatchlistAction(ts: TrendSetup, ms: MomentumShift, ba: BaseAction): string {
    if (ms === 'Active Buy Trigger') return 'Small Spec Buy Candidate';
    if ((ts === 'Confirmed Constructive' || ts === 'Quality Trend Entry') && ms === 'Uptrend')
      return 'Watch / Small Entry OK';
    if (ms === 'Bullish Shift') return 'Spec Starter Watch';
    if (ms === 'Consolidation / Dip-Buy') return 'Small Add Watch';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'No Chase / Trim Watch';
    if (ts === 'Cooling') return 'Watch / No Add';
    if (ms === 'Breakdown') return 'Wait / Thesis Review';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Avoid / No Add';
    if (ms === 'Active Sell Trigger') return 'Avoid / Profit-Take Watch';
    return ba;
  }

  private optionsWatchlistAction(ts: TrendSetup, ms: MomentumShift, _ba: BaseAction): string {
    if (ms === 'Active Buy Trigger') return 'Call Entry / Buy Trigger';
    if (ms === 'Active Sell Trigger') return 'Put Entry / Sell Trigger';
    if (ms === 'Bullish Shift') return 'Call Watch / Wait for Confirmation';
    if (ms === 'Bearish Shift') return 'Put Watch / Entry OK';
    if (ms === 'Warning — Overbought Run') return 'Put Watch / Extended';
    if (ms === 'Uptrend') return 'Call Watch / No Chase';
    return 'Call Watch / Entry OK';
  }

  private portfolioFinalAction(
    dec: DecisionResult,
    role: InvestmentRole,
    isOwned: boolean,
    r?: RsiScanResult,
  ): string {
    if (!isOwned) return this.watchlistFinalAction(dec, role, r);
    const { trendSetup: ts, momentumShift: ms, baseAction: ba } = dec;
    switch (role) {
      case 'Core':
        return this.corePortfolioAction(ts, ms, r);
      case 'Strategic':
        return this.strategicPortfolioAction(ts, ms, r);
      case 'Strategic-Income':
        return this.strategicIncomePortfolioAction(ts, ms);
      case 'Swing':
        return this.swingPortfolioAction(ts, ms, r);
      case 'Options':
        return this.optionsPortfolioAction(ts, ms);
      case 'Speculative':
        return this.speculativePortfolioAction(ts, ms);
      default:
        return ba;
    }
  }

  private corePortfolioAction(ts: TrendSetup, ms: MomentumShift, r?: RsiScanResult): string {
    const rsi = r?.rsi ?? 0;
    if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
      if (rsi >= 50 && rsi <= 64.99) return 'Hold / Add If Underweight';
      if (rsi >= 65 && rsi < 70) return 'Hold / No Chase / Profit Watch';
      if (rsi >= 70) return 'No Chase / Extended / Profit Watch';
    }
    if (ts === 'Confirmed Constructive' && ms === 'Uptrend') return 'Hold / Add If Underweight';
    if (ms === 'Consolidation / Dip-Buy') return 'Hold / Add on Pullback';
    if (ms === 'Active Buy Trigger') return 'Add to Position';
    if (ms === 'Bullish Shift') return 'Hold / Watch for Add';
    if (ts === 'Cooling') return 'Hold / No New Buy';
    if (ts === 'Technical Caution' || ms === 'Breakdown' || ms === 'Active Sell Trigger')
      return 'Hold / Review';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Hold / Risk Review';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'Hold / Overbought Caution — No Add';
    if (ms === 'Uptrend') return 'Hold / No Chase';
    return 'Hold';
  }

  private strategicPortfolioAction(ts: TrendSetup, ms: MomentumShift, r?: RsiScanResult): string {
    const rsi = r?.rsi ?? 0;
    if (ts === 'Quality Trend Entry' && ms === 'Uptrend') {
      if (rsi >= 50 && rsi <= 64.99) return 'Hold / No Chase';
      if (rsi >= 65 && rsi < 70) return 'Hold / No Chase / Profit Watch';
      if (rsi >= 70) return 'No Chase / Extended / Profit Watch';
    }
    if (ts === 'Confirmed Constructive' && ms === 'Uptrend') return 'Hold / No Chase';
    if (ms === 'Active Buy Trigger') return 'Add / Staged Entry';
    if (ms === 'Consolidation / Dip-Buy') return 'Add on Pullback';
    if (ms === 'Bullish Shift') return 'Hold / Watch for Add';
    if (ts === 'Cooling') return 'Hold / No Add';
    if (ts === 'Technical Caution' || ms === 'Breakdown') return 'Hold / Technical Caution';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Hold / Risk Review';
    if (ms === 'Active Sell Trigger') return 'Trim / Review';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'Hold / Overbought Caution — No Add';
    if (ms === 'Uptrend') return 'Hold / No Chase';
    return 'Hold';
  }

  // No "Quality Trend Entry" branch: that trend setup is never produced for this role.
  private strategicIncomePortfolioAction(ts: TrendSetup, ms: MomentumShift): string {
    if (ts === 'Confirmed Constructive' && ms === 'Uptrend') return 'Hold / No Chase';
    if (ms === 'Active Buy Trigger') return 'Add / Staged Entry';
    if (ms === 'Consolidation / Dip-Buy') return 'Add on Pullback';
    if (ms === 'Bullish Shift') return 'Hold / Watch for Add';
    if (ts === 'Cooling') return 'Hold / No Add';
    if (ms === 'Active Sell Trigger') return 'Hold / Review';
    if (ts === 'Technical Caution' || ms === 'Breakdown') return 'Hold / Technical Caution';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Hold / Risk Review';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'Hold / Overbought Caution — No Add';
    if (ms === 'Uptrend') return 'Hold / No Chase';
    return 'Hold';
  }

  private swingPortfolioAction(ts: TrendSetup, ms: MomentumShift, r?: RsiScanResult): string {
    const rsi = r?.rsi ?? 0;
    if (ms === 'Active Buy Trigger') return 'Add to Trade';
    if (ms === 'Active Sell Trigger') return 'Exit / Take Profit';
    if (ms === 'Bullish Shift') return 'Hold Swing / Watch';
    if (ms === 'Bearish Shift') return 'Trim / Exit Watch';
    if ((ts === 'Confirmed Constructive' || ts === 'Quality Trend Entry') && ms === 'Uptrend') {
      if (rsi >= 65) return 'No Chase / Profit Watch';
      if (rsi > 60) return 'Hold / Trail Stop';
      return 'Hold / Trail Stop';
    }
    if (ms === 'Consolidation / Dip-Buy') return 'Hold / Trail Stop';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'Hold / Trail Stop — No Add';
    if (ts === 'Cooling' || ms === 'Breakdown') return 'Exit / Cut Loss';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Cut Loss / Exit';
    if (ms === 'Uptrend') return 'Hold / Trail Stop';
    return 'Hold Swing';
  }

  private speculativePortfolioAction(ts: TrendSetup, ms: MomentumShift): string {
    if (ms === 'Active Buy Trigger') return 'Small Add';
    if (ms === 'Active Sell Trigger') return 'Take Profit / Exit';
    if (ms === 'Bullish Shift') return 'Hold Spec / Watch';
    if ((ts === 'Confirmed Constructive' || ts === 'Quality Trend Entry') && ms === 'Uptrend')
      return 'Hold Spec / Trail Stop';
    if (ts === 'Constructive Extended' || ms === 'Warning — Overbought Run')
      return 'Hold Spec / Trail Stop — No Add';
    if (ts === 'Cooling' || ms === 'Breakdown') return 'Cut Loss / Thesis Review';
    if (ts === 'Waterfall / Falling Knife' || ms === 'Warning') return 'Cut Loss / Exit';
    if (ms === 'Uptrend') return 'Hold Spec / Trail Stop';
    return 'Hold Spec';
  }

  private optionsPortfolioAction(ts: TrendSetup, ms: MomentumShift): string {
    if (ms === 'Active Sell Trigger') return 'Close / Take Profit';
    if (ms === 'Bearish Shift') return 'Close / Watch for Reversal';
    if (ms === 'Active Buy Trigger') return 'Roll / Extend';
    if (ms === 'Warning — Overbought Run') return 'Trail / Protect Gains';
    if (ms === 'Uptrend') return 'Hold / Trail Stop';
    if (ts === 'Cooling' || ms === 'Breakdown') return 'Close / Protect';
    return 'Hold Option';
  }

  private watchlistHover(dec: DecisionResult, _role: InvestmentRole): string {
    const { trendSetup: ts, momentumShift: ms } = dec;
    if (ts === 'Quality Trend Entry')
      return 'High-quality candidate in healthy uptrend with constructive RSI. Suitable for staged Core/Strategic entry.';
    if (ts === 'Waterfall / Falling Knife')
      return 'Deeply oversold with selling still active. RSI below signal. Do NOT enter.';
    if (ms === 'Active Buy Trigger')
      return 'Buyers confirmed: top-half candle close from oversold with volume or MACD improvement. High-probability entry.';
    if (ms === 'Active Sell Trigger')
      return 'Distribution confirmed: bottom-half candle close from overbought with volume or MACD weakening.';
    if (ms === 'Warning — Overbought Run')
      return 'RSI elevated but candle has NOT confirmed a bearish reversal. Extended — do not chase.';
    if (ms === 'Consolidation / Dip-Buy')
      return 'Price near 20-day SMA with controlled RSI and elevated volume. Institutional dip-buy zone.';
    if (ms === 'Breakdown')
      return 'Price broke below EMA9 with RSI fading. Defensive risk triggered.';
    if (ms === 'Uptrend') return 'Trend healthy. Hold existing, no new chase.';
    return dec.trendSetupReason;
  }

  private portfolioHover(
    dec: DecisionResult,
    role: InvestmentRole,
    isOwned: boolean,
    context?: PortfolioItemContext,
  ): string {
    const { trendSetup: ts, momentumShift: ms } = dec;
    if (!isOwned) return this.watchlistHover(dec, role);
    // TFSA profit-take rule fires first when triggered
    if (context && this.tfsaProfitTakeTriggered({} as any, context))
      return 'TFSA account with ≥20% gain, ≤6 month hold, RSI≥65 and price at/above analyst target. Consider taking partial profits — do not chase further.';
    if ((ts === 'Confirmed Constructive' || ts === 'Quality Trend Entry') && ms === 'Uptrend') {
      if (role === 'Core')
        return 'Core holding is technically healthy. Continue holding. Add only if under target weight.';
      if (role === 'Strategic')
        return 'Strategic holding in healthy trend. Hold — no chasing additional shares.';
    }
    if (ms === 'Warning — Overbought Run')
      return 'Trend extended but no bearish reversal confirmed. Maintain position, do not add.';
    if (ts === 'Technical Caution' || ms === 'Breakdown') {
      if (role === 'Core')
        return 'Core holding has short-term technical weakness. Review thesis/size. Do NOT sell based solely on momentum.';
      return `${role} holding shows technical weakness. Review thesis and position size.`;
    }
    if (ms === 'Active Sell Trigger' && (role === 'Core' || role === 'Strategic'))
      return 'Technical pressure building. Stop new buying and review stop-loss levels.';
    if (ms === 'Uptrend')
      return 'Holding in constructive uptrend. Continue with appropriate stop discipline.';
    return dec.trendSetupReason;
  }

  trendSetupClass(ts: TrendSetup): string {
    switch (ts) {
      case 'Waterfall / Falling Knife':
        return 'ts-waterfall';
      case 'Oversold Reversal Watch':
        return 'ts-reversal';
      case 'Constructive Extended':
        return 'ts-extended';
      case 'Quality Trend Entry':
        return 'ts-quality';
      case 'Confirmed Constructive':
        return 'ts-constructive';
      case 'Early Reversal':
        return 'ts-early-reversal';
      case 'Cooling':
        return 'ts-cooling';
      case 'Technical Caution':
        return 'ts-caution';
      case 'Overbought-Weak':
        return 'ts-ob-weak';
      case 'Overbought-Resetting':
        return 'ts-ob-resetting';
      case 'Reclaim':
        return 'ts-reclaim';
      default:
        return 'ts-neutral';
    }
  }

  momentumShiftClass(ms: MomentumShift): string {
    switch (ms) {
      case 'Active Buy Trigger':
        return 'ms-confirmed-buy';
      case 'Active Sell Trigger':
        return 'ms-confirmed-sell';
      case 'Bullish Shift':
        return 'ms-bullish';
      case 'Bearish Shift':
        return 'ms-bearish';
      case 'Warning':
        return 'ms-warning';
      case 'Warning — Overbought Run':
        return 'ms-warning';
      case 'Breakdown':
        return 'ms-breakdown';
      case 'Consolidation / Dip-Buy':
        return 'ms-consolidation';
      case 'Uptrend':
        return 'ms-uptrend';
      case 'Neutral / Weakening':
        return 'ms-neutral-weak';
      default:
        return 'ms-neutral';
    }
  }

  baseActionClass(ba: BaseAction): string {
    switch (ba) {
      case 'Confirmed Buy Signal':
        return 'ma-confirmed-buy';
      case 'Confirmed Sell Signal':
        return 'ma-confirmed-sell';
      case 'Early Buy Watch':
        return 'ma-early-warning';
      case 'Early Sell Watch':
        return 'ma-early-warning';
      case 'Watch / Do Not Chase':
        return 'ma-hold';
      case 'Avoid / Wait':
        return 'ma-avoid';
      case 'Reduce / Review':
        return 'ma-reduce';
      case 'Buy / Accumulate':
        return 'ma-accumulate';
      case 'Hold Longs':
        return 'ma-hold';
      default:
        return 'ma-standby';
    }
  }

  private finalActionClass(action: string): string {
    const a = action.toLowerCase();
    if (a.includes('stand by') && a.includes('no add')) return 'ma-standby-no-add';
    if (a.startsWith('hold') && a.includes('no add')) return 'ma-hold';
    // TFSA profit-taking rule gets its own amber class
    if (a.includes('partial profit') || a.includes('profit watch') || a.includes('protect gain'))
      return 'ma-tfsa-profit';
    // Profit-taking trim/sell actions → orange/amber
    if (
      a.includes('trim') ||
      a.includes('sell 50%') ||
      a.includes('sell majority') ||
      a.includes('keep runner') ||
      a.includes('keep small runner') ||
      a.includes('hold runner') ||
      a.includes('trail remainder') ||
      a.includes('no add / trail stop')
    )
      return 'ma-reduce';
    // Avoid/caution/review/wait — check BEFORE generic 'buy' to prevent "avoid new buy" mapping to green
    if (a.includes('avoid') || a.includes('caution') || a.includes('review') || a.includes('wait'))
      return 'ma-avoid';
    if (
      a.includes('buy') ||
      a.includes('accumulate') ||
      a.includes('add') ||
      a.includes('starter') ||
      a.includes('call entry')
    )
      return 'ma-confirmed-buy';
    if (a.includes('sell') || a.includes('exit') || a.includes('cut') || a.includes('put entry'))
      return 'ma-confirmed-sell';
    if (a.includes('hold') || a.includes('no chase') || a.includes('watch')) return 'ma-hold';
    if (a.includes('reduce') || a.includes('trail') || a.includes('protect')) return 'ma-reduce';
    return 'ma-standby';
  }

  /**
   * Maps a Portfolio finalActionClass bucket to Action Center's severity/priority vocabulary,
   * so a synced Final Action renders with the same badge styling and urgency as backend rows.
   */
  actionCenterClassification(finalActionClass: string): {
    severity: 'buy' | 'trim' | 'hold' | 'wait';
    priority: 'REQUIRED' | 'DEVELOPING' | 'INFORMATIONAL';
  } {
    switch (finalActionClass) {
      case 'ma-tfsa-profit':
      case 'ma-reduce':
      case 'ma-confirmed-sell':
        return { severity: 'trim', priority: 'REQUIRED' };
      case 'ma-avoid':
        return { severity: 'wait', priority: 'DEVELOPING' };
      case 'ma-confirmed-buy':
        return { severity: 'buy', priority: 'DEVELOPING' };
      default:
        return { severity: 'hold', priority: 'INFORMATIONAL' };
    }
  }
}
