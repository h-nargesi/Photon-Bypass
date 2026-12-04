import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { printMoney } from '../@services';
import { API_BASE_URL } from '../@services/api-services/models/app-base-path';
import { RenewalComponent } from './renewal.component';

@Component({ template: '' })
class DummyComponent {}

describe('RenewalComponent', () => {
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        provideRouter([
          { path: 'renewal', component: RenewalComponent },
          { path: 'payment', component: DummyComponent },
        ]),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  async function openRenewal(): Promise<[RouterTestingHarness, RenewalComponent]> {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // ngOnInit order: the awaited user load gates the mode decision, then
    // plan-info (renew mode) with realms/prices racing after it
    const drain = () => new Promise(resolve => setTimeout(resolve, 0));

    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    http.expectOne('/api/plan/plan-info?accountId=7').flush(
      { code: 200, data: { target: 'main', accountId: 7, realmId: 1, requiresRealmChoice: false, simultaneousUserCount: 1, days: 120, gigabytes: 50 } },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    // the loaded plan triggers an initial estimate call
    flushEstimate(230, 120);
    await drain();

    return [harness, component];
  }

  function flushEstimate(price: number, days: number) {
    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/estimate',
    ).flush(
      { code: 200, data: { price, days, gigabytes: 50, simultaneousUserCount: 1 } },
      { status: 200, statusText: 'OK' },
    );
  }

  it('loads the last plan into the selectors', async () => {
    const [, component] = await openRenewal();
    // estimate + traffic chart already flushed inside openRenewal

    expect(component.renewal.days).toBe(120);
    expect(component.renewal.gigabytes).toBe(50);
    expect(component.renewal.simultaneousUserCount).toBe(1);
    expect(component.selectedTime).toBe(120);
    expect(component.selectedTraffic).toBe(50);
  });

  it('a deactivated account opens the renewal with the revive hint (Docs/31 D3)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    const drain = () => new Promise(resolve => setTimeout(resolve, 0));

    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 2, planExhausted: true, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    // the abandoned account is stale: the realm re-pick follows plan-info
    http.expectOne('/api/plan/plan-info?accountId=7').flush(
      { code: 200, data: { target: 'main', accountId: 7, realmId: 1, requiresRealmChoice: true, simultaneousUserCount: 1, days: 120, gigabytes: 50 } },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    flushEstimate(230, 120);
    await drain();

    expect(component.mode).toBe('renew');
    expect(component.renewalRevivesAccount).toBeTrue();

    harness.detectChanges();
    expect(harness.fixture.nativeElement.textContent).toContain('این اکانت غیرفعال است؛ با تمدید دوباره فعال می‌شود.');
  });

  it('changing the plan calls estimate and shows the computed cost', async () => {
    const [, component] = await openRenewal();

    component.selectedTraffic = 75;
    component.setTraffic();

    flushEstimate(310, 120);

    expect(component.renewal.gigabytes).toBe(75);
    expect(component.cost).toBe(printMoney(310));
    expect(component.color).toBe('primary');
  });

  it('submit posts the renewal and navigates to payment with the invoice code', async () => {
    const [harness, component] = await openRenewal();

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    // Docs/29: the renewal request carries no user-level target
    expect(request.request.body).toEqual({
      days: 120,
      gigabytes: 50,
      simultaneousUserCount: 1,
      accountId: 7,
    });

    request.flush(
      { code: 200, data: { invoiceCode: 9012, currentPrice: 230 } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/payment?invoice=9012');
    expect(component.submitting).toBeFalse();
  });

  async function openOnBehalfRenewal(): Promise<[RouterTestingHarness, RenewalComponent]> {
    // a selected dependent target (Docs/20 D4); the renewed VPN account is
    // the subordinate's
    localStorage.setItem('user|target', JSON.stringify('sub'));

    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    const drain = () => new Promise(resolve => setTimeout(resolve, 0));

    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub: { username: 'sub', fullname: 'Sub', email: 's@t.l' },
          },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    http.expectOne(
      (req) => req.url === '/api/vpn/accounts' && req.params.get('target') === 'sub',
    ).flush(
      {
        code: 200,
        data: [{ id: 51, username: 'sub', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    http.expectOne('/api/plan/plan-info?accountId=51').flush(
      { code: 200, data: { target: 'sub', accountId: 51, realmId: 1, requiresRealmChoice: false, simultaneousUserCount: 1, days: 120, gigabytes: 50 } },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );

    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    flushEstimate(230, 120);
    await drain();

    return [harness, component];
  }

  async function submitRenewal(harness: RouterTestingHarness, response: object): Promise<void> {
    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    ).flush({ code: 200, data: response }, { status: 200, statusText: 'OK' });

    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();
  }

  it('on-behalf renewal opens the payment page in the payer view (no target)', async () => {
    // manager with a selected dependent target (Docs/20 D4: the invoice is
    // issued on the manager, so the payment page must not carry the target).
    const [harness, component] = await openOnBehalfRenewal();

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    // Docs/29: the renewal request carries no user-level target — the
    // purchase target is the account itself
    expect(request.request.body).toEqual({
      days: 120,
      gigabytes: 50,
      simultaneousUserCount: 1,
      accountId: 51,
    });

    request.flush(
      { code: 200, data: { invoiceCode: 9013, currentPrice: 230, payer: 'main' } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/payment?invoice=9013');
    expect(component.current_user.balance).toBe(230);
  });

  it('an admin renewal of a target account opens the invoice in the target view (Docs/29)', async () => {
    const [harness, component] = await openOnBehalfRenewal();

    component.submit();

    // the invoice is issued on the target's wallet: the response names the payer
    await submitRenewal(harness, { invoiceCode: 9014, currentPrice: 230, payer: 'sub' });

    expect(router.url).toBe('/payment?invoice=9014&target=sub');
    // 230 is the target's balance — the acting user's own display stays untouched
    expect(component.current_user.balance).toBe(0);
  });

  it('does not open a self purchase when the selected user has no VPN account', async () => {
    localStorage.setItem('user|target', JSON.stringify('sub'));

    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);
    const drain = () => new Promise(resolve => setTimeout(resolve, 0));

    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub: { username: 'sub', fullname: 'Sub', email: 's@t.l' },
          },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    http.expectOne(
      (req) => req.url === '/api/vpn/accounts' && req.params.get('target') === 'sub',
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    await drain();

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    expect(component.mode).toBe('unavailable');
    http.expectNone((req) => req.url.includes('/api/plan/plan-info'));
    http.expectNone((req) => req.url.includes('/api/plan/suggest-username'));
    http.expectNone((req) => req.url === '/api/plan/estimate');
  });

  it('the realm dropdown shows the customer-facing title, never the system name (Docs/24 D6)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);
    const drain = () => new Promise(resolve => setTimeout(resolve, 0));

    // a panel user without a VPN account buys the first one (Docs/22 D9)
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    http.expectOne('/api/plan/suggest-username').flush(
      { code: 200, data: 'main' },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/plan/realms').flush(
      {
        code: 200,
        data: [
          { id: 1, name: 'sys-alpha', title: 'سرور یکم', isSelectable: true },
          { id: 3, name: 'sys-beta', title: 'سرور دوّم', isSelectable: false },
        ],
      },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    expect(component.mode).toBe('new-account');
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;
    const realm_select = Array.from(element.querySelectorAll('select'))
      .find(select => select.textContent?.includes('انتخاب سرور')) as HTMLSelectElement;

    expect(
      Array.from(realm_select.querySelectorAll('option')).map(option => option.textContent?.trim()),
    ).toEqual(['انتخاب سرور', 'سرور یکم', 'سرور دوّم']);
    expect(realm_select.textContent).not.toContain('sys-');
    expect(Array.from(realm_select.querySelectorAll('option'))[2]?.disabled).toBeTrue();
  });

  it('submit is ignored while a renewal request is in flight (double-submit)', async () => {
    const [, component] = await openRenewal();

    component.submit();
    expect(component.submitting).toBeTrue();

    // second click while the first request is pending must not post again
    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );

    request.flush(
      { code: 200, data: { invoiceCode: 9013, currentPrice: 230 } },
      { status: 200, statusText: 'OK' },
    );
  });

  it('submit without any plan selection does nothing', async () => {
    const [, component] = await openRenewal();

    component.renewal = {} as never;
    component.submit();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
  });
});
