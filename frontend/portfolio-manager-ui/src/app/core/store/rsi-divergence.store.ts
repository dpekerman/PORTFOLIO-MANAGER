import { computed, inject } from '@angular/core';
import { tapResponse } from '@ngrx/operators';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { filter, pipe, switchMap, tap } from 'rxjs';
import { RsiDivergenceEvidence, RsiDivergenceRunStatus } from '../models/rsi-divergence.models';
import { RsiDivergenceApiService } from '../services/rsi-divergence-api.service';
import { setError, setLoaded, setLoading, withRequestStatus } from './features/request-status.feature';

interface RsiDivergenceState {
  /** The backend reports the feature on (RsiDivergence:PublishEnabled). False hides every divergence element. */
  enabled: boolean;
  /** At least one response (or failure) has been seen, so a disabled backend is not asked again. */
  checked: boolean;
  items: Record<string, RsiDivergenceEvidence>;
  generatedAtUtc: string | null;
  /** The last post-settle pass (Automation tab). Null until loaded. */
  runStatus: RsiDivergenceRunStatus | null;
}

/**
 * The one authoritative RSI divergence evidence source for Watchlist, Portfolio and Trading Opportunities. It only reads what the
 * backend returns (stored Technical Events plus cached evaluation); no divergence is ever computed in the browser, and nothing here
 * is a recommendation. A backend with the feature off answers `enabled: false` once and is not asked again.
 */
export const RsiDivergenceStore = signalStore(
  { providedIn: 'root' },
  withState<RsiDivergenceState>({ enabled: false, checked: false, items: {}, generatedAtUtc: null, runStatus: null }),
  withRequestStatus(),
  withComputed(({ items }) => ({
    count: computed(() => Object.keys(items()).length),
  })),
  withMethods((store, api = inject(RsiDivergenceApiService)) => {
    const load = rxMethod<string[]>(
      pipe(
        filter((symbols) => symbols.length > 0),
        tap(() => patchState(store, setLoading())),
        switchMap((symbols) =>
          api.getEvidence(symbols).pipe(
            tapResponse({
              next: (response) => {
                const valid = !!response && typeof response === 'object' && !Array.isArray(response);
                const items = valid && response.enabled ? response.items ?? [] : [];
                patchState(
                  store,
                  (s) => ({
                    enabled: valid && response.enabled === true,
                    checked: true,
                    generatedAtUtc: valid ? response.generatedAtUtc : null,
                    items: valid && response.enabled
                      ? { ...s.items, ...Object.fromEntries(items.map((i) => [i.symbol.toUpperCase(), i])) }
                      : {},
                  }),
                  setLoaded(),
                );
              },
              error: () => patchState(store, { checked: true, enabled: false }, setError('RSI divergence evidence could not be loaded')),
            }),
          ),
        ),
      ),
    );

    let lastKey = '';
    return {
      load,
      /** Reads the last post-settle pass for the Automation tab. A failure leaves the previous value; the card then shows nothing. */
      loadStatus(): void {
        api.getStatus().subscribe({
          next: (runStatus) => patchState(store, { runStatus: runStatus && typeof runStatus === 'object' ? runStatus : null }),
          error: () => patchState(store, { runStatus: null }),
        });
      },
      /** Loads evidence for these symbols unless the backend already said the feature is off or the same set was just requested. */
      ensure(symbols: readonly string[]): void {
        if (store.checked() && !store.enabled()) return;
        const unique = [...new Set(symbols.map((s) => s.trim().toUpperCase()).filter((s) => s.length > 0))].sort();
        const key = unique.join(',');
        if (unique.length === 0 || key === lastKey) return;
        lastKey = key;
        load(unique);
      },
      evidenceFor(symbol: string): RsiDivergenceEvidence | null {
        return store.enabled() ? (store.items()[symbol.toUpperCase()] ?? null) : null;
      },
    };
  }),
);
