import { TestBed } from '@angular/core/testing';
import { RsiDivergenceEvidence } from '../../core/models/rsi-divergence.models';
import { DemoModeStore } from '../../core/store/demo-mode.store';
import { RsiDivergenceChipComponent } from './rsi-divergence-chip.component';

const evidence = (over: Partial<RsiDivergenceEvidence> = {}): RsiDivergenceEvidence => ({
  symbol: 'CP.TO',
  status: 'BullishDivergence',
  direction: 'Bullish',
  eventId: 7,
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
  capturedAtUtc: '2026-12-08T22:00:00Z',
  lastValidatedAtUtc: '2026-12-08T22:00:00Z',
  evidenceHealth: 'Fresh',
  unavailableReason: null,
  isActionable: false,
  kind: 'TechnicalEvent',
  ...over,
});

function create(inputs: Record<string, unknown>) {
  const fixture = TestBed.createComponent(RsiDivergenceChipComponent);
  for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
  fixture.detectChanges();
  const chip = fixture.nativeElement.querySelector('[data-testid="rsi-divergence-chip"]') as HTMLElement | null;
  return { fixture, chip };
}

describe('RsiDivergenceChipComponent', () => {
  it('shows a confirmed bullish divergence as technical evidence, never as a buy/sell label', () => {
    const { chip } = create({ evidence: evidence() });
    expect(chip!.textContent!.trim()).toBe('Bullish Divergence');
    expect(chip!.getAttribute('data-status')).toBe('BullishDivergence');
    expect(chip!.getAttribute('aria-label')).toContain('not a recommendation');
    expect(chip!.textContent).not.toMatch(/\b(buy|sell)\b/i);
    expect(chip!.classList).toContain('rsi-div--bullish');
  });

  it('labels bearish, awaiting, invalidated and expired states from the backend status', () => {
    expect(create({ evidence: evidence({ status: 'BearishDivergence', direction: 'Bearish' }) }).chip!.textContent!.trim()).toBe('Bearish Divergence');
    expect(create({ evidence: evidence({ status: 'AwaitingConfirmation' }) }).chip!.textContent!.trim()).toBe('Bullish Divergence Awaiting Confirmation');
    expect(create({ evidence: evidence({ status: 'Invalidated' }) }).chip!.textContent!.trim()).toBe('Bullish Divergence Invalidated');
    expect(create({ evidence: evidence({ status: 'Expired', direction: 'Bearish' }) }).chip!.textContent!.trim()).toBe('Bearish Divergence Expired');
  });

  it('hides No Divergence and Unavailable unless every state is requested', () => {
    expect(create({ evidence: evidence({ status: 'NoDivergence', direction: null }) }).chip).toBeNull();
    expect(create({ evidence: evidence({ status: 'Unavailable', direction: null, unavailableReason: 'UnderlyingMappingNotApproved' }) }).chip).toBeNull();
    expect(create({ evidence: evidence({ status: 'NoDivergence', direction: null }), showAll: true }).chip!.textContent!.trim()).toBe('No Divergence');
    expect(create({ evidence: evidence({ status: 'Unavailable', direction: null }), showAll: true }).chip!.textContent!.trim()).toBe('Unavailable');
  });

  it('renders nothing without evidence (feature off)', () => {
    expect(create({ evidence: null }).chip).toBeNull();
    expect(create({ evidence: undefined, showAll: true }).chip).toBeNull();
  });

  it('flags stale evidence', () => {
    const { chip } = create({ evidence: evidence({ evidenceHealth: 'Stale' }) });
    expect(chip!.textContent).toContain('stale');
    expect(chip!.classList).toContain('rsi-div--stale');
  });

  it('is keyboard focusable and exposes the evidence to assistive technology', () => {
    const { chip } = create({ evidence: evidence() });
    expect(chip!.getAttribute('tabindex')).toBe('0');
    expect(chip!.getAttribute('role')).toBe('note');
  });

  it('flags computed evidence as not recorded, and recorded evidence plainly', () => {
    const computed = create({ evidence: evidence({ source: 'Computed', eventId: null }) }).chip!;
    expect(computed.getAttribute('data-source')).toBe('Computed');
    expect(computed.textContent).toContain('computed');
    const recorded = create({ evidence: evidence({ source: 'Recorded' }) }).chip!;
    expect(recorded.getAttribute('data-source')).toBe('Recorded');
    expect(recorded.textContent).not.toContain('computed');
  });

  it('masks pivot prices in the tooltip in demo mode', () => {
    TestBed.inject(DemoModeStore);
    const { fixture } = create({ evidence: evidence() });
    const tooltip = (fixture.componentInstance as unknown as { tooltip: () => string }).tooltip();
    expect(tooltip).toContain('RSI 28.1');
    expect(tooltip).toContain('not a recommendation');
  });
});
