import { PerformanceRow } from '../../core/models/analytics.models';
import { CloseDecisionRow } from '../../core/models/portfolio.models';
import { finalActionReasonLabel, unavailableReasonLabel } from '../../core/close-decision-logic';
import { AnalyticsDetailsDialogData } from './analytics-details-dialog.component';

/** The two formatting calls the builders need (AnalyticsFormatService satisfies this; masking stays there). */
export interface DetailsFormatter {
  money(value: number, currency: string, signed?: boolean): string;
  pct(value: number | null, digits?: number, signed?: boolean): string;
}

const dash = (v: string | number | null | undefined): string => (v === null || v === undefined || v === '' ? '—' : String(v));
const days = (v: number | null): string => (v === null ? '—' : `${v} d`);

export function performanceDetails(r: PerformanceRow, f: DetailsFormatter): AnalyticsDetailsDialogData {
  const closed = r.status === 'Closed';
  return {
    title: `${r.ticker} · ${closed ? 'Closed transaction' : 'Open lot'}`,
    subtitle: `${r.companyName} · ${r.account} · ${r.role}`,
    sections: [
      {
        heading: 'Transaction',
        lines: [
          { label: 'Open date', value: dash(r.openDate) },
          { label: 'Close date', value: dash(r.closeDate) },
          { label: 'Age', value: days(r.ageDays) },
          { label: 'Since close', value: days(r.sinceCloseDays) },
          { label: 'Quantity', value: String(r.quantity) },
          { label: 'Currency', value: r.currency },
        ],
      },
      {
        heading: 'Decision Source',
        lines: [
          { label: 'Entry source', value: r.entrySource },
          { label: 'Closing source', value: dash(r.closingSource) },
          { label: 'Attributed to', value: r.attributionSource },
        ],
        note: closed ? 'Realized results are attributed to the closing source.' : 'Unrealized results are attributed to the entry source.',
      },
      {
        heading: closed ? 'Realized result' : 'Unrealized result',
        lines: [
          { label: 'Average cost', value: f.money(r.averageCost, r.currency), sensitive: true },
          {
            label: closed ? 'Closing price' : 'Current price',
            value: r.exitOrCurrentPrice === null ? 'Price unavailable' : f.money(r.exitOrCurrentPrice, r.currency),
            sensitive: true,
          },
          { label: 'Cost of quantity', value: f.money(r.averageCost * r.quantity, r.currency), sensitive: true },
          { label: 'Profit / loss', value: r.profitLoss === null ? 'Not valued' : f.money(r.profitLoss, r.currency, true), sensitive: true },
          { label: 'Profit / loss %', value: f.pct(r.profitLossPct, 2, true), sensitive: true },
          { label: 'Valuation basis', value: VALUATION[r.valuation] },
        ],
        note: 'Fees/commissions and currency conversion are not part of the recorded data, so they are not included.',
      },
    ],
  };
}

const VALUATION: Record<PerformanceRow['valuation'], string> = {
  Realized: 'Realized at the closing price',
  Live: 'Live quote',
  Manual: 'Manual valuation',
  PriceUnavailable: 'No live price; excluded from totals',
};

export function closeDecisionDetails(r: CloseDecisionRow, f: DetailsFormatter): AnalyticsDetailsDialogData {
  const fa = r.finalActionAtClose;
  const captured = fa?.status === 'Captured' && !!fa.label;
  const faLines = captured
    ? [
        { label: 'Final Action at Close', value: fa!.label!, testId: 'details-final-action' },
        { label: 'Evaluation session', value: dash(fa!.session) },
        { label: 'Evaluated at (UTC)', value: dash(fa!.evaluatedAtUtc) },
        { label: 'Role evaluated', value: dash(fa!.role) },
      ]
    : [
        { label: 'Final Action at Close', value: 'N/A', testId: 'details-final-action' },
        { label: 'Why', value: finalActionReasonLabel(fa?.reason ?? 'NotCaptured') },
      ];

  return {
    title: `${r.ticker} · Close decision`,
    subtitle: `${r.account} · ${r.role}`,
    sections: [
      {
        heading: 'Execution',
        lines: [
          { label: 'Close date', value: r.closeDate },
          { label: 'Age', value: days(r.ageDays) },
          { label: 'Since close', value: days(r.sinceCloseDays) },
          { label: 'Quantity sold', value: String(r.quantitySold) },
          { label: 'Close price', value: f.money(r.executionPrice, r.currency), sensitive: true },
          { label: 'Last price (current quote)', value: r.lastPrice === null ? 'Unavailable' : f.money(r.lastPrice, r.currency), sensitive: true },
          { label: 'Diff $ vs last price (Transactions DIFF $)', value: r.lastPriceDiff === null ? '—' : f.money(r.lastPriceDiff, r.currency, true), sensitive: true },
          { label: 'Closing source', value: r.decisionSource },
          { label: 'Entry source', value: r.entrySource },
        ],
      },
      {
        heading: 'Post-close outcome (price only, hypothetical)',
        lines: [
          { label: 'Outcome', value: r.status === 'Unavailable' ? `Unavailable: ${unavailableReasonLabel(r.reason)}` : r.status },
          { label: 'Evaluation date', value: dash(r.evaluationDate) },
          { label: 'Price at evaluation date', value: r.futurePrice === null ? '—' : f.money(r.futurePrice, r.currency), sensitive: true },
          { label: 'Post-close move', value: f.pct(r.postClosePct, 2, true), sensitive: true },
          { label: 'Avoided decline', value: f.pct(r.avoidedPct, 2, true), sensitive: true },
          { label: 'Avoided $ impact', value: r.avoidedValue === null ? '—' : f.money(r.avoidedValue, r.currency, true), sensitive: true },
        ],
        note: 'Not a realized result and not a recommendation.',
      },
      {
        heading: 'Final Action at Close (historical evidence)',
        lines: faLines,
        note: `Recorded before the trade and never changed${fa?.correctedSinceCapture ? '; the transaction was corrected after it was recorded and the original value is kept' : ''}. Missing evidence is N/A, not HOLD.`,
      },
    ],
  };
}
