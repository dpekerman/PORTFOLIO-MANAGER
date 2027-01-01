import { TradingDecisionPlan } from '../../core/models/portfolio.models';
import {
  actionForLegacyPlan,
  levelCount,
  monitoringDescription,
  PERSONAL_PLAN_ACTIONS,
} from './personal-plan-actions';

describe('personal plan actions', () => {
  it('contains the exact approved action set and deterministic mappings', () => {
    expect(PERSONAL_PLAN_ACTIONS).toHaveLength(11);
    expect(PERSONAL_PLAN_ACTIONS.map((action) => [
      action.label,
      action.intent,
      action.level,
      action.direction,
    ])).toEqual([
      ['Buy on pullback', 'BUY', 'Entry', 'Down'],
      ['Buy on breakout', 'BUY', 'Entry', 'Up'],
      ['Add on pullback', 'ADD', 'Entry', 'Down'],
      ['Add on breakout', 'ADD', 'Entry', 'Up'],
      ['Trim on strength', 'TRIM', 'Target', 'Up'],
      ['Trim on weakness', 'TRIM', 'Target', 'Down'],
      ['Sell on strength', 'SELL', 'Target', 'Up'],
      ['Sell on weakness', 'SELL', 'Target', 'Down'],
      ['Protect profits', 'PROTECT', 'Stop', 'Down'],
      ['Watch price rise', 'WATCH', 'Entry', 'Up'],
      ['Watch price decline', 'WATCH', 'Entry', 'Down'],
    ]);
  });

  it('generates a currency-aware condition without orphan directions', () => {
    const action = PERSONAL_PLAN_ACTIONS.find((item) => item.label === 'Protect profits')!;

    expect(monitoringDescription(action, 2920, 'CAD')).toBe(
      'Protect profits when price falls to C$2,920 or below.',
    );
    expect(monitoringDescription(action, 0, 'CAD')).toContain('positive price');
  });

  it('preserves legacy multi-level detection and resolves lossless single-level plans', () => {
    const plan = {
      intent: 'BUY',
      manualAction: 'Legacy wording',
      entryPrice: 19,
      entryDirection: 'Down',
      targetPrice: null,
      targetDirection: null,
      stopPrice: null,
      stopDirection: null,
    } as TradingDecisionPlan;

    expect(actionForLegacyPlan(plan)?.label).toBe('Buy on pullback');
    expect(levelCount(plan)).toBe(1);

    const multi = { ...plan, targetPrice: 25, targetDirection: 'Up' } as TradingDecisionPlan;
    expect(levelCount(multi)).toBe(2);
    expect(actionForLegacyPlan(multi)).toBeNull();
  });
});
