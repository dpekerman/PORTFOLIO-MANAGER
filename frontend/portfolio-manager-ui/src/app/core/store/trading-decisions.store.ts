import { computed, inject } from '@angular/core';
import { tapResponse } from '@ngrx/operators';
import {
  patchState,
  signalStore,
  withComputed,
  withHooks,
  withMethods,
  withState,
} from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { firstValueFrom, pipe, switchMap, tap } from 'rxjs';
import {
  CreateTradingDecisionPlanRequest,
  TradingDecisionFilter,
  TradingDecisionPlan,
  TradingDecisionRow,
  TradingDecisionSortKey,
  TradingDecisionsResponse,
  UpdateTradingDecisionPlanRequest,
} from '../models/portfolio.models';
import { TradingDecisionsApiService } from '../services/trading-decisions-api.service';
import { onceAuthenticated } from './features/auth-gate';
import { setError, setLoaded, setLoading, withRequestStatus } from './features/request-status.feature';

export type TradingDecisionRoleFilter = 'All' | 'Swing' | 'Non-Swing';
export type TradingDecisionLimit = 10 | 20 | 'All';
export type TradingDecisionSortDirection = 'asc' | 'desc';

interface TradingDecisionsState {
  response: TradingDecisionsResponse | null;
  filter: TradingDecisionFilter;
  roleFilter: TradingDecisionRoleFilter;
  search: string;
  limit: TradingDecisionLimit;
  sortKey: TradingDecisionSortKey;
  sortDirection: TradingDecisionSortDirection;
  selectedRowKey: string | null;
  refreshingQuotes: boolean;
  rebuildingTechnical: boolean;
  technicalMessage: string | null;
  technicalPendingSymbols: string[];
  technicalRecoveryRunning: boolean;
  archivedPlans: TradingDecisionPlan[];
  archivedLoading: boolean;
  manualSaving: boolean;
  manualError: string | null;
}

function filterRows(
  rows: readonly TradingDecisionRow[],
  filter: TradingDecisionFilter,
  roleFilter: TradingDecisionRoleFilter,
  search: string,
): TradingDecisionRow[] {
  const text = search.trim().toLowerCase();
  return rows.filter((row) => {
    const categoryMatches =
      filter === 'All' ||
      (filter === 'Manual' ? row.hasManualPlan === true : row.category === filter);
    const roleMatches =
      roleFilter === 'All' ||
      (roleFilter === 'Swing'
        ? row.role?.toLowerCase() === 'swing'
        : row.role?.toLowerCase() !== 'swing');
    const searchMatches =
      !text ||
      row.symbol.toLowerCase().includes(text) ||
      row.companyName.toLowerCase().includes(text) ||
      row.appAction.toLowerCase().includes(text);
    return categoryMatches && roleMatches && searchMatches;
  });
}

function sortRows(
  rows: readonly TradingDecisionRow[],
  key: TradingDecisionSortKey,
  direction: TradingDecisionSortDirection,
): TradingDecisionRow[] {
  if (key === 'default') return [...rows].sort((a, b) => a.sortPriority - b.sortPriority);
  const dir = direction === 'asc' ? 1 : -1;
  const value = (row: TradingDecisionRow): string | number => {
    switch (key) {
      case 'symbol':
        return row.symbol;
      case 'role':
        return row.role ?? '';
      case 'appAction':
        return row.appAction;
      case 'management':
        return row.management?.label ?? '';
      case 'price':
        return row.quote.price ?? Number.NEGATIVE_INFINITY;
      case 'trigger':
        return row.primaryTechnicalLevel?.distancePct
          ?? row.primaryTechnicalLevel?.anchorPrice
          ?? Number.NEGATIVE_INFINITY;
      case 'target':
        return row.targetTechnicalLevel?.anchorPrice ?? Number.NEGATIVE_INFINITY;
      case 'distance':
        return row.primaryTechnicalLevel?.distancePct ?? Number.NEGATIVE_INFINITY;
      case 'resistance':
        return row.resistanceTechnicalLevel?.anchorPrice ?? Number.NEGATIVE_INFINITY;
      case 'status':
        return row.decisionStatus ?? 'WAIT';
      case 'myPlan':
        return row.manualPlans?.[0]?.manualAction ?? row.management?.label ?? '';
      case 'watchLevels':
        return row.levels.stop ?? row.levels.support ?? Number.NEGATIVE_INFINITY;
      case 'nextCondition':
        return row.nextCondition ?? '';
    }
  };
  return [...rows].sort((a, b) => {
    const av = value(a);
    const bv = value(b);
    if (av === bv) return a.symbol.localeCompare(b.symbol);
    return (typeof av === 'number' && typeof bv === 'number' ? av - bv : String(av).localeCompare(String(bv))) * dir;
  });
}

function matchedRows(
  rows: readonly TradingDecisionRow[],
  filter: TradingDecisionFilter,
  roleFilter: TradingDecisionRoleFilter,
  search: string,
  sortKey: TradingDecisionSortKey,
  sortDirection: TradingDecisionSortDirection,
): TradingDecisionRow[] {
  return sortRows(
    filterRows(rows, filter, roleFilter, search),
    sortKey,
    sortDirection,
  );
}

export const TradingDecisionsStore = signalStore(
  { providedIn: 'root' },
  withState<TradingDecisionsState>({
    response: null,
    filter: 'Buy',
    roleFilter: 'All',
    search: '',
    limit: 'All',
    sortKey: 'default',
    sortDirection: 'asc',
    selectedRowKey: null,
    refreshingQuotes: false,
    rebuildingTechnical: false,
    technicalMessage: null,
    technicalPendingSymbols: [],
    technicalRecoveryRunning: false,
    archivedPlans: [],
    archivedLoading: false,
    manualSaving: false,
    manualError: null,
  }),
  withRequestStatus(),
  withComputed((store) => ({
    summary: computed(() => store.response()?.summary ?? {
      buys: 0,
      exits: 0,
      manualPlans: 0,
      watchCandidates: 0,
      total: 0,
    }),
    allRows: computed(() => store.response()?.rows ?? []),
    selectedRow: computed(() =>
      store.response()?.rows.find((row) => row.rowKey === store.selectedRowKey()) ?? null,
    ),
    matchingRows: computed(() =>
      matchedRows(
        store.response()?.rows ?? [],
        store.filter(),
        store.roleFilter(),
        store.search(),
        store.sortKey(),
        store.sortDirection(),
      ),
    ),
    rows: computed(() => {
      const sorted = matchedRows(
        store.response()?.rows ?? [],
        store.filter(),
        store.roleFilter(),
        store.search(),
        store.sortKey(),
        store.sortDirection(),
      );
      const limit = store.limit();
      return limit === 'All' ? sorted : sorted.slice(0, limit);
    }),
  })),
  withMethods((store, api = inject(TradingDecisionsApiService)) => {
    const load = rxMethod<void>(
      pipe(
        tap(() => patchState(store, setLoading())),
        switchMap(() =>
          api.get().pipe(
            tapResponse({
              next: (response) => {
                patchState(store, { response }, setLoaded());
                recoverTechnicalEvidence(response);
              },
              error: () => patchState(store, setError('Could not load Trading Decisions.')),
            }),
          ),
        ),
      ),
    );

    const refreshQuotes = rxMethod<void>(
      pipe(
        tap(() => patchState(store, { refreshingQuotes: true, error: null })),
        switchMap(() =>
          api.refreshQuotes().pipe(
            tapResponse({
              next: (response) => {
                patchState(store, { response, refreshingQuotes: false });
                recoverTechnicalEvidence(response);
              },
              error: () =>
                patchState(store, {
                  refreshingQuotes: false,
                  error: 'Quote refresh failed. The previous board is still shown.',
                }),
            }),
          ),
        ),
      ),
    );

    const reload = async (): Promise<void> => {
      const response = await firstValueFrom(api.get());
      patchState(store, { response }, setLoaded());
    };

    const rebuildTechnical = async (): Promise<void> => {
      patchState(store, { rebuildingTechnical: true, technicalMessage: null, error: null });
      try {
        const result = await firstValueFrom(api.rebuildTechnicalEvidence());
        await reload();
        patchState(store, {
          rebuildingTechnical: false,
          technicalMessage:
            `Technical evidence: ${result.rebuiltSymbols} rebuilt, ${result.reusedSymbols} reused, ` +
            `${result.unavailableSymbols} unavailable.${result.warnings.length ? ` ${result.warnings[0]}` : ''}`,
        });
      } catch (error) {
        patchState(store, {
          rebuildingTechnical: false,
          technicalMessage: backendMessage(error, 'Technical evidence rebuild failed. The previous evidence is still shown.'),
        });
      }
    };

    const ensureTechnicalEvidence = async (
      symbol: string,
      reloadAfterCompletion = true,
    ): Promise<void> => {
      const normalized = symbol.trim().toUpperCase();
      if (!normalized || store.technicalPendingSymbols().includes(normalized)) return;
      patchState(store, {
        technicalPendingSymbols: [...store.technicalPendingSymbols(), normalized],
        technicalMessage: `Analyzing technical evidence for ${normalized}…`,
      });
      try {
        const result = await firstValueFrom(api.ensureTechnicalEvidence(normalized));
        if (reloadAfterCompletion) await reload();
        patchState(store, {
          technicalMessage:
            result.unavailableSymbols > 0
              ? `Technical evidence for ${normalized} is currently unavailable. The manual plan remains saved.${result.warnings.length ? ` ${result.warnings[0]}` : ''}`
              : `Technical evidence for ${normalized} is available.`,
        });
      } catch (error) {
        patchState(store, {
          technicalMessage: backendMessage(
            error,
            `Technical analysis for ${normalized} could not complete. The manual plan remains saved.`,
          ),
        });
      } finally {
        patchState(store, {
          technicalPendingSymbols: store.technicalPendingSymbols().filter(item => item !== normalized),
        });
      }
    };

    const recoverTechnicalEvidence = (response: TradingDecisionsResponse): void => {
      if (store.technicalRecoveryRunning() || store.rebuildingTechnical()) return;
      const symbols = [...new Set(
        response.rows
          .filter(row =>
            (row.category === 'Manual'
              || (row.actionProvenance === 'AppAdvisory' && row.hasManualPlan))
            && (row.technicalEvidenceState === 'Unavailable'
              || row.technicalEvidenceState === 'Stale'))
          .map(row => row.symbol.trim().toUpperCase())
          .filter(Boolean),
      )];
      if (symbols.length === 0) return;
      patchState(store, { technicalRecoveryRunning: true });
      void (async () => {
        try {
          for (const symbol of symbols)
            await ensureTechnicalEvidence(symbol, false);
          await reload();
        } finally {
          patchState(store, { technicalRecoveryRunning: false });
        }
      })();
    };

    const hide = async (rowKey: string): Promise<void> => {
      try {
        await firstValueFrom(api.hide(rowKey));
        await reload();
        if (store.selectedRowKey() === rowKey) patchState(store, { selectedRowKey: null });
      } catch {
        patchState(store, setError('Could not remove this system decision for today.'));
      }
    };

    const loadArchived = rxMethod<void>(
      pipe(
        tap(() => patchState(store, { archivedLoading: true, manualError: null })),
        switchMap(() =>
          api.getManualPlans(true).pipe(
            tapResponse({
              next: (archivedPlans) => patchState(store, { archivedPlans, archivedLoading: false }),
              error: () =>
                patchState(store, {
                  archivedLoading: false,
                  manualError: 'Could not load archived manual plans.',
                }),
            }),
          ),
        ),
      ),
    );

    const createManual = async (request: CreateTradingDecisionPlanRequest): Promise<void> => {
      patchState(store, { manualSaving: true, manualError: null });
      let saved = false;
      try {
        const plan = await firstValueFrom(api.createManualPlan(request));
        saved = true;
        void ensureTechnicalEvidence(plan.symbol);
        await reload();
        patchState(store, { manualSaving: false });
      } catch (error) {
        patchState(store, {
          manualSaving: false,
          manualError: saved
            ? 'The manual plan was saved, but the board could not reload. Refresh the page before editing it.'
            : backendMessage(error, 'Could not create the manual plan.'),
        });
        if (!saved) throw error;
      }
    };

    const updateManual = async (
      id: number,
      request: UpdateTradingDecisionPlanRequest,
    ): Promise<void> => {
      patchState(store, { manualSaving: true, manualError: null });
      let saved = false;
      try {
        const plan = await firstValueFrom(api.updateManualPlan(id, request));
        saved = true;
        void ensureTechnicalEvidence(plan.symbol);
        await reload();
        patchState(store, { manualSaving: false });
      } catch (error) {
        patchState(store, {
          manualSaving: false,
          manualError: saved
            ? 'The manual plan was updated, but the board could not reload. Refresh the page before editing it again.'
            : backendMessage(error, 'Could not update the manual plan.'),
        });
        if (!saved) throw error;
      }
    };

    const replaceManual = async (
      id: number,
      rowVersion: string,
      archiveReason: string,
      plan: CreateTradingDecisionPlanRequest,
    ): Promise<void> => {
      patchState(store, { manualSaving: true, manualError: null });
      let saved = false;
      try {
        const replacement = await firstValueFrom(api.replaceManualPlan(id, {
          rowVersion,
          archiveReason,
          plan,
        }));
        saved = true;
        void ensureTechnicalEvidence(replacement.symbol);
        await reload();
        patchState(store, { manualSaving: false });
      } catch (error) {
        patchState(store, {
          manualSaving: false,
          manualError: saved
            ? 'The legacy plan was replaced, but the board could not reload. Refresh the page before editing it.'
            : backendMessage(error, 'Could not replace the legacy plan.'),
        });
        if (!saved) throw error;
      }
    };

    const archiveManual = async (
      plan: TradingDecisionPlan,
      reason = 'Archived from Trading Decisions by the user.',
    ): Promise<void> => {
      patchState(store, { manualSaving: true, manualError: null });
      let saved = false;
      try {
        await firstValueFrom(api.archiveManualPlan(plan.id, plan.rowVersion, reason));
        saved = true;
        await reload();
        patchState(store, { manualSaving: false });
      } catch (error) {
        patchState(store, {
          manualSaving: false,
          manualError: saved
            ? 'The manual plan was archived, but the board could not reload. Refresh the page.'
            : backendMessage(error, 'Could not archive the manual plan.'),
        });
        if (!saved) throw error;
      }
    };

    const restoreManual = async (plan: TradingDecisionPlan): Promise<void> => {
      patchState(store, { manualSaving: true, manualError: null });
      let saved = false;
      try {
        await firstValueFrom(api.restoreManualPlan(plan.id, plan.rowVersion));
        saved = true;
        await reload();
        loadArchived();
        patchState(store, { manualSaving: false });
      } catch (error) {
        patchState(store, {
          manualSaving: false,
          manualError: saved
            ? 'The manual plan was restored, but the board could not reload. Refresh the page.'
            : backendMessage(error, 'Could not restore the manual plan.'),
        });
        if (!saved) throw error;
      }
    };

    return {
      load,
      refreshQuotes,
      rebuildTechnical,
      hide,
      loadArchived,
      createManual,
      updateManual,
      replaceManual,
      archiveManual,
      restoreManual,
      clearManualError: () => patchState(store, { manualError: null }),
      beginPageVisit: () => patchState(store, { filter: 'Buy' }),
      setFilter: (filter: TradingDecisionFilter) => patchState(store, { filter }),
      toggleFilter: (filter: TradingDecisionFilter) =>
        patchState(store, { filter: store.filter() === filter ? 'All' : filter }),
      setRoleFilter: (roleFilter: TradingDecisionRoleFilter) => patchState(store, { roleFilter }),
      setSearch: (search: string) => patchState(store, { search }),
      setLimit: (limit: TradingDecisionLimit) => patchState(store, { limit }),
      setSort: (sortKey: TradingDecisionSortKey, sortDirection: TradingDecisionSortDirection) =>
        patchState(store, { sortKey, sortDirection }),
      select: (rowKey: string | null) => patchState(store, { selectedRowKey: rowKey }),
    };
  }),
  withHooks({
    onInit(store) {
      onceAuthenticated(() => store.load());
    },
  }),
);

function backendMessage(error: unknown, fallback: string): string {
  if (typeof error === 'object' && error !== null && 'error' in error) {
    const response = (error as { error?: unknown }).error;
    if (typeof response === 'object' && response !== null && 'title' in response) {
      const title = (response as { title?: unknown }).title;
      if (typeof title === 'string' && title.trim()) return title;
    }
  }
  return fallback;
}
