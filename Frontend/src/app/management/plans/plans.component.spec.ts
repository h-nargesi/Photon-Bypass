import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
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
});
