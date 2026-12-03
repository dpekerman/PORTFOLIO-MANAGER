import type { TechnicalStatusKey, TechnicalStatusResult } from '../../core/models/portfolio.models';

export const TECHNICAL_STATUS_LABELS: Record<TechnicalStatusKey, string> = {
  DataUnavailable: 'Data Unavailable',
  BearishTrendDamage: 'Bearish / Trend Damage',
  ExtendedPullback: 'Extended / Pullback',
  BullishConfirmation: 'Bullish Confirmation',
  ReversalDeveloping: 'Reversal Developing',
  NeutralConsolidating: 'Neutral / Consolidating',
};

const CSS_MODIFIER: Record<TechnicalStatusKey, string> = {
  DataUnavailable: 'unavailable',
  BearishTrendDamage: 'bearish',
  ExtendedPullback: 'extended',
  BullishConfirmation: 'bullish',
  ReversalDeveloping: 'reversal',
  NeutralConsolidating: 'neutral',
};

export function technicalStatusClass(status: TechnicalStatusKey): string {
  return `wl-ts--${CSS_MODIFIER[status]}`;
}

/** Brief explanation shown in the tooltip and read by assistive tech: status, reason, indicators, EOD session, freshness, conflicts. */
export function technicalStatusTooltip(ts: TechnicalStatusResult): string {
  const lines = [`${ts.label} — ${ts.reason}`];
  if (ts.indicators.length) lines.push(ts.indicators.join(' · '));
  lines.push(`EOD session: ${ts.dataSession ?? 'n/a'} · Evidence: ${ts.freshness}`);
  for (const conflict of ts.conflicts) lines.push(`Conflict: ${conflict}`);
  return lines.join('\n');
}

/** Rank used to sort the column: Data Unavailable first through Neutral last. */
export function technicalStatusSortValue(ts: TechnicalStatusResult | null): number {
  return ts?.priority ?? 99;
}
