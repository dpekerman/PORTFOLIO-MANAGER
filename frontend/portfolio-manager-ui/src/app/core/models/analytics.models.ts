export type PerformanceView = 'Closed' | 'Open' | 'Combined';
export type PerformanceRole = 'All' | 'Swing' | 'Non-Swing';

/** From/To filter TRANSACTION dates; asOf is the independent reporting / valuation date (null = today). */
export interface PerformanceQuery {
  view: PerformanceView;
  role: PerformanceRole;
  source: string | null;
  ticker: string | null;
  account: string | null;
  currency: string | null;
  from: string | null;
  to: string | null;
  asOf: string | null;
}

export interface PerformanceRow {
  transactionId: number;
  ticker: string;
  companyName: string;
  account: string;
  role: string;
  status: 'Open' | 'Closed';
  currency: string;
  entrySource: string;
  closingSource: string | null;
  /** Closing source for closed rows, entry source for open rows. */
  attributionSource: string;
  openDate: string | null;
  closeDate: string | null;
  ageDays: number | null;
  sinceCloseDays: number | null;
  quantity: number;
  averageCost: number;
  exitOrCurrentPrice: number | null;
  profitLoss: number | null;
  profitLossPct: number | null;
  valuation: 'Realized' | 'Live' | 'Manual' | 'PriceUnavailable';
}

export interface PerformanceCurrencyTotals {
  currency: string;
  closedCount: number;
  winCount: number;
  winRatePct: number | null;
  realized: number;
  openCount: number;
  profitableOpenCount: number;
  profitableOpenPct: number | null;
  unpricedOpenCount: number;
  unrealized: number;
  combined: number;
}

export interface PerformanceSourceRow {
  source: string;
  currency: string;
  closedCount: number;
  winCount: number;
  winRatePct: number | null;
  averageReturnPct: number | null;
  averageHoldingDays: number | null;
  realized: number;
  openCount: number;
  unrealized: number;
}

export interface PerformanceOptions {
  tickers: string[];
  accounts: string[];
  sources: string[];
  currencies: string[];
}

export interface Performance {
  view: PerformanceView;
  asOf: string;
  valuationIsCurrent: boolean;
  limitation: string | null;
  attributionPolicy: string;
  totals: PerformanceCurrencyTotals[];
  sources: PerformanceSourceRow[];
  rows: PerformanceRow[];
  options: PerformanceOptions;
}
