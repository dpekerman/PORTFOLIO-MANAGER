import { describe, expect, it } from 'vitest';
import { OpportunityRow } from '../../core/models/opportunities.models';
import { StockQuote } from '../../core/models/portfolio.models';
import { DEFAULT_OPPORTUNITY_VIEW } from '../../core/store/opportunities.store';
import {
  buildIntradayEvidence,
  buildIntradayQuotes,
  candidateActionLabel,
  columnValue,
  evaluateIntraday,
  filterRows,
  IntradayContext,
  intradayDetailLines,
  IntradayLiveEvidence,
  opportunityExportColumns,
  opportunityExportRows,
  sortRows,
} from './opportunities-logic';
import {
  candidateActions,
  opportunityRow,
  scoreSummary,
  setupQualityFixture,
} from './testing/opportunity-fixtures';

// 2026-11-16 10:00 ET; the EOD fixtures were evaluated on the 2026-11-13 session.
const NOW = Date.parse('2026-11-16T15:00:00Z');
const sec = (iso: string) => Math.floor(Date.parse(iso) / 1000);

function quote(symbol: string, price: number, over: Partial<StockQuote> = {}): StockQuote {
  return {
    symbol,
    currentPrice: price,
    timestamp: sec('2026-11-16T14:55:00Z'),
    sourcePriceTimestamp: sec('2026-11-16T14:54:00Z'),
    currency: 'CAD',
    marketState: 'REGULAR',
    ...over,
  } as StockQuote;
}

function liveEvidence(over: Partial<IntradayLiveEvidence> = {}): IntradayLiveEvidence {
  return {
    trendSetup: 'Quality Trend Entry',
    momentumShift: 'Uptrend',
    momentumState: null,
    gapStatus: 'No Gap',
    maStructure: 'P > 50 > 200',
    buyScore: 4,
    keyLevelRole: 'SUPPORT',
    keyLevelState: 'SUPPORT_TEST',
    hasHardStructuralNegative: false,
    evidenceHealth: 'Fresh',
    analysisTicker: null,
    analysisCurrency: null,
    ...over,
  };
}

function ctx(...quotes: StockQuote[]): IntradayContext {
  return ctxLive(quotes, liveEvidence());
}

function ctxLive(quotes: StockQuote[], evidence: IntradayLiveEvidence | null): IntradayContext {
  return {
    quotes: buildIntradayQuotes(quotes.map((q) => ({ item: { symbol: q.symbol }, quote: q }))),
    live: new Map(
      evidence ? quotes.map((q) => [q.symbol.toUpperCase(), evidence] as const) : [],
    ),
    nowMs: NOW,
  };
}

function row(symbol = 'AAA', partial: Partial<OpportunityRow> = {}): OpportunityRow {
  return opportunityRow(symbol, {
    candidateActions: candidateActions({ label: 'ENTRY CANDIDATE' }, { label: 'STARTER ENTRY' }),
    setupQuality: setupQualityFixture({ currency: 'CAD', proposedStop: 95, support: 94 }),
    strategicSetupQuality: setupQualityFixture({ currency: 'CAD', support: 90, proposedStop: null }),
    ...partial,
  });
}

describe('Intraday Status (#29)', () => {
  it('is Entry Intact with a fresh quote, an intact verified setup and no live warning', () => {
    const r = evaluateIntraday(row(), 'Swing', ctx(quote('AAA', 100)));
    expect(r.status).toBe('Entry Intact');
    expect(r.eodAction).toBe('ENTRY CANDIDATE');
    expect(r.level).toBe(95);
    expect(r.evaluationSession).toBe('2026-11-13');
    expect(r.reason).toContain('not an order approval');
  });

  it('is Degraded (HON-style) when support is intact but live evidence shows the entry is no longer attractive', () => {
    const hon = row('HON', { candidateActions: candidateActions({ label: 'STARTER ENTRY' }, { label: 'STARTER ENTRY' }) });
    const q = quote('HON', 100);
    const extended = evaluateIntraday(hon, 'Strategic', ctxLive([q], liveEvidence({ trendSetup: 'Constructive Extended' })));
    expect(extended.status).toBe('Degraded');
    expect(extended.reason).toContain('extended');
    expect(extended.eodAction).toBe('STARTER ENTRY');
    const lowScore = evaluateIntraday(hon, 'Strategic', ctxLive([q], liveEvidence({ buyScore: 3 })));
    expect(lowScore.status).toBe('Degraded');
    expect(lowScore.reason).toContain('Buy Score is 3/5');
    for (const over of [
      { gapStatus: 'Gap Up - Strong' },
      { momentumShift: 'Warning — Overbought Run' },
      { keyLevelRole: 'RESISTANCE', keyLevelState: 'RESISTANCE_TEST' },
      { momentumState: 'Declining' },
      { hasHardStructuralNegative: true },
    ])
      expect(evaluateIntraday(hon, 'Strategic', ctxLive([q], liveEvidence(over))).status).toBe('Degraded');
  });

  it('never lets a live warning hide a breach: Blocked outranks Unverified and Degraded', () => {
    const q = quote('AAA', 90);
    expect(evaluateIntraday(row(), 'Swing', ctxLive([q], liveEvidence({ buyScore: 1 }))).status).toBe('Blocked');
    expect(evaluateIntraday(row(), 'Swing', ctxLive([q], null)).status).toBe('Blocked');
  });

  it('is Unverified when live technical evidence is missing, stale or incomplete', () => {
    const q = quote('AAA', 100);
    for (const evidence of [
      null,
      liveEvidence({ evidenceHealth: 'Stale' }),
      liveEvidence({ buyScore: null }),
      liveEvidence({ trendSetup: null }),
    ])
      expect(evaluateIntraday(row(), 'Swing', ctxLive([q], evidence)).status).toBe('Unverified');
  });

  it('builds live evidence from technical facts and the Final Action technical fields only', () => {
    const decisions = new Map([
      ['HON', { trendSetup: 'Constructive Extended', momentumShift: 'Uptrend', gapStatus: 'No Gap', hasHardStructuralNegative: false, evidenceHealth: 'Fresh', finalAction: 'WAIT FOR PULLBACK' } as never],
    ]);
    const evidence = buildIntradayEvidence(
      [{ item: { symbol: 'hon' }, technicalFacts: { buyScore: 3, momentumState: null, maStructure: null, priceStructure: { keyLevelRole: 'SUPPORT', keyLevelState: 'SUPPORT_TEST' } } as never }],
      decisions,
    );
    const hon = evidence.get('HON')!;
    expect(hon.trendSetup).toBe('Constructive Extended');
    expect(hon.buyScore).toBe(3);
    expect(JSON.stringify(hon)).not.toContain('WAIT FOR PULLBACK');
  });

  it('falls back to the Final Action Buy Score when the refreshed technical facts carry none', () => {
    const decisions = new Map([
      ['HON', { trendSetup: 'Uptrend', momentumShift: 'Uptrend', gapStatus: 'No Gap', diagnostics: { buyScore: 4 } } as never],
    ]);
    const evidence = buildIntradayEvidence(
      [{ item: { symbol: 'hon' }, technicalFacts: { buyScore: null, momentumState: null, maStructure: null, priceStructure: null } as never }],
      decisions,
    );
    expect(evidence.get('HON')!.buyScore).toBe(4);
  });

  it('is Blocked when the price breaches a verified stop or support', () => {
    expect(evaluateIntraday(row(), 'Swing', ctx(quote('AAA', 95))).status).toBe('Blocked');
    const belowSupport = row('AAA', {
      setupQuality: setupQualityFixture({ currency: 'CAD', proposedStop: 90, support: 94 }),
    });
    const r = evaluateIntraday(belowSupport, 'Swing', ctx(quote('AAA', 93)));
    expect(r.status).toBe('Blocked');
    expect(r.levelLabel).toBe('Verified support');
  });

  it('is Unverified when a required stop, support or EOD evidence is missing', () => {
    const noStop = row('AAA', {
      setupQuality: setupQualityFixture({ currency: 'CAD', proposedStop: null }),
    });
    const noSupport = row('AAA', {
      setupQuality: setupQualityFixture({ currency: 'CAD', support: null }),
    });
    const unverifiedEvidence = row('AAA', {
      setupQuality: setupQualityFixture({ currency: 'CAD', reasonCodes: ['OriginalOhlcUnverified'] }),
    });
    for (const r of [noStop, noSupport, unverifiedEvidence])
      expect(evaluateIntraday(r, 'Swing', ctx(quote('AAA', 50))).status).toBe('Unverified');
    expect(
      evaluateIntraday(row('AAA', { strategicSetupQuality: null }), 'Strategic', ctx(quote('AAA', 50)))
        .status,
    ).toBe('Unverified');
  });

  it('is Unverified for a missing, aged or pre-session quote', () => {
    expect(evaluateIntraday(row(), 'Swing', ctx()).status).toBe('Unverified');
    const aged = quote('AAA', 100, { timestamp: sec('2026-11-16T14:00:00Z') });
    expect(evaluateIntraday(row(), 'Swing', ctx(aged)).reason).toContain('stale');
    const oldSession = quote('AAA', 100, { sourcePriceTimestamp: sec('2026-11-12T21:00:00Z') });
    expect(evaluateIntraday(row(), 'Swing', ctx(oldSession)).reason).toContain('older than 30 minutes');
    const base = row();
    const futureEod = row('AAA', { freshness: { ...base.freshness, dataAsOfDate: '2026-11-20' } });
    expect(evaluateIntraday(futureEod, 'Swing', ctx(quote('AAA', 100))).reason).toContain('older than the EOD');
    expect(evaluateIntraday(row(), 'Swing', ctx(quote('AAA', 0))).status).toBe('Unverified');
  });

  it('is N/A when the Candidate Action is not an entry recommendation', () => {
    const watch = row('AAA', {
      candidateActions: candidateActions(
        { label: 'WAIT FOR PULLBACK', category: 'Advisory' },
        { label: 'AVOID', category: 'Advisory' },
      ),
    });
    expect(evaluateIntraday(watch, 'Swing', ctx(quote('AAA', 10))).status).toBe('N/A');
    expect(evaluateIntraday(watch, 'Strategic', ctx(quote('AAA', 10))).status).toBe('N/A');
    expect(evaluateIntraday(row('AAA', { candidateActions: null }), 'Swing', ctx()).status).toBe('N/A');
  });

  it('keeps a non-entry candidate N/A even when its setup carries a structural swing-low stop', () => {
    const withStructuralStop = row('AAA', {
      candidateActions: candidateActions(
        { label: 'BUY WATCH', category: 'Advisory' },
        { label: 'WATCH', category: 'Advisory' },
      ),
      setup: {
        ...opportunityRow('AAA').setup,
        kind: 'ValidCandidate',
        stopSource: 'Structural Swing Low',
        structuralLevel: 95,
        policyVersion: 'pm029-swing-structural-stop-v1',
      },
      setupQuality: setupQualityFixture({
        currency: 'CAD',
        proposedStop: 95,
        support: 95,
        stopSource: 'Structural Swing Low',
      }),
    });
    const c = ctx(quote('AAA', 100));
    expect(evaluateIntraday(withStructuralStop, 'Swing', c).status).toBe('N/A');
    expect(evaluateIntraday(withStructuralStop, 'Strategic', c).status).toBe('N/A');
    expect(candidateActionLabel(withStructuralStop, 'Swing')).toBe('BUY WATCH');
  });

  it('verifies the provider price time, not the app fetch time, and only trusts a regular session', () => {
    const r = row('AAA');
    const status = (over: Partial<StockQuote>) => evaluateIntraday(r, 'Swing', ctx(quote('AAA', 100, over)));

    // Fresh provider price during the regular session.
    expect(status({}).status).toBe('Entry Intact');
    // Exactly 30 minutes old is still inside the compatibility baseline; one second more is stale.
    expect(status({ sourcePriceTimestamp: sec('2026-11-16T14:30:00Z') }).status).toBe('Entry Intact');
    const old = status({ sourcePriceTimestamp: sec('2026-11-16T14:29:59Z') });
    expect(old.status).toBe('Unverified');
    expect(old.reason).toContain('older than 30 minutes');
    // Fetched a minute ago but the underlying provider price is hours old (delayed or halted).
    expect(status({ sourcePriceTimestamp: sec('2026-11-16T11:00:00Z') }).status).toBe('Unverified');
    // No provider price time: the fetch time cannot prove the price is current.
    const missing = status({ sourcePriceTimestamp: null });
    expect(missing.status).toBe('Unverified');
    expect(missing.reason).toContain('provider price time is unavailable');
  });

  it.each([
    ['PRE', 'pre-market'],
    ['POST', 'after-hours'],
    ['POSTPOST', 'late after-hours'],
    ['CLOSED', 'a weekend or market holiday'],
    [undefined, 'an unknown session'],
  ])('is Unverified when the provider market state is %s (%s)', (state, _why) => {
    const result = evaluateIntraday(row('AAA'), 'Swing', ctx(quote('AAA', 100, { marketState: state as string })));
    expect(result.status).toBe('Unverified');
    expect(result.reason).toContain('not in its regular session');
  });

  it('stays downgrade-only: a regular-session check never promotes a non-entry or advisory candidate', () => {
    for (const label of ['BUY WATCH', 'WAIT FOR PULLBACK', 'WAIT FOR RECLAIM']) {
      const advisory = row('AAA', { candidateActions: candidateActions({ label, category: 'Advisory' }, { label, category: 'Advisory' }) });
      expect(evaluateIntraday(advisory, 'Swing', ctx(quote('AAA', 100))).status).toBe('N/A');
      expect(evaluateIntraday(advisory, 'Strategic', ctx(quote('AAA', 100))).status).toBe('N/A');
    }
  });

  it('differs between Swing and Strategic for the same ticker', () => {
    const c = ctx(quote('AAA', 92));
    const r = row();
    expect(evaluateIntraday(r, 'Swing', c).status).toBe('Blocked');
    expect(evaluateIntraday(r, 'Strategic', c).status).toBe('Entry Intact');
  });

  it('follows a price refresh without touching the EOD recommendation', () => {
    const r = row();
    const before = JSON.stringify(r);
    expect(evaluateIntraday(r, 'Swing', ctx(quote('AAA', 101))).status).toBe('Entry Intact');
    expect(evaluateIntraday(r, 'Swing', ctx(quote('AAA', 90))).status).toBe('Blocked');
    expect(candidateActionLabel(r, 'Swing')).toBe('ENTRY CANDIDATE');
    expect(JSON.stringify(r)).toBe(before);
  });

  it('never compares a CDR listing price with underlying-currency levels', () => {
    const cdr = row('NVDA.TO', {
      usesUnderlying: true,
      analysisTicker: 'NVDA',
      currency: 'CAD',
      setupQuality: setupQualityFixture({ currency: 'USD', proposedStop: 95, support: 94 }),
    });
    const r = evaluateIntraday(cdr, 'Swing', ctx(quote('NVDA.TO', 30)));
    expect(r.status).toBe('Unverified');
    expect(r.reason).toContain('CAD listing price cannot be compared with USD levels');
    const cadLevels = row('NVDA.TO', {
      usesUnderlying: true,
      currency: 'CAD',
      setupQuality: setupQualityFixture({ currency: 'CAD', proposedStop: 25, support: 24 }),
    });
    expect(evaluateIntraday(cadLevels, 'Swing', ctx(quote('NVDA.TO', 30))).status).toBe('Entry Intact');
    const usdEvidence = liveEvidence({ buyScore: 2, analysisTicker: 'NVDA', analysisCurrency: 'USD' });
    const degraded = evaluateIntraday(cadLevels, 'Swing', ctxLive([quote('NVDA.TO', 30)], usdEvidence));
    expect(degraded.status).toBe('Degraded');
    expect(degraded.reason).toContain('underlying NVDA, USD');
    expect(degraded.currency).toBe('CAD');
    expect(evaluateIntraday(cadLevels, 'Swing', ctx(quote('NVDA.TO', 30, { currency: 'USD' }))).status).toBe(
      'Unverified',
    );
  });

  it('masks prices in details through the supplied mask', () => {
    const r = evaluateIntraday(row(), 'Swing', ctx(quote('AAA', 100)));
    const text = intradayDetailLines(r, () => 1).join(' | ');
    expect(text).toContain('Latest price: CAD 1.00');
    expect(text).toContain('Intraday quote time:');
    expect(text).toContain('EOD evaluation session: 2026-11-13');
  });

  it('sorts, filters and exports Intraday Status per tab', () => {
    const valid = row('VAL', { swing: scoreSummary({ score: 80 }) });
    const blocked = row('BLK');
    const na = row('NAA', {
      candidateActions: candidateActions({ label: 'WATCH', category: 'Advisory' }, { label: 'WATCH', category: 'Advisory' }),
    });
    const c = ctx(quote('VAL', 101), quote('BLK', 90), quote('NAA', 100));
    const all = [na, blocked, valid];

    expect(columnValue(valid, 'intradayStatus', 'Swing', null, c)).toBeLessThan(
      columnValue(blocked, 'intradayStatus', 'Swing', null, c) as number,
    );
    const sorted = sortRows(all, { active: 'intradayStatus', direction: 'asc' }, 'Swing', {}, c);
    expect(sorted.map((r) => r.symbol)).toEqual(['VAL', 'BLK', 'NAA']);

    const view = { ...DEFAULT_OPPORTUNITY_VIEW, scoreFilter: 'all' as const, intradayStatuses: ['Blocked' as const] };
    const filtered = filterRows(all, { view, search: '', reasonFilter: null, config: null, intraday: c });
    expect(filtered.map((r) => r.symbol)).toEqual(['BLK']);

    const columns = opportunityExportColumns({ visibleOnly: false, visibleKeys: [], includeAccounts: false });
    const headers = columns.map((h) => h.header);
    const exported = opportunityExportRows(sorted, columns, {}, 'Swing', c);
    expect(exported.map((r) => r[headers.indexOf('Intraday Status')])).toEqual(['Entry Intact', 'Blocked', 'N/A']);
    expect(exported[0][headers.indexOf('EOD Evaluation Session')]).toBe('2026-11-13');
    const hidden = opportunityExportColumns({ visibleOnly: true, visibleKeys: ['symbol'], includeAccounts: false });
    expect(hidden.map((h) => h.header)).not.toContain('Intraday Status');
  });
});
