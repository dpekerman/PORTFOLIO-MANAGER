import { TradingDecisionRow } from '../../core/models/portfolio.models';
import {
  buildTradingDecisionExport,
  safeSpreadsheetText,
} from './trading-decisions-export';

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

  it('exports visible resistance and stop-only personal evidence from one row snapshot', () => {
    const row = {
      quote: {
        price: 2996.39,
        currency: 'CAD',
        providerPriceAtUtc: '2027-01-01T20:00:00Z',
      },
      levels: { resistance: 3000 },
      resistanceTechnicalLevel: { anchorPrice: 3100 },
      targetTechnicalLevel: {
        anchorPrice: 2920,
        kind: 'PersonalInvalidation',
        label: 'My stop / invalidation',
        currency: 'CAD',
        triggerDirection: 'Down',
        distancePct: -2.55,
      },
      decisionStatus: 'WAIT',
      shortNextCondition: 'Watch protective level at C$2,920',
      manualPlans: [{
        manualAction: 'Protect profits',
        intent: 'PROTECT',
        entryPrice: null,
        targetPrice: null,
        stopPrice: 2920,
        entryDirection: null,
        targetDirection: null,
        stopDirection: 'Down',
        percentage: 25,
        quantity: 10,
        notes: 'Preserve this note',
      }],
    } as unknown as TradingDecisionRow;
    const exported = new Map(
      buildTradingDecisionExport([row]).map((column) => [column.header, column.cells[0]]),
    );

    expect(exported.get('Resistance')).toBe(3100);
    expect(exported.get('My Level')).toBe(2920);
    expect(exported.get('My Level Type')).toBe('My stop / invalidation');
    expect(exported.get('My Level Direction')).toBe('Down');
    expect(exported.get('My Level Signed Distance %')).toBe(-2.55);
    expect(exported.get('Saved Personal Stop')).toBe(2920);
    expect(exported.get('Percentage')).toBe(25);
    expect(exported.get('Quantity')).toBe(10);
    expect(exported.get('Personal Notes')).toBe('Preserve this note');
    expect(exported.get('Next Condition')).toBe('Watch protective level at C$2,920');
  });

  it('exports the same technical status wording the grid shows', () => {
    const row = {
      quote: { price: 1, currency: 'CAD' },
      decisionStatus: 'CONDITION FAILED',
      statusSource: 'Technical',
      manualPlans: [],
    } as unknown as TradingDecisionRow;
    const exported = new Map(
      buildTradingDecisionExport([row]).map((column) => [column.header, column.cells[0]]),
    );

    expect(exported.get('Status')).toBe('SETUP FAILED');
    expect(exported.get('Status Source')).toBe('Technical setup');
    expect(exported.get('Personal Status')).toBeNull();
  });
});
