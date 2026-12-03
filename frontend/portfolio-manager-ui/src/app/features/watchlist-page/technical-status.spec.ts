import { describe, expect, it } from 'vitest';
import type { TechnicalStatusResult } from '../../core/models/portfolio.models';
import { GRID_REGISTRY } from '../../core/store/grid-registry';
import { resolveKeys } from '../../core/store/grid-column.store';
import {
  TECHNICAL_STATUS_LABELS,
  technicalStatusClass,
  technicalStatusSortValue,
  technicalStatusTooltip,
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
