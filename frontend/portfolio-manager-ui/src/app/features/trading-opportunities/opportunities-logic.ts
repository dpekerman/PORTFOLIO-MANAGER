// PM-029 Trading Opportunities — pure view logic (no Angular, no state). Thresholds always come from the published
// backend config; nothing here hard-codes a score boundary or a prototype value.
import {
  IntradayStatus,
  OpportunityCandidate,
  OpportunityConfig,
  OpportunityFit,
  OpportunityRow,
  OpportunityScoreSummary,
  OpportunitySectorHeat,
  ScorePerspective,
  SetupQuality,
} from '../../core/models/opportunities.models';
import { FinalActionResult, SharedTechnicalFacts, StockQuote } from '../../core/models/portfolio.models';
import { rsiDivergenceLabel } from '../../core/models/rsi-divergence.models';
import {
  OpportunitySort,
  OpportunityView,
  ScoreFilter,
} from '../../core/store/opportunities.store';
import {
  ExportCell,
  torontoDateString,
  TxExportColumn,
  TxExportKind,
} from '../transactions/transactions-logic';

export interface ManualRValues {
  entry: number | null;
  stop: number | null;
  target: number | null;
}

export const EMPTY_MANUAL_R: ManualRValues = { entry: null, stop: null, target: null };

export function manualRScenarioKey(symbol: string, perspective: ScorePerspective): string {
  return `${perspective}:${symbol}`;
}

export function manualRewardRisk(values: ManualRValues | null | undefined): number | null {
  if (!values) return null;
  const { entry, stop, target } = values;
  if (
    entry === null ||
    stop === null ||
    target === null ||
    !Number.isFinite(entry) ||
    !Number.isFinite(stop) ||
    !Number.isFinite(target) ||
    entry <= 0 ||
    stop <= 0 ||
    target <= entry ||
    entry <= stop
  ) {
    return null;
  }
  const ratio = (target - entry) / (entry - stop);
  return Number.isFinite(ratio) ? ratio : null;
}

// ── Scores ──────────────────────────────────────────────────────────────────

export function activeScore(
  row: OpportunityRow,
  perspective: ScorePerspective,
): OpportunityScoreSummary {
  return perspective === 'Swing' ? row.swing : row.strategic;
}

/** Unscorable = no headline score (Insufficient / Unavailable). Distinct from Weak, which is a real low score. */
export function isUnscorable(s: OpportunityScoreSummary): boolean {
  return s.score === null;
}

export function isWeak(s: OpportunityScoreSummary): boolean {
  return s.score !== null && s.band === 'Weak';
}

export function heatClass(s: OpportunityScoreSummary): string {
  const band = s.score === null ? 'none' : s.band.toLowerCase();
  return `heat-fill heat--${band}${s.status === 'Provisional' && s.score !== null ? ' heat--provisional' : ''}`;
}

export function scoreText(s: OpportunityScoreSummary): string {
  if (s.status === 'NotEvaluated') return 'Not evaluated';
  return s.score === null ? 'N/A' : String(s.score);
}

export function scoreAriaLabel(perspective: ScorePerspective, s: OpportunityScoreSummary): string {
  if (s.status === 'NotEvaluated') return `${perspective}: Not evaluated — ETF scoring deferred`;
  if (s.score === null) {
    const reason = s.reasonCodes.length ? `: ${reasonLabel(s.reasonCodes[0])}` : '';
    return `${perspective} score not available (${s.status}${reason})`;
  }
  const provisional =
    s.status === 'Provisional' ? `, provisional, ${s.completenessPct}% complete` : '';
  return `${perspective} score ${s.score} of 100, ${s.band}${provisional}`;
}

/** Owner-requested "Strong" cut-off, a stricter tier above the published Attractive threshold. */
export const STRONG_SCORE_MIN = 80;

export function minScoreFor(filter: ScoreFilter, config: OpportunityConfig | null): number | null {
  if (!config) return null;
  if (filter === 'strong') return Math.max(STRONG_SCORE_MIN, config.attractiveMin);
  if (filter === 'attractive') return config.attractiveMin;
  if (filter === 'moderate') return config.moderateMin;
  return null;
}

// ── Unscorable reasons (C2 exclusion summary) ───────────────────────────────

export type ReasonCategory = 'identity' | 'stale' | 'setup' | 'missing' | 'other';

export const REASON_CATEGORY_LABELS: Record<ReasonCategory, string> = {
  identity: 'identity unresolved',
  stale: 'stale evidence',
  setup: 'no valid setup',
  missing: 'missing essential evidence',
  other: 'other',
};

const SETUP_CODES = new Set([
  'NoValidStop',
  'DynamicStopMissing',
  'StructuralStopUnavailable',
  'StopAtOrAboveEntry',
  'StopOutsideVolatilityBand',
  'NoStructuralTarget',
  'NoEntryPrice',
]);
const STALE_CODES = new Set(['StaleScan', 'FundamentalsStale']);
const REASON_PRIORITY = [
  'IdentityUnresolved',
  'StaleScan',
  'FundamentalsStale',
  'DynamicStopMissing',
  'StopAtOrAboveEntry',
  'StopOutsideVolatilityBand',
  'NoValidStop',
  'NoStructuralTarget',
  'NoEntryPrice',
  'NoScan',
  'LowCompleteness',
];
const REASON_CATEGORIES: readonly ReasonCategory[] = [
  'identity',
  'stale',
  'setup',
  'missing',
  'other',
];

const REASON_LABELS: Record<string, string> = {
  EtfScoringDeferred: 'Not evaluated — ETF scoring deferred (PM-036)',
  SetupPolicyApprovalRequired: 'Advisory classification policy awaits owner approval',
  ConfirmedSupportUnavailable: 'Confirmed nearby support is unavailable',
  ConfirmedResistanceUnavailable: 'Confirmed nearby resistance is unavailable',
  StructuralHistoryUnavailable: 'Complete session-aligned OHLC history is unavailable',
  StructuralSessionGap: 'Structural history has missing exchange sessions',
  SetupTimestampUnverified: 'Setup evidence timestamp is not verified',
  SetupCurrencyUnverified: 'Structural price-basis currency is unverified',
  OriginalOhlcUnverified:
    'Original OHLC observations are not verified; reconstructed values are excluded',
  StructuralCurrencyMismatch: 'Chart and setup price currencies do not match',
  MarketSetupUnavailable: 'A market-derived entry, stop and target are required',
  NoValidStop: 'No valid stop',
  DynamicStopMissing: 'No active signal stop (none is invented)',
  StructuralStopUnavailable: 'No confirmed, unbroken swing low is available as a structural stop',
  StopAtOrAboveEntry: 'Signal stop at or above entry',
  StopOutsideVolatilityBand: 'Stop outside volatility band',
  NoStructuralTarget: 'No structural target',
  NoEntryPrice: 'No entry price',
  StaleScan: 'Stale technical scan',
  ExpectedSessionMismatch: 'Expected exchange session is no longer current',
  InvalidAnalysisPrice: 'Analysis price is not positive',
  InvalidScanTimestamp: 'Scan timestamp is missing',
  ScanTimestampInFuture: 'Scan timestamp is after the evaluation time',
  ScanBeforeSessionClose: 'Scan timestamp predates the exchange session close',
  InvalidRsi: 'RSI is outside the 0–100 range',
  InvalidRsiSignal: 'RSI signal is outside the 0–100 range',
  InvalidMovingAverage: 'Moving average is negative',
  InvalidSma200: 'SMA200 is invalid',
  InvalidEma20: 'EMA20 is invalid',
  InvalidVolume: 'Volume is negative',
  InvalidVolumeRatio: 'Volume ratio is negative',
  InvalidChangePercent: 'Daily change is outside the valid price range',
  InvalidAtr: 'ATR is negative',
  MovingAveragesUnavailable: 'Required moving averages are unavailable',
  Sma200Unavailable: 'SMA200 data is unavailable',
  Ema20Unavailable: 'EMA20 data is unavailable',
  RsiSignalUnavailable: 'RSI signal is unavailable',
  VolumeUnavailable: 'Volume data is unavailable',
  AtrUnavailable: 'ATR data is unavailable',
  FibUnavailable: 'Fibonacci zone is unavailable',
  NoScan: 'No technical scan',
  LowCompleteness: 'Low evidence completeness',
  IdentityUnresolved: 'Identity unresolved',
  EvaluationFailed: 'Evaluation failed',
  FundamentalsStale: 'Fundamentals stale',
  FundamentalsMissing: 'Fundamentals missing',
  FundamentalsLegacy: 'Fundamentals lack availability data',
  FundamentalsInsufficientFactors: 'Too few fundamental factors',
  PiotroskiInsufficientSignals: 'Too few proxy-based fundamental health indicators',
};

const SECTOR_HEAT_REASON_LABELS: Record<string, string> = {
  Unmapped: 'Sector benchmark is not mapped',
  Stale: 'Sector benchmark data is stale',
  InsufficientObservations: 'Insufficient sector-relative observations',
  CurrencyMismatch: 'Sector benchmark currency does not match the security',
  PossibleCorporateAction: 'Possible corporate action affects the sector comparison',
  Unclassified: 'Sector-relative evidence could not be classified',
};

export function reasonLabel(code: string): string {
  if (code.startsWith('MissingEssential:'))
    return `Missing essential component ${code.substring('MissingEssential:'.length)}`;
  if (/^SectorHeat(?:20D|60D)?:/.test(code)) {
    const status = code.substring(code.indexOf(':') + 1);
    return SECTOR_HEAT_REASON_LABELS[status] ?? `Sector-relative evidence unavailable (${status})`;
  }
  return REASON_LABELS[code] ?? code;
}

const FIT_REASON_LABELS: Record<string, string> = {
  AllocationUnverifiable: 'Allocation cannot be verified',
  ExposureUnavailable: 'Exposure unavailable',
  PositionAtLimit: 'Position at its limit',
  PositionNearLimit: 'Position near its limit',
  NoPositionLimit: 'No position limit configured',
  RolePolicyAmbiguous: 'Role policy ambiguous',
  SectorOverTarget: 'Sector over target',
  SectorAboveTarget: 'Sector above target',
  SectorUnknown: 'Sector unknown',
  SectorNoTarget: 'No sector target',
  SectorExposureUnavailable: 'Sector exposure unavailable',
};

export function fitReasonLabel(code: string): string {
  return FIT_REASON_LABELS[code] ?? code;
}

/** One category per unscorable row so the summary counts add up: identity > stale > setup > missing > other. */
export function reasonCategory(codes: readonly string[]): ReasonCategory {
  if (codes.includes('IdentityUnresolved')) return 'identity';
  if (codes.some((c) => STALE_CODES.has(c))) return 'stale';
  if (codes.some((c) => SETUP_CODES.has(c))) return 'setup';
  if (codes.length > 0) return 'missing';
  return 'other';
}

/** Chooses one most-specific primary exclusion reason so the summary counts remain mutually exclusive. */
export function primaryReasonCode(codes: readonly string[]): string {
  for (const reason of REASON_PRIORITY) {
    if (codes.includes(reason)) return reason;
  }
  return codes[0] ?? 'other';
}

function matchesReasonFilter(codes: readonly string[], filter: string): boolean {
  return REASON_CATEGORIES.includes(filter as ReasonCategory)
    ? reasonCategory(codes) === filter
    : primaryReasonCode(codes) === filter;
}

// ── #29 Intraday execution status ───────────────────────────────────────────
// Read-only overlay: compares the latest refreshed listing price with the levels already stored in the EOD snapshot. It never
// re-runs Final Action, never creates a recommendation and never invents a missing level.

/** Latest successfully refreshed listing quote (already fetched by the app refresh; no extra market-data call). */
export interface IntradayQuote {
  price: number;
  /** When the app fetched the quote. Proves nothing about the price itself. */
  fetchedAtMs: number | null;
  /** The provider's own price time (regularMarketTime): the only evidence of how old the price is. */
  priceTimeMs: number | null;
  currency: string | null;
  /** Provider market state (REGULAR | PRE | POST | CLOSED …), which follows the exchange calendar and holidays. */
  marketState: string | null;
}

export type IntradayQuotes = ReadonlyMap<string, IntradayQuote>;

/**
 * Live technical facts already computed for the symbol (shared technical facts + the backend Final Action's technical
 * classifications). The Final Action label itself is deliberately not carried: it is role-specific to the Watchlist.
 */
export interface IntradayLiveEvidence {
  trendSetup: string | null;
  momentumShift: string | null;
  momentumState: string | null;
  gapStatus: string | null;
  maStructure: string | null;
  buyScore: number | null;
  keyLevelRole: string | null;
  keyLevelState: string | null;
  hasHardStructuralNegative: boolean;
  evidenceHealth: FinalActionResult['evidenceHealth'];
  analysisTicker: string | null;
  analysisCurrency: string | null;
}

export type IntradayLiveEvidenceMap = ReadonlyMap<string, IntradayLiveEvidence>;

export interface IntradayContext {
  quotes: IntradayQuotes;
  nowMs: number;
  live: IntradayLiveEvidenceMap;
}

/**
 * Compatibility baseline carried over from the #29 Intraday Status implementation (docs/p1-29-intraday-status-correction-2026-12-02.md:
 * "stale quote (>30 min) shows Unverified"). It is not a separately approved investment threshold; it now applies to the provider
 * price time, and only during the regular session.
 */
export const QUOTE_MAX_AGE_MS = 30 * 60 * 1000;
/** Same minimum Buy Score the Final Action engine requires for any entry decision. */
const ENTRY_MIN_BUY_SCORE = 4;
export const NO_INTRADAY: IntradayContext = { quotes: new Map(), nowMs: 0, live: new Map() };

export interface IntradayResult {
  status: IntradayStatus;
  /** Price-free explanation; numbers travel in the fields below so demo mode can mask them. */
  reason: string;
  price: number | null;
  currency: string | null;
  quoteAtMs: number | null;
  level: number | null;
  levelLabel: string | null;
  distanceAtr: number | null;
  evaluationSession: string | null;
  eodAction: string | null;
}

const INTRADAY_RANK: Record<IntradayStatus, number> = {
  'Entry Intact': 1,
  Degraded: 2,
  Blocked: 3,
  Unverified: 4,
  'N/A': 5,
};

/** EOD evidence problems that make the stored levels unsafe to compare against a live price. */
const UNVERIFIED_EOD_CODES = new Set([
  'NoScan',
  'StaleScan',
  'SetupTimestampUnverified',
  'SetupCurrencyUnverified',
  'StructuralHistoryUnavailable',
  'StructuralCurrencyMismatch',
  'OriginalOhlcUnverified',
]);

function positiveOrNull(value: number | null | undefined): number | null {
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? value : null;
}

function secondsToMs(value: number | null | undefined): number | null {
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? value * 1000 : null;
}

export function intradayQuoteFrom(quote: StockQuote | null | undefined): IntradayQuote | null {
  const price = positiveOrNull(quote?.currentPrice);
  if (!quote || price === null) return null;
  return {
    price,
    fetchedAtMs: secondsToMs(quote.timestamp),
    priceTimeMs: secondsToMs(quote.sourcePriceTimestamp),
    currency: quote.currency?.trim().toUpperCase() || null,
    marketState: quote.marketState?.trim().toUpperCase() || null,
  };
}

/** Keeps the most recently fetched quote per symbol across the portfolio and watchlist summaries. */
export function buildIntradayQuotes(
  summaries: readonly { item: { symbol: string }; quote: StockQuote | null }[],
): IntradayQuotes {
  const quotes = new Map<string, IntradayQuote>();
  for (const summary of summaries) {
    const quote = intradayQuoteFrom(summary.quote);
    if (!quote) continue;
    const key = summary.item.symbol.toUpperCase();
    const existing = quotes.get(key);
    if (!existing || (quote.fetchedAtMs ?? 0) > (existing.fetchedAtMs ?? 0)) quotes.set(key, quote);
  }
  return quotes;
}

/** Joins the symbol's live technical facts with the technical classifications of its backend Final Action result. */
export function buildIntradayEvidence(
  summaries: readonly {
    item: { symbol: string };
    technicalFacts?: SharedTechnicalFacts | null;
  }[],
  decisions: ReadonlyMap<string, FinalActionResult>,
): IntradayLiveEvidenceMap {
  const evidence = new Map<string, IntradayLiveEvidence>();
  for (const summary of summaries) {
    const key = summary.item.symbol.toUpperCase();
    if (evidence.has(key)) continue;
    const facts = summary.technicalFacts ?? null;
    const decision = decisions.get(key) ?? null;
    if (!facts && !decision) continue;
    const structure = facts?.priceStructure ?? null;
    evidence.set(key, {
      trendSetup: decision?.trendSetup || null,
      momentumShift: decision?.momentumShift || null,
      momentumState: facts?.momentumState ?? null,
      gapStatus: decision?.gapStatus || null,
      maStructure: facts?.maStructure ?? null,
      buyScore: facts?.buyScore ?? decision?.diagnostics?.buyScore ?? null,
      keyLevelRole: structure?.keyLevelRole ?? null,
      keyLevelState: structure?.keyLevelState ?? null,
      hasHardStructuralNegative: decision?.hasHardStructuralNegative === true,
      evidenceHealth: decision?.evidenceHealth ?? null,
      analysisTicker: facts?.analysisTicker ?? decision?.analysisTicker ?? null,
      analysisCurrency: facts?.analysisCurrency ?? decision?.analysisCurrency ?? null,
    });
  }
  return evidence;
}

const MOMENTUM_WEAK = ['Declining', 'Warning', 'Breakdown', 'Active Sell Trigger', 'Bearish Shift'];
const RESISTANCE_STATES = ['RESISTANCE_TEST', 'APPROACHING_RESISTANCE', 'BREAKOUT_WATCH'];

/** Whether the live evidence is complete enough to judge the entry; null when it is. */
function liveEvidenceGap(live: IntradayLiveEvidence | null): string | null {
  if (!live) return 'No live technical evidence is available for this symbol.';
  if (live.evidenceHealth && live.evidenceHealth !== 'Fresh')
    return `Live technical evidence is ${live.evidenceHealth.toLowerCase()}.`;
  if (!live.trendSetup || !live.momentumShift || !live.gapStatus)
    return 'Live trend, momentum or gap evidence is unavailable.';
  if (live.buyScore === null) return 'The live Buy Score is unavailable.';
  return null;
}

/**
 * Technical reasons (the same facts the live Final Action rules use) why yesterday's entry is no longer attractive.
 * Never produces an action; it only explains a downgrade.
 */
function liveWarnings(live: IntradayLiveEvidence): string[] {
  const warnings: string[] = [];
  const momentum = live.momentumState ?? live.momentumShift ?? '';
  if (live.hasHardStructuralNegative) warnings.push('active structural damage');
  if (live.trendSetup === 'Constructive Extended' || live.momentumShift === 'Warning — Overbought Run')
    warnings.push('price is extended (chase risk)');
  else if (live.gapStatus === 'Gap Up - Strong' || live.gapStatus === 'Gap Up - Weak')
    warnings.push('price gapped up and is holding (chase risk)');
  if (live.gapStatus === 'Gap Up - Failed') warnings.push('the gap-up failed');
  if (live.keyLevelRole === 'RESISTANCE' && RESISTANCE_STATES.includes(live.keyLevelState ?? ''))
    warnings.push('price is at active resistance without a confirmed breakout');
  if (MOMENTUM_WEAK.some((s) => momentum.includes(s))) warnings.push(`momentum is ${momentum}`);
  if (live.maStructure === '200 > 50 > P') warnings.push('the moving-average stack is severely bearish');
  if (live.buyScore !== null && live.buyScore < ENTRY_MIN_BUY_SCORE)
    warnings.push(`the live Buy Score is ${live.buyScore}/5, below the ${ENTRY_MIN_BUY_SCORE}/5 an entry needs`);
  return warnings;
}

/**
 * Intraday status of the EOD entry recommendation for one role. N/A unless the EOD Candidate Action is an entry.
 * Precedence: Blocked (verified stop, support or Fibonacci swing low breached) → Unverified (quote, level, currency or live
 * evidence cannot be verified) → Degraded (live technical warning) → Entry Intact. Never an order approval, and it never
 * changes the EOD Candidate Action.
 */
export function evaluateIntraday(
  row: OpportunityRow,
  perspective: ScorePerspective,
  ctx: IntradayContext,
): IntradayResult {
  const quote = ctx.quotes.get(row.symbol.toUpperCase()) ?? null;
  const base: IntradayResult = {
    status: 'Unverified',
    reason: '',
    price: quote?.price ?? null,
    currency: quote?.currency ?? row.currency?.toUpperCase() ?? null,
    quoteAtMs: quote?.fetchedAtMs ?? null,
    level: null,
    levelLabel: null,
    distanceAtr: null,
    evaluationSession: row.freshness.dataAsOfDate ?? row.freshness.expectedSession ?? null,
    eodAction: candidateFor(row, perspective)?.label ?? null,
  };
  const done = (
    status: IntradayStatus,
    reason: string,
    extra: Partial<IntradayResult> = {},
  ): IntradayResult => ({ ...base, status, reason, ...extra });

  const candidate = candidateFor(row, perspective);
  if (!candidate) return done('N/A', 'Candidate Action is not evaluated; refresh the analysis.');
  if (candidate.category !== 'Entry')
    return done('N/A', `${candidate.label} is not an entry recommendation.`);

  if (!quote) return done('Unverified', 'No refreshed quote is available for this listing.');
  if (quote.fetchedAtMs === null) return done('Unverified', 'The quote has no refresh timestamp.');
  if (ctx.nowMs - quote.fetchedAtMs > QUOTE_MAX_AGE_MS)
    return done('Unverified', 'The quote is stale (older than 30 minutes).');
  // The app's fetch time cannot show how old the price is; without the provider's price time the price is unverified.
  if (quote.priceTimeMs === null)
    return done('Unverified', 'The provider price time is unavailable, so the price cannot be verified as current.');
  if (quote.marketState !== 'REGULAR')
    return done(
      'Unverified',
      `The market is not in its regular session (${quote.marketState ?? 'state unavailable'}); the latest price is not a live regular-session price.`,
    );
  if (ctx.nowMs - quote.priceTimeMs > QUOTE_MAX_AGE_MS)
    return done('Unverified', 'The provider price is older than 30 minutes (delayed or halted).');
  const priceMs = quote.priceTimeMs;
  if (base.evaluationSession && torontoDateString(new Date(priceMs)) < base.evaluationSession)
    return done('Unverified', 'The quote is older than the EOD evaluation session.');

  const quality = setupQualityFor(row, perspective);
  if (!quality) return done('Unverified', 'EOD setup levels are unavailable.');
  const unverified = quality.reasonCodes.find((code) => UNVERIFIED_EOD_CODES.has(code));
  if (unverified)
    return done('Unverified', `EOD setup evidence is not verified: ${reasonLabel(unverified)}.`);
  const stop = perspective === 'Swing' ? positiveOrNull(quality.proposedStop) : null;
  const support = positiveOrNull(quality.support);
  if (perspective === 'Swing' && stop === null)
    return done('Unverified', 'The EOD stop is missing.');
  if (support === null) return done('Unverified', 'Verified EOD support is missing.');

  const levelCurrency = quality.currency?.toUpperCase() ?? null;
  const quoteCurrency = base.currency;
  if (!levelCurrency || !quoteCurrency)
    return done('Unverified', 'The quote or level currency is not verified.');
  if (levelCurrency !== quoteCurrency) {
    return done(
      'Unverified',
      row.usesUnderlying
        ? `The ${quoteCurrency} listing price cannot be compared with ${levelCurrency} levels of the underlying ${row.analysisTicker ?? 'security'}.`
        : `The quote currency (${quoteCurrency}) differs from the level currency (${levelCurrency}).`,
    );
  }

  const fib = listingFibonacci(row.symbol, row.fibonacciSwing, levelCurrency);
  const price = quote.price;
  const levels = [
    stop === null ? null : { label: 'EOD stop', value: stop, hit: price <= stop },
    { label: 'Verified support', value: support, hit: price < support },
    fib ? { label: 'Fibonacci swing low', value: fib.swingLow, hit: price < fib.swingLow } : null,
  ].filter((l): l is { label: string; value: number; hit: boolean } => l !== null);
  const atr = positiveOrNull(quality.atr);
  const withLevel = (l: { label: string; value: number }): Partial<IntradayResult> => ({
    level: l.value,
    levelLabel: l.label,
    distanceAtr: atr === null ? null : (price - l.value) / atr,
  });
  const breached = levels.find((l) => l.hit);
  if (breached) {
    return done('Blocked', `Price breached the ${breached.label.toLowerCase()}.`, withLevel(breached));
  }
  const nearest = levels.reduce((a, b) => (b.value > a.value ? b : a));

  const live = ctx.live.get(row.symbol.toUpperCase()) ?? null;
  const gap = liveEvidenceGap(live);
  if (gap || !live) return done('Unverified', gap ?? '', withLevel(nearest));
  const basis = row.usesUnderlying
    ? ` (underlying ${live.analysisTicker ?? row.analysisTicker ?? 'security'}${live.analysisCurrency ? `, ${live.analysisCurrency}` : ''})`
    : '';
  const warnings = liveWarnings(live);
  if (warnings.length) {
    return done(
      'Degraded',
      `The EOD entry setup is intact but live technical evidence${basis} no longer supports a new entry: ${warnings.join('; ')}.`,
      withLevel(nearest),
    );
  }
  return done(
    'Entry Intact',
    'No violation of the EOD entry setup and no live technical warning detected. This is not an order approval.',
    withLevel(nearest),
  );
}

export function intradayStatusFor(
  row: OpportunityRow,
  perspective: ScorePerspective,
  ctx?: IntradayContext | null,
): IntradayStatus {
  return evaluateIntraday(row, perspective, ctx ?? NO_INTRADAY).status;
}

const QUOTE_TIME = new Intl.DateTimeFormat('en-CA', {
  timeZone: 'America/Toronto',
  dateStyle: 'medium',
  timeStyle: 'short',
});

export function intradayQuoteTime(ms: number | null): string {
  return ms === null ? 'unavailable' : `${QUOTE_TIME.format(new Date(ms))} ET`;
}

/** Tooltip / details lines. `mask` is the demo-mode value mask so prices are never shown raw. */
export function intradayDetailLines(
  result: IntradayResult,
  mask: (value: number) => number = (value) => value,
): string[] {
  const money = (value: number) => `${result.currency ?? ''} ${mask(value).toFixed(2)}`.trim();
  const lines = [result.reason];
  if (result.eodAction) lines.push(`EOD Candidate Action: ${result.eodAction}`);
  if (result.price !== null) lines.push(`Latest price: ${money(result.price)}`);
  lines.push(`Intraday quote time: ${intradayQuoteTime(result.quoteAtMs)}`);
  if (result.level !== null && result.levelLabel) {
    const atr =
      result.distanceAtr === null ? '' : ` (${result.distanceAtr.toFixed(1)} ATR from price)`;
    lines.push(`${result.levelLabel}: ${money(result.level)}${atr}`);
  }
  lines.push(`EOD evaluation session: ${result.evaluationSession ?? 'unavailable'}`);
  return lines;
}

// ── Filtering ───────────────────────────────────────────────────────────────

export interface OpportunityFilterInput {
  view: OpportunityView;
  search: string;
  reasonFilter: string | null;
  config: OpportunityConfig | null;
  intraday?: IntradayContext | null;
}

/** Candidate Action shown for snapshots stored before #25: never an invented recommendation. */
export const CANDIDATE_NOT_EVALUATED = 'Not evaluated — refresh';
export const HOLDING_NOT_HELD = 'N/A';

/** The Candidate Action of the selected Swing / Strategic tab; null on older snapshots. */
export function candidateFor(
  row: OpportunityRow,
  perspective: ScorePerspective,
): OpportunityCandidate | null {
  const candidates = row.candidateActions;
  if (!candidates) return null;
  return (perspective === 'Strategic' ? candidates.strategic : candidates.swing) ?? null;
}

export function candidateActionLabel(row: OpportunityRow, perspective: ScorePerspective): string {
  return candidateFor(row, perspective)?.label ?? CANDIDATE_NOT_EVALUATED;
}

/** Portfolio Fit for the selected candidate strategy; older snapshots keep their stored Fit. */
export function fitFor(row: OpportunityRow, perspective: ScorePerspective): OpportunityFit {
  return candidateFor(row, perspective)?.fit ?? row.fit;
}

/** Actual portfolio role(s) of the held lots; empty when not held. */
export function heldRoleText(row: OpportunityRow): string {
  return row.roles.join(', ');
}

/** Labels used by the Holding Action filter: N/A when not held, "Multiple" for conflicting account/lot decisions, else the single label. */
export function finalActionFilterLabel(row: OpportunityRow): string {
  if (!row.owned) return HOLDING_NOT_HELD;
  if (row.finalAction.kind === 'Multiple') return 'Multiple';
  return row.finalAction.label ?? 'Not evaluated';
}

/** Non-score filters (search, sector, fit, final action, ownership, source, heat). */
export function passesAttributeFilters(
  row: OpportunityRow,
  view: OpportunityView,
  search: string,
  intraday?: IntradayContext | null,
): boolean {
  const q = search.trim().toLowerCase();
  if (q) {
    const hay = [
      row.symbol,
      row.companyName,
      row.sector ?? '',
      row.industry ?? '',
      row.analysisTicker ?? '',
    ]
      .join(' ')
      .toLowerCase();
    if (!hay.includes(q)) return false;
  }
  if (view.sectors.length && !view.sectors.includes(row.sector ?? 'Unclassified')) return false;
  if (view.industries.length && !view.industries.includes(row.industry ?? 'Unclassified'))
    return false;
  if (view.riskCategories.length && !view.riskCategories.includes(row.risk.category)) return false;
  if (view.accounts.length && !row.accounts.some((account) => view.accounts.includes(account)))
    return false;
  if (
    view.roles.length &&
    ![...row.roles, ...(row.watchlistRole ? [row.watchlistRole] : [])].some((role) =>
      view.roles.includes(role),
    )
  ) {
    return false;
  }
  if (view.freshness === 'current' && row.freshness.isStale) return false;
  if (view.freshness === 'stale' && !row.freshness.isStale) return false;
  if (view.fit.length && !view.fit.includes(fitFor(row, view.perspective).status)) return false;
  if (
    view.candidateActionLabels.length &&
    !view.candidateActionLabels.includes(candidateActionLabel(row, view.perspective))
  )
    return false;
  if (
    view.intradayStatuses?.length &&
    !view.intradayStatuses.includes(intradayStatusFor(row, view.perspective, intraday))
  )
    return false;
  if (
    view.finalActionLabels.length &&
    !view.finalActionLabels.includes(finalActionFilterLabel(row))
  )
    return false;
  if (view.ownership === 'owned' && !row.owned) return false;
  if (view.ownership === 'notOwned' && row.owned) return false;
  if (view.sources.length && !row.sources.some((s) => view.sources.includes(s))) return false;
  if (view.heat.length && !view.heat.includes(row.sectorHeat.direction)) return false;
  if (
    view.setupQuality.length &&
    !view.setupQuality.includes(setupQualityFor(row, view.perspective)?.status ?? 'Unavailable')
  )
    return false;
  return true;
}

export type ScoreGate = 'shown' | 'belowThreshold' | 'notVerified' | 'unscorable';

/** How the score filter treats a row in the active perspective. */
export function scoreGate(row: OpportunityRow, input: OpportunityFilterInput): ScoreGate {
  const s = activeScore(row, input.view.perspective);
  if (isUnscorable(s)) {
    // A score-threshold filter (Strong/Attractive/Moderate) never lists unscored or "Not evaluated" rows.
    const thresholdFilter = ['strong', 'attractive', 'moderate'].includes(input.view.scoreFilter);
    if (thresholdFilter) return 'unscorable';
    return input.view.scoreFilter === 'all' || input.view.showUnavailable ? 'shown' : 'unscorable';
  }
  if (input.view.verifiedOnly && s.status !== 'Verified') return 'notVerified';
  const min = minScoreFor(input.view.scoreFilter, input.config);
  if (min !== null && (s.score ?? 0) < min) return 'belowThreshold';
  return 'shown';
}

export function filterRows(
  rows: readonly OpportunityRow[],
  input: OpportunityFilterInput,
): OpportunityRow[] {
  return rows.filter((row) => {
    if (!passesAttributeFilters(row, input.view, input.search, input.intraday)) return false;
    if (input.reasonFilter) {
      const s = activeScore(row, input.view.perspective);
      return isUnscorable(s) && matchesReasonFilter(s.reasonCodes, input.reasonFilter);
    }
    return scoreGate(row, input) === 'shown';
  });
}

export interface ExclusionSummary {
  total: number;
  shown: number;
  filteredOut: number;
  belowThreshold: number;
  notVerified: number;
  unscorable: number;
  reasons: { category: ReasonCategory; code: string; label: string; count: number }[];
}

/**
 * "Showing n of total · a below threshold · b unscorable: …" — computed from the snapshot, never hard-coded. Rows removed by
 * attribute filters are counted separately so the parts always add up to the total.
 */
export function exclusionSummary(
  rows: readonly OpportunityRow[],
  input: OpportunityFilterInput,
): ExclusionSummary {
  const summary: ExclusionSummary = {
    total: rows.length,
    shown: 0,
    filteredOut: 0,
    belowThreshold: 0,
    notVerified: 0,
    unscorable: 0,
    reasons: [],
  };
  const byReason = new Map<string, number>();
  for (const row of rows) {
    if (!passesAttributeFilters(row, input.view, input.search, input.intraday)) {
      summary.filteredOut++;
      continue;
    }
    const s = activeScore(row, input.view.perspective);
    if (isUnscorable(s)) {
      const code = primaryReasonCode(s.reasonCodes);
      byReason.set(code, (byReason.get(code) ?? 0) + 1);
    }
    const gate = input.reasonFilter
      ? isUnscorable(s) && matchesReasonFilter(s.reasonCodes, input.reasonFilter)
        ? 'shown'
        : 'filtered'
      : scoreGate(row, input);
    if (gate === 'shown') summary.shown++;
    else if (gate === 'belowThreshold') summary.belowThreshold++;
    else if (gate === 'notVerified') summary.notVerified++;
    else if (gate === 'unscorable') summary.unscorable++;
    else summary.filteredOut++;
  }
  const order: ReasonCategory[] = ['setup', 'stale', 'missing', 'identity', 'other'];
  summary.reasons = [...byReason.entries()]
    .map(([code, count]) => {
      const category = code === 'other' ? 'other' : reasonCategory([code]);
      return { category, code, label: reasonLabel(code), count };
    })
    .sort(
      (a, b) =>
        order.indexOf(a.category) - order.indexOf(b.category) ||
        b.count - a.count ||
        a.label.localeCompare(b.label),
    );
  return summary;
}

// ── Sector Heat ─────────────────────────────────────────────────────────────

const MINUS = '\u2212';

export function signedPp(value: number): string {
  const abs = Math.abs(value).toFixed(1);
  if (value > 0) return `+${abs}`;
  if (value < 0) return `${MINUS}${abs}`;
  return abs;
}

/** `mask` is the demo-mode percent mask; direction and colour always come from the server value. */
export function sectorHeatText(
  h: OpportunitySectorHeat,
  mask: (v: number) => number = (v) => v,
): string {
  if (h.diffPp === null || h.status !== 'Matched') return 'Unavailable';
  const pp = signedPp(mask(h.diffPp));
  if (h.direction === 'Positive') return `\u25B2 ${pp} pp`;
  if (h.direction === 'Negative') return `\u25BC ${pp} pp`;
  return `\u2022 ${pp} pp`;
}

export function sectorHeatClass(h: OpportunitySectorHeat): string {
  if (h.status !== 'Matched' || h.diffPp === null || h.benchmarkReturnPct === null) {
    return 'sector-heat-badge sh--unavailable';
  }
  const momentum =
    h.benchmarkReturnPct > 0 ? 'strong' : h.benchmarkReturnPct < 0 ? 'weak' : 'neutral';
  return `sector-heat-badge sh--benchmark-${momentum}`;
}

const HEAT_STATUS_LABELS: Record<string, string> = {
  Unmapped: 'No sector benchmark mapped',
  Stale: 'Price history is stale',
  InsufficientObservations: 'Not enough aligned trading sessions',
  CurrencyMismatch: 'Stock and benchmark currencies differ',
  PossibleCorporateAction: 'Possible unadjusted corporate action',
  Unclassified: 'Sector unknown',
};

export function sectorHeatAriaLabel(h: OpportunitySectorHeat, sector: string | null): string {
  if (h.diffPp === null || h.status !== 'Matched' || h.benchmarkReturnPct === null) {
    return `Sector heat unavailable: ${HEAT_STATUS_LABELS[h.status] ?? h.status}`;
  }
  const vs = sector ? ` versus ${sector} benchmark` : '';
  const word =
    h.direction === 'Positive'
      ? 'outperforming'
      : h.direction === 'Negative'
        ? 'underperforming'
        : 'in line';
  const momentum =
    h.benchmarkReturnPct > 0 ? 'strong' : h.benchmarkReturnPct < 0 ? 'weak' : 'neutral';
  return `Sector heat ${signedPp(h.diffPp)} percentage points over 20 sessions${vs}, ${word}; benchmark momentum ${momentum} (${signedPp(h.benchmarkReturnPct)}%)`;
}

export function sectorHeatStatusLabel(status: string): string {
  return status === 'Matched' ? 'Matched' : (HEAT_STATUS_LABELS[status] ?? status);
}

// ── Sorting (nulls last in both directions) ─────────────────────────────────

const RISK_ORDER: Record<string, number> = { Low: 1, Medium: 2, High: 3 };
const FIT_ORDER: Record<string, number> = { Eligible: 1, Review: 2, NoAdd: 3 };

/** Sortable / exportable value of a grid column. `score` is the active-perspective score. */
/** Swing grades the staged-signal setup; Strategic grades the confirmed-structure setup (no signal stop needed). */
export function setupQualityFor(
  row: OpportunityRow,
  perspective: ScorePerspective,
): SetupQuality | null | undefined {
  return perspective === 'Strategic' ? row.strategicSetupQuality : row.setupQuality;
}

export function marketRFor(row: OpportunityRow, perspective: ScorePerspective): number | null {
  return perspective === 'Strategic'
    ? (row.strategicSetupQuality?.marketRewardRisk ?? null)
    : row.setup.rewardRisk;
}

export function columnValue(
  row: OpportunityRow,
  key: string,
  perspective: ScorePerspective,
  manualR?: ManualRValues | null,
  intraday?: IntradayContext | null,
): string | number | null {
  switch (key) {
    case 'symbol':
      return row.symbol;
    case 'score':
      return activeScore(row, perspective).score;
    case 'swing':
      return row.swing.score;
    case 'strategic':
      return row.strategic.score;
    case 'rr':
      return marketRFor(row, perspective);
    case 'setupQuality':
      return { Poor: 0, Caution: 1, Good: 2, Unavailable: null }[
        setupQualityFor(row, perspective)?.status ?? 'Unavailable'
      ];
    case 'manualR':
      return manualRewardRisk(manualR);
    case 'risk':
      return RISK_ORDER[row.risk.category] ?? null;
    case 'fit':
      return FIT_ORDER[fitFor(row, perspective).status] ?? null;
    case 'candidateAction':
      return candidateFor(row, perspective)?.label ?? null;
    case 'intradayStatus':
      return INTRADAY_RANK[intradayStatusFor(row, perspective, intraday)];
    case 'rsiDivergence':
      return row.rsiDivergence ? rsiDivergenceLabel(row.rsiDivergence) : null;
    case 'finalAction':
      return !row.owned || row.finalAction.kind === 'None' ? null : finalActionFilterLabel(row);
    case 'heldRole':
      return heldRoleText(row) || null;
    case 'sectorHeat':
    case 'rs20':
      return row.sectorHeat.status === 'Matched' ? row.sectorHeat.diffPp : null;
    case 'rs60':
      return row.sectorHeat.status === 'Matched' ? row.sectorHeat.diff60Pp : null;
    case 'sector':
      return row.sector;
    case 'industry':
      return row.industry;
    case 'fibSwing':
      return listingFibonacci(row.symbol, row.fibonacciSwing)?.swingLow ?? null;
    case 'price':
      return row.indicators.price;
    case 'rsi14':
      return row.indicators.rsi14;
    case 'macdHist':
      return row.indicators.macdHistogram;
    case 'ema20':
      return row.indicators.ema20;
    case 'sma50':
      return row.indicators.sma50;
    case 'sma200':
      return row.indicators.sma200;
    case 'volumeRatio':
      return row.indicators.volumeRatio;
    case 'stock20d':
      return row.sectorHeat.stockReturnPct;
    case 'bench20d':
      return row.sectorHeat.benchmarkReturnPct;
    case 'entry':
      return row.setup.entry;
    case 'stop':
      return row.setup.stop;
    case 'target':
      return row.setup.target;
    case 'riskPct':
      return row.setup.riskPct;
    case 'rewardPct':
      return row.setup.rewardPct;
    case 'setupKind':
      return row.setup.kind;
    case 'owned':
      return row.owned ? 'Yes' : 'No';
    case 'sources':
      return row.sources.join(', ');
    case 'weightPct':
      return fitFor(row, perspective).weightPct;
    case 'sectorWeightPct':
      return fitFor(row, perspective).sectorWeightPct;
    case 'positionHeadroom':
      return fitFor(row, perspective).positionHeadroomPct;
    case 'sectorHeadroom':
      return fitFor(row, perspective).sectorHeadroomPct;
    case 'accounts':
      return row.accounts.join(', ') || null;
    case 'swingCompleteness':
      return row.swing.completenessPct;
    case 'strategicCompleteness':
      return row.strategic.completenessPct;
    case 'dataAsOf':
      return row.freshness.dataAsOfDate;
    case 'status':
      return row.rowStatus;
    default:
      return null;
  }
}

/** The sort key shown by the table header: the `score` pseudo-key maps to the active perspective's column. */
export function tableSortKey(sort: OpportunitySort, perspective: ScorePerspective): string {
  return sort.active === 'score' ? perspective.toLowerCase() : sort.active;
}

/** Do not repeat the ticker as a company subtitle when no distinct verified description is available. */
export function companyNameForDisplay(
  symbol: string,
  companyName: string | null | undefined,
): string | null {
  const name = companyName?.trim();
  return name && name.toLocaleUpperCase() !== symbol.trim().toLocaleUpperCase() ? name : null;
}

export function sortRows(
  rows: readonly OpportunityRow[],
  sort: OpportunitySort,
  perspective: ScorePerspective,
  manualRByScenario: Readonly<Record<string, ManualRValues>> = {},
  intraday?: IntradayContext | null,
): OpportunityRow[] {
  const copy = [...rows];
  if (!sort.direction) return copy;
  const dir = sort.direction === 'asc' ? 1 : -1;
  return copy.sort((a, b) => {
    const va = columnValue(
      a,
      sort.active,
      perspective,
      manualRByScenario[manualRScenarioKey(a.symbol, perspective)],
      intraday,
    );
    const vb = columnValue(
      b,
      sort.active,
      perspective,
      manualRByScenario[manualRScenarioKey(b.symbol, perspective)],
      intraday,
    );
    if (va === null && vb === null) return a.symbol.localeCompare(b.symbol);
    if (va === null) return 1;
    if (vb === null) return -1;
    const cmp =
      typeof va === 'number' && typeof vb === 'number'
        ? va - vb
        : String(va).localeCompare(String(vb));
    return cmp !== 0 ? cmp * dir : a.symbol.localeCompare(b.symbol);
  });
}

// ── Export (complete filtered + sorted set, numeric cells, currency last) ───

interface OpportunityExportColumn extends TxExportColumn {
  /** Grid column this export column belongs to (for "visible columns only"); always included when absent. */
  gridKey?: string;
  accountDetail?: boolean;
  value: (
    row: OpportunityRow,
    manualRByScenario: Readonly<Record<string, ManualRValues>>,
    perspective: ScorePerspective,
    intraday?: IntradayContext | null,
  ) => ExportCell;
}

const xcol = (
  header: string,
  kind: TxExportKind,
  value: OpportunityExportColumn['value'],
  gridKey?: string,
  accountDetail = false,
): OpportunityExportColumn => ({ header, kind, value, gridKey, accountDetail });

const list = (v: readonly string[]): string | null => (v.length ? v.join('; ') : null);

/** Which setup the export's Setup/Entry/Stop/Target and Setup Quality columns describe. */
const SETUP_BASIS: Record<ScorePerspective, string> = {
  Swing: 'Swing: staged-signal entry, Scanner Dynamic stop, structural target',
  Strategic: 'Strategic: price vs confirmed swing support (stop) and resistance (target)',
};

/** Strategic has no staged-signal setup: it is "Confirmed structure" when its own support/resistance R exists. */
function setupKindFor(row: OpportunityRow, perspective: ScorePerspective): string {
  if (perspective === 'Swing') return row.setup.kind;
  return row.strategicSetupQuality?.marketRewardRisk != null ? 'Confirmed structure' : 'Unavailable';
}

/** Risk/reward % of the Strategic structure setup (entry to support / resistance), null unless support < entry < resistance. */
function structureRiskReward(row: OpportunityRow): { riskPct: number; rewardPct: number } | null {
  const q = row.strategicSetupQuality;
  if (!q || q.entry == null || q.proposedStop == null || q.proposedTarget == null) return null;
  if (!(q.proposedStop < q.entry && q.entry < q.proposedTarget)) return null;
  return {
    riskPct: ((q.entry - q.proposedStop) / q.entry) * 100,
    rewardPct: ((q.proposedTarget - q.entry) / q.entry) * 100,
  };
}

const EXPORT_COLUMNS: readonly OpportunityExportColumn[] = [
  xcol('Symbol', 'text', (r) => r.symbol),
  xcol('Company', 'text', (r) => companyNameForDisplay(r.symbol, r.companyName)),
  xcol('Analysis Ticker', 'text', (r) => r.analysisTicker, 'symbol'),
  xcol('Exchange', 'text', (r) => r.exchange, 'symbol'),
  xcol('Swing Score', 'int', (r) => r.swing.score, 'swing'),
  xcol('Swing Status', 'text', (r) => r.swing.status, 'swing'),
  xcol(
    'Swing Band',
    'text',
    (r) => (r.swing.score === null ? 'Unscorable' : r.swing.band),
    'swing',
  ),
  xcol('Swing Completeness %', 'qty', (r) => r.swing.completenessPct, 'swingCompleteness'),
  xcol('Swing Reasons', 'text', (r) => list(r.swing.reasonCodes), 'swing'),
  xcol('Strategic Score', 'int', (r) => r.strategic.score, 'strategic'),
  xcol('Strategic Status', 'text', (r) => r.strategic.status, 'strategic'),
  xcol(
    'Strategic Band',
    'text',
    (r) => (r.strategic.score === null ? 'Unscorable' : r.strategic.band),
    'strategic',
  ),
  xcol(
    'Strategic Completeness %',
    'qty',
    (r) => r.strategic.completenessPct,
    'strategicCompleteness',
  ),
  xcol('Strategic Reasons', 'text', (r) => list(r.strategic.reasonCodes), 'strategic'),
  xcol('Market R', 'qty', (r, _scenarios, perspective) => marketRFor(r, perspective), 'rr'),
  xcol(
    'SETUP QUALITY',
    'text',
    (r, _scenarios, perspective) => setupQualityFor(r, perspective)?.status ?? 'Unavailable',
    'setupQuality',
  ),
  xcol(
    'Conservative R',
    'qty',
    (r, _scenarios, perspective) =>
      setupQualityFor(r, perspective)?.conservativeRewardRisk ?? null,
    'setupQuality',
  ),
  xcol(
    'Setup Quality Reasons',
    'text',
    (r, _scenarios, perspective) => {
      const quality = setupQualityFor(r, perspective);
      return quality ? list(quality.reasonCodes) : 'Structural snapshot evidence unavailable';
    },
    'setupQuality',
  ),
  xcol(
    'Setup Policy Version',
    'text',
    (r, _scenarios, perspective) => setupQualityFor(r, perspective)?.policyVersion ?? null,
    'setupQuality',
  ),
  xcol(
    'Setup Policy Approved',
    'text',
    (r, _scenarios, perspective) =>
      setupQualityFor(r, perspective)?.policyApproved === true ? 'Yes' : 'No',
    'setupQuality',
  ),
  xcol('Instrument Type', 'text', (r) => r.instrumentType ?? 'Unconfirmed', 'symbol'),
  xcol(
    'Manual R',
    'qty',
    (r, scenarios, perspective) =>
      manualRewardRisk(scenarios[manualRScenarioKey(r.symbol, perspective)]),
    'manualR',
  ),
  xcol(
    'Setup Basis',
    'text',
    (_r, _scenarios, perspective) => SETUP_BASIS[perspective],
    'setupQuality',
  ),
  xcol('Setup', 'text', (r, _s, perspective) => setupKindFor(r, perspective), 'setupKind'),
  xcol(
    'Setup Reasons',
    'text',
    (r, _s, perspective) =>
      perspective === 'Strategic'
        ? list(r.strategicSetupQuality?.reasonCodes ?? [])
        : list(r.setup.reasonCodes),
    'setupKind',
  ),
  xcol(
    'Entry',
    'money',
    (r, _s, perspective) =>
      perspective === 'Strategic' ? (r.strategicSetupQuality?.entry ?? null) : r.setup.entry,
    'entry',
  ),
  xcol(
    'Stop',
    'money',
    (r, _s, perspective) =>
      perspective === 'Strategic' ? (r.strategicSetupQuality?.proposedStop ?? null) : r.setup.stop,
    'stop',
  ),
  xcol(
    'Target',
    'money',
    (r, _s, perspective) =>
      perspective === 'Strategic'
        ? (r.strategicSetupQuality?.proposedTarget ?? null)
        : r.setup.target,
    'target',
  ),
  xcol(
    'Risk %',
    'qty',
    (r, _s, perspective) =>
      perspective === 'Strategic' ? structureRiskReward(r)?.riskPct ?? null : r.setup.riskPct,
    'riskPct',
  ),
  xcol(
    'Reward %',
    'qty',
    (r, _s, perspective) =>
      perspective === 'Strategic' ? structureRiskReward(r)?.rewardPct ?? null : r.setup.rewardPct,
    'rewardPct',
  ),
  xcol(
    'Structural Support',
    'money',
    (r, _s, perspective) => setupQualityFor(r, perspective)?.support ?? null,
    'setupQuality',
  ),
  xcol(
    'Support Session',
    'date',
    (r, _s, perspective) => setupQualityFor(r, perspective)?.supportSession ?? null,
    'setupQuality',
  ),
  xcol(
    'Structural Resistance',
    'money',
    (r, _s, perspective) => setupQualityFor(r, perspective)?.resistance ?? null,
    'setupQuality',
  ),
  xcol(
    'Resistance Session',
    'date',
    (r, _s, perspective) => setupQualityFor(r, perspective)?.resistanceSession ?? null,
    'setupQuality',
  ),
  xcol(
    'ATR (14)',
    'money',
    (r, _s, perspective) => setupQualityFor(r, perspective)?.atr ?? null,
    'setupQuality',
  ),
  xcol('Risk', 'text', (r) => r.risk.category, 'risk'),
  xcol('Portfolio Fit', 'text', (r, _s, perspective) => fitFor(r, perspective).status, 'fit'),
  xcol('Fit Reasons', 'text', (r, _s, perspective) => list(fitFor(r, perspective).reasonCodes), 'fit'),
  xcol('Evaluation Role', 'text', (_r, _s, perspective) => perspective, 'candidateAction'),
  xcol(
    'Candidate Action',
    'text',
    (r, _s, perspective) => candidateActionLabel(r, perspective),
    'candidateAction',
  ),
  xcol(
    'Candidate Action Reason',
    'text',
    (r, _s, perspective) => candidateFor(r, perspective)?.reason ?? null,
    'candidateAction',
  ),
  xcol(
    'Intraday Status',
    'text',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).status,
    'intradayStatus',
  ),
  xcol(
    'Intraday Reason',
    'text',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).reason,
    'intradayStatus',
  ),
  xcol(
    'Intraday Price',
    'money',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).price,
    'intradayStatus',
  ),
  xcol(
    'Intraday Quote Time (ET)',
    'text',
    (r, _s, p, i) => {
      const at = evaluateIntraday(r, p, i ?? NO_INTRADAY).quoteAtMs;
      return at === null ? null : intradayQuoteTime(at);
    },
    'intradayStatus',
  ),
  xcol(
    'Intraday Level',
    'money',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).level,
    'intradayStatus',
  ),
  xcol(
    'Intraday Level Basis',
    'text',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).levelLabel,
    'intradayStatus',
  ),
  xcol(
    'EOD Evaluation Session',
    'date',
    (r, _s, p, i) => evaluateIntraday(r, p, i ?? NO_INTRADAY).evaluationSession,
    'intradayStatus',
  ),
  xcol(
    'Holding Action',
    'text',
    (r) => (r.owned && r.finalAction.kind === 'None' ? null : finalActionFilterLabel(r)),
    'finalAction',
  ),
  xcol('RSI Divergence', 'text', (r) => (r.rsiDivergence ? rsiDivergenceLabel(r.rsiDivergence) : null), 'rsiDivergence'),
  xcol('RSI Divergence Confirmed Session', 'date', (r) => r.rsiDivergence?.confirmedSession ?? null, 'rsiDivergence'),
  xcol('RSI Divergence Evidence Health', 'text', (r) => r.rsiDivergence?.evidenceHealth ?? null, 'rsiDivergence'),
  xcol(
    'Holding Action Decisions',
    'text',
    (r) => (r.owned ? list(r.finalAction.distinctLabels) : null),
    'finalAction',
  ),
  xcol('Held Role', 'text', (r) => list(r.roles), 'heldRole'),
  xcol(
    'Sector Heat 20D (pp)',
    'qty',
    (r) => columnValue(r, 'rs20', 'Swing') as number | null,
    'sectorHeat',
  ),
  xcol(
    'Sector Heat 60D (pp)',
    'qty',
    (r) => columnValue(r, 'rs60', 'Swing') as number | null,
    'rs60',
  ),
  xcol('Sector Heat Status', 'text', (r) => r.sectorHeat.status, 'sectorHeat'),
  xcol('Benchmark', 'text', (r) => r.sectorHeat.benchmarkSymbol, 'sectorHeat'),
  xcol('Stock 20D %', 'qty', (r) => r.sectorHeat.stockReturnPct, 'stock20d'),
  xcol('Benchmark 20D %', 'qty', (r) => r.sectorHeat.benchmarkReturnPct, 'bench20d'),
  xcol('Sector', 'text', (r) => r.sector, 'sector'),
  xcol('Industry', 'text', (r) => r.industry, 'industry'),
  xcol('Price', 'money', (r) => r.indicators.price, 'price'),
  xcol('FIB Swing High/Low', 'text', (r) => fibonacciRange(listingFibonacci(r.symbol, r.fibonacciSwing)), 'fibSwing'),
  xcol('RSI (14)', 'qty', (r) => r.indicators.rsi14, 'rsi14'),
  xcol('MACD Hist.', 'qty', (r) => r.indicators.macdHistogram, 'macdHist'),
  xcol('EMA 20', 'money', (r) => r.indicators.ema20, 'ema20'),
  xcol('SMA 50', 'money', (r) => r.indicators.sma50, 'sma50'),
  xcol('SMA 200', 'money', (r) => r.indicators.sma200, 'sma200'),
  xcol('Volume Ratio', 'qty', (r) => r.indicators.volumeRatio, 'volumeRatio'),
  xcol('Owned', 'text', (r) => (r.owned ? 'Yes' : 'No'), 'owned'),
  xcol('Sources', 'text', (r) => list(r.sources), 'sources'),
  xcol('Portfolio Weight %', 'qty', (r, _s, p) => fitFor(r, p).weightPct, 'weightPct'),
  xcol('Sector Weight %', 'qty', (r, _s, p) => fitFor(r, p).sectorWeightPct, 'sectorWeightPct'),
  xcol('Position Headroom %', 'qty', (r, _s, p) => fitFor(r, p).positionHeadroomPct, 'positionHeadroom'),
  xcol('Sector Headroom %', 'qty', (r, _s, p) => fitFor(r, p).sectorHeadroomPct, 'sectorHeadroom'),
  xcol('Accounts', 'text', (r) => list(r.accounts), 'accounts', true),
  xcol('Data As Of', 'date', (r) => r.freshness.dataAsOfDate, 'dataAsOf'),
  xcol('Data Status', 'text', (r) => r.rowStatus, 'status'),
  xcol('Currency', 'text', (r) => r.currency ?? r.setup.currency),
];

export interface OpportunityExportOptions {
  visibleOnly: boolean;
  visibleKeys: readonly string[];
  includeAccounts: boolean;
}

export function opportunityExportColumns(
  options: OpportunityExportOptions,
): OpportunityExportColumn[] {
  const visible = new Set(options.visibleKeys);
  return EXPORT_COLUMNS.filter((c) => {
    if (c.accountDetail && !options.includeAccounts) return false;
    if (!options.visibleOnly || !c.gridKey) return true;
    return visible.has(c.gridKey);
  });
}

export function opportunityExportRows(
  rows: readonly OpportunityRow[],
  columns: readonly OpportunityExportColumn[],
  manualRByScenario: Readonly<Record<string, ManualRValues>> = {},
  perspective: ScorePerspective = 'Swing',
  intraday?: IntradayContext | null,
): ExportCell[][] {
  return rows.map((r) => columns.map((c) => c.value(r, manualRByScenario, perspective, intraday)));
}

/** Provenance sheet: snapshot id, scoring version, timestamps and the score disclaimer travel with every export. */
export function exportNotes(
  snapshot: {
    snapshotId: number | null;
    scoringVersion: string;
    computedAtUtc: string | null;
    dataAsOfSession: string | null;
    disclaimer: string;
  },
  view: OpportunityView,
  summary: ExclusionSummary,
): string[][] {
  return [
    ['Snapshot Id', String(snapshot.snapshotId ?? '')],
    ['Scoring Version', snapshot.scoringVersion],
    ['Computed At (UTC)', snapshot.computedAtUtc ?? ''],
    ['Data As Of Session', snapshot.dataAsOfSession ?? ''],
    ['Perspective', view.perspective],
    ['Score Filter', view.scoreFilter],
    ['Rows Exported', String(summary.shown)],
    ['Universe Rows', String(summary.total)],
    ['Disclaimer', snapshot.disclaimer],
  ];
}
import { fibonacciRange, listingFibonacci } from '../../core/technical-display';
