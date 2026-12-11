import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { provideRouter } from '@angular/router';
import { PageEvent } from '@angular/material/paginator';
import { EventCategory, HistoryRecord, PagedResult } from '../@models';
import { UserService } from '../@services';
import { API_BASE_URL } from '../@services/api-services/models/app-base-path';
import { HistoryComponent } from './history.component';

describe('HistoryComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<HistoryComponent>;
  let component: HistoryComponent;
  let user_service: UserService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        provideRouter([]),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    user_service = TestBed.inject(UserService);
    fixture = TestBed.createComponent(HistoryComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  function flushHistory(target?: string) {
    const request = http.expectOne(req => req.url === '/api/account/history');
    expect(request.request.params.get('target')).toBe(target ?? null);
    request.flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    return request;
  }

  function flushAllHistory(page = 1, search?: string) {
    const request = http.expectOne(req => req.url === '/api/account/history/all');
    expect(request.request.params.get('page')).toBe(String(page));
    expect(request.request.params.get('search')).toBe(search ?? null);
    request.flush(
      { code: 200, data: pagedResult(page, search) },
      { status: 200, statusText: 'OK' },
    );
    return request;
  }

  function pagedResult(page = 1, search?: string): PagedResult<HistoryRecord> {
    return {
      page,
      pageSize: 20,
      totalCount: search ? 0 : 2,
      totalPages: search ? 0 : 1,
      items: search ? [] : [historyRow(2, 'InactiveUser7'), historyRow(1, 'User2')],
    };
  }

  function historyRow(id: number, target: string, issuer?: string): HistoryRecord {
    return {
      id,
      target,
      issuer,
      eventTime: 0,
      eventTimeTitle: '۱۴۰۵/۰۹/۱۸',
      title: 'مالی',
      category: EventCategory.Transaction,
      type: 2,
      description: 'رسید ثبت شد.',
      value: 'مقدار',
    };
  }

  const user_payload = {
    username: 'main',
    fullname: 'Main',
    email: 'm@t.l',
    balance: 0,
    targetArea: {
      main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
      sub1: { username: 'sub1', fullname: 'Sub', email: 's@t.l' },
    },
  };

  /// Mounts the component and lets ngOnInit resolve the identity (Docs/43:
  /// the endpoint choice waits for get-user) before the first data request.
  async function mountUser(admin = false) {
    fixture.detectChanges();

    const promise = user_service.user();
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: { ...user_payload, isAdmin: admin },
      },
      { status: 200, statusText: 'OK' },
    );
    await promise;
    await fixture.whenStable();
  }

  /// Flushes the on-behalf accounts request a target switch fires.
  function flushTargetAccounts() {
    http.expectOne((req) => req.url === '/api/vpn/accounts').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
  }

  it('renders the numeric category enum as its Persian label', () => {
    const record = (category: EventCategory): HistoryRecord =>
      ({ category }) as HistoryRecord;

    expect(component.categoryTitle(record(EventCategory.Security))).toBe('امنیت');
    expect(component.categoryTitle(record(EventCategory.Transaction))).toBe('تراکنش');
    expect(component.categoryTitle(record(EventCategory.Renewal))).toBe('تمدید');
    expect(component.categoryTitle(record(EventCategory.Action))).toBe('عملیات');
  });

  it('renders a null issuer as the system label and a known one as itself', () => {
    expect(component.issuerTitle(historyRow(1, 'User2'))).toBe('سیستم');
    expect(component.issuerTitle(historyRow(2, 'User2', 'main'))).toBe('main');
  });

  it('loads history without date filters by default', async () => {
    await mountUser();

    // Docs/38 phase 8: dates and the text filter sit in the header; the paginator
    // is alone in the body, with no Material form-field and no elevation
    const el = fixture.nativeElement as HTMLElement;
    const header = el.querySelector('c-card-header');
    expect(header).not.toBeNull();
    expect(header!.querySelectorAll('c-input-group').length).toBe(3);
    // the paginator's own page-size select is a mat-form-field; the text filter is not
    expect(el.querySelector('mat-form-field:not(.mat-mdc-paginator-page-size-select)')).toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();
    expect(el.querySelector('c-card-body mat-paginator')).not.toBeNull();

    // no picked target (and no stored one): the request carries no target
    const request = flushHistory();
    expect(request.request.params.keys()).toEqual([]);
    await fixture.whenStable();

    expect(component.dataSource).toBeDefined();
    expect(component.allMode).toBeFalse();
    // the user mode shows the issuer column, not the per-row target (Docs/43 D3)
    expect(component.displayedColumns).not.toContain('target');
    expect(component.displayedColumns).toContain('issuer');
    expect(component.displayedColumns).toContain('description');
  });

  it('renders the per-target rows in the received order (the server answers newest first)', async () => {
    await mountUser();

    const request = http.expectOne(req => req.url === '/api/account/history');
    request.flush(
      { code: 200, data: [historyRow(3, 'User2'), historyRow(1, 'User2')] },
      { status: 200, statusText: 'OK' },
    );
    await fixture.whenStable();

    // the component never reorders: the newest-first server order reaches the table
    expect(component.dataSource!.data.map(row => row.id)).toEqual([3, 1]);
  });

  it('sends from/to filters as epoch milliseconds with end-of-day bound', async () => {
    await mountUser();
    flushHistory();
    await fixture.whenStable();

    component.fromDate = new Date(2026, 0, 10);
    component.toDate = new Date(2026, 0, 12);
    component.loadWithFilter();

    const request = http.expectOne(req => req.url === '/api/account/history');
    expect(request.request.params.get('from')).toBe(
      String(new Date(2026, 0, 10).getTime()),
    );
    expect(request.request.params.get('to')).toBe(
      String(new Date(2026, 0, 12, 23, 59, 59, 999).getTime()),
    );

    request.flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
  });

  it('passes the active target as query parameter', async () => {
    const promise = user_service.user();
    http.expectOne('/api/account/get-user').flush(
      { code: 200, data: user_payload },
      { status: 200, statusText: 'OK' },
    );
    await promise;

    user_service.setTraget('sub1');

    fixture.detectChanges();
    await fixture.whenStable();
    const request = http.expectOne(req => req.url === '/api/account/history');
    expect(request.request.params.get('target')).toBe('sub1');

    request.flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    flushTargetAccounts();
    await fixture.whenStable();
  });

  it('an admin without another target loads the all-records listing', async () => {
    await mountUser(true);

    const request = flushAllHistory(1);
    expect(request.request.params.keys()).toEqual(['page']);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.allMode).toBeTrue();
    expect(component.paged?.totalCount).toBe(2);
    expect(component.paged?.items[0].target).toBe('InactiveUser7');

    // Docs/43 D3: the admin table carries the per-row target column too
    expect(component.displayedColumns).toContain('target');
    expect(component.displayedColumns).toContain('issuer');
    expect(component.displayedColumns).toContain('description');

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('InactiveUser7');
    // a null issuer renders as the system label, the description as a column
    expect(el.textContent).toContain('سیستم');
    expect(el.textContent).toContain('رسید ثبت شد.');
  });

  it('an admin paging asks the server for the next page', async () => {
    await mountUser(true);
    flushAllHistory(1);
    await fixture.whenStable();

    component.onPage({ pageIndex: 1, pageSize: 20, length: 40 } as PageEvent);

    flushAllHistory(2);
    await fixture.whenStable();

    expect(component.page).toBe(2);
  });

  it('the admin text search becomes a debounced server search', async () => {
    await mountUser(true);
    flushAllHistory(1);
    await fixture.whenStable();

    // keyup passes the input event (the search icon passes the input itself)
    component.applyFilter({ target: { value: 'ویژه' } } as unknown as Event);

    await new Promise((resolve) => setTimeout(resolve, 400));

    flushAllHistory(1, 'ویژه');
    await fixture.whenStable();
  });

  it('an admin with a picked target falls back to the per-target listing', async () => {
    await mountUser(true);
    flushAllHistory(1);
    await fixture.whenStable();

    user_service.setTraget('sub1');
    flushHistory('sub1');
    flushTargetAccounts();
    await fixture.whenStable();

    expect(component.allMode).toBeFalse();
    expect(component.paged).toBeUndefined();
    expect(component.dataSource).toBeDefined();
  });
});
