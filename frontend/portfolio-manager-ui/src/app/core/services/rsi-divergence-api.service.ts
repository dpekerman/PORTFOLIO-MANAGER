import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { RsiDivergenceEvidenceResponse, RsiDivergenceRunStatus } from '../models/rsi-divergence.models';

/** RSI divergence evidence endpoint. HTTP only, no state. Read-only: the backend never calls a market-data provider for it. */
@Injectable({ providedIn: 'root' })
export class RsiDivergenceApiService {
  private readonly http = inject(HttpClient);

  getStatus(): Observable<RsiDivergenceRunStatus> {
    return this.http.get<RsiDivergenceRunStatus>('/api/rsi-divergence/status');
  }

  getEvidence(symbols: readonly string[]): Observable<RsiDivergenceEvidenceResponse> {
    return this.http.get<RsiDivergenceEvidenceResponse>('/api/rsi-divergence/evidence', {
      params: new HttpParams().set('symbols', symbols.join(',')),
    });
  }
}
