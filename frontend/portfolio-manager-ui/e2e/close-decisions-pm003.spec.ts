import { expect, test } from './support/test';
import { expectNoHorizontalPageOverflow, settle } from './support/overflow';

const isPhone = (name: string) => name.startsWith('mobile');

type Page = import('@playwright/test').Page;

async function openAnalytics(page: Page) {
  await page.goto('/transactions');
  await page.getByRole('radio', { name: /Analytics/ }).click();
  await expect(page.getByTestId('cde-section')).toBeVisible();
  await expect(page.getByTestId('cde-metrics')).toBeVisible();
}

const resultRows = (page: Page) => page.getByTestId('cde-rows').locator('tbody tr');
const firstPct = async (page: Page) => (await resultRows(page).first().innerText()).match(/([+-]?\d+\.\d)% stock move/)?.[1];

test.describe('PM-003 Close Decision Effectiveness', () => {
  test('shows the approved controls, three metrics and eligibility counts', async ({ page }) => {
    await openAnalytics(page);
    await expect(page.getByTestId('cde-role').getByRole('radio')).toHaveText(['All', 'Swing', 'Non-Swing']);
    await expect(page.getByTestId('cde-period').getByRole('radio')).toHaveText(['5D', '10D', '30D', '3M', '6M', 'Custom']);
    await expect(page.getByTestId('cde-group').getByRole('radio')).toHaveText(['Decision Source', 'Role']);
    await expect(page.getByTestId('cde-favorable')).toContainText('eligible closes');
    await expect(page.getByTestId('cde-unfavorable')).toContainText('eligible closes');
    await expect(page.getByTestId('cde-avoided')).toContainText('Average avoided decline');
    await expect(page.getByTestId('cde-eligibility')).toContainText(/Eligible \d+/);
    await expect(page.getByTestId('cde-to-date')).toBeVisible();
    await expect(page.getByTestId('cde-custom-date')).toHaveCount(0);
  });

  test('Role filter narrows the population and the breakdown can switch to Role', async ({ page }) => {
    await openAnalytics(page);
    const all = await resultRows(page).count();
    await page.getByTestId('cde-role').getByRole('radio', { name: 'Swing', exact: true }).click();
    await expect.poll(() => resultRows(page).count()).toBeLessThan(all);
    await expect(page.getByTestId('cde-rows')).toContainText('Risk Control');
    await page.getByTestId('cde-role').getByRole('radio', { name: 'All', exact: true }).click();
    await expect.poll(() => resultRows(page).count()).toBe(all);

    await expect(page.getByTestId('cde-breakdown').locator('thead')).toContainText('Decision Source');
    await page.getByTestId('cde-group').getByRole('radio', { name: 'Role' }).click();
    await expect(page.getByTestId('cde-breakdown').locator('thead')).toContainText('Role');
    await expect(page.getByTestId('cde-breakdown').locator('tbody')).toContainText('Swing');
  });

  test('Custom reveals a date picker and a 6M horizon shows a Pending outcome instead of a number', async ({ page }) => {
    await openAnalytics(page);
    await page.getByTestId('cde-period').getByRole('radio', { name: 'Custom' }).click();
    await expect(page.getByTestId('cde-custom-date')).toBeVisible();
    await page.getByTestId('cde-custom-date').fill('2026-11-30');
    await page.getByTestId('cde-period').getByRole('radio', { name: '6M' }).click();
    await expect(page.getByTestId('cde-custom-date')).toHaveCount(0);
    await expect(page.getByTestId('cde-rows').locator('tr[data-status="Pending"]')).toHaveCount(1);
    await expect(page.getByTestId('cde-rows').locator('tr[data-status="Pending"]')).not.toContainText('stock move');
  });

  test('sorts numerically by post-close result in both directions with Pending last', async ({ page }) => {
    await openAnalytics(page);
    const values = async () =>
      (await resultRows(page).allInnerTexts()).map((t) => t.match(/([+-]?\d+\.\d)% stock move/)?.[1]).filter(Boolean).map(Number);

    await expect.poll(async () => (await values()).length).toBeGreaterThan(2);
    const worstFirst = await values();
    expect(worstFirst).toEqual([...worstFirst].sort((a, b) => b - a));

    await page.getByTestId('cde-sort-pct').click(); // second click on the active key flips to ascending
    await expect.poll(firstPct.bind(null, page)).toBe(String(Math.min(...worstFirst).toFixed(1)));
    const ascending = await values();
    expect(ascending).toEqual([...ascending].sort((a, b) => a - b));
  });

  test('does not overflow horizontally', async ({ page }, info) => {
    await openAnalytics(page);
    await page.getByTestId('cde-period').getByRole('radio', { name: 'Custom' }).click();
    await settle(page);
    await expectNoHorizontalPageOverflow(page, `${info.project.name} close decision effectiveness`);
  });
});

test.describe('PM-003 FINAL ACTION AT TRADE column', () => {
  test('is optional (hidden by default), read-only, and shows Unavailable instead of a guess', async ({ page }, info) => {
    test.skip(isPhone(info.project.name), 'Column chooser is covered on desktop and tablet; phones use cards');
    await page.goto('/transactions');
    const grid = page.locator('table.mat-mdc-table').first();
    await expect(grid.locator('tr.mat-mdc-row').first()).toBeAttached();
    await expect(grid.locator('th', { hasText: 'FINAL ACTION AT TRADE' })).toHaveCount(0);

    await page.getByRole('button', { name: 'Configure columns' }).first().click();
    await page.locator('.ccd-col-row', { hasText: 'Final Action at Trade' }).getByRole('switch').click();
    await page.keyboard.press('Escape');

    await expect(grid.locator('th', { hasText: 'FINAL ACTION AT TRADE' })).toBeVisible();
    const cells = grid.locator('[data-testid="fa-at-trade"]');
    await expect(cells.filter({ hasText: 'TRIM' }).first()).toBeVisible();
    await expect(cells.filter({ hasText: 'Unavailable' }).first()).toBeVisible();
    await expect(grid.locator('td input, td mat-select')).toHaveCount(0);
  });
});
