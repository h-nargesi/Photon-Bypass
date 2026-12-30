import { provideHttpClient } from '@angular/common/http';
import { HttpRequest } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { Router, provideRouter } from '@angular/router';
import { throwError } from 'rxjs';
import { PanelUserType, PanelUserStatus, VpnAccountStatus, PagedResult, UserRow } from '../../@models';
import { API_BASE_URL, UserService, accountStatusColor, accountStatusTitle } from '../../@services';
import { MenuItem } from './menu-item';
import { UserDetailModalComponent } from './user-detail-modal.component';
import { UsersComponent } from './users.component';
import { UsersService } from './users.service';

@Component({ template: '' })
class DummyComponent {}

describe('UsersComponent (Docs/20 phase 6)', () => {
  let http: HttpTestingController;
  let router: Router;
  let user_service: UserService;
  let fixture: ComponentFixture<UsersComponent>;
  let component: UsersComponent;

  const page: PagedResult<UserRow> = {
    page: 1,
    pageSize: 20,
    totalCount: 2,
    totalPages: 1,
    items: [
      {
        username: 'sub1',
        name: 'Sub',
        surname: 'One',
        email: 's1@t.l',
        mobile: '+989120000001',
        type: PanelUserType.Dependent,
        accountPrefix: 'sub1',
        canRenew: false,
        canCreateAccount: false,
        status: PanelUserStatus.Active,
        owner: 'main',
        created: 1700000000000,
        createdTitle: '۱۴۰۲/۰۸/۰۱',
        accounts: [
          {
            id: 51,
            username: 'sub1',
            realmId: 1,
            realmName: 'R1',
            status: VpnAccountStatus.Active,
            created: 1700000000000,
            hasPlan: true,
            simultaneousUser: 2,
            expirationDate: 1893456000000,
            // bytes on the wire (Docs/24 D8) — the row prints the largest unit
            trafficLeft: 25 * 1024 ** 3,
            trafficLimit: 30 * 1024 ** 3,
            trafficUsed: 5 * 1024 ** 3,
            timeLimitInDays: 120,
          },
        ],
      },
      {
        username: 'sub2',
        name: 'Sub',
        surname: 'Two',
        email: 's2@t.l',
        type: PanelUserType.Dependent,
        accountPrefix: null,
        canRenew: false,
        canCreateAccount: false,
        status: PanelUserStatus.Deactivated,
        created: 1700000000000,
        createdTitle: '۱۴۰۲/۰۸/۰۱',
        accounts: [
          {
            id: 61,
            username: 'sub2',
            realmId: 1,
            realmName: 'R1',
            status: VpnAccountStatus.Deactivated,
            created: 1700000000000,
          },
        ],
      },
    ],
  };

  const primeUser = (admin: boolean) => {
    const promise = user_service.user();
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'm@t.l',
          balance: 0,
          type: admin ? 4 : 3,
          canRenew: true,
          canCreateAccount: true,
          isManager: true,
          isAdmin: admin,
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub1: { username: 'sub1', fullname: 'Sub One', email: 's1@t.l' },
          },
        },
      },
      { status: 200, statusText: 'OK' },
    );
    return promise;
  };

  const flushList = (search?: string) => {
    const match = (req: HttpRequest<any>) =>
      req.method === 'GET' && req.url === '/api/user/list';
    const request = http.expectOne(match);
    expect(request.request.params.get('page')).toBe('1');
    expect(request.request.params.get('search')).toBe(search ?? null);
    request.flush(
      { code: 200, data: page },
      { status: 200, statusText: 'OK' },
    );
  };

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        provideRouter([
          { path: 'dashboard', component: DummyComponent },
        ]),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    user_service = TestBed.inject(UserService);
    fixture = TestBed.createComponent(UsersComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('loads the paged list and hides admin columns for a manager', async () => {
    await primeUser(false);

    fixture.detectChanges();
    flushList();

    expect(component.rows.length).toBe(2);
    expect(component.total).toBe(2);
    expect(component.isAdmin).toBeFalse();
    // a manager's list is all dependents — the ladder column is admin-only
    expect(component.displayedColumns).not.toContain('type');
    expect(component.displayedColumns).not.toContain('owner');
  });

  it('the list card uses a CoreUI header and drops the Material elevation (Docs/38 phase 8)', async () => {
    await primeUser(false);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const header = el.querySelector('c-card-header');
    expect(header).not.toBeNull();
    expect(header!.querySelector('c-spinner')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    flushList();
    fixture.detectChanges();
    expect(header!.querySelector('c-spinner')).toBeNull();
  });

  it('drops the email column and keeps the balance column admin-only (IDEAS 5)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    // the email stays searchable server-side and shows in the card only
    expect(component.displayedColumns).not.toContain('email');
    expect(component.displayedColumns).not.toContain('balance');

    // the same list as the admin — a fresh session for the acting user
    user_service.reload();
    await primeUser(true);
    fixture.detectChanges();

    expect(component.isAdmin).toBeTrue();
    expect(component.displayedColumns).toContain('balance');
    expect(component.displayedColumns.indexOf('owner') + 1).toBe(component.displayedColumns.indexOf('balance'));
  });

  it('shows the type and owner columns for the admin', async () => {
    await primeUser(true);

    fixture.detectChanges();
    flushList();

    expect(component.isAdmin).toBeTrue();
    expect(component.displayedColumns).toContain('type');
    expect(component.displayedColumns).toContain('owner');
  });

  it('search sends the term to the server on page one', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.search = 'ali';
    component.applySearch();

    flushList('ali');
  });

  it('paging requests the next server page', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.onPage({ pageIndex: 2, pageSize: 20, length: 41 } as never);

    const request = http.expectOne(
      req => req.method === 'GET' && req.url === '/api/user/list',
    );
    expect(request.request.params.get('page')).toBe('3');
    request.flush(
      { code: 200, data: { ...page, page: 3, items: [] } },
      { status: 200, statusText: 'OK' },
    );
  });

  it('create posts the new subordinate with the initial password (manager: no type/owner)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('new@test.local');
    component.submitCreate();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    expect(request.request.body).toEqual({
      username: 'newuser',
      password: 'Passw0rd1',
      email: 'new@test.local',
      mobile: undefined,
      firstname: undefined,
      lastname: undefined,
    });
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    // success reloads the first page
    flushList();
    expect(component.create_visible).toBeFalse();
  });

  it('create for the admin carries the explicit type and owner', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    fixture.detectChanges();

    // Docs/38 phase 3: the admin block is pattern C — a form-label above
    // each field, a real form-select, and the conditional group field rendered
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('label[for="createUserType"]')?.classList.contains('form-label')).toBeTrue();
    expect(el.querySelector('#createUserType')?.classList.contains('form-select')).toBeTrue();
    expect(el.querySelector('label[for="createUserOwner"]')).not.toBeNull();
    expect(el.querySelector('#createUserGroup')).not.toBeNull();

    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('new@test.local');
    component.create_type = PanelUserType.Manager;
    component.create_owner = '  boss  ';
    http.expectOne(req => req.method === 'GET' && req.url === '/api/user-group/list')
      .flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    component.submitCreate();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    expect(request.request.body['type']).toBe(PanelUserType.Manager);
    expect(request.request.body['owner']).toBe('boss');
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('invalid create form never posts', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.submitCreate();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
  });

  // --- Docs/49: the silent-refusal fix of Archive/todo-done.md — «ویرایش و ثبت کاربر جدید انجام نمی‌شود» ---

  it('a non-conforming mobile refuses the submit with visible feedback and never posts (Docs/49 D2)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('new@test.local');
    component.create_form.controls['mobile'].setValue('12345');
    component.submitCreate();
    fixture.detectChanges();

    // the regression of the reported bug: the refusal now says why
    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    expect(component.create_submitted).toBeTrue();
    expect(fixture.nativeElement.textContent).toContain('شماره موبایل');

    // Docs/49 D7: the message is actually displayed — the input carries
    // is-invalid (the CSS precondition), not just the hidden element
    const mobile_input = fixture.nativeElement.querySelector(
      'input[formcontrolname="mobile"]',
    );
    expect(mobile_input?.classList).toContain('is-invalid');
  });

  it('the pair rule paints the email field when both contact fields are empty (Docs/49 D7)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.submitCreate();
    fixture.detectChanges();

    // email and mobile are both empty: the emailOrMobile error sits on the
    // email control — the field must show it, the input must paint red
    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    const email_input = fixture.nativeElement.querySelector(
      'input[formcontrolname="email"]',
    );
    expect(email_input?.classList).toContain('is-invalid');
    expect(fixture.nativeElement.textContent).toContain('ایمیل یا موبایل');
  });

  it('a Persian-digit mobile is normalized on submit and posts (Docs/49 D1)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('new@test.local');
    component.create_form.controls['mobile'].setValue('۰۹۱۲۳۴۵۶۷۸۹');
    component.submitCreate();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    expect(request.request.body['mobile']).toBe('09123456789');
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('a mobile-only create (no email) posts — the backend pair rule (Docs/49 D4)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('');
    component.create_form.controls['mobile'].setValue('09123456789');
    component.submitCreate();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    expect(request.request.body['email']).toBe('');
    expect(request.request.body['mobile']).toBe('09123456789');
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('a pipeline error resets busy — the page stays usable (Docs/49 D5)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.create_form.controls['username'].setValue('newuser');
    component.create_form.controls['password'].setValue('Passw0rd1');
    component.create_form.controls['email'].setValue('new@test.local');

    const service = TestBed.inject(UsersService);
    const create = spyOn(service, 'create').and.returnValue(
      throwError(() => new Error('message-handler chain failure')),
    );

    component.submitCreate();
    expect(component.busy).toBeFalse();

    // the very same button path works again on the next attempt
    create.and.callThrough();
    component.submitCreate();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/create',
    );
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('set-status posts the target and the new status then reloads', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    // sub2 is Deactivated (2) → the full toggle reactivates it (0)
    component.toggleActive(component.rows[1]);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-status',
    );
    expect(request.request.body).toEqual({
      target: 'sub2',
      status: PanelUserStatus.Active,
    });
    request.flush(
      { code: 200, message: 'فعال شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('toggleAccountVpn suspends one VPN account via set-account-status', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    // Docs/22 D12: per-account suspension — independent of the panel status
    component.toggleAccountVpn(component.rows[0].accounts[0]);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-account-status',
    );
    expect(request.request.body).toEqual({
      accountId: 51,
      status: VpnAccountStatus.Suspended,
    });
    request.flush(
      { code: 200, message: 'تعلیق شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('toggleAccountVpn is a no-op for a fully deactivated account', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.toggleAccountVpn(component.rows[1].accounts[0]);

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/set-account-status',
    );
  });

  it('a debt-blocked account shows the blocked badge and its toggle is a no-op (Docs/15 review phase)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    // the cascade alone clears Blocked (D4): settling the wallet debt, never the manual toggle
    const blocked = { ...component.rows[0].accounts[0], status: VpnAccountStatus.Blocked };
    component.toggleAccountVpn(blocked);

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/set-account-status',
    );

    expect(accountStatusTitle({ status: VpnAccountStatus.Blocked })).toBe('مسدود (بدهی)');
    expect(accountStatusColor({ status: VpnAccountStatus.Blocked })).toBe('dark');
    expect(accountStatusTitle({ status: VpnAccountStatus.Deactivated })).toBe('غیرفعال');

    // Docs/31 D2: the derived fifth state replaces «فعال» while the stored
    // status is still Active
    expect(accountStatusTitle({ status: VpnAccountStatus.Active, planExhausted: true })).toBe('اتمام پلن');
    expect(accountStatusColor({ status: VpnAccountStatus.Active, planExhausted: true })).toBe('warning');
    expect(accountStatusTitle({ status: VpnAccountStatus.Active, planExhausted: false })).toBe('فعال');

    // Docs/39 D8: the derived sixth state «شروع نشده» — a pending first-auth
    // activation wins over «اتمام پلن» while the stored status is Active
    expect(accountStatusTitle({ status: VpnAccountStatus.Active, activationPending: true })).toBe('شروع نشده');
    expect(accountStatusColor({ status: VpnAccountStatus.Active, activationPending: true })).toBe('info');
    expect(
      accountStatusTitle({ status: VpnAccountStatus.Active, activationPending: true, planExhausted: true }),
    ).toBe('شروع نشده');

    // IDEAS 5 D1: the toggle left the list row — one account line, no button
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('app-user-account-row')!;
    expect(row.querySelectorAll('button').length).toBe(0);
  });

  it('set-type posts the promoted ladder value of the selected row', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    // a manager promotes its own dependent — Customer/AccountCreator only
    component.openType(component.rows[1]);
    expect(component.new_type).toBe(PanelUserType.Customer);
    component.new_type = PanelUserType.AccountCreator;
    component.submitType();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-type',
    );
    expect(request.request.body).toEqual({ target: 'sub2', type: PanelUserType.AccountCreator });
    request.flush(
      { code: 200, message: 'تغییر کرد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('set-owner posts null to detach an account', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    component.openOwner(component.rows[0]);
    component.new_owner = '   ';
    component.submitOwner();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-owner',
    );
    expect(request.request.body).toEqual({ target: 'sub1', owner: null });
    request.flush(
      { code: 200, message: 'جدا شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('set-prefix posts the trimmed prefix of the selected row (Docs/42)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    // the modal opens on the row's current namespace root
    component.openPrefix(component.rows[0]);
    expect(component.new_prefix).toBe('sub1');

    component.new_prefix = ' shop1 ';
    component.submitPrefix();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-prefix',
    );
    expect(request.request.body).toEqual({ target: 'sub1', prefix: 'shop1' });
    request.flush(
      { code: 200, message: 'تغییر کرد' },
      { status: 200, statusText: 'OK' },
    );

    expect(component.prefix_visible).toBeFalse();
    flushList();
  });

  it('an empty prefix posts null — the per-user freeze (Docs/42)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    component.openPrefix(component.rows[0]);
    component.new_prefix = '   ';
    component.submitPrefix();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-prefix',
    );
    expect(request.request.body).toEqual({ target: 'sub1', prefix: null });
    request.flush(
      { code: 200, message: 'حذف شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('an invalid prefix is refused before any request (Docs/42)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    component.openPrefix(component.rows[0]);
    component.new_prefix = 'x';
    component.submitPrefix();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/set-prefix',
    );
    expect(component.prefix_visible).toBeTrue();
  });

  it('set-threshold posts the override and null falls back to the group floor (Docs/51 4)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    // the modal opens on the row's current override (absent = group floor)
    component.openThreshold(component.rows[0]);
    expect(component.new_threshold).toBeNull();

    component.new_threshold = -100_000;
    component.submitThreshold();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-personal-threshold',
    );
    expect(request.request.body).toEqual({ target: 'sub1', threshold: -100000 });
    request.flush(
      { code: 200, message: 'تغییر کرد' },
      { status: 200, statusText: 'OK' },
    );

    expect(component.threshold_visible).toBeFalse();
    flushList();
  });

  it('a positive personal threshold is refused before any request (Docs/51 4)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    component.openThreshold(component.rows[0]);
    component.new_threshold = 5;
    component.submitThreshold();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/set-personal-threshold',
    );
    expect(component.threshold_visible).toBeTrue();
  });

  it('a dialog-opening prefix action from the card closes the card first (Docs/42)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    const row = component.rows[0];
    component.openDetail(row);

    component.runFromDetail(component.detailActions(row).find(item => item.key === 'prefix')!);

    expect(component.detail_visible).toBeFalse();
    expect(component.prefix_visible).toBeTrue();
    expect(component.selected).toBe(row);
  });

  it('password reset posts the chosen password for the target', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openPassword(component.rows[0]);
    component.new_password = 'NewPassw0rd';
    component.submitPassword();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-password',
    );
    expect(request.request.body).toEqual({
      target: 'sub1',
      password: 'NewPassw0rd',
    });
    request.flush(
      { code: 200, message: 'عوض شد' },
      { status: 200, statusText: 'OK' },
    );

    expect(component.password_visible).toBeFalse();
    expect(component.new_password).toBeUndefined();
  });

  it('weak passwords are refused before any request', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openPassword(component.rows[0]);
    component.new_password = 'weak';
    component.submitPassword();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/user/set-password',
    );
  });

  it('act on behalf switches the service target and opens the dashboard (manager)', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    const navigate_spy = spyOn(router, 'navigate').and.resolveTo(true);

    component.actOnBehalf(component.rows[0]);

    expect(user_service.targetName).toBe('sub1');
    expect(navigate_spy).toHaveBeenCalledWith(['/dashboard']);

    http.expectOne(
      (req) => req.url === '/api/vpn/accounts' && req.params.get('target') === 'sub1',
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
  });

  it('act on behalf for the admin picks the external target (not the targetArea)', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    const navigate_spy = spyOn(router, 'navigate').and.resolveTo(true);

    // the row is not in the admin's targetArea, yet it must be selectable
    component.actOnBehalf(component.rows[0]);

    expect(user_service.targetName).toBe('sub1');
    expect(navigate_spy).toHaveBeenCalledWith(['/dashboard']);

    http.expectOne(
      (req) => req.url === '/api/vpn/accounts' && req.params.get('target') === 'sub1',
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
  });

  it('acting on behalf of an inactive account is a no-op', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    const navigate_spy = spyOn(router, 'navigate').and.resolveTo(true);

    component.actOnBehalf(component.rows[1]);

    expect(navigate_spy).not.toHaveBeenCalled();
  });

  // --- ⋮ menu + user card (IDEAS 5) ---

  const keys = (items: MenuItem[]) => items.map(item => item.key);

  it('each row has exactly one ⋮ toggle and the on-behalf button outside the menu', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();
    fixture.detectChanges();

    const table: HTMLElement = fixture.nativeElement.querySelector('table')!;

    // one menu per row, four entries each for a manager (details, password, type, status)
    expect(table.querySelectorAll('c-dropdown').length).toBe(2);
    expect(table.querySelectorAll('c-dropdown button[cdropdowntoggle]').length).toBe(2);
    expect(table.querySelectorAll('c-dropdown ul[cdropdownmenu] li').length).toBe(8);

    // "act on behalf" stays a visible button of the row, next to the menu.
    // a1ba58c wrapped the cell's buttons in div.d-inline-flex; the direct-child
    // selector missed them (Docs/38 phase 10). The dropdown toggle stays inside c-dropdown.
    const on_behalf = table.querySelectorAll<HTMLButtonElement>('td.actions-cell > .d-inline-flex > button');
    expect(on_behalf.length).toBe(2);
    expect(on_behalf[0].closest('c-dropdown')).toBeNull();

    // the username opens the card (D6)
    const links = table.querySelectorAll<HTMLButtonElement>('td .username-link');
    expect(links.length).toBe(2);
    expect(links[0].textContent!.trim()).toBe('sub1');
  });

  it('the manager menu offers details, password, type and status', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    const items = component.menuItems(component.rows[0]);

    expect(keys(items)).toEqual(['details', 'password', 'type', 'status']);
    expect(items.find(item => item.key === 'type')!.label).toBe('management.users.actions.set-type');
    expect(items.find(item => item.key === 'status')!.label).toBe('management.users.actions.deactivate');

    // the deactivated row offers the opposite status label
    const inactive = component.menuItems(component.rows[1]);
    expect(inactive.find(item => item.key === 'status')!.label).toBe('management.users.actions.activate');
  });

  it('the admin menu adds owner/prefix/group/threshold on non-admin rows and hides password/type/status on its own row', async () => {
    await primeUser(true);
    fixture.detectChanges();
    flushList();

    expect(keys(component.menuItems(component.rows[0]))).toEqual([
      'details', 'password', 'type', 'status', 'owner', 'prefix', 'group', 'threshold',
    ]);

    // D9/D13: the server refuses self password/type/status changes
    const own: UserRow = { ...component.rows[0], username: 'main', type: PanelUserType.Admin };
    expect(keys(component.menuItems(own))).toEqual(['details']);
  });

  it('the card renders the menu without its details entry — nothing without a row', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    expect(component.detailActions()).toEqual([]);

    const items = component.detailActions(component.rows[0]);
    expect(keys(items)).toEqual(['password', 'type', 'status']);
  });

  it('openDetail opens the card on the row, bound to the shared action list', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openDetail(component.rows[0]);
    fixture.detectChanges();

    expect(component.detail_visible).toBeTrue();
    expect(component.detail_row).toBe(component.rows[0]);

    const card = fixture.debugElement.query(By.directive(UserDetailModalComponent))!;
    expect(card.componentInstance.visible).toBeTrue();
    expect(card.componentInstance.row).toBe(component.rows[0]);
    expect(keys(card.componentInstance.actions)).toEqual(['password', 'type', 'status']);
  });

  it('a dialog-opening card action closes the card first; a toggle keeps it open', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    const row = component.rows[0];
    component.openDetail(row);

    component.runFromDetail(component.detailActions(row).find(item => item.key === 'password')!);
    expect(component.detail_visible).toBeFalse();
    expect(component.password_visible).toBeTrue();
    expect(component.selected).toBe(row);
    component.password_visible = false;

    component.openDetail(row);
    component.runFromDetail(component.detailActions(row).find(item => item.key === 'status')!);
    expect(component.detail_visible).toBeTrue();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/user/set-status',
    );
    expect(request.request.body).toEqual({ target: 'sub1', status: PanelUserStatus.Deactivated });
    request.flush({ code: 200, message: 'غیرفعال شد' }, { status: 200, statusText: 'OK' });

    flushList();
    expect(component.detail_visible).toBeTrue();
  });

  it('a card save reloads the list and keeps the card on the refreshed row', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openDetail(component.rows[0]);

    component.onDetailSaved();

    // the list reloads once with fresh objects (the test backend hands the
    // fixture object through by reference); the card follows the refreshed row
    const refreshed = { ...page, items: [{ ...page.items[0], name: 'Server' }, page.items[1]] };
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/user/list')
      .flush({ code: 200, data: refreshed }, { status: 200, statusText: 'OK' });

    expect(component.detail_visible).toBeTrue();
    expect(component.detail_row).toBe(component.rows[0]);
    expect(component.detail_row?.name).toBe('Server');
    expect(component.detail_row?.username).toBe('sub1');
  });

  it('the card closes when its user leaves the page', async () => {
    await primeUser(false);
    fixture.detectChanges();
    flushList();

    component.openDetail(component.rows[1]);
    expect(component.detail_visible).toBeTrue();

    // e.g. a narrowed search that no longer matches the user
    component.search = 'nothing-matches';
    component.applySearch();

    const request = http.expectOne(req => req.method === 'GET' && req.url === '/api/user/list');
    request.flush(
      { code: 200, data: { ...page, totalCount: 0, items: [] } },
      { status: 200, statusText: 'OK' },
    );

    expect(component.detail_visible).toBeFalse();
    expect(component.detail_row).toBeUndefined();
  });
});
