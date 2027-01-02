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

/** Router target of the far-left Watchlist link: Trading Opportunities filtered to the ticker. */
export function tradingOpportunitiesLink(symbol: string): { commands: string[]; extras: { queryParams: { ticker: string } } } {
  return { commands: ['/trading-opportunities'], extras: { queryParams: { ticker: symbol } } };
}

export function filterByTechnicalStatus<T extends { item: { symbol: string } }>(
  items: readonly T[],
  status: string,
  lookup: (symbol: string) => TechnicalStatusResult | null,
): T[] {
  return status ? items.filter((w) => lookup(w.item.symbol)?.status === status) : [...items];
}

/** Export columns for the role-neutral status (the legacy Final Action columns stay beside them). */
export function technicalStatusExportFields(ts: TechnicalStatusResult | null): Record<string, string> {
  return { 'Technical Status': ts?.label ?? '', 'Technical Status Reason': ts?.reason ?? '' };
}
