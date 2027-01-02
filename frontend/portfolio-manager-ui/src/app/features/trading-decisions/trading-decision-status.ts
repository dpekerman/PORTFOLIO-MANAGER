import { TradingDecisionRow } from '../../core/models/portfolio.models';

/** One status wording for the grid and the export, so both always describe the same thing. */
export function statusLabel(row: TradingDecisionRow): string {
  const status = row.decisionStatus ?? 'WAIT';
  if (status === 'PERSONAL LEVEL REACHED' || status === 'PERSONAL CONDITION SATISFIED')
    return row.personalCondition?.displayLabel ?? status;
  if (status === 'CONDITION FAILED' && row.statusSource === 'Technical') return 'SETUP FAILED';
  return status;
}

export function statusKind(row: TradingDecisionRow): string {
  if (row.statusSource === 'Technical') return 'Technical setup';
  if (row.statusSource === 'Personal') return 'My plan';
  if (row.statusSource === 'Data') return 'Data check';
  return 'Monitoring state';
}

export function statusTooltip(row: TradingDecisionRow): string {
  if (row.statusSource === 'Technical')
    return row.manualPlans?.length
      ? 'Application technical setup. Your personal plan is tracked separately.'
      : 'Application technical setup.';
  if (row.statusSource === 'Personal') return 'Your personal plan condition.';
  if (row.statusSource === 'Data') return 'The evidence or quote needs to be refreshed.';
  return 'No monitoring condition has been reached.';
}
