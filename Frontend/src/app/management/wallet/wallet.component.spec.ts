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

describe('WalletComponent (Docs/20 phase 6)', () => {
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
        description: 'اصلاح دستی',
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
    // the adjust form stays a body grid and still has no input-group
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    flushHistory();
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();

    expect(component.rows.length).toBe(1);
    expect(component.statusTitle(history.items[0])).toBe('انجام‌شده');
    expect(component.directionTitle(history.items[0])).toBe('واریز');

    // Docs/38 phase 3: the adjust form is pattern C — a form-label above
    // each field, a real form-select, no label-prepend input-groups
    expect(el.querySelector('label[for="walletTarget"]')?.classList.contains('form-label')).toBeTrue();
    expect(el.querySelector('#walletDirection')?.classList.contains('form-select')).toBeTrue();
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

  it('adjust refuses incomplete input before any request', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.amount = 0;
    component.description = '';
    component.submitAdjust();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/wallet/adjust',
    );
  });

  it('adjust posts the transparent transaction (D5) and refreshes the history', () => {
    fixture.detectChanges();
    flushHistory();

    component.target = 'someone';
    component.direction = BalanceDirection.Debit;
    component.amount = 3;
    component.description = '  تصحیح اشتباه  ';
    component.submitAdjust();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/wallet/adjust',
    );
    expect(request.request.body).toEqual({
      target: 'someone',
      direction: BalanceDirection.Debit,
      amount: 3,
      description: 'تصحیح اشتباه',
    });
    request.flush(
      { code: 200, message: 'ثبت شد' },
      { status: 200, statusText: 'OK' },
    );

    flushHistory('someone');
    expect(component.description).toBe('');
  });
});
