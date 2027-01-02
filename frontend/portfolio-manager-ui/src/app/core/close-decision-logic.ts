import { CloseDecisionRow } from './models/portfolio.models';

export type CloseSortKey = 'pct' | 'amount';
export type CloseSortDir = 'asc' | 'desc';

/** Rows whose outcome could be measured; everything else (Pending / Unavailable) never has a number to sort by. */
export function hasOutcome(row: CloseDecisionRow): boolean {
  return row.postClosePct !== null;
}

/** More than one currency among measured rows: dollar amounts cannot be ranked against each other. */
export function hasMixedCurrencies(rows: readonly CloseDecisionRow[]): boolean {
  return new Set(rows.filter(hasOutcome).map((r) => r.currency)).size > 1;
}

/**
 * Sorts by the signed numeric outcome (never a formatted string). Rows without an outcome always sort last,
 * whichever the direction. Sorting by dollars is only honoured when every measured row shares one currency;
 * otherwise it falls back to the percentage so CAD and USD are never ranked together.
 */
export function sortCloseDecisionRows(
  rows: readonly CloseDecisionRow[],
  key: CloseSortKey,
  dir: CloseSortDir,
): CloseDecisionRow[] {
  const effective: CloseSortKey = key === 'amount' && hasMixedCurrencies(rows) ? 'pct' : key;
  const value = (r: CloseDecisionRow): number | null =>
    effective === 'amount' ? r.avoidedValue : r.postClosePct;
  const sign = dir === 'asc' ? 1 : -1;
  return [...rows].sort((a, b) => {
    const av = value(a);
    const bv = value(b);
    if (av === null && bv === null) return b.transactionId - a.transactionId;
    if (av === null) return 1;
    if (bv === null) return -1;
    return (av - bv) * sign || b.transactionId - a.transactionId;
  });
}

const REASONS: Record<string, string> = {
  NoPriceHistory: 'No price history',
  NoReferenceBar: 'No price for the close date',
  MissingTargetBar: 'No price for the evaluation date',
  CurrencyMismatch: 'Currency mismatch',
  PriceBasisMismatch: 'Price basis changed (split-like gap)',
  PriceBasisUncertain: 'Sale price could not be matched to that day\u2019s price range',
  CloseDateNotTradingSession: 'Close date was not a trading day',
  InvalidExecutionPrice: 'Invalid execution price',
  InvalidQuantity: 'Invalid quantity',
};

export function unavailableReasonLabel(reason: string | null | undefined): string {
  return (reason && REASONS[reason]) || 'Unavailable';
}

const FINAL_ACTION_REASONS: Record<string, string> = {
  NotCaptured: 'Not captured for this historical transaction',
  NoPersistedEvaluation: 'No earlier evaluation was recorded',
  RoleMismatch: 'Earlier evaluations belong to a different role',
  RoleUnknown: 'Transaction has no role',
  EvaluatedAfterTrade: 'Only evaluated on or after the trade',
  NotInEffect: 'Earlier evaluation had lapsed',
  UnverifiedEvaluation: 'Earlier evaluation was not verified',
  UnsupportedOrigin: 'Earlier evaluation was reconstructed, not recorded live',
  Ambiguous: 'Conflicting earlier evaluations',
  EvidenceReadFailed: 'Evidence could not be read',
};

export function finalActionReasonLabel(reason: string | null | undefined): string {
  const why = (reason && FINAL_ACTION_REASONS[reason]) || 'No verified earlier evaluation';
  return `No historical recommendation evidence was recorded for this trade (${why}). This is missing evidence, not a HOLD recommendation.`;
}
