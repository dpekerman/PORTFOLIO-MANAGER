import { isoDate } from './factories';
import { signalState } from './signals-audit';

/** Mutable mock state for the RSI divergence evidence endpoint (default OFF, like RsiDivergence:PublishEnabled). */
export const rsiState = {
  enabled: false,
  items: [] as Record<string, unknown>[],
  status: null as Record<string, unknown> | null,
};

export function resetRsi(): void {
  rsiState.enabled = false;
  rsiState.items = [];
  rsiState.status = null;
}

/** What `GET /api/rsi-divergence/status` returns (the Automation tab). Defaults to a skipped pass on stale provider data. */
export function rsiStatusResponse() {
  return {
    enabled: rsiState.enabled,
    status: 'Skipped',
    reason: 'StaleProviderData',
    targetSession: '2026-12-16',
    lastEvaluatedSession: '2026-12-15',
    lastAttemptUtc: '2026-12-17T01:46:00Z',
    lastSuccessfulRefreshUtc: '2026-12-16T23:10:00Z',
    dataFreshness: 'Stale',
    confirmedBullish: 7,
    confirmedBearish: 2,
    publishedEventCount: 0,
    activeEventCount: 0,
    attempts: 2,
    symbols: 195,
    evaluable: 102,
    staleSession: 91,
    ...(rsiState.status ?? {}),
  };
}

export function rsiEvidence(symbol: string, over: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    symbol,
    status: 'BullishDivergence',
    direction: 'Bullish',
    eventId: 900,
    ruleVersion: 'RSI-DIV-1',
    confirmedSession: '2026-12-08',
    pivot1Date: '2026-11-16',
    pivot1Close: 135.4,
    pivot1Rsi: 28.1,
    pivot2Date: '2026-12-03',
    pivot2Close: 131.2,
    pivot2Rsi: 33.4,
    endedSession: null,
    statusReason: null,
    capturedAtUtc: '2026-12-08T22:05:00Z',
    lastValidatedAtUtc: '2026-12-08T22:05:00Z',
    evidenceHealth: 'Fresh',
    unavailableReason: null,
    isActionable: false,
    kind: 'TechnicalEvent',
    ...over,
  };
}

export function enableRsi(items: Record<string, unknown>[]): void {
  rsiState.enabled = true;
  rsiState.items = items;
}

/** What `GET /api/rsi-divergence/evidence?symbols=...` returns. */
export function rsiResponse(query: URLSearchParams) {
  const wanted = (query.get('symbols') ?? '')
    .split(',')
    .map((s) => s.trim().toUpperCase())
    .filter(Boolean);
  return {
    enabled: rsiState.enabled,
    ruleVersion: 'RSI-DIV-1',
    generatedAtUtc: '2026-12-09T12:00:00Z',
    items: rsiState.enabled ? rsiState.items.filter((i) => wanted.includes(String(i['symbol']).toUpperCase())) : [],
  };
}

const horizon = (pct: number | null, daysAgo: number) => ({
  pct,
  evalDate: pct === null ? null : isoDate(-daysAgo),
  evalPrice: pct === null ? null : Math.round(100 * (1 + pct / 100) * 100) / 100,
  status: pct === null ? 'Pending' : 'Complete',
});

/** Stored RSI-DIV-1 Technical Events for the Signal Tracker: one active bullish, one invalidated bearish, one expired bullish. */
export function seedRsiTechnicalEvents(): void {
  const base = {
    role: null,
    dateAnomaly: false,
    category: 'Advisory',
    source: 'TechnicalAnalysis',
    currency: 'CAD',
    hasNote: false,
    linkedTransactionId: null,
    linkKind: 'None',
    origin: 'Live',
    recordKind: 'TechnicalEvent',
    score: null,
    return5D: horizon(null, 0),
    return20D: horizon(null, 0),
    return1M: horizon(null, 0),
    today: horizon(1.1, 0),
    myAction: 'N/A',
    effectiveState: null,
    isActionable: null,
    evidenceHealth: null,
    currentPrice: null,
    currentPriceStatus: 'Unavailable',
  };
  signalState.rows.push(
    {
      ...base,
      id: 71,
      symbol: 'RSIBULL.TO',
      signalType: 'TE:RSI_BULLISH_DIVERGENCE',
      signalTypeLabel: 'RSI Bullish Divergence',
      direction: 'Buy',
      confirmedSessionDate: '2026-12-08',
      signalDate: isoDate(-3),
      daysSince: 3,
      signalPrice: 131.2,
      status: 'Active',
      episodeActive: true,
    },
    {
      ...base,
      id: 72,
      symbol: 'RSIBEAR.TO',
      signalType: 'TE:RSI_BEARISH_DIVERGENCE',
      signalTypeLabel: 'RSI Bearish Divergence',
      direction: 'Sell',
      confirmedSessionDate: '2026-11-20',
      signalDate: isoDate(-15),
      daysSince: 15,
      signalPrice: 71.86,
      status: 'Invalidated',
      statusReason: 'Close beyond the second pivot',
      statusChangedAtUtc: '2026-12-01T22:00:00Z',
      episodeActive: false,
    },
    {
      ...base,
      id: 73,
      symbol: 'RSIOLD.TO',
      signalType: 'TE:RSI_BULLISH_DIVERGENCE',
      signalTypeLabel: 'RSI Bullish Divergence',
      direction: 'Buy',
      confirmedSessionDate: '2026-10-20',
      signalDate: isoDate(-40),
      daysSince: 40,
      signalPrice: 22.4,
      status: 'Expired',
      statusReason: '20 completed sessions after confirmation',
      statusChangedAtUtc: '2026-11-18T22:00:00Z',
      episodeActive: false,
    },
  );
}

/** Stored-event detail context (what ContextJson holds). */
export function rsiDetailContext(row: Record<string, unknown>): Record<string, unknown> {
  const bullish = row['signalType'] === 'TE:RSI_BULLISH_DIVERGENCE';
  return {
    policy: 'RSI-DIV-1',
    ruleVersion: 'RSI-DIV-1',
    technicalDirection: bullish ? 'Bullish' : 'Bearish',
    isActionable: false,
    pivot1: { date: '2026-11-16', close: bullish ? 135.4 : 69.34, rsi: bullish ? 28.1 : 77.8 },
    pivot2: { date: '2026-12-03', close: bullish ? 131.2 : 71.86, rsi: bullish ? 33.4 : 74.7 },
    separation: 13,
    priceDiffPct: 3.1,
    rsiDiff: 5.3,
    captureTiming: row['id'] === 73 ? 'LateCapture' : 'SameSession',
    captureLagSessions: row['id'] === 73 ? 4 : 0,
    evidenceHealth: 'Fresh',
    reasonCodes: ['RSI_DIVERGENCE_CONFIRMED'],
  };
}
