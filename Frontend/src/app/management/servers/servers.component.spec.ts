import { HttpRequest, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { provideRouter } from '@angular/router';
import {
  OperatingSystem,
  RealmRow,
  ServerConfigModel,
  ServerConnectionReport,
  ServerFeature,
  ServerRow,
  SERVER_CONFIG_MASK,
  ServerTransport,
} from '../../@models';
import { API_BASE_URL, BYTES_PER_GIGABYTE, printCapacity } from '../../@services';
import { ServersComponent } from './servers.component';

describe('ServersComponent (Docs/20 phase 6)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<ServersComponent>;
  let component: ServersComponent;

  const rows: ServerRow[] = [
    {
      id: 7,
      isActive: true,
      realmId: 1,
      realm: 'main',
      ipAddress: '10.0.0.1',
      name: 'nas-1',
      domainName: 'nas1.example.com',
      capacityBytes: 200 * BYTES_PER_GIGABYTE,
      osType: OperatingSystem.Mikrotik,
      features: ServerFeature.UserManager | ServerFeature.Ovpn,
      hasConfig: true,
      transport: 'SshTunnel',
      created: 1700000000000,
      createdTitle: '۱۴۰۲/۰۸/۰۱',
    },
  ];

  const OPENSSH_KEY =
    '-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtZW\nQ255MTkAAAAA\n-----END OPENSSH PRIVATE KEY-----';

  /// What the config endpoint returns for a tunnel row: the secrets masked, no `privateKey` entry.
  const maskedConfig = (): ServerConfigModel => ({
    hasConfig: true,
    hasSshKey: true,
    config: {
      transport: 'SshTunnel',
      sshConfig: { username: 'panel', port: 22, passPhrase: SERVER_CONFIG_MASK, hostKeySha256: 'SHA256:AAAA' },
      webApiConfig: { hostName: '127.0.0.1', port: 2053, username: 'admin', password: SERVER_CONFIG_MASK },
    },
  });

  const flushList = (realms: RealmRow[] = []) => {
    http
      .expectOne(
        req => req.method === 'GET' && req.url === '/api/server/list',
      )
      .flush({ code: 200, data: rows }, { status: 200, statusText: 'OK' });
    http
      .expectOne(
        req => req.method === 'GET' && req.url === '/api/realm/list',
      )
      .flush({ code: 200, data: realms }, { status: 200, statusText: 'OK' });
  };

  const OK = { status: 200, statusText: 'OK' };

  /** Opens the config modal of row 7 and answers the masked read. */
  const openConfig = (model: ServerConfigModel = maskedConfig()) => {
    component.openConfig(rows[0]);
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/server/config?id=7')
      .flush({ code: 200, data: model }, OK);
  };

  /** A chosen file input: the file is read in the browser, so a stub with `text()` is enough. */
  const keyEvent = (text: string, name = 'panel.key'): { event: Event; input: { value: string } } => {
    const input = { value: 'C:\\fakepath\\' + name, files: [{ name, text: () => Promise.resolve(text) }] };
    return { event: { target: input } as unknown as Event, input };
  };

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
    fixture = TestBed.createComponent(ServersComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('the create form is scalars only: no transport selector, no config box, no key row', () => {
    fixture.detectChanges();
    flushList([
      { id: 1, name: 'main', title: 'سرور اصلی', isActive: true, capacityOverrideBytes: null, created: 0, createdTitle: '' },
      { id: 2, name: 'old', title: null, isActive: false, capacityOverrideBytes: 0, created: 0, createdTitle: '' },
    ]);

    component.openCreate();
    fixture.detectChanges();

    const modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-form');
    const text: string = modal.textContent ?? '';

    expect(modal.querySelector('textarea')).toBeNull();
    expect(modal.querySelector('input[type="file"]')).toBeNull();
    expect(modal.querySelectorAll('select').length).toBe(2); // realm + os: no transport selector either
    expect(text).not.toContain('نحوه‌ی اتصال');
    expect(text).not.toContain('کلید خصوصی SSH');
    expect(text).not.toContain('privateKey');
    // the config and the key come from the config modal after the row exists
    expect(text).toContain('پس از ثبت');
    expect(text).toContain('L2TP');
    expect(text).toContain('IKEv2');
    expect(text).toContain('SSTP');
    expect(text).toContain('OpenVPN');
    expect(text).toContain('V2Ray');
    expect(text).toContain('X-UI');
    expect(text).toContain('UserManager');
    expect(text).toContain('RadiusDesk');
    expect(text).toContain('میکروتیک');
    expect(text).toContain('اوبونتو');
    expect(text).toContain('ظرفیت ترافیک');
    expect(text).toContain('main — سرور اصلی');
    expect(text).toContain('old (غیرفعال)');
    // the footer: two submit buttons, no form test before the row exists
    expect(text).toContain('ثبت و ادامه');
    expect(text).not.toContain('تست اتصال همین فرم');
    expect(fixture.nativeElement.querySelectorAll('input[id^="feature"]').length).toBe(component.feature_flags.length);

    // Docs/38 pattern C: every field is a form-label above its form-control, no input-group label
    const labels = modal.querySelectorAll('label.form-label');
    expect(modal.querySelectorAll('c-input-group').length).toBe(0);
    expect(labels.length).toBe(7); // name, ip, domain, realm, capacity, os, features
    const name_input = modal.querySelector('input[id="serverName"]') as HTMLElement;
    const name_label = labels[0] as HTMLElement;
    expect(name_label.getAttribute('for')).toBe('serverName');
    expect(name_label.getBoundingClientRect().bottom).toBeLessThanOrEqual(name_input.getBoundingClientRect().top);

    // Docs/38 phase 4 (D4): the create form's block hints render as callouts —
    // the capacity hint and the config-after-create note
    const callouts = modal.querySelectorAll('c-callout');
    expect(callouts.length).toBe(2);
    expect(callouts[0]!.classList).toContain('callout-secondary');

    component.feature_state[ServerFeature.Xui] = true;
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('سقف تعداد کاربر');

    component.feature_state[ServerFeature.L2tp] = true;
    expect(component.selectedFeatures() & ServerFeature.L2tp).toBe(ServerFeature.L2tp);
  });

  it('a short window scrolls the server form so the last fields stay inside the dialog', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    fixture.detectChanges();

    const modal = fixture.nativeElement.querySelector('c-modal.server-form') as HTMLElement;
    const dialog = modal.querySelector('.modal-dialog') as HTMLElement;
    const content = modal.querySelector('.modal-content') as HTMLElement;
    const body = modal.querySelector('.modal-body') as HTMLElement;
    const last_field = modal.querySelector(`input[id="feature${ServerFeature.L2tp}"]`) as HTMLElement;

    // The open animation is a no-op here, so the host stays display:none until shown.
    modal.style.display = 'block';
    modal.style.position = 'relative';
    modal.style.height = '420px';
    dialog.style.height = '400px';
    dialog.style.maxHeight = '400px';

    expect(getComputedStyle(body).overflowY).toBe('auto');
    expect(getComputedStyle(body).minHeight).toBe('0px');
    expect(body.scrollHeight).toBeGreaterThan(body.clientHeight);

    // the bottom fields scroll into view as a whole — nothing of them stays clipped by the dialog
    last_field.scrollIntoView({ block: 'nearest' });
    const contentRect = content.getBoundingClientRect();
    const fieldRect = last_field.getBoundingClientRect();

    expect(fieldRect.height).toBeGreaterThan(0);
    expect(fieldRect.bottom).toBeLessThanOrEqual(contentRect.bottom + 2);
    expect(fieldRect.top).toBeGreaterThanOrEqual(contentRect.top);

    body.scrollTop = body.scrollHeight;
    const hints = modal.querySelectorAll('c-callout');
    const hint = hints[hints.length - 1]!.getBoundingClientRect();

    expect(hint.bottom).toBeLessThanOrEqual(contentRect.bottom + 2);
    expect(hint.top).toBeGreaterThanOrEqual(contentRect.top);
  });

  it('saving a realm sends null for automatic capacity and zero when closed', () => {
    fixture.detectChanges();
    flushList();

    component.openRealmCreate();
    component.realm_name = 'berlin';
    component.realm_title = '  ';
    component.realm_capacity_mode = 'auto';
    component.submitRealm();

    let request = http.expectOne(req => req.method === 'POST' && req.url === '/api/realm/save');
    expect(request.request.body).toEqual({
      id: 0,
      name: 'berlin',
      title: '',
      isActive: true,
      capacityOverrideBytes: null,
    });
    request.flush({ code: 200, message: 'ساخته شد' }, { status: 200, statusText: 'OK' });
    flushList();

    component.openRealmEdit({
      id: 4,
      name: 'berlin',
      title: 'برلین',
      isActive: true,
      capacityOverrideBytes: 0,
      created: 0,
      createdTitle: '',
    });
    expect(component.realm_capacity_mode).toBe('closed');
    component.submitRealm();

    request = http.expectOne(req => req.method === 'POST' && req.url === '/api/realm/save');
    expect(request.request.body['capacityOverrideBytes']).toBe(0);
    expect(request.request.body['id']).toBe(4);
    request.flush({ code: 200, message: 'به‌روز شد' }, { status: 200, statusText: 'OK' });
    flushList();
  });

  it('an empty manual realm capacity does not post zero', () => {
    fixture.detectChanges();
    flushList();

    component.openRealmCreate();
    component.realm_name = 'berlin';
    component.realm_capacity_mode = 'manual';
    component.realm_capacity_gigabytes = undefined;
    component.submitRealm();

    http.expectNone(req => req.method === 'POST' && req.url === '/api/realm/save');
  });

  it('loads the server list', () => {
    fixture.detectChanges();

    // Docs/38 phase 8: both lists use a card header; only the server list has a
    // loading flag, so only its header spins, and neither table carries Material elevation
    const el = fixture.nativeElement as HTMLElement;
    const headers = el.querySelectorAll('c-card-header');
    expect(headers.length).toBe(2);
    expect(headers[0].querySelector('c-spinner')).toBeNull();
    expect(headers[1].querySelector('c-spinner')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();

    flushList();

    expect(component.rows.length).toBe(1);
    expect(component.featureTitles(rows[0])).toEqual(['UserManager', 'OpenVPN']);
  });

  it('the list renders the capacity as a formatted value, never the raw bytes (Docs/24 D3)', () => {
    fixture.detectChanges();
    flushList();
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;

    expect(text).toContain(printCapacity(200 * BYTES_PER_GIGABYTE));
    expect(text).toContain('GB');
    expect(text).not.toContain(String(rows[0].capacityBytes));
  });

  it('toggle-active posts the two-way lifecycle flag', () => {
    fixture.detectChanges();
    flushList();

    component.toggleActive(rows[0]);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/set-active',
    );
    expect(request.request.body).toEqual({ id: 7, active: false });
    request.flush(
      { code: 200, message: 'غیرفعال شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('create posts the scalars only — never a config or a key', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.name = 'nas-2';
    component.ip_address = ' 10.0.0.2 ';
    component.domain_name = 'nas2.example.com';
    component.realm_id = 2;
    component.capacity_gigabytes = 200;
    component.os_type = OperatingSystem.Ubuntu;
    component.feature_state[ServerFeature.Xui] = true;
    component.feature_state[ServerFeature.V2ray] = true;
    component.feature_state[ServerFeature.L2tp] = true;
    component.max_clients = 50;
    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/create',
    );
    expect(request.request.body).toEqual({
      id: 0,
      realmId: 2,
      ipAddress: '10.0.0.2',
      name: 'nas-2',
      domainName: 'nas2.example.com',
      capacityBytes: 200 * BYTES_PER_GIGABYTE,
      maxClients: 50,
      osType: OperatingSystem.Ubuntu,
      features: ServerFeature.Xui | ServerFeature.V2ray | ServerFeature.L2tp,
    });
    expect('config' in request.request.body).toBeFalse();
    expect('sshKey' in request.request.body).toBeFalse();
    request.flush(
      { code: 200, message: 'ساخته شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
    expect(component.edit_visible).toBeFalse();
  });

  // --- edit modal: scalars only, the config has its own modal (Docs/20 D4) ---

  it('edit pre-fills the capacity in gigabytes and keeps the stored bytes on an unrelated edit', () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(rows[0]);
    expect(component.capacity_gigabytes).toBe(200);

    // a value that is not a whole gigabyte: the pre-fill is not rounded, so the
    // domain edit below cannot shift the stored figure
    const odd_row: ServerRow = { ...rows[0], id: 9, capacityBytes: 1_073_741_825 };

    component.openEdit(odd_row);
    expect(component.capacity_gigabytes).toBe(1_073_741_825 / BYTES_PER_GIGABYTE);

    component.domain_name = 'odd.example.com';
    component.submit();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/update',
    );
    expect(request.request.body['id']).toBe(9);
    expect(request.request.body['capacityBytes']).toBe(1_073_741_825);
    expect(request.request.body['domainName']).toBe('odd.example.com');
    expect(request.request.body['config']).toBeUndefined();
    expect(request.request.body['sshKey']).toBeUndefined();
    request.flush(
      { code: 200, message: 'ذخیره شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  it('the edit modal shows the config as chips: the stored transport, the has-config state and the way to the config modal', () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(rows[0]);
    fixture.detectChanges();

    const modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-form');

    expect(modal.querySelector('textarea')).toBeNull();
    expect(modal.querySelector('input[type="file"]')).toBeNull();
    expect(modal.querySelectorAll('select').length).toBe(2); // realm + os: no transport selector either
    expect(component.config_text).toBe('');
    expect(component.transport).toBe(ServerTransport.Direct);

    const text: string = modal.textContent ?? '';

    expect(text).toContain('نحوه‌ی اتصال');
    expect(text).toContain('تانل SSH (SshTunnel)'); // the transport chip of a tunnel row
    expect(text).toContain('نحوه‌ی اتصال بخشی از کانفیگ است');
    expect(text).toContain('کانفیگ دارد');
    expect(text).toContain('کانفیگ سرور');
    expect(text).not.toContain('کلید خصوصی SSH'); // the key row is the config modal's
    expect(text).toContain('تست اتصال همین فرم'); // the edit body keeps the form test
    expect(text).toContain('ثبت و ادامه');

    // the form test moved from the footer into the body: its own row beside the
    // config button, separate from the chips row above (info row ≠ action row)
    const footer = modal.querySelector('c-modal-footer') as HTMLElement;
    const buttons = Array.from(modal.querySelectorAll<HTMLElement>('button'));
    const config_button = buttons.find(button => button.textContent?.includes('کانفیگ سرور'));
    const test_button = buttons.find(button => button.textContent?.includes('تست اتصال همین فرم'));
    const chips_row = modal.querySelector('c-badge.bg-warning')?.closest('div.d-flex');

    expect(footer.textContent).not.toContain('تست اتصال همین فرم');
    expect(config_button?.closest('div.d-flex')).toBe(test_button?.closest('div.d-flex'));
    expect(chips_row).not.toBe(test_button?.closest('div.d-flex'));

    // the chips carry their color: tunnel transport → warning, has-config → success
    const transport_chip = modal.querySelector('c-badge.bg-warning');
    const config_chip = modal.querySelector('c-badge.bg-success');

    expect(transport_chip?.textContent).toContain('تانل SSH (SshTunnel)');
    expect(config_chip?.textContent).toContain('کانفیگ دارد');

    // the row's config-less twin: no transport chip (there is no config to name one),
    // and the no-config chip stays readable — text-dark on bg-light, never white on light
    component.openEdit({ ...rows[0], hasConfig: false, transport: 'Direct' });
    fixture.detectChanges();

    expect(modal.textContent).toContain('بدون کانفیگ');
    expect(modal.querySelector('c-badge.bg-warning')).toBeNull();
    expect(modal.querySelector('c-badge.bg-secondary')).toBeNull();
    const light_chip = modal.querySelector('c-badge.bg-light');
    expect(light_chip?.textContent).toContain('بدون کانفیگ');
    expect(light_chip?.classList.contains('text-dark')).toBeTrue();
  });

  it('the edit modal test posts the scalars against the stored config, and no config is ever sent', () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(rows[0]);
    component.domain_name = 'changed.example.com';
    component.testForm();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/test-connection',
    );

    expect(request.request.body).toEqual({
      id: 7,
      realmId: 1,
      ipAddress: '10.0.0.1',
      name: 'nas-1',
      domainName: 'changed.example.com',
      capacityBytes: rows[0].capacityBytes,
      maxClients: null,
      osType: OperatingSystem.Mikrotik,
      features: rows[0].features,
    });

    http.expectNone(req => req.url === '/api/server/update' || req.url === '/api/server/create');

    request.flush({ code: 200, data: report_of([{ step: 'tcp', passed: true, detail: 'پورت ۲۲' }]) }, OK);

    expect(component.test_state).toBe('passed');
    expect(component.test_visible).toBeTrue();
    expect(component.edit_visible).toBeTrue();
    // the edit modal has no box to write a discovered key into
    expect(component.can_apply_host_key).toBeFalse();
  });

  it('x-ui rows carry the client cap; dropping the Xui bit clears it', () => {
    fixture.detectChanges();
    flushList();

    const xui_row: ServerRow = {
      ...rows[0],
      id: 8,
      features: ServerFeature.Xui | ServerFeature.V2ray,
      maxClients: 12,
    };

    component.openEdit(xui_row);
    expect(component.is_xui).toBeTrue();
    expect(component.max_clients).toBe(12);
    component.submit();

    let request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/update',
    );
    expect(request.request.body['id']).toBe(8);
    expect(request.request.body['maxClients']).toBe(12);
    request.flush(
      { code: 200, message: 'ذخیره شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();

    // the cap is x-ui-only: without the bit the payload clears it (gate off)
    component.openEdit(xui_row);
    component.feature_state[ServerFeature.Xui] = false;
    component.submit();

    request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/update',
    );
    expect(request.request.body['maxClients']).toBeNull();
    request.flush(
      { code: 200, message: 'ذخیره شد' },
      { status: 200, statusText: 'OK' },
    );

    flushList();
  });

  const report_of = (steps: ServerConnectionReport['steps'], host_key?: string): ServerConnectionReport => ({
    passed: steps.every(step => step.passed),
    steps,
    hostKeySha256: host_key,
    machineName: 'PANEL-HOST',
  });

  const report_body = (report: ServerConnectionReport) => ({ code: 200, data: report });

  const TEST_URL = (req: HttpRequest<unknown>) =>
    req.method === 'POST' && req.url === '/api/server/test-connection';

  // --- the config modal's transport selector and the connection test (Docs/25 D3, D8–D9) ---

  it('the tunnel selector fills an empty config box with the tunnel template — no key entry in it', () => {
    fixture.detectChanges();
    flushList();

    openConfig({ hasConfig: false, hasSshKey: false, config: null });
    component.transport = ServerTransport.SshTunnel;
    component.onTransportChange();

    expect(JSON.parse(component.config_text)).toEqual({
      transport: 'SshTunnel',
      sshConfig: {
        username: '',
        port: 22,
        hostKeySha256: 'SHA256:',
      },
      webApiConfig: { hostName: '127.0.0.1', port: 2053, username: '', password: '' },
    });
  });

  it('the selector writes the transport into a config that names none, and back to direct removes it', () => {
    fixture.detectChanges();
    flushList();

    openConfig({ hasConfig: true, hasSshKey: false, config: { sshConfig: { username: 'root' } } });
    component.onConfigChange();

    component.transport = ServerTransport.SshTunnel;
    component.onTransportChange();

    expect(JSON.parse(component.config_text)).toEqual({
      transport: 'SshTunnel',
      sshConfig: { username: 'root' },
    });

    component.transport = ServerTransport.Direct;
    component.onTransportChange();

    expect(JSON.parse(component.config_text)).toEqual({ sshConfig: { username: 'root' } });
  });

  it('a config that names its transport moves the selector', () => {
    fixture.detectChanges();
    flushList();

    openConfig({ hasConfig: true, hasSshKey: false, config: { transport: 'SshTunnel', sshConfig: { username: 'panel' } } });
    expect(component.transport).toBe(ServerTransport.SshTunnel);

    component.config_text = 'not-json';
    component.onConfigChange();

    expect(component.transport).toBe(ServerTransport.SshTunnel);
  });

  it('invalid config json blocks the config-modal test like the save', () => {
    fixture.detectChanges();
    flushList();

    openConfig();
    component.config_text = 'not-json';
    component.testConfig();

    http.expectNone(req => req.method === 'POST' && req.url.startsWith('/api/server/'));
    expect(component.test_visible).toBeFalse();
  });

  it('the row action posts only the id, so the stored configuration is tested', () => {
    fixture.detectChanges();
    flushList();

    component.testRow(rows[0]);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/test-connection',
    );

    expect(request.request.body).toEqual({ id: 7 });

    request.flush(report_body(report_of([
      { step: 'tcp', passed: true },
      { step: 'host-key', passed: false, detail: 'mismatch' },
    ])), OK);

    expect(component.test_state).toBe('failed');
  });

  it('the report renders its steps in order with their details', () => {
    fixture.detectChanges();
    flushList();

    component.testRow(rows[0]);

    http.expectOne(TEST_URL).flush(report_body(report_of([
      { step: 'tcp', passed: true, detail: 'اتصال TCP برقرار شد (پورت ۲۲)' },
      { step: 'host-key', passed: false, detail: 'SHA256:BBBB' },
    ])), OK);
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;

    expect(text).toContain('اتصال برقرار نشد');
    expect(text.indexOf('اتصال TCP به پورت SSH')).toBeLessThan(text.indexOf('کلید میزبان (host key)'));
    expect(text).toContain('اتصال TCP برقرار شد (پورت ۲۲)');
    expect(text).toContain('SHA256:BBBB');
    expect(text).toContain('PANEL-HOST');
  });

  it('a refused request shows the error state instead of a report', () => {
    fixture.detectChanges();
    flushList();

    component.testRow(rows[0]);

    http
      .expectOne(req => req.method === 'POST' && req.url === '/api/server/test-connection')
      .flush({ code: 403, message: 'اجازه ندارید' }, { status: 403, statusText: 'Forbidden' });

    expect(component.test_state).toBe('error');
    expect(component.test_report).toBeUndefined();
  });

  it('a discovered host key of a config-modal test is written into the box (Docs/25 D8)', () => {
    fixture.detectChanges();
    flushList();

    openConfig({
      hasConfig: true,
      hasSshKey: true,
      config: { transport: 'SshTunnel', sshConfig: { username: 'panel', port: 22 } },
    });
    component.testConfig();

    http.expectOne(TEST_URL).flush(report_body(report_of(
      [{ step: 'tcp', passed: true }, { step: 'host-key', passed: true }, { step: 'auth', passed: false }],
      'SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA',
    )), OK);

    expect(component.can_apply_host_key).toBeTrue();

    component.applyHostKey();

    expect(JSON.parse(component.config_text)).toEqual({
      transport: 'SshTunnel',
      sshConfig: {
        username: 'panel',
        port: 22,
        hostKeySha256: 'SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA',
      },
    });
    expect(component.transport).toBe(ServerTransport.SshTunnel);
  });

  it('a host key learned from a stored-row test has no write-back: the stored config is never read', () => {
    fixture.detectChanges();
    flushList();

    openConfig();
    const before = component.config_text;
    component.testRow(rows[0]);

    http.expectOne(TEST_URL).flush(report_body(report_of(
      [{ step: 'tcp', passed: true }, { step: 'host-key', passed: true }, { step: 'auth', passed: false }],
      'SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA',
    )), OK);

    expect(component.can_apply_host_key).toBeFalse();

    component.applyHostKey();

    expect(component.config_text).toBe(before);
  });

  // --- the config modal (Docs/20 D2–D5): masked read, merge on the mask, the key beside the config ---

  it('opening the config modal reads the masked config, moves the selector and reports the stored key', async () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(rows[0]);
    openConfig();
    fixture.detectChanges();

    expect(component.config_visible).toBeTrue();
    expect(component.edit_visible).toBeFalse(); // at most one box-bearing modal is open
    expect(component.config_loading).toBeFalse();
    expect(component.config_unreadable).toBeFalse();
    expect(component.stored_has_key).toBeTrue();
    expect(component.transport).toBe(ServerTransport.SshTunnel);
    expect(JSON.parse(component.config_text)).toEqual(maskedConfig().config);
    expect(component.config_text).not.toContain('privateKey');

    const modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-config');
    const text: string = modal.textContent ?? '';
    const textarea = modal.querySelector('textarea') as HTMLTextAreaElement;

    expect(text).toContain('کانفیگ سرور');
    expect(text).toContain('مقدار •••••• یعنی همان راز ذخیره‌شده');
    expect(text).toContain('ذخیره‌شده: config/7.key');
    // Docs/38 phase 4 (D4): the stored key is reported by a success-tinted callout
    expect(modal.querySelectorAll('c-callout.callout-success').length).toBe(1);
    expect(text).toContain('حذف کلید');
    expect(text).toContain('ذخیره‌ی کانفیگ');
    // ngModel writes the model into the DOM after a microtask
    await fixture.whenStable();

    expect(textarea.value).toBe(component.config_text);
    expect(textarea.value).toContain(SERVER_CONFIG_MASK);
    expect(textarea.value).not.toContain('privateKey');
  });

  it('a row without a config opens an empty box, and an unreadable one a warning', () => {
    fixture.detectChanges();
    flushList();

    openConfig({ hasConfig: false, hasSshKey: false, config: null });
    fixture.detectChanges();

    expect(component.config_unreadable).toBeFalse();
    expect(component.config_text).toBe('');
    expect(component.stored_has_key).toBeFalse();

    let modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-config');

    expect(modal.textContent).toContain('بدون کلید');
    expect(modal.querySelector('.callout-warning')).toBeNull();

    // Docs/20 D6: stored but unreadable → re-enter it here
    openConfig({ hasConfig: true, hasSshKey: false, config: null });
    fixture.detectChanges();

    expect(component.config_unreadable).toBeTrue();
    expect(component.config_text).toBe('');
    expect(component.transport).toBe(ServerTransport.Direct);

    modal = fixture.nativeElement.querySelector('c-modal.server-config');
    expect((modal.querySelector('.callout-warning') as HTMLElement).textContent).toContain('قابل خواندن نیست');
    expect((modal.querySelector('textarea') as HTMLTextAreaElement).value).toBe('');
  });

  it('a refused read closes the config modal', () => {
    fixture.detectChanges();
    flushList();

    component.openConfig(rows[0]);

    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/server/config?id=7')
      .flush({ code: 403, message: 'اجازه ندارید' }, { status: 403, statusText: 'Forbidden' });

    expect(component.config_visible).toBeFalse();
    expect(component.config_loading).toBeFalse();
  });

  it('the config modal saves the box as the config, with the transport the selector added', () => {
    fixture.detectChanges();
    flushList();

    openConfig();

    // box cleared, a JSON without transport pasted on a tunnel row: the selector adds it (scenario 3)
    component.config_text = '{ "sshConfig": { "username": "panel", "port": 22, "hostKeySha256": "SHA256:AAAA" } }';
    component.onConfigChange();
    component.submitConfig();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/set-config',
    );
    expect(request.request.body).toEqual({
      id: 7,
      config: {
        sshConfig: { username: 'panel', port: 22, hostKeySha256: 'SHA256:AAAA' },
        transport: 'SshTunnel',
      },
    });
    request.flush({ code: 200, message: 'کانفیگ سرور ذخیره شد.' }, OK);

    expect(component.config_visible).toBeFalse();
    flushList();
  });

  it('the config modal posts the masks untouched, never a key', () => {
    fixture.detectChanges();
    flushList();

    openConfig();

    // change only the panel port: the masks stay in the box and go out as they are
    const config = JSON.parse(component.config_text);

    config['webApiConfig']['port'] = 8443;
    component.config_text = JSON.stringify(config, null, 2);
    component.submitConfig();

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/set-config',
    );
    expect(request.request.body['id']).toBe(7);
    expect(request.request.body['config']['webApiConfig']).toEqual({
      hostName: '127.0.0.1',
      port: 8443,
      username: 'admin',
      password: SERVER_CONFIG_MASK,
    });
    expect(request.request.body['config']['sshConfig']).toEqual({
      username: 'panel',
      port: 22,
      passPhrase: SERVER_CONFIG_MASK,
      hostKeySha256: 'SHA256:AAAA',
    });
    expect(JSON.stringify(request.request.body)).not.toContain('privateKey');
    expect(request.request.body['sshKey']).toBeUndefined();

    request.flush({ code: 200, message: 'کانفیگ سرور ذخیره شد.' }, OK);
    flushList();
  });

  it('an empty or invalid config box never posts', () => {
    fixture.detectChanges();
    flushList();

    openConfig();
    component.config_text = '   ';
    component.submitConfig();

    component.config_text = 'not-json';
    component.submitConfig();

    http.expectNone(req => req.method === 'POST' && req.url.startsWith('/api/server/'));
    expect(component.config_visible).toBeTrue();
  });

  it('the config modal test posts the box beside the row id, and a discovered host key lands in the box', () => {
    fixture.detectChanges();
    flushList();

    openConfig();
    component.testConfig();

    const request = http.expectOne(TEST_URL);

    expect(request.request.body['id']).toBe(7);
    expect(request.request.body['config']).toEqual(maskedConfig().config);
    expect(request.request.body['sshKey']).toBeUndefined();

    request.flush(report_body(report_of(
      [{ step: 'tcp', passed: true }, { step: 'host-key', passed: true }, { step: 'auth', passed: false }],
      'SHA256:BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB',
    )), OK);

    expect(component.can_apply_host_key).toBeTrue();

    component.applyHostKey();

    expect(JSON.parse(component.config_text)['sshConfig']['hostKeySha256']).toBe('SHA256:BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB');
    expect(JSON.parse(component.config_text)['sshConfig']['passPhrase']).toBe(SERVER_CONFIG_MASK, 'the masks survive the write-back');
    expect(component.config_visible).toBeTrue();
  });

  it('switching the selector to direct removes the transport from the box of the config modal', () => {
    fixture.detectChanges();
    flushList();

    openConfig();

    component.transport = ServerTransport.Direct;
    component.onTransportChange();

    expect(JSON.parse(component.config_text)['transport']).toBeUndefined();
    expect(JSON.parse(component.config_text)['webApiConfig']['port']).toBe(2053);
  });

  // --- «ثبت و ادامه» (Docs/20 §8 D13 amendment): save without closing, adopt the created row ---

  it('«ثبت و ادامه» saves an edit, reloads the row and keeps the modal open', () => {
    fixture.detectChanges();
    flushList();

    component.openEdit(rows[0]);
    component.domain_name = 'changed.example.com';
    component.submit(true);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/update',
    );
    expect(request.request.body['domainName']).toBe('changed.example.com');
    request.flush({ code: 200, message: 'ذخیره شد' }, OK);

    flushList();

    expect(component.edit_visible).toBeTrue();
    expect(component.edit_id).toBe(7);
    expect(component.edit_row).toBe(rows[0]); // re-resolved from the fresh list
  });

  it('«ثبت و ادامه» after a create adopts the new row: the modal switches to its edit state', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.name = 'nas-9';
    component.ip_address = '10.0.0.9';
    component.domain_name = 'nas9.example.com';
    component.realm_id = 1;
    component.capacity_gigabytes = 1;
    component.submit(true);

    const request = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/create',
    );
    expect(request.request.body['name']).toBe('nas-9');
    request.flush({ code: 200, message: 'ساخته شد' }, OK);

    // the list reload carries the created row; the modal adopts it
    const created: ServerRow = {
      ...rows[0],
      id: 11,
      name: 'nas-9',
      ipAddress: '10.0.0.9',
      domainName: 'nas9.example.com',
      hasConfig: false,
      transport: 'Direct',
    };

    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/server/list')
      .flush({ code: 200, data: [rows[0], created] }, OK);
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/realm/list')
      .flush({ code: 200, data: [] }, OK);
    fixture.detectChanges();

    expect(component.edit_visible).toBeTrue();
    expect(component.edit_id).toBe(11);
    expect(component.edit_row).toBe(created);

    const modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-form');

    expect(modal.textContent).toContain('ویرایش سرور');
    expect(modal.textContent).toContain('بدون کانفیگ');
    expect(modal.textContent).not.toContain('پس از ثبت'); // no longer the create state

    // a second ثبت is an update of the adopted row, never a second create
    component.submit(true);

    const update = http.expectOne(
      req => req.method === 'POST' && req.url === '/api/server/update',
    );
    expect(update.request.body['id']).toBe(11);
    update.flush({ code: 200, message: 'ذخیره شد' }, OK);

    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/server/list')
      .flush({ code: 200, data: [rows[0], created] }, OK);
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/realm/list')
      .flush({ code: 200, data: [] }, OK);
  });

  it('a create whose row cannot be resolved closes the modal instead of risking a duplicate', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.name = 'ghost';
    component.ip_address = '10.0.0.99';
    component.domain_name = 'ghost.example.com';
    component.realm_id = 1;
    component.capacity_gigabytes = 1;
    component.submit(true);

    http
      .expectOne(req => req.method === 'POST' && req.url === '/api/server/create')
      .flush({ code: 200, message: 'ساخته شد' }, OK);

    // the reload does not carry the row (should not happen: the server just wrote it)
    flushList();

    expect(component.edit_visible).toBeFalse();
    expect(component.edit_id).toBe(0);
  });

  it('a refused save keeps the modal open and posts nothing further', () => {
    fixture.detectChanges();
    flushList();

    component.openCreate();
    component.name = 'dupe';
    component.ip_address = '10.0.0.1';
    component.domain_name = 'dupe.example.com';
    component.realm_id = 1;
    component.capacity_gigabytes = 1;
    component.submit(true);

    http
      .expectOne(req => req.method === 'POST' && req.url === '/api/server/create')
      .flush({ code: 409, message: 'این آدرس IP روی سرور دیگری ثبت شده است!' }, { status: 200, statusText: 'OK' });

    expect(component.edit_visible).toBeTrue();
    expect(component.edit_id).toBe(0);
    http.expectNone(req => req.method === 'GET' && req.url === '/api/server/list');
  });

  // --- the key uploader (Docs/20 D14): the file is read in the browser, the text never enters the box or the DOM ---

  it('a non-OpenSSH or oversized file is reported and never posted', async () => {
    fixture.detectChanges();
    flushList();

    const rsa = keyEvent('-----BEGIN RSA PRIVATE KEY-----\nMIIB\n-----END RSA PRIVATE KEY-----');
    await component.onKeyFile(rsa.event);

    const oversized = keyEvent(OPENSSH_KEY + '\n' + 'x'.repeat(64 * 1024));
    await component.onKeyFile(oversized.event);

    expect(oversized.input.value).toBe('');
    http.expectNone(req => req.method === 'POST' && req.url.startsWith('/api/server/'));
  });

  it('an empty file selection is a no-op', async () => {
    fixture.detectChanges();
    flushList();

    await component.onKeyFile({ target: { files: [], value: '' } } as unknown as Event);

    http.expectNone(req => req.method === 'POST' && req.url.startsWith('/api/server/'));
  });

  it('the same file can be chosen twice in a row: each choice uploads at once', async () => {
    fixture.detectChanges();
    flushList();

    openConfig();

    await component.onKeyFile(keyEvent(OPENSSH_KEY).event);
    http
      .expectOne(req => req.method === 'POST' && req.url === '/api/server/set-ssh-key')
      .flush({ code: 200, message: 'کلید خصوصی SSH ذخیره شد.' }, OK);

    await component.onKeyFile(keyEvent(OPENSSH_KEY, 'other.key').event);
    http
      .expectOne(req => req.method === 'POST' && req.url === '/api/server/set-ssh-key')
      .flush({ code: 200, message: 'کلید خصوصی SSH ذخیره شد.' }, OK);

    expect(component.stored_has_key).toBeTrue();
  });

  it('the config modal uploads a chosen key at once and removes it on request', async () => {
    fixture.detectChanges();
    flushList();

    openConfig();
    component.config_text = JSON.stringify({ transport: 'SshTunnel' }, null, 2);
    const before = component.config_text;

    await component.onKeyFile(keyEvent(OPENSSH_KEY).event);

    let request = http.expectOne(req => req.method === 'POST' && req.url === '/api/server/set-ssh-key');
    expect(request.request.body).toEqual({ id: 7, privateKey: OPENSSH_KEY });
    expect(component.config_text).toBe(before); // the upload never touches the box

    request.flush({ code: 200, message: 'کلید خصوصی SSH ذخیره شد.' }, OK);

    expect(component.stored_has_key).toBeTrue();
    expect(component.config_visible).toBeTrue(); // the JSON save is a separate step

    component.removeKey();

    request = http.expectOne(req => req.method === 'POST' && req.url === '/api/server/set-ssh-key');
    expect(request.request.body).toEqual({ id: 7, privateKey: null });
    request.flush({ code: 200, message: 'کلید خصوصی SSH حذف شد.' }, OK);

    expect(component.stored_has_key).toBeFalse();
    fixture.detectChanges();

    // a row without a stored key: the status says so and nothing is posted for a bad file
    openConfig({ ...maskedConfig(), hasSshKey: false });
    fixture.detectChanges();

    const modal: HTMLElement = fixture.nativeElement.querySelector('c-modal.server-config');

    expect(modal.textContent).toContain('بدون کلید');
    await component.onKeyFile(keyEvent('nope').event);
    http.expectNone(req => req.method === 'POST' && req.url.startsWith('/api/server/'));
  });

  it('the list renders the has-config chip like the other table badges: bg-* with text-dark on light', () => {
    fixture.detectChanges();
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/server/list')
      .flush(
        { code: 200, data: [rows[0], { ...rows[0], id: 9, name: 'nas-2', hasConfig: false, transport: 'Direct' }] },
        OK,
      );
    http
      .expectOne(req => req.method === 'GET' && req.url === '/api/realm/list')
      .flush({ code: 200, data: [] }, OK);
    fixture.detectChanges();

    // the has-config chip follows the table's badge pattern ([color] → bg-*, like the
    // status/os/feature chips); the no-config state carries text-dark so it never
    // renders white on light (Docs/20 §8 D13 amendment, 2026-12-06)
    const element = fixture.nativeElement as HTMLElement;
    const badges = Array.from(element.querySelectorAll<HTMLElement>('c-badge'));
    const light = badges.find(badge => badge.textContent?.includes('بدون کانفیگ'));
    const success = badges.find(badge => badge.textContent?.includes('کانفیگ دارد'));

    expect(light?.classList.contains('bg-light')).toBeTrue();
    expect(light?.classList.contains('text-dark')).toBeTrue();
    expect(light?.classList.contains('text-bg-light')).toBeFalse();

    expect(success?.classList.contains('bg-success')).toBeTrue();
    expect(success?.classList.contains('text-bg-success')).toBeFalse();
  });
});
