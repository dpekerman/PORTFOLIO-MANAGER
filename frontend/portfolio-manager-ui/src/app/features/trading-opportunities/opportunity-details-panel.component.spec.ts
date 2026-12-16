import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { describe, expect, it, vi } from 'vitest';
import { OpportunityDetail, OpportunityRow } from '../../core/models/opportunities.models';
import { FinalActionResult } from '../../core/models/portfolio.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { OpportunityDetailsPanelComponent } from './opportunity-details-panel.component';
import {
  candidateActions,
  opportunityDetail,
  opportunityRow,
  setupQualityFixture,
} from './testing/opportunity-fixtures';
import { EMPTY_MANUAL_R, evaluateIntraday, IntradayResult, NO_INTRADAY } from './opportunities-logic';

const decision = (overrides: Partial<FinalActionResult>): FinalActionResult =>
  ({
    symbol: 'ABC.TO',
    source: 'Portfolio',
    itemId: 1,
    role: 'Swing',
    finalAction: 'Hold / Monitor',
    finalActionId: 'HOLD/MONITOR',
    finalActionClass: 'ma-hold',
    hoverDescription: 'Hold',
    evaluationState: 'CurrentValid',
    ...overrides,
  }) as FinalActionResult;

function render(
  row: OpportunityRow,
  detail: OpportunityDetail | null,
  demo = false,
  intraday: Record<'Swing' | 'Strategic', IntradayResult> | null = null,
) {
  const open = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: MatDialog, useValue: { open } },
      {
        provide: DemoModeStore,
        useValue: {
          isDemoMode: signal(demo),
          demoStyle: signal('fake'),
          maskValue: (v: number) => (demo ? v * 2 : v),
          maskPercent: (v: number) => v,
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(OpportunityDetailsPanelComponent);
  fixture.componentRef.setInput('row', row);
  fixture.componentRef.setInput('detail', detail);
  if (intraday) fixture.componentRef.setInput('intraday', intraday);
  fixture.detectChanges();
  return { el: fixture.nativeElement as HTMLElement, fixture, open };
}

describe('OpportunityDetailsPanelComponent', () => {
  it('shows the Setup Quality and the EOD session beside an entry candidate, and neither for advisory candidates', () => {
    const entry = opportunityRow('ENT.TO', {
      candidateActions: candidateActions({ label: 'STARTER ENTRY', category: 'Entry' }, { label: 'BUY WATCH', category: 'Advisory' }),
      setupQuality: setupQualityFixture({ status: 'Poor' }),
      strategicSetupQuality: setupQualityFixture({ status: 'Caution' }),
    });
    const { el } = render(entry, opportunityDetail(entry));
    const qualities = Array.from(el.querySelectorAll('[data-testid="candidate-setup-quality"]')).map((e) => e.textContent!.trim());
    expect(qualities).toEqual(['Setup Quality: Poor']);
    const note = el.querySelector('[data-testid="candidate-provenance"]')!.textContent!;
    expect(note).toContain('end-of-day evaluation of the session');
    expect(note).toContain('is not an order');
    expect(note).toContain('Setup Quality is advisory');
  });

  it('keeps a protective Holding Action visible beside an entry candidate and never overrides it', () => {
    const base = opportunityRow('HLD.TO');
    const protectiveRow = (id: string, category: string, label: string) =>
      opportunityRow('HLD.TO', {
        owned: true,
        roles: ['Swing'],
        candidateActions: candidateActions({ label: 'ENTRY CANDIDATE', category: 'Entry' }, { label: 'WATCH', category: 'Advisory' }),
        finalAction: { ...base.finalAction, label, finalActionId: id, category, isActionable: true },
      });

    for (const [id, category, label] of [
      ['CONSIDER PARTIAL TRIM', 'TrimExit', 'Consider Partial Trim'],
      ['REVIEW STOP BREACH', 'Advisory', 'Review Stop Breach'],
    ]) {
      const row = protectiveRow(id, category, label);
      TestBed.resetTestingModule();
      const { el } = render(row, opportunityDetail(row));
      const note = el.querySelector('[data-testid="candidate-protective-holding"]')!.textContent!;
      expect(note).toContain(`"${label}"`);
      expect(note).toContain('does not override it');
      // The Holding Action itself is untouched.
      expect(el.querySelector('[data-testid="details-final-action"]')!.textContent).toContain(label);
    }
  });

  it('shows no protective-holding note for passive holdings, unheld securities, or advisory-only candidates', () => {
    const base = opportunityRow('HLD.TO');
    const passive = opportunityRow('HLD.TO', {
      owned: true,
      candidateActions: candidateActions({ label: 'ENTRY CANDIDATE', category: 'Entry' }, { label: 'WATCH', category: 'Advisory' }),
      finalAction: { ...base.finalAction, label: 'Trim / Exit Watch', finalActionId: 'TRIM/EXIT WATCH', category: 'TrimExit' },
    });
    const unheld = opportunityRow('NEW.TO', {
      owned: false,
      candidateActions: candidateActions({ label: 'ENTRY CANDIDATE', category: 'Entry' }, { label: 'WATCH', category: 'Advisory' }),
    });
    const advisoryOnly = opportunityRow('ADV.TO', {
      owned: true,
      candidateActions: candidateActions({ label: 'WATCH', category: 'Advisory' }, { label: 'AVOID', category: 'Advisory' }),
      finalAction: { ...base.finalAction, label: 'Consider Partial Trim', finalActionId: 'CONSIDER PARTIAL TRIM', category: 'TrimExit' },
    });
    for (const row of [passive, unheld, advisoryOnly]) {
      TestBed.resetTestingModule();
      const { el } = render(row, opportunityDetail(row));
      expect(el.querySelector('[data-testid="candidate-protective-holding"]')).toBeNull();
    }
  });

  it('shows "Not an entry" for a non-entry candidate while the underlying status stays N/A', () => {
    const row = opportunityRow('NOE.TO', {
      candidateActions: candidateActions(
        { label: 'WATCH', category: 'Advisory' },
        { label: 'AVOID', category: 'Advisory' },
      ),
    });
    const swing = evaluateIntraday(row, 'Swing', NO_INTRADAY);
    const strategic = evaluateIntraday(row, 'Strategic', NO_INTRADAY);
    expect(swing.status).toBe('N/A');
    const { el } = render(row, opportunityDetail(row), false, { Swing: swing, Strategic: strategic });
    const text = el.querySelector('[data-testid="details-intraday"]')!.textContent!;
    expect(text).toContain('Not an entry');
    expect(text).toContain('WATCH is not an entry recommendation.');
    expect(text).not.toContain('N/A');
    expect(swing.status).toBe('N/A');
  });

  it('shows the stop source, structural level, policy and limitations for a structural swing-low stop', () => {
    const base = opportunityRow('STR.TO');
    const row = opportunityRow('STR.TO', {
      setup: {
        ...base.setup,
        stopSource: 'Structural Swing Low',
        structuralLevel: 95,
        policyVersion: 'pm029-swing-structural-stop-v1',
      },
    });
    const { el } = render(row, opportunityDetail(row));
    expect(el.querySelector('[data-testid="setup-values"]')!.textContent).toContain(
      'Structural swing-low stop (proposed)',
    );
    expect(el.querySelector('[data-testid="setup-stop-source"]')!.textContent).toContain(
      'Structural Swing Low',
    );
    expect(el.querySelector('[data-testid="setup-structural-level"]')!.textContent).toContain('95.00');
    expect(el.querySelector('[data-testid="setup-structural-note"]')!.textContent).toContain(
      'not an order',
    );
  });

  it('keeps the scanner stop wording and no structural lines for setups without a stop source', () => {
    const row = opportunityRow('OLD.TO');
    const { el } = render(row, opportunityDetail(row));
    expect(el.querySelector('[data-testid="setup-values"]')!.textContent).toContain(
      'Scanner Dynamic stop',
    );
    expect(el.querySelector('[data-testid="setup-stop-source"]')).toBeNull();
    expect(el.querySelector('[data-testid="setup-structural-note"]')).toBeNull();
  });

  it('shows a rejected structural level without proposing a stop', () => {
    const base = opportunityRow('REJ.TO');
    const row = opportunityRow('REJ.TO', {
      setup: {
        ...base.setup,
        kind: 'Unavailable',
        stop: null,
        stopSource: 'Structural Swing Low',
        structuralLevel: 99.5,
        policyVersion: 'pm029-swing-structural-stop-v1',
        reasonCodes: ['StopOutsideVolatilityBand'],
      },
    });
    const { el } = render(row, opportunityDetail(row));
    expect(el.querySelector('[data-testid="setup-structural-rejected"]')!.textContent).toContain(
      'rejected',
    );
    expect(el.querySelector('[data-testid="setup-values"]')!.textContent).not.toContain('Structural swing-low stop');
  });

  it('uses the structural analysis currency and masks prices even when listing currency differs', () => {
    const row = opportunityRow('CDR.NE', {
      currency: 'CAD',
      setupQuality: setupQualityFixture({ currency: 'USD' }),
    });
    const { el } = render(row, opportunityDetail(row), true);
    const section = el.querySelector('[data-testid="setup-quality-details"]')!;
    expect(section.textContent).toContain('USD 200.00');
    expect(section.textContent).toContain('USD 190.00');
    expect(section.textContent).not.toContain('CAD 100.00');
  });
  it('lists every original decision for a conflicting Multiple action and opens the chosen one', () => {
    const row = opportunityRow('ABC.TO', {
      owned: true,
      finalAction: {
        ...opportunityRow('ABC.TO').finalAction,
        kind: 'Multiple',
        label: null,
        finalActionClass: null,
        decisionCount: 2,
        distinctLabels: ['Hold / Monitor', 'Trim / Review'],
      },
    });
    const a = decision({ role: 'Swing' });
    const b = decision({
      role: 'Strategic',
      finalAction: 'Trim / Review',
      finalActionClass: 'ma-trim',
    });
    const { el, open } = render(row, { ...opportunityDetail(row), decisions: [a, b] });

    const fa = el.querySelector('[data-testid="details-final-action"]')!;
    expect(fa.textContent).toContain('Multiple (2)');
    const items = el.querySelectorAll('[data-testid="details-decisions"] li');
    expect(items).toHaveLength(2);
    expect(items[1].textContent).toContain('Trim / Review');
    expect(items[1].textContent).toContain('Portfolio · Strategic');

    (items[1].querySelector('button, [role="button"]') as HTMLElement).click();
    expect(open).toHaveBeenCalledTimes(1);
    expect(open.mock.calls[0][1].data.result).toBe(b);
  });

  it('shows N/A Holding Action and no candidate for symbols that are not held and have no candidate block', () => {
    const row = opportunityRow('XYZ.TO', {
      finalAction: {
        ...opportunityRow('XYZ.TO').finalAction,
        kind: 'None',
        label: null,
        decisionCount: 0,
      },
    });
    const { el } = render(row, opportunityDetail(row));
    expect(el.querySelector('[data-testid="details-final-action"]')!.textContent).toContain('N/A');
    expect(el.querySelector('[data-testid="candidate-not-evaluated"]')!.textContent).toContain(
      'Not evaluated — refresh',
    );
  });

  it('shows Candidate Action for both roles, separate from the Holding Action', () => {
    const base = opportunityRow('CAN.TO');
    const candidate = (role: 'Swing' | 'Strategic', label: string) => ({
      role,
      label,
      finalActionId: null,
      category: 'Entry',
      finalActionClass: 'ma-buy',
      isActionable: true,
      evaluationState: null,
      evidenceHealth: null,
      reason: `${role} reason`,
      reasonCodes: [],
      fit: { ...base.fit, status: role === 'Swing' ? ('NoAdd' as const) : ('Eligible' as const) },
    });
    const row = opportunityRow('CAN.TO', {
      owned: true,
      roles: ['Core'],
      candidateActions: {
        swing: candidate('Swing', 'Hold / No Add'),
        strategic: candidate('Strategic', 'STARTER ENTRY'),
      },
    });
    const { el } = render(row, opportunityDetail(row));
    const candidates = el.querySelector('[data-testid="details-candidate-actions"]')!.textContent;
    expect(candidates).toContain('Hold / No Add');
    expect(candidates).toContain('STARTER ENTRY');
    expect(el.querySelector('[data-testid="details-final-action"]')!.textContent).toContain(
      'Holding Action',
    );
    // Portfolio Fit follows the selected tab (Swing by default).
    expect(el.querySelector('[data-testid="details-portfolio-fit"]')!.textContent).toContain('NoAdd');
  });

  it('shows no entry, stop or target values when the calculated setup is unavailable', () => {
    const base = opportunityRow('ABC.TO');
    const row = opportunityRow('ABC.TO', {
      setup: { ...base.setup, kind: 'Unavailable', reasonCodes: ['SETUP_NO_TARGET'] },
    });
    const { el } = render(row, opportunityDetail(row));
    const text = el.textContent ?? '';
    const setupValues = el.querySelector('[data-testid="setup-values"]')?.textContent ?? '';
    expect(text).toContain('Unavailable');
    expect(setupValues).not.toContain('Entry');
    expect(setupValues).not.toContain('Stop');
    expect(setupValues).not.toContain('Target');
    expect(el.querySelector<HTMLInputElement>('[data-testid="manual-r-entry"]')?.value).toBe('');
    expect(text).toContain('No saved risk plan');
  });

  it('masks money through demo mode', () => {
    const row = opportunityRow('ABC.TO');
    const { el } = render(row, opportunityDetail(row), true);
    expect(el.textContent).toContain((row.setup.stop! * 2).toFixed(2));
  });

  it('groups candidate levels, normalizes the target source, and visualizes the full risk/reward ratio', () => {
    const row = opportunityRow('ABC.TO');
    const { el } = render(row, opportunityDetail(row));
    const levels = el.querySelector('[data-testid="setup-values"]')!;
    expect(levels.textContent).toContain('Current price');
    expect(levels.textContent).toContain('Entry');
    expect(levels.textContent).toContain('Stop');
    expect(levels.textContent).toContain('Target');
    expect(levels.textContent).toContain('Market R');
    expect(el.querySelector('[data-testid="setup-target-source"]')?.textContent).toContain(
      'Reference/source: 52-week high',
    );

    const visual = el.querySelector<HTMLElement>('[data-testid="setup-risk-reward"]')!;
    expect(visual.getAttribute('role')).toBe('img');
    expect(visual.getAttribute('aria-label')).toContain('2.47 : 1');
    expect(visual.textContent).toContain('Risk 6.4%');
    expect(visual.textContent).toContain('Reward 15.8%');
    expect(visual.querySelector<HTMLElement>('.reward-segment')?.style.flexGrow).toBe('2.47');
  });

  it('shows currency context and fixed precision for fractional scoring components', () => {
    const row = opportunityRow('ABC.TO');
    const detail = opportunityDetail(row);
    detail.swingScore = {
      ...detail.swingScore,
      awardedTotal: 14.5,
      availableMax: 22,
      components: [
        {
          code: 'TR',
          name: 'Trend',
          max: 4,
          essential: true,
          state: 'Partial',
          awarded: 1.5,
          availableMax: 4,
          items: [
            { code: 'A', label: 'Alignment', max: 1, points: 0.75, available: true, detail: null },
          ],
          missingReasons: [],
          note: null,
        },
      ],
    };
    const { el, fixture } = render(row, detail);
    expect(el.textContent).toContain(`CAD ${row.setup.stop!.toFixed(2)}`);
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')]
      .find((tab) => tab.textContent?.includes('Scores'))
      ?.click();
    fixture.detectChanges();

    expect(el.textContent).toContain('14.50 / 22.00 available scoring points');
    expect(el.textContent).toContain('1.50 / 4.00');
    expect(el.textContent).toContain('0.75 / 1.00');
  });

  it('distinguishes the fixed Swing-v2 denominator from observed evidence', () => {
    const row = opportunityRow('ABC.TO');
    const detail = opportunityDetail(row);
    detail.evidence.scoringVersion = 'pm029-v2';
    detail.swingScore = {
      ...detail.swingScore,
      scoringVersion: 'pm029-v2',
      scoreDenominatorMax: 80,
      awardedTotal: 60,
      availableMax: 70,
    };
    const { el, fixture } = render(row, detail);
    [...el.querySelectorAll<HTMLElement>('[role="tab"]')]
      .find((tab) => tab.textContent?.includes('Scores'))
      ?.click();
    fixture.detectChanges();

    expect(el.textContent).toContain('60.00 / 80.00 technical points');
    expect(el.textContent).toContain('70.00 / 80.00 evidence available');
    expect(el.textContent).toContain('Market setup and execution readiness are separate');
  });

  it('calculates Manual R locally and uses the selected ticker scenario supplied by the page', () => {
    const row = opportunityRow('ABC.TO');
    const detail = opportunityDetail(row);
    const { el, fixture } = render(row, detail);
    const setValue = (testId: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(`[data-testid="${testId}"]`)!;
      input.value = value;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      fixture.detectChanges();
    };

    expect(el.querySelector('[data-testid="manual-r"]')?.textContent).toContain(
      'Temporary and scoped to this ticker and score perspective',
    );
    setValue('manual-r-entry', '100');
    setValue('manual-r-stop', '90');
    setValue('manual-r-target', '120');
    expect(el.querySelector('[data-testid="manual-r-result"]')?.textContent).toContain('2.00 : 1');
    expect(
      el.querySelector('[data-testid="manual-r-visual"]')?.getAttribute('aria-label'),
    ).toContain('10.0%');
    expect(
      el.querySelector('[data-testid="manual-r-visual"]')?.getAttribute('aria-label'),
    ).toContain('20.0%');
    expect(detail.setup.rewardRisk).not.toBe(2);

    setValue('manual-r-stop', '100');
    expect(el.querySelector('[data-testid="manual-r-result"]')?.textContent).toContain(
      'stop below entry',
    );
    expect(el.querySelector('[data-testid="manual-r-result"]')?.textContent).toContain('—');

    const nextRow = opportunityRow('XYZ.TO');
    fixture.componentRef.setInput('row', nextRow);
    fixture.componentRef.setInput('detail', opportunityDetail(nextRow));
    fixture.componentRef.setInput('manualRValues', EMPTY_MANUAL_R);
    fixture.detectChanges();
    expect(el.querySelector<HTMLInputElement>('[data-testid="manual-r-entry"]')?.value).toBe('');
    expect(el.querySelector('[data-testid="manual-r-result"]')?.textContent).toContain('—');
  });

  describe('RSI divergence evidence (technical evidence only)', () => {
    const evidence = (over: Partial<NonNullable<OpportunityRow['rsiDivergence']>> = {}): NonNullable<OpportunityRow['rsiDivergence']> => ({
      symbol: 'ABC.TO',
      status: 'BearishDivergence',
      direction: 'Bearish',
      eventId: 9,
      ruleVersion: 'RSI-DIV-1',
      confirmedSession: '2026-12-08',
      pivot1Date: '2026-11-16',
      pivot1Close: 69.34,
      pivot1Rsi: 77.8,
      pivot2Date: '2026-12-03',
      pivot2Close: 71.86,
      pivot2Rsi: 74.7,
      endedSession: null,
      statusReason: null,
      capturedAtUtc: null,
      lastValidatedAtUtc: null,
      evidenceHealth: 'Fresh',
      unavailableReason: null,
      isActionable: false,
      kind: 'TechnicalEvent',
      ...over,
    });

    it('shows confirmation session, pivots, RSI values, health and rule version without any buy/sell wording', () => {
      const row = opportunityRow('ABC.TO', { rsiDivergence: evidence() });
      const { el } = render(row, opportunityDetail(row));
      const section = el.querySelector('[data-testid="details-rsi-divergence"]')!;
      expect(section.textContent).toContain('Bearish Divergence');
      expect(el.querySelector('[data-testid="rsi-div-confirmed"]')?.textContent).toContain('2026-12-08');
      expect(el.querySelector('[data-testid="rsi-div-pivot1"]')?.textContent).toContain('2026-11-16 · close 69.34 · RSI 77.8');
      expect(el.querySelector('[data-testid="rsi-div-pivot2"]')?.textContent).toContain('RSI 74.7');
      expect(section.textContent).toContain('RSI-DIV-1');
      expect(section.textContent).toContain('not a recommendation');
      expect(section.textContent).not.toMatch(/\b(buy now|sell now)\b/i);
    });

    it('explains an unavailable CDR instead of showing a divergence', () => {
      const row = opportunityRow('ABC.TO', {
        rsiDivergence: evidence({ status: 'Unavailable', direction: null, unavailableReason: 'UnderlyingMappingNotApproved', pivot1Date: null, pivot2Date: null }),
      });
      const { el } = render(row, opportunityDetail(row));
      expect(el.querySelector('[data-testid="rsi-div-unavailable"]')?.textContent).toContain('underlying');
    });

    it('shows nothing at all when the row carries no evidence (feature off)', () => {
      const row = opportunityRow('ABC.TO');
      const { el } = render(row, opportunityDetail(row));
      expect(el.querySelector('[data-testid="details-rsi-divergence"]')).toBeNull();
    });

    it('masks the pivot prices in demo mode', () => {
      const row = opportunityRow('ABC.TO', { rsiDivergence: evidence() });
      const { el } = render(row, opportunityDetail(row), true);
      expect(el.querySelector('[data-testid="rsi-div-pivot1"]')?.textContent).toContain('close 138.68');
    });
  });
});
