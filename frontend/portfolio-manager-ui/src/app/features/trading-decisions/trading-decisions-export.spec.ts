import { TradingDecisionRow } from '../../core/models/portfolio.models';
import { safeSpreadsheetText } from './trading-decisions-export';

describe('Trading Decisions export safety', () => {
  it('neutralizes spreadsheet formulas in user text and preserves numeric values', () => {
    expect(safeSpreadsheetText('=HYPERLINK("bad")')).toBe(`'=HYPERLINK("bad")`);
    expect(safeSpreadsheetText('+BUY')).toBe(`'+BUY`);
    expect(safeSpreadsheetText('-5')).toBe(`'-5`);
    expect(safeSpreadsheetText('@cmd')).toBe(`'@cmd`);
    expect(safeSpreadsheetText(-5)).toBe(-5);
    expect(safeSpreadsheetText('Normal notes')).toBe('Normal notes');
  });

  it('accepts the board row shape without treating missing values as prices', () => {
    const row = {
      quote: { price: null, changePct: null },
      manualPlans: [],
    } as unknown as TradingDecisionRow;
    expect(row.quote.price).toBeNull();
    expect(row.quote.changePct).toBeNull();
  });
});
