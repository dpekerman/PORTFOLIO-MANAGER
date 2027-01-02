import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SymbolDataIssue } from '../models/portfolio.models';

const BASE = '/api/symbol-data-issues';

/** Per-symbol market-data problems logged by automation. HTTP only, no state. */
@Injectable({ providedIn: 'root' })
export class SymbolDataIssuesApiService {
  private readonly http = inject(HttpClient);

  list(includeDismissed: boolean): Observable<SymbolDataIssue[]> {
    const params = new HttpParams().set('includeDismissed', includeDismissed);
    return this.http.get<SymbolDataIssue[]>(BASE, { params });
  }

  dismiss(id: number): Observable<void> {
    return this.http.post<void>(`${BASE}/${id}/dismiss`, {});
  }

  restore(id: number): Observable<void> {
    return this.http.post<void>(`${BASE}/${id}/restore`, {});
  }
}
