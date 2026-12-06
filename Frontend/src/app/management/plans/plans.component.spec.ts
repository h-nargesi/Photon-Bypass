import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { By } from '@angular/platform-browser';
import { API_BASE_URL } from '../../@services';
import { PlansComponent } from './plans.component';
import { PricingPlanRow } from './plans.service';

describe('PlansComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<PlansComponent>;
  let component: PlansComponent;

  const plan_row = (over: Partial<PricingPlanRow> = {}): PricingPlanRow => ({
    id: 5,
    groupId: 1,
    groupCode: 'website',
    groupTitle: 'وب سایت',
    name: 'basic',
    title: 'پایه',
    description: '',
    calculatorCode: 'script',
    active: true,
    startsOnFirstAuth: false,
    isSystem: false,
    daysBase: 30,
    daysCeiling: 90,
    trafficBase: 25 * 2 ** 30,
    trafficCeiling: 300 * 2 ** 30,
    connectionsBase: null,
    connectionsCeiling: null,
    bandwidthBase: null,
    bandwidthCeiling: null,
    realmIds: [1, 3],
    createdTitle: '۱۴۰۵',
    ...over,
  });

  const ok = { status: 200, statusText: 'OK' } as const;

  /// the initial load: the plan list plus the two pickers of the form
  const flush_init = (rows: PricingPlanRow[]) => {
    flush_plans(rows);
    http.expectOne((req) => req.method === 'GET' && req.url === '/api/realm/list')
      .flush(
        {
          code: 200,
          data: [
            { id: 1, name: 'Realm-LO-1', title: 'سرور تست ۱', isActive: true, created: 0, createdTitle: '' },
            { id: 3, name: 'Realm-LO-2', title: null, isActive: true, created: 0, createdTitle: '' },
          ],
        },
        ok,
      );
    http.expectOne((req) => req.method === 'GET' && req.url === '/api/user-group/list')
      .flush(
        {
          code: 200,
          data: [{ id: 1, code: 'website', title: 'وب سایت', threshold: null, isSystem: true, createdTitle: '' }],
        },
        ok,
      );
  };

  /// the reload after a successful save/delete: only the plan list returns
  const flush_plans = (rows: PricingPlanRow[]) => {
    http.expectOne((req) => req.method === 'GET' && req.url === '/api/pricing-plan/list')
      .flush({ code: 200, data: rows }, ok);
  };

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
    fixture = TestBed.createComponent(PlansComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => http.verify());

  it('lists plans and marks the website plan as system', () => {
    fixture.detectChanges();
    flush_init([plan_row(), plan_row({ id: 1, name: 'website', isSystem: true, title: 'ترافیکی' })]);
    fixture.detectChanges();

    expect(component.rows.length).toBe(2);
    expect(component.rows[0].isSystem).toBeFalse();
    expect(component.rows[1].isSystem).toBeTrue();
  });

  it('pre-fills the edit form with GB traffic and the realm set', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.openEdit(component.rows[0]);

    // bytes on the wire, GB in the form (Docs/24 D8)
    expect(component.traffic_base).toBe('25');
    expect(component.traffic_ceiling).toBe('300');
    expect(component.days_base).toBe('30');
    expect(component.realm_state[1]).toBeTrue();
    expect(component.realm_state[3]).toBeTrue();
    expect(component.realm_state[2]).toBeUndefined();
    // create-only fields stay untouched on edit
    expect(component.editing?.id).toBe(5);
  });

  it('saves a new plan with the axes converted to bytes', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.name = 'alpha';
    component.title = 'پایه';
    component.description = '';
    component.days_base = '30';
    component.days_ceiling = '90';
    component.traffic_base = '25';
    component.traffic_ceiling = '300';
    component.realm_state[3] = true;
    component.calculator_code = 'script';

    component.save();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/save');
    expect(request.request.body).toEqual({
      groupId: 1,
      name: 'alpha',
      title: 'پایه',
      description: '',
      calculatorCode: 'script',
      active: true,
      // Docs/39: the first-auth lifecycle rides the save payload
      startsOnFirstAuth: false,
      activationDeadlineDays: null,
      daysBase: 30,
      daysCeiling: 90,
      trafficBase: 25 * 2 ** 30,
      trafficCeiling: 300 * 2 ** 30,
      connectionsBase: null,
      connectionsCeiling: null,
      bandwidthBase: null,
      bandwidthCeiling: null,
      realmIds: [3],
    });
    request.flush({ code: 200 }, ok);
    flush_plans([plan_row({ name: 'alpha' })]);
    expect(component.visible).toBeFalse();
  });

  it('saves a first-auth plan with its activation deadline (Docs/39)', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.name = 'fa-plan';
    component.title = 'شروع با اولین اتصال';
    component.description = '';
    component.days_base = '30';
    component.days_ceiling = '90';
    component.calculator_code = 'script';
    component.starts_on_first_auth = true;
    component.activation_deadline = '14';
    fixture.detectChanges();

    // Docs/38 D4: the new boolean is a form-switch, and the deadline is a labeled field
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('#plan-first-auth')!.closest('c-form-check')!.classList).toContain('form-switch');
    expect(root.querySelector('label[for="plan-activation-deadline"].form-label')).not.toBeNull();

    component.save();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/save');
    expect(request.request.body).toEqual({
      groupId: 1,
      name: 'fa-plan',
      title: 'شروع با اولین اتصال',
      description: '',
      calculatorCode: 'script',
      active: true,
      startsOnFirstAuth: true,
      activationDeadlineDays: 14,
      daysBase: 30,
      daysCeiling: 90,
      trafficBase: null,
      trafficCeiling: null,
      connectionsBase: null,
      connectionsCeiling: null,
      bandwidthBase: null,
      bandwidthCeiling: null,
      realmIds: [],
    });
    request.flush({ code: 200 }, ok);
    flush_plans([plan_row({ name: 'fa-plan' })]);
    expect(component.visible).toBeFalse();
  });

  it('asks before deleting a plan and deletes it on the confirmation only', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.askRemove(component.rows[0]);

    // the first click only opens the confirmation
    expect(component.confirm_visible).toBeTrue();
    expect(component.deleting?.name).toBe('basic');
    http.expectNone((req) => req.method === 'POST' && req.url === '/api/pricing-plan/delete');

    component.remove();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/delete');
    expect(request.request.body).toEqual({ id: 5 });
    request.flush({ code: 200 }, ok);
    flush_plans([]);

    expect(component.confirm_visible).toBeFalse();
  });

  it('a refused save keeps the modal open and does not reload', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.name = 'alpha';
    component.title = 'پایه';
    component.days_base = '30';
    component.days_ceiling = '100';
    component.calculator_code = 'script';

    component.save();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/save');

    // the exception path of Docs/32: a camelCase business error on HTTP 400 —
    // the message itself surfaces through the global toast pipeline
    request.flush(
      { code: 400, message: 'محدودهٔ روزهای پلن نامعتبر است!', developer: null },
      { status: 400, statusText: 'Bad Request' },
    );

    expect(component.visible).toBeTrue();
    expect(component.busy).toBeFalse();
    http.expectNone((req) => req.method === 'GET' && req.url === '/api/pricing-plan/list');
  });

  it('never asks to delete the website plan', () => {
    fixture.detectChanges();
    flush_init([plan_row({ name: 'website', isSystem: true })]);
    fixture.detectChanges();

    component.askRemove(component.rows[0]);

    expect(component.confirm_visible).toBeFalse();
  });

  it('runs the calculator test on the draft script with GB converted to bytes', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.calculator_code = 'script';
    component.tester_open = true;
    component.test_users = '2';
    component.test_traffic = '25';
    component.test_state_days = '30';

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    // empty tester fields mean unset axes, the traffic form is GB (Docs/24 D8)
    expect(request.request.body).toEqual({
      calculatorCode: 'script',
      groupId: 1,
      planId: 0,
      users: 2,
      days: null,
      trafficBytes: 25 * 2 ** 30,
      bandwidth: null,
      stateUsers: null,
      stateDays: 30,
      stateTrafficBytes: null,
      stateBandwidth: null,
    });
    request.flush({ code: 200, data: { price: 120, days: 30 } }, ok);
  });

  it('a typed number reaches the payload — the number inputs deliver numbers, not strings', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.calculator_code = 'script';
    component.tester_open = true;
    // the real input[type=number] writes through Angular's NumberValueAccessor,
    // so after typing the model holds a number — axis() must accept both shapes
    component.test_users = 2 as unknown as string;
    component.test_traffic = 25 as unknown as string;

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    expect(request.request.body.users).toBe(2);
    expect(request.request.body.trafficBytes).toBe(25 * 2 ** 30);
    request.flush({ code: 200, data: { price: 120 } }, ok);
  });

  it('typing into the number input flows through the value accessor into the payload', () => {
    fixture.detectChanges();
    flush_init([]);
    fixture.detectChanges();

    component.openCreate();
    component.group = '1';
    component.calculator_code = 'script';
    component.tester_open = true;
    fixture.detectChanges();

    // the real DOM path: the typed text is parsed by Angular's
    // NumberValueAccessor before it reaches the model
    const users_input = fixture.debugElement.query(By.css('#test-users'))!.nativeElement as HTMLInputElement;
    users_input.value = '2';
    users_input.dispatchEvent(new Event('input'));

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    expect(request.request.body.users).toBe(2);
    request.flush({ code: 200, data: { price: 120 } }, ok);
  });

  it('the test of an edited plan carries the row id and its group', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.openEdit(component.rows[0]);
    component.tester_open = true;

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    expect(request.request.body.planId).toBe(5);
    expect(request.request.body.groupId).toBe(1);
    expect(request.request.body.calculatorCode).toBe('script');
    request.flush({ code: 200, data: { price: 120 } }, ok);
  });

  it('a successful probe renders every axis with null meaning unlimited', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.openEdit(component.rows[0]);
    component.tester_open = true;

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    request.flush(
      { code: 200, data: { price: 120, days: 45, connections: null, trafficBytes: null, bandwidth: null } },
      ok,
    );
    fixture.detectChanges();

    expect(component.quote?.price).toBe(120);
    expect(component.testing).toBeFalse();
    // a null axis prints «نامحدود», never a raw number; a set one keeps
    // Persian digits like the money and traffic rows
    expect(fixture.nativeElement.textContent).toContain('نامحدود');
    expect(fixture.nativeElement.textContent).toContain('۴۵');
    expect(fixture.nativeElement.textContent).not.toContain('45');
  });

  it('the burst axis of the probe prints its number, null means no burst', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.openEdit(component.rows[0]);
    component.tester_open = true;

    component.run_test();

    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    // a combined plan (Docs/37): base 4 / burst 8
    request.flush(
      { code: 200, data: { price: 120_000, days: 30, bandwidth: 4, bandwidthBurst: 8 } },
      ok,
    );
    fixture.detectChanges();

    // the set burst keeps Persian digits like every plain axis
    expect(fixture.nativeElement.textContent).toContain('۸');
    expect(component.quote?.bandwidthBurst).toBe(8);

    // and a burst-less quote prints the label, never a number
    component.run_test();
    const plain = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    plain.flush({ code: 200, data: { price: 120, days: 30, bandwidth: 4, bandwidthBurst: null } }, ok);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('بدون burst');
    expect(fixture.nativeElement.textContent).not.toContain('۸');
  });

  it('a failed probe clears the result panel through the global toast', () => {
    fixture.detectChanges();
    flush_init([plan_row()]);
    fixture.detectChanges();

    component.openEdit(component.rows[0]);
    component.tester_open = true;

    component.run_test();
    const request = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    request.flush({ code: 200, data: { price: 120, days: 30 } }, ok);

    // a broken draft script: the business error of Docs/32 on the exception path
    component.run_test();
    const failed = http.expectOne((req) => req.method === 'POST' && req.url === '/api/pricing-plan/test');
    failed.flush(
      { code: 400, message: 'کد محاسبه‌گر پلن کامپایل نشد!', developer: null },
      { status: 400, statusText: 'Bad Request' },
    );

    expect(component.quote).toBeUndefined();
    expect(component.testing).toBeFalse();
  });

  it('wraps the table, spins in the header while loading, and shows the empty row only afterwards (Docs/38 phase 7)', () => {
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    expect(el.textContent).not.toContain('پلنی ثبت نشده است.');

    flush_init([plan_row()]);
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.querySelector('div.plans-table table')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();
    expect(el.textContent).not.toContain('پلنی ثبت نشده است.');

    component.reload();
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).not.toBeNull();
    flush_plans([]);
    fixture.detectChanges();
    expect(el.querySelector('c-card-header c-spinner')).toBeNull();
    expect(el.textContent).toContain('پلنی ثبت نشده است.');
  });
});
