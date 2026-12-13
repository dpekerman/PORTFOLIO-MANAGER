import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Performance, PerformanceQuery } from '../models/analytics.models';

/** Realized / unrealized performance. HTTP only, no state; every figure is computed by the backend. */
@Injectable({ providedIn: 'root' })
export class PerformanceAnalyticsApiService {
  private readonly http = inject(HttpClient);

  getPerformance(q: PerformanceQuery): Observable<Performance> {
    let params = new HttpParams().set('view', q.view).set('role', q.role);
    const optional: Record<string, string | null> = {
      source: q.source,
      ticker: q.ticker,
      account: q.account,
      currency: q.currency,
      from: q.from,
      to: q.to,
      asOf: q.asOf,
    };
    for (const [key, value] of Object.entries(optional)) if (value) params = params.set(key, value);
    return this.http.get<Performance>('/api/analytics/performance', { params });
  }
}
