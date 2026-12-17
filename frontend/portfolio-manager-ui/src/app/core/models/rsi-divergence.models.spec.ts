import { RsiDivergenceEvidence, rsiDivergenceLabel, rsiDivergenceReason, rsiDivergenceSkipReason, rsiDivergenceTone, rsiDivergenceTooltip } from './rsi-divergence.models';

const base: RsiDivergenceEvidence = {
  symbol: 'CP.TO',
  status: 'BullishDivergence',
  direction: 'Bullish',
  eventId: 7,
  ruleVersion: 'RSI-DIV-1',
  confirmedSession: '2026-12-08',
  pivot1Date: '2026-11-16',
  pivot1Close: 135.4,
  pivot1Rsi: 28.14,
  pivot2Date: '2026-12-03',
  pivot2Close: 131.2,
  pivot2Rsi: 33.4,
  endedSession: null,
  statusReason: null,
  capturedAtUtc: null,
  lastValidatedAtUtc: null,
  evidenceHealth: 'Fresh',
  unavailableReason: null,
  isActionable: false,
  kind: 'TechnicalEvent',
};

describe('RSI divergence evidence helpers', () => {
  it('maps every backend status to one label and a tone', () => {
    expect(rsiDivergenceLabel({ status: 'BearishDivergence', direction: 'Bearish' })).toBe('Bearish Divergence');
    expect(rsiDivergenceLabel({ status: 'NoDivergence', direction: null })).toBe('No Divergence');
    expect(rsiDivergenceLabel({ status: 'Unavailable', direction: null })).toBe('Unavailable');
    expect(rsiDivergenceLabel({ status: 'Expired', direction: 'Bullish' })).toBe('Bullish Divergence Expired');
    expect(rsiDivergenceTone({ status: 'BullishDivergence' })).toBe('bullish');
    expect(rsiDivergenceTone({ status: 'BearishDivergence' })).toBe('bearish');
    expect(rsiDivergenceTone({ status: 'AwaitingConfirmation' })).toBe('pending');
    expect(rsiDivergenceTone({ status: 'Invalidated' })).toBe('ended');
    expect(rsiDivergenceTone({ status: 'NoDivergence' })).toBe('muted');
  });

  it('explains the CDR unavailability and keeps unknown reasons readable', () => {
    expect(rsiDivergenceReason({ unavailableReason: 'UnderlyingMappingNotApproved' })).toContain('underlying');
    expect(rsiDivergenceReason({ unavailableReason: 'SomethingNew' })).toBe('SomethingNew');
    expect(rsiDivergenceReason({ unavailableReason: null })).toBe('');
  });

  it('builds a tooltip with pivots, confirmation and the not-a-recommendation note, with price masking', () => {
    const text = rsiDivergenceTooltip(base);
    expect(text).toContain('2026-11-16 (close 135.40, RSI 28.1)');
    expect(text).toContain('Confirmed 2026-12-08');
    expect(text).toContain('not a recommendation');
    expect(rsiDivergenceTooltip(base, () => 'hidden')).toContain('close hidden');
    expect(rsiDivergenceTooltip(base, () => 'hidden')).not.toContain('135.40');
  });

  it('reports how an ended episode ended and when evidence is stale', () => {
    const text = rsiDivergenceTooltip({ ...base, status: 'Invalidated', endedSession: '2026-12-10', statusReason: 'Close beyond the second pivot', evidenceHealth: 'Stale' });
    expect(text).toContain('Ended 2026-12-10: Close beyond the second pivot');
    expect(text).toContain('stale');
  });

  it('marks computed evidence as not recorded and explains skip reasons in plain language', () => {
    expect(rsiDivergenceTooltip({ ...base, source: 'Computed', eventId: null })).toContain('not recorded in the Signal Tracker');
    expect(rsiDivergenceTooltip({ ...base, source: 'Recorded' })).not.toContain('not recorded');
    expect(rsiDivergenceSkipReason('StaleProviderData')).toContain('retrying automatically');
    expect(rsiDivergenceSkipReason('RecoveredFromMarker')).toContain('not verified');
    expect(rsiDivergenceSkipReason('SomethingNew')).toBe('SomethingNew');
    expect(rsiDivergenceSkipReason(null)).toBe('');
  });
});
