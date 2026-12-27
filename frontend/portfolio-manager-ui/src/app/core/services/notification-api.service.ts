import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface NotificationRecipients {
  emails: string[];
}

export interface TestEmailResult {
  success: boolean;
  message?: string;
  error?: string;
}

export interface ScanNowResult {
  triggered: boolean;
  confirmedSignals?: number;
  recipientCount?: number;
  message?: string;
  reason?: string;
}

export interface NotificationStatus {
  trackedSignals: number;
  recipientCount: number;
  recipients: string[];
}

@Injectable({ providedIn: 'root' })
export class NotificationApiService {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/notification';

  getRecipients(): Observable<NotificationRecipients> {
    return this.http.get<NotificationRecipients>(`${this.base}/recipients`);
  }

  updateRecipients(emails: string[]): Observable<NotificationRecipients> {
    return this.http.put<NotificationRecipients>(`${this.base}/recipients`, { emails });
  }

  sendTestEmail(toEmail: string): Observable<TestEmailResult> {
    return this.http.post<TestEmailResult>(`${this.base}/send-test`, { toEmail });
  }

  sendAutomationTestEmail(): Observable<TestEmailResult & { recipientCount?: number }> {
    return this.http.post<TestEmailResult & { recipientCount?: number }>(
      `${this.base}/send-automation-test`,
      {},
    );
  }

  sendScoreAlertTest(): Observable<TestEmailResult> {
    return this.http.post<TestEmailResult>(`${this.base}/score-alert-test`, {});
  }

  /** Sample Swing STOP / TARGET / EOD-reminder emails (ticker TEST.TO) to the registered recipients. */
  sendSwingAlertTest(): Observable<TestEmailResult> {
    return this.http.post<TestEmailResult>(`${this.base}/swing-alert-test`, {});
  }

  sendTradingDecisionAlertTest(): Observable<TestEmailResult & { recipientCount?: number }> {
    return this.http.post<TestEmailResult & { recipientCount?: number }>(
      `${this.base}/trading-decision-alert-test`,
      {},
    );
  }

  scanAndNotifyNow(): Observable<ScanNowResult> {
    return this.http.post<ScanNowResult>(`${this.base}/scan-now`, {});
  }

  getStatus(): Observable<NotificationStatus> {
    return this.http.get<NotificationStatus>(`${this.base}/status`);
  }

  sendScoreAlert(
    threshold: number,
    symbols: string[],
  ): Observable<{ sent: boolean; symbols: string[]; reason?: string }> {
    return this.http.post<{ sent: boolean; symbols: string[]; reason?: string }>(
      `${this.base}/score-alert`,
      { threshold, symbols },
    );
  }
}
