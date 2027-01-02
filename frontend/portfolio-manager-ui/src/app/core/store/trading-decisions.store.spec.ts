import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { vi } from 'vitest';
import {
  RebuildTradingDecisionTechnicalEvidenceResult,
  TradingDecisionRow,
  TradingDecisionsResponse,
} from '../models/portfolio.models';
import { TradingDecisionsApiService } from '../services/trading-decisions-api.service';
import { AuthStore } from './auth.store';
import { TradingDecisionsStore } from './trading-decisions.store';

const row = (
  rowKey: string,
  category: TradingDecisionRow['category'],
  symbol: string,
  sortPriority: number,
): TradingDecisionRow => ({
  rowKey,
  stableIdentity: rowKey,
  source: category === 'Watch' ? 'TradingOpportunities' : 'SignalTracker',
  category,
  symbol,
  companyName: symbol,
  analysisSymbol: null,
  usesUnderlying: false,
  role: 'Swing',
  owned: false,
  direction: category === 'Exit' ? 'Sell' : 'Buy',
  appAction: category === 'Watch' ? 'BUY WATCH' : category === 'Buy' ? 'STARTER ENTRY' : 'TRIM / REVIEW',
  appActionId: 'ACTION',
  actionProvenance: category === 'Watch' ? 'CandidateAction' : 'AppDecision',
  candidateAction: category === 'Watch' ? 'BUY WATCH' : null,
  candidateActionId: category === 'Watch' ? 'BUY WATCH' : null,
  candidateRole: category === 'Watch' ? 'Swing' : null,
  candidateIsActionable: false,
  management: null,
  quote: {
    price: 10,
    changePct: 1,
    currency: 'CAD',
    marketState: 'REGULAR',
    fetchedAtUtc: null,
    providerPriceAtUtc: null,
    freshness: 'Stored',
    source: 'StoredSnapshot',
  },
  levels: {
    support: 9,
    resistance: 12,
    entry: 10,
    stop: 9,
    target: 12,
    atr: 0.2,
    rewardRisk: 2,
    currency: 'CAD',
    targetSource: 'Resistance',
    evidenceStatus: 'Good',
    supportSession: null,
    resistanceSession: null,
    reasonCodes: [],
  },
  nextCondition: 'Wait for confirmation.',
  actionEvidenceSession: null,
  actionEvaluatedAtUtc: null,
  opportunitySnapshotId: 1,
  technicalEvidenceAtUtc: null,
  technicalEvidenceSession: null,
  urgency: category === 'Exit' ? 'Urgent' : 'Normal',
  sortPriority,
  details: {
    actionReason: null,
    candidateReason: null,
    actionReasonCodes: [],
    evidenceReasonCodes: [],
    savedRisk: [],
    evidenceSource: null,
  },
});

const board: TradingDecisionsResponse = {
  summary: { buys: 1, exits: 1, manualPlans: 0, watchCandidates: 1, total: 3 },
  tradingDate: '2026-12-26',
  generatedAtUtc: '2026-12-26T21:00:00Z',
  quotesRefreshed: false,
  validationState: 'Validated',
  rows: [
    row('watch:WATCH', 'Watch', 'WATCH.TO', 3),
    row('signal:BUY', 'Buy', 'BUY.TO', 2),
    row('signal:EXIT', 'Exit', 'EXIT.TO', 0),
  ],
};

describe('TradingDecisionsStore', () => {
  const api = {
    get: vi.fn(),
    refreshQuotes: vi.fn(),
    rebuildTechnicalEvidence: vi.fn(),
    ensureTechnicalEvidence: vi.fn(),
    hide: vi.fn(),
    getManualPlans: vi.fn(),
    createManualPlan: vi.fn(),
    updateManualPlan: vi.fn(),
    archiveManualPlan: vi.fn(),
    restoreManualPlan: vi.fn(),
  };

  beforeEach(() => {
    api.get.mockReset().mockReturnValue(of(board));
    api.refreshQuotes.mockReset().mockReturnValue(of(board));
    api.rebuildTechnicalEvidence.mockReset().mockReturnValue(of({
      requestedSymbols: 2,
      reusedSymbols: 1,
      rebuiltSymbols: 1,
      unavailableSymbols: 0,
      warnings: [],
    }));
    api.ensureTechnicalEvidence.mockReset().mockReturnValue(of({
      requestedSymbols: 1,
      reusedSymbols: 0,
      rebuiltSymbols: 1,
      unavailableSymbols: 0,
      warnings: [],
    }));
    api.hide.mockReset().mockReturnValue(of(void 0));
    api.getManualPlans.mockReset().mockReturnValue(of([]));
    api.createManualPlan.mockReset();
    api.updateManualPlan.mockReset();
    api.archiveManualPlan.mockReset();
    api.restoreManualPlan.mockReset();
    TestBed.configureTestingModule({
      providers: [
        { provide: TradingDecisionsApiService, useValue: api },
        { provide: AuthStore, useValue: { isAuthenticated: signal(true) } },
      ],
    });
  });

  function createStore(): InstanceType<typeof TradingDecisionsStore> {
    const store = TestBed.inject(TradingDecisionsStore);
    TestBed.tick();
    return store;
  }

  it('loads once authenticated and preserves the backend summary as a single source', () => {
    const store = createStore();
    expect(api.get).toHaveBeenCalledOnce();
    expect(store.summary()).toEqual(board.summary);
    expect(store.filter()).toBe('Buy');
    expect(store.rows().map((item) => item.symbol)).toEqual(['BUY.TO']);
  });

  it('filters WATCH candidates without changing confirmed BUY counts', () => {
    const store = createStore();
    store.setFilter('Watch');
    expect(store.rows().map((item) => item.symbol)).toEqual(['WATCH.TO']);
    expect(store.summary().buys).toBe(1);
  });

  it('preserves the selected filter and sort through a quote refresh', () => {
    const store = createStore();
    store.setFilter('Exit');
    store.setSort('symbol', 'desc');
    store.refreshQuotes();
    expect(store.filter()).toBe('Exit');
    expect(store.sortKey()).toBe('symbol');
    expect(store.sortDirection()).toBe('desc');
  });

  it('reloads without resetting filters or selection', () => {
    const store = createStore();
    store.setFilter('Exit');
    store.select('signal:EXIT');

    store.load();

    expect(api.get).toHaveBeenCalledTimes(2);
    expect(store.filter()).toBe('Exit');
    expect(store.selectedRowKey()).toBe('signal:EXIT');
  });

  it('keeps the last board after a reload error and recovers later', () => {
    const store = createStore();
    const before = store.response();
    api.get.mockReturnValueOnce(throwError(() => new Error('refresh failed')));

    store.load();

    expect(store.response()).toBe(before);
    expect(store.error()).toContain('Could not load Trading Decisions');

    api.get.mockReturnValue(of(board));
    store.load();

    expect(api.get).toHaveBeenCalledTimes(3);
    expect(store.error()).toBeNull();
    expect(store.response()).toEqual(board);
  });

  it('sorts Trigger numerically by its comparable percentage distance', () => {
    const withDistances = board.rows.map((item, index) => ({
      ...item,
      primaryTechnicalLevel: {
        levelKey: `level:${index}`,
        kind: 'Support',
        classification: 'VerifiedStructural',
        label: 'Support',
        lowerPrice: 9,
        upperPrice: 9,
        anchorPrice: 9,
        currency: 'CAD',
        securitySymbol: item.symbol,
        priceBasis: 'ListingComparable',
        distanceAbs: index - 1,
        distancePct: [1.5, -4.25, 0.75][index],
        distanceAtr: null,
        atr: null,
        isDistanceComparable: true,
        distanceUnavailableReason: null,
        source: 'Technical',
        policyVersion: null,
        evidenceSession: null,
        evaluatedAtUtc: null,
        quality: 1,
        reasonCodes: [],
        nextCondition: null,
      },
    }));
    api.get.mockReturnValue(of({ ...board, rows: withDistances }));
    const store = createStore();
    store.setFilter('All');
    store.setSort('trigger', 'asc');

    expect(store.rows().map((item) => item.primaryTechnicalLevel?.distancePct)).toEqual([
      -4.25, 0.75, 1.5,
    ]);
  });

  it('keeps BUY selected when the backend has no confirmed buys', () => {
    api.get.mockReturnValue(of({ ...board, rows: board.rows.filter((row) => row.category !== 'Buy') }));
    const store = createStore();
    expect(store.filter()).toBe('Buy');
    expect(store.rows()).toEqual([]);
  });

  it('rebuilds technical evidence explicitly and reloads without changing the filter', async () => {
    const store = createStore();
    store.setFilter('Manual');
    await store.rebuildTechnical();
    expect(api.rebuildTechnicalEvidence).toHaveBeenCalledOnce();
    expect(api.get).toHaveBeenCalledTimes(2);
    expect(store.filter()).toBe('Manual');
    expect(store.technicalMessage()).toContain('1 rebuilt');
  });

  it('starts automatic technical evidence after a manual plan saves without blocking the save', async () => {
    const pending = new Subject<RebuildTradingDecisionTechnicalEvidenceResult>();
    api.createManualPlan.mockReturnValue(of({ id: 44, symbol: 'NEW.TO' } as never));
    api.ensureTechnicalEvidence.mockReturnValue(pending.asObservable());
    const store = createStore();

    await store.createManual({ symbol: 'NEW.TO' } as never);

    expect(api.ensureTechnicalEvidence).toHaveBeenCalledWith('NEW.TO');
    expect(store.manualSaving()).toBe(false);
    expect(store.technicalPendingSymbols()).toContain('NEW.TO');
  });

  it('reloads the affected board when automatic technical evidence completes', async () => {
    api.createManualPlan.mockReturnValue(of({ id: 44, symbol: 'NEW.TO' } as never));
    const store = createStore();

    await store.createManual({ symbol: 'NEW.TO' } as never);
    await vi.waitFor(() => {
      expect(api.get).toHaveBeenCalledTimes(3);
      expect(store.technicalPendingSymbols()).not.toContain('NEW.TO');
    });
    expect(store.technicalMessage()).toContain('available');
  });

  it('recovers stale manual-only evidence on the next board load', async () => {
    api.get.mockReturnValue(of({
      ...board,
      summary: { ...board.summary, manualPlans: 1 },
      rows: [{
        ...row('manual:44', 'Manual', 'LOST.TO', 2),
        technicalEvidenceState: 'Stale',
        manualPlans: [{ id: 44 }] as never,
      }],
    }));
    const store = createStore();

    await vi.waitFor(() => expect(api.ensureTechnicalEvidence).toHaveBeenCalledWith('LOST.TO'));
    await vi.waitFor(() => expect(store.technicalRecoveryRunning()).toBe(false));
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  it('recovers stale evidence for a manual plan merged into an advisory row', async () => {
    api.get.mockReturnValue(of({
      ...board,
      rows: [{
        ...row('advisory:HELD.TO', 'Watch', 'HELD.TO', 2),
        actionProvenance: 'AppAdvisory',
        hasManualPlan: true,
        technicalEvidenceState: 'Unavailable',
      }],
    }));
    createStore();

    await vi.waitFor(() => expect(api.ensureTechnicalEvidence).toHaveBeenCalledWith('HELD.TO'));
  });

  it('rechecks automatic technical evidence after a manual plan update', async () => {
    api.updateManualPlan.mockReturnValue(of({ id: 44, symbol: 'NEW.TO' } as never));
    const store = createStore();

    await store.updateManual(44, { symbol: 'NEW.TO' } as never);

    expect(api.ensureTechnicalEvidence).toHaveBeenCalledWith('NEW.TO');
  });

  it('keeps a saved manual plan when automatic technical analysis fails', async () => {
    api.createManualPlan.mockReturnValue(of({ id: 44, symbol: 'FAIL.TO' } as never));
    api.ensureTechnicalEvidence.mockReturnValue(throwError(() => new Error('provider offline')));
    const store = createStore();

    await store.createManual({ symbol: 'FAIL.TO' } as never);
    await vi.waitFor(() => expect(store.technicalMessage()).toContain('manual plan remains saved'));

    expect(store.manualSaving()).toBe(false);
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  it('exposes every matching row before the top-N limit for export', () => {
    const store = createStore();
    store.setFilter('All');
    store.setLimit(10);
    expect(store.rows()).toHaveLength(3);
    expect(store.matchingRows()).toHaveLength(3);
  });

  it('filters manual-only and combined rows without changing confirmed app counts', () => {
    api.get.mockReturnValue(
      of({
        ...board,
        summary: { ...board.summary, manualPlans: 1 },
        rows: [
          {
            ...board.rows[1],
            hasManualPlan: true,
            systemRowKey: board.rows[1].rowKey,
            manualPlans: [{ id: 44 } as never],
          },
          board.rows[0],
          board.rows[2],
        ],
      }),
    );
    const store = createStore();
    store.setFilter('Manual');
    expect(store.rows().map((item) => item.symbol)).toEqual(['BUY.TO']);
    expect(store.summary().buys).toBe(1);
    expect(store.summary().manualPlans).toBe(1);
  });

  it('retains the previous board if quote refresh fails', () => {
    const store = createStore();
    api.refreshQuotes.mockReturnValue(throwError(() => new Error('offline')));
    store.refreshQuotes();
    expect(store.allRows()).toHaveLength(3);
    expect(store.error()).toContain('previous board');
  });

  it('reloads the server board after the hide API succeeds', async () => {
    const store = createStore();
    api.get.mockReturnValue(
      of({
        ...board,
        summary: { ...board.summary, exits: 0, total: 2 },
        rows: board.rows.filter((item) => item.rowKey !== 'signal:EXIT'),
      }),
    );
    await store.hide('signal:EXIT');
    expect(api.hide).toHaveBeenCalledWith('signal:EXIT');
    expect(store.allRows().map((item) => item.symbol)).toEqual(['WATCH.TO', 'BUY.TO']);
    expect(store.summary().exits).toBe(0);
  });
});
