import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { NotificationApiService } from './notification-api.service';

describe('NotificationApiService swing alert test', () => {
  let api: NotificationApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(NotificationApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('posts to the admin swing-alert-test endpoint and returns its result', () => {
    let result: { success: boolean; message?: string } | undefined;
    api.sendSwingAlertTest().subscribe((r) => (result = r));

    const req = http.expectOne('/api/notification/swing-alert-test');
    expect(req.request.method).toBe('POST');
    req.flush({ success: true, message: '3 sample Swing alert emails sent (TEST.TO).' });

    expect(result?.success).toBe(true);
  });

  it('posts to the admin Trading Decisions alert test endpoint', () => {
    let result: { success: boolean; recipientCount?: number } | undefined;
    api.sendTradingDecisionAlertTest().subscribe((r) => (result = r));

    const req = http.expectOne('/api/notification/trading-decision-alert-test');
    expect(req.request.method).toBe('POST');
    req.flush({ success: true, recipientCount: 2 });

    expect(result).toEqual({ success: true, recipientCount: 2 });
  });
});
