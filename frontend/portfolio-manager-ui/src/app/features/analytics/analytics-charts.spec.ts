import { PerformanceSourceRow } from '../../core/models/analytics.models';
import { CloseDecisionRow } from '../../core/models/portfolio.models';
import { buildCloseOutcomeChart, buildPerformanceChart } from './analytics-charts';

const src = (over: Partial<PerformanceSourceRow>): PerformanceSourceRow => ({
  source: 'Catalyst',
  currency: 'CAD',
  closedCount: 1,
  winCount: 1,
  winRatePct: 100,
  averageReturnPct: 5,
  averageHoldingDays: 10,
  realized: 100,
  openCount: 1,
  unrealized: -50,
  ...over,
});

const close = (id: number, source: string, status: CloseDecisionRow['status']): CloseDecisionRow =>
  ({ transactionId: id, decisionSource: source, status }) as CloseDecisionRow;

const money = (a: number, c: string): string => `${c}${a}`;

describe('analytics charts (view models over the grid rows)', () => {
  it('scales realized and unrealized to the largest amount and never mixes currencies', () => {
    const rows = [src({}), src({ source: 'Rebalance', realized: 50, unrealized: 25 }), src({ source: 'US', currency: 'USD', realized: 9999 })];
    const chart = buildPerformanceChart(rows, 'CAD', 'Combined', money);

    expect(chart.map((r) => r.label)).toEqual(['Catalyst', 'Rebalance']);
    const [catalyst, rebalance] = chart;
    expect(catalyst.segments.find((s) => s.key === 'realized')!.widthPct).toBe(100);
    expect(catalyst.segments.find((s) => s.key === 'unrealized')!.negative).toBe(true);
    expect(catalyst.segments.find((s) => s.key === 'unrealized')!.widthPct).toBe(50);
    expect(rebalance.segments.find((s) => s.key === 'realized')!.widthPct).toBe(50);
  });

  it('shows only the realized series for Closed and only unrealized for Open', () => {
    const rows = [src({})];
    expect(buildPerformanceChart(rows, 'CAD', 'Closed', money)[0].segments.map((s) => s.key)).toEqual(['realized']);
    expect(buildPerformanceChart(rows, 'CAD', 'Open', money)[0].segments.map((s) => s.key)).toEqual(['unrealized']);
  });

  it('counts favorable and unfavorable closes per source and ignores pending / unavailable closes', () => {
    const chart = buildCloseOutcomeChart([
      close(1, 'Risk Control', 'Favorable'),
      close(2, 'Risk Control', 'Unfavorable'),
      close(3, 'Risk Control', 'Pending'),
      close(4, 'Manual', 'Favorable'),
      close(5, 'Manual', 'Unavailable'),
    ]);

    const risk = chart.find((r) => r.label === 'Risk Control')!;
    expect(risk.summary).toBe('1 / 1 of 2');
    expect(risk.segments.map((s) => [s.key, s.widthPct])).toEqual([['Favorable', 50], ['Unfavorable', 50]]);
    expect(chart.find((r) => r.label === 'Manual')!.summary).toBe('1 / 0 of 1');
  });

  it('is empty for no rows', () => {
    expect(buildPerformanceChart([], 'CAD', 'Closed', money)).toEqual([]);
    expect(buildCloseOutcomeChart([])).toEqual([]);
  });
});
