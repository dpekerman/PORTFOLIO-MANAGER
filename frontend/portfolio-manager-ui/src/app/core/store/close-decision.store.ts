import { computed, inject } from '@angular/core';
import { tapResponse } from '@ngrx/operators';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { pipe, switchMap, tap } from 'rxjs';
import {
  CloseDecisionEffectiveness,
  CloseDecisionGrouping,
  CloseDecisionPeriod,
  CloseDecisionQuery,
  CloseDecisionRole,
} from '../models/portfolio.models';
import { CloseDecisionApiService } from '../services/close-decision-api.service';
import {
  CloseSortDir,
  CloseSortKey,
  hasMixedCurrencies,
  sortCloseDecisionRows,
} from '../close-decision-logic';
import { setError, setLoaded, setLoading, withRequestStatus } from './features/request-status.feature';

interface CloseDecisionState {
  query: CloseDecisionQuery;
  data: CloseDecisionEffectiveness | null;
  sortKey: CloseSortKey;
  /** Default: the worst outcome for a seller first, i.e. the largest rise after the sale. */
  sortDir: CloseSortDir;
}

const INITIAL_QUERY: CloseDecisionQuery = {
  role: 'All',
  period: '5D',
  toDate: null,
  customDate: null,
  closedFrom: null,
  closedTo: null,
  groupBy: 'Source',
};

/**
 * Close Decision Effectiveness for Transactions → Analytics. Loaded only when Analytics is opened (the backend
 * reads market history) and re-queried when a filter changes; sorting is local so it never triggers a request.
 */
export const CloseDecisionStore = signalStore(
  { providedIn: 'root' },
  withState<CloseDecisionState>({ query: INITIAL_QUERY, data: null, sortKey: 'pct', sortDir: 'desc' }),
  withRequestStatus(),
  withComputed((store) => ({
    rows: computed(() => sortCloseDecisionRows(store.data()?.rows ?? [], store.sortKey(), store.sortDir())),
    mixedCurrencies: computed(() => hasMixedCurrencies(store.data()?.rows ?? [])),
    customDateMissing: computed(() => store.query().period === 'Custom' && !store.query().customDate),
    rangeInvalid: computed(() => {
      const { closedFrom, closedTo } = store.query();
      return !!closedFrom && !!closedTo && closedFrom > closedTo;
    }),
  })),
  withMethods((store, api = inject(CloseDecisionApiService)) => {
    const fetch = rxMethod<CloseDecisionQuery>(
      pipe(
        tap(() => patchState(store, setLoading())),
        switchMap((query) =>
          api.getEffectiveness(query).pipe(
            tapResponse({
              next: (data) => patchState(store, { data }, setLoaded()),
              error: () => patchState(store, setError('Could not load close decision effectiveness.')),
            }),
          ),
        ),
      ),
    );

    const load = (): void => {
      if (store.customDateMissing() || store.rangeInvalid()) return;
      fetch(store.query());
    };
    const change = (changes: Partial<CloseDecisionQuery>): void => {
      patchState(store, { query: { ...store.query(), ...changes } });
      load();
    };

    return {
      load,
      /** Analytics default: evaluate every close as of the latest completed session (Custom horizon, date = today). */
      useLatestSession(today: string): void {
        patchState(store, { query: { ...store.query(), period: 'Custom', customDate: today } });
      },
      setRole: (role: CloseDecisionRole): void => change({ role }),
      setPeriod: (period: CloseDecisionPeriod): void => change({ period }),
      setToDate: (toDate: string | null): void => change({ toDate: toDate || null }),
      setCustomDate: (customDate: string | null): void => change({ customDate: customDate || null }),
      setClosedRange: (closedFrom: string | null, closedTo: string | null): void =>
        change({ closedFrom: closedFrom || null, closedTo: closedTo || null }),
      setGroupBy: (groupBy: CloseDecisionGrouping): void => change({ groupBy }),
      setSort: (sortKey: CloseSortKey, sortDir: CloseSortDir): void => patchState(store, { sortKey, sortDir }),
    };
  }),
);
