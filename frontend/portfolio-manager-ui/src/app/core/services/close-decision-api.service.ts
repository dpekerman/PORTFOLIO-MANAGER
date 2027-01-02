import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CloseDecisionEffectiveness, CloseDecisionQuery } from '../models/portfolio.models';

const BASE = '/api/close-decisions';

/** Post-close effectiveness of closing transactions. HTTP only, no state. */
@Injectable({ providedIn: 'root' })
export class CloseDecisionApiService {
  private readonly http = inject(HttpClient);

  getEffectiveness(q: CloseDecisionQuery): Observable<CloseDecisionEffectiveness> {
    let params = new HttpParams().set('role', q.role).set('period', q.period).set('groupBy', q.groupBy);
    if (q.toDate) params = params.set('toDate', q.toDate);
    if (q.period === 'Custom' && q.customDate) params = params.set('customDate', q.customDate);
    if (q.closedFrom) params = params.set('closedFrom', q.closedFrom);
    if (q.closedTo) params = params.set('closedTo', q.closedTo);
    return this.http.get<CloseDecisionEffectiveness>(`${BASE}/effectiveness`, { params });
  }
}
