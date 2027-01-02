import { computed, inject } from '@angular/core';
import { tapResponse } from '@ngrx/operators';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { pipe, switchMap, tap } from 'rxjs';
import { SymbolDataIssue } from '../models/portfolio.models';
import { SymbolDataIssuesApiService } from '../services/symbol-data-issues-api.service';

interface SymbolDataIssuesState {
  issues: SymbolDataIssue[];
  showDismissed: boolean;
  loading: boolean;
  error: string | null;
}

/** Per-symbol data problems: a failing symbol is logged here instead of failing the whole run. */
export const SymbolDataIssuesStore = signalStore(
  { providedIn: 'root' },
  withState<SymbolDataIssuesState>({ issues: [], showDismissed: false, loading: false, error: null }),
  withComputed((store) => ({
    active: computed(() => store.issues().filter((i) => !i.dismissedAtUtc)),
    dismissed: computed(() => store.issues().filter((i) => !!i.dismissedAtUtc)),
  })),
  withMethods((store, api = inject(SymbolDataIssuesApiService)) => {
    const load = rxMethod<void>(
      pipe(
        tap(() => patchState(store, { loading: true, error: null })),
        switchMap(() =>
          api.list(true).pipe(
            tapResponse({
              next: (issues) => patchState(store, { issues, loading: false }),
              error: () =>
                patchState(store, { loading: false, error: 'Failed to load symbol data issues.' }),
            }),
          ),
        ),
      ),
    );

    const change = rxMethod<{ id: number; dismiss: boolean }>(
      pipe(
        switchMap(({ id, dismiss }) =>
          (dismiss ? api.dismiss(id) : api.restore(id)).pipe(
            tapResponse({
              next: () => load(),
              error: () => patchState(store, { error: 'Could not update the issue.' }),
            }),
          ),
        ),
      ),
    );

    return {
      load,
      /** "Do not display again": hidden until the symbol recovers. */
      dismiss: (id: number): void => {
        change({ id, dismiss: true });
      },
      restore: (id: number): void => {
        change({ id, dismiss: false });
      },
      toggleShowDismissed: (): void => patchState(store, { showDismissed: !store.showDismissed() }),
    };
  }),
);
