import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { HttpRequest } from '@angular/common/http';
import { BalanceStatus, ReceiptFilter } from '../../@models';
import { API_BASE_URL } from '../../@services';
import { ReceiptsService } from './receipts.service';

describe('ReceiptsService (Docs/15 review phase)', () => {
  let service: ReceiptsService;
  let http: HttpTestingController;

  const isCall = (method: string, url: string) => (request: HttpRequest<unknown>) =>
    request.method === method && request.url === url;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });

    service = TestBed.inject(ReceiptsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('asks the queue for the review state (or all) and the page', () => {
    service.receipts(ReceiptFilter.Failed, 3).subscribe();

    const request = http.expectOne(isCall('GET', '/api/billing/receipts'));
    expect(request.request.params.get('status')).toBe(String(BalanceStatus.Failed));
    expect(request.request.params.get('page')).toBe('3');
    request.flush({ code: 200, data: { page: 3 } }, { status: 200, statusText: 'OK' });

    service.receipts(ReceiptFilter.All, 1).subscribe();

    const all = http.expectOne(isCall('GET', '/api/billing/receipts'));
    expect(all.request.params.get('status')).toBe('all');
    all.flush({ code: 200, data: {} }, { status: 200, statusText: 'OK' });
  });

  it('downloads the image with the auth-carrying client', () => {
    const blob = new Blob(['jpeg']);
    let result: Blob | null | undefined;

    service.image(1001).subscribe((value) => (result = value));

    const request = http.expectOne(isCall('GET', '/api/billing/receipt-image'));
    expect(request.request.params.get('code')).toBe('1001');
    expect(request.request.responseType).toBe('blob');
    request.flush(blob, { status: 200, statusText: 'OK' });

    expect(result).toBe(blob);
  });

  it('resolves a failed image download to null instead of an error', () => {
    let result: Blob | null | undefined;
    let emitted = false;

    service.image(1002).subscribe((value) => {
      result = value;
      emitted = true;
    });

    http
      .expectOne(isCall('GET', '/api/billing/receipt-image'))
      .flush(new Blob([]), { status: 400, statusText: 'Bad Request' });

    expect(emitted).toBeTrue();
    expect(result).toBeNull();
  });

  it('posts the receipt code and requires a reason on both rejection paths', () => {
    service.approve(7).subscribe();
    const approve = http.expectOne(isCall('POST', '/api/billing/approve-receipt'));
    expect(approve.request.body).toEqual({ code: 7 });
    approve.flush({ code: 200 }, { status: 200, statusText: 'OK' });

    service.reject(8, 'Wrong reference').subscribe();
    const reject = http.expectOne(isCall('POST', '/api/billing/reject-receipt'));
    expect(reject.request.body).toEqual({ code: 8, reason: 'Wrong reference' });
    reject.flush({ code: 200 }, { status: 200, statusText: 'OK' });

    service.rejectApproved(9, 'Credit reversed').subscribe();
    const reversal = http.expectOne(isCall('POST', '/api/billing/reject-approved'));
    expect(reversal.request.body).toEqual({ code: 9, reason: 'Credit reversed' });
    reversal.flush({ code: 200 }, { status: 200, statusText: 'OK' });
  });
});
