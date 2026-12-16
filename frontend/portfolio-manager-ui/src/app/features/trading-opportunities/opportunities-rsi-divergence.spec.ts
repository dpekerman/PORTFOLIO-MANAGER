import { describe, expect, it } from 'vitest';
import { columnValue, sortRows } from './opportunities-logic';
import { opportunityRow } from './testing/opportunity-fixtures';

const evidence = (symbol: string, status: 'BullishDivergence' | 'BearishDivergence' | 'NoDivergence', direction: 'Bullish' | 'Bearish' | null) => ({
  symbol,
  status,
  direction,
  eventId: null,
  ruleVersion: 'RSI-DIV-1',
  confirmedSession: null,
  pivot1Date: null,
  pivot1Close: null,
  pivot1Rsi: null,
  pivot2Date: null,
  pivot2Close: null,
  pivot2Rsi: null,
  endedSession: null,
  statusReason: null,
  capturedAtUtc: null,
  lastValidatedAtUtc: null,
  evidenceHealth: 'Fresh',
  unavailableReason: null,
  isActionable: false,
  kind: 'TechnicalEvent',
});

describe('RSI divergence column (Trading Opportunities)', () => {
  it('reads its value only from the backend evidence; no evidence means no value', () => {
    const bull = opportunityRow('AAA.TO', { rsiDivergence: evidence('AAA.TO', 'BullishDivergence', 'Bullish') });
    const none = opportunityRow('BBB.TO');
    expect(columnValue(bull, 'rsiDivergence', 'Swing')).toBe('Bullish Divergence');
    expect(columnValue(none, 'rsiDivergence', 'Swing')).toBeNull();
  });

  it('sorts by the evidence label without touching scores or actions', () => {
    const rows = [
      opportunityRow('CCC.TO', { rsiDivergence: evidence('CCC.TO', 'NoDivergence', null) }),
      opportunityRow('AAA.TO', { rsiDivergence: evidence('AAA.TO', 'BearishDivergence', 'Bearish') }),
      opportunityRow('BBB.TO', { rsiDivergence: evidence('BBB.TO', 'BullishDivergence', 'Bullish') }),
    ];
    const before = rows.map((r) => [r.symbol, r.swing.score, r.candidateActions]);
    const sorted = sortRows(rows, { active: 'rsiDivergence', direction: 'asc' }, 'Swing', {}, undefined as never);
    expect(sorted.map((r) => r.symbol)).toEqual(['AAA.TO', 'BBB.TO', 'CCC.TO']);
    expect(rows.map((r) => [r.symbol, r.swing.score, r.candidateActions])).toEqual(before);
  });
});
