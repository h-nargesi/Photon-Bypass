import { CommonModule } from '@angular/common';
import { Component, OnInit, ViewChild } from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  FormsModule,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import {
  MatPaginator,
  MatPaginatorIntl,
  MatPaginatorModule,
  PageEvent,
} from '@angular/material/paginator';
import { MatTableModule } from '@angular/material/table';
import { Router } from '@angular/router';
import {
  BadgeComponent,
  ButtonCloseDirective,
  ButtonDirective,
  CalloutComponent,
  CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  ColComponent,
  DropdownComponent,
  DropdownItemDirective,
  DropdownMenuDirective,
  DropdownToggleDirective,
    FormControlDirective,
    FormDirective,
    FormFeedbackComponent,
    FormLabelDirective,
  FormSelectDirective,
  InputGroupComponent,
  InputGroupTextDirective,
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
import { UserPickerComponent } from '../../@components/user-picker/user-picker.component';
import {
  PanelUserType,
  PanelUserStatus,
  VpnAccountStatus,
  CreateUserModel,
  ResultStatus,
  UserAccountRow,
  UserRow,
} from '../../@models';
import {
  MessageService,
  MobileValidators,
  PasswordValidators,
  TranslationPipe,
  TranslationService,
  UserService,
  printHezarToman,
} from '../../@services';
import { PaginatorInt } from '../../history/paginator-int';
import { MenuItem } from './menu-item';
import { UserAccountRowComponent } from './user-account-row.component';
import { UserDetailModalComponent } from './user-detail-modal.component';
import { GroupsService, UserGroupRow } from '../groups/groups.service';
import { UsersService } from './users.service';

/// Menu keys whose dialog must not stack on the open user card.
const dialog_actions = new Set(['password', 'type', 'owner', 'group', 'prefix', 'threshold']);

@Component({
  selector: 'app-users',
  imports: [
    CommonModule,
    FormsModule,
    ReactiveFormsModule,
    RowComponent,
    ColComponent,
    CardComponent,
    CardBodyComponent,
    CardHeaderComponent,
    SpinnerComponent,
    InputGroupComponent,
    InputGroupTextDirective,
    IconDirective,
    FormControlDirective,
    FormLabelDirective,
    FormSelectDirective,
    ButtonDirective,
    BadgeComponent,
    TranslationPipe,
    TooltipDirective,
    FormDirective,
    FormFeedbackComponent,
    CalloutComponent,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    ButtonCloseDirective,
    DropdownComponent,
    DropdownToggleDirective,
    DropdownMenuDirective,
    DropdownItemDirective,
    UserAccountRowComponent,
    UserDetailModalComponent,
    UserPickerComponent,
    MatFormFieldModule,
    MatInputModule,
    MatTableModule,
    MatPaginatorModule,
  ],
  templateUrl: './users.component.html',
  styleUrl: './users.component.scss',
  providers: [{ provide: MatPaginatorIntl, useClass: PaginatorInt }],
})
export class UsersComponent implements OnInit {
  readonly icons = ICON_SUBSET;
  readonly page_size = 20;
  /// Docs/40: the ladder values an admin may assign (Admin is never
  /// assignable — D9); a manager promotes its dependents to the
  /// promotable subset only
  readonly admin_types: PanelUserType[] = [
    PanelUserType.Dependent,
    PanelUserType.Customer,
    PanelUserType.AccountCreator,
    PanelUserType.Manager,
  ];
  readonly manager_types: PanelUserType[] = [
    PanelUserType.Customer,
    PanelUserType.AccountCreator,
  ];
  /// the users-list balance column is the one hezar-toman surface (Docs/35);
  /// the exact Toman balance lives in the user card and the wallet page
  readonly money = printHezarToman;

  rows: UserRow[] = [];
  total = 0;
  page = 1;
  search = '';
  loading = false;

  readonly create_form: FormGroup;
  create_visible = false;
  create_submitted = false;
  create_type: PanelUserType = PanelUserType.Customer;
  create_owner = '';
  create_group_id: number | null = null;
  groups: UserGroupRow[] = [];
  group_visible = false;
  new_group_id: number | null = null;

  password_visible = false;
  type_visible = false;
  owner_visible = false;
  prefix_visible = false;
  threshold_visible = false;
  busy = false;

  selected?: UserRow;
  new_password?: string;
  new_type: PanelUserType = PanelUserType.Customer;
  new_owner?: string;
  new_prefix?: string;
  new_threshold: number | null = null;

  /// The open user card (IDEAS 5 D7); `detail_row` is re-pointed to the
  /// refreshed row after every list load so the card stays current.
  detail_visible = false;
  detail_row?: UserRow;

  @ViewChild(MatPaginator) paginator?: MatPaginator;

  constructor(
    private readonly service: UsersService,
    private readonly groups_service: GroupsService,
    private readonly user_service: UserService,
    private readonly router: Router,
    private readonly messages: MessageService,
    private readonly translation: TranslationService,
    form_builder: FormBuilder,
  ) {
    this.create_form = this.buildCreateForm(form_builder);
  }

  get isAdmin(): boolean {
    return this.user_service.isAdmin;
  }

  get displayedColumns(): string[] {
    const columns = ['username', 'fullname'];
    if (this.isAdmin) columns.push('type');
    columns.push('status');
    if (this.isAdmin) columns.push('owner', 'balance');
    columns.push('accounts', 'created', 'actions');
    return columns;
  }

  ngOnInit(): void {
    this.load();
  }

  private loadGroups(): void {
    if (!this.isAdmin || this.groups.length > 0) return;

    this.groups_service.list().subscribe((rows) => (this.groups = rows ?? []));
  }

  load(page: number = this.page): void {
    this.loading = true;

    this.service.list(this.search.trim() || undefined, page).subscribe({
      next: (result) => {
        this.loading = false;
        this.rows = result?.items ?? [];
        this.total = result?.totalCount ?? 0;
        this.page = result?.page ?? page;
        this.refreshDetail();
      },
      error: () => (this.loading = false),
    });
  }

  onPage(event: PageEvent): void {
    this.load(event.pageIndex + 1);
  }

  applySearch(): void {
    this.paginator?.firstPage();
    this.load(1);
  }

  fullname(row: UserRow): string {
    return [row.name, row.surname].filter(Boolean).join(' ');
  }

  typeTitle(type: PanelUserType): string {
    return this.translation.translate('management.users.types.' + type);
  }

  /// Docs/40: the badge color of one ladder row — the higher, the stronger.
  typeColor(type: PanelUserType): string {
    switch (type) {
      case PanelUserType.Admin:
        return 'danger';
      case PanelUserType.Manager:
        return 'info';
      case PanelUserType.AccountCreator:
        return 'primary';
      case PanelUserType.Customer:
        return 'success';
      default:
        return 'secondary';
    }
  }

  statusTitle(status: PanelUserStatus): string {
    return this.translation.translate(
      'management.users.status.' +
        (status === PanelUserStatus.Active ? 'active' : 'inactive'),
    );
  }

  statusColor(status: PanelUserStatus): string {
    return status === PanelUserStatus.Active ? 'success' : 'danger';
  }

  // --- row menu + user card (IDEAS 5) ---

  /// The ⋮ menu of a row — one data-driven list the card renders as buttons
  /// (D7). The admin's own row hides password/status: the server refuses
  /// self-operations (Docs/20 D9/D13). The type action follows the Docs/40
  /// matrix: an admin may re-type anyone but itself; a manager may promote
  /// its own dependents (Customer/AccountCreator only).
  menuItems(row: UserRow): MenuItem[] {
    const self = row.username === this.user_service.username;
    const items: MenuItem[] = [
      {
        key: 'details',
        icon: this.icons.cilUser,
        label: 'management.users.actions.details',
        run: (target) => this.openDetail(target),
      },
    ];

    if (!self) {
      items.push(
        {
          key: 'password',
          icon: this.icons.cilLockLocked,
          label: 'management.users.actions.set-password',
          run: (target) => this.openPassword(target),
        },
        {
          key: 'type',
          icon: this.icons.cilPeople,
          label: 'management.users.actions.set-type',
          run: (target) => this.openType(target),
        },
      );
    }

    if (!self) {
      items.push(
        {
          key: 'status',
          icon: row.status === PanelUserStatus.Deactivated ? this.icons.cilCheckCircle : this.icons.cilXCircle,
          label: row.status === PanelUserStatus.Deactivated
            ? 'management.users.actions.activate'
            : 'management.users.actions.deactivate',
          run: (target) => this.toggleActive(target),
        },
      );
    }

    if (this.isAdmin && row.type !== PanelUserType.Admin) {
      items.push(
        {
          // Docs/40 D2: only a dependent carries an owner
          key: 'owner',
          icon: this.icons.cilShare,
          label: 'management.users.actions.set-owner',
          run: (target) => this.openOwner(target),
        },
        {
          // Docs/42: the namespace root of the target's future VPN usernames
          key: 'prefix',
          icon: this.icons.cilTags,
          label: 'management.users.actions.set-prefix',
          run: (target) => this.openPrefix(target),
        },
        {
          key: 'group',
          icon: this.icons.cilApplicationsSettings,
          label: 'management.users.actions.set-group',
          run: (target) => this.openGroup(target),
        },
        {
          // Docs/51 §4: the personal threshold override wins over the group floor
          key: 'threshold',
          icon: this.icons.cilCalculator,
          label: 'management.users.actions.set-threshold',
          run: (target) => this.openThreshold(target),
        },
      );
    }

    return items;
  }

  /// The card's action block: the menu without its own "details" entry.
  detailActions(row?: UserRow): MenuItem[] {
    return row ? this.menuItems(row).filter((item) => item.key !== 'details') : [];
  }

  openDetail(row: UserRow): void {
    this.detail_row = row;
    this.detail_visible = true;
  }

  /// Runs a card action. A dialog-opening one closes the card first — one
  /// modal at a time — and the card stays closed (the row shows the result);
  /// the toggles apply at once and the card stays open on the refreshed row.
  runFromDetail(item: MenuItem): void {
    const row = this.detail_row;

    if (!row || this.busy) return;

    if (dialog_actions.has(item.key)) this.detail_visible = false;

    item.run(row);
  }

  onDetailSaved(): void {
    // the profile may carry the on-behalf display name/mail: refresh the
    // cached target area along with the list
    this.user_service.reload();
    this.load();
  }

  private refreshDetail(): void {
    const open = this.detail_row;

    if (!open) return;

    const refreshed = this.rows.find((row) => row.username === open.username);

    if (refreshed) {
      this.detail_row = refreshed;
    } else {
      this.detail_row = undefined;
      this.detail_visible = false;
    }
  }

  // --- create (Docs/20 phase 6 step 21; admin extras per phase 4; Docs/40) ---

  openCreate(): void {
    this.create_form.reset();
    this.create_submitted = false;
    this.create_type = PanelUserType.Customer;
    this.create_owner = '';
    this.create_group_id = null;
    this.loadGroups();
    this.create_visible = true;
  }

  submitCreate(): void {
    this.create_submitted = true;
    // a Persian-digit or pasted mobile is normalized before the guard so a
    // valid number is never silently refused (Docs/49 D1)
    MobileValidators.normalizeControl(this.create_form.controls['mobile']);
    if (this.create_form.invalid || this.busy) return;

    const value = this.create_form.value;

    const model: CreateUserModel = {
      username: value.username,
      password: value.password,
      email: value.email,
      mobile: value.mobile || undefined,
      firstname: value.firstname || undefined,
      lastname: value.lastname || undefined,
    };

    if (this.isAdmin) {
      model.type = this.create_type;
      model.owner = this.create_owner.trim() || undefined;
      if (!model.owner && this.create_group_id) model.groupId = this.create_group_id;
    }

    this.busy = true;
    this.service.create(model).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.create_visible = false;
        // refresh the cached target-area so the new subordinate is reachable
        // for on-behalf actions in this session (cache fills on next user())
        this.user_service.reload();
        this.applySearch();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  /// Blur of the mobile field: the Persian/pasted shape becomes the wire
  /// shape before submit is ever pressed (Docs/49 D1).
  normalizeMobile(): void {
    MobileValidators.normalizeControl(this.create_form.controls['mobile']);
  }

  /// The email feedback text: the pair rule («ایمیل یا موبایل») when both
  /// fields are empty, the plain invalid message otherwise (Docs/49 D4).
  get emailFeedback(): string {
    return this.create_form.controls['email'].hasError('emailOrMobile')
      ? this.translation.translate('global.validations.email-or-mobile')
      : this.translation.translate('global.validations.invalid', [
          'management.users.fields.email',
        ]);
  }

  isInvalid(name: string): boolean {
    const control = this.create_form.get(name);
    return !!control && control.invalid && (this.create_submitted || control.touched);
  }

  /// The CoreUI display state of one create-form field (the register
  /// pattern, Docs/49 D7): `false` paints is-invalid on the input — the
  /// CSS that actually reveals the `<c-form-feedback>` — `true` paints
  /// is-valid on a touched valid non-empty field, undefined stays neutral.
  fieldValid(name: string): boolean | undefined {
    const control = this.create_form.get(name);
    if (!control) return undefined;
    if (control.invalid && (this.create_submitted || control.touched)) return false;
    if (control.touched && control.valid && !!control.value) return true;
    return undefined;
  }

  // --- password reset (D12/D13) ---

  openPassword(row: UserRow): void {
    this.selected = row;
    this.new_password = undefined;
    this.password_visible = true;
  }

  submitPassword(): void {
    const password = this.new_password ?? '';
    if (!this.selected || this.busy) return;

    if (
      password.length < 8 ||
      password.length > 48 ||
      !new RegExp(PasswordValidators.ValidationPattern).test(password)
    ) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.users.modals.password-title'),
        this.translation.translate('register.messages.password-requirement'),
      );
      return;
    }

    this.busy = true;
    this.service.setPassword(this.selected.username, password).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.password_visible = false;
        this.new_password = undefined;
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  // --- type (Docs/40: the ladder replaces role + self-service) ---

  /// The options the acting user may assign to the selected row: an admin
  /// picks from every non-Admin value, a manager promotes its own dependents
  /// to Customer/AccountCreator only.
  get typeOptions(): PanelUserType[] {
    return this.isAdmin ? this.admin_types : this.manager_types;
  }

  openType(row: UserRow): void {
    this.selected = row;
    this.new_type = this.typeOptions.includes(row.type) ? row.type : this.typeOptions[0];
    this.type_visible = true;
  }

  submitType(): void {
    if (!this.selected || this.busy) return;

    this.busy = true;
    this.service.setType(this.selected.username, this.new_type).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.type_visible = false;
        this.load();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  // --- owner attach/detach (admin only) ---

  openOwner(row: UserRow): void {
    this.selected = row;
    this.new_owner = row.owner ?? '';
    this.owner_visible = true;
  }

  submitOwner(): void {
    if (!this.selected || this.busy) return;

    this.busy = true;
    this.service
      .setOwner(this.selected.username, this.new_owner?.trim() || null)
      .subscribe({
        next: (result) => {
          this.busy = false;
          if (result.status() !== ResultStatus.success) return;

          this.owner_visible = false;
          this.load();
        },
        error: (error: unknown) => this.onActionFailed(error),
      });
  }

  // --- account prefix (Docs/42: admin only) ---

  openPrefix(row: UserRow): void {
    this.selected = row;
    this.new_prefix = row.accountPrefix ?? '';
    this.prefix_visible = true;
  }

  submitPrefix(): void {
    const prefix = this.new_prefix?.trim() ?? '';
    if (!this.selected || this.busy) return;

    // the friendly pre-check of the 3..18 window (Docs/42 D5); the server
    // re-validates and the unique index is the last word
    if (prefix && !/^[a-zA-Z][a-zA-Z0-9_-]{1,16}[a-zA-Z0-9]$/.test(prefix)) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.users.modals.prefix-title'),
        this.translation.translate('management.users.modals.prefix-requirement'),
      );
      return;
    }

    this.busy = true;
    this.service.setPrefix(this.selected.username, prefix || null).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.prefix_visible = false;
        this.load();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  // --- personal threshold (Docs/51 §4: admin only, override of the group floor) ---

  openThreshold(row: UserRow): void {
    this.selected = row;
    this.new_threshold = row.personalThreshold ?? null;
    this.threshold_visible = true;
  }

  submitThreshold(): void {
    if (!this.selected || this.busy) return;

    // the friendly pre-check of the ≤ 0 rule (Docs/51 §4); the server
    // re-validates
    if (this.new_threshold != null && this.new_threshold > 0) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.users.modals.threshold-title'),
        this.translation.translate('management.users.modals.threshold-requirement'),
      );
      return;
    }

    this.busy = true;
    this.service
      .setPersonalThreshold(this.selected.username, this.new_threshold)
      .subscribe({
        next: (result) => {
          this.busy = false;
          if (result.status() !== ResultStatus.success) return;

          this.threshold_visible = false;
          this.load();
        },
        error: (error: unknown) => this.onActionFailed(error),
      });
  }

  // --- group (admin only; does not follow a later owner change) ---

  openGroup(row: UserRow): void {    this.selected = row;
    this.new_group_id = row.groupId ?? this.groups[0]?.id ?? null;
    this.loadGroups();
    this.group_visible = true;
  }

  submitGroup(): void {
    if (!this.selected || this.busy || !this.new_group_id) return;

    this.busy = true;
    this.service.setGroup(this.selected.username, this.new_group_id).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.group_visible = false;
        this.load();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  // --- toggles (D13) ---

  /// Panel deactivation (→2) / reactivation (→0) of the user (Docs/22 D12);
  /// the radius sweep covers every VPN account the user owns.
  toggleActive(row: UserRow): void {
    if (this.busy) return;

    this.setStatus(row, row.status === PanelUserStatus.Deactivated
      ? PanelUserStatus.Active
      : PanelUserStatus.Deactivated);
  }

  /// VPN suspension (0↔1) of one account (Docs/22 D12): portal login and the
  /// other accounts stay untouched. A debt-blocked account (Docs/15 review
  /// phase) is system-only: it opens by settling the wallet debt, never here.
  /// IDEAS 5 D1: offered from the user card only, not from the list row.
  toggleAccountVpn(account: UserAccountRow): void {
    if (
      this.busy ||
      account.status === VpnAccountStatus.Deactivated ||
      account.status === VpnAccountStatus.Blocked
    )
      return;

    this.busy = true;
    const next = account.status === VpnAccountStatus.Suspended
      ? VpnAccountStatus.Active
      : VpnAccountStatus.Suspended;

    this.service.setAccountStatus(account.id, next).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.load();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  private setStatus(row: UserRow, status: PanelUserStatus): void {
    this.busy = true;
    this.service.setStatus(row.username, status).subscribe({
      next: (result) => {
        this.busy = false;
        if (result.status() !== ResultStatus.success) return;

        this.load();
      },
      error: (error: unknown) => this.onActionFailed(error),
    });
  }

  // --- act on behalf (Docs/20 phase 6 step 21/22) ---

  actOnBehalf(row?: UserRow): void {
    if (!row || row.status === PanelUserStatus.Deactivated) return;

    if (this.isAdmin) {
      this.user_service.setExternalTarget({
        username: row.username,
        fullname: this.fullname(row),
        email: row.email ?? '',
        // Docs/44: the row carries the namespace root for the on-behalf
        // first-purchase form
        accountPrefix: row.accountPrefix,
      });
    } else {
      this.user_service.setTraget(row.username);
    }

    this.router.navigate(['/dashboard']);
  }

  private buildCreateForm(form_builder: FormBuilder): FormGroup {
    return form_builder.group(
      {
        username: [
          '',
          [
            Validators.required,
            Validators.minLength(5),
            Validators.maxLength(32),
            Validators.pattern('^[a-zA-Z][_\\-\\.a-zA-Z0-9]+$'),
          ],
        ],
        password: [
          '',
          [
            Validators.required,
            Validators.minLength(8),
            Validators.maxLength(48),
            Validators.pattern(PasswordValidators.ValidationPattern),
          ],
        ],
        // email is no longer unconditionally required — the group validator
        // mirrors the backend rule «ایمیل یا موبایل» (Docs/49 D4)
        email: ['', [Validators.email]],
        mobile: ['', [Validators.pattern(MobileValidators.Pattern)]],
        firstname: [''],
        lastname: [''],
      },
      { validators: [MobileValidators.emailOrMobile] },
    );
  }

  /// A pipeline error (the message-handler chain) must never leave `busy`
  /// stuck true — every action and button of this page guards on it
  /// (Docs/49 D5).
  private onActionFailed(error: unknown): void {
    console.error(error);
    this.busy = false;
  }
}
