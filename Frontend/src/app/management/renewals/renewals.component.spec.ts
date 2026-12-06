import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { printMoney, printTraffic, API_BASE_URL } from '../../@services';
import { RenewalReportRow } from './renewals.service';
import { RenewalsComponent } from './renewals.component';

describe('RenewalsComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<RenewalsComponent>;
  let component: RenewalsComponent;

  const bytes_in_gigabyte = 1024 ** 3;

  const rows: RenewalReportRow[] = [
    {
      id: 1,
      username: 'User2',
      connections: null,
      days: 100,
      trafficBytes: 25 * bytes_in_gigabyte,
      bandwidth: null,
      price: 500,
      created: '2026-12-02T17:30:00',
      createdTitle: '۱۴۰۵/۰۹/۱۱',
    },
    {
      id: 2,
      username: 'User3',
      connections: 1,
      days: null,
      trafficBytes: null,
      bandwidth: 40,
      price: null,
      created: '2026-12-01T10:00:00',
      createdTitle: '۱۴۰۵/۰۹/۱۰',
    },
  ];

  const flushList = (sort: string) => {
    http.expectOne(
      req => req.method === 'GET' && req.url === '/api/plan/renewals' && req.params.get('sort') === sort,
    ).flush({ code: 200, data: rows }, { status: 200, statusText: 'OK' });
  };

  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(RenewalsComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => http.verify());

  it('prints traffic in its largest unit, unlimited limits as ∞ and the Persian date (Docs/24 D8)', () => {
    fixture.detectChanges();
    flushList('created');
    fixture.detectChanges();

    expect(component.rows.length).toBe(2);
    expect(text()).toContain(printTraffic(25 * bytes_in_gigabyte));
    expect(text()).not.toContain(String(25 * bytes_in_gigabyte));
    expect(text()).toContain('∞');
    expect(text()).toContain(printMoney(500));
    expect(text()).toContain('۱۴۰۵/۰۹/۱۱');
    expect(text()).not.toContain('2026-12-02T17:30:00');

    // Docs/38 phase 3 (D6): the toolbar renders the canonical shapes —
    // the search input-group and the label-prepend sort select with real form-select chrome
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('c-input-group').length).toBe(2);
    const search = el.querySelector('c-input-group input.form-control') as HTMLInputElement;
    expect(search.getAttribute('placeholder')).toBe('جستجوی اکانت…');
    expect(el.querySelector('c-input-group .pointer svg')).not.toBeNull();
    expect(el.querySelector('select')?.classList.contains('form-select')).toBeTrue();
  });

  it('offers every sort key the server knows and reloads with the chosen one', () => {
    fixture.detectChanges();
    flushList('created');

    const options = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('select option'))
      .map(option => (option as HTMLOptionElement).value);

    expect(options).toEqual(['created', 'connections', 'days', 'traffic', 'bandwidth', 'price']);

    component.sort = 'bandwidth';
    component.reload();

    flushList('bandwidth');
  });

  it('wraps the table, spins in the header while loading, and shows the empty row only afterwards (Docs/38 phase 7)', () => {
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    expect(el.textContent).not.toContain('تمدیدی یافت نشد.');

    flushList('created');
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.querySelector('div.renewals-table table')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    component.reload();
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    http.expectOne(
      req => req.method === 'GET' && req.url === '/api/plan/renewals' && req.params.get('sort') === 'created',
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.textContent).toContain('تمدیدی یافت نشد.');
  });
});
