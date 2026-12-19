import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { provideRouter } from '@angular/router';
import { throwError } from 'rxjs';
import {
  PanelUserType,
  PanelUserStatus,
  UserAccountRow,
  UserRow,
  VpnAccountStatus,
} from '../../@models';
import { API_BASE_URL, UserService } from '../../@services';
import { RegisterService } from '../../register/register.service';
import { MenuItem } from './menu-item';
import { UserDetailModalComponent } from './user-detail-modal.component';

describe('UserDetailModalComponent (IDEAS 5 D7 — the user card)', () => {
  let http: HttpTestingController;
  let user_service: UserService;
  let fixture: ComponentFixture<UserDetailModalComponent>;
  let component: UserDetailModalComponent;

  const account = (over: Partial<UserAccountRow> = {}): UserAccountRow => ({
    id: 51,
    username: 'sub1',
    realmId: 1,
    realmName: 'R1',
    status: VpnAccountStatus.Active,
    created: 1700000000000,
    hasPlan: true,
    simultaneousUser: 2,
    timeLimitInDays: 120,
    trafficLimit: 25,
    ...over,
  });

  const row = (over: Partial<UserRow> = {}): UserRow => ({
    username: 'sub1',
    name: 'Sub',
    surname: 'One',
    email: 's1@t.l',
    mobile: '+989120000001',
    isEmailValid: true,
    isMobileValid: false,
    type: PanelUserType.Dependent,
    accountPrefix: 'sub1',
    canRenew: false,
    canCreateAccount: false,
    status: PanelUserStatus.Active,
    owner: 'main',
    created: 1700000000000,
    createdTitle: '۱۴۰۲/۰۸/۰۱',
    accounts: [account()],
    ...over,
  });

  const actions: MenuItem[] = [
    {
      key: 'password',
      icon: '<svg></svg>',
      label: 'management.users.actions.set-password',
      run: () => undefined,
    },
    {
      key: 'status',
      icon: '<svg></svg>',
      label: 'management.users.actions.deactivate',
      run: () => undefined,
    },
  ];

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
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
        },
      },
      { status: 200, statusText: 'OK' },
    );
    return promise;
  };

  const open = (data: UserRow, with_actions: MenuItem[] = actions) => {
    fixture.componentRef.setInput('row', data);
    fixture.componentRef.setInput('visible', true);
    fixture.componentRef.setInput('actions', with_actions);
    fixture.detectChanges();
  };

  const element = (): HTMLElement => fixture.nativeElement;

  const toggleButton = (): HTMLButtonElement =>
    element().querySelector<HTMLButtonElement>('.detail-accounts .account-toggle')!;

  beforeEach(async () => {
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
    fixture = TestBed.createComponent(UserDetailModalComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('pre-fills the profile form from the row', () => {
    open(row());

    expect(component.form.value).toEqual({
      firstname: 'Sub',
      lastname: 'One',
      email: 's1@t.l',
      mobile: '+989120000001',
    });
    expect(component.form.pristine).toBeTrue();
    expect(component.canSave).toBeFalse();
  });

  // --- Docs/49 D6: the card lifecycle (the 2026-12-11 second report) ---

  /// Types into a rendered field the way a real browser does — through the
  /// value accessor, which is what marks the form dirty.
  const typeInto = (selector: string, value: string): void => {
    const input = element().querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
  };

  it('typing in the name field marks the form dirty and enables the save button (the DOM input path)', () => {
    open(row());

    typeInto('input[formcontrolname="firstname"]', 'Edited');

    expect(component.form.dirty).toBeTrue();
    expect(component.canSave).toBeTrue();

    const button = element().querySelector(
      '.detail-profile button[type="submit"]',
    ) as HTMLButtonElement;
    expect(button.disabled).toBeFalse();
  });

  it('closing the card discards the unsaved edits — a draft never survives a close/reopen', () => {
    open(row());

    typeInto('input[formcontrolname="firstname"]', 'Unsaved');
    expect(component.form.dirty).toBeTrue();

    // close then reopen (the parent toggles [(visible)]): fresh profile
    fixture.componentRef.setInput('visible', false);
    fixture.componentRef.setInput('visible', true);
    fixture.detectChanges();

    expect(component.form.controls['firstname'].value).toBe('Sub');
    expect(component.form.pristine).toBeTrue();
    expect(component.canSave).toBeFalse();
  });

  it('switching to another user under an open card resets to that user’s profile', () => {
    open(row());

    typeInto('input[formcontrolname="firstname"]', 'Unsaved');

    // a different username arrives while the card is open
    fixture.componentRef.setInput(
      'row',
      row({ username: 'sub2', name: 'Other', email: 's2@t.l' }),
    );
    fixture.detectChanges();

    expect(component.form.controls['firstname'].value).toBe('Other');
    expect(component.row?.username).toBe('sub2');
    // the previous user's draft did not leak into this card
    expect(component.form.controls['email'].value).toBe('s2@t.l');
  });

  it('a valid submit posts the four fields to edit-user?target= and emits saved', async () => {
    await primeUser(false);
    open(row());

    const saved = spyOn(component.saved, 'emit');

    // typing into the field: a value change that marks the form dirty
    component.form.controls['firstname'].setValue('Edited');
    component.form.markAsDirty();
    component.save();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/account/edit-user?target=sub1',
    );
    expect(request.request.body).toEqual({
      username: 'sub1',
      firstname: 'Edited',
      lastname: 'One',
      email: 's1@t.l',
      mobile: '+989120000001',
      emailValid: true,
      mobileValid: false,
    });
    request.flush({ code: 200, message: 'ذخیره شد' }, { status: 200, statusText: 'OK' });

    expect(saved).toHaveBeenCalled();
    // pristine again: the refreshed row re-patches the server-normalized values
    expect(component.form.pristine).toBeTrue();
    expect(component.saving).toBeFalse();
  });

  it('an untouched form never posts', () => {
    open(row());

    component.save();

    http.expectNone(req => req.method === 'POST');
  });

  it('an invalid form never posts', () => {
    open(row());
    component.form.controls['email'].setValue('not-an-email');
    component.form.markAsDirty();
    component.save();

    expect(component.submitted).toBeTrue();
    http.expectNone(req => req.method === 'POST');
  });

  // --- Docs/49: the silent-refusal fix of Archive/todo-done.md — «ویرایش و ثبت کاربر جدید انجام نمی‌شود» ---

  it('a stored non-conforming mobile shows its feedback on open and keeps save disabled (Docs/49 D3)', () => {
    open(row({ mobile: '+98 912 345' }));
    fixture.detectChanges();

    // the controls are touched on the invalid patch, so the field says why
    // the button is dead — the exact silence the reported bug was about
    expect(component.canSave).toBeFalse();
    expect(element().textContent).toContain('شماره موبایل');
    http.expectNone(req => req.method === 'POST');

    // Docs/49 D7: the message is actually displayed — the input carries
    // is-invalid (the CSS precondition), not just the hidden element
    const mobile_input = element().querySelector('input[formcontrolname="mobile"]');
    expect(mobile_input?.classList).toContain('is-invalid');
  });

  it('fixing the stored mobile enables save and posts the edit (Docs/49 D3)', async () => {
    await primeUser(false);
    open(row({ mobile: '+98 912 345' }));
    fixture.detectChanges();

    component.form.controls['mobile'].setValue('09125157305');
    component.form.markAsDirty();
    component.save();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/account/edit-user?target=sub1',
    );
    expect(request.request.body['mobile']).toBe('09125157305');
    request.flush({ code: 200, message: 'ذخیره شد' }, { status: 200, statusText: 'OK' });

    expect(component.saving).toBeFalse();
  });

  it('a mobile-only row (no email) is savable — the backend pair rule (Docs/49 D4)', async () => {
    await primeUser(false);
    open(row({ email: undefined }));
    fixture.detectChanges();

    component.form.controls['firstname'].setValue('Edited');
    component.form.markAsDirty();
    component.save();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/account/edit-user?target=sub1',
    );
    expect(request.request.body['email']).toBe('');
    expect(request.request.body['mobile']).toBe('+989120000001');
    request.flush({ code: 200, message: 'ذخیره شد' }, { status: 200, statusText: 'OK' });
  });

  it('a pipeline error resets the saving flag (Docs/49 D5)', async () => {
    await primeUser(false);
    open(row());

    component.form.controls['firstname'].setValue('Edited');
    component.form.markAsDirty();

    const service = TestBed.inject(RegisterService);
    spyOn(service, 'edit').and.returnValue(
      throwError(() => new Error('message-handler chain failure')),
    );

    component.save();
    expect(component.saving).toBeFalse();
  });

  it('is read-only for a deactivated user (the endpoint refuses inactive targets)', () => {
    open(row({ status: PanelUserStatus.Deactivated }));

    expect(component.readonly).toBeTrue();

    const inputs = element().querySelectorAll<HTMLInputElement>('input[formcontrolname]');
    expect(inputs.length).toBe(4);
    inputs.forEach(input => expect(input.readOnly).toBeTrue());

    expect(element().textContent).toContain('کاربر غیرفعال است؛ پروفایل قابل ویرایش نیست.');

    component.form.controls['firstname'].setValue('Nope');
    component.form.markAsDirty();
    component.save();

    http.expectNone(req => req.method === 'POST');
  });

  it('a pristine form re-patches on a refreshed row, a dirty one keeps its edits', () => {
    open(row());

    // a VPN toggle reloaded the list under the open card: same values, new object
    fixture.componentRef.setInput('row', row({ isEmailValid: false }));
    fixture.detectChanges();

    expect(component.form.value['firstname']).toBe('Sub');
    expect(component.row?.isEmailValid).toBeFalse();

    // now the operator typed something: the next refresh must not wipe it
    component.form.controls['firstname'].setValue('Unsaved');
    component.form.markAsDirty();
    fixture.componentRef.setInput('row', row({ name: 'Server', surname: 'Changed' }));
    fixture.detectChanges();

    expect(component.form.value['firstname']).toBe('Unsaved');
    expect(component.row?.surname).toBe('Changed');
  });

  it('renders the passed actions as buttons and emits action', () => {
    open(row());

    const buttons = element().querySelectorAll<HTMLButtonElement>('.detail-actions button');
    expect(buttons.length).toBe(2);
    expect(buttons[0].textContent).toContain('بازنشانی کلمه عبور');
    expect(buttons[1].textContent).toContain('غیرفعال‌سازی کامل');

    const emitted: MenuItem[] = [];
    component.action.subscribe(item => emitted.push(item));
    buttons[0].click();

    expect(emitted).toEqual([actions[0]]);
  });

  it('renders no action block without actions', () => {
    open(row(), []);

    expect(element().querySelector('.detail-actions')).toBeNull();
  });

  it('shows the balance and the wallet link for the admin only', async () => {
    await primeUser(true);
    open(row({ balance: 5 }));

    expect(component.isAdmin).toBeTrue();
    // 1:1 Toman (Docs/35): the stored value prints unchanged
    expect(element().textContent).toContain('۵ (');
    expect(element().textContent).toContain('تراکنش کیف پول');

    const link = element().querySelector<HTMLAnchorElement>('a[href="/wallet?target=sub1"]');
    expect(link).not.toBeNull();
  });

  it('lays the access facts out as one boxed list — LTR values stay in the value column', async () => {
    await primeUser(true);
    open(row());

    const list = element().querySelector('.detail-access .spec-list')!;
    expect(list.closest('.border.rounded')).not.toBeNull();

    const terms = list.querySelectorAll('dt');
    const values = list.querySelectorAll<HTMLElement>('dd');
    // username, created, type, status + the admin pair owner/prefix (Docs/42)
    expect(terms.length).toBe(6);
    expect(values.length).toBe(6);

    // username and manager name are Latin: LTR character order, but aligned
    // to the start like every other value — never hugging the left edge
    expect(values[0].textContent!.trim()).toBe('sub1');
    expect(values[0].classList).toContain('ltr-end');
    expect(values[4].textContent!.trim()).toBe('main');
    expect(values[4].classList).toContain('ltr-end');

    // the namespace root prints in the value column; a cleared prefix shows
    // the em dash like every other empty fact
    expect(values[5].textContent!.trim()).toBe('sub1');
    expect(values[5].classList).toContain('ltr-end');
    values.forEach(value => expect(value.classList).not.toContain('col-sm-8'));

    component.row = row({ accountPrefix: null });
    fixture.detectChanges();
    expect(
      element().querySelector('.detail-access .spec-list')!.querySelectorAll<HTMLElement>('dd')[5].textContent!.trim(),
    ).toBe('—');
  });

  it('never shows a wallet section to a manager', async () => {
    await primeUser(false);
    open(row());

    expect(component.isAdmin).toBeFalse();
    expect(element().textContent).not.toContain('کیف پول');
    expect(element().querySelector('a[href^="/wallet"]')).toBeNull();
  });

  it('the toggle emits for Active and Suspended accounts', () => {
    open(row());

    const toggled: UserAccountRow[] = [];
    component.accountToggled.subscribe(item => toggled.push(item));

    expect(toggleButton().textContent!.trim()).toBe('تعلیق VPN');
    toggleButton().click();

    open(row({ accounts: [account({ status: VpnAccountStatus.Suspended })] }));
    expect(toggleButton().textContent!.trim()).toBe('فعال‌سازی VPN');
    toggleButton().click();

    expect(toggled.map(item => item.status)).toEqual([VpnAccountStatus.Active, VpnAccountStatus.Suspended]);
  });

  it('the toggle is disabled for Deactivated/Blocked accounts and while busy', () => {
    open(row({ accounts: [account({ status: VpnAccountStatus.Blocked })] }));

    expect(toggleButton().disabled).toBeTrue();
    expect(element().textContent).toContain('اکانت مسدودِ بدهی فقط با تسویه بدهی باز می‌شود');

    open(row({ accounts: [account({ status: VpnAccountStatus.Deactivated })] }));
    expect(toggleButton().disabled).toBeTrue();

    open(row());
    expect(toggleButton().disabled).toBeFalse();

    fixture.componentRef.setInput('busy', true);
    fixture.detectChanges();
    expect(toggleButton().disabled).toBeTrue();
  });

  it('onBehalf emits the row — except for a deactivated user', () => {
    const emitted: UserRow[] = [];
    component.onBehalf.subscribe(item => emitted.push(item));

    open(row());
    component.emitOnBehalf();

    open(row({ status: PanelUserStatus.Deactivated }));
    component.emitOnBehalf();

    expect(emitted.length).toBe(1);
    expect(emitted[0].username).toBe('sub1');
  });

  it('closing through the modal emits visibleChange(false)', () => {
    const emitted: boolean[] = [];
    component.visibleChange.subscribe(value => emitted.push(value));

    open(row());
    element().querySelector<HTMLButtonElement>('c-modal-footer button')!.click();

    expect(emitted).toEqual([false]);
  });
});
