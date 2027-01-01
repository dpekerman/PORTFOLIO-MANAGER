import {
  CreateTradingDecisionPlanRequest,
  TradingDecisionPlan,
  TradingDecisionRow,
  TradingDecisionTechnicalLevel,
  TradingDecisionsResponse,
  UpdateTradingDecisionPlanRequest,
} from '../../src/app/core/models/portfolio.models';

const row = (
  partial: Partial<TradingDecisionRow> & Pick<TradingDecisionRow, 'rowKey' | 'category' | 'symbol' | 'appAction'>,
): TradingDecisionRow => ({
  stableIdentity: partial.rowKey,
  source: partial.category === 'Watch' ? 'TradingOpportunities' : 'SignalTracker',
  companyName: `${partial.symbol} Synthetic Company`,
  analysisSymbol: null,
  usesUnderlying: false,
  role: 'Swing',
  owned: partial.category === 'Exit',
  direction: partial.category === 'Exit' ? 'Sell' : 'Buy',
  appActionId: partial.appAction,
  actionProvenance: partial.category === 'Watch' ? 'CandidateAction' : 'AppDecision',
  candidateAction: null,
  candidateActionId: null,
  candidateRole: null,
  candidateIsActionable: false,
  management: null,
  quote: {
    price: 21.5,
    changePct: 0.6,
    currency: 'CAD',
    marketState: 'CLOSED',
    fetchedAtUtc: '2026-12-26T20:00:00Z',
    providerPriceAtUtc: '2026-12-24T21:00:00Z',
    freshness: 'OutOfSession',
    source: 'StoredSnapshot',
  },
  levels: {
    support: 20.2,
    resistance: 24.8,
    entry: 21.5,
    stop: 19.8,
    target: 25.1,
    atr: 0.45,
    rewardRisk: 2.1,
    currency: 'CAD',
    targetSource: 'Confirmed resistance',
    evidenceStatus: 'Good',
    supportSession: '2026-12-18',
    resistanceSession: '2026-12-20',
    reasonCodes: [],
  },
  nextCondition: 'Wait for the existing source to confirm the next condition.',
  actionEvidenceSession: '2026-12-24',
  actionEvaluatedAtUtc: '2026-12-24T21:10:00Z',
  opportunitySnapshotId: 12,
  technicalEvidenceAtUtc: '2026-12-24T21:09:00Z',
  technicalEvidenceSession: '2026-12-24',
  urgency: 'Normal',
  sortPriority: partial.category === 'Exit' ? 0 : partial.category === 'Buy' ? 2 : 3,
  details: {
    actionReason: 'Synthetic evidence supplied by the deterministic PM-009 fixture.',
    candidateReason: null,
    actionReasonCodes: ['SYNTHETIC_FIXTURE'],
    evidenceReasonCodes: [],
    savedRisk: [],
    evidenceSource: 'Synthetic PM-009 fixture',
  },
  technicalLevels: [
    {
      levelKey: `fixture-support-${partial.symbol}`,
      kind: 'Support',
      classification: 'VerifiedStructural',
      label: 'Confirmed support',
      lowerPrice: 20.2,
      upperPrice: 20.2,
      anchorPrice: 20.2,
      currency: 'CAD',
      securitySymbol: partial.symbol,
      priceBasis: 'ListingComparable',
      distanceAbs: -1.3,
      distancePct: -6.05,
      distanceAtr: -2.89,
      atr: 0.45,
      isDistanceComparable: true,
      distanceUnavailableReason: null,
      source: 'Setup Quality / confirmed structure',
      policyVersion: 'pm029-strategic-structure-v1',
      evidenceSession: '2026-12-24',
      evaluatedAtUtc: '2026-12-24T21:09:00Z',
      quality: 1,
      reasonCodes: [],
      nextCondition: 'Confirm support holds in a completed session.',
    },
  ] satisfies TradingDecisionTechnicalLevel[],
  primaryTechnicalLevel: undefined,
  resistanceTechnicalLevel: {
    levelKey: `fixture-resistance-${partial.symbol}`,
    kind: 'ResistanceTarget',
    classification: 'VerifiedStructural',
    label: 'Confirmed resistance',
    lowerPrice: 24.8,
    upperPrice: 24.8,
    anchorPrice: 24.8,
    currency: 'CAD',
    securitySymbol: partial.symbol,
    priceBasis: 'ListingComparable',
    distanceAbs: 3.3,
    distancePct: 15.35,
    distanceAtr: 7.33,
    atr: 0.45,
    isDistanceComparable: true,
    distanceUnavailableReason: null,
    source: 'Current Decision Level',
    policyVersion: 'pm029-technical-levels-v1',
    evidenceSession: '2026-12-24',
    evaluatedAtUtc: '2026-12-24T21:09:00Z',
    quality: 1,
    reasonCodes: [],
    nextCondition: 'Review the resistance level without treating it as a guaranteed target.',
  },
  targetTechnicalLevel:
    partial.category === 'Exit'
      ? {
          levelKey: `fixture-risk-target-${partial.symbol}`,
          kind: 'RiskPlanTarget',
          classification: 'RiskPlan',
          label: 'Risk Plan target',
          lowerPrice: 25.1,
          upperPrice: 25.1,
          anchorPrice: 25.1,
          currency: 'CAD',
          securitySymbol: partial.symbol,
          priceBasis: 'ListingComparable',
          distanceAbs: 3.6,
          distancePct: 16.74,
          distanceAtr: null,
          atr: null,
          isDistanceComparable: true,
          distanceUnavailableReason: null,
          source: 'Risk Plan',
          policyVersion: 'risk-plan-v1',
          evidenceSession: null,
          evaluatedAtUtc: '2026-12-24T21:09:00Z',
          quality: null,
          reasonCodes: [],
          nextCondition: 'Review the existing Swing Risk Plan target.',
        }
      : undefined,
  decisionStatus: partial.category === 'Manual' ? 'MANUAL' : 'WAIT',
  shortNextCondition:
    partial.category === 'Manual'
      ? (partial.manualPlans?.[0]?.intent === 'BUY' || partial.manualPlans?.[0]?.intent === 'ADD')
        ? 'Set review level'
        : 'Review my plan'
      : partial.category === 'Exit'
        ? 'EXIT remains active'
        : 'Review starter condition',
  technicalWatchNextCondition: 'Confirm support holds in a completed session.',
  technicalEvidenceState: 'Current',
  ...partial,
});

export const tradingDecisionsResponse: TradingDecisionsResponse = {
  summary: { buys: 1, exits: 1, manualPlans: 4, watchCandidates: 2, total: 8 },
  tradingDate: '2026-12-24',
  generatedAtUtc: '2026-12-26T21:00:00Z',
  quotesRefreshed: false,
  validationState: 'Validated',
  rows: [
    row({
      rowKey: 'signal:1',
      symbol: 'TSTEX.TO',
      category: 'Exit',
      appAction: 'REVIEW STOP BREACH',
      urgency: 'Urgent',
      sortPriority: 0,
    }),
    row({
      rowKey: 'signal:2',
      symbol: 'TSTBY.TO',
      category: 'Buy',
      appAction: 'STARTER ENTRY',
      role: 'Strategic',
      sortPriority: 2,
      details: {
        actionReason: 'Confirmed entry evidence for the synthetic fixture.',
        candidateReason: 'Candidate evidence is separate from the authoritative action.',
        actionReasonCodes: ['ENTRY_EVIDENCE'],
        evidenceReasonCodes: [],
        savedRisk: [],
        evidenceSource: 'Signal Tracker + Trading Opportunities fixture',
      },
    }),
    row({
      rowKey: 'watch:CAT.TO:Swing:BUY WATCH',
      symbol: 'CAT.TO',
      category: 'Watch',
      appAction: 'BUY WATCH',
      candidateAction: 'BUY WATCH',
      candidateActionId: 'BUY WATCH',
      candidateRole: 'Swing',
      sortPriority: 3,
      details: {
        actionReason: null,
        candidateReason: 'Advisory BUY WATCH candidate; not a confirmed BUY.',
        actionReasonCodes: [],
        evidenceReasonCodes: ['SETUP_CONFIRMATION_PENDING'],
        savedRisk: [],
        evidenceSource: 'Trading Opportunities fixture',
      },
    }),
    row({
      rowKey: 'watch:ATS.TO:Strategic:REVERSAL WATCH',
      symbol: 'ATS.TO',
      category: 'Watch',
      appAction: 'REVERSAL WATCH',
      candidateAction: 'REVERSAL WATCH',
      candidateActionId: 'REVERSAL WATCH',
      candidateRole: 'Strategic',
      role: 'Strategic',
      sortPriority: 3,
      details: {
        actionReason: null,
        candidateReason: 'Advisory reversal candidate; confirmation is still pending.',
        actionReasonCodes: [],
        evidenceReasonCodes: ['CONFIRMATION_PENDING'],
        savedRisk: [],
        evidenceSource: 'Trading Opportunities fixture',
      },
    }),
    manualRow(101, 'MDA.TO', 'MDA Space Ltd.', 'TRIM', 'TRIM 25%', 48, 25),
    manualRow(102, 'BCE.TO', 'BCE INC', 'TRIM', 'TRIM ON STRENGTH', 34, null, true),
    manualRow(103, 'CP.TO', 'Canadian Pacific Kansas City Limited', 'SELL', 'REDUCE / ROTATE', null, null),
    manualRow(104, 'CNR.TO', 'Canadian National Railway Company', 'BUY', 'BUY REPLACEMENT', null, null),
  ],
};

function manualPlan(
  id: number,
  symbol: string,
  companyName: string,
  intent: TradingDecisionPlan['intent'],
  action: string,
  target: number | null,
  percentage: number | null,
  illustrative = false,
): TradingDecisionPlan {
  const rotation = symbol === 'CP.TO' || symbol === 'CNR.TO';
  return {
    id,
    symbol,
    companyName,
    role: 'Non-Swing',
    intent,
    manualAction: action,
    entryPrice: null,
    entryDirection: null,
    targetPrice: target,
    targetDirection: null,
    stopPrice: null,
    stopDirection: null,
    currency: 'CAD',
    percentage,
    quantity: null,
    nextCondition: 'Review the user plan against current evidence.',
    notes: illustrative ? 'Illustrative, unvalidated level.' : null,
    isIllustrative: illustrative,
    isActive: true,
    relationshipKey: rotation ? 'pm009-approved-rotation-cp-cnr' : null,
    relatedPlanId: symbol === 'CP.TO' ? 104 : symbol === 'CNR.TO' ? 103 : null,
    analysisSymbol: symbol,
    analysisMarket: 'CA',
    analysisCurrency: 'CAD',
    identityStatus: 'Verified',
    identityDetail: null,
    lastQuotePrice: 45.5,
    lastQuoteChangePct: 0.2,
    lastQuoteCurrency: 'CAD',
    lastQuoteMarketState: 'CLOSED',
    lastQuoteFetchedAtUtc: '2026-12-26T19:58:00Z',
    lastQuoteProviderAtUtc: '2026-12-24T21:00:00Z',
    createdAtUtc: '2026-12-26T18:10:00Z',
    updatedAtUtc: '2026-12-26T18:10:00Z',
    archivedAtUtc: null,
    archiveReason: null,
    rowVersion: `fixture-version-${id}`,
    entryDistancePct: null,
    targetDistancePct: target === null ? null : 5.5,
    stopDistancePct: null,
  };
}

function manualRow(
  id: number,
  symbol: string,
  companyName: string,
  intent: TradingDecisionPlan['intent'],
  action: string,
  target: number | null,
  percentage: number | null,
  illustrative = false,
): TradingDecisionRow {
  const plan = manualPlan(id, symbol, companyName, intent, action, target, percentage, illustrative);
  return row({
    rowKey: `manual:${id}`,
    stableIdentity: `manual:${id}`,
    source: 'ManualPlan',
    category: 'Manual',
    symbol,
    companyName,
    role: 'Non-Swing',
    owned: false,
    direction: intent === 'BUY' ? 'Buy' : 'Sell',
    appAction: 'No app recommendation',
    appActionId: null,
    actionProvenance: 'ManualPlan',
    management: {
      source: 'ManualPlan',
      label: action,
      detail: plan.notes,
      policyVersion: null,
    },
    levels: {
      support: null,
      resistance: null,
      entry: null,
      stop: null,
      target,
      atr: null,
      rewardRisk: null,
      currency: 'CAD',
      targetSource: null,
      evidenceStatus: 'Not set',
      supportSession: null,
      resistanceSession: null,
      reasonCodes: [],
    },
    nextCondition: plan.nextCondition,
    urgency: illustrative ? 'Illustrative / unvalidated' : 'Manual',
    sortPriority: 2,
    technicalLevels: [],
    primaryTechnicalLevel: undefined,
    resistanceTechnicalLevel: undefined,
    targetTechnicalLevel: undefined,
    technicalEvidenceState: 'Unavailable',
    details: {
      actionReason: null,
      candidateReason: null,
      actionReasonCodes: [],
      evidenceReasonCodes: [],
      savedRisk: [],
      evidenceSource: 'User-created manual plan — advisory, not an authoritative app recommendation',
    },
    hasManualPlan: true,
    systemRowKey: null,
    manualPlans: [plan],
  });
}

export interface TradingDecisionMockState {
  board: TradingDecisionsResponse;
  archived: TradingDecisionPlan[];
}

export const tradingDecisionState: TradingDecisionMockState = {
  board: structuredClone(tradingDecisionsResponse),
  archived: [],
};

export function resetTradingDecisions(): void {
  tradingDecisionState.board = structuredClone(tradingDecisionsResponse);
  tradingDecisionState.archived = [];
}

export function completeTechnicalEvidenceFixture(): void {
  for (const row of tradingDecisionState.board.rows) {
    if (row.technicalLevels?.length) row.primaryTechnicalLevel = row.technicalLevels[0];
  }
}

export function completeAutomaticTechnicalEvidenceMock(symbol: string): void {
  const manual = tradingDecisionState.board.rows.find(
    (row) => row.category === 'Manual'
      && row.symbol.toUpperCase() === symbol.toUpperCase(),
  );
  if (!manual) return;
  const support = {
    ...tradingDecisionsResponse.rows[0].technicalLevels![0],
    levelKey: `auto-support-${symbol}`,
    anchorPrice: 96,
    lowerPrice: 96,
    upperPrice: 96,
    securitySymbol: symbol,
    evidenceSession: '2026-12-24',
  };
  const resistance = {
    ...tradingDecisionsResponse.rows[0].resistanceTechnicalLevel!,
    levelKey: `auto-resistance-${symbol}`,
    anchorPrice: 105,
    lowerPrice: 105,
    upperPrice: 105,
    securitySymbol: symbol,
    evidenceSession: '2026-12-24',
  };
  manual.technicalLevels = [support, resistance];
  manual.primaryTechnicalLevel = support;
  manual.resistanceTechnicalLevel = resistance;
  manual.technicalEvidenceState = 'Current';
  manual.technicalEvidenceAtUtc = '2026-12-24T21:10:00Z';
  manual.technicalEvidenceSession = '2026-12-24';
  manual.technicalWatchNextCondition = 'Monitor verified technical levels.';
  manual.shortNextCondition = 'Monitor verified technical levels.';
  manual.levels = {
    ...manual.levels,
    support: 96,
    resistance: 105,
    evidenceStatus: 'Current',
    supportSession: '2026-12-24',
    resistanceSession: '2026-12-24',
  };
  manual.quote = { ...manual.quote, price: 100, currency: 'CAD' };
}

export function createManualPlanMock(request: CreateTradingDecisionPlanRequest): TradingDecisionPlan {
  const id = Math.max(100, ...tradingDecisionState.board.rows.flatMap((row) => row.manualPlans?.map((plan) => plan.id) ?? [])) + 1;
  const plan = manualPlan(
    id,
    request.symbol,
    request.symbol,
    request.intent,
    request.manualAction,
    request.targetPrice,
    request.percentage,
    request.isIllustrative,
  );
  Object.assign(plan, {
    entryPrice: request.entryPrice,
    entryDirection: request.entryDirection,
    stopPrice: request.stopPrice,
    stopDirection: request.stopDirection,
    targetDirection: request.targetDirection,
    quantity: request.quantity,
    currency: request.currency ?? 'CAD',
    nextCondition: request.nextCondition,
    notes: request.notes,
  });
  tradingDecisionState.board.rows.push(
    manualRow(id, plan.symbol, plan.companyName, plan.intent, plan.manualAction, plan.targetPrice, plan.percentage, plan.isIllustrative),
  );
  tradingDecisionState.board.rows.at(-1)!.manualPlans = [plan];
  tradingDecisionState.board.summary.manualPlans++;
  tradingDecisionState.board.summary.total++;
  return plan;
}

export function updateManualPlanMock(
  id: number,
  request: UpdateTradingDecisionPlanRequest,
): TradingDecisionPlan {
  const index = tradingDecisionState.board.rows.findIndex((row) => row.manualPlans?.some((plan) => plan.id === id));
  const old = tradingDecisionState.board.rows[index].manualPlans![0];
  const plan = {
    ...old,
    ...request,
    rowVersion: `${request.rowVersion}-updated`,
  };
  tradingDecisionState.board.rows[index] = manualRow(
    id, plan.symbol, plan.companyName, plan.intent, plan.manualAction, plan.targetPrice,
    plan.percentage, plan.isIllustrative,
  );
  tradingDecisionState.board.rows[index].manualPlans = [plan];
  return plan;
}

export function archiveManualPlanMock(id: number): void {
  const index = tradingDecisionState.board.rows.findIndex((row) => row.manualPlans?.some((plan) => plan.id === id));
  if (index < 0) return;
  const plan = tradingDecisionState.board.rows[index].manualPlans![0];
  tradingDecisionState.archived.push({ ...plan, isActive: false, archivedAtUtc: '2026-12-26T23:00:00Z', archiveReason: 'Archived in PM-009 E2E' });
  tradingDecisionState.board.rows.splice(index, 1);
  tradingDecisionState.board.summary.manualPlans--;
  tradingDecisionState.board.summary.total--;
}

export function replaceManualPlanMock(
  id: number,
  request: CreateTradingDecisionPlanRequest,
): TradingDecisionPlan {
  archiveManualPlanMock(id);
  return createManualPlanMock(request);
}

export function restoreManualPlanMock(id: number): TradingDecisionPlan | null {
  const index = tradingDecisionState.archived.findIndex((plan) => plan.id === id);
  if (index < 0) return null;
  const plan = tradingDecisionState.archived.splice(index, 1)[0];
  plan.isActive = true;
  plan.archivedAtUtc = null;
  plan.archiveReason = null;
  plan.rowVersion = `${plan.rowVersion}-restored`;
  tradingDecisionState.board.rows.push(
    manualRow(id, plan.symbol, plan.companyName, plan.intent, plan.manualAction, plan.targetPrice, plan.percentage, plan.isIllustrative),
  );
  tradingDecisionState.board.rows.at(-1)!.manualPlans = [plan];
  tradingDecisionState.board.summary.manualPlans++;
  tradingDecisionState.board.summary.total++;
  return plan;
}

export function hideSystemDecisionMock(rowKey: string): void {
  const index = tradingDecisionState.board.rows.findIndex(
    (row) => row.rowKey === rowKey && row.source !== 'ManualPlan',
  );
  if (index < 0) return;
  const row = tradingDecisionState.board.rows[index];
  const manual = row.manualPlans?.[0];
  if (manual) {
    tradingDecisionState.board.rows[index] = manualRow(
      manual.id,
      manual.symbol,
      manual.companyName,
      manual.intent,
      manual.manualAction,
      manual.targetPrice,
      manual.percentage,
      manual.isIllustrative,
    );
    tradingDecisionState.board.rows[index].manualPlans = [manual];
  } else {
    tradingDecisionState.board.rows.splice(index, 1);
    tradingDecisionState.board.summary.total--;
  }
  if (row.category === 'Buy') tradingDecisionState.board.summary.buys--;
  if (row.category === 'Exit') tradingDecisionState.board.summary.exits--;
  if (row.category === 'Watch') tradingDecisionState.board.summary.watchCandidates--;
}
