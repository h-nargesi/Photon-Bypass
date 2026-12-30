import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import {
  BalanceDirection,
  BalanceStatus,
  PagedResult,
  WalletTransaction,
} from '../../@models';
import { API_BASE_URL } from '../../@services';
import { WalletComponent } from './wallet.component';

describe('WalletComponent (Docs/51 finance phase 2)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<WalletComponent>;
  let component: WalletComponent;

  // the deep link of the user card (IDEAS 5 D7): /wallet?target=username
  const route = { snapshot: { queryParamMap: convertToParamMap({}) } };

  const history: PagedResult<WalletTransaction> = {
    page: 1,
    pageSize: 20,
    totalCount: 1,
    totalPages: 1,
    items: [
      {
        id: 11,
        amount: 5,
        direction: BalanceDirection.Credit,
        status: BalanceStatus.Completed,
        description: 'واریز بانکی',
        actor: 'boss',
        eventTime: 1700000000000,
        eventTimeTitle: '۱۴۰۲/۰۸/۰۱',
      },
    ],
  };

  const flushHistory = (target?: string, page: string = '1') => {
    const request = http.expectOne(
      req => req.method === 'GET' && req.url === '/api/wallet/history',
    );
    expect(request.request.params.get('target')).toBe(target ?? null);
    expect(request.request.params.get('page')).toBe(page);
    request.flush(
      { code: 200, data: history },
      { status: 200, statusText: 'OK' },
    );
  };

  beforeEach(() => {
    localStorage.clear();
    route.snapshot.queryParamMap = convertToParamMap({});
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        provideRouter([]),
        { provide: API_BASE_URL, useValue: '/api' },
        { provide: ActivatedRoute, useValue: route },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(WalletComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('loads the own wallet history on start', () => {
    fixture.detectChanges();

    // Docs/38 phase 8: the history title is a card header with the in-flight spinner;
    // the credit forms stay a body grid and carry no input-group
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    flushHistory();
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();

    expect(component.rows.length).toBe(1);
    expect(component.statusTitle(history.items[0])).toBe('انجام‌شده');
    expect(component.directionTitle(history.items[0])).toBe('واریز');

    // Docs/38 phase 3: pattern C — a form-label above each field, no
    // label-prepend input-groups
    expect(el.querySelector('label[for="walletTarget"]')?.classList.contains('form-label')).toBeTrue();
    expect(el.querySelectorAll('c-input-group').length).toBe(0);
  });

  it('a ?target= query string pre-selects the user for the first history read (IDEAS 5)', () => {
    route.snapshot.queryParamMap = convertToParamMap({ target: 'someone' });
    fixture.detectChanges();

    flushHistory('someone');

    expect(component.target).toBe('someone');
  });

  it('a purchase revoked by the debt cascade renders its rejected label (Docs/15 review phase)', () => {
    fixture.detectChanges();
    flushHistory();

    const rejected: WalletTransaction = {
      ...history.items[0],
      direction: BalanceDirection.Debit,
      status: BalanceStatus.Rejected,
    };

    expect(component.statusTitle(rejected)).toBe('باطل‌شده (بدهی)');
    expect(component.directionTitle(rejected)).toBe('کسر');
  });

  it('a target switch asks the server for that account', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.applyTarget();

    flushHistory('someone');
  });

  it('deposit refuses incomplete input before any request', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.deposit_amount = 0;
    component.evidence_text = '';
    component.submitDeposit();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/billing/admin-deposit',
    );
  });

  it('deposit refuses a missing evidence before any request (Docs/51 1.3)', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.deposit_amount = 5_000;
    component.evidence_file = undefined;
    component.evidence_text = '';
    component.submitDeposit();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/billing/admin-deposit',
    );
  });

  it('deposit posts the amount with the evidence and refreshes the history', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.deposit_amount = 5_000;
    component.evidence_text = '  رسید ۱۲۳۴  ';
    component.submitDeposit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/billing/admin-deposit',
    );
    expect(request.request.body instanceof FormData).toBeTrue();
    expect(request.request.body.get('target')).toBe('someone');
    expect(request.request.body.get('amount')).toBe('5000');
    expect(request.request.body.get('text')).toBe('رسید ۱۲۳۴');
    request.flush(
      { code: 200, message: 'ثبت شد' },
      { status: 200, statusText: 'OK' },
    );

    flushHistory('someone');
    expect(component.evidence_text).toBe('');
    expect(component.deposit_amount).toBeUndefined();
  });

  it('gift posts the credit without evidence and refreshes the history', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.gift_amount = 3_000;
    component.submitGift();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/billing/gift',
    );
    expect(request.request.body).toEqual({ target: 'someone', amount: 3000 });
    request.flush(
      { code: 200, message: 'ثبت شد' },
      { status: 200, statusText: 'OK' },
    );

    flushHistory('someone');
    expect(component.gift_amount).toBeUndefined();
  });
});
