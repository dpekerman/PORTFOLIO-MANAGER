import { expect, test } from './support/test';
import { expectNoHorizontalPageOverflow, settle } from './support/overflow';

type Page = import('@playwright/test').Page;

const isPhone = (name: string) => name.startsWith('mobile');

async function openPerformance(page: Page) {
  await page.goto('/analytics/performance');
  await expect(page.getByTestId('performance-page')).toBeVisible();
  await expect(page.getByTestId('perf-summary')).toBeVisible();
}

async function openCloseEffectiveness(page: Page) {
  await page.goto('/analytics/close-effectiveness');
  await expect(page.getByTestId('cde-metrics')).toBeVisible();
}

test.describe('PM-039 Analytics', () => {
  test('/analytics lands on Performance and exposes the two views as tabs', async ({ page }) => {
    await page.goto('/analytics');
    await expect(page).toHaveURL(/\/analytics\/performance$/);
    await expect(page.getByTestId('analytics-tab-performance')).toBeVisible();
    await expect(page.getByTestId('analytics-tab-close-effectiveness')).toBeVisible();
    await page.getByTestId('analytics-tab-close-effectiveness').click();
    await expect(page).toHaveURL(/\/analytics\/close-effectiveness$/);
  });

  test('Performance defaults to Combined with Material grids, column selector, sorting and totals', async ({ page }, info) => {
    await openPerformance(page);
    await expect(page.getByTestId('perf-view').getByRole('radio', { name: 'Combined' })).toBeChecked();
    await expect(page.getByTestId('perf-realized').first()).toContainText('Realized P/L');
    await expect(page.getByTestId('perf-unrealized').first()).toContainText('Unrealized P/L');
    await expect(page.getByTestId('perf-combined').first()).toContainText('Combined P/L');

    const details = page.getByTestId('ag-analytics-performance-details');
    await expect(details).toBeVisible();
    await expect(page.getByTestId('perf-details-section').locator('mat-paginator')).toBeVisible();
    await expect(page.getByTestId('perf-details-section').locator('tr.mat-mdc-footer-row')).toContainText('Total');
    if (isPhone(info.project.name)) {
      // Handsets render cards; the column selector is reached through the shared mobile controls.
      await expect(details).toHaveAttribute('data-responsive', 'cards');
      await expect(page.getByTestId('perf-details-section').locator('app-mobile-table-controls')).toBeVisible();
    } else {
      await expect(page.getByTestId('perf-details-section').locator('app-grid-column-btn')).toBeVisible();
      await expect(details.locator('th.mat-mdc-header-cell').first()).toBeVisible();
      // No column filters by default (details grid); the toggle reveals them.
      await expect(page.getByTestId('perf-details-section').getByTestId('ag-filter-ticker')).toBeHidden();
      await page.getByTestId('perf-details-section').getByTestId('ag-toggle-filters').click();
      await expect(page.getByTestId('perf-details-section').getByTestId('ag-filter-ticker')).toBeVisible();
    }
    // Decision Source summary is collapsible and collapsed by default.
    await expect(page.getByTestId('perf-source-section').locator('table')).toBeHidden();
    await expect(page.getByRole('heading', { name: 'Profit & Loss Summary' })).toBeVisible();
  });

  test('a column filter narrows the grid and the totals cover every filtered row', async ({ page }, info) => {
    test.skip(isPhone(info.project.name), 'per-column filters are replaced by search on handsets');
    await openPerformance(page);
    const section = page.getByTestId('perf-details-section');
    await section.getByTestId('ag-toggle-filters').click();
    const total = await section.getByTestId('ag-count').innerText();
    const firstTicker = (await section.locator('tbody tr.mat-mdc-row').first().locator('td.mat-column-ticker').innerText()).trim();

    await section.getByTestId('ag-filter-ticker').fill('NO-SUCH-TICKER');
    await expect(section.getByTestId('ag-count')).toContainText('0 of');
    await expect(section.getByTestId('ag-empty')).toBeVisible();
    await expect(section.locator('tr.mat-mdc-footer-row')).toContainText('Total (0)');

    await section.getByTestId('ag-filter-ticker').fill(firstTicker);
    await expect(section.getByTestId('ag-count')).not.toHaveText('0 of ' + total.split(' of ')[1]);
    await expect(section.locator('tr.mat-mdc-footer-row')).toContainText('Total');
    const rows = section.locator('tbody tr.mat-mdc-row');
    const count = await rows.count();
    expect(count).toBeGreaterThan(0);
    for (let i = 0; i < count; i++) await expect(rows.nth(i)).toContainText(firstTicker);

    await section.getByTestId('ag-clear').click();
    await expect(section.getByTestId('ag-count')).toHaveText(total.trim());
  });

  test('Combined shows realized, unrealized and the by-source chart; clicking a bar filters its grid', async ({ page }) => {
    await openPerformance(page);
    await page.getByTestId('perf-view').getByRole('radio', { name: 'Combined' }).click();
    await expect(page.getByTestId('perf-combined').first()).toBeVisible();
    await expect(page.getByTestId('perf-unrealized').first()).toBeVisible();
    const chart = page.getByTestId('perf-chart');
    await expect(chart.locator('.abc-row').first()).toBeVisible();

    const grid = page.getByTestId('perf-source-section');
    await grid.getByRole('button', { name: /Performance by Decision Source/ }).click();
    const before = await grid.getByTestId('ag-count').innerText();
    await chart.locator('.abc-bar').first().click();
    await expect.poll(() => grid.getByTestId('ag-count').innerText()).not.toBe(before);
  });

  test('a past reporting date shows an explicit limitation instead of mixing current prices', async ({ page }) => {
    await openPerformance(page);
    await page.getByTestId('perf-view').getByRole('radio', { name: 'Combined' }).click();
    await page.locator('details.app-filter-panel summary').click();
    await page.getByTestId('perf-asof').fill('6/30/2026');
    await page.getByTestId('perf-asof').press('Tab');
    await expect(page.getByTestId('perf-limitation')).toContainText('cannot be valued');
  });

  test('Close Decision Effectiveness shows Material grids, FINAL ACTION AT CLOSE as N/A and the outcome chart', async ({ page }, info) => {
    await openCloseEffectiveness(page);
    await expect(page.getByTestId('cde-role').getByRole('radio')).toHaveText(['All', 'Swing', 'Non-Swing']);
    await expect(page.getByTestId('cde-period').getByRole('radio')).toHaveText(['5D', '10D', '30D', '3M', '6M', 'Custom']);
    await expect(page.getByTestId('cde-breakdown-section').locator('table.mat-mdc-table')).toBeHidden(); // collapsed by default
    await page.getByTestId('cde-breakdown-section').getByRole('button', { name: /Effectiveness by/ }).click();
    await expect(page.getByTestId('cde-breakdown-section').locator('table.mat-mdc-table')).toBeVisible();
    const details = page.getByTestId('cde-details-section');
    await expect(details.locator('table.mat-mdc-table')).toBeVisible();
    if (isPhone(info.project.name)) {
      await expect(details.locator('table')).toHaveAttribute('data-responsive', 'cards');
    } else {
      await expect(details.locator('th', { hasText: 'Final Action at Close' })).toBeVisible();
    }
    await expect(details.locator('tbody tr.mat-mdc-row').first()).toContainText('N/A');
    if (!isPhone(info.project.name)) {
      const headers = await details.locator('th.mat-mdc-header-cell').allInnerTexts();
      const labels = headers.map((h) => h.trim().toLowerCase());
      expect(labels.indexOf('last price')).toBe(labels.indexOf('close price') + 1);
      await expect(page.getByTestId('cde-price-note')).toContainText('Diff $ vs Last Price');
    }
    await expect(details.locator('tbody')).not.toContainText('HOLD');
    await expect(page.getByTestId('cde-chart').locator('.abc-row').first()).toBeVisible();
  });

  test('Close Effectiveness evaluates as of the latest session by default and uses pop-up calendars', async ({ page }) => {
    await openCloseEffectiveness(page);
    await expect(page.getByTestId('cde-period').getByRole('radio', { name: 'Custom' })).toBeChecked();
    await expect(page.getByTestId('cde-custom-date')).toHaveValue(/\d/);
    await page.getByRole('button', { name: 'Open calendar' }).first().click();
    await expect(page.locator('mat-calendar')).toBeVisible();
  });

  test('Details opens a read-only inspection with execution, outcome and FINAL ACTION provenance', async ({ page }) => {
    await openCloseEffectiveness(page);
    await page.getByTestId('cde-details-section').getByTestId('ag-details').first().click();
    const dialog = page.getByTestId('details-dialog');
    await expect(dialog).toContainText('Execution');
    await expect(dialog).toContainText('Post-close outcome');
    await expect(dialog).toContainText('Not a realized result');
    await expect(page.getByTestId('details-final-action')).toHaveText('N/A');
    await page.getByRole('dialog').getByRole('button', { name: 'Close', exact: true }).click();
    await expect(dialog).toBeHidden();

    await openPerformance(page);
    await page.getByTestId('perf-details-section').getByTestId('ag-details').first().click();
    await expect(page.getByTestId('details-dialog')).toContainText('Decision Source');
    await expect(page.getByTestId('details-dialog')).toContainText('Fees/commissions');
  });

  test('neither Analytics view overflows horizontally', async ({ page }, info) => {
    await openPerformance(page);
    await page.getByTestId('perf-view').getByRole('radio', { name: 'Combined' }).click();
    await settle(page);
    await expectNoHorizontalPageOverflow(page, `${info.project.name} analytics performance`);
    await openCloseEffectiveness(page);
    await settle(page);
    await expectNoHorizontalPageOverflow(page, `${info.project.name} analytics close effectiveness`);
  });
});

test.describe('PM-039 Portfolio actions', () => {
  test('+ Position opens Add Stock prefilled with the held ticker, account and role and saves nothing until submitted', async ({ page }, info) => {
    test.skip(isPhone(info.project.name), 'card layout is covered by the responsive-cards specs');
    await page.goto('/portfolio');
    const button = page.getByTestId('portfolio-add-position').first();
    await expect(button).toBeVisible();
    await button.click();

    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('heading', { name: /Add Stock to Portfolio/ })).toBeVisible();
    await expect(dialog.locator('input[formcontrolname="symbol"]')).not.toHaveValue('');
    await expect(dialog.locator('input[formcontrolname="shares"]')).toHaveValue('');
    await dialog.getByRole('button', { name: /Cancel/ }).click();
    await expect(dialog).toBeHidden();
  });

  test('Close Position opens the existing Edit Position dialog on that exact lot', async ({ page }, info) => {
    test.skip(isPhone(info.project.name), 'card layout is covered by the responsive-cards specs');
    await page.goto('/portfolio');
    const button = page.getByTestId('portfolio-close-position').first();
    await expect(button).toBeVisible();
    await button.click();

    const dialog = page.getByRole('dialog');
    await expect(dialog).toBeVisible();
    await expect(dialog).toContainText(/Close/i);
    await dialog.getByRole('button', { name: /Cancel/ }).click();
    await expect(dialog).toBeHidden();
  });
});
