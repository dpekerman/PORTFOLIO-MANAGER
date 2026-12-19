/**
 * Static catalogue of every configurable data grid: types and the column definitions themselves.
 *
 * Data only — no Angular, no state. {@link GridColumnStore} layers the user's saved order and
 * visibility on top, which keeps the registry importable from pure unit tests and from the
 * column-config UI without pulling in the store.
 */

// ── Public Interfaces ─────────────────────────────────────────────────────────

export interface ColumnDef {
  key: string;
  label: string;
  /** Pinned columns are always visible and always rendered last; they cannot be hidden or reordered. */
  pinned?: boolean;
  /** When true, this column is hidden by default for users who have not saved a preference. */
  defaultHidden?: boolean;
  /**
   * Opt-in placement for a column added after users saved their layout: it is inserted right after this
   * column (even if that column is hidden) instead of at the end. Ignored when the anchor is unknown.
   */
  insertAfter?: string;
  /**
   * Controls **MOBILE visibility only; never affects desktop**.
   *
   * On a handset a 20-40 column grid is rendered as one card per row, so only the few columns a
   * user actually decides on should survive. `'primary'` marks those columns; everything else
   * defaults to `'secondary'` and is reachable through the "Show all fields" toggle.
   */
  priority?: 'primary' | 'secondary';
  /** A required column is always visible: the dialog cannot hide it and a saved hidden state is ignored. */
  required?: boolean;
}

export interface ColumnPreference {
  key: string;
  visible: boolean;
}

export interface GridDef {
  id: string;
  label: string;
  page: string;
  pageIcon: string;
  columns: ColumnDef[];
  /** Optional clean-profile defaults for named layouts such as Swing and Strategic. */
  profileDefaults?: Record<string, readonly string[]>;
  /**
   * Opt-in: honour `defaultHidden` everywhere — for users with no saved layout, in "Reset to defaults", and for columns
   * added after a layout was saved. Without it (every legacy grid) an unsaved layout shows all columns, as before.
   */
  respectDefaultHiddenWhenUnsaved?: boolean;
}

// ── Responsive projection helpers ─────────────────────────────────────────────
// Pure: a handset layout is a *view* over the user's saved preferences, never a mutation of them.
// Keeping the rules here (next to `priority`) means they can be unit-tested without the store and
// reused by any future breakpoint-aware grid.

/** Key of the column-config gear column. It is chrome, not data, so cards never render it. */
export const CONFIG_COLUMN_KEY = 'colConfig';

/**
 * Projects the keys a grid should render on a handset.
 *
 * @param gridDef registry entry the keys belong to.
 * @param visibleKeys the user's currently visible keys, in their configured order (the desktop
 *   result of `resolveKeys`), so hiding a column on desktop also hides it on mobile.
 * @param showAll when true the user asked for every visible field, so only the config column is
 *   dropped.
 * @returns `visibleKeys` filtered to primary columns plus pinned columns (e.g. `actions`), always
 *   without {@link CONFIG_COLUMN_KEY}. Grids that declare no primary column fall back to all
 *   visible keys, so adding `priority` is opt-in and a grid is never emptied by accident.
 */
export function resolveHandsetKeys(
  gridDef: GridDef,
  visibleKeys: readonly string[],
  showAll = false,
): string[] {
  const withoutConfig = visibleKeys.filter((key) => key !== CONFIG_COLUMN_KEY);
  if (showAll) return withoutConfig;

  const primary = new Set(
    gridDef.columns.filter((c) => c.priority === 'primary').map((c) => c.key),
  );
  if (primary.size === 0) return withoutConfig;

  const pinned = new Set(gridDef.columns.filter((c) => c.pinned).map((c) => c.key));
  return withoutConfig.filter((key) => primary.has(key) || pinned.has(key));
}

// ── Grid Registry ─────────────────────────────────────────────────────────────

export const GRID_REGISTRY: GridDef[] = [
  {
    id: 'portfolio-stocks',
    label: 'Stocks',
    page: 'Portfolio',
    pageIcon: 'account_balance_wallet',
    columns: [
      { key: 'symbol', label: 'Ticker', priority: 'primary' },
      { key: 'company', label: 'Company', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      { key: 'accountType', label: 'Account', priority: 'primary' },
      { key: 'sector', label: 'Sector' },
      { key: 'industry', label: 'Industry' },
      { key: 'shares', label: 'Shares' },
      { key: 'avgCost', label: 'Avg Cost' },
      { key: 'price', label: 'Last Price', priority: 'primary' },
      { key: 'analystTarget', label: 'Analyst Target' },
      { key: 'fwdDivPerShare', label: 'Fwd Div/Share', insertAfter: 'analystTarget' },
      { key: 'fwdYieldPct', label: 'Fwd Yield %', insertAfter: 'fwdDivPerShare' },
      { key: 'changePct', label: 'Day %', priority: 'primary' },
      { key: 'dayGain', label: 'Day $' },
      { key: 'marketValue', label: 'Mkt Value', priority: 'primary' },
      { key: 'portfolioPct', label: '% Total' },
      { key: 'gainLoss', label: 'Gain/Loss', priority: 'primary' },
      { key: 'gainLossPct', label: 'Gain %', priority: 'primary' },
      { key: 'rsi', label: 'RSI (14)' },
      { key: 'technical', label: 'Technical' },
      { key: 'holdingRole', label: 'Role' },
      { key: 'decisionSource', label: 'Decision Source' },
      { key: 'trendSetup', label: 'Trend Setup' },
      { key: 'reversalP', label: 'Reversal P.' },
      { key: 'momentumShift', label: 'Momentum Shift' },
      { key: 'channel', label: 'CHANNEL' },
      { key: 'priceStructure', label: 'Price Structure' },
      { key: 'gapStatus', label: 'Gap Status' },
      { key: 'finalAction', label: 'Final Action', priority: 'primary' },
      { key: 'age', label: 'Age (days)' },
      { key: 'maStatus', label: 'MA Status' },
      { key: 'fibSwing', label: 'Fib Swing High/Low', defaultHidden: true },
      { key: 'fib38_2', label: 'Fib 38.2', defaultHidden: true },
      { key: 'fib50', label: 'Fib 50', defaultHidden: true },
      { key: 'fib61_8', label: 'Fib 61.8', defaultHidden: true },
      { key: 'fib78_6', label: 'Fib 78.6', defaultHidden: true },
      { key: 'fibZone', label: 'Fib Zone', defaultHidden: true },
      { key: 'fibStatus', label: 'Fib Status', defaultHidden: true },
      { key: 'fibDist', label: 'Dist. to Fib 61.8 %', defaultHidden: true },
      { key: 'actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'portfolio-options',
    label: 'Options',
    page: 'Portfolio',
    pageIcon: 'account_balance_wallet',
    columns: [
      { key: 'opt_ticker', label: 'Underlying', priority: 'primary' },
      { key: 'opt_currency', label: 'Currency' },
      { key: 'opt_type', label: 'Type', priority: 'primary' },
      { key: 'opt_expiry', label: 'Expiry', priority: 'primary' },
      { key: 'opt_strike', label: 'Strike', priority: 'primary' },
      { key: 'opt_premium', label: 'Premium' },
      { key: 'opt_contracts', label: 'Contracts' },
      { key: 'opt_cmp', label: 'CMP' },
      { key: 'opt_stockPrice', label: 'Stock Price' },
      { key: 'opt_dte', label: 'DTE' },
      { key: 'opt_cost', label: 'Cost' },
      { key: 'opt_mv', label: 'Mkt Value', priority: 'primary' },
      { key: 'opt_gl', label: 'Gain/Loss', priority: 'primary' },
      { key: 'opt_glp', label: 'Gain %' },
      { key: 'opt_state', label: 'Option State' },
      { key: 'opt_action', label: 'Action', priority: 'primary' },
      { key: 'opt_account', label: 'Account Type' },
      { key: 'opt_decision_source', label: 'Decision Source' },
      { key: 'opt_age', label: 'Age (days)' },
      { key: 'opt_actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'portfolio-cash',
    label: 'Cash',
    page: 'Portfolio',
    pageIcon: 'account_balance_wallet',
    columns: [
      { key: 'description', label: 'Description' },
      { key: 'amount', label: 'Amount' },
      { key: 'addedAt', label: 'Added' },
      { key: 'cashAccountType', label: 'Account Type' },
      { key: 'cashActions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'transactions-stocks',
    label: 'Stock Transactions',
    page: 'Transactions',
    pageIcon: 'receipt_long',
    respectDefaultHiddenWhenUnsaved: true,
    columns: [
      { key: 'tx_type', label: 'Type', priority: 'primary' },
      { key: 'tx_account', label: 'Account' },
      { key: 'tx_symbol', label: 'Ticker', priority: 'primary' },
      { key: 'tx_currency', label: 'Currency' },
      { key: 'tx_company', label: 'Company' },
      { key: 'tx_role', label: 'Role' },
      { key: 'tx_industry', label: 'Industry' },
      { key: 'tx_shares', label: 'Shares', priority: 'primary' },
      { key: 'tx_avg_cost', label: 'Avg Cost', priority: 'primary' },
      { key: 'tx_open_date', label: 'Open Date', priority: 'primary' },
      { key: 'tx_close_date', label: 'Close Date' },
      { key: 'tx_closing_price', label: 'Closing Price' },
      { key: 'tx_gain_loss', label: 'Gain/Loss', priority: 'primary' },
      { key: 'tx_gain_pct', label: 'Gain %' },
      { key: 'tx_last_price', label: 'Last Price' },
      { key: 'tx_price_diff', label: 'Price Diff' },
      { key: 'tx_diff_dollar', label: 'Diff $', priority: 'primary' },
      { key: 'tx_trans_date', label: 'Trans Date' },
      { key: 'tx_decision_source', label: 'Decision Source' },
      { key: 'tx_decision_source_closed', label: 'Decision Source - Closed' },
      {
        key: 'tx_final_action_at_trade',
        label: 'Final Action at Trade',
        defaultHidden: true,
        insertAfter: 'tx_decision_source_closed',
      },
      { key: 'tx_age', label: 'Age (days)' },
      { key: 'tx_since_close', label: 'Since Close' },
      { key: 'tx_actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'transactions-options',
    label: 'Option Transactions',
    page: 'Transactions',
    pageIcon: 'receipt_long',
    columns: [
      { key: 'otx_type', label: 'Type', priority: 'primary' },
      { key: 'otx_account', label: 'Account' },
      { key: 'otx_ticker', label: 'Underlying', priority: 'primary' },
      { key: 'otx_currency', label: 'Currency' },
      { key: 'otx_position', label: 'Position', priority: 'primary' },
      { key: 'otx_expiry', label: 'Expiry', priority: 'primary' },
      { key: 'otx_strike', label: 'Strike', priority: 'primary' },
      { key: 'otx_premium', label: 'Premium' },
      { key: 'otx_contracts', label: 'Contracts' },
      { key: 'otx_open_date', label: 'Open Date' },
      { key: 'otx_close_date', label: 'Close Date' },
      { key: 'otx_closing_price', label: 'Closing Price' },
      { key: 'otx_gain_loss', label: 'Gain/Loss', priority: 'primary' },
      { key: 'otx_gain_pct', label: 'Gain %' },
      { key: 'otx_mkt_value', label: 'Current Mkt Value' },
      { key: 'otx_decision_source', label: 'Decision Source' },
      { key: 'otx_decision_source_closed', label: 'Decision Source — Closed' },
      { key: 'otx_age', label: 'Age (days)' },
      { key: 'otx_since_close', label: 'Since Close' },
      { key: 'otx_actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'swing-open-trades',
    label: 'Open Trades',
    page: 'Swing Trading',
    pageIcon: 'swap_vert',
    columns: [
      { key: 'symbol', label: 'Symbol', priority: 'primary' },
      { key: 'company', label: 'Security' },
      { key: 'account', label: 'Account', priority: 'primary' },
      { key: 'decisionSource', label: 'Decision Source' },
      { key: 'openDate', label: 'Opened' },
      { key: 'daysHeld', label: 'Days Held' },
      { key: 'quantity', label: 'Quantity' },
      { key: 'price', label: 'Price', priority: 'primary' },
      { key: 'marketValue', label: 'Mkt Value' },
      { key: 'pnl', label: 'Unrealized P/L', priority: 'primary' },
      { key: 'stopLoss', label: 'Planned Stop', priority: 'primary' },
      { key: 'brokerStop', label: 'Broker Stop', priority: 'primary' },
      { key: 'target', label: 'Target' },
      { key: 'fibSwing', label: 'FIB Swing High/Low', insertAfter: 'target' },
      { key: 'stopType', label: 'Stop Type' },
      { key: 'protection', label: 'Protection', priority: 'primary' },
      { key: 'distance', label: 'To Stop' },
      { key: 'toTarget', label: 'To Target %', insertAfter: 'distance' },
      { key: 'risk', label: 'Risk', priority: 'primary' },
      { key: 'finalAction', label: 'Final Action', priority: 'primary' },
      { key: 'actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'swing-risk-monitor',
    label: 'Risk Monitor',
    page: 'Swing Trading',
    pageIcon: 'swap_vert',
    columns: [
      { key: 'symbol', label: 'Symbol', priority: 'primary' },
      { key: 'account', label: 'Account' },
      { key: 'price', label: 'Price', priority: 'primary' },
      { key: 'asOf', label: 'Price As Of' },
      { key: 'plannedStop', label: 'Planned Stop' },
      { key: 'brokerStop', label: 'Broker Stop', priority: 'primary' },
      { key: 'distance', label: 'Distance To Stop', priority: 'primary' },
      { key: 'covered', label: 'Covered Qty' },
      { key: 'protection', label: 'Protection', priority: 'primary' },
      { key: 'severity', label: 'Severity', priority: 'primary' },
      { key: 'finalAction', label: 'Final Action', priority: 'primary' },
      { key: 'actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'swing-journal',
    label: 'Trade Journal',
    page: 'Swing Trading',
    pageIcon: 'swap_vert',
    columns: [
      { key: 'symbol', label: 'Symbol', priority: 'primary' },
      { key: 'account', label: 'Account' },
      { key: 'openDate', label: 'Opened' },
      { key: 'closeDate', label: 'Closed' },
      { key: 'daysHeld', label: 'Days Held' },
      { key: 'entry', label: 'Entry' },
      { key: 'exit', label: 'Exit' },
      { key: 'pnl', label: 'Realized P/L', priority: 'primary' },
      { key: 'pnlPct', label: 'Realized %', priority: 'primary' },
      { key: 'outcome', label: 'Outcome', priority: 'primary' },
      { key: 'originalSource', label: 'Original Source' },
      { key: 'closingSource', label: 'Closing Source' },
      { key: 'thesis', label: 'Thesis' },
      { key: 'notes', label: 'Notes' },
      { key: 'actions', label: 'Details', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'scanner',
    label: 'RSI Scanner',
    page: 'Scanner',
    pageIcon: 'radar',
    columns: [
      { key: 'tracking', label: 'Tracking' },
      { key: 'symbol', label: 'Ticker', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      { key: 'rsi', label: 'RSI (14)', priority: 'primary' },
      { key: 'rsiDelta1D', label: 'RSI Δ1D' },
      { key: 'rsiSignal', label: 'RSI (9 EMA)' },
      { key: 'price', label: 'Price', priority: 'primary' },
      { key: 'change', label: 'Change', priority: 'primary' },
      { key: 'momentumShift', label: 'Trend Shift', priority: 'primary' },
      { key: 'indicators', label: 'Technical Signals' },
      { key: 'sma200', label: 'SMA 200' },
      { key: 'trendSetup200', label: 'Trend Setup' },
      { key: 'stopLoss', label: 'Stop Loss' },
      { key: 'ema9Confirmed', label: 'EMA9 Confirm' },
      { key: 'probability', label: 'Reversal P.', priority: 'primary' },
      { key: 'analystUpside', label: 'Analyst Target' },
      { key: 'gapStatus', label: 'Gap Status' },
      { key: 'priceStructure', label: 'Price Structure' },
      { key: 'status', label: 'Legacy Signal', defaultHidden: true },
      { key: 'trendSetup', label: 'Decision Trend', defaultHidden: true },
      { key: 'baseAction', label: 'Legacy Action', defaultHidden: true },
      { key: 'trigger', label: 'Trigger / Analysis', defaultHidden: true },
      { key: 'fib61_8', label: 'Fib 61.8', defaultHidden: true },
      { key: 'fibZone', label: 'Fib Zone', defaultHidden: true },
      { key: 'fibStatus', label: 'Fib Status', defaultHidden: true },
      { key: 'fibDist', label: 'Dist. to Fib 61.8 %', defaultHidden: true },
      { key: 'signalHistory', label: 'History', priority: 'primary' },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'eod-signals',
    label: 'EOD Signals',
    page: 'EOD Signals',
    pageIcon: 'timeline',
    columns: [
      { key: 'signalDate', label: 'Trading Date', priority: 'primary' },
      { key: 'daysPassed', label: 'Trading Sessions Passed' },
      { key: 'symbol', label: 'Ticker', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      { key: 'scanType', label: 'Scan' },
      { key: 'signalType', label: 'Signal', priority: 'primary' },
      { key: 'trendShift', label: 'Trend Shift' },
      { key: 'rsi', label: 'RSI' },
      { key: 'rsiDelta1D', label: 'RSI Δ1D' },
      { key: 'entryPrice', label: 'Entry Price', priority: 'primary' },
      { key: 'stopLoss', label: 'Stop Loss' },
      { key: 'riskPerShare', label: 'Risk / Share' },
      { key: 'riskPercent', label: 'Risk %' },
      { key: 'positionSizingShares', label: 'Suggested Shares' },
      { key: 'sma200', label: 'SMA 200' },
      { key: 'ema9Confirmed', label: 'EMA9 at Entry' },
      { key: 'price', label: 'Price' },
      { key: 'lastPrice', label: 'Last Price' },
      { key: 'priceDiff', label: 'Price Diff' },
      { key: 'diffPct', label: 'Diff %', priority: 'primary' },
      { key: 'reversalProbability', label: 'Reversal' },
      { key: 'volumeSignal', label: 'Volume' },
      { key: 'ruleVersion', label: 'Mode' },
      { key: 'signalState', label: 'State', priority: 'primary' },
      { key: 'actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'signals-audit',
    label: 'Signal Tracker',
    page: 'Signal Tracker',
    pageIcon: 'fact_check',
    columns: [
      { key: 'symbol', label: 'Ticker', priority: 'primary' },
      { key: 'role', label: 'Role' },
      { key: 'signalDate', label: 'Signal Date', priority: 'primary' },
      { key: 'daysSince', label: 'Days Since', priority: 'primary' },
      { key: 'signalType', label: 'Signal Type', priority: 'primary' },
      {
        key: 'lifecycleStatus',
        label: 'Lifecycle Status',
        priority: 'primary',
        insertAfter: 'signalType',
      },
      { key: 'source', label: 'Source' },
      { key: 'signalPrice', label: 'Signal Price' },
      {
        key: 'currentPrice',
        label: 'Current Price',
        priority: 'primary',
        insertAfter: 'signalPrice',
      },
      { key: 'return5D', label: '5D %' },
      { key: 'return20D', label: '20D %' },
      { key: 'return1M', label: '1M %' },
      { key: 'today', label: 'Today vs Signal %', priority: 'primary' },
      { key: 'todayVsActioned', label: 'Today vs Actioned %', priority: 'primary' },
      { key: 'myAction', label: 'My Action', priority: 'primary' },
      { key: 'rowActions', label: 'Record / Edit', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'analytics-performance-sources',
    label: 'Performance by Decision Source',
    page: 'Analytics',
    pageIcon: 'insights',
    columns: [
      { key: 'source', label: 'Decision Source', priority: 'primary' },
      { key: 'currency', label: 'Currency', priority: 'primary' },
      { key: 'closedCount', label: 'Closed', priority: 'primary' },
      { key: 'winCount', label: 'Wins' },
      { key: 'winRatePct', label: 'Win Rate' },
      { key: 'averageReturnPct', label: 'Avg Return' },
      { key: 'averageHoldingDays', label: 'Avg Days' },
      { key: 'realized', label: 'Realized P/L', priority: 'primary' },
      { key: 'openCount', label: 'Open', priority: 'primary' },
      { key: 'unrealized', label: 'Unrealized P/L', priority: 'primary' },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'analytics-performance-details',
    label: 'Performance Details',
    page: 'Analytics',
    pageIcon: 'insights',
    columns: [
      { key: 'ticker', label: 'Ticker', priority: 'primary' },
      { key: 'transactionDate', label: 'Transaction Date', priority: 'primary', insertAfter: 'ticker' },
      { key: 'account', label: 'Account' },
      { key: 'role', label: 'Role' },
      { key: 'status', label: 'Status', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      { key: 'entrySource', label: 'Entry Source' },
      { key: 'closingSource', label: 'Closing Source' },
      { key: 'openDate', label: 'Open Date' },
      { key: 'closeDate', label: 'Close Date', priority: 'primary' },
      { key: 'ageDays', label: 'Age (days)' },
      { key: 'sinceCloseDays', label: 'Since Close' },
      { key: 'quantity', label: 'Quantity', priority: 'primary' },
      { key: 'averageCost', label: 'Avg Cost' },
      { key: 'exitOrCurrentPrice', label: 'Exit / Current Price' },
      { key: 'profitLoss', label: 'Realized / Unrealized P/L', priority: 'primary' },
      { key: 'profitLossPct', label: 'P/L %' },
      { key: 'details', label: 'Details', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'analytics-close-sources',
    label: 'Close Effectiveness Summary',
    page: 'Analytics',
    pageIcon: 'insights',
    columns: [
      { key: 'key', label: 'Group', priority: 'primary' },
      { key: 'totalCloses', label: 'Closes', priority: 'primary' },
      { key: 'eligibleCount', label: 'Eligible' },
      { key: 'favorableCount', label: 'Favorable' },
      { key: 'favorablePct', label: 'Favorable %', priority: 'primary' },
      { key: 'averageAvoidedDeclinePct', label: 'Avg Avoided Decline', priority: 'primary' },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'analytics-close-details',
    label: 'Individual Close Decisions',
    page: 'Analytics',
    pageIcon: 'insights',
    respectDefaultHiddenWhenUnsaved: true,
    columns: [
      { key: 'ticker', label: 'Ticker', priority: 'primary' },
      { key: 'account', label: 'Account' },
      { key: 'role', label: 'Role' },
      { key: 'closeDate', label: 'Close Date', priority: 'primary' },
      { key: 'ageDays', label: 'Age (days)' },
      { key: 'sinceCloseDays', label: 'Since Close' },
      { key: 'decisionSource', label: 'Closing Source', priority: 'primary' },
      { key: 'entrySource', label: 'Entry Source', defaultHidden: true },
      { key: 'finalActionAtClose', label: 'Final Action at Close', priority: 'primary' },
      { key: 'quantitySold', label: 'Qty Sold' },
      { key: 'executionPrice', label: 'Close Price' },
      { key: 'lastPrice', label: 'Last Price', priority: 'primary', insertAfter: 'executionPrice' },
      { key: 'futurePrice', label: 'Price at Evaluation', insertAfter: 'lastPrice' },
      { key: 'postClosePct', label: 'Post-close % Move', priority: 'primary' },
      { key: 'avoidedValue', label: 'Avoided $ Impact', priority: 'primary' },
      { key: 'lastPriceDiff', label: 'Diff $ vs Last Price', insertAfter: 'avoidedValue' },
      { key: 'status', label: 'Outcome', priority: 'primary' },
      { key: 'details', label: 'Details', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'value-screener',
    label: 'Value Screener',
    page: 'Value Screener',
    pageIcon: 'analytics',
    columns: [
      { key: 'ticker', label: 'Ticker', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      { key: 'description', label: 'Description', priority: 'primary' },
      { key: 'technicalState', label: 'Technical State', priority: 'primary' },
      { key: 'score', label: 'Score', priority: 'primary' },
      { key: 'actionTrigger', label: 'Action Trigger', priority: 'primary' },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'watchlist',
    label: 'Watchlist',
    page: 'Watchlist',
    pageIcon: 'visibility',
    columns: [
      { key: 'symbol', label: 'Ticker', priority: 'primary' },
      { key: 'company', label: 'Description', priority: 'primary' },
      { key: 'currency', label: 'Currency' },
      // Role is no longer a Watchlist column (technical monitoring is role-neutral); the monitoring tier keeps its place.
      { key: 'tier', label: 'Tier', insertAfter: 'currency' },
      { key: 'earningsDate', label: 'Earnings Date' },
      { key: 'price', label: 'Last Price', priority: 'primary' },
      { key: 'change', label: 'Change $' },
      { key: 'changePct', label: 'Change %', priority: 'primary' },
      { key: 'change5d', label: '5D %' },
      { key: 'change1m', label: '1M %' },
      { key: 'analystTarget', label: 'Analyst Target' },
      { key: 'fwdDivPerShare', label: 'Fwd Div/Share', insertAfter: 'analystTarget' },
      { key: 'fwdYieldPct', label: 'Fwd Yield %', insertAfter: 'fwdDivPerShare' },
      { key: 'week52', label: '52W Range' },
      { key: 'sector', label: 'Sector' },
      { key: 'rsi', label: 'RSI (14)', priority: 'primary' },
      { key: 'trendSetup', label: 'Trend Setup' },
      { key: 'reversalP', label: 'Reversal P.' },
      { key: 'momentumShift', label: 'Momentum Shift' },
      { key: 'channel', label: 'CHANNEL' },
      { key: 'priceStructure', label: 'Price Structure' },
      { key: 'buyScore', label: 'Buy Score' },
      { key: 'gapStatus', label: 'Gap Status' },
      { key: 'technicalStatus', label: 'Technical Status', insertAfter: 'gapStatus', priority: 'primary' },
      { key: 'technical', label: 'Technical' },
      { key: 'valueScore', label: 'Value Score' },
      { key: 'valueStatus', label: 'Value Status' },
      { key: 'maStatus', label: 'MA Status' },
      { key: 'fibSwing', label: 'Fib Swing High/Low', defaultHidden: true },
      { key: 'fib38_2', label: 'Fib 38.2', defaultHidden: true },
      { key: 'fib50', label: 'Fib 50', defaultHidden: true },
      { key: 'fib61_8', label: 'Fib 61.8', defaultHidden: true },
      { key: 'fib78_6', label: 'Fib 78.6', defaultHidden: true },
      { key: 'fibZone', label: 'Fib Zone', defaultHidden: true },
      { key: 'fibStatus', label: 'Fib Status', defaultHidden: true },
      { key: 'fibDist', label: 'Dist. to Fib 61.8 %', defaultHidden: true },
      { key: 'actions', label: 'Actions', pinned: true },
      { key: 'colConfig', label: '', pinned: true },
    ],
  },
  {
    id: 'trading-opportunities',
    label: 'Trading Opportunities',
    page: 'Trading Opportunities',
    pageIcon: 'local_fire_department',
    respectDefaultHiddenWhenUnsaved: true,
    profileDefaults: {
      Swing: [
        'symbol',
        'swing',
        'rr',
        'setupQuality',
        'manualR',
        'fibSwing',
        'risk',
        'fit',
        'candidateAction',
        'intradayStatus',
        'finalAction',
        'heldRole',
        'sectorHeat',
        'sector',
      ],
      Strategic: [
        'symbol',
        'strategic',
        'rr',
        'setupQuality',
        'risk',
        'fit',
        'candidateAction',
        'intradayStatus',
        'finalAction',
        'heldRole',
        'sectorHeat',
        'sector',
      ],
    },
    columns: [
      { key: 'symbol', label: 'Symbol', required: true, priority: 'primary' },
      { key: 'swing', label: 'Swing Opportunity Score', priority: 'primary' },
      { key: 'strategic', label: 'Strategic Score', priority: 'primary' },
      { key: 'rr', label: 'Market R' },
      { key: 'setupQuality', label: 'SETUP QUALITY', insertAfter: 'rr', priority: 'primary' },
      { key: 'manualR', label: 'Manual R', priority: 'primary' },
      { key: 'fibSwing', label: 'FIB Swing High/Low', insertAfter: 'rr', priority: 'primary' },
      { key: 'setupKind', label: 'Setup Status', defaultHidden: true },
      { key: 'risk', label: 'Risk' },
      { key: 'fit', label: 'Portfolio Fit' },
      { key: 'candidateAction', label: 'Candidate Action', insertAfter: 'fit', priority: 'primary' },
      { key: 'intradayStatus', label: 'Intraday Status', insertAfter: 'candidateAction' },
      { key: 'rsiDivergence', label: 'RSI Divergence', insertAfter: 'intradayStatus', defaultHidden: true },
      { key: 'finalAction', label: 'Holding Action', priority: 'primary' },
      { key: 'heldRole', label: 'Held Role', insertAfter: 'finalAction' },
      { key: 'sectorHeat', label: 'Sector / Theme Heat', priority: 'primary' },
      { key: 'sector', label: 'Sector' },
      { key: 'price', label: 'Price', defaultHidden: true },
      { key: 'rsi14', label: 'RSI (14)', defaultHidden: true },
      { key: 'macdHist', label: 'MACD Hist.', defaultHidden: true },
      { key: 'ema20', label: 'EMA 20', defaultHidden: true },
      { key: 'sma50', label: 'SMA 50', defaultHidden: true },
      { key: 'sma200', label: 'SMA 200', defaultHidden: true },
      { key: 'volumeRatio', label: 'Volume Ratio', defaultHidden: true },
      { key: 'rs20', label: 'Sector Heat 20D (pp)', defaultHidden: true },
      { key: 'rs60', label: 'Sector Heat 60D (pp)', defaultHidden: true },
      { key: 'stock20d', label: 'Stock 20D %', defaultHidden: true },
      { key: 'bench20d', label: 'Benchmark 20D %', defaultHidden: true },
      { key: 'entry', label: 'Entry', defaultHidden: true },
      { key: 'stop', label: 'Stop', defaultHidden: true },
      { key: 'target', label: 'Target', defaultHidden: true },
      { key: 'riskPct', label: 'Risk %', defaultHidden: true },
      { key: 'rewardPct', label: 'Reward %', defaultHidden: true },
      { key: 'owned', label: 'Owned', defaultHidden: true },
      { key: 'sources', label: 'Sources', defaultHidden: true },
      { key: 'weightPct', label: 'Portfolio Weight %', defaultHidden: true },
      { key: 'sectorWeightPct', label: 'Sector Weight %', defaultHidden: true },
      { key: 'positionHeadroom', label: 'Position Headroom', defaultHidden: true },
      { key: 'sectorHeadroom', label: 'Sector Headroom', defaultHidden: true },
      { key: 'accounts', label: 'Accounts', defaultHidden: true },
      { key: 'industry', label: 'Industry', defaultHidden: true },
      { key: 'swingCompleteness', label: 'Swing Completeness %', defaultHidden: true },
      { key: 'strategicCompleteness', label: 'Strategic Completeness %', defaultHidden: true },
      { key: 'dataAsOf', label: 'Data As Of', defaultHidden: true },
      { key: 'status', label: 'Data Status', defaultHidden: true },
    ],
  },
];
