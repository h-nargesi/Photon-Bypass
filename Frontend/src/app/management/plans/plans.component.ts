import { Component, OnInit, inject } from '@angular/core';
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
  FormControlDirective,
  FormCheckComponent,
  FormLabelDirective,
  FormCheckInputDirective,
  FormCheckLabelDirective,
  FormSelectDirective,
  ModalBodyComponent,
  ModalComponent,
  ModalFooterComponent,
  ModalHeaderComponent,
  ModalTitleDirective,
  SpinnerComponent,
} from '@coreui/angular';
import { RealmRow, ResultStatus } from '../../@models';
import {
  bytesToGigabytes,
  gigabytesToBytes,
  printMoney,
  printTraffic,
  TranslationPipe,
  TranslationService,
} from '../../@services';
import { GroupsService, UserGroupRow } from '../groups/groups.service';
import { PlansService, PlanQuote, PricingPlanRow, SavePricingPlan, TestCalculatorModel } from './plans.service';

@Component({
  selector: 'app-plans',
  templateUrl: './plans.component.html',
  styleUrl: './plans.component.scss',
  imports: [
    FormsModule,
    MatTableModule,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    ButtonDirective,
    ButtonCloseDirective,
    FormControlDirective,
    FormLabelDirective,
    FormSelectDirective,
    FormCheckInputDirective,
    FormCheckLabelDirective,
    FormCheckComponent,
    BadgeComponent,
    CalloutComponent,
    SpinnerComponent,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    TranslationPipe,
  ],
})
export class PlansComponent implements OnInit {
  private readonly service = inject(PlansService);
  private readonly groups_service = inject(GroupsService);
  private readonly translation = inject(TranslationService);

  readonly columns = ['name', 'group', 'title', 'axes', 'active', 'created', 'actions'];

  rows: PricingPlanRow[] = [];
  groups: UserGroupRow[] = [];
  realms: RealmRow[] = [];
  /// list load, separate from the save/delete `busy` flag
  loading = false;
  busy = false;
  visible = false;
  editing?: PricingPlanRow;

  /// form state; every numeric field is a string so «empty» can mean «axis unset»
  group = '';
  name = '';
  title = '';
  description = '';
  active = true;
  /// Docs/39: the first-auth lifecycle and its activation deadline
  starts_on_first_auth = false;
  activation_deadline = '';
  days_base = '';
  days_ceiling = '';
  traffic_base = '';
  traffic_ceiling = '';
  connections_base = '';
  connections_ceiling = '';
  bandwidth_base = '';
  bandwidth_ceiling = '';
  calculator_code = '';
  /// realm visibility of the form: id → checked; empty means «every realm»
  realm_state: Record<number, boolean> = {};

  /// the calculator tester (Docs/33 D10): it probes the textarea's draft
  /// script, so it never touches the plan row or its live calculator
  tester_open = false;
  testing = false;
  quote?: PlanQuote;
  /// every numeric tester field is a string so «empty» can mean «unset»
  test_users = '';
  test_days = '';
  test_traffic = '';
  test_bandwidth = '';
  test_state_users = '';
  test_state_days = '';
  test_state_traffic = '';
  test_state_bandwidth = '';

  /// the plan the delete confirmation is about; the delete is sent on the
  /// modal's button only — the row button just asks
  deleting?: PricingPlanRow;
  confirm_visible = false;

  ngOnInit(): void {
    this.reload();
    this.service.realms().subscribe((realms) => (this.realms = realms ?? []));
    this.groups_service.list().subscribe((groups) => (this.groups = groups ?? []));
  }

  reload(): void {
    this.loading = true;
    this.service.list().subscribe({
      next: (rows) => {
        this.rows = rows ?? [];
        this.loading = false;
      },
      error: () => (this.loading = false),
    });
  }

  openCreate(): void {
    this.editing = undefined;
    this.group = this.groups.length === 1 ? String(this.groups[0].id) : '';
    this.name = '';
    this.title = '';
    this.description = '';
    this.active = true;
    this.starts_on_first_auth = false;
    this.activation_deadline = '';
    this.clear_axes();
    this.calculator_code = '';
    this.realm_state = {};
    this.reset_tester();
    this.visible = true;
  }

  openEdit(row: PricingPlanRow): void {
    this.editing = row;
    this.group = String(row.groupId);
    this.name = row.name;
    this.title = row.title;
    this.description = row.description;
    this.active = row.active;
    this.starts_on_first_auth = row.startsOnFirstAuth;
    this.activation_deadline = text(row.activationDeadlineDays);
    this.days_base = text(row.daysBase);
    this.days_ceiling = text(row.daysCeiling);
    // bytes on the wire, GB in the form (Docs/24 D8)
    this.traffic_base = row.trafficBase == null ? '' : String(bytesToGigabytes(row.trafficBase));
    this.traffic_ceiling = row.trafficCeiling == null ? '' : String(bytesToGigabytes(row.trafficCeiling));
    this.connections_base = text(row.connectionsBase);
    this.connections_ceiling = text(row.connectionsCeiling);
    this.bandwidth_base = text(row.bandwidthBase);
    this.bandwidth_ceiling = text(row.bandwidthCeiling);
    this.calculator_code = row.calculatorCode;
    this.realm_state = {};
    for (const id of row.realmIds) this.realm_state[id] = true;
    this.reset_tester();
    this.visible = true;
  }

  save(): void {
    if (this.busy || !this.title.trim() || !this.calculator_code.trim()) return;
    if (!this.editing && (!this.group || !this.name.trim())) return;

    const model: SavePricingPlan = {
      title: this.title.trim(),
      description: this.description.trim(),
      calculatorCode: this.calculator_code,
      active: this.active,
      startsOnFirstAuth: this.starts_on_first_auth,
      activationDeadlineDays: this.starts_on_first_auth ? axis(this.activation_deadline) : null,
      daysBase: axis(this.days_base),
      daysCeiling: axis(this.days_ceiling),
      trafficBase: gigabytes_axis(this.traffic_base),
      trafficCeiling: gigabytes_axis(this.traffic_ceiling),
      connectionsBase: axis(this.connections_base),
      connectionsCeiling: axis(this.connections_ceiling),
      bandwidthBase: axis(this.bandwidth_base),
      bandwidthCeiling: axis(this.bandwidth_ceiling),
      realmIds: Object.keys(this.realm_state)
        .filter((id) => this.realm_state[Number(id)])
        .map(Number),
    };
    if (this.editing) model.id = this.editing.id;
    else {
      model.groupId = Number(this.group);
      model.name = this.name.trim();
    }

    this.busy = true;
    this.service.save(model).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;
      this.visible = false;
      this.reload();
    });
  }

  askRemove(row: PricingPlanRow): void {
    if (this.busy || row.isSystem) return;

    this.deleting = row;
    this.confirm_visible = true;
  }

  remove(): void {
    const row = this.deleting;
    if (this.busy || !row) return;

    this.busy = true;
    this.service.delete(row.id).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;
      this.confirm_visible = false;
      this.deleting = undefined;
      this.reload();
    });
  }

  /// the input context the script reads: the row's plan id and group on
  /// edit, the form's selections on create
  get tester_plan_id(): number {
    return this.editing?.id ?? 0;
  }

  get tester_group_code(): string {
    return this.editing?.groupCode
        ?? this.groups.find((group) => group.id === Number(this.group))?.code
        ?? '—';
  }

  run_test(): void {
    if (this.testing || !this.group || !this.calculator_code.trim()) return;

    const model: TestCalculatorModel = {
      calculatorCode: this.calculator_code,
      groupId: Number(this.group),
      planId: this.tester_plan_id,
      users: axis(this.test_users),
      days: axis(this.test_days),
      // bytes on the wire, GB in the form (Docs/24 D8)
      trafficBytes: gigabytes_axis(this.test_traffic),
      bandwidth: axis(this.test_bandwidth),
      stateUsers: axis(this.test_state_users),
      stateDays: axis(this.test_state_days),
      stateTrafficBytes: gigabytes_axis(this.test_state_traffic),
      stateBandwidth: axis(this.test_state_bandwidth),
    };

    this.testing = true;
    // a failed probe surfaces through the global toast and clears the panel
    this.service.test(model).subscribe((result) => {
      this.testing = false;
      this.quote = result.status() === ResultStatus.success ? result.data : undefined;
    });
  }

  /// the tester result prints through the shared printers (Docs/24 D8 —
  /// never raw bytes) and money like /renewals
  print_traffic(bytes?: number | null): string {
    return bytes == null ? '' : printTraffic(bytes);
  }

  print_price(price: number): string {
    return printMoney(price);
  }

  /// plain axis numbers (days, connections, bandwidth) print with Persian
  /// digits like the money and traffic twins — Angular interpolation would
  /// render Latin digits
  print_axis(value: number): string {
    return axis_number_formatter.format(value);
  }

  /// the label of a realm row: the display title, falling back to the name
  realmLabel(realm: RealmRow): string {
    return realm.title?.trim() || realm.name;
  }

  /// the axes cell of a row: each set axis on its own line, traffic through
  /// the shared printer (Docs/24 D8 — never raw bytes)
  axisLines(row: PricingPlanRow): string[] {
    const lines: string[] = [];

    if (row.startsOnFirstAuth) {
      lines.push(this.translation.translate('management.users.plan.first-auth'));
    }
    if (row.daysBase != null && row.daysCeiling != null) {
      lines.push(`${row.daysBase}–${row.daysCeiling} ${this.translation.translate('management.plans.fields.days')}`);
    }
    if (row.trafficBase != null && row.trafficCeiling != null) {
      lines.push(`${printTraffic(row.trafficBase)}–${printTraffic(row.trafficCeiling)}`);
    }
    if (row.connectionsBase != null && row.connectionsCeiling != null) {
      lines.push(`${row.connectionsBase}–${row.connectionsCeiling} ${this.translation.translate('management.plans.fields.connections')}`);
    }
    if (row.bandwidthBase != null && row.bandwidthCeiling != null) {
      lines.push(`${row.bandwidthBase}–${row.bandwidthCeiling} ${this.translation.translate('management.plans.fields.bandwidth')}`);
    }

    return lines;
  }

  private clear_axes(): void {
    this.days_base = '';
    this.days_ceiling = '';
    this.traffic_base = '';
    this.traffic_ceiling = '';
    this.connections_base = '';
    this.connections_ceiling = '';
    this.bandwidth_base = '';
    this.bandwidth_ceiling = '';
  }

  private reset_tester(): void {
    this.tester_open = false;
    this.testing = false;
    this.quote = undefined;
    this.test_users = '';
    this.test_days = '';
    this.test_traffic = '';
    this.test_bandwidth = '';
    this.test_state_users = '';
    this.test_state_days = '';
    this.test_state_traffic = '';
    this.test_state_bandwidth = '';
  }
}

/// Empty input = unset axis; a filled one is parsed to a number. The
/// number inputs deliver numbers through Angular's NumberValueAccessor
/// while program logic pre-fills strings — both shapes are accepted.
function axis(field: string | number | null | undefined): number | null {
  const trimmed = String(field ?? '').trim();
  if (trimmed === '') return null;

  const value = Number(trimmed);
  return Number.isFinite(value) ? value : null;
}

/// the traffic twin: GB in the form, bytes on the wire (Docs/24 D8)
function gigabytes_axis(field: string | number | null | undefined): number | null {
  const gigabytes = axis(field);
  if (gigabytes == null) return null;

  return gigabytesToBytes(gigabytes);
}

function text(field?: number | null): string {
  return field == null ? '' : String(field);
}

/// Persian digits for the tester's plain axis numbers, in line with the
/// fa-IR money and capacity printers
const axis_number_formatter = new Intl.NumberFormat('fa-IR');
