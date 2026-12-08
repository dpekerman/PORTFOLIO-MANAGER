import { RecommendationStatus, SignalAuditRow, SignalRecordKindFilter, SignalStatusFilter } from '../../core/models/portfolio.models';
import { describeReasonCode, stateLabel } from '../../shared/final-action-details-dialog/final-action-labels';

/**
 * One place that maps a recommendation lifecycle status to its label, style and meaning. The grid, the filter and the
 * details dialog all read it. Lifecycle is what happened to the recommendation; it is NOT the investor's My Action and
 * NOT a Final Action recommendation, so these styles deliberately avoid the Final Action palette.
 */
export interface SignalStatusMeta {
  label: string;
  /** Modifier class for `.life-badge`. */
  cls: string;
  meaning: string;
}

export const SIGNAL_STATUS_META: Record<RecommendationStatus, SignalStatusMeta> = {
  Active: { label: 'Active', cls: 'life-active', meaning: 'Confirmed by the latest successful end-of-day evaluation.' },
  Acted: { label: 'Acted', cls: 'life-acted', meaning: 'You recorded taking action on this recommendation.' },
  Dismissed: { label: 'Dismissed', cls: 'life-closed', meaning: 'Legacy record: you dismissed this recommendation.' },
  Expired: { label: 'Expired', cls: 'life-closed', meaning: 'Legacy record: its lifecycle window elapsed without a new qualifying evaluation.' },
  Invalidated: { label: 'Invalidated', cls: 'life-invalid', meaning: 'The latest evaluation no longer supports it.' },
  Superseded: { label: 'Invalidated', cls: 'life-invalid', meaning: 'Replaced by a newer recommendation.' },
};

export const SIGNAL_STATUSES = Object.keys(SIGNAL_STATUS_META) as RecommendationStatus[];

export function signalStatusMeta(status: string | null | undefined): SignalStatusMeta {
  return SIGNAL_STATUS_META[(status ?? 'Active') as RecommendationStatus] ?? { label: status ?? 'Active', cls: 'life-closed', meaning: '' };
}

const REVALIDATION_REQUIRED: SignalStatusMeta = {
  label: 'Revalidation Required',
  cls: 'life-reval',
  meaning: 'The latest evaluation did not confirm this recommendation (missing, stale or failed evidence). It is kept as history but is not actionable.',
};

/** Lifecycle badge for a row: an Active recommendation without current confirmation is shown separately, never as Active. */
export function signalLifecycleMeta(row: Pick<SignalAuditRow, 'status' | 'effectiveState' | 'isActionable'> & { revalidationRequired?: boolean }): SignalStatusMeta {
  if ((row.status ?? 'Active') === 'Active' && row.effectiveState && row.isActionable === false) return REVALIDATION_REQUIRED;
  // Technical events and legacy rows have no Final Action state: the server says when the latest EOD did not confirm them.
  if ((row.status ?? 'Active') === 'Active' && row.revalidationRequired) return REVALIDATION_REQUIRED;
  return signalStatusMeta(row.status);
}

/** Category of a tracker row. A missing kind is Legacy: it is never inferred from the signal type, role or current state. */
export type SignalKindView = { label: string; short: string; cls: string; tip: string };

export function signalKindView(row: Pick<SignalAuditRow, 'recordKind'>): SignalKindView {
  switch (row.recordKind) {
    case 'TechnicalEvent':
      return {
        label: 'Technical Event',
        short: 'Event',
        cls: 'kind-event',
        tip: 'An objective market event. It does not depend on your Investment Role or holdings and is not a recommendation.',
      };
    case 'Recommendation':
      return {
        label: 'Investment Recommendation',
        short: 'Recommendation',
        cls: 'kind-rec',
        tip: 'A portfolio-aware recommendation from the FINAL ACTION engine.',
      };
    default:
      return {
        label: 'Legacy',
        short: 'Legacy',
        cls: 'kind-legacy',
        tip: 'Recorded before technical events and recommendations were distinguished. Its category is not guessed.',
      };
  }
}

export function signalKindLabel(row: Pick<SignalAuditRow, 'recordKind'>): string {
  return signalKindView(row).label;
}

export const isTechnicalEvent = (row: Pick<SignalAuditRow, 'recordKind'>): boolean => row.recordKind === 'TechnicalEvent';

export const SIGNAL_KIND_FILTER_OPTIONS: { value: SignalRecordKindFilter; label: string }[] = [
  { value: 'All', label: 'All' },
  { value: 'TechnicalEvent', label: 'Technical Events' },
  { value: 'Recommendation', label: 'Investment Recommendations' },
  { value: 'Legacy', label: 'Legacy' },
];

/** Status filter options. "All" is a filter, not a lifecycle status. Values are exactly what the API accepts. */
export const SIGNAL_STATUS_FILTER_OPTIONS: { value: SignalStatusFilter; label: string }[] = [
  { value: 'Active', label: 'Active' },
  { value: 'RevalidationRequired', label: 'Revalidation Required' },
  { value: 'Acted', label: 'Acted' },
  { value: 'Invalidated', label: 'Invalidated' },
  { value: 'All', label: 'All' },
];

const UNRELIABLE_HEALTH = new Set(['Stale', 'Missing', 'Invalid', 'Failed']);

/**
 * The single decision point for the compact evidence warning in the Lifecycle cell.
 *
 * Evidence Health "Unknown" only means no current evaluation is cached; an Active recommendation that is still actionable
 * from a prior completed session is valid, so Unknown alone never warns. A warning is shown only for an Active Final Action
 * recommendation whose current actionability is lost, or whose evidence is explicitly Stale / Missing / Invalid / Failed.
 * Returns the tooltip / accessible text, or null for no warning.
 */
export function signalEvidenceWarning(row: Pick<SignalAuditRow, 'status' | 'effectiveState' | 'isActionable' | 'evidenceHealth' | 'reasonCodes' | 'dataAsOfDate'>): string | null {
  if ((row.status ?? 'Active') !== 'Active' || !row.effectiveState) return null;
  const why = (row.reasonCodes ?? []).map(describeReasonCode).filter(Boolean).join('; ');
  const asOf = row.dataAsOfDate ? ` Data as of ${row.dataAsOfDate}.` : '';
  const health = row.evidenceHealth ?? '';
  if (row.isActionable === false) {
    return `Not currently actionable: ${stateLabel(row.effectiveState)}.${why ? ` ${why}.` : ''}${asOf}`;
  }
  if (UNRELIABLE_HEALTH.has(health)) {
    return `Current evidence is ${health.toLowerCase()}.${why ? ` ${why}.` : ''}${asOf}`;
  }
  return null;
}

/** Plain-language evidence line for the details dialog; explains Unknown instead of implying a problem. */
export function signalEvidenceSummary(row: Pick<SignalAuditRow, 'status' | 'effectiveState' | 'isActionable' | 'evidenceHealth' | 'lastValidatedAtUtc'>): string {
  if (!row.effectiveState) return 'Not applicable (no current Final Action evaluation applies to this record).';
  const health = row.evidenceHealth ?? 'Unknown';
  if (health === 'Unknown') {
    return row.isActionable
      ? 'No current evaluation is cached. The recommendation remains valid from its last completed session.'
      : 'No current evaluation is cached and the recommendation is not currently actionable.';
  }
  return `Evidence is ${health.toLowerCase()}.`;
}
