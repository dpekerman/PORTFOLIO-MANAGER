import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { finalActionReasonLabel, hasMixedCurrencies, sortCloseDecisionRows } from '../close-decision-logic';
import { CloseDecisionEffectiveness, CloseDecisionRow } from '../models/portfolio.models';
import { CloseDecisionApiService } from '../services/close-decision-api.service';
import { CloseDecisionStore } from './close-decision.store';

const row = (id: number, over: Partial<CloseDecisionRow> = {}): CloseDecisionRow => ({
  transactionId: id,
  ticker: `T${id}`,
  currency: 'CAD',
  decisionSource: 'Manual',
  role: 'Swing',
  closeDate: '2026-03-10',
  quantitySold: 100,
  executionPrice: 50,
  status: 'Favorable',
  reason: null,
  evaluationDate: '2026-03-17',
  futurePrice: 45,
  postClosePct: -10,
  avoidedPct: 10,
  avoidedValue: 500,
  account: 'TFSA',
  entrySource: 'Manual',
  ageDays: 64,
  sinceCloseDays: 10,
  finalActionAtClose: null,
  lastPrice: 45,
  lastPriceDiff: 500,
  ...over,
});

const pending = (id: number): CloseDecisionRow =>
  row(id, { status: 'Pending', postClosePct: null, avoidedPct: null, avoidedValue: null, futurePrice: null });

const response = (rows: CloseDecisionRow[]): CloseDecisionEffectiveness => ({
  role: 'All',
  period: '5D',
  groupBy: 'Source',
  toDate: '2026-06-30',
  customDate: null,
  summary: {
    totalCloses: rows.length,
    eligibleCount: rows.length,
    favorableCount: 0,
    unfavorableCount: 0,
    flatCount: 0,
    pendingCount: 0,
    unavailableCount: 0,
    excludedCount: 0,
    favorablePct: null,
    unfavorablePct: null,
    averageAvoidedDeclinePct: null,
    avoidedValueByCurrency: [],
  },
  breakdown: [],
  rows,
});

describe('close decision sorting', () => {
  const rows = [
    row(1, { postClosePct: -10, avoidedValue: 500 }),
    row(2, { postClosePct: 10, avoidedValue: -500, status: 'Unfavorable' }),
    pending(3),
    row(4, { postClosePct: -2.5, avoidedValue: 125 }),
  ];

  it('sorts numerically by signed post-close percentage and keeps unmeasured rows last in both directions', () => {
    expect(sortCloseDecisionRows(rows, 'pct', 'desc').map((r) => r.transactionId)).toEqual([2, 4, 1, 3]);
    expect(sortCloseDecisionRows(rows, 'pct', 'asc').map((r) => r.transactionId)).toEqual([1, 4, 2, 3]);
  });

  it('sorts by dollars when every measured row shares one currency', () => {
    expect(sortCloseDecisionRows(rows, 'amount', 'desc').map((r) => r.transactionId)).toEqual([1, 4, 2, 3]);
  });

  it('never ranks CAD and USD dollars together: dollar sorting falls back to percentage', () => {
    const mixed = [row(1, { currency: 'USD', avoidedValue: 9_000, postClosePct: -1 }), row(2, { avoidedValue: 100, postClosePct: -20 })];
    expect(hasMixedCurrencies(mixed)).toBe(true);
    expect(sortCloseDecisionRows(mixed, 'amount', 'desc').map((r) => r.transactionId)).toEqual([1, 2]);
  });

  it('does not count pending rows when deciding whether currencies are mixed', () => {
    expect(hasMixedCurrencies([row(1), { ...pending(2), currency: 'USD' }])).toBe(false);
  });
});

describe('FINAL ACTION AT TRADE tooltip wording', () => {
  it('says missing evidence is not a HOLD recommendation', () => {
    const text = finalActionReasonLabel('NoPersistedEvaluation');
    expect(text).toContain('missing evidence, not a HOLD recommendation');
    expect(text).toContain('No earlier evaluation was recorded');
  });
});

describe('CloseDecisionStore', () => {
  const api = { getEffectiveness: vi.fn() };

  beforeEach(() => {
    api.getEffectiveness.mockReset();
    TestBed.configureTestingModule({ providers: [{ provide: CloseDecisionApiService, useValue: api }] });
  });

  it('loads with the default query and exposes rows worst-outcome first', () => {
    api.getEffectiveness.mockReturnValue(of(response([row(1), row(2, { postClosePct: 10, status: 'Unfavorable' })])));
    const s = TestBed.inject(CloseDecisionStore);
    s.load();
    expect(api.getEffectiveness).toHaveBeenCalledWith(
      expect.objectContaining({ role: 'All', period: '5D', groupBy: 'Source' }),
    );
    expect(s.rows().map((r) => r.transactionId)).toEqual([2, 1]);
  });

  it('re-queries when role, period, grouping, to date or closed range change', () => {
    api.getEffectiveness.mockReturnValue(of(response([])));
    const s = TestBed.inject(CloseDecisionStore);
    s.setRole('Swing');
    s.setPeriod('30D');
    s.setGroupBy('Role');
    s.setToDate('2026-05-01');
    s.setClosedRange('2026-01-01', '2026-03-31');
    expect(api.getEffectiveness).toHaveBeenLastCalledWith({
      role: 'Swing',
      period: '30D',
      groupBy: 'Role',
      toDate: '2026-05-01',
      customDate: null,
      closedFrom: '2026-01-01',
      closedTo: '2026-03-31',
    });
  });

  it('does not request Custom without a date, then requests once a date is chosen', () => {
    api.getEffectiveness.mockReturnValue(of(response([])));
    const s = TestBed.inject(CloseDecisionStore);
    s.setPeriod('Custom');
    expect(s.customDateMissing()).toBe(true);
    expect(api.getEffectiveness).not.toHaveBeenCalled();
    s.setCustomDate('2026-04-30');
    expect(api.getEffectiveness).toHaveBeenCalledWith(expect.objectContaining({ period: 'Custom', customDate: '2026-04-30' }));
  });

  it('does not request an inverted closed range', () => {
    const s = TestBed.inject(CloseDecisionStore);
    s.setClosedRange('2026-04-01', '2026-03-01');
    expect(s.rangeInvalid()).toBe(true);
    expect(api.getEffectiveness).not.toHaveBeenCalled();
  });

  it('sorting is local and never triggers a request', () => {
    api.getEffectiveness.mockReturnValue(of(response([row(1), row(2, { postClosePct: 5, status: 'Unfavorable' })])));
    const s = TestBed.inject(CloseDecisionStore);
    s.load();
    s.setSort('pct', 'asc');
    expect(s.rows().map((r) => r.transactionId)).toEqual([1, 2]);
    expect(api.getEffectiveness).toHaveBeenCalledTimes(1);
  });

  it('reports a load failure without throwing', () => {
    api.getEffectiveness.mockReturnValue(throwError(() => new Error('boom')));
    const s = TestBed.inject(CloseDecisionStore);
    s.load();
    expect(s.error()).toBe('Could not load close decision effectiveness.');
    expect(s.loading()).toBe(false);
  });
});
