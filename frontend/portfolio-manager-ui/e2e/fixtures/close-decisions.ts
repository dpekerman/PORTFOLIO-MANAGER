import type {
  CloseDecisionBreakdownRow,
  CloseDecisionEffectiveness,
  CloseDecisionGrouping,
  CloseDecisionPeriod,
  CloseDecisionRole,
  CloseDecisionRow,
} from '../../src/app/core/models/portfolio.models';
import { portfolioItems } from './portfolio';

/**
 * Deterministic Close Decision Effectiveness for the mocked portfolio: every closed fixture row becomes one decision
 * with a repeatable post-close move. The real backend computes this from market history; here only the contract matters.
 */
const closed = portfolioItems.filter((i) => i.transactionType === 'CLOSE' && !i.isManual);

const move = (id: number): number => ((id * 7) % 21) - 10 + 0.5; // -9.5 … +10.5, never 0

const pct1 = (v: number): number => Math.round(v * 10) / 10;

const extra = (i: (typeof closed)[number]) => ({
  account: i.accountType ?? 'Unspecified',
  entrySource: i.decisionSource ?? 'Unspecified',
  ageDays: 30,
  sinceCloseDays: 20,
  finalActionAtClose: null,
  lastPrice: null,
  lastPriceDiff: null,
});

export function closeDecisionResponse(query: URLSearchParams): CloseDecisionEffectiveness {
  const role = (query.get('role') ?? 'All') as CloseDecisionRole;
  const period = (query.get('period') ?? '5D') as CloseDecisionPeriod;
  const groupBy = (query.get('groupBy') ?? 'Source') as CloseDecisionGrouping;
  const isSwing = (r: string | null | undefined) => r === 'Swing';

  const rows: CloseDecisionRow[] = closed
    .filter((i) => (role === 'Swing' ? isSwing(i.holdingRole) : role === 'Non-Swing' ? !isSwing(i.holdingRole) : true))
    .map((i, index): CloseDecisionRow => {
      const price = i.closingPrice ?? 100;
      const currency = i.symbol.endsWith('.TO') ? 'CAD' : 'USD';
      // The last fixture row is still pending so the Pending presentation is exercised.
      if (index === 0 && period === '6M') {
        return {
          transactionId: i.id, ticker: i.symbol, currency, decisionSource: i.decisionSourceClosed ?? 'Unspecified',
          role: i.holdingRole ?? 'Unspecified', closeDate: (i.closeDate ?? '').slice(0, 10), quantitySold: i.shares,
          executionPrice: price, status: 'Pending', reason: null, evaluationDate: null, futurePrice: null,
          postClosePct: null, avoidedPct: null, avoidedValue: null, ...extra(i),
        };
      }
      const m = move(i.id);
      const future = price * (1 + m / 100);
      return {
        transactionId: i.id, ticker: i.symbol, currency, decisionSource: i.decisionSourceClosed ?? 'Unspecified',
        role: i.holdingRole ?? 'Unspecified', closeDate: (i.closeDate ?? '').slice(0, 10), quantitySold: i.shares,
        executionPrice: price, status: m < 0 ? 'Favorable' : 'Unfavorable', reason: null, evaluationDate: '2026-12-10',
        futurePrice: Math.round(future * 100) / 100, postClosePct: pct1(m), avoidedPct: pct1(-m),
        avoidedValue: Math.round((price - future) * i.shares * 100) / 100, ...extra(i),
      };
    })
    .sort((a, b) => (b.postClosePct ?? -Infinity) - (a.postClosePct ?? -Infinity));

  const eligible = rows.filter((r) => r.postClosePct !== null);
  const fav = eligible.filter((r) => r.status === 'Favorable').length;
  const unfav = eligible.filter((r) => r.status === 'Unfavorable').length;
  const avg = eligible.length ? pct1(eligible.reduce((s, r) => s + (r.avoidedPct ?? 0), 0) / eligible.length) : null;
  const pct = (n: number) => (eligible.length ? pct1((n * 100) / eligible.length) : null);

  const keys = [...new Set(rows.map((r) => (groupBy === 'Role' ? r.role : r.decisionSource)))];
  const breakdown: CloseDecisionBreakdownRow[] = keys.map((key) => {
    const g = rows.filter((r) => (groupBy === 'Role' ? r.role : r.decisionSource) === key);
    const ge = g.filter((r) => r.postClosePct !== null);
    const gf = ge.filter((r) => r.status === 'Favorable').length;
    return {
      key,
      totalCloses: g.length,
      eligibleCount: ge.length,
      favorableCount: gf,
      favorablePct: ge.length ? pct1((gf * 100) / ge.length) : null,
      averageAvoidedDeclinePct: ge.length ? pct1(ge.reduce((s, r) => s + (r.avoidedPct ?? 0), 0) / ge.length) : null,
    };
  });

  const currencies = [...new Set(eligible.map((r) => r.currency))].sort();
  return {
    role,
    period,
    groupBy,
    toDate: '2026-12-11',
    customDate: query.get('customDate'),
    summary: {
      totalCloses: rows.length,
      eligibleCount: eligible.length,
      favorableCount: fav,
      unfavorableCount: unfav,
      flatCount: 0,
      pendingCount: rows.length - eligible.length,
      unavailableCount: 0,
      excludedCount: 0,
      favorablePct: pct(fav),
      unfavorablePct: pct(unfav),
      averageAvoidedDeclinePct: avg,
      avoidedValueByCurrency: currencies.map((currency) => {
        const g = eligible.filter((r) => r.currency === currency);
        return { currency, total: Math.round(g.reduce((s, r) => s + (r.avoidedValue ?? 0), 0) * 100) / 100, count: g.length };
      }),
    },
    breakdown,
    rows,
  };
}
