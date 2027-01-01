import {
  TradingDecisionLevelDirection,
  TradingDecisionPlan,
  TradingDecisionPlanIntent,
} from '../../core/models/portfolio.models';

export type PersonalPlanLevel = 'Entry' | 'Target' | 'Stop';

export interface PersonalPlanAction {
  label: string;
  intent: TradingDecisionPlanIntent;
  level: PersonalPlanLevel;
  direction: TradingDecisionLevelDirection;
}

export const PERSONAL_PLAN_ACTIONS: readonly PersonalPlanAction[] = [
  { label: 'Buy on pullback', intent: 'BUY', level: 'Entry', direction: 'Down' },
  { label: 'Buy on breakout', intent: 'BUY', level: 'Entry', direction: 'Up' },
  { label: 'Add on pullback', intent: 'ADD', level: 'Entry', direction: 'Down' },
  { label: 'Add on breakout', intent: 'ADD', level: 'Entry', direction: 'Up' },
  { label: 'Trim on strength', intent: 'TRIM', level: 'Target', direction: 'Up' },
  { label: 'Trim on weakness', intent: 'TRIM', level: 'Target', direction: 'Down' },
  { label: 'Sell on strength', intent: 'SELL', level: 'Target', direction: 'Up' },
  { label: 'Sell on weakness', intent: 'SELL', level: 'Target', direction: 'Down' },
  { label: 'Protect profits', intent: 'PROTECT', level: 'Stop', direction: 'Down' },
  { label: 'Watch price rise', intent: 'WATCH', level: 'Entry', direction: 'Up' },
  { label: 'Watch price decline', intent: 'WATCH', level: 'Entry', direction: 'Down' },
];

export function personalPlanAction(label: string | null | undefined): PersonalPlanAction | null {
  return PERSONAL_PLAN_ACTIONS.find(
    (candidate) => candidate.label === label?.trim(),
  ) ?? null;
}

export function actionForLegacyPlan(plan: TradingDecisionPlan): PersonalPlanAction | null {
  if (levelCount(plan) > 1) return null;
  const explicit = personalPlanAction(plan.manualAction);
  if (explicit) return explicit;
  const populated = PERSONAL_PLAN_ACTIONS.filter((candidate) =>
    candidate.intent === plan.intent
    && candidate.direction === levelDirection(plan, candidate.level)
    && levelPrice(plan, candidate.level) !== null,
  );
  return populated.length === 1 ? populated[0] : null;
}

export function monitoringDescription(
  action: PersonalPlanAction | null,
  price: number | null,
  currency: 'CAD' | 'USD',
): string {
  if (!action || price === null || !Number.isFinite(price) || price <= 0) {
    return 'Choose an action and enter a positive price to preview the monitoring condition.';
  }
  const movement = action.direction === 'Down' ? 'falls to' : 'rises to';
  const boundary = action.direction === 'Down' ? 'or below' : 'or above';
  const amount = `${currency === 'USD' ? 'US$' : 'C$'}${price.toLocaleString(undefined, {
    maximumFractionDigits: 4,
  })}`;
  return `${action.label} when price ${movement} ${amount} ${boundary}.`;
}

export function levelCount(plan: TradingDecisionPlan): number {
  return [plan.entryPrice, plan.targetPrice, plan.stopPrice].filter(
    (value) => value !== null && value > 0,
  ).length;
}

export function levelPrice(
  plan: TradingDecisionPlan,
  level: PersonalPlanLevel,
): number | null {
  if (level === 'Entry') return plan.entryPrice;
  if (level === 'Target') return plan.targetPrice;
  return plan.stopPrice;
}

function levelDirection(
  plan: TradingDecisionPlan,
  level: PersonalPlanLevel,
): TradingDecisionLevelDirection | null {
  if (level === 'Entry') return plan.entryDirection;
  if (level === 'Target') return plan.targetDirection;
  return plan.stopDirection;
}
