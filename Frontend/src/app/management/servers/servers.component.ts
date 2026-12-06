import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatTableModule } from '@angular/material/table';
import {
  BadgeComponent,
  ButtonCloseDirective,
  ButtonDirective,
  CalloutComponent,
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  ColComponent,
  FormControlDirective,
  FormCheckComponent,
  FormCheckInputDirective,
  FormCheckLabelDirective,
  FormLabelDirective,
  FormSelectDirective,
  ModalBodyComponent,
  ModalComponent,
  ModalFooterComponent,
  ModalHeaderComponent,
  ModalTitleDirective,
  RowComponent,
  SpinnerComponent,
  TooltipDirective,
} from '@coreui/angular';
import { IconDirective } from '@coreui/icons-angular';
import { ICON_SUBSET } from '../../@icons';
import {
  OperatingSystem,
  RealmRow,
  ResultStatus,
  SaveRealm,
  SaveServer,
  ServerConnectionReport,
  ServerConnectionTest,
  ServerFeature,
  ServerRow,
  ServerTransport,
  ServerTransportName,
} from '../../@models';
import {
  MessageService,
  TranslationPipe,
  TranslationService,
  bytesToGigabytes,
  gigabytesToBytes,
  printCapacity,
} from '../../@services';
import { ServersService } from './servers.service';

@Component({
  selector: 'app-servers',
  imports: [
    CommonModule,
    FormsModule,
    RowComponent,
    ColComponent,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    IconDirective,
    FormControlDirective,
    FormLabelDirective,
    FormSelectDirective,
    ButtonDirective,
    BadgeComponent,
    CalloutComponent,
    TranslationPipe,
    TooltipDirective,
    FormCheckInputDirective,
    FormCheckLabelDirective,
    FormCheckComponent,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    ButtonCloseDirective,
    SpinnerComponent,
    MatTableModule,
  ],
  templateUrl: './servers.component.html',
  styleUrl: './servers.component.scss',
})
export class ServersComponent implements OnInit {
  readonly icons = ICON_SUBSET;
  readonly os_types = [OperatingSystem.Mikrotik, OperatingSystem.Ubuntu];
  readonly feature_flags = [
    ServerFeature.RadiusDesk,
    ServerFeature.UserManager,
    ServerFeature.Xui,
    ServerFeature.Ikev2,
    ServerFeature.Sstp,
    ServerFeature.Ovpn,
    ServerFeature.V2ray,
    ServerFeature.L2tp,
  ];

  rows: ServerRow[] = [];
  realms: RealmRow[] = [];
  loading = false;

  edit_visible = false;
  edit_id = 0;
  // the list row the edit modal was opened from, re-resolved after every load
  edit_row?: ServerRow;
  busy = false;
  // a create that keeps the modal open adopts the row it just created from the
  // next list read: the modal switches to that row's edit state
  private adopt_name?: string;
  private adopt_ip?: string;

  // form state
  name = '';
  ip_address = '';
  domain_name = '';
  realm_id?: number;
  capacity_gigabytes?: number;
  max_clients?: number;
  os_type: OperatingSystem = OperatingSystem.Mikrotik;
  feature_state: Record<number, boolean> = {};
  // The config box belongs to the config modal only (Docs/20 §8 D13 amendment):
  // the main modal carries scalars. Docs/25 D3: the transport lives inside the
  // config JSON — the selector fills it in, the box decides whenever it names one
  config_text = '';
  readonly transports = [ServerTransport.Direct, ServerTransport.SshTunnel];
  transport = ServerTransport.Direct;

  // config modal (Docs/20 D2–D5): the masked config of an existing row
  config_visible = false;
  config_id = 0;
  config_loading = false;
  config_unreadable = false;
  stored_has_key = false;

  // realm editor (idea 8) — same page as the servers
  realm_edit_visible = false;
  realm_edit_id = 0;
  realm_name = '';
  realm_title = '';
  realm_active = true;
  realm_capacity_mode: 'auto' | 'manual' | 'closed' = 'auto';
  realm_capacity_gigabytes?: number;

  // connection test (Docs/25 D8–D9)
  test_visible = false;
  testing = false;
  test_state: 'running' | 'passed' | 'failed' | 'error' = 'running';
  test_report?: ServerConnectionReport;
  // a report of a config-modal test may write a discovered host key back into that box
  test_has_box = false;

  constructor(
    private readonly service: ServersService,
    private readonly messages: MessageService,
    private readonly translation: TranslationService,
  ) {}

  get realmColumns(): string[] {
    return ['realm-name', 'realm-title', 'realm-capacity', 'realm-status', 'realm-actions'];
  }

  get displayedColumns(): string[] {
    return [
      'name',
      'ip',
      'domain',
      'realm',
      'capacity',
      'os',
      'features',
      'config',
      'status',
      'created',
      'actions',
    ];
  }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.service.list().subscribe({
      next: (rows) => {
        this.loading = false;
        this.rows = rows ?? [];
        this.edit_row = this.rows.find((row) => row.id === this.edit_id);
        this.adoptCreatedRow();
      },
      error: () => {
        this.loading = false;
        this.clearAdoption();
      },
    });
    this.service.realms().subscribe({
      next: (realms) => (this.realms = realms ?? []),
      error: () => (this.realms = []),
    });
  }

  /**
   * «ثبت و ادامه» of a create adopts the row it just wrote: the modal becomes
   * that row's edit state, so a second ثبت updates it instead of creating a
   * duplicate. The trimmed name + IP pair is unique (the server answers 409 on
   * a conflict), so it identifies the row; if the list read does not carry it,
   * the modal closes rather than risking a second create.
   */
  private adoptCreatedRow(): void {
    if (this.adopt_name === undefined || this.adopt_ip === undefined) return;

    const name = this.adopt_name;
    const ip = this.adopt_ip;

    this.clearAdoption();

    const created = this.rows.find((row) => row.name === name && row.ipAddress === ip);

    if (!created) {
      this.edit_visible = false;
      return;
    }

    this.edit_id = created.id;
    this.edit_row = created;
  }

  private clearAdoption(): void {
    this.adopt_name = undefined;
    this.adopt_ip = undefined;
  }

  // --- create / update modal (scalars only: the config, its transport and the key have their own modal) ---

  openCreate(): void {
    this.edit_id = 0;
    this.resetForm();
    this.edit_visible = true;
  }

  openEdit(row: ServerRow): void {
    this.edit_id = row.id;
    this.resetForm();
    this.edit_row = row;
    this.name = row.name;
    this.ip_address = row.ipAddress;
    this.domain_name = row.domainName;
    this.realm_id = row.realmId;
    // exact value: saving an unrelated edit must give back the stored bytes
    this.capacity_gigabytes = bytesToGigabytes(row.capacityBytes);
    this.max_clients = row.maxClients ?? undefined;
    this.os_type = row.osType;
    for (const flag of this.feature_flags) {
      this.feature_state[flag] = this.hasFeature(row.features, flag);
    }
    // the stored config is never read into this modal (Docs/20 D4): its
    // transport shows from the list row, the rest is the config modal's job
    this.edit_visible = true;
  }

  /**
   * Saves the scalars of the main modal. `keep_open` is «ثبت و ادامه»: the list
   * reloads and the modal stays open — after a create it switches to the edit
   * state of the created row (Docs/20 §8 D13 amendment). The default «ثبت»
   * closes the modal, as before.
   */
  submit(keep_open = false): void {
    if (this.busy) return;

    this.busy = true;
    const job = this.edit_id === 0
      ? this.service.create(this.buildModel())
      : this.service.update(this.buildModel());

    job.subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      if (keep_open) {
        if (this.edit_id === 0) {
          this.adopt_name = this.name.trim();
          this.adopt_ip = this.ip_address.trim();
        }
      } else {
        this.edit_visible = false;
      }

      this.load();
    });
  }

  // --- config modal (Docs/20 D2–D5): masked read, merge on the mask, the key through its own channel ---

  /** Opens the config modal of a row: the masked config is read; the edit modal makes room for the box. */
  openConfig(row: ServerRow): void {
    if (this.config_loading) return;

    this.edit_visible = false;
    this.config_id = row.id;
    this.config_visible = true;
    this.config_loading = true;
    this.config_unreadable = false;
    this.stored_has_key = false;
    this.config_text = '';
    this.transport = ServerTransport.Direct;

    this.service.config(row.id).subscribe({
      next: (result) => {
        this.config_loading = false;

        // a refused or failed read must not pass for a row without config
        if (result.status() !== ResultStatus.success) {
          this.config_visible = false;
          return;
        }

        const model = result.data;

        // a stored config that cannot be read: re-enter it here (Docs/20 D6)
        this.config_unreadable = !!model?.hasConfig && model?.config == null;
        this.stored_has_key = !!model?.hasSshKey;
        this.config_text = model?.config ? JSON.stringify(model.config, null, 2) : '';
        this.transport = transportOf(model?.config?.['transport']) ?? ServerTransport.Direct;
      },
      error: () => {
        this.config_loading = false;
        this.config_visible = false;
      },
    });
  }

  /** Saves the box as the row's config; a mask keeps the stored secret and the stored key is kept (Docs/20 D3, D5). */
  submitConfig(): void {
    if (this.busy) return;

    if (this.config_text.trim().length === 0) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.boxTitle(),
        this.translation.translate('management.servers.messages.empty-config'),
      );
      return;
    }

    const parsed = this.parseConfig();
    if (!parsed.ok) return;

    this.busy = true;
    this.service.setConfig(this.config_id, parsed.config).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.config_visible = false;
      this.load();
    });
  }

  /** Tests the box against the stored secrets and the stored key; nothing is saved. */
  testConfig(): void {
    if (this.testing) return;

    const parsed = this.parseConfig();
    if (!parsed.ok) return;

    this.runTest({ id: this.config_id, config: parsed.config }, true);
  }

  /**
   * Reads the chosen key file in the browser (Docs/20 D14) and stores it at
   * once through `set-ssh-key` — the key's only channel, never the config
   * modal's box. The OpenSSH header and the size are checked here, the text
   * never enters the box or the DOM, and only the file name is shown.
   */
  async onKeyFile(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];

    // the same file can be chosen again
    input.value = '';

    if (!file) return;

    const text = await file.text();

    if (!text.trimStart().startsWith(OPENSSH_KEY_HEADER) || new Blob([text]).size > MAX_KEY_BYTES) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.boxTitle(),
        this.translation.translate('management.servers.messages.invalid-key'),
      );
      return;
    }

    this.busy = true;
    this.service.setSshKey(this.config_id, text).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.stored_has_key = true;
    });
  }

  /** Removes the stored key at once; the server refuses it on a tunnel row. */
  removeKey(): void {
    if (this.busy) return;

    this.busy = true;
    this.service.setSshKey(this.config_id, null).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.stored_has_key = false;
    });
  }

  // --- connection test (Docs/25 D8–D9) ---

  /** Tests the unsaved scalars of the edit modal against the stored config; nothing is saved. */
  testForm(): void {
    if (this.testing) return;

    this.runTest(this.buildModel(), false);
  }

  /** Row action: only the id goes, so the stored configuration is tested. */
  testRow(row: ServerRow): void {
    if (this.busy || this.testing) return;

    this.runTest({ id: row.id }, false);
  }

  stepTitle(step: string): string {
    return this.translation.translate('management.servers.test.steps.' + step);
  }

  transportTitle(transport: ServerTransport): string {
    return this.translation.translate('management.servers.transport.' + ServerTransport[transport]);
  }

  /** The transport the list row reports for the stored config, by its name. */
  storedTransportTitle(row?: ServerRow): string {
    return this.translation.translate('management.servers.transport.' + (row?.transport ?? 'Direct'));
  }

  /** The chip color of a stored transport: the tunnel asks for a key and a pin, so it draws attention. */
  transportColor(name: ServerTransportName): string {
    return name === 'SshTunnel' ? 'warning' : 'secondary';
  }

  /** The key status of the open config modal: the stored key is reported, never returned (Docs/20 D5). */
  keyStatusTitle(): string {
    const key = this.stored_has_key ? 'management.servers.modals.key-stored' : 'management.servers.modals.key-none';

    return this.translation.translate(key, [String(this.config_id)]);
  }

  /** The selector writes the transport into the box; an empty box gets the tunnel template. */
  onTransportChange(): void {
    if (this.transport === ServerTransport.SshTunnel && this.config_text.trim().length === 0) {
      this.config_text = JSON.stringify(TUNNEL_CONFIG_TEMPLATE, null, 2);
      return;
    }

    // an invalid box is left alone: the submit reports it
    const config = this.readConfig();

    if (!config || config === INVALID_CONFIG) return;

    if (this.transport === ServerTransport.SshTunnel) config['transport'] = TUNNEL_TRANSPORT;
    else delete config['transport'];

    this.config_text = JSON.stringify(config, null, 2);
  }

  /** The box decides: a config that names its transport moves the selector. */
  onConfigChange(): void {
    const config = this.readConfig();

    const named = config === INVALID_CONFIG ? undefined : config?.['transport'];

    this.transport = transportOf(named) ?? this.transport;
  }

  get can_apply_host_key(): boolean {
    return this.test_has_box && !!this.test_report?.hostKeySha256;
  }

  /** Writes the discovered host key into the config box (Docs/25 D8: the pin is learned by the test). */
  applyHostKey(): void {
    // only the config modal has a box to write into
    if (!this.can_apply_host_key) return;

    // an empty box starts a new tunnel config; an invalid one is reported and left alone
    const config = this.readConfig(true) ?? {};

    if (config === INVALID_CONFIG) return;

    const ssh = config['sshConfig'];

    config['transport'] = TUNNEL_TRANSPORT;
    config['sshConfig'] = {
      ...(ssh && typeof ssh === 'object' ? ssh : {}),
      hostKeySha256: this.test_report?.hostKeySha256,
    };
    this.config_text = JSON.stringify(config, null, 2);
    this.transport = ServerTransport.SshTunnel;
  }

  private runTest(model: ServerConnectionTest, has_box: boolean): void {
    this.testing = true;
    this.test_has_box = has_box;
    this.test_report = undefined;
    this.test_state = 'running';
    this.test_visible = true;

    this.service.testConnection(model).subscribe((result) => {
      this.testing = false;

      if (result.status() !== ResultStatus.success) {
        this.test_state = 'error';
        return;
      }

      this.test_report = result.data ?? undefined;
      this.test_state = this.test_report?.passed ? 'passed' : 'failed';
    });
  }

  realmLabel(realm: RealmRow): string {
    const title = realm.title?.trim();
    const name = title && title !== realm.name ? `${realm.name} — ${title}` : realm.name;

    return realm.isActive
      ? name
      : `${name} (${this.translation.translate('management.servers.realms.inactive')})`;
  }

  realmCapacityTitle(realm: RealmRow): string {
    if (realm.capacityOverrideBytes == null) {
      return this.translation.translate('management.servers.realms.capacity.auto');
    }

    if (realm.capacityOverrideBytes === 0) {
      return this.translation.translate('management.servers.realms.capacity.closed');
    }

    return printCapacity(realm.capacityOverrideBytes);
  }

  openRealmCreate(): void {
    this.realm_edit_id = 0;
    this.realm_name = '';
    this.realm_title = '';
    this.realm_active = true;
    this.realm_capacity_mode = 'auto';
    this.realm_capacity_gigabytes = undefined;
    this.realm_edit_visible = true;
  }

  openRealmEdit(realm: RealmRow): void {
    this.realm_edit_id = realm.id;
    this.realm_name = realm.name;
    this.realm_title = realm.title ?? '';
    this.realm_active = realm.isActive;

    if (realm.capacityOverrideBytes == null) {
      this.realm_capacity_mode = 'auto';
      this.realm_capacity_gigabytes = undefined;
    } else if (realm.capacityOverrideBytes === 0) {
      this.realm_capacity_mode = 'closed';
      this.realm_capacity_gigabytes = undefined;
    } else {
      this.realm_capacity_mode = 'manual';
      this.realm_capacity_gigabytes = bytesToGigabytes(realm.capacityOverrideBytes);
    }

    this.realm_edit_visible = true;
  }

  submitRealm(): void {
    if (this.busy) return;

    // an empty manual field must not become 0: zero means "closed to new sales"
    if (this.realm_capacity_mode === 'manual' && !(Number(this.realm_capacity_gigabytes) > 0)) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.servers.realms.modals.edit-title'),
        this.translation.translate('management.servers.realms.messages.capacity'),
      );
      return;
    }

    this.busy = true;
    const model: SaveRealm = {
      id: this.realm_edit_id,
      name: this.realm_name.trim(),
      title: this.realm_title.trim(),
      isActive: this.realm_active,
      capacityOverrideBytes: this.realmOverrideBytes(),
    };

    this.service.saveRealm(model).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.realm_edit_visible = false;
      this.load();
    });
  }

  toggleActive(row: ServerRow): void {
    if (this.busy) return;

    this.busy = true;
    this.service.setActive(row.id, !row.isActive).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.load();
    });
  }

  // --- helpers ---

  // T4: the client-count cap only applies to x-ui rows — the field is x-ui-only
  get is_xui(): boolean {
    return !!this.feature_state[ServerFeature.Xui];
  }

  hasFeature(features: ServerFeature, flag: ServerFeature): boolean {
    return (features & flag) === flag;
  }

  selectedFeatures(): ServerFeature {
    let value = 0;
    for (const flag of this.feature_flags) {
      if (this.feature_state[flag]) value |= flag;
    }
    return value;
  }

  featureTitle(flag: ServerFeature): string {
    return this.translation.translate(
      'management.servers.features.' + ServerFeature[flag],
    );
  }

  featureTitles(row: ServerRow): string[] {
    return this.feature_flags
      .filter((flag) => this.hasFeature(row.features, flag))
      .map((flag) => this.featureTitle(flag));
  }

  osTitle(os: OperatingSystem): string {
    return this.translation.translate(
      'management.servers.os.' + OperatingSystem[os],
    );
  }

  capacityTitle(row: ServerRow): string {
    return printCapacity(row.capacityBytes);
  }

  /** The title of the config modal, the only box owner. */
  private boxTitle(): string {
    return this.translation.translate('management.servers.modals.config-title');
  }

  /**
   * The config box as an object, `undefined` when it is empty, or
   * {@link INVALID_CONFIG} when it is not a JSON object (a message is shown
   * only when `report` is set).
   */
  private readConfig(report = false): Record<string, unknown> | undefined {
    const text = this.config_text.trim();

    if (text.length === 0) return undefined;

    try {
      const parsed: unknown = JSON.parse(text);

      if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error('not an object');

      return parsed as Record<string, unknown>;
    } catch {
      if (report) {
        this.messages.messageHandler(
          ResultStatus.error,
          this.boxTitle(),
          this.translation.translate('management.servers.messages.invalid-config'),
        );
      }

      return INVALID_CONFIG;
    }
  }

  /** The payload config: absent when the box is empty (an update keeps the stored config), never sent when it is invalid. */
  private parseConfig(): { ok: boolean; config?: Record<string, unknown> } {
    const config = this.readConfig(true);

    if (config === INVALID_CONFIG) return { ok: false };

    if (config === undefined) return { ok: true };

    // the selector only completes a config that names no transport
    if (this.transport === ServerTransport.SshTunnel && config['transport'] === undefined) {
      config['transport'] = TUNNEL_TRANSPORT;
    }

    return { ok: true, config };
  }

  private buildModel(): SaveServer {
    return {
      id: this.edit_id,
      realmId: this.realm_id ?? 0,
      ipAddress: this.ip_address.trim(),
      name: this.name.trim(),
      domainName: this.domain_name.trim(),
      capacityBytes: gigabytesToBytes(this.capacity_gigabytes),
      maxClients: this.is_xui ? (this.max_clients ?? null) : null,
      osType: this.os_type,
      features: this.selectedFeatures(),
    };
  }

  private realmOverrideBytes(): number | null {
    if (this.realm_capacity_mode === 'closed') return 0;

    if (this.realm_capacity_mode === 'manual') return gigabytesToBytes(this.realm_capacity_gigabytes);

    return null;
  }

  private resetForm(): void {
    this.name = '';
    this.ip_address = '';
    this.domain_name = '';
    this.realm_id = undefined;
    this.capacity_gigabytes = undefined;
    this.max_clients = undefined;
    this.os_type = OperatingSystem.Mikrotik;
    this.feature_state = {};
    this.edit_row = undefined;
    this.clearAdoption();
  }
}

/** Starting point of a tunnel config (Docs/25 §4.1, §4.6): every field the tunnel transport needs — the key is uploaded, never written (Docs/20 D5). */
const TUNNEL_TRANSPORT = ServerTransport[ServerTransport.SshTunnel];

/** Sentinel of a config box that is not a JSON object (distinct from an empty box). */
const INVALID_CONFIG: Record<string, unknown> = {};

const TUNNEL_CONFIG_TEMPLATE = {
  transport: TUNNEL_TRANSPORT,
  sshConfig: {
    username: '',
    port: 22,
    hostKeySha256: 'SHA256:',
  },
  webApiConfig: {
    hostName: '127.0.0.1',
    port: 2053,
    username: '',
    password: '',
  },
};

/** The header an uploaded private key must start with; the server checks the same rule (Docs/25 §4.6). */
const OPENSSH_KEY_HEADER = '-----BEGIN OPENSSH PRIVATE KEY-----';

/** Client-side twin of the server's key size cap: a real OpenSSH key is a few KB. */
const MAX_KEY_BYTES = 64 * 1024;

/** The transport a config names, by the name the API uses; `undefined` when it names none or something unknown. */
function transportOf(name: unknown): ServerTransport | undefined {
  if (name === TUNNEL_TRANSPORT) return ServerTransport.SshTunnel;

  if (name === 'Direct') return ServerTransport.Direct;

  return undefined;
}
