import { expect, test } from './support/test';

test.describe('PM-009 Configuration', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/config');
    await page.getByRole('tab', { name: 'Trading Decisions', exact: true }).click();
    await expect(page.getByText('Trading Decisions Monitoring', { exact: true })).toBeVisible();
  });

  test('persists Shadow-only monitoring settings from Configuration', async ({ page }) => {
    const section = page.locator('app-trading-decisions-config-tab');
    await expect(section).toContainText('SHADOW ONLY');
    await expect(section).toContainText('Live delivery off');
    await section.getByLabel('Enable Trading Decisions Shadow monitoring').click();
    const save = section.getByRole('button', { name: 'Save Trading Decisions Settings' });
    await expect(save).toBeEnabled();
    await save.click();
    await expect(section).toContainText('Shadow enabled');
  });

  test('emulates PM-009 alerts for all registered recipients', async ({ page }) => {
    await page.getByRole('button', { name: 'Test Trading Decisions Alerts' }).click();
    await expect(page.getByText(/3 synthetic Trading Decisions emails sent to 2 recipients/i))
      .toBeVisible();
  });
});
