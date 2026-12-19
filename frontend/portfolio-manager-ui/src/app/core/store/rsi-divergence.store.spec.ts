import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { RsiDivergenceEvidence, RsiDivergenceEvidenceResponse } from '../models/rsi-divergence.models';
import { RsiDivergenceApiService } from '../services/rsi-divergence-api.service';
import { RsiDivergenceStore } from './rsi-divergence.store';

const item = (symbol: string, over: Partial<RsiDivergenceEvidence> = {}): RsiDivergenceEvidence => ({
  symbol,
  status: 'BullishDivergence',
  direction: 'Bullish',
  eventId: 1,
  ruleVersion: 'RSI-DIV-1',
  confirmedSession: '2026-12-08',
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
  ...over,
});

const response = (enabled: boolean, items: RsiDivergenceEvidence[]): RsiDivergenceEvidenceResponse => ({
  enabled,
  ruleVersion: 'RSI-DIV-1',
  generatedAtUtc: '2026-12-16T12:00:00Z',
  items,
});

describe('RsiDivergenceStore', () => {
  const api = { getEvidence: vi.fn(), getStatus: vi.fn() };

  beforeEach(() => {
    api.getEvidence.mockReset();
    api.getStatus.mockReset();
    TestBed.configureTestingModule({ providers: [{ provide: RsiDivergenceApiService, useValue: api }] });
  });

  function store() {
    return TestBed.inject(RsiDivergenceStore);
  }

  it('loads evidence by symbol (case-insensitive) when the backend has the feature on', () => {
    api.getEvidence.mockReturnValue(of(response(true, [item('CP.TO'), item('AEM.TO', { status: 'Invalidated' })])));
    const s = store();
    s.ensure(['cp.to', 'AEM.TO']);
    expect(api.getEvidence).toHaveBeenCalledWith(['AEM.TO', 'CP.TO']);
    expect(s.enabled()).toBe(true);
    expect(s.evidenceFor('cp.to')?.status).toBe('BullishDivergence');
    expect(s.evidenceFor('AEM.TO')?.status).toBe('Invalidated');
    expect(s.evidenceFor('XYZ')).toBeNull();
  });

  it('asks again only when the symbol set changes', () => {
    api.getEvidence.mockReturnValue(of(response(true, [item('CP.TO')])));
    const s = store();
    s.ensure(['CP.TO']);
    s.ensure(['cp.to']);
    expect(api.getEvidence).toHaveBeenCalledTimes(1);
    s.ensure(['CP.TO', 'ATD.TO']);
    expect(api.getEvidence).toHaveBeenCalledTimes(2);
  });

  it('remembers that the feature is off and never asks again or shows evidence', () => {
    api.getEvidence.mockReturnValue(of(response(false, [item('CP.TO')])));
    const s = store();
    s.ensure(['CP.TO']);
    s.ensure(['CP.TO', 'ATD.TO']);
    expect(api.getEvidence).toHaveBeenCalledTimes(1);
    expect(s.enabled()).toBe(false);
    expect(s.evidenceFor('CP.TO')).toBeNull();
  });

  it('treats a malformed (array) answer as the feature being off', () => {
    api.getEvidence.mockReturnValue(of([] as unknown as RsiDivergenceEvidenceResponse));
    const s = store();
    s.ensure(['CP.TO']);
    expect(s.enabled()).toBe(false);
    expect(s.evidenceFor('CP.TO')).toBeNull();
  });

  it('fails quietly: an API error shows no divergence and records the error', () => {
    api.getEvidence.mockReturnValue(throwError(() => new Error('boom')));
    const s = store();
    s.ensure(['CP.TO']);
    expect(s.enabled()).toBe(false);
    expect(s.error()).toBe('RSI divergence evidence could not be loaded');
    expect(s.evidenceFor('CP.TO')).toBeNull();
  });

  it('ignores empty symbol lists', () => {
    const s = store();
    s.ensure([]);
    s.ensure(['  ']);
    expect(api.getEvidence).not.toHaveBeenCalled();
  });

  it('loads the last pass status for the Automation tab and tolerates a failure', () => {
    const status = {
      enabled: true, status: 'Skipped', reason: 'StaleProviderData', targetSession: '2026-12-16', lastEvaluatedSession: '2026-12-15',
      lastAttemptUtc: null, lastSuccessfulRefreshUtc: null, dataFreshness: 'Stale', confirmedBullish: 7, confirmedBearish: 2,
      publishedEventCount: 0, activeEventCount: 0, attempts: 1, symbols: 195, evaluable: 102, staleSession: 91,
    };
    api.getStatus.mockReturnValue(of(status));
    const s = store();
    s.loadStatus();
    expect(s.runStatus()?.confirmedBullish).toBe(7);

    api.getStatus.mockReturnValue(throwError(() => new Error('boom')));
    s.loadStatus();
    expect(s.runStatus()).toBeNull();
  });
});
