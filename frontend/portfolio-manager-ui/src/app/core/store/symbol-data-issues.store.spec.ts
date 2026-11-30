import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { SymbolDataIssue } from '../models/portfolio.models';
import { SymbolDataIssuesApiService } from '../services/symbol-data-issues-api.service';
import { SymbolDataIssuesStore } from './symbol-data-issues.store';

const issue = (id: number, symbol: string, dismissedAtUtc: string | null): SymbolDataIssue => ({
  id,
  symbol,
  source: 'FinalAction',
  reason: 'Stale: AWAITING_STALE_DATA',
  tradingDate: '2026-11-30',
  firstSeenUtc: '2026-11-27T21:45:00Z',
  lastSeenUtc: '2026-11-30T21:45:00Z',
  occurrenceCount: 3,
  resolvedAtUtc: null,
  dismissedAtUtc,
});

describe('SymbolDataIssuesStore', () => {
  const api = { list: vi.fn(), dismiss: vi.fn(), restore: vi.fn() };

  beforeEach(() => {
    Object.values(api).forEach((fn) => fn.mockReset());
    TestBed.configureTestingModule({
      providers: [{ provide: SymbolDataIssuesApiService, useValue: api }],
    });
  });

  it('splits active and dismissed issues', () => {
    api.list.mockReturnValue(of([issue(1, 'BIP-UN.TO', null), issue(2, 'XYZ', '2026-11-30T22:00:00Z')]));
    const s = TestBed.inject(SymbolDataIssuesStore);
    s.load();
    expect(s.active().map((i) => i.symbol)).toEqual(['BIP-UN.TO']);
    expect(s.dismissed().map((i) => i.symbol)).toEqual(['XYZ']);
  });

  it('dismiss calls the API then reloads', () => {
    api.list.mockReturnValue(of([issue(1, 'BIP-UN.TO', null)]));
    api.dismiss.mockReturnValue(of(undefined));
    const s = TestBed.inject(SymbolDataIssuesStore);
    s.dismiss(1);
    expect(api.dismiss).toHaveBeenCalledWith(1);
    expect(api.list).toHaveBeenCalled();
  });

  it('reports a load failure without throwing', () => {
    api.list.mockReturnValue(throwError(() => new Error('boom')));
    const s = TestBed.inject(SymbolDataIssuesStore);
    s.load();
    expect(s.error()).toBe('Failed to load symbol data issues.');
    expect(s.loading()).toBe(false);
  });
});
