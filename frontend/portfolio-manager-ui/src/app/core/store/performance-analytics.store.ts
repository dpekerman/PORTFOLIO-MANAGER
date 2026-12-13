import { computed, inject } from '@angular/core';
import { tapResponse } from '@ngrx/operators';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { pipe, switchMap, tap } from 'rxjs';
import { Performance, PerformanceQuery } from '../models/analytics.models';
import { PerformanceAnalyticsApiService } from '../services/performance-analytics-api.service';
import { setError, setLoaded, setLoading, withRequestStatus } from './features/request-status.feature';

interface PerformanceState {
  query: PerformanceQuery;
  data: Performance | null;
}

export const INITIAL_PERFORMANCE_QUERY: PerformanceQuery = {
  view: 'Combined',
  role: 'All',
  source: null,
  ticker: null,
  account: null,
  currency: null,
  from: null,
  to: null,
  asOf: null,
};

/**
 * Performance analytics. The backend owns every financial figure; this store only holds the query and the
 * response. It is loaded when the screen opens (open lots are valued with live quotes) and re-queried on change.
 */
export const PerformanceAnalyticsStore = signalStore(
  { providedIn: 'root' },
  withState<PerformanceState>({ query: INITIAL_PERFORMANCE_QUERY, data: null }),
  withRequestStatus(),
  withComputed((store) => ({
    rangeInvalid: computed(() => {
      const { from, to } = store.query();
      return !!from && !!to && from > to;
    }),
    /** Reporting date in the past: Open and Combined valuation is limited by the backend. */
    historicalContext: computed(() => store.data()?.valuationIsCurrent === false),
  })),
  withMethods((store, api = inject(PerformanceAnalyticsApiService)) => {
    const fetch = rxMethod<PerformanceQuery>(
      pipe(
        tap(() => patchState(store, setLoading())),
        switchMap((query) =>
          api.getPerformance(query).pipe(
            tapResponse({
              next: (data) => patchState(store, { data }, setLoaded()),
              error: () => patchState(store, setError('Could not load performance analytics.')),
            }),
          ),
        ),
      ),
    );

    const load = (): void => {
      if (store.rangeInvalid()) return;
      fetch(store.query());
    };

    return {
      load,
      change(changes: Partial<PerformanceQuery>): void {
        patchState(store, { query: { ...store.query(), ...changes } });
        load();
      },
      reset(): void {
        patchState(store, { query: INITIAL_PERFORMANCE_QUERY });
        load();
      },
    };
  }),
);
