import type { Page } from '@playwright/test';
import type { FinalActionResult, TechnicalStatusResult } from '../src/app/core/models/portfolio.models';
import { opportunityState } from './fixtures/opportunities';
import { enableRsi, rsiEvidence, rsiState, seedRsiTechnicalEvents } from './fixtures/rsi-divergence';
import { expectNoHorizontalPageOverflow, settle } from './support/overflow';
import { expect, test } from './support/test';

/**
 * Backlog #6: RSI-DIV-1 divergence evidence across Signal Tracker, Trading Opportunities, Watchlist and Portfolio, with deterministic
 * mocked API fixtures. Divergence is TECHNICAL EVIDENCE: it must never appear as an investment recommendation or a BUY/SELL label.
 * The feature is off by default (RsiDivergence:PublishEnabled=false): the first test proves nothing is shown then.
 */

const isPhone = (name: string) => name.startsWith('mobile');

/** Closes the Signal Tracker details dialog and waits until it is gone (on phones it is a full-screen overlay). */
async function closeDialog(page: Page) {
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
}

/** Closes the opportunity details panel when it overlays the grid (tablet and phones); a no-op on desktop. */
async function closeDetails(page: Page) {
  const close = page.getByTestId('details-close');
  if (await close.isVisible()) await close.click();
}
const SESSION = '2026-12-08';

function fa(symbol: string, source: 'Portfolio' | 'Watchlist', over: Partial<FinalActionResult> = {}): FinalActionResult {
  return {
    symbol, source, itemId: null, role: 'Swing', finalAction: 'Hold / Monitor', finalActionId: 'HOLD/MONITOR', category: 'Advisory',
    direction: 'Neutral', severity: 'hold', priority: 'INFORMATIONAL', finalActionClass: 'ma-hold', trendSetup: 'Quality Trend Entry',
    momentumShift: 'Neutral / Weakening', baseAction: 'Stand By', gapStatus: 'No Gap', hoverDescription: 'Hold and monitor.',
    reason: null, hasHardStructuralNegative: false, analysisPrice: 10, analysisTicker: symbol, analysisCurrency: 'CAD',
    trendSetupReason: '', momentumShiftReason: 'Short-term momentum', trendSetupClass: '', momentumShiftClass: 'ms-neutral', gapScore: 0, gapPct: 0,
    isActionable: false, reasonCodes: [], originalAction: null, evaluationState: 'CurrentValid', evidenceHealth: 'Fresh',
    dataAsOfDate: SESSION, expectedSession: SESSION, lastSuccessfulEvaluationUtc: '2026-12-08T22:30:00Z', quoteVerification: 'Unavailable',
    ...over,
  } as FinalActionResult;
}

const technical = (): TechnicalStatusResult => ({
  status: 'NeutralConsolidating', label: 'Neutral / Consolidating', priority: 5, reason: 'No decisive technical condition.',
  indicators: ['RSI 50.0'], dataSession: SESSION, freshness: 'Fresh', conflicts: [],
});

async function mockFinalActions(page: Page, portfolio: FinalActionResult[], watchlist: FinalActionResult[], statuses: Record<string, TechnicalStatusResult>) {
  await page.route(
    (url) => url.pathname === '/api/final-actions',
    (route) => route.fulfill({ json: { portfolio, watchlist, technicalStatuses: statuses, computedAtUtc: '2026-12-08T22:30:00Z' } }),
  );
}

test.describe('Backlog #6 RSI divergence: default OFF', () => {
  test('shows no divergence anywhere and asks the evidence endpoint only until it says disabled', async ({ page, mocks, errors }, testInfo) => {
    await mockFinalActions(page, [], [fa('SHOP', 'Watchlist')], { SHOP: technical() });
    await page.goto('/watchlist');
    if (!isPhone(testInfo.project.name)) {
      await expect(page.getByTestId('wl-technical-status').first()).toBeVisible();
      await expect(page.getByTestId('rsi-divergence-chip')).toHaveCount(0);
    }
    expect(mocks.requests.filter((r) => r.includes('/api/rsi-divergence/evidence')).length).toBeLessThanOrEqual(2);
    await page.goto('/trading-opportunities');
    await page.getByTestId('opportunities-table').locator('tr.opp-row').first().click();
    await expect(page.getByTestId('details-rsi-divergence')).toHaveCount(0);
    expect(errors).toEqual([]);
  });
});

test.describe('Backlog #6 RSI divergence: Signal Tracker Technical Events', () => {
  const openFilters = async (page: Page) => page.getByRole('button', { name: /Filters/ }).click();
  const showAllStatuses = async (page: Page) => {
    if (!(await page.getByRole('combobox', { name: 'Status' }).isVisible())) await openFilters(page);
    await page.getByRole('combobox', { name: 'Status' }).click();
    await page.getByRole('option', { name: 'All', exact: true }).click();
    await expect(page.getByRole('listbox')).toHaveCount(0);
  };

  test('RSI divergence events are Technical Events: labelled, My Action N/A, no recommendation actions, never in Investment Recommendations', async ({ page }) => {
    seedRsiTechnicalEvents();
    await page.goto('/signal-tracker');
    await openFilters(page);
    await page.getByRole('combobox', { name: 'Category' }).click();
    await page.getByRole('option', { name: 'Technical Events', exact: true }).click();
    await showAllStatuses(page);

    for (const [symbol, label] of [['RSIBULL.TO', 'RSI Bullish Divergence'], ['RSIBEAR.TO', 'RSI Bearish Divergence'], ['RSIOLD.TO', 'RSI Bullish Divergence']]) {
      const row = page.locator('tr.signal-row:visible', { hasText: symbol });
      await expect(row).toBeVisible();
      await expect(row).toContainText(label);
      await expect(row.getByTestId('kind-badge')).toHaveText('Event');
      await expect(row).toContainText('N/A');
      await expect(row.locator('.record-btn')).toHaveCount(0);
      await expect(row.locator('.dismiss-btn')).toHaveCount(0);
    }

    await page.getByRole('combobox', { name: 'Category' }).click();
    await page.getByRole('option', { name: 'Investment Recommendations', exact: true }).click();
    await expect(page.locator('tr.signal-row:visible', { hasText: 'RSIBULL.TO' })).toHaveCount(0);
    await expect(page.locator('tr.signal-row:visible', { hasText: 'RSIBEAR.TO' })).toHaveCount(0);
  });

  test('details show pivots, RSI values, confirmation, status and the invalidation or expiry explanation', async ({ page }) => {
    seedRsiTechnicalEvents();
    await page.goto('/signal-tracker');
    await page.getByTestId('kpi-technical').click();
    await showAllStatuses(page);

    await page.locator('tr.signal-row:visible', { hasText: 'RSIBULL.TO' }).click();
    let dialog = page.getByRole('dialog');
    const evidence = dialog.getByTestId('rsi-divergence-evidence');
    await expect(evidence).toBeVisible();
    await expect(evidence.getByTestId('rsi-div-direction')).toHaveText('Bullish');
    await expect(evidence.getByTestId('rsi-div-pivot1')).toContainText('2026-11-16');
    await expect(evidence.getByTestId('rsi-div-pivot1')).toContainText('RSI 28.1');
    await expect(evidence.getByTestId('rsi-div-pivot2')).toContainText('2026-12-03');
    await expect(evidence.getByTestId('rsi-div-pivot2')).toContainText('RSI 33.4');
    await expect(evidence.getByTestId('rsi-div-capture')).toContainText('confirmation session');
    await expect(evidence.getByTestId('rsi-div-end')).toContainText('Still active');
    await expect(dialog).toContainText('RSI-DIV-1');
    await expect(dialog).not.toContainText('Priority score');
    await expect(dialog.getByRole('region', { name: 'My action' })).toHaveCount(0);
    await expect(evidence).toContainText('never an instruction');
    await closeDialog(page);

    await page.locator('tr.signal-row:visible', { hasText: 'RSIBEAR.TO' }).click();
    dialog = page.getByRole('dialog');
    await expect(dialog.getByTestId('rsi-div-direction')).toHaveText('Bearish');
    await expect(dialog.getByTestId('rsi-div-end')).toContainText('Invalidated on 2026-12-01');
    await expect(dialog.getByTestId('rsi-div-end')).toContainText('Close beyond the second pivot');
    await closeDialog(page);

    await page.locator('tr.signal-row:visible', { hasText: 'RSIOLD.TO' }).click();
    dialog = page.getByRole('dialog');
    await expect(dialog.getByTestId('rsi-div-end')).toContainText('Expired on 2026-11-18');
    await expect(dialog.getByTestId('rsi-div-end')).toContainText('20 completed sessions');
    await expect(dialog.getByTestId('rsi-div-capture')).toContainText('Late capture: 4 completed sessions');
  });
});

test.describe('Backlog #6 RSI divergence: Trading Opportunities', () => {
  const withEvidence = (bySymbol: Record<string, Record<string, unknown>>) => {
    for (const row of opportunityState.rows) {
      const e = bySymbol[row.symbol];
      if (e) (row as unknown as Record<string, unknown>)['rsiDivergence'] = e;
    }
  };

  test('the details panel shows every divergence state with confirmation session and evidence health, and no buy/sell label', async ({ page }) => {
    withEvidence({
      'QRK.TO': rsiEvidence('QRK.TO'),
      'PLW.TO': rsiEvidence('PLW.TO', { status: 'BearishDivergence', direction: 'Bearish', pivot1Close: 69.34, pivot2Close: 71.86 }),
      'CCA.TO': rsiEvidence('CCA.TO', { status: 'AwaitingConfirmation', confirmedSession: null, eventId: null }),
      'BRQ.TO': rsiEvidence('BRQ.TO', { status: 'Invalidated', endedSession: '2026-12-10', statusReason: 'Close beyond the second pivot' }),
      'ZEN.NE': rsiEvidence('ZEN.NE', {
        status: 'Unavailable', direction: null, confirmedSession: null, eventId: null, pivot1Date: null, pivot2Date: null,
        unavailableReason: 'UnderlyingMappingNotApproved', evidenceHealth: 'Fresh',
      }),
    });
    await page.goto('/trading-opportunities');
    await page.getByTestId('score-filter').click();
    await page.getByRole('option', { name: /All/ }).first().click();
    const table = page.getByTestId('opportunities-table');
    const panel = page.getByTestId('details-panel');
    const expectations: [string, string][] = [
      ['QRK.TO', 'Bullish Divergence'],
      ['PLW.TO', 'Bearish Divergence'],
      ['CCA.TO', 'Awaiting Confirmation'],
      ['BRQ.TO', 'Invalidated'],
      ['ZEN.NE', 'Unavailable'],
    ];
    for (const [symbol, text] of expectations) {
      await table.locator(`tr.opp-row[data-symbol="${symbol}"]`).click();
      const section = panel.getByTestId('details-rsi-divergence');
      await expect(section).toContainText(text);
      await expect(section).toContainText('RSI-DIV-1');
      await expect(section).toContainText('Fresh');
      await expect(section).not.toContainText(/\b(buy now|sell now)\b/i);
      await closeDetails(page);
    }
    await table.locator('tr.opp-row[data-symbol="QRK.TO"]').click();
    await expect(panel.getByTestId('rsi-div-confirmed')).toContainText('2026-12-08');
    await expect(panel.getByTestId('rsi-div-pivot1')).toContainText('RSI 28.1');
    await closeDetails(page);
    await table.locator('tr.opp-row[data-symbol="ZEN.NE"]').click();
    await expect(panel.getByTestId('rsi-div-unavailable')).toContainText('underlying');
  });

  test('expired and no-divergence states are shown, and scores, Candidate Action and Holding Action are untouched', async ({ page }) => {
    const before = opportunityState.rows.map((r) => ({ s: r.swing.score, c: r.candidateActions?.swing.label, f: r.finalAction.kind }));
    withEvidence({
      'QRK.TO': rsiEvidence('QRK.TO', { status: 'Expired', endedSession: '2026-12-09', statusReason: '20 completed sessions after confirmation' }),
      'PLW.TO': rsiEvidence('PLW.TO', { status: 'NoDivergence', direction: null, confirmedSession: null, eventId: null, pivot1Date: null, pivot2Date: null }),
    });
    await page.goto('/trading-opportunities');
    await page.getByTestId('score-filter').click();
    await page.getByRole('option', { name: /All/ }).first().click();
    const table = page.getByTestId('opportunities-table');
    const panel = page.getByTestId('details-panel');
    await table.locator('tr.opp-row[data-symbol="QRK.TO"]').click();
    await expect(panel.getByTestId('details-rsi-divergence')).toContainText('Expired');
    await closeDetails(page);
    await table.locator('tr.opp-row[data-symbol="PLW.TO"]').click();
    await expect(panel.getByTestId('details-rsi-divergence')).toContainText('No Divergence');
    expect(opportunityState.rows.map((r) => ({ s: r.swing.score, c: r.candidateActions?.swing.label, f: r.finalAction.kind }))).toEqual(before);
  });
});

test.describe('Backlog #6 RSI divergence: Watchlist and Portfolio', () => {
  test('the Watchlist technical cell shows a bullish divergence chip as evidence only, and hides No Divergence / Unavailable', async ({ page, errors }, testInfo) => {
    test.skip(isPhone(testInfo.project.name), 'Phones use cards without the technical-status column.');
    enableRsi([
      rsiEvidence('SHOP'),
      rsiEvidence('BAM.TO', { status: 'NoDivergence', direction: null, confirmedSession: null, eventId: null, pivot1Date: null, pivot2Date: null }),
      rsiEvidence('ENB.TO', { status: 'Unavailable', direction: null, confirmedSession: null, eventId: null, unavailableReason: 'UnderlyingMappingNotApproved' }),
    ]);
    await mockFinalActions(page, [], [fa('SHOP', 'Watchlist'), fa('BAM.TO', 'Watchlist'), fa('ENB.TO', 'Watchlist')],
      { SHOP: technical(), 'BAM.TO': technical(), 'ENB.TO': technical() });
    await page.goto('/watchlist');
    const chips = page.getByTestId('rsi-divergence-chip');
    await expect(chips).toHaveCount(1);
    await expect(chips.first()).toHaveText('Bullish Divergence');
    await expect(chips.first()).toHaveAttribute('aria-label', /not a recommendation/);
    await expect(chips.first()).not.toContainText(/\b(buy|sell)\b/i);
    await settle(page);
    await expectNoHorizontalPageOverflow(page);
    expect(errors).toEqual([]);
  });

  test('the Portfolio momentum cell shows a bearish divergence without changing the existing action label', async ({ page, errors }, testInfo) => {
    test.skip(isPhone(testInfo.project.name), 'Phones use cards without the momentum-shift column.');
    enableRsi([rsiEvidence('AAPL', { status: 'BearishDivergence', direction: 'Bearish' })]);
    await mockFinalActions(page, [fa('AAPL', 'Portfolio', { finalAction: 'Hold / Monitor' })], [], {});
    await page.goto('/portfolio');
    const chip = page.getByTestId('rsi-divergence-chip');
    await expect(chip).toHaveCount(1);
    await expect(chip).toHaveText('Bearish Divergence');
    await expect(page.getByText('Hold / Monitor').first()).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('computed evidence is labelled as computed (not recorded) next to the existing chip', async ({ page, errors }, testInfo) => {
    test.skip(isPhone(testInfo.project.name), 'Phones use cards without the technical-status column.');
    enableRsi([rsiEvidence('SHOP', { source: 'Computed', eventId: null, capturedAtUtc: null })]);
    await mockFinalActions(page, [], [fa('SHOP', 'Watchlist')], { SHOP: technical() });
    await page.goto('/watchlist');
    const chip = page.getByTestId('rsi-divergence-chip');
    await expect(chip).toHaveCount(1);
    await expect(chip).toHaveAttribute('data-source', 'Computed');
    await expect(chip).toContainText('computed');
    expect(errors).toEqual([]);
  });
});

test.describe('Backlog #6 RSI divergence: Automation status', () => {
  test('shows the last pass, freshness, computed and recorded counts and the retry reason in the existing Automation tab', async ({ page, errors }) => {
    enableRsi([]);
    await page.goto('/config');
    await page.getByRole('tab', { name: /Automation/ }).click();
    const status = page.getByTestId('rsi-divergence-status');
    await expect(status).toBeVisible();
    await expect(status.getByTestId('rsi-status-session')).toHaveText('2026-12-15');
    await expect(status.getByTestId('rsi-status-freshness')).toHaveText('Stale');
    await expect(status.getByTestId('rsi-status-confirmed')).toHaveText('7 bullish / 2 bearish');
    await expect(status.getByTestId('rsi-status-published')).toHaveText('0');
    await expect(status.getByTestId('rsi-status-reason')).toContainText('retrying automatically');
    await settle(page);
    await expectNoHorizontalPageOverflow(page);
    expect(errors).toEqual([]);
  });

  test('shows a status recovered after a restart without claiming a fresh evaluation', async ({ page, errors }) => {
    enableRsi([]);
    rsiState.status = {
      status: 'Published', reason: 'RecoveredFromEvents', reconstructed: true, dataFreshness: 'Fresh', lastEvaluatedSession: '2026-12-16',
      confirmedBullish: 1, confirmedBearish: 0, publishedEventCount: 1, activeEventCount: 1, symbols: 0, evaluable: 0, staleSession: 0, attempts: 0,
    };
    await page.goto('/config');
    await page.getByRole('tab', { name: /Automation/ }).click();
    const status = page.getByTestId('rsi-divergence-status');
    await expect(status.getByTestId('rsi-status-session')).toHaveText('2026-12-16');
    await expect(status.getByTestId('rsi-status-published')).toHaveText('1');
    await expect(status.getByTestId('rsi-status-recovered')).toContainText('Recovered after a restart');
    expect(errors).toEqual([]);
  });

  test('is absent when the feature is off', async ({ page, errors }) => {
    await page.goto('/config');
    await page.getByRole('tab', { name: /Automation/ }).click();
    await expect(page.getByRole('heading', { level: 2, name: /EOD Automation/ })).toBeVisible();
    await expect(page.getByTestId('rsi-divergence-status')).toHaveCount(0);
    expect(errors).toEqual([]);
  });
});
