import { SignalAuditRow } from '../../core/models/portfolio.models';
import {
  SIGNAL_KIND_FILTER_OPTIONS,
  SIGNAL_STATUS_FILTER_OPTIONS,
  SIGNAL_STATUS_META,
  SIGNAL_STATUSES,
  isTechnicalEvent,
  signalEvidenceSummary,
  signalEvidenceWarning,
  signalKindLabel,
  signalKindView,
  signalLifecycleMeta,
  signalStatusMeta,
} from './signal-status';

type Evidence = Pick<SignalAuditRow, 'status' | 'effectiveState' | 'isActionable' | 'evidenceHealth' | 'reasonCodes' | 'dataAsOfDate'>;
const row = (over: Partial<Evidence>): Evidence => ({
  status: 'Active', effectiveState: 'PriorSessionValid', isActionable: true, evidenceHealth: 'Unknown', reasonCodes: [], dataAsOfDate: null, ...over,
});

describe('signal status mapping', () => {
  it('covers every backend lifecycle status; legacy Superseded is displayed as Invalidated', () => {
    expect(SIGNAL_STATUSES.sort()).toEqual(['Acted', 'Active', 'Dismissed', 'Expired', 'Invalidated', 'Superseded']);
    for (const s of SIGNAL_STATUSES) expect(SIGNAL_STATUS_META[s].label).not.toMatch(/Lifecycle/);
    expect(signalStatusMeta(undefined).label).toBe('Active');
    expect(signalStatusMeta('Invalidated').cls).toBe('life-invalid');
    expect(signalStatusMeta('Superseded').label).toBe('Invalidated');
    expect(signalStatusMeta('Expired').label).toBe('Expired');
  });

  it('filter defaults to Active, offers Revalidation Required, Acted, Invalidated and All (history)', () => {
    const values = SIGNAL_STATUS_FILTER_OPTIONS.map((o) => o.value);
    expect(values[0]).toBe('Active');
    expect(values).toEqual(['Active', 'RevalidationRequired', 'Acted', 'Invalidated', 'All']);
  });

  it('shows an Active row the latest evaluation did not confirm as Revalidation Required, never as Active', () => {
    const base: Pick<SignalAuditRow, 'status' | 'effectiveState' | 'isActionable'> = { status: 'Active', effectiveState: 'AwaitingData', isActionable: false };
    expect(signalLifecycleMeta(base).label).toBe('Revalidation Required');
    expect(signalLifecycleMeta({ ...base, effectiveState: 'PriorSessionValid', isActionable: true }).label).toBe('Active');
    expect(signalLifecycleMeta({ ...base, status: 'Invalidated' }).label).toBe('Invalidated');
    expect(signalLifecycleMeta({ status: 'Acted', effectiveState: null, isActionable: null }).label).toBe('Acted');
  });
});

describe('signal category (#28)', () => {
  it('labels Technical Events, Recommendations and Legacy; a missing kind is Legacy, never inferred', () => {
    expect(signalKindView({ recordKind: 'TechnicalEvent' }).label).toBe('Technical Event');
    expect(signalKindView({ recordKind: 'Recommendation' }).label).toBe('Investment Recommendation');
    expect(signalKindView({ recordKind: null }).label).toBe('Legacy');
    expect(signalKindView({}).label).toBe('Legacy');
    expect(signalKindLabel({ recordKind: 'TechnicalEvent' })).toBe('Technical Event');
    expect(isTechnicalEvent({ recordKind: 'TechnicalEvent' })).toBe(true);
    expect(isTechnicalEvent({ recordKind: 'Recommendation' })).toBe(false);
    expect(isTechnicalEvent({ recordKind: null })).toBe(false);
  });

  it('offers All, Technical Events, Investment Recommendations and Legacy filters', () => {
    expect(SIGNAL_KIND_FILTER_OPTIONS.map((o) => o.value)).toEqual(['All', 'TechnicalEvent', 'Recommendation', 'Legacy']);
  });

  it('shows an unconfirmed technical event or legacy row as Revalidation Required', () => {
    const base = { status: 'Active' as const, effectiveState: null, isActionable: null };
    expect(signalLifecycleMeta({ ...base, revalidationRequired: true }).label).toBe('Revalidation Required');
    expect(signalLifecycleMeta({ ...base, revalidationRequired: false }).label).toBe('Active');
    expect(signalLifecycleMeta({ ...base, status: 'Invalidated', revalidationRequired: true }).label).toBe('Invalidated');
  });
});

describe('signalEvidenceWarning', () => {
  it('does NOT warn for Unknown evidence health while the recommendation is still actionable', () => {
    expect(signalEvidenceWarning(row({ evidenceHealth: 'Unknown', isActionable: true }))).toBeNull();
    expect(signalEvidenceWarning(row({ evidenceHealth: null }))).toBeNull();
  });

  it('warns when an Active recommendation is not currently actionable, even with Unknown health', () => {
    const msg = signalEvidenceWarning(row({ isActionable: false, effectiveState: 'AwaitingData' }));
    expect(msg).toMatch(/Not currently actionable/);
  });

  it.each(['Stale', 'Missing', 'Invalid', 'Failed'])('warns for explicitly %s evidence', (health) => {
    expect(signalEvidenceWarning(row({ evidenceHealth: health }))).toContain(health.toLowerCase());
  });

  it('never warns for closed lifecycles or rows without a Final Action effective state', () => {
    expect(signalEvidenceWarning(row({ status: 'Acted', isActionable: false, evidenceHealth: 'Stale' }))).toBeNull();
    expect(signalEvidenceWarning(row({ status: 'Invalidated', isActionable: false }))).toBeNull();
    expect(signalEvidenceWarning(row({ effectiveState: null, isActionable: null, evidenceHealth: 'Stale' }))).toBeNull();
  });

  it('explains Unknown + actionable in plain language instead of implying a defect', () => {
    expect(signalEvidenceSummary({ status: 'Active', effectiveState: 'PriorSessionValid', isActionable: true, evidenceHealth: 'Unknown', lastValidatedAtUtc: null }))
      .toContain('remains valid from its last completed session');
    expect(signalEvidenceSummary({ status: 'Active', effectiveState: 'AwaitingData', isActionable: false, evidenceHealth: 'Stale', lastValidatedAtUtc: null }))
      .toBe('Evidence is stale.');
  });
});
