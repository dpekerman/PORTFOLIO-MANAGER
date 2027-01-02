import { describe, expect, it } from 'vitest';
import type { TechnicalStatusResult } from '../../core/models/portfolio.models';
import { GRID_REGISTRY } from '../../core/store/grid-registry';
import { resolveKeys } from '../../core/store/grid-column.store';
import {
  TECHNICAL_STATUS_LABELS,
  technicalStatusClass,
  filterByTechnicalStatus,
  technicalStatusExportFields,
  technicalStatusSortValue,
  technicalStatusTooltip,
  tradingOpportunitiesLink,
} from './technical-status';

const sample: TechnicalStatusResult = {
  status: 'ReversalDeveloping',
  label: 'Reversal Developing',
  priority: 5,
  reason: 'Constructive support test; reversal is not yet confirmed.',
  indicators: ['RSI 28.0', 'Trend: Oversold Reversal Watch'],
  dataSession: '2026-10-20',
  freshness: 'Fresh',
  conflicts: ['Oversold RSI does not offset structural damage.'],
};

describe('technical status presentation', () => {
  it('explains status, reason, indicators, EOD session, freshness and conflicts', () => {
    const text = technicalStatusTooltip(sample);
    expect(text).toContain('Reversal Developing — Constructive support test');
    expect(text).toContain('RSI 28.0 · Trend: Oversold Reversal Watch');
    expect(text).toContain('EOD session: 2026-10-20 · Evidence: Fresh');
    expect(text).toContain('Conflict: Oversold RSI does not offset structural damage.');
  });

  it('labels all six statuses and sorts by precedence with unknown last', () => {
    expect(Object.values(TECHNICAL_STATUS_LABELS)).toHaveLength(6);
    expect(technicalStatusClass('BearishTrendDamage')).toBe('wl-ts--bearish');
    expect(technicalStatusSortValue(sample)).toBe(5);
    expect(technicalStatusSortValue(null)).toBeGreaterThan(6);
  });
});

describe('watchlist Technical Status grid behaviour (#27)', () => {
  const status = (key: TechnicalStatusResult['status'], priority: number): TechnicalStatusResult => ({
    ...sample, status: key, label: TECHNICAL_STATUS_LABELS[key], priority,
  });
  const byTicker: Record<string, TechnicalStatusResult> = {
    AAA: status('BullishConfirmation', 4),
    BBB: status('BearishTrendDamage', 2),
    CCC: status('NeutralConsolidating', 6),
  };
  const rows = ['AAA', 'BBB', 'CCC', 'DDD'].map((symbol) => ({ item: { symbol } }));
  const lookup = (symbol: string) => byTicker[symbol] ?? null;

  it('links the far-left icon to Trading Opportunities filtered to that ticker', () => {
    expect(tradingOpportunitiesLink('ELVA.TO')).toEqual({
      commands: ['/trading-opportunities'],
      extras: { queryParams: { ticker: 'ELVA.TO' } },
    });
  });

  it('filters rows by status, and a blank filter keeps everything', () => {
    expect(filterByTechnicalStatus(rows, 'BearishTrendDamage', lookup).map((r) => r.item.symbol)).toEqual(['BBB']);
    expect(filterByTechnicalStatus(rows, '', lookup)).toHaveLength(4);
  });

  it('sorts by precedence rank with unevaluated rows last', () => {
    const sorted = [...rows].sort(
      (a, b) => technicalStatusSortValue(lookup(a.item.symbol)) - technicalStatusSortValue(lookup(b.item.symbol)),
    );
    expect(sorted.map((r) => r.item.symbol)).toEqual(['BBB', 'AAA', 'CCC', 'DDD']);
  });

  it('exports the status label and reason, blank when not evaluated', () => {
    expect(technicalStatusExportFields(byTicker['AAA'])).toEqual({
      'Technical Status': 'Bullish Confirmation',
      'Technical Status Reason': sample.reason,
    });
    expect(technicalStatusExportFields(null)).toEqual({ 'Technical Status': '', 'Technical Status Reason': '' });
  });
});

describe('watchlist grid registry (#27)', () => {
  const grid = GRID_REGISTRY.find((g) => g.id === 'watchlist')!;
  const keys = grid.columns.map((c) => c.key);

  it('replaces Role and Final Action with Tier and Technical Status, keeping every technical column', () => {
    expect(keys).not.toContain('role');
    expect(keys).not.toContain('finalAction');
    expect(keys).toEqual(
      expect.arrayContaining(['tier', 'technicalStatus', 'rsi', 'channel', 'priceStructure', 'buyScore', 'momentumShift', 'trendSetup', 'fibSwing', 'week52', 'analystTarget', 'fwdYieldPct']),
    );
  });

  it('keeps a saved layout: new columns slot in where the old ones were, and removed keys are dropped', () => {
    const saved = [
      { key: 'symbol', visible: true },
      { key: 'currency', visible: true },
      { key: 'role', visible: true },
      { key: 'gapStatus', visible: true },
      { key: 'finalAction', visible: true },
      { key: 'rsi', visible: false },
    ];
    const resolved = resolveKeys(grid, saved);
    expect(resolved).not.toContain('role');
    expect(resolved).not.toContain('finalAction');
    expect(resolved.indexOf('tier')).toBe(resolved.indexOf('currency') + 1);
    expect(resolved.indexOf('technicalStatus')).toBe(resolved.indexOf('gapStatus') + 1);
    expect(resolved).not.toContain('rsi');
  });
});
