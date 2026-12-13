import { PerformanceRow } from '../../core/models/analytics.models';
import { CloseDecisionRow } from '../../core/models/portfolio.models';
import { closeDecisionDetails, performanceDetails } from './analytics-details';

const f = {
  money: (v: number, c: string, signed = false) => `${signed && v > 0 ? '+' : ''}${c}${v}`,
  pct: (v: number | null) => (v === null ? 'N/A' : `${v}%`),
};

const close = (over: Partial<CloseDecisionRow> = {}): CloseDecisionRow =>
  ({
    transactionId: 1, ticker: 'AAA.TO', currency: 'CAD', decisionSource: 'Risk Control', entrySource: 'Catalyst', role: 'Swing',
    account: 'TFSA', closeDate: '2026-03-10', quantitySold: 10, executionPrice: 12, status: 'Favorable', reason: null,
    evaluationDate: '2026-03-17', futurePrice: 11, postClosePct: -8.3, avoidedPct: 8.3, avoidedValue: 10, ageDays: 64,
    sinceCloseDays: 112, finalActionAtClose: null, lastPrice: 30.08, lastPriceDiff: 1440, ...over,
  }) as CloseDecisionRow;

const lines = (d: ReturnType<typeof closeDecisionDetails>) => d.sections.flatMap((s) => s.lines);

describe('analytics details content', () => {
  it('shows missing FINAL ACTION evidence as N/A with the reason, never HOLD', () => {
    const d = closeDecisionDetails(close({ finalActionAtClose: { status: 'Unavailable', reason: 'NoPersistedEvaluation', correctedSinceCapture: false } }), f);
    const fa = lines(d).find((l) => l.testId === 'details-final-action')!;
    expect(fa.value).toBe('N/A');
    expect(lines(d).find((l) => l.label === 'Why')!.value).toContain('not a HOLD');
  });

  it('shows captured FINAL ACTION provenance and the correction note', () => {
    const d = closeDecisionDetails(
      close({ finalActionAtClose: { status: 'Captured', label: 'Trim', session: '2026-03-09', role: 'Swing', evaluatedAtUtc: '2026-03-10T02:00:00Z', correctedSinceCapture: true } }),
      f,
    );
    expect(lines(d).find((l) => l.testId === 'details-final-action')!.value).toBe('Trim');
    expect(lines(d).find((l) => l.label === 'Evaluation session')!.value).toBe('2026-03-09');
    expect(d.sections[2].note).toContain('corrected');
  });

  it('explains an unavailable outcome and keeps the hypothetical disclaimer', () => {
    const d = closeDecisionDetails(close({ status: 'Unavailable', reason: 'NoPriceHistory', postClosePct: null, avoidedPct: null, avoidedValue: null, futurePrice: null }), f);
    expect(lines(d).find((l) => l.label === 'Outcome')!.value).toContain('No price history');
    expect(d.sections[1].note).toContain('Not a realized result');
  });

  it('shows last price and the Transactions-equivalent diff next to the evaluation, or Unavailable without a quote', () => {
    const withQuote = lines(closeDecisionDetails(close(), f));
    expect(withQuote.find((l) => l.label.startsWith('Last price'))!.value).toBe('CAD30.08');
    expect(withQuote.find((l) => l.label.startsWith('Diff $'))!.value).toBe('+CAD1440');
    const none = lines(closeDecisionDetails(close({ lastPrice: null, lastPriceDiff: null }), f));
    expect(none.find((l) => l.label.startsWith('Last price'))!.value).toBe('Unavailable');
  });

  it('describes performance rows with valuation basis and the fee / FX limitation', () => {
    const row = {
      ticker: 'AAA.TO', companyName: 'AAA', account: 'TFSA', role: 'Swing', status: 'Open', currency: 'CAD', entrySource: 'Valuation',
      closingSource: null, attributionSource: 'Valuation', openDate: '2026-05-01', closeDate: null, ageDays: 60, sinceCloseDays: null,
      quantity: 100, averageCost: 10, exitOrCurrentPrice: null, profitLoss: null, profitLossPct: null, valuation: 'PriceUnavailable',
    } as PerformanceRow;
    const d = performanceDetails(row, f);
    const all = d.sections.flatMap((s) => s.lines);
    expect(all.find((l) => l.label === 'Current price')!.value).toBe('Price unavailable');
    expect(all.find((l) => l.label === 'Profit / loss')!.value).toBe('Not valued');
    expect(d.sections[2].note).toContain('Fees/commissions');
  });
});
