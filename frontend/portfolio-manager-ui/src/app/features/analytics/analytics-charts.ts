import { PerformanceSourceRow } from '../../core/models/analytics.models';
import { CloseDecisionRow } from '../../core/models/portfolio.models';

export type ChartTone = 'realized' | 'unrealized' | 'favorable' | 'unfavorable' | 'flat';

export interface ChartSegment {
  key: string;
  label: string;
  /** Raw value shown in the tooltip / label (already formatted by the caller where money). */
  text: string;
  /** Bar length as a percentage of the track (0-100). */
  widthPct: number;
  negative: boolean;
  tone: ChartTone;
  value: number;
}

export interface ChartRow {
  label: string;
  segments: ChartSegment[];
  /** Short trailing text, for example the net amount or the "n / m" counts. */
  summary: string;
}

/**
 * Realized / unrealized P/L per Decision Source for ONE currency. The rows are exactly the rows of the by-source grid
 * (already filtered); the chart never recalculates a figure, it only scales the backend amounts.
 */
export function buildPerformanceChart(
  rows: readonly PerformanceSourceRow[],
  currency: string,
  view: 'Closed' | 'Open' | 'Combined',
  format: (amount: number, currency: string) => string,
): ChartRow[] {
  const inCurrency = rows.filter((r) => r.currency === currency);
  const showRealized = view !== 'Open';
  const showUnrealized = view !== 'Closed';
  const max = Math.max(
    0,
    ...inCurrency.flatMap((r) => [showRealized ? Math.abs(r.realized) : 0, showUnrealized ? Math.abs(r.unrealized) : 0]),
  );
  const seg = (key: string, label: string, tone: ChartTone, value: number): ChartSegment => ({
    key,
    label,
    text: format(value, currency),
    widthPct: max === 0 ? 0 : Math.max(Math.abs(value) === 0 ? 0 : 2, (Math.abs(value) / max) * 100),
    negative: value < 0,
    tone,
    value,
  });
  return inCurrency.map((r) => {
    const segments: ChartSegment[] = [];
    if (showRealized) segments.push(seg('realized', 'Realized', 'realized', r.realized));
    if (showUnrealized) segments.push(seg('unrealized', 'Unrealized', 'unrealized', r.unrealized));
    return {
      label: r.source,
      segments,
      summary: segments.map((s) => s.text).join(' | '),
    };
  });
}

/** Favorable vs Unfavorable close counts per closing Decision Source, from the rows the close grid is showing. */
export function buildCloseOutcomeChart(rows: readonly CloseDecisionRow[]): ChartRow[] {
  const bySource = new Map<string, { favorable: number; unfavorable: number; flat: number }>();
  for (const r of rows) {
    if (r.status !== 'Favorable' && r.status !== 'Unfavorable' && r.status !== 'Flat') continue;
    const entry = bySource.get(r.decisionSource) ?? { favorable: 0, unfavorable: 0, flat: 0 };
    if (r.status === 'Favorable') entry.favorable += 1;
    else if (r.status === 'Unfavorable') entry.unfavorable += 1;
    else entry.flat += 1;
    bySource.set(r.decisionSource, entry);
  }
  return [...bySource.entries()]
    .sort((a, b) => b[1].favorable + b[1].unfavorable + b[1].flat - (a[1].favorable + a[1].unfavorable + a[1].flat) || a[0].localeCompare(b[0]))
    .map(([label, c]) => {
      const total = c.favorable + c.unfavorable + c.flat;
      const seg = (key: string, name: string, tone: ChartTone, n: number): ChartSegment => ({
        key,
        label: name,
        text: `${n} ${name.toLowerCase()}`,
        widthPct: total === 0 ? 0 : (n / total) * 100,
        negative: false,
        tone,
        value: n,
      });
      return {
        label,
        segments: [
          seg('Favorable', 'Favorable', 'favorable', c.favorable),
          seg('Unfavorable', 'Unfavorable', 'unfavorable', c.unfavorable),
          ...(c.flat > 0 ? [seg('Flat', 'Flat', 'flat', c.flat)] : []),
        ].filter((s) => s.value > 0),
        summary: `${c.favorable} / ${c.unfavorable}${c.flat ? ` / ${c.flat}` : ''} of ${total}`,
      };
    });
}
