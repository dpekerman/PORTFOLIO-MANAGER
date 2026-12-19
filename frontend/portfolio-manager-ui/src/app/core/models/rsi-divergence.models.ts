/**
 * RSI divergence evidence contract (Backlog #6, policy RSI-DIV-1). Mirrors the backend `RsiDivergenceEvidenceDto`.
 * It is TECHNICAL EVIDENCE only: never an instruction, never a recommendation. Nothing here is calculated in the browser.
 */
export type RsiDivergenceStatus =
  | 'BullishDivergence'
  | 'BearishDivergence'
  | 'AwaitingConfirmation'
  | 'Invalidated'
  | 'Expired'
  | 'Unavailable'
  | 'NoDivergence';

export interface RsiDivergenceEvidence {
  symbol: string;
  status: RsiDivergenceStatus;
  direction: 'Bullish' | 'Bearish' | null;
  eventId: number | null;
  ruleVersion: string;
  confirmedSession: string | null;
  pivot1Date: string | null;
  pivot1Close: number | null;
  pivot1Rsi: number | null;
  pivot2Date: string | null;
  pivot2Close: number | null;
  pivot2Rsi: number | null;
  endedSession: string | null;
  statusReason: string | null;
  capturedAtUtc: string | null;
  lastValidatedAtUtc: string | null;
  /** Fresh | Stale | Unknown. */
  evidenceHealth: string;
  unavailableReason: string | null;
  /** Always false: a divergence never authorises a trade. */
  isActionable: boolean;
  kind: string;
  /** Recorded = a stored Signal Tracker event; Computed = the detector's current result, not (yet) recorded. Absent on older responses. */
  source?: 'Recorded' | 'Computed';
}

/** The last post-settle pass, as returned by `GET /api/rsi-divergence/status` (shown in the Automation tab). */
export interface RsiDivergenceRunStatus {
  enabled: boolean;
  /** Published | Skipped; null until a pass has run. */
  status: string | null;
  reason: string | null;
  targetSession: string | null;
  lastEvaluatedSession: string | null;
  lastAttemptUtc: string | null;
  lastSuccessfulRefreshUtc: string | null;
  /** Fresh | Stale | Incomplete | Unknown. */
  dataFreshness: string;
  /** Computed by the detector from the latest evaluation. */
  confirmedBullish: number;
  confirmedBearish: number;
  /** Recorded Signal Tracker events. */
  publishedEventCount: number;
  activeEventCount: number;
  attempts: number;
  symbols: number;
  evaluable: number;
  staleSession: number;
  /** True when the status was rebuilt after a restart from persisted events or the session marker rather than from a live pass. */
  reconstructed?: boolean;
}

const SKIP_REASONS: Record<string, string> = {
  RecoveredFromEvents: 'Recovered after a restart from recorded events validated after the session settled. Computed evidence refreshes on the next evaluation.',
  RecoveredFromMarker: 'Recovered after a restart from the published-session marker only; the evaluation itself is not verified.',
  StaleProviderData: 'Market data is not final for many symbols yet; retrying automatically.',
  NoCurrentSessionData: 'No symbol has data for the last completed session yet; retrying automatically.',
  EvaluationIncomplete: 'The evaluation was incomplete; retrying automatically.',
  EvaluatedBeforeSettle: 'The evaluation predates the session settling; retrying automatically.',
  EvaluationFailed: 'The evaluation failed; retrying automatically.',
  BaselineUnverified: 'The publication baseline is not verified, so nothing is recorded. Evidence is still computed.',
  NothingToEvaluate: 'There was nothing to evaluate.',
  DuplicateSuppressed: 'Events were already recorded for this session.',
  Failed: 'Publication failed and will be re-derived on the next pass.',
};

export function rsiDivergenceSkipReason(reason: string | null): string {
  return reason ? (SKIP_REASONS[reason] ?? reason) : '';
}

export interface RsiDivergenceEvidenceResponse {
  enabled: boolean;
  ruleVersion: string;
  generatedAtUtc: string;
  items: RsiDivergenceEvidence[];
}

export const RSI_DIVERGENCE_LABELS: Record<RsiDivergenceStatus, string> = {
  BullishDivergence: 'Bullish Divergence',
  BearishDivergence: 'Bearish Divergence',
  AwaitingConfirmation: 'Awaiting Confirmation',
  Invalidated: 'Invalidated',
  Expired: 'Expired',
  Unavailable: 'Unavailable',
  NoDivergence: 'No Divergence',
};

/** Visual bucket only (colour); the label and meaning come from the backend status. */
export type RsiDivergenceTone = 'bullish' | 'bearish' | 'pending' | 'ended' | 'muted';

export function rsiDivergenceTone(e: Pick<RsiDivergenceEvidence, 'status'>): RsiDivergenceTone {
  switch (e.status) {
    case 'BullishDivergence':
      return 'bullish';
    case 'BearishDivergence':
      return 'bearish';
    case 'AwaitingConfirmation':
      return 'pending';
    case 'Invalidated':
    case 'Expired':
      return 'ended';
    default:
      return 'muted';
  }
}

export function rsiDivergenceLabel(e: Pick<RsiDivergenceEvidence, 'status' | 'direction'>): string {
  if ((e.status === 'Invalidated' || e.status === 'Expired') && e.direction) {
    return `${e.direction} Divergence ${e.status}`;
  }
  if (e.status === 'AwaitingConfirmation' && e.direction) return `${e.direction} Divergence Awaiting Confirmation`;
  return RSI_DIVERGENCE_LABELS[e.status];
}

const UNAVAILABLE_REASONS: Record<string, string> = {
  UnderlyingMappingNotApproved:
    'This listing is a CDR or wrapper whose analysis would need its underlying security. No underlying mapping is approved, so no divergence is evaluated.',
  InsufficientHistory: 'There is not enough completed daily history to evaluate a divergence.',
  InvalidBars: 'The daily history failed validation.',
  NoScan: 'The latest evaluation did not scan this symbol.',
  NoHistory: 'The latest scan carried no daily history.',
  ScanNotForLastCompletedSession: 'The latest scan is not for the last completed session.',
};

export function rsiDivergenceReason(e: Pick<RsiDivergenceEvidence, 'unavailableReason'>): string {
  const r = e.unavailableReason;
  return r ? (UNAVAILABLE_REASONS[r] ?? r) : '';
}

function dp(value: number | null, digits = 2): string {
  return value === null || value === undefined ? 'n/a' : value.toFixed(digits);
}

/** Formats a pivot close. Callers pass a masking formatter in demo mode (prices must never leak there). */
export type PriceFormatter = (value: number | null) => string;

export const plainPrice: PriceFormatter = (v) => dp(v);

/** Plain-language evidence line used by tooltips and details. */
export function rsiDivergenceTooltip(e: RsiDivergenceEvidence, price: PriceFormatter = plainPrice): string {
  const parts: string[] = [`${rsiDivergenceLabel(e)} (${e.ruleVersion}).`];
  if (e.status === 'Unavailable') parts.push(rsiDivergenceReason(e));
  if (e.pivot1Date && e.pivot2Date) {
    parts.push(
      `Pivots ${e.pivot1Date} (close ${price(e.pivot1Close)}, RSI ${dp(e.pivot1Rsi, 1)}) and ${e.pivot2Date} (close ${price(e.pivot2Close)}, RSI ${dp(e.pivot2Rsi, 1)}).`,
    );
  }
  if (e.confirmedSession) parts.push(`Confirmed ${e.confirmedSession}.`);
  if (e.endedSession) parts.push(`Ended ${e.endedSession}${e.statusReason ? `: ${e.statusReason}` : ''}.`);
  if (e.evidenceHealth === 'Stale') parts.push('Evidence is stale: not revalidated recently.');
  if (e.source === 'Computed') parts.push('Computed from the latest evaluation; not recorded in the Signal Tracker.');
  parts.push('Technical evidence only: not a recommendation to buy or sell.');
  return parts.join(' ');
}
