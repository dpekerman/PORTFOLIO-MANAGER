import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  CreateTradingDecisionPlanRequest,
  SeedTradingDecisionPlansResult,
  TradingDecisionPlan,
  TradingDecisionsResponse,
  RebuildTradingDecisionTechnicalEvidenceResult,
  ReplaceTradingDecisionPlanRequest,
  UpdateTradingDecisionPlanRequest,
} from '../models/portfolio.models';

const BASE = '/api/trading-decisions';

@Injectable({ providedIn: 'root' })
export class TradingDecisionsApiService {
  private readonly http = inject(HttpClient);

  get(): Observable<TradingDecisionsResponse> {
    return this.http.get<TradingDecisionsResponse>(BASE);
  }

  refreshQuotes(): Observable<TradingDecisionsResponse> {
    return this.http.post<TradingDecisionsResponse>(`${BASE}/refresh-quotes`, {});
  }

  rebuildTechnicalEvidence(): Observable<RebuildTradingDecisionTechnicalEvidenceResult> {
    return this.http.post<RebuildTradingDecisionTechnicalEvidenceResult>(
      `${BASE}/rebuild-technical-evidence`,
      {},
    );
  }

  ensureTechnicalEvidence(
    symbol: string,
  ): Observable<RebuildTradingDecisionTechnicalEvidenceResult> {
    return this.http.post<RebuildTradingDecisionTechnicalEvidenceResult>(
      `${BASE}/technical-evidence/${encodeURIComponent(symbol)}`,
      {},
    );
  }

  hide(rowKey: string): Observable<void> {
    return this.http.post<void>(`${BASE}/hide`, { rowKey });
  }

  getManualPlans(includeArchived = false): Observable<TradingDecisionPlan[]> {
    return this.http.get<TradingDecisionPlan[]>(`${BASE}/manual-plans`, {
      params: { includeArchived: includeArchived.toString() },
    });
  }

  createManualPlan(request: CreateTradingDecisionPlanRequest): Observable<TradingDecisionPlan> {
    return this.http.post<TradingDecisionPlan>(`${BASE}/manual-plans`, request);
  }

  updateManualPlan(
    id: number,
    request: UpdateTradingDecisionPlanRequest,
  ): Observable<TradingDecisionPlan> {
    return this.http.put<TradingDecisionPlan>(`${BASE}/manual-plans/${id}`, request);
  }

  replaceManualPlan(
    id: number,
    request: ReplaceTradingDecisionPlanRequest,
  ): Observable<TradingDecisionPlan> {
    return this.http.post<TradingDecisionPlan>(
      `${BASE}/manual-plans/${id}/replace`,
      request,
    );
  }

  archiveManualPlan(id: number, rowVersion: string, reason: string): Observable<void> {
    return this.http.post<void>(`${BASE}/manual-plans/${id}/archive`, { rowVersion, reason });
  }

  restoreManualPlan(id: number, rowVersion: string): Observable<TradingDecisionPlan> {
    return this.http.post<TradingDecisionPlan>(`${BASE}/manual-plans/${id}/restore`, { rowVersion });
  }

  reconcileApprovedPlans(): Observable<SeedTradingDecisionPlansResult> {
    return this.http.post<SeedTradingDecisionPlansResult>(
      `${BASE}/manual-plans/reconcile-approved`,
      {},
    );
  }
}
