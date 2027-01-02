import type { Performance, PerformanceRow, PerformanceSourceRow } from '../../src/app/core/models/analytics.models';
import { portfolioItems } from './portfolio';

/**
 * Deterministic Performance response built from the mocked portfolio with the same rules as the backend
 * (closing price - average cost) x shares for CLOSE rows; open lots are valued at cost + 5%. Contract-level only.
 */
const currencyOf = (symbol: string): string => (symbol.endsWith('.TO') ? 'CAD' : 'USD');
const label = (v: string | null | undefined): string => (v && v.trim() ? v.trim() : 'Unspecified');

export function performanceResponse(query: URLSearchParams): Performance {
  const view = (query.get('view') ?? 'Closed') as Performance['view'];
  const role = query.get('role') ?? 'All';
  const source = query.get('source');
  const asOf = query.get('asOf');
  const today = '2026-12-12';
  const current = !asOf || asOf >= today;

  const rows: PerformanceRow[] = [];
  for (const i of portfolioItems) {
    if (i.isManual) continue;
    const currency = currencyOf(i.symbol);
    if (i.transactionType === 'CLOSE' && i.closingPrice != null && view !== 'Open') {
      const pnl = (i.closingPrice - i.averageCostBasis) * i.shares;
      rows.push({
        transactionId: i.id, ticker: i.symbol, companyName: i.companyName, account: label(i.accountType), role: label(i.holdingRole),
        status: 'Closed', currency, entrySource: label(i.decisionSource), closingSource: label(i.decisionSourceClosed),
        attributionSource: label(i.decisionSourceClosed), openDate: i.openDate?.slice(0, 10) ?? null, closeDate: i.closeDate?.slice(0, 10) ?? null,
        ageDays: 30, sinceCloseDays: 20, quantity: i.shares, averageCost: i.averageCostBasis, exitOrCurrentPrice: i.closingPrice,
        profitLoss: pnl, profitLossPct: i.averageCostBasis ? (pnl / (i.averageCostBasis * i.shares)) * 100 : 0, valuation: 'Realized',
      });
    } else if (i.transactionType !== 'CLOSE' && view !== 'Closed' && current && i.shares > 0) {
      const price = Math.round(i.averageCostBasis * 1.05 * 100) / 100;
      const pnl = (price - i.averageCostBasis) * i.shares;
      rows.push({
        transactionId: i.id, ticker: i.symbol, companyName: i.companyName, account: label(i.accountType), role: label(i.holdingRole),
        status: 'Open', currency, entrySource: label(i.decisionSource), closingSource: null, attributionSource: label(i.decisionSource),
        openDate: i.openDate?.slice(0, 10) ?? null, closeDate: null, ageDays: 45, sinceCloseDays: null, quantity: i.shares,
        averageCost: i.averageCostBasis, exitOrCurrentPrice: price, profitLoss: pnl, profitLossPct: 5, valuation: 'Live',
      });
    }
  }

  const matches = (r: PerformanceRow) =>
    (role === 'All' || (role === 'Swing' ? r.role === 'Swing' : r.role !== 'Swing' && r.role !== 'Unspecified')) &&
    (!source || r.attributionSource === source);
  const filtered = rows.filter(matches);
  const round = (n: number) => Math.round(n * 100) / 100;

  const currencies = [...new Set(filtered.map((r) => r.currency))].sort();
  const totals = currencies.map((currency) => {
    const g = filtered.filter((r) => r.currency === currency);
    const closed = g.filter((r) => r.status === 'Closed');
    const open = g.filter((r) => r.status === 'Open');
    const wins = closed.filter((r) => (r.profitLoss ?? 0) > 0).length;
    const prof = open.filter((r) => (r.profitLoss ?? 0) > 0).length;
    const realized = round(closed.reduce((s, r) => s + (r.profitLoss ?? 0), 0));
    const unrealized = round(open.reduce((s, r) => s + (r.profitLoss ?? 0), 0));
    return {
      currency, closedCount: closed.length, winCount: wins, winRatePct: closed.length ? Math.round((wins * 1000) / closed.length) / 10 : null,
      realized, openCount: open.length, profitableOpenCount: prof,
      profitableOpenPct: open.length ? Math.round((prof * 1000) / open.length) / 10 : null, unpricedOpenCount: 0, unrealized,
      combined: round(realized + unrealized),
    };
  });

  const keys = [...new Set(filtered.map((r) => `${r.attributionSource}|${r.currency}`))].sort();
  const sources: PerformanceSourceRow[] = keys.map((k) => {
    const [src, currency] = k.split('|');
    const g = filtered.filter((r) => r.attributionSource === src && r.currency === currency);
    const closed = g.filter((r) => r.status === 'Closed');
    const open = g.filter((r) => r.status === 'Open');
    const wins = closed.filter((r) => (r.profitLoss ?? 0) > 0).length;
    return {
      source: src, currency, closedCount: closed.length, winCount: wins,
      winRatePct: closed.length ? Math.round((wins * 1000) / closed.length) / 10 : null,
      averageReturnPct: closed.length ? round(closed.reduce((s, r) => s + (r.profitLossPct ?? 0), 0) / closed.length) : null,
      averageHoldingDays: closed.length ? 30 : null, realized: round(closed.reduce((s, r) => s + (r.profitLoss ?? 0), 0)),
      openCount: open.length, unrealized: round(open.reduce((s, r) => s + (r.profitLoss ?? 0), 0)),
    };
  });

  const distinct = (v: string[]) => [...new Set(v)].sort();
  return {
    view,
    asOf: asOf && asOf < today ? asOf : today,
    valuationIsCurrent: current,
    limitation: !current && view !== 'Closed' ? 'Open holdings cannot be valued as of a past date.' : null,
    attributionPolicy: 'Realized P/L is attributed to the closing Decision Source; unrealized P/L to the entry Decision Source.',
    totals,
    sources,
    rows: filtered,
    options: {
      tickers: distinct(rows.map((r) => r.ticker)),
      accounts: distinct(rows.map((r) => r.account)),
      sources: distinct(rows.map((r) => r.attributionSource)),
      currencies: distinct(rows.map((r) => r.currency)),
    },
  };
}
