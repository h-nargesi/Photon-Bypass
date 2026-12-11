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
/// constrained, days and bandwidth stay open — the calculator derives them.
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

/// Docs/36: a plan constraining the bandwidth axis — the form renders the
/// fourth axis row and carries the picked Mbps value.
const BANDWIDTH_PLAN: PlanChoice = {
  ...WEBSITE_PLAN,
  id: 2,
  title: 'باندی',
  description: 'بسته با پهنای‌باند',
  bandwidthBase: 10,
  bandwidthCeiling: 100,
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
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );

    // the component fetches the public app-config on init alongside the
    // user (Docs/42) — every user flush pairs with it (freeze off)
    flushAppConfig();
  }

  /// Docs/42: the component fetches the public app-config on init — every
  /// user flush pairs with it (default: the freeze is off).
  function flushAppConfig(allowNewAccount = true) {
    http.expectOne('/api/basics/app-config').flush(
      { code: 200, data: { allowRegistration: true, allowNewAccount } },
      { status: 200, statusText: 'OK' },
    );
  }

  function flushPlanInfo(requiresRealmChoice: boolean, bandwidth?: number) {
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
          bandwidth,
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

  async function openRenewal(
    requiresRealmChoice = false,
    options: { plans?: PlanChoice[]; planInfoBandwidth?: number; estimateBody?: object } = {},
  ): Promise<[RouterTestingHarness, RenewalComponent]> {
    const plans = options.plans ?? [WEBSITE_PLAN];

    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // ngOnInit order: the awaited user load gates the mode decision, then
    // plan-info (renew mode) with realms/prices racing after it; the
    // app-config fetch (Docs/42) rides the flushUser helper
    flushUser(requiresRealmChoice ? 2 : 0);
    await drain();

    flushPlanInfo(requiresRealmChoice, options.planInfoBandwidth);
    flushRealms();
    flushPrices();
    await drain();

    if (requiresRealmChoice) {
      // stale: the realm cards come first — no plans, no estimate yet
      return [harness, component];
    }

    // the plan picker loads the account realm's plans and preselects the
    // group's only one (Docs/34 D8)
    flushPlans(null, plans);

    // the loaded plan triggers an estimate call
    flushEstimate(230, 100, options.estimateBody ?? {
      accountId: 7,
      planId: plans[0].id,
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

  it('the traffic axis renders as a range and the users axis as spread buttons (Docs/36)', async () => {
    const [harness] = await openRenewal();
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;

    // Docs/38 phase 5: the mode toggle is a pair of btn-check radios and the
    // checked one follows the component mode ('renew' for a loaded account)
    const mode_radios = element.querySelectorAll<HTMLInputElement>('input[name="renewalMode"]');
    expect(mode_radios.length).toBe(2);
    expect(mode_radios[0].id).toBe('renewal-mode-renew');
    expect(mode_radios[0].checked).toBeTrue();
    expect(mode_radios[1].checked).toBeFalse();

    // traffic steps by the plan base (25) from 25 to the 300 GB ceiling
    const traffic = element.querySelector<HTMLInputElement>('#traffic-range')!;
    expect(traffic.type).toBe('range');
    expect(traffic.classList).toContain('range-warning');
    expect(traffic.min).toBe('25');
    expect(traffic.max).toBe('300');
    expect(traffic.step).toBe('25');
    expect(traffic.value).toBe('50');

    // days stay open on this plan, so they keep the muted strip
    expect(element.querySelector('#days-range')).toBeNull();

    // the users axis renders its 8 options as spread buttons
    const spread_buttons = element.querySelectorAll('.axis-row:not(.ribbon) button.axis-button');
    expect(spread_buttons.length).toBe(8);
  });

  it('an open axis renders the muted strip with the computed value (Docs/34 D9)', async () => {
    const [harness] = await openRenewal();
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;

    // the website plan leaves days open: the calculator's 100 days shows
    // on the strip, no pickable option exists for it
    const strips = Array.from(element.querySelectorAll<HTMLElement>('.axis-open'));
    expect(strips.length).toBe(1);
    expect(strips[0].textContent?.trim()).toContain('100 روز');
  });

  it('moving the traffic range picks that step and quotes on it', async () => {
    const [harness, component] = await openRenewal();
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;
    const traffic = element.querySelector<HTMLInputElement>('#traffic-range')!;
    traffic.value = '75';
    traffic.dispatchEvent(new Event('input'));
    await harness.detectChanges();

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

  it('submit posts the renewal with the plan and its constrained axes only', async () => {
    const [harness, component] = await openRenewal();

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    // Docs/29/32/36: the renewal request carries no user-level target, no
    // open axis — only the plan and the axes it constrains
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

  it('a rejected renewal re-arms the submit button (the error arrives as next(null))', async () => {
    const [harness, component] = await openRenewal();

    component.submit();

    // Docs/32: a UserException answers 400 with an in-band ApiResult and no
    // data — the HTTP layer converts it to a normal emission, so the
    // subscriber's `error` callback never fires
    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    ).flush(
      { code: 400, message: 'پلن شما هنوز شروع نشده؛ ابتدا اتصال برقرار کنید' },
      { status: 400, statusText: 'Bad Request' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/renewal');
    expect(component.submitting).toBeFalse();

    // the form stays re-submittable: the retry posts again and completes
    component.submit();
    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    ).flush(
      { code: 200, data: { invoiceCode: 9017, currentPrice: 230 } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/payment?invoice=9017');
  });

  it('a rejected first purchase re-arms the submit button the same way', async () => {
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
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig();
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

    component.selectRealm(1);

    http.expectOne(
      req => req.url === '/api/plan/plans' && req.params.get('realmId') === '1' && !req.params.has('accountId'),
    ).flush({ code: 200, data: [WEBSITE_PLAN] }, { status: 200, statusText: 'OK' });
    await drain();

    flushEstimate(180, 100, {
      realmId: 1,
      planId: 1,
      gigabytes: 25,
      simultaneousUserCount: 1,
    });

    component.submit();

    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/new-account',
    ).flush(
      { code: 400, message: 'نام کاربری تکراری است!' },
      { status: 400, statusText: 'Bad Request' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/renewal');
    expect(component.submitting).toBeFalse();
  });

  it('a failed estimate resets the display and the quote stream survives it', async () => {
    const [harness, component] = await openRenewal();
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;
    const userOption = (label: string) =>
      Array.from(element.querySelectorAll<HTMLButtonElement>('.axis-row:not(.ribbon) button.axis-button'))
        .find(button => button.textContent?.trim() === label)!;

    // the re-quote fails (Docs/39 D5: a pending activation refuses it) —
    // the button disarms and the price display resets
    userOption('2').click();

    http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/estimate',
    ).flush(
      { code: 400, message: 'پلن شما هنوز شروع نشده؛ ابتدا اتصال برقرار کنید' },
      { status: 400, statusText: 'Bad Request' },
    );
    await drain();

    expect(component.color).toBe('secondary');
    expect(component.cost).toBe('--');

    // the stream survived the error: the next pick quotes again
    userOption('3').click();

    flushEstimate(310, 100, {
      accountId: 7,
      planId: 1,
      gigabytes: 50,
      simultaneousUserCount: 3,
    });

    expect(component.renewal.simultaneousUserCount).toBe(3);
    expect(component.cost).toBe(printMoney(310));
    expect(component.color).toBe('primary');
  });

  it('a bandwidth-constrained plan renders the fourth axis seeded from the account (Docs/36)', async () => {
    const [harness, component] = await openRenewal(false, {
      plans: [BANDWIDTH_PLAN],
      planInfoBandwidth: 40,
      estimateBody: {
        accountId: 7,
        planId: 2,
        gigabytes: 50,
        simultaneousUserCount: 1,
        bandwidth: 40,
      },
    });
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;

    expect(component.bandwidthConstrained).toBeTrue();
    expect(component.bandwidthOptions).toEqual([10, 20, 30, 40, 50, 60, 70, 80, 90, 100]);

    // the account's current 40 Mbps seeds the axis (Docs/34 D9)
    expect(component.selectedBandwidth).toBe(40);

    // the fourth axis renders under its own label and both spread rows
    // show their picks
    const labels = Array.from(element.querySelectorAll('label')).map(label => label.textContent?.trim());
    expect(labels).toContain('پهنای‌باند:');
    const picked = Array.from(element.querySelectorAll<HTMLButtonElement>('.axis-row:not(.ribbon) button.axis-button.selected'))
      .map(button => button.textContent?.trim());
    expect(picked).toContain('40');
    expect(picked).toContain('1');
  });

  it('picking a bandwidth option quotes on it', async () => {
    const [harness, component] = await openRenewal(false, {
      plans: [BANDWIDTH_PLAN],
      estimateBody: {
        accountId: 7,
        planId: 2,
        gigabytes: 50,
        simultaneousUserCount: 1,
        bandwidth: 10,
      },
    });
    await harness.detectChanges();

    // no plan-info bandwidth: the axis default is the plan's base
    expect(component.selectedBandwidth).toBe(10);

    const element = harness.fixture.nativeElement as HTMLElement;
    const option = Array.from(element.querySelectorAll<HTMLButtonElement>('.axis-row:not(.ribbon) button.axis-button'))
      .find(button => button.textContent?.trim() === '60')!;
    option.click();

    flushEstimate(410, 100, {
      accountId: 7,
      planId: 2,
      gigabytes: 50,
      simultaneousUserCount: 1,
      bandwidth: 60,
    });

    expect(component.renewal.bandwidth).toBe(60);
    expect(component.cost).toBe(printMoney(410));
  });

  it('the renewal payload carries the picked bandwidth axis (Docs/36)', async () => {
    const [harness, component] = await openRenewal(false, {
      plans: [BANDWIDTH_PLAN],
      planInfoBandwidth: 40,
      estimateBody: {
        accountId: 7,
        planId: 2,
        gigabytes: 50,
        simultaneousUserCount: 1,
        bandwidth: 40,
      },
    });

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/renewal',
    );
    expect(request.request.body).toEqual({
      accountId: 7,
      planId: 2,
      gigabytes: 50,
      simultaneousUserCount: 1,
      bandwidth: 40,
    });

    request.flush(
      { code: 200, data: { invoiceCode: 9016, currentPrice: 230 } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    expect(router.url).toBe('/payment?invoice=9016');
  });

  it('an open bandwidth axis renders no row and stays out of the payloads (Docs/36)', async () => {
    const [harness, component] = await openRenewal();
    await harness.detectChanges();

    const element = harness.fixture.nativeElement as HTMLElement;

    expect(component.bandwidthConstrained).toBeFalse();
    expect(component.bandwidthOptions).toEqual([]);

    // the axis form label never renders — only the plan card mentions the
    // open axis in its range line
    const labels = Array.from(element.querySelectorAll('label')).map(label => label.textContent?.trim());
    expect(labels).not.toContain('پهنای‌باند:');
  });

  it('a first purchase estimates and submits with the realm and the plan (no account)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // a panel user without a VPN account buys the first one (Docs/22 D9);
    // Docs/42: its namespace root differs from the panel username — the
    // form must base the username on it
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'alias',
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig();
    await drain();

    // the suggestion basing on the prefix (the wire stays full usernames)
    http.expectOne('/api/plan/suggest-username').flush(
      { code: 200, data: 'alias' },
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

    // Docs/42 + Docs/38 phase 1: the username field is a CoreUI input-group
    // whose prepend carries the prefix and whose input edits the suffix only
    await harness.detectChanges();
    const group = (harness.fixture.nativeElement as HTMLElement)
      .querySelector('.input-group') as HTMLElement | null;
    const usernameInput = group!.querySelector('input.form-control') as HTMLInputElement;
    expect(group!.querySelector('.input-group-text')!.textContent!.trim()).toBe('alias');
    expect(usernameInput.value).toBe('');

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

    // a typed suffix composes back onto the prefix on the wire (Docs/42 D8)
    usernameInput.value = 'shop';
    usernameInput.dispatchEvent(new Event('input'));
    await harness.detectChanges();

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/new-account',
    );
    expect(request.request.body).toEqual({
      username: 'aliasshop',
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

  it('a frozen new-account key keeps the first-purchase form closed (Docs/42)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // the capable user, the app-level freeze on: the register -> buy
    // journey stays closed — no suggestion, no first-purchase form
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig(false);
    await drain();

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    expect(component.mode).toBe('unavailable');
    expect(component.canStartNewAccount).toBeFalse();

    // no username was suggested — nothing to buy
    http.expectNone((req) => req.url.includes('/api/plan/suggest-username'));

    // the mode toggle never renders without the capability
    await harness.detectChanges();
    const element = harness.fixture.nativeElement as HTMLElement;
    expect(element.querySelectorAll('input[name="renewalMode"]').length).toBe(0);
  });

  it('the freeze does not close the admin\'s own first-purchase form (Docs/42 D9)', async () => {
    const harness = await RouterTestingHarness.create();
    const component = await harness.navigateByUrl('/renewal', RenewalComponent);

    // the admin keeps the tool while the freeze is on, exactly like the
    // server's exemption
    http.expectOne('/api/account/get-user').flush(
      {
        code: 200,
        data: {
          username: 'main',
          fullname: 'Main',
          email: 'main@test.local',
          balance: 0,
          type: 4,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          isManager: true,
          isAdmin: true,
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig(false);
    await drain();

    http.expectOne('/api/plan/suggest-username').flush(
      { code: 200, data: 'main' },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    expect(component.mode).toBe('new-account');
    expect(component.canStartNewAccount).toBeTrue();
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
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub: { username: 'sub', fullname: 'Sub', email: 's@t.l' },
          },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig();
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

  /// Docs/44: a foreign target with no VPN account, viewed by a capable
  /// actor — the on-behalf first purchase.
  async function openOnBehalfFirstPurchase(
    options: { targetPrefix?: string | null; allowNewAccount?: boolean; manager?: boolean } = {},
  ): Promise<[RouterTestingHarness, RenewalComponent]> {
    localStorage.setItem('user|target', JSON.stringify('sub'));
    const manager = options.manager ?? false;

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
          type: manager ? 3 : 4,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          isManager: true,
          isAdmin: !manager,
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub: {
              username: 'sub',
              fullname: 'Sub',
              email: 's@t.l',
              accountPrefix: options.targetPrefix === undefined ? 'sub' : options.targetPrefix,
            },
          },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig(options.allowNewAccount ?? true);
    await drain();

    // the target's (empty) account list lands and decides the mode
    http.expectOne(
      (req) => req.url === '/api/vpn/accounts' && req.params.get('target') === 'sub',
    ).flush({ code: 200, data: [] }, { status: 200, statusText: 'OK' });
    await drain();

    http.expectOne('/api/plan/realms').flush(
      { code: 200, data: [{ id: 1, name: 'R1', title: 'سرور یکم', isSelectable: true }] },
      { status: 200, statusText: 'OK' },
    );
    http.expectOne('/api/basics/prices').flush(
      { code: 200, data: [] },
      { status: 200, statusText: 'OK' },
    );
    await drain();

    return [harness, component];
  }

  it('an admin opens the on-behalf first purchase and buys for the target (Docs/44)', async () => {
    const [harness, component] = await openOnBehalfFirstPurchase();

    expect(component.mode).toBe('new-account');
    expect(component.canStartNewAccount).toBeTrue();
    expect(component.onBehalfTarget).toBe('sub');

    // the suggestion bases on the target's namespace, named on the wire
    http.expectOne(
      (req) => req.url === '/api/plan/suggest-username' && req.params.get('target') === 'sub',
    ).flush({ code: 200, data: 'sub' }, { status: 200, statusText: 'OK' });
    await drain();

    // the prepend is the target's prefix, not the acting admin's
    expect(component.accountPrefix).toBe('sub');
    expect(component.newAccount.username).toBe('sub');
    expect(component.newAccount.target).toBe('sub');

    component.selectRealm(1);

    http.expectOne(
      (req) => req.url === '/api/plan/plans' && req.params.get('realmId') === '1'
        && req.params.get('target') === 'sub' && !req.params.has('accountId'),
    ).flush({ code: 200, data: [WEBSITE_PLAN] }, { status: 200, statusText: 'OK' });
    await drain();

    // Docs/34 D3: the estimate prices exactly the purchase — target included
    flushEstimate(180, 100, {
      realmId: 1,
      target: 'sub',
      planId: 1,
      gigabytes: 25,
      simultaneousUserCount: 1,
    });

    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/plan/new-account',
    );
    expect(request.request.body).toEqual({
      username: 'sub',
      realmId: 1,
      target: 'sub',
      planId: 1,
      gigabytes: 25,
      simultaneousUserCount: 1,
    });

    request.flush(
      { code: 200, data: { invoiceCode: 9018, currentPrice: 0, payer: 'sub' } },
      { status: 200, statusText: 'OK' },
    );
    await new Promise(resolve => setTimeout(resolve, 0));
    await harness.fixture.whenStable();

    // the invoice belongs to the payer (the target) — the payment page
    // opens in its view (Docs/29)
    expect(router.url).toBe('/payment?invoice=9018&target=sub');
  });

  it('a capable actor facing a prefix-less target gets the actionable hint (Docs/44)', async () => {
    const [harness, component] = await openOnBehalfFirstPurchase({ targetPrefix: null });

    // the target's missing prefix is the only blocker: the form stays
    // closed with the hint instead of failing on submit
    expect(component.mode).toBe('unavailable');
    expect(component.canStartNewAccount).toBeFalse();
    expect(component.targetPrefixMissing).toBeTrue();

    await harness.detectChanges();
    const element = harness.fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('برای ساخت اکانت جدید برای این کاربر، ابتدا ادمین باید برای او پیشوند اکانت تعیین کند.');

    // no username was suggested — nothing to buy
    http.expectNone((req) => req.url.includes('/api/plan/suggest-username'));
  });

  it('the freeze keeps the admin\'s on-behalf tool open (Docs/42 D9, Docs/44)', async () => {
    // admin: exempt — the on-behalf form opens while frozen
    const [, component] = await openOnBehalfFirstPurchase({ allowNewAccount: false });

    expect(component.mode).toBe('new-account');
    expect(component.canStartNewAccount).toBeTrue();

    http.expectOne(
      (req) => req.url === '/api/plan/suggest-username' && req.params.get('target') === 'sub',
    ).flush({ code: 200, data: 'sub' }, { status: 200, statusText: 'OK' });
    await drain();
  });

  it('the freeze closes the manager\'s on-behalf form without the prefix hint (Docs/42 D9)', async () => {
    // manager: the freeze stops its dependent issuance — closed, and the
    // blocker is the freeze, not the prefix (no hint)
    const [harness, component] = await openOnBehalfFirstPurchase({ allowNewAccount: false, manager: true });

    expect(component.mode).toBe('unavailable');
    expect(component.canStartNewAccount).toBeFalse();
    expect(component.targetPrefixMissing).toBeFalse();

    // the plain no-accounts message, not the prefix hint
    await harness.detectChanges();
    const element = harness.fixture.nativeElement as HTMLElement;
    expect(element.textContent).toContain('این کاربر اکانت VPN ندارد.');
    expect(element.textContent).not.toContain('پیشوند اکانت تعیین کند');

    // no username was suggested — nothing to buy
    http.expectNone((req) => req.url.includes('/api/plan/suggest-username'));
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
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: {
            main: { username: 'main', fullname: 'Main', email: 'm@t.l' },
            sub: { username: 'sub', fullname: 'Sub', email: 's@t.l' },
          },
          accounts: [{ id: 7, username: 'main', realmId: 1, realmName: 'R1', status: 0, created: 0 }],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig();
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
          type: 2,
          canRenew: true,
          canCreateAccount: true,
          accountPrefix: 'main',
          targetArea: { main: { username: 'main', fullname: 'Main', email: 'm@t.l' } },
          accounts: [],
        },
      },
      { status: 200, statusText: 'OK' },
    );
    flushAppConfig();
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
    // the website plan: traffic and users constrained, days and bandwidth
    // open (Docs/34 D7, Docs/36)
    expect(plan_card.textContent).toContain('مدت: طبق پلن');
    expect(plan_card.textContent).toContain('ترافیک: ۲۵ GB تا ۳۰۰ GB');
    expect(plan_card.textContent).toContain('کاربر همزمان: 1 تا 8');
    expect(plan_card.textContent).toContain('پهنای‌باند: طبق پلن');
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
