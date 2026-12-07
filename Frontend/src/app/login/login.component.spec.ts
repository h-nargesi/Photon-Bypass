import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { Router, provideRouter } from '@angular/router';
import { PanelUserType, ResultStatus, UserModel } from '../@models';
import { API_BASE_URL } from '../@services/api-services/models/app-base-path';
import { UserService } from '../@services/auth-services/user-servcie';
import { LocalStorageService } from '../@services/local-storage/local-storage-service';
import { MessageService } from '../@services/message-handler/message-service';
import { LoginComponent } from './login.component';

@Component({ template: '' })
class DummyComponent {}

describe('LoginComponent', () => {
  let http: HttpTestingController;
  let router: Router;
  let fixture: ComponentFixture<LoginComponent>;

  const main_user: UserModel = {
    username: 'main',
    fullname: 'Main User',
    email: 'main@test.local',
    balance: 0,
    type: PanelUserType.Customer,
    canRenew: true,
    canCreateAccount: false,
    isManager: false,
    isAdmin: false,
    accounts: [],
    targetArea: {
      main: { username: 'main', fullname: 'Main User', email: 'main@test.local' },
    },
  };

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        provideRouter([
          { path: 'login', component: DummyComponent },
          { path: 'dashboard', component: DummyComponent },
        ]),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  beforeEach(() => {
    fixture = TestBed.createComponent(LoginComponent);
  });

  afterEach(() => {
    // the component fetches the public app-config (D11) on init — answer any
    // pending lookup so verify() stays strict about real leaks
    http
      .match(req => req.url === '/api/basics/app-config')
      .forEach(request =>
        request.flush(
          { code: 200, data: { allowRegistration: true, allowNewAccount: true } },
          { status: 200, statusText: 'OK' },
        ),
      );
    http.verify();
    localStorage.clear();
  });

  it('creates with the default dashboard redirect', () => {
    const component = fixture.componentInstance;

    expect(component).toBeTruthy();
    expect(component.redirect).toBe('/dashboard');
  });

  it('does not call the token endpoint while fields are empty', () => {
    const component = fixture.componentInstance;

    component.login();

    expect(component.isValidated).toBeTrue();
    expect(component.busy).toBeFalse();
    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    );
  });

  it('keeps the button disabled while a login request is busy', () => {
    const component = fixture.componentInstance;
    component.username = 'user';
    component.password = 'Passw0rd';

    component.login();
    fixture.detectChanges();

    expect(component.busy).toBeTrue();
    expect(fixture.nativeElement.querySelector('button[disabled]')).not.toBeNull();

    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    ).flush({ code: 200, data: 'token' }, { status: 200, statusText: 'OK' });

    expect(component.busy).toBeFalse();
  });

  it('failed login surfaces the message and stays on the page', () => {
    const component = fixture.componentInstance;
    component.username = 'user';
    component.password = 'Passw0rd';

    component.login();

    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    ).flush(
      { code: 401, message: 'نام کاربری یا کلمه عبور اشتباه است!' },
      { status: 200, statusText: 'OK' },
    );
    fixture.detectChanges();

    expect(component.result?.status()).toBe(ResultStatus.error);
    expect(fixture.nativeElement.querySelector('c-alert')?.textContent)
      .toContain('نام کاربری یا کلمه عبور اشتباه است!');
    expect(router.url).not.toBe('/dashboard');
  });

  it('a message-less failed answer never renders an empty alert', () => {
    const component = fixture.componentInstance;
    component.username = 'user';
    component.password = 'Passw0rd';

    component.login();

    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    ).flush({ code: 401 }, { status: 200, statusText: 'OK' });
    fixture.detectChanges();

    expect(component.result?.message).toBe('خطا در تبادل داده.');
    expect(fixture.nativeElement.querySelector('c-alert')?.textContent)
      .toContain('خطا در تبادل داده.');
  });

  it('without a stored session the login page sends no probe', () => {
    http.expectNone(req => req.url === '/api/account/get-user');
  });

  it('a stored session is resumed', fakeAsync(() => {
    LocalStorageService.set(['user', 'bearer'], { access_token: 'stored' });

    TestBed.createComponent(LoginComponent);

    const probe = http.expectOne('/api/account/get-user');
    expect(probe.request.headers.get('Authorization')).toBe('Bearer stored');
    probe.flush({ code: 200, data: main_user }, { status: 200, statusText: 'OK' });

    tick();
    expect(router.url).toBe('/dashboard');
  }));

  it('arriving without a session drops the cached profile', async () => {
    const users = TestBed.inject(UserService);

    const cached = users.user();
    http.expectOne('/api/account/get-user').flush(
      { code: 200, data: main_user },
      { status: 200, statusText: 'OK' },
    );
    await cached;

    TestBed.createComponent(LoginComponent);

    const reloaded = users.user();
    http.expectOne('/api/account/get-user').flush(
      { code: 200, data: main_user },
      { status: 200, statusText: 'OK' },
    );
    await reloaded;
  });

  it('a 428 answer reveals the captcha and resubmits with its headers', () => {
    const component = fixture.componentInstance;
    component.username = 'user';
    component.password = 'Passw0rd';

    component.login();

    // adaptive gate: body code 428 rides an HTTP 200 ApiResult
    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    ).flush(
      { code: 428, message: 'کد امنیتی نامعتبر یا لازم است!' },
      { status: 200, statusText: 'OK' },
    );

    expect(component.captcha_required).toBeTrue();

    // the revealed input fetches its first image on init
    fixture.detectChanges();
    http.expectOne(
      req => req.method === 'GET' && req.url === '/api/auth/captcha',
    ).flush(
      { code: 200, data: { id: 'cap-1', image: 'data:image/png;base64,AAA', expiresInSeconds: 180 } },
      { status: 200, statusText: 'OK' },
    );

    // an empty captcha code blocks the submit
    component.login();
    http.expectNone(req => req.method === 'POST' && req.url === '/api/auth/token');

    const captcha_input = fixture.debugElement.query(
      debug => debug.name === 'app-captcha-input',
    )?.componentInstance as { code: string };
    captcha_input.code = 'AB2CD';

    component.login();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    );
    expect(request.request.headers.get('X-Captcha-Id')).toBe('cap-1');
    expect(request.request.headers.get('X-Captcha-Code')).toBe('AB2CD');

    // single-use: a failed attempt fetches a fresh image
    request.flush(
      { code: 401, message: 'نام کاربری یا رمز عبور اشتباه است!' },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne(
      req => req.method === 'GET' && req.url === '/api/auth/captcha',
    ).flush(
      { code: 200, data: { id: 'cap-2', image: 'data:image/png;base64,BBB', expiresInSeconds: 180 } },
      { status: 200, statusText: 'OK' },
    );
  });

  it('successful login stores the token and navigates to the redirect', fakeAsync(() => {
    const component = fixture.componentInstance;
    component.username = 'user';
    component.password = 'Passw0rd';

    const messages = spyOn(TestBed.inject(MessageService), 'messageHandler');

    component.login();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/auth/token',
    );
    expect(request.request.body).toEqual({ username: 'user', password: 'Passw0rd' });

    request.flush(
      { code: 200, data: 'jwt-token', message: 'وارد شدید.' },
      { status: 200, statusText: 'OK' },
    );

    expect(JSON.parse(localStorage.getItem('user|bearer')!)).toBe('jwt-token');
    expect(component.result?.status()).toBe(ResultStatus.success);

    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('c-alert')?.textContent).toContain('وارد شدید.');
    expect(messages).not.toHaveBeenCalled();

    tick(1000);
    expect(router.url).toBe('/dashboard');
  }));

  it('hides the register CTA while registration is disabled (D11)', () => {
    const component = fixture.componentInstance;
    fixture.detectChanges();

    http.expectOne(req => req.url === '/api/basics/app-config').flush(
      { code: 200, data: { allowRegistration: false, allowNewAccount: false } },
      { status: 200, statusText: 'OK' },
    );
    fixture.detectChanges();

    expect(component.allow_registration).toBeFalse();
    expect(fixture.nativeElement.querySelector('[routerLink="/register"]')).toBeNull();
  });
});
