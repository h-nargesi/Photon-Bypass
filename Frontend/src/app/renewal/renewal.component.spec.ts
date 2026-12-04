import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { printMoney } from '../@services';
import { API_BASE_URL } from '../@services/api-services/models/app-base-path';
import { PlanChoice } from '../@models';
import { RenewalComponent } from './renewal.component';

@Component({ template: '' })
class DummyComponent {}

/// The seeded website plan (PricingPlan.sql): traffic and connections are
/// constrained, days stay open — the calculator derives them.
const WEBSITE_PLAN: PlanChoice = {
  id: 1,
  title: 'ترافیکی',
  description: 'بسته ترافیک وب‌سایت',
  daysBase: null,
  daysCeiling: null,
  trafficBaseBytes: 25 * 1024 ** 3,
  trafficCeilingBytes: 300 * 1024 ** 3,
  connectionsBase: 1,
  connectionsCeiling: 8,
  bandwidthBase: null,
  bandwidthCeiling: null,
};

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

  const drain = () => new Promise(resolve => setTimeout(resolve, 0));

  function flushUser(status = 0) {
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
  }

  function flushPlanInfo(requiresRealmChoice: boolean) {
    http.expectOne('/api/plan/plan-info?accountId=7').flush(
      {
        code: 200,
        data: {
          target: 'main',
          accountId: 7,
          realmId: 1,
          requiresRealmChoice,
          simultaneousUserCount: 1,
          days: 120,
          gigabytes: 50,
        },
      },
      { status: 200, statusText: 'OK' },
    );
  }

  function flushRealms() {
    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );
  }

  function flushPrices() {
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
  }

  function flushPlans(realmId: number | null, plans: PlanChoice[]) {
    const url = realmId == null
      ? '/api/plan/plans?accountId=7&realmId=1'
      : `/api/plan/plans?accountId=7&realmId=${realmId}`;

    http.expectOne(url).flush({ code: 200, data: plans }, { status: 200, statusText: 'OK' });
  }

  function flushEstimate(price: number, days?: number, body?: object) {
    const req = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/estimate',
    );

    if (body) {
      expect(req.request.body).toEqual(body);
    }

    req.flush(
      { code: 200, data: { price, days: days ?? null, gigabytes: 50, simultaneousUserCount: 1 } },
      { status: 200, statusText: 'OK' },
    );
  }

  async function openRenewal(requiresRealmChoice = false): Promise<[RouterTestingHarness, RenewalComponent]> {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // ngOnInit order: the awaited user load gates the mode decision, then
    // plan-info (renew mode) with realms/prices racing after it
    flushUser(requiresRealmChoice ? 2 : 0);
    await drain();

    flushPlanInfo(requiresRealmChoice);
    flushRealms();
    flushPrices();
    await drain();

    if (requiresRealmChoice) {
      // stale: the realm cards come first — no plans, no estimate yet
      return [harness, component];
    }

    // the plan picker loads the account realm's plans and preselects the
    // group's only one (Docs/34 D8)
    flushPlans(null, [WEBSITE_PLAN]);

    // the loaded plan triggers an estimate call
    flushEstimate(230, 100, {
      accountId: 7,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 1,
    });
    await drain();

    return [harness, component];
  }

  it('preselects the single plan and derives the axis menus from its bounds', async () => {
    const [, component] = await openRenewal();

    expect(component.selectedPlan?.id).toBe(1);

    // the account's last values seed the constrained axes; days stay open
    expect(component.trafficConstrained).toBeTrue();
    expect(component.selectedTraffic).toBe(50);
    expect(component.usersConstrained).toBeTrue();
    expect(component.selectedUserCount).toBe(1);
    expect(component.daysConstrained).toBeFalse();
    expect(component.selectedTime).toBe(0);

    // Docs/34 D9: options are multiples of the base up to the ceiling
    expect(component.trafficOptions).toEqual([25, 50, 75, 100, 125, 150, 175, 200, 225, 250, 275, 300]);
    expect(component.usersOptions).toEqual([1, 2, 3, 4, 5, 6, 7, 8]);
    expect(component.daysOptions).toEqual([]);
  });

  it('a deactivated account opens the renewal with the revive hint (Docs/31 D3)', async () => {
    const [harness, component] = await openRenewal(true);

    expect(component.mode).toBe('renew');
    expect(component.renewalRevivesAccount).toBeTrue();
    expect(component.requiresRealmChoice).toBeTrue();

    // stale: the plan picker waits for the realm re-pick (Docs/34 D8)
    expect(component.plans).toEqual([]);
    http.expectNone((req) => req.url === '/api/plan/plans');

    harness.detectChanges();
    expect(harness.fixture.nativeElement.textContent).toContain('این اکانت غیرفعال است؛ با تمدید دوباره فعال می‌شود.');
  });

  it('a stale renewal picks a realm, loads its plans and quotes on it (Docs/22 D6)', async () => {
    const [harness, component] = await openRenewal(true);
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;

    // realm cards render the customer-facing title (Docs/24 D6)
    const realm_card = Array.from(element.querySelectorAll<HTMLButtonElement>('button.choice-card'))
      .find(card => card.textContent?.includes('سرور یکم'))!;
    realm_card.click();

    flushPlans(1, [WEBSITE_PLAN]);
    await drain();

    expect(component.selectedRealmId).toBe(1);
    expect(component.renewal.realmId).toBe(1);
    expect(component.selectedPlan?.id).toBe(1);

    flushEstimate(230, 100, {
      accountId: 7,
      realmId: 1,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 1,
    });

    expect(component.cost).toBe(printMoney(230));
    expect(component.color).toBe('primary');
  });

  it('changing a constrained axis calls estimate and shows the computed cost', async () => {
    const [, component] = await openRenewal();

    component.selectedTraffic = 75;
    component.setTraffic();

    flushEstimate(310, 100, {
      accountId: 7,
      planId: 1,
      gigabytes: 75,
      simultaneousUserCount: 1,
    });

    expect(component.renewal.gigabytes).toBe(75);
    expect(component.cost).toBe(printMoney(310));
    expect(component.color).toBe('primary');
  });

  it('an open axis stays disabled and displays the computed value (Docs/34 D9)', async () => {
    const [harness, component] = await openRenewal();

    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;
    const selects = Array.from(element.querySelectorAll<HTMLSelectElement>('select'));

    const time_select = selects[1];
    expect(time_select.disabled).toBeTrue();
    expect(time_select.textContent?.trim()).toContain('100 روز');

    // the traffic axis stays enabled with the plan's options
    const traffic_select = selects[0];
    expect(traffic_select.disabled).toBeFalse();
    expect(Array.from(traffic_select.querySelectorAll('option')).length).toBe(13);
  });

  it('submit posts the renewal with the plan and its constrained axes only', async () => {
    const [harness, component] = await openRenewal();

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    // Docs/29/32: the renewal request carries no user-level target, no open
    // axis — only the plan and the axes it constrains
    expect(request.request.body).toEqual({
      accountId: 7,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 1,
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

  it('a first purchase estimates and submits with the realm and the plan (no account)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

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
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    expect(component.mode).toBe('new-account');

    // no plan before a realm is picked
    http.expectNone((req) => req.url === '/api/plan/estimate');

    component.selectRealm(1);

    http.expectOne(
      req => req.url === '/api/plan/plans' && req.params.get('realmId') === '1' && !req.params.has('accountId'),
    ).flush({ code: 200, data: [WEBSITE_PLAN] }, { status: 200, statusText: 'OK' });
    await drain();

    expect(component.selectedPlan?.id).toBe(1);

    // Docs/34 D3: an account-less estimate quotes the first-purchase path.
    // No current plan exists — every axis defaults to the plan's base.
    flushEstimate(180, 100, {
      realmId: 1,
      planId: 1,
      gigabytes: 25,
      simultaneousUserCount: 1,
    });

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/new-account',
    );
    expect(request.request.body).toEqual({
      username: 'main',
      realmId: 1,
      planId: 1,
      gigabytes: 25,
      simultaneousUserCount: 1,
    });

    request.flush(
      { code: 200, data: { invoiceCode: 9015, currentPrice: 0 } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/payment?invoice=9015');
  });

  async function openOnBehalfRenewal(): Promise<[RouterTestingHarness, RenewalComponent]> {
    // a selected dependent target (Docs/20 D4); the renewed VPN account is
    // the subordinate's
    localStorage.setItem('user|target', JSON.stringify('sub'));

    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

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

    http.expectOne('/api/plan/plans?accountId=51&realmId=1').flush(
      { code: 200, data: [WEBSITE_PLAN] },
      { status: 200, statusText: 'OK' },
    );

    flushEstimate(230, 100, {
      accountId: 51,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 1,
    });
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
      accountId: 51,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 1,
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
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' },
    );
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
    http.expectNone((req) => req.url === '/api/plan/plans');
    http.expectNone((req) => req.url === '/api/plan/estimate');
  });

  it('the realm cards show the customer-facing title, never the system name (Docs/24 D6)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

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
    const realm_cards = Array.from(element.querySelectorAll<HTMLButtonElement>('button.choice-card'));

    expect(realm_cards.map(card => card.textContent?.trim())).toEqual(['سرور یکم', 'سرور دوّم']);
    expect(element.textContent).not.toContain('sys-');
    expect(realm_cards[1].disabled).toBeTrue();
  });

  it('the plan cards carry the plan caption and its axis ranges', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    flushUser();
    await drain();

    flushPlanInfo(false);
    flushRealms();
    flushPrices();
    await drain();

    flushPlans(null, [WEBSITE_PLAN]);

    // the preselected plan quotes immediately
    flushEstimate(230, 100);
    await drain();

    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;
    const plan_card = element.querySelector<HTMLButtonElement>('button.choice-card.selected')!;

    expect(plan_card.textContent).toContain('ترافیکی');
    expect(plan_card.textContent).toContain('بسته ترافیک وب‌سایت');
    // the website plan: traffic and users constrained, days open (Docs/34 D7)
    expect(plan_card.textContent).toContain('مدت: طبق پلن');
    expect(plan_card.textContent).toContain('ترافیک: ۲۵ GB تا ۳۰۰ GB');
    expect(plan_card.textContent).toContain('کاربر همزمان: 1 تا 8');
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

    component.selectedPlan = undefined;
    component.submit();

    http.expectNone(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
  });
});
