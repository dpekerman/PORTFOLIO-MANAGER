import { expect, test } from './support/test';
import { expectNoHorizontalPageOverflow } from './support/overflow';
import {
  completeAutomaticTechnicalEvidenceMock,
  tradingDecisionState,
} from './fixtures/trading-decisions';
import { portfolioSummaries } from './fixtures/portfolio';

test.describe('PM-009 Trading Decisions', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/trading-decisions');
    await expect(page.getByRole('heading', { level: 1, name: 'Trading Decisions' })).toBeVisible();
  });

  test('shows exactly three summary cards and keeps WATCH separate from BUYs', async ({ page }) => {
    await expect(page.locator('.summary-card')).toHaveCount(3);
    await expect(page.getByTestId('buy-card')).toContainText('1');
    await expect(page.getByTestId('exit-card')).toContainText('1');
    await expect(page.getByTestId('manual-card')).toContainText('4');
    await expect(page.getByRole('button', { name: 'BUYs', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByTestId('decision-count')).toContainText('1 of 1 Buy');
    await expect(page.getByTestId('trading-decisions-table')).not.toContainText('CAT.TO');

    await page.getByRole('button', { name: /WATCH 2/ }).click();
    await expect(page.getByTestId('decision-count')).toContainText('2 Watch Candidates');
    await expect(page.getByTestId('buy-card')).toContainText('1');
    await expect(page.getByTestId('trading-decisions-table').locator('tr.decision-row')).toHaveCount(2);
    await expect(page.getByTestId('trading-decisions-table')).toContainText('CAT.TO');
    await expect(page.getByTestId('trading-decisions-table')).toContainText('ATS.TO');
  });

  test('opens evidence details and removes a row for today', async ({ page }) => {
    await page.getByRole('button', { name: 'All', exact: true }).click();
    const exitRow = page.locator('tr.decision-row').filter({ hasText: 'TSTEX.TO' });
    await exitRow.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    await expect(page.getByRole('heading', { name: 'TSTEX.TO — REVIEW STOP BREACH' })).toBeVisible();
    const immediateExpansion = exitRow.locator('xpath=following-sibling::tr[1]');
    await expect(immediateExpansion).toHaveClass(/detail-row/);
    await expect(immediateExpansion).toContainText('TSTEX.TO — REVIEW STOP BREACH');
    await expect(page.getByRole('heading', { name: 'Reasons FOR' })).toBeVisible();
    await expect(immediateExpansion).toContainText('Original recommendation session 2026-12-24');
    await expect(immediateExpansion).toContainText('Latest authoritative validation');
    await expect(immediateExpansion).toContainText('Technical evidence session 2026-12-24');
    await expect(page.getByRole('heading', { name: 'What happens next' })).toBeVisible();
    await expect(immediateExpansion).toContainText('Verified Structural');
    await expect(immediateExpansion).toContainText('Confirmed support');
    await immediateExpansion.getByRole('button', { name: 'Hide Details' }).click();
    await expect(page.getByRole('heading', { name: 'TSTEX.TO — REVIEW STOP BREACH' })).toHaveCount(0);
    await exitRow.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();

    await exitRow.getByRole('button', { name: 'Hide system decision for today' }).click();
    const confirmation = page.getByRole('dialog');
    await expect(confirmation).toContainText('Hide TSTEX.TO for today?');
    await confirmation.getByRole('button', { name: 'Keep visible' }).click();
    await expect(page.getByTestId('trading-decisions-table')).toContainText('TSTEX.TO');

    await exitRow.getByRole('button', { name: 'Hide system decision for today' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Hide for today' }).click();
    await expect(page.getByTestId('trading-decisions-table')).not.toContainText('TSTEX.TO');
    await expect(page.getByTestId('exit-card')).toContainText('0');
  });

  test('notification symbol link opens the exact inline detail', async ({ page }) => {
    await page.goto('/trading-decisions?symbol=TSTEX.TO');
    await expect(page.getByRole('button', { name: 'All', exact: true })).toHaveClass(/active/);
    await expect(page.getByRole('heading', { name: 'TSTEX.TO — REVIEW STOP BREACH' })).toBeVisible();
    await expect(page.getByTestId('trading-decisions-table').locator('tr.decision-row')).toHaveCount(1);
  });

  test('rebuilds technical evidence without changing the selected filter', async ({ page }) => {
    await page.getByRole('button', { name: 'Manual Plans', exact: true }).click();
    await page.getByTestId('rebuild-technical').click();
    await expect(page.getByText(/Technical evidence:/)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Manual Plans', exact: true })).toHaveAttribute('aria-pressed', 'true');
  });

  test('refreshes quote fields without changing the action categories', async ({ page }) => {
    await page.getByRole('button', { name: 'Exits', exact: true }).click();
    await expect(page.getByTestId('trading-decisions-table')).toContainText('21.50');
    await page.getByTestId('refresh-quotes').click();
    await expect(page.getByText(/Quotes refreshed without recomputing FINAL ACTION/)).toBeVisible();
    await expect(page.getByTestId('trading-decisions-table')).toContainText('21.75');
    await expect(page.getByTestId('buy-card')).toContainText('1');
    await expect(page.getByTestId('exit-card')).toContainText('1');
    await expect(page.getByRole('button', { name: 'Exits', exact: true })).toHaveAttribute('aria-pressed', 'true');
  });

  test('shows sustained technical support without changing FINAL ACTION', async ({ page }) => {
    const buy = tradingDecisionState.board.rows.find((row) => row.symbol === 'TSTBY.TO');
    expect(buy).toBeDefined();
    buy!.decisionStatus = 'SUPPORT HELD';
    buy!.shortNextCondition = 'Support held; review entry';
    buy!.intradayConfirmation = {
      state: 'SUPPORT_HELD',
      qualifyingObservationCount: 3,
      requiredObservationCount: 3,
      requiredElapsedMinutes: 10,
      firstProviderObservationUtc: '2026-12-24T15:00:00Z',
      latestProviderObservationUtc: '2026-12-24T15:10:00Z',
      observedPrice: 21.75,
      reason: 'Support held across three distinct valid observations over at least ten minutes.',
    };

    await page.reload();
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(row).toContainText('STARTER ENTRY');
    await expect(row).toContainText('SUPPORT HELD');
    await expect(row).toContainText('Support held; review entry');
    await row.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    const details = page.locator('tr.detail-row.has-expanded-content');
    await expect(details.getByRole('heading', { name: 'Intraday technical confirmation' })).toBeVisible();
    await expect(details).toContainText('3 / 3');
    await expect(details).toContainText('10 min');
    await expect(details).toContainText('Sampled observations support review');
  });

  test('labels a held condition as a data issue when its supporting quote is stale', async ({ page }) => {
    const buy = tradingDecisionState.board.rows.find((row) => row.symbol === 'TSTBY.TO');
    expect(buy).toBeDefined();
    buy!.decisionStatus = 'DATA ISSUE';
    buy!.shortNextCondition = 'Await fresh comparable quote';
    buy!.intradayConfirmation = {
      state: 'DATA_ISSUE',
      qualifyingObservationCount: 3,
      requiredObservationCount: 3,
      requiredElapsedMinutes: 10,
      firstProviderObservationUtc: '2026-12-24T15:00:00Z',
      latestProviderObservationUtc: '2026-12-24T15:10:00Z',
      observedPrice: 21.75,
      reason:
        'Historical technical progress remains persisted, but the supporting quote is not currently fresh and comparable.',
    };

    await page.reload();
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(row).toContainText('STARTER ENTRY');
    await expect(row).toContainText('DATA ISSUE');
    await expect(row).not.toContainText('SUPPORT HELD');
    await row.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    const details = page.locator('tr.detail-row.has-expanded-content');
    await expect(details).toContainText('Historical technical progress remains persisted');
    await expect(details).toContainText('3 / 3');
  });

  test('fits the current viewport and keeps action controls aligned', async ({ page }, info) => {
    await expectNoHorizontalPageOverflow(page);
    if (info.project.name === 'desktop-chrome') {
      const actionTops = await page.locator('.page-actions button').evaluateAll((buttons) =>
        buttons.map((button) => Math.round(button.getBoundingClientRect().top)),
      );
      expect(new Set(actionTops).size).toBe(1);

      const rowActionTops = await page
        .locator('tr.decision-row')
        .first()
        .locator('.row-actions button')
        .evaluateAll((buttons) => buttons.map((button) => Math.round(button.getBoundingClientRect().top)));
      expect(new Set(rowActionTops).size).toBe(1);

      const firstRow = page.locator('tr.decision-row').first();
      const firstRowBox = await firstRow.boundingBox();
      const actionListBox = await firstRow.locator('.row-action-list').boundingBox();
      expect(firstRowBox).not.toBeNull();
      expect(actionListBox).not.toBeNull();
      expect(
        Math.abs(
          actionListBox!.y + actionListBox!.height / 2
          - (firstRowBox!.y + firstRowBox!.height / 2),
        ),
      ).toBeLessThan(2);

      const roleLabels = await page.locator('.role-chip').allTextContents();
      expect(roleLabels.some((label) => label.includes('...') || label.includes('…'))).toBe(false);

      const tableWrap = page.locator('.table-wrap');
      await tableWrap.evaluate((element) => {
        (element as HTMLElement).style.maxHeight = '150px';
        element.scrollTop = 0;
        element.scrollLeft = 0;
      });
      const header = page.getByTestId('trading-decisions-table').locator('thead th').first();
      await tableWrap.evaluate((element) => {
        element.scrollTop = 80;
        element.scrollLeft = 90;
      });
      const [headerBox, bodyBox] = await Promise.all([
        header.boundingBox(),
        page.locator('tr.decision-row').first().locator('td').first().boundingBox(),
      ]);
      expect(headerBox).not.toBeNull();
      expect(bodyBox).not.toBeNull();
      expect(headerBox!.y).toBeGreaterThanOrEqual(56);
      expect(Math.abs(headerBox!.x - bodyBox!.x)).toBeLessThan(2);
    }
  });

  test('Manual filter displays the four persistent approved plans', async ({ page }) => {
    await page.getByTestId('manual-card').click();
    await expect(page.getByTestId('decision-count')).toContainText('4 Manual');
    const table = page.getByTestId('trading-decisions-table');
    await expect(table).toContainText('MDA.TO');
    await expect(table).toContainText('BCE.TO');
    await expect(table).toContainText('CP.TO');
    await expect(table).toContainText('CNR.TO');
    await expect(table).toContainText('TRIM 25%');
    await expect(table).toContainText('BUY REPLACEMENT');
  });

  test('separates technical, resistance and personal levels with signed distance colors', async ({ page }) => {
    await expect.poll(() =>
      tradingDecisionState.board.rows.filter((row) =>
        row.category === 'Manual'
        && row.technicalEvidenceState !== 'Unavailable'
        && row.technicalEvidenceState !== 'Stale',
      ).length,
    ).toBe(4);
    const cnr = tradingDecisionState.board.rows.find((row) => row.symbol === 'CNR.TO');
    expect(cnr).toBeDefined();
    const plan = cnr!.manualPlans![0];
    plan.entryPrice = 170;
    cnr!.quote = { ...cnr!.quote, price: 178.91, currency: 'CAD' };
    cnr!.primaryTechnicalLevel = {
      levelKey: 'cnr-retest',
      kind: 'RetestZone',
      classification: 'VerifiedStructural',
      label: 'Retest',
      lowerPrice: 168.33,
      upperPrice: 168.33,
      anchorPrice: 168.33,
      currency: 'CAD',
      securitySymbol: 'CNR.TO',
      priceBasis: 'ListingComparable',
      distanceAbs: -10.58,
      distancePct: -5.91,
      distanceAtr: -2,
      atr: 5.29,
      isDistanceComparable: true,
      distanceUnavailableReason: null,
      source: 'Setup Quality',
      policyVersion: 'pm029-v1',
      evidenceSession: '2026-12-29',
      evaluatedAtUtc: '2026-12-29T21:00:00Z',
      quality: 1,
      reasonCodes: [],
      nextCondition: 'Test retest support.',
    };
    const support = {
      ...cnr!.primaryTechnicalLevel!,
      levelKey: 'cnr-support',
      kind: 'Support' as const,
      label: 'Structural support',
      anchorPrice: 166.2,
      lowerPrice: 166.2,
      upperPrice: 166.2,
      distancePct: -7.1,
    };
    cnr!.technicalLevels = [cnr!.primaryTechnicalLevel, support, {
      ...cnr!.primaryTechnicalLevel,
      levelKey: 'cnr-personal-entry',
      kind: 'PersonalEntry',
      classification: 'UserEnteredPersonal',
      label: 'My buy price',
      anchorPrice: 170,
      lowerPrice: 170,
      upperPrice: 170,
      distancePct: -4.98,
      source: 'ManualPlan',
    }];
    cnr!.technicalEvidenceState = 'Current';
    cnr!.technicalEvidenceAtUtc = '2026-12-29T21:00:00Z';
    cnr!.technicalEvidenceSession = '2026-12-29';
    cnr!.targetTechnicalLevel = cnr!.technicalLevels![2];
    cnr!.resistanceTechnicalLevel = {
      ...cnr!.primaryTechnicalLevel,
      levelKey: 'cnr-resistance',
      kind: 'ResistanceTarget',
      label: 'Resistance',
      anchorPrice: 185.25,
      lowerPrice: 185.25,
      upperPrice: 185.25,
      distancePct: 3.54,
      source: 'Setup Quality',
    };

    await page.route('**/api/trading-decisions', async (route) => {
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify(tradingDecisionState.board),
      });
    });
    await page.reload();
    await page.getByTestId('manual-card').click();
    const allFields = page.getByLabel('Show all fields on each card');
    if (await allFields.isVisible()
      && await allFields.getAttribute('aria-checked') !== 'true') {
      await allFields.click();
    }
    const row = page.locator('tr.decision-row').filter({ hasText: 'CNR.TO' });
    await expect(row.getByRole('columnheader')).toHaveCount(0);
    await expect(row).toContainText('Technical Level'.replace('Technical Level', 'Retest'));
    await expect(row).toContainText('168.33');
    await expect(row).toContainText('Support');
    await expect(row).toContainText('185.25');
    await expect(row).toContainText('170.00');
    await expect(row).toContainText('My buy price');
    await expect(row.locator('.distance-negative').first()).toContainText('-5.91%');
    await expect(row.locator('.distance-positive').first()).toContainText('+3.54%');

    for (const light of [true, false]) {
      await page.evaluate((enabled) =>
        document.body.classList.toggle('light-theme', enabled), light);
      const ratios = await row.locator('.distance-negative, .distance-positive').evaluateAll((elements) => {
        const luminance = (values: number[]) => {
          const rgb = values.map((value) => {
            const channel = value / 255;
            return channel <= 0.03928
              ? channel / 12.92
              : Math.pow((channel + 0.055) / 1.055, 2.4);
          });
          return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
        };
        const parse = (value: string) =>
          (value.match(/[\d.]+/g) ?? []).slice(0, 3).map(Number);
        const background = (element: Element): number[] => {
          let current: Element | null = element;
          while (current) {
            const parsed = parse(getComputedStyle(current).backgroundColor);
            if (parsed.length === 3
              && getComputedStyle(current).backgroundColor !== 'rgba(0, 0, 0, 0)') {
              return parsed;
            }
            current = current.parentElement;
          }
          return [255, 255, 255];
        };
        return elements.map((element) => {
          const foreground = luminance(parse(getComputedStyle(element).color));
          const back = luminance(background(element));
          const ratio = (Math.max(foreground, back) + 0.05)
            / (Math.min(foreground, back) + 0.05);
          return ratio;
        });
      });
      expect(Math.min(...ratios)).toBeGreaterThanOrEqual(4.5);
    }

    await row.getByRole('button', { name: 'Edit My Plan' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('combobox', { name: 'Action' })).toBeVisible();
    await expect(dialog.getByRole('spinbutton', { name: 'Price Level' })).toBeVisible();
    await expect(dialog.getByLabel('Notes (optional)')).toBeVisible();
    await expect(dialog).toContainText('Generated monitoring condition');
  });

  test('shows a reached personal level without claiming technical confirmation', async ({ page }) => {
    await expect.poll(() =>
      tradingDecisionState.board.rows.filter((row) =>
        row.category === 'Manual'
        && row.technicalEvidenceState !== 'Unavailable'
        && row.technicalEvidenceState !== 'Stale',
      ).length,
    ).toBe(4);
    const cp = tradingDecisionState.board.rows.find((row) => row.symbol === 'CP.TO');
    expect(cp).toBeDefined();
    cp!.decisionStatus = 'PERSONAL LEVEL REACHED';
    cp!.shortNextCondition = 'My sell price reached; review plan';
    cp!.personalCondition = {
      state: 'PERSONAL LEVEL REACHED',
      observedPrice: 137.05,
      quoteTimestampUtc: '2026-12-30T14:40:00Z',
      reason: 'My sell price condition was reached.',
      displayLabel: 'ENTRY REACHED',
    };
    await page.route('**/api/trading-decisions', async (route) => {
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify(tradingDecisionState.board),
      });
    });

    await page.reload();
    await page.getByTestId('manual-card').click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'CP.TO' });
    await expect(row).toContainText('ENTRY REACHED');
    await expect(row).not.toContainText('TARGET REACHED');
    await expect(row).toContainText('My sell price reached; review plan');
    await row.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    const details = page.locator('tr.detail-row.has-expanded-content');
    await expect(details).toContainText('Personal price condition');
    await expect(details).toContainText('not a technical confirmation or an authoritative BUY');
    await expect(details).not.toContainText('Manual plan is not an authoritative app recommendation');
    await expect(details).toContainText('advisory, not an authoritative app recommendation');
  });

  test('projects an authoritative advisory without making it actionable', async ({ page }) => {
    const owned = tradingDecisionState.board.rows.find((row) => row.symbol === 'TSTBY.TO');
    expect(owned).toBeDefined();
    owned!.category = 'Watch';
    owned!.appAction = 'Profit Protection Watch';
    owned!.appActionId = 'PROFIT PROTECTION WATCH';
    owned!.actionProvenance = 'AppAdvisory';
    owned!.candidateAction = null;
    owned!.candidateIsActionable = false;
    owned!.decisionStatus = 'WAIT';
    owned!.shortNextCondition = 'Review protection; do not add';
    owned!.historicalRange = {
      symbol: 'TSTBY.TO',
      currency: 'CAD',
      basis: 'SplitDividendAdjustedDailyClose',
      coverage: 'FullProviderListingHistory',
      highPrice: 25,
      highDate: '2026-12-24',
      distanceFromHighPct: -1.5,
      lowPrice: 10,
      lowDate: '2025-01-02',
      distanceFromLowPct: 115,
      firstDate: '2024-01-02',
      lastDate: '2026-12-24',
      observationCount: 500,
      isNewHigh: false,
      isNewLow: false,
      limitation: null,
    };
    await page.route('**/api/trading-decisions', async (route) => {
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify(tradingDecisionState.board),
      });
    });

    await page.reload();
    await page.getByRole('button', { name: /WATCH/ }).click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(row).toContainText('Profit Protection Watch');
    await expect(row).toContainText('Review protection; do not add');
    await expect(row).not.toContainText('BUY / START');
    await row.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    const details = page.locator('tr.detail-row.has-expanded-content');
    await expect(details).toContainText('Historical closing range');
    await expect(details).toContainText('not intraday traded prices');
    await expect(details).toContainText('FullProviderListingHistory');
  });

  test('shows an unverified personal direction without a reached status', async ({ page }) => {
    await expect.poll(() =>
      tradingDecisionState.board.rows.filter((row) =>
        row.category === 'Manual'
        && row.technicalEvidenceState !== 'Unavailable'
        && row.technicalEvidenceState !== 'Stale',
      ).length,
    ).toBe(4);
    const cp = tradingDecisionState.board.rows.find((row) => row.symbol === 'CP.TO');
    expect(cp).toBeDefined();
    cp!.decisionStatus = 'DIRECTION UNVERIFIED';
    cp!.shortNextCondition = 'Target direction unverified; review plan';
    cp!.personalCondition = {
      state: 'DIRECTION UNVERIFIED',
      observedPrice: null,
      quoteTimestampUtc: null,
      reason: 'Target direction is not recorded; no crossing can be verified.',
    };
    await page.route('**/api/trading-decisions', async (route) => {
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify(tradingDecisionState.board),
      });
    });

    await page.reload();
    await page.getByTestId('manual-card').click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'CP.TO' });
    await expect(row).toContainText('DIRECTION UNVERIFIED');
    await expect(row).toContainText('Target direction unverified');
    await expect(row).not.toContainText('REACHED');
    await row.getByRole('button', { name: /Review application analysis|Open Position Details/ }).click();
    await expect(page.locator('tr.detail-row.has-expanded-content'))
      .toContainText('Target direction is not recorded');
  });

  test('shows Remove My Plan wording while preserving archive flow', async ({ page }) => {
    await page.getByTestId('manual-card').click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'CNR.TO' });
    await row.getByRole('button', { name: 'Remove My Plan' }).click();
    const dialog = page.getByRole('dialog', { name: 'Remove My Plan for CNR.TO?' });
    await expect(dialog).toContainText('The plan will be archived.');
    await expect(dialog).toContainText('Application recommendations, portfolio holdings and Swing Risk Plans remain unchanged.');
    await dialog.getByRole('button', { name: 'Keep active' }).click();
    await expect(page.getByTestId('manual-card')).toContainText('4');
  });

  test('fresh navigation excludes WATCH and manual-only BUY rows from the BUY landing', async ({ page }) => {
    await expect(page.getByRole('button', { name: 'BUYs', exact: true })).toHaveAttribute('aria-pressed', 'true');
    const rows = page.getByTestId('trading-decisions-table').locator('tr.decision-row');
    await expect(rows).toHaveCount(1);
    await expect(rows.first()).toContainText('TSTBY.TO');
    await expect(page.getByTestId('trading-decisions-table')).not.toContainText('CAT.TO');
    await expect(page.getByTestId('trading-decisions-table')).not.toContainText('CNR.TO');
  });

  test('empty BUY landing stays on BUY and does not substitute WATCH or manual rows', async ({ page }) => {
    tradingDecisionState.board = {
      ...tradingDecisionState.board,
      summary: { ...tradingDecisionState.board.summary, buys: 0 },
      rows: tradingDecisionState.board.rows.filter((row) => row.category !== 'Buy'),
    };
    await page.reload();
    await expect(page.getByRole('button', { name: 'BUYs', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await expect(page.getByText('No confirmed application BUY decisions for this board date.')).toBeVisible();
    await expect(page.getByRole('button', { name: 'All', exact: true })).toBeEnabled();
  });

  test('My Plan uses exactly action, price and optional notes', async ({ page }) => {
    await page.getByRole('button', { name: 'Set My Plan' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.getByRole('combobox', { name: 'Action' })).toBeVisible();
    await expect(dialog.getByRole('spinbutton', { name: 'Price Level' })).toBeVisible();
    await expect(dialog.getByLabel('Notes (optional)')).toBeVisible();
    await dialog.getByRole('combobox', { name: 'Action' }).click();
    await expect(page.getByRole('option')).toHaveCount(12);
    await page.getByRole('option', { name: 'Protect profits', exact: true }).click();
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('2920');
    await expect(dialog).toContainText(
      'Protect profits when price falls to C$2,920 or below.',
    );
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('0');
    await expect(dialog).toContainText('Enter a finite price greater than zero.');
    await expect(dialog.getByRole('button', { name: 'Save Plan' })).toBeDisabled();
  });

  test('opens existing trade workflow without saving a position', async ({ page }) => {
    await page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' })
      .getByRole('button', { name: 'Create Position' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Add Stock to Portfolio');
    await expect(dialog.getByRole('combobox', { name: 'Stock Symbol' })).toHaveValue('TSTBY.TO');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(page.getByTestId('manual-card')).toContainText('4');
  });

  test('opens the existing Close Position workflow and cancels without changing holdings', async ({ page }) => {
    const closeable = structuredClone(portfolioSummaries[0]);
    closeable.item = {
      ...closeable.item,
      id: 99001,
      symbol: 'TSTEX.TO',
      companyName: 'TSTEX.TO Synthetic Company',
      shares: 10,
      transactionType: 'OPEN',
      isManual: false,
    };
    await page.route('**/api/stocks/quotes/snapshot', async (route) => {
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify([closeable]),
      });
    });
    await page.reload();
    await page.getByRole('button', { name: 'Exits', exact: true }).click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTEX.TO' });
    await row.getByRole('button', { name: 'Position Details' }).click();
    const position = page.locator('tr.detail-row.has-expanded-content .position');
    await expect(position).toContainText('Your position');
    await expect(position).toContainText('10 shares');
    await row.getByRole('button', { name: 'Close Position' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Close Position · TSTEX.TO');
    await dialog.getByRole('button', { name: 'Cancel' }).click();
    await expect(page.getByTestId('exit-card')).toContainText('1');
  });

  test('labels a failed technical setup separately from the personal plan without splitting words', async ({ page }) => {
    const row = tradingDecisionState.board.rows.find((item) => item.symbol === 'TSTBY.TO')!;
    row.decisionStatus = 'CONDITION FAILED';
    row.statusSource = 'Technical';
    const approaching = tradingDecisionState.board.rows.find((item) => item.symbol === 'TSTEX.TO')!;
    approaching.decisionStatus = 'APPROACHING';
    approaching.statusSource = 'Technical';
    await page.reload();
    await page.getByRole('button', { name: 'All', exact: true }).click();

    const failed = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(failed).toContainText('SETUP FAILED');
    await expect(failed).toContainText('Technical setup');
    const chip = page.locator('tr.decision-row').filter({ hasText: 'TSTEX.TO' }).locator('.status-chip');
    // A single word must render on one line and inside its cell.
    const layout = await chip.evaluate((element) => {
      const cell = element.closest('td')!.getBoundingClientRect();
      const box = element.getBoundingClientRect();
      return { lines: element.getClientRects().length, height: box.height, overflow: box.right - cell.right };
    });
    expect(layout.lines).toBe(1);
    expect(layout.height).toBeLessThan(32);
    expect(layout.overflow).toBeLessThanOrEqual(0.5);
  });

  test('exports all matching rows with current filters', async ({ page }) => {
    await page.getByRole('button', { name: 'Manual Plans', exact: true }).click();
    const download = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Export CSV' }).click();
    const file = await download;
    expect(file.suggestedFilename()).toContain('trading-decisions');

    const xlsxDownload = page.waitForEvent('download');
    await page.getByRole('button', { name: 'Export XLSX' }).click();
    const xlsx = await xlsxDownload;
    expect(xlsx.suggestedFilename()).toMatch(/\.xlsx$/);
  });

  test('adds, edits, archives and restores a manual plan', async ({ page }) => {
    test.slow();
    await page.getByRole('button', { name: 'Set My Plan' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('combobox', { name: 'Action' }).click();
    await page.getByRole('option', { name: 'Buy on pullback', exact: true }).click();
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('19');
    await dialog.getByLabel('Notes (optional)').fill('Watch for a disciplined pullback.');
    await dialog.getByRole('button', { name: 'Save Plan' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByTestId('manual-card')).toContainText('5');

    await page.getByTestId('manual-card').click();
    const personal = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' }).filter({ hasText: 'Buy on pullback' });
    await personal.getByRole('button', { name: 'Edit My Plan' }).click();
    await expect(dialog.getByRole('spinbutton', { name: 'Price Level' })).toHaveValue('19');
    await expect(dialog.getByLabel('Notes (optional)')).toHaveValue('Watch for a disciplined pullback.');
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('18.5');
    await dialog.getByRole('button', { name: 'Update Plan' }).click();
    await expect(dialog).toBeHidden();

    const mda = page.locator('tr.decision-row').filter({ hasText: 'MDA.TO' });
    await mda.getByRole('button', { name: 'Edit My Plan' }).click();
    await dialog.getByRole('combobox', { name: 'Action' }).click();
    await page.getByRole('option', { name: 'Trim on strength', exact: true }).click();
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('48');
    await dialog.getByRole('button', { name: 'Update Plan' }).click();
    // Custom legacy wording ("TRIM 25%") is only replaced after an explicit archive-and-replace confirmation.
    await page.getByRole('dialog', { name: 'Replace the legacy plan for MDA.TO?' })
      .getByRole('button', { name: 'Archive and replace' }).click();
    await expect(page.getByTestId('trading-decisions-table')).toContainText('Trim on strength');

    const cnr = page.locator('tr.decision-row').filter({ hasText: 'CNR.TO' });
    await cnr.getByRole('button', { name: 'Remove My Plan' }).click();
    const confirmation = page.getByRole('dialog', { name: 'Remove My Plan for CNR.TO?' });
    await confirmation.getByRole('button', { name: 'Remove My Plan' }).click();
    await expect(page.getByTestId('manual-card')).toContainText('4');

    await page.getByRole('button', { name: 'Archived plans' }).click();
    const archived = page.getByRole('dialog', { name: 'Archived manual plans' });
    await expect(archived.locator('article').filter({ hasText: 'MDA.TO' })).toContainText('TRIM 25%');
    await archived.locator('article').filter({ hasText: 'CNR.TO' })
      .getByRole('button', { name: 'Restore' }).click();
    await expect(page.getByTestId('manual-card')).toContainText('5');
    await archived.getByRole('button', { name: 'Close' }).click();

    await page.reload();
    await expect(page.getByTestId('manual-card')).toContainText('5');
    await page.getByTestId('manual-card').click();
    await page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' }).filter({ hasText: 'Buy on pullback' })
      .getByRole('button', { name: 'Edit My Plan' }).click();
    await expect(dialog.getByRole('spinbutton', { name: 'Price Level' })).toHaveValue('18.5');
  });

  test('automatically discovers technical levels after a manual plan saves', async ({ page }) => {
    await page.getByRole('button', { name: 'Set My Plan' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('combobox', { name: 'Action' }).click();
    await page.getByRole('option', { name: 'Sell on strength', exact: true }).click();
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('25');
    await dialog.getByRole('button', { name: 'Save Plan' }).click();

    await expect(dialog).toBeHidden();
    await expect(page.getByText('Technical evidence for TSTBY.TO is available.')).toBeVisible();
    await page.getByTestId('manual-card').click();
    const allFields = page.getByLabel('Show all fields on each card').first();
    if (await allFields.isVisible() && await allFields.getAttribute('aria-checked') !== 'true') {
      await allFields.click();
    }
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(row).toContainText('100.00');
    await expect(row).toContainText('96.00');
    await expect(row).toContainText('105.00');
    await expect(row).toContainText('Monitor verified technical levels.');
    await expect(row).toContainText('No app recommendation');
  });

  test('recovers technical evidence after the browser closes during the first analysis request', async ({ page }) => {
    let firstRequest = true;
    await page.route('**/api/trading-decisions/technical-evidence/**', async (route) => {
      if (firstRequest) {
        firstRequest = false;
        await route.abort('failed');
        return;
      }
      const symbol = decodeURIComponent(route.request().url().split('/').pop() ?? '');
      completeAutomaticTechnicalEvidenceMock(symbol);
      await route.fulfill({
        contentType: 'application/json',
        body: JSON.stringify({
          requestedSymbols: 1,
          reusedSymbols: 0,
          rebuiltSymbols: 1,
          unavailableSymbols: 0,
          warnings: [],
        }),
      });
    });

    await page.getByRole('button', { name: 'Set My Plan' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('combobox', { name: 'Action' }).click();
    await page.getByRole('option', { name: 'Sell on strength', exact: true }).click();
    await dialog.getByRole('spinbutton', { name: 'Price Level' }).fill('25');
    await dialog.getByRole('button', { name: 'Save Plan' }).click();
    await expect(dialog).toBeHidden();
    await expect.poll(() => firstRequest).toBe(false);

    await page.reload();

    await page.getByTestId('manual-card').click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' });
    await expect(row).toContainText('96.00');
  });

  test('recovers stale manual-only evidence on the next board load', async ({ page }) => {
    const mda = tradingDecisionState.board.rows.find((row) => row.symbol === 'MDA.TO');
    expect(mda).toBeDefined();
    mda!.technicalEvidenceState = 'Stale';
    mda!.technicalLevels = [];
    mda!.primaryTechnicalLevel = undefined;
    mda!.resistanceTechnicalLevel = undefined;

    await page.reload();

    await page.getByTestId('manual-card').click();
    const row = page.locator('tr.decision-row').filter({ hasText: 'MDA.TO' });
    await expect(row).toContainText('96.00');
  });

  test('captures the approved board layout with synthetic evidence', async ({ page }, info) => {
    await page.evaluate(() => localStorage.setItem('app-theme', 'light'));
    await page.reload();
    await expect(page.getByRole('button', { name: 'BUYs', exact: true })).toHaveAttribute('aria-pressed', 'true');
    await page.addStyleTag({
      content:
        '[data-pm009-watermark]{position:fixed;z-index:2147483647;right:6px;top:6px;padding:3px 6px;color:#7f1d1d;background:#fff7ed;border:1px solid #7f1d1d;border-radius:4px;font:700 9px sans-serif;pointer-events:none}',
    });
    await page.evaluate(() => {
      const watermark = document.createElement('div');
      watermark.dataset['pm009Watermark'] = 'true';
      watermark.textContent = 'SYNTHETIC | NOT PRODUCTION';
      document.body.append(watermark);
    });
    await page.screenshot({
      path: `../../artifacts/pm009-enhancements-ui/${info.project.name}-buy-landing.png`,
      fullPage: true,
    });
    if (info.project.name === 'desktop-chrome') {
      await page.getByRole('button', { name: 'All', exact: true }).click();
      await page
        .locator('tr.decision-row')
        .filter({ hasText: 'TSTEX.TO' })
        .getByRole('button', { name: /Review application analysis|Open Position Details/ })
        .click();
      await expect(page.getByRole('heading', { name: 'TSTEX.TO — REVIEW STOP BREACH' })).toBeVisible();
      await page.screenshot({
        path: '../../artifacts/pm009-enhancements-ui/desktop-details.png',
        fullPage: true,
      });
      await page.getByTestId('manual-card').click();
      await page.screenshot({
        path: '../../artifacts/pm009-enhancements-ui/desktop-manual-plans.png',
        fullPage: true,
      });
      await page.getByRole('button', { name: 'All', exact: true }).click();
      await page.getByTestId('trading-decisions-table').locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' })
        .getByRole('button', { name: 'Set My Plan' }).click();
      await page.screenshot({
        path: '../../artifacts/pm009-enhancements-ui/desktop-set-my-plan.png',
        fullPage: true,
      });
    } else {
      await page.getByTestId('manual-card').click();
      await page.screenshot({
        path: `../../artifacts/pm009-enhancements-ui/${info.project.name}-manual-plans.png`,
        fullPage: true,
      });
      await page.getByRole('button', { name: 'All', exact: true }).click();
      await page.getByTestId('trading-decisions-table').locator('tr.decision-row').filter({ hasText: 'TSTBY.TO' })
        .getByRole('button', { name: 'Set My Plan' }).click();
      await page.screenshot({
        path: `../../artifacts/pm009-enhancements-ui/${info.project.name}-set-my-plan.png`,
        fullPage: true,
      });
    }
  });
});
