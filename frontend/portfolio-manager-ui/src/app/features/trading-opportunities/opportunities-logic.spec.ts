import { describe, expect, it } from 'vitest';
import { OpportunityConfig } from '../../core/models/opportunities.models';
import { DEFAULT_OPPORTUNITY_VIEW, OpportunityView } from '../../core/store/opportunities.store';
import {
  OpportunityFilterInput,
  candidateActionLabel,
  candidateFor,
  columnValue,
  companyNameForDisplay,
  exclusionSummary,
  filterRows,
  finalActionFilterLabel,
  fitFor,
  fitReasonLabel,
  heatClass,
  isUnscorable,
  isWeak,
  manualRewardRisk,
  manualRScenarioKey,
  marketRFor,
  setupQualityFor,
  opportunityExportColumns,
  opportunityExportRows,
  reasonCategory,
  reasonLabel,
  sectorHeatClass,
  sectorHeatText,
  sortRows,
} from './opportunities-logic';
import {
  candidateActions,
  opportunityRow,
  scoreSummary,
  setupQualityFixture,
  unscorable,
} from './testing/opportunity-fixtures';

const config = { attractiveMin: 72, moderateMin: 55 } as OpportunityConfig;

function input(
  view: Partial<OpportunityView> = {},
  extra: Partial<OpportunityFilterInput> = {},
): OpportunityFilterInput {
  return {
    view: { ...DEFAULT_OPPORTUNITY_VIEW, ...view },
    search: '',
    reasonFilter: null,
    config,
    ...extra,
  };
}

const strong = opportunityRow('AAA', { swing: scoreSummary({ score: 81 }) });
const moderate = opportunityRow('BBB', { swing: scoreSummary({ score: 60, band: 'Moderate' }) });
const weak = opportunityRow('CCC', { swing: scoreSummary({ score: 21, band: 'Weak' }) });
const noSetup = opportunityRow('DDD', {
  swing: unscorable('NoStructuralTarget'),
  strategic: scoreSummary({ score: 76 }),
});
const stale = opportunityRow('EEE', { swing: unscorable('StaleScan') });
const rows = [strong, moderate, weak, noSetup, stale];

describe('opportunities-logic score filter (C2)', () => {
  it('sorts advisory quality with unavailable last and filters each perspective by its own setup', () => {
    const sample = [
      opportunityRow('POOR', { setupQuality: setupQualityFixture({ status: 'Poor' }) }),
      opportunityRow('NA'),
      opportunityRow('GOOD', { setupQuality: setupQualityFixture() }),
    ];
    expect(
      sortRows(sample, { active: 'setupQuality', direction: 'desc' }, 'Swing').map(
        (row) => row.symbol,
      ),
    ).toEqual(['GOOD', 'POOR', 'NA']);
    expect(
      filterRows(sample, input({ setupQuality: ['Good'], scoreFilter: 'all' })).map(
        (row) => row.symbol,
      ),
    ).toEqual(['GOOD']);
    // Strategic reads strategicSetupQuality, which these Swing-only rows do not have.
    expect(
      filterRows(
        sample,
        input({ perspective: 'Strategic', setupQuality: ['Good'], scoreFilter: 'all' }),
      ),
    ).toHaveLength(0);
    const strategic = [
      opportunityRow('SGOOD', { strategicSetupQuality: setupQualityFixture() }),
      opportunityRow('SNA'),
    ];
    expect(
      filterRows(
        strategic,
        input({ perspective: 'Strategic', setupQuality: ['Good'], scoreFilter: 'all' }),
      ).map((row) => row.symbol),
    ).toEqual(['SGOOD']);
  });

  it('keeps deferred ETF rows under All and exposes the exact deferral reason', () => {
    const fund = opportunityRow('ETF', {
      swing: scoreSummary({
        score: null,
        status: 'NotEvaluated',
        reasonCodes: ['EtfScoringDeferred'],
      }),
    });
    expect(filterRows([fund], input({ scoreFilter: 'all' }))).toEqual([fund]);
    expect(reasonLabel('EtfScoringDeferred')).toContain('ETF scoring deferred');
  });
  it('hides unscorable Swing rows at the default threshold but counts them by reason', () => {
    const i = input();
    expect(filterRows(rows, i).map((r) => r.symbol)).toEqual(['AAA']);
    const s = exclusionSummary(rows, i);
    expect(s).toMatchObject({
      total: 5,
      shown: 1,
      belowThreshold: 2,
      unscorable: 2,
      filteredOut: 0,
    });
    expect(s.reasons).toEqual([
      { category: 'setup', code: 'NoStructuralTarget', label: 'No structural target', count: 1 },
      { category: 'stale', code: 'StaleScan', label: 'Stale technical scan', count: 1 },
    ]);
  });

  it('uses config thresholds, not literals', () => {
    const i = input(
      { scoreFilter: 'attractive' },
      { config: { attractiveMin: 55, moderateMin: 20 } as OpportunityConfig },
    );
    expect(filterRows(rows, i).map((r) => r.symbol)).toEqual(['AAA', 'BBB']);
  });

  it('shows unscorable rows under All scores or Show unavailable', () => {
    expect(filterRows(rows, input({ scoreFilter: 'all' })).length).toBe(5);
    expect(
      filterRows(rows, input({ scoreFilter: 'scored', showUnavailable: true })).length,
    ).toBe(5);
  });

  it('never lists unscored rows under a score-threshold filter, even with Show unavailable', () => {
    for (const scoreFilter of ['attractive', 'strong'] as const) {
      const shown = filterRows(rows, input({ scoreFilter, showUnavailable: true }));
      expect(shown.every((r) => r.swing.score !== null)).toBe(true);
    }
  });

  it('Strong keeps only scores of 80 or more', () => {
    const i = input(
      { scoreFilter: 'strong' },
      { config: { attractiveMin: 70, moderateMin: 52 } as OpportunityConfig },
    );
    expect(filterRows(rows, i).every((r) => (r.swing.score ?? 0) >= 80)).toBe(true);
  });

  it('keeps the independently available Strategic score for a row whose Swing is unscorable', () => {
    const i = input({ perspective: 'Strategic' });
    expect(filterRows([noSetup], i).map((r) => r.symbol)).toEqual(['DDD']);
  });

  it('separates Weak from Unscorable', () => {
    for (const r of rows) {
      expect(isWeak(r.swing) && isUnscorable(r.swing)).toBe(false);
    }
    expect(rows.filter((r) => isWeak(r.swing)).map((r) => r.symbol)).toEqual(['CCC']);
    expect(rows.filter((r) => isUnscorable(r.swing)).map((r) => r.symbol)).toEqual(['DDD', 'EEE']);
  });

  it('reason chip filter shows only unscorable rows of that category', () => {
    expect(filterRows(rows, input({}, { reasonFilter: 'setup' })).map((r) => r.symbol)).toEqual([
      'DDD',
    ]);
  });

  it('counts and filters the most specific setup reason without changing the category filter', () => {
    const missingStop = opportunityRow('MISS', {
      swing: {
        ...unscorable('NoValidStop'),
        reasonCodes: ['NoValidStop', 'DynamicStopMissing', 'MissingEssential:S6'],
      },
    });
    const atEntry = opportunityRow('ATENTRY', {
      swing: {
        ...unscorable('NoValidStop'),
        reasonCodes: ['NoValidStop', 'StopAtOrAboveEntry', 'MissingEssential:S6'],
      },
    });

    expect(exclusionSummary([missingStop, atEntry], input()).reasons).toEqual([
      {
        category: 'setup',
        code: 'DynamicStopMissing',
        label: 'No active signal stop (none is invented)',
        count: 1,
      },
      {
        category: 'setup',
        code: 'StopAtOrAboveEntry',
        label: 'Signal stop at or above entry',
        count: 1,
      },
    ]);
    expect(
      filterRows([missingStop, atEntry], input({}, { reasonFilter: 'DynamicStopMissing' })).map(
        (r) => r.symbol,
      ),
    ).toEqual(['MISS']);
    expect(
      filterRows([missingStop, atEntry], input({}, { reasonFilter: 'setup' })).map((r) => r.symbol),
    ).toEqual(['MISS', 'ATENTRY']);
  });

  it('applies industry, risk, account, role, and freshness filters together', () => {
    const match = opportunityRow('MATCH', {
      industry: 'Railroads',
      risk: { ...opportunityRow('MATCH').risk, category: 'Medium' },
      accounts: ['TFSA'],
      roles: ['Swing'],
      watchlistRole: null,
    });
    const excluded = opportunityRow('EXCLUDED', {
      industry: 'Banks',
      risk: { ...opportunityRow('EXCLUDED').risk, category: 'High' },
      accounts: ['RRSP'],
      roles: ['Strategic'],
      freshness: { ...opportunityRow('EXCLUDED').freshness, isStale: true },
    });
    const filters = {
      industries: ['Railroads'],
      riskCategories: ['Medium' as const],
      accounts: ['TFSA'],
      roles: ['Swing'],
      freshness: 'current' as const,
      scoreFilter: 'all' as const,
    };

    expect(filterRows([match, excluded], input(filters)).map((r) => r.symbol)).toEqual(['MATCH']);
    expect(
      filterRows([match, excluded], input({ freshness: 'stale', scoreFilter: 'all' })).map(
        (r) => r.symbol,
      ),
    ).toEqual(['EXCLUDED']);
  });

  it('verified only excludes provisional scores', () => {
    const prov = opportunityRow('FFF', {
      swing: scoreSummary({ score: 90, status: 'Provisional', completenessPct: 80 }),
    });
    expect(filterRows([strong, prov], input({ verifiedOnly: true })).map((r) => r.symbol)).toEqual([
      'AAA',
    ]);
    expect(heatClass(prov.swing)).toContain('heat--provisional');
  });

  it('categorises reasons with identity > stale > setup > missing precedence', () => {
    expect(reasonCategory(['NoValidStop', 'StaleScan'])).toBe('stale');
    expect(reasonCategory(['IdentityUnresolved', 'StaleScan'])).toBe('identity');
    expect(reasonCategory(['MissingEssential:TR'])).toBe('missing');
    expect(reasonCategory([])).toBe('other');
  });

  it('explains unavailable and invalid technical inputs in readable labels', () => {
    expect(reasonLabel('VolumeUnavailable')).toBe('Volume data is unavailable');
    expect(reasonLabel('InvalidChangePercent')).toBe(
      'Daily change is outside the valid price range',
    );
    expect(reasonLabel('ScanBeforeSessionClose')).toBe(
      'Scan timestamp predates the exchange session close',
    );
    expect(reasonLabel('SectorHeat20D:Unmapped')).toBe('Sector benchmark is not mapped');
  });
});

describe('opportunities-logic sector heat', () => {
  it('keeps relative-return text independent from absolute benchmark-momentum colour', () => {
    const pos = { ...opportunityRow('A').sectorHeat, benchmarkReturnPct: -2.1 };
    expect(sectorHeatText(pos)).toBe('\u25B2 +2.7 pp');
    expect(sectorHeatClass(pos)).toBe('sector-heat-badge sh--benchmark-weak');
    const neg = {
      ...pos,
      diffPp: -4.1,
      direction: 'Negative' as const,
      benchmarkReturnPct: 5.2,
      intensity: 3,
    };
    expect(sectorHeatText(neg)).toBe('\u25BC \u22124.1 pp');
    expect(sectorHeatClass(neg)).toBe('sector-heat-badge sh--benchmark-strong');
    const neutral = { ...pos, diffPp: 0.3, direction: 'Neutral' as const, benchmarkReturnPct: 0 };
    expect(sectorHeatClass(neutral)).toBe('sector-heat-badge sh--benchmark-neutral');
    const unmapped = {
      ...pos,
      diffPp: null,
      status: 'Unmapped' as const,
      direction: 'None' as const,
      benchmarkReturnPct: null,
    };
    expect(sectorHeatText(unmapped)).toBe('Unavailable');
    expect(sectorHeatClass(unmapped)).toBe('sector-heat-badge sh--unavailable');
  });
});

describe('#25 Candidate Action vs Holding Action', () => {
  const held = opportunityRow('HLD', {
    owned: true,
    roles: ['Core'],
    watchlistRole: 'Swing',
    candidateActions: candidateActions(
      { label: 'Hold / No Add', fit: 'NoAdd' },
      { label: 'STARTER ENTRY', fit: 'Eligible' },
    ),
    finalAction: {
      ...opportunityRow('HLD').finalAction,
      label: 'Hold / Add If Underweight',
    },
  });
  const unowned = opportunityRow('NEW', {
    candidateActions: candidateActions(
      { label: 'ENTRY CANDIDATE', fit: 'Eligible' },
      { label: 'WAIT FOR PULLBACK', fit: 'Review' },
    ),
  });
  const legacy = opportunityRow('OLD');

  it('follows the selected tab, not the Watchlist or held role', () => {
    expect(candidateActionLabel(held, 'Swing')).toBe('Hold / No Add');
    expect(candidateActionLabel(held, 'Strategic')).toBe('STARTER ENTRY');
    expect(candidateActionLabel(unowned, 'Swing')).toBe('ENTRY CANDIDATE');
    expect(candidateActionLabel(unowned, 'Strategic')).toBe('WAIT FOR PULLBACK');
  });

  it('shows "Not evaluated — refresh" for snapshots without candidate evaluations', () => {
    expect(candidateFor(legacy, 'Swing')).toBeNull();
    expect(candidateActionLabel(legacy, 'Strategic')).toBe('Not evaluated — refresh');
    expect(columnValue(legacy, 'candidateAction', 'Swing')).toBeNull();
  });

  it('takes Portfolio Fit (and the weight / headroom columns) from the selected role', () => {
    expect(fitFor(held, 'Swing').status).toBe('NoAdd');
    expect(fitFor(held, 'Strategic').status).toBe('Eligible');
    expect(columnValue(held, 'weightPct', 'Swing')).toBe(4);
    expect(columnValue(held, 'weightPct', 'Strategic')).toBe(12);
    expect(fitFor(legacy, 'Swing')).toBe(legacy.fit);
  });

  it('keeps Holding Action to held securities: N/A when not owned, role from the portfolio', () => {
    expect(finalActionFilterLabel(unowned)).toBe('N/A');
    expect(columnValue(unowned, 'finalAction', 'Swing')).toBeNull();
    expect(finalActionFilterLabel(held)).toBe('Hold / Add If Underweight');
    expect(columnValue(held, 'heldRole', 'Swing')).toBe('Core');
    expect(columnValue(unowned, 'heldRole', 'Swing')).toBeNull();
  });

  it('filters and sorts Candidate Action and Fit per tab', () => {
    const all = [held, unowned, legacy];
    const swingView = { perspective: 'Swing' as const, scoreFilter: 'all' as const };
    const strategicView = { perspective: 'Strategic' as const, scoreFilter: 'all' as const };

    const swingNoAdd = filterRows(all, input({ ...swingView, fit: ['NoAdd'] }));
    expect(swingNoAdd.map((r) => r.symbol)).toEqual(['HLD']);
    const strategicReview = filterRows(all, input({ ...strategicView, fit: ['Review'] }));
    expect(strategicReview.map((r) => r.symbol)).toEqual(['NEW']);

    const entryOnly = filterRows(all, input({ ...swingView, candidateActionLabels: ['ENTRY CANDIDATE'] }));
    expect(entryOnly.map((r) => r.symbol)).toEqual(['NEW']);
    const notEvaluated = filterRows(
      all,
      input({ ...strategicView, candidateActionLabels: ['Not evaluated — refresh'] }),
    );
    expect(notEvaluated.map((r) => r.symbol)).toEqual(['OLD']);

    const sorted = sortRows(all, { active: 'candidateAction', direction: 'asc' }, 'Swing');
    expect(sorted.map((r) => r.symbol)).toEqual(['NEW', 'HLD', 'OLD']);
  });

  it('exports the selected tab and the renamed Holding Action', () => {
    const columns = opportunityExportColumns({ visibleOnly: false, visibleKeys: [], includeAccounts: false });
    const headers = columns.map((c) => c.header);
    expect(headers).not.toContain('Final Action');
    for (const h of ['Candidate Action', 'Evaluation Role', 'Holding Action', 'Held Role', 'Portfolio Fit'])
      expect(headers).toContain(h);

    const at = (h: string) => headers.indexOf(h);
    const swing = opportunityExportRows([held, unowned, legacy], columns, {}, 'Swing');
    const strategic = opportunityExportRows([held], columns, {}, 'Strategic');
    expect(swing.map((r) => r[at('Candidate Action')])).toEqual([
      'Hold / No Add',
      'ENTRY CANDIDATE',
      'Not evaluated — refresh',
    ]);
    expect(swing.map((r) => r[at('Evaluation Role')])).toEqual(['Swing', 'Swing', 'Swing']);
    expect(strategic[0][at('Candidate Action')]).toBe('STARTER ENTRY');
    expect(strategic[0][at('Portfolio Fit')]).toBe('Eligible');
    expect(swing[1][at('Holding Action')]).toBe('N/A');
    expect(swing[0][at('Held Role')]).toBe('Core');

    const visible = opportunityExportColumns({ visibleOnly: true, visibleKeys: ['symbol'], includeAccounts: false });
    expect(visible.map((c) => c.header)).not.toContain('Candidate Action');
    const withCandidate = opportunityExportColumns({
      visibleOnly: true,
      visibleKeys: ['candidateAction'],
      includeAccounts: false,
    });
    expect(withCandidate.map((c) => c.header)).toContain('Candidate Action');
  });
});

describe('opportunities-logic sorting and export', () => {
  it('sorts by numeric listing swing low and exports a CAD range without leaking underlying evidence', () => {
    const fib = {
      symbol: 'ABC.TO', currency: 'CAD', swingLow: 34.54, swingHigh: 54.17,
      lowDate: '2026-11-12', highDate: '2026-10-12', fib38_2: 46, fib50: 44, fib61_8: 42, fib78_6: 38,
    };
    const rows = [
      opportunityRow('CDR.TO', { fibonacciSwing: { ...fib, symbol: 'CDR', currency: 'USD' } }),
      opportunityRow('ABC.TO', { fibonacciSwing: fib }),
      opportunityRow('XYZ.TO', { fibonacciSwing: { ...fib, symbol: 'XYZ.TO', swingLow: 9 } }),
    ];
    const sorted = sortRows(rows, { active: 'fibSwing', direction: 'asc' }, 'Swing');
    expect(sorted.map((row) => row.symbol)).toEqual(['XYZ.TO', 'ABC.TO', 'CDR.TO']);
    const columns = opportunityExportColumns({ visibleOnly: true, visibleKeys: ['fibSwing'], includeAccounts: false });
    const index = columns.findIndex((column) => column.header === 'FIB Swing High/Low');
    expect(opportunityExportRows(sorted, columns).map((cells) => cells[index])).toEqual([
      'C$9.00 → C$54.17', 'C$34.54 → C$54.17', 'N/A',
    ]);
    expect(opportunityExportColumns({ visibleOnly: true, visibleKeys: ['symbol'], includeAccounts: false }))
      .not.toContainEqual(expect.objectContaining({ header: 'FIB Swing High/Low' }));
  });
  it('does not repeat a ticker as a company description in the UI or export', () => {
    expect(companyNameForDisplay('ABC.TO', 'ABC.TO')).toBeNull();
    expect(companyNameForDisplay('ABC.TO', '  abc.to  ')).toBeNull();
    expect(companyNameForDisplay('ABC.TO', 'ABC Railways')).toBe('ABC Railways');

    const row = opportunityRow('ABC.TO', { companyName: 'ABC.TO' });
    const columns = opportunityExportColumns({
      visibleOnly: false,
      visibleKeys: [],
      includeAccounts: false,
    });
    const companyColumn = columns.findIndex((column) => column.header === 'Company');
    expect(opportunityExportRows([row], columns)[0][companyColumn]).toBeNull();
  });

  it('sorts nulls last in both directions with symbol tie-break', () => {
    const desc = sortRows(rows, { active: 'score', direction: 'desc' }, 'Swing').map(
      (r) => r.symbol,
    );
    expect(desc).toEqual(['AAA', 'BBB', 'CCC', 'DDD', 'EEE']);
    const asc = sortRows(rows, { active: 'score', direction: 'asc' }, 'Swing').map((r) => r.symbol);
    expect(asc).toEqual(['CCC', 'BBB', 'AAA', 'DDD', 'EEE']);
  });

  it('sorts the active Strategic score profile with unavailable values last and stable symbols', () => {
    const strategicRows = [
      opportunityRow('ZZZ', { strategic: scoreSummary({ score: 72 }) }),
      opportunityRow('AAA', { strategic: scoreSummary({ score: 72 }) }),
      opportunityRow('MISS', { strategic: unscorable('FundamentalsMissing') }),
      opportunityRow('HIGH', { strategic: scoreSummary({ score: 84 }) }),
    ];
    expect(
      sortRows(strategicRows, { active: 'score', direction: 'desc' }, 'Strategic').map(
        (r) => r.symbol,
      ),
    ).toEqual(['HIGH', 'AAA', 'ZZZ', 'MISS']);
  });

  it('reads Market R and Setup Quality from the active perspective setup', () => {
    const structure = {
      status: 'Good',
      policyVersion: 'pm029-strategic-structure-v1',
      policyApproved: true,
      marketRewardRisk: 3.5,
      reasonCodes: [],
    } as unknown as NonNullable<typeof strong.strategicSetupQuality>;
    const row = { ...strong, strategicSetupQuality: structure };

    expect(columnValue(row, 'rr', 'Strategic')).toBe(3.5);
    expect(columnValue(row, 'rr', 'Swing')).toBe(strong.setup.rewardRisk);
    expect(columnValue(row, 'setupQuality', 'Strategic')).toBe(2);
    expect(setupQualityFor(row, 'Swing')).toBe(strong.setupQuality);
    expect(marketRFor({ ...strong, strategicSetupQuality: null }, 'Strategic')).toBeNull();
    expect(
      columnValue({ ...strong, strategicSetupQuality: null }, 'setupQuality', 'Strategic'),
    ).toBeNull();
  });

  it('keeps Market R and a valid Manual R scenario separate for sorting and export', () => {
    const scenario = {
      [manualRScenarioKey('AAA', 'Swing')]: { entry: 100, stop: 90, target: 130 },
      [manualRScenarioKey('AAA', 'Strategic')]: { entry: 100, stop: 90, target: 110 },
    };
    expect(manualRewardRisk(scenario[manualRScenarioKey('AAA', 'Swing')])).toBe(3);
    expect(manualRewardRisk({ entry: 100, stop: 100, target: 130 })).toBeNull();
    expect(columnValue(strong, 'rr', 'Swing')).toBe(strong.setup.rewardRisk);
    expect(
      columnValue(strong, 'manualR', 'Swing', scenario[manualRScenarioKey('AAA', 'Swing')]),
    ).toBe(3);

    const ordered = sortRows(
      [strong, opportunityRow('LOW')],
      { active: 'manualR', direction: 'desc' },
      'Swing',
      scenario,
    );
    expect(ordered.map((row) => row.symbol)).toEqual(['AAA', 'LOW']);

    const columns = opportunityExportColumns({
      visibleOnly: true,
      visibleKeys: ['rr', 'manualR'],
      includeAccounts: false,
    });
    expect(columns.map((column) => column.header)).toContain('Market R');
    expect(columns.map((column) => column.header)).toContain('Manual R');
    const values = opportunityExportRows([strong], columns, scenario, 'Swing')[0];
    expect(values[columns.findIndex((column) => column.header === 'Market R')]).toBe(
      strong.setup.rewardRisk,
    );
    expect(values[columns.findIndex((column) => column.header === 'Manual R')]).toBe(3);
    expect(
      opportunityExportRows([strong], columns, scenario, 'Strategic')[0][
        columns.findIndex((column) => column.header === 'Manual R')
      ],
    ).toBe(1);
  });

  it('exports the Strategic structure setup (not the blank Swing signal setup) for the Strategic perspective', () => {
    const row = opportunityRow('FFH.TO', {
      setup: { ...opportunityRow('X').setup, kind: 'Unavailable', entry: null, stop: null, target: null, riskPct: null, rewardPct: null, rewardRisk: null, reasonCodes: ['NoValidStop'] },
      strategicSetupQuality: setupQualityFixture({
        status: 'Poor',
        policyVersion: 'pm029-strategic-structure-v1',
        entry: 2750.37,
        proposedStop: 2614.31,
        support: 2614.31,
        supportSession: '2026-11-09',
        proposedTarget: 2788.03,
        resistance: 2788.03,
        resistanceSession: '2026-11-04',
        atr: 72.2249,
        marketRewardRisk: 0.2768,
        reasonCodes: [],
      }),
    });
    const columns = opportunityExportColumns({ visibleOnly: false, visibleKeys: [], includeAccounts: false });
    const at = (rows: ReturnType<typeof opportunityExportRows>, header: string) =>
      rows[0][columns.findIndex((c) => c.header === header)];

    const strategic = opportunityExportRows([row], columns, {}, 'Strategic');
    expect(at(strategic, 'Setup')).toBe('Confirmed structure');
    expect(at(strategic, 'Entry')).toBe(2750.37);
    expect(at(strategic, 'Stop')).toBe(2614.31);
    expect(at(strategic, 'Target')).toBe(2788.03);
    expect(at(strategic, 'Structural Support')).toBe(2614.31);
    expect(at(strategic, 'Support Session')).toBe('2026-11-09');
    expect(at(strategic, 'Resistance Session')).toBe('2026-11-04');
    expect(Number(at(strategic, 'Risk %'))).toBeCloseTo(4.946, 2);
    expect(Number(at(strategic, 'Reward %'))).toBeCloseTo(1.369, 2);
    expect(String(at(strategic, 'Setup Basis'))).toContain('Strategic');

    const swing = opportunityExportRows([row], columns, {}, 'Swing');
    expect(at(swing, 'Setup')).toBe('Unavailable');
    expect(at(swing, 'Entry')).toBeNull();
    expect(at(swing, 'Setup Reasons')).toBe('NoValidStop');
  });

  it('returns no Manual R for incomplete or invalid long scenarios', () => {
    expect(manualRewardRisk({ entry: null, stop: 90, target: 120 })).toBeNull();
    expect(manualRewardRisk({ entry: 100, stop: null, target: 120 })).toBeNull();
    expect(manualRewardRisk({ entry: 100, stop: 90, target: null })).toBeNull();
    expect(manualRewardRisk({ entry: 100, stop: 0, target: 120 })).toBeNull();
    expect(manualRewardRisk({ entry: 100, stop: 90, target: 100 })).toBeNull();
    expect(manualRewardRisk({ entry: 100, stop: 90, target: Number.POSITIVE_INFINITY })).toBeNull();
  });

  it('rejects zero, negative, and non-finite prices in every Manual R field', () => {
    const invalidScenarios = [
      { entry: 0, stop: 0, target: 120 },
      { entry: 100, stop: -1, target: 120 },
      { entry: 100, stop: 90, target: 0 },
      { entry: -1, stop: 90, target: 120 },
      { entry: 100, stop: 90, target: -1 },
      { entry: Number.NaN, stop: 90, target: 120 },
      { entry: 100, stop: Number.POSITIVE_INFINITY, target: 120 },
      { entry: 100, stop: 90, target: Number.NEGATIVE_INFINITY },
    ];

    for (const scenario of invalidScenarios) expect(manualRewardRisk(scenario)).toBeNull();
  });

  it('explains unavailable sector exposure in Portfolio Fit', () => {
    expect(fitReasonLabel('SectorExposureUnavailable')).toBe('Sector exposure unavailable');
  });

  it('exports visible columns only, omits accounts unless requested, keeps currency last', () => {
    const owned = opportunityRow('GGG', { accounts: ['TFSA'], owned: true });
    const cols = opportunityExportColumns({
      visibleOnly: true,
      visibleKeys: ['symbol', 'swing', 'accounts'],
      includeAccounts: false,
    });
    const headers = cols.map((c) => c.header);
    expect(headers).toContain('Swing Score');
    expect(headers).not.toContain('Strategic Score');
    expect(headers).not.toContain('Accounts');
    expect(headers[headers.length - 1]).toBe('Currency');
    const withAccounts = opportunityExportColumns({
      visibleOnly: false,
      visibleKeys: [],
      includeAccounts: true,
    });
    const data = opportunityExportRows([owned], withAccounts)[0];
    expect(data[withAccounts.findIndex((c) => c.header === 'Accounts')]).toBe('TFSA');
  });

  it('does not invent a currency when both row and setup currency are unavailable', () => {
    const base = opportunityRow('NOCURRENCY');
    const row = opportunityRow('NOCURRENCY', {
      currency: null,
      setup: { ...base.setup, currency: null },
    });
    const columns = opportunityExportColumns({
      visibleOnly: false,
      visibleKeys: [],
      includeAccounts: false,
    });
    const currencyColumn = columns.findIndex((c) => c.header === 'Currency');

    expect(opportunityExportRows([row], columns)[0][currencyColumn]).toBeNull();
  });
});
