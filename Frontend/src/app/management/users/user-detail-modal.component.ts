import {
  Component,
  EventEmitter,
  Input,
  Output,
  inject,
} from '@angular/core';
import {
  FormBuilder,
  FormGroup,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  BadgeComponent,
  ButtonCloseDirective,
  ButtonDirective,
  CalloutComponent,
  FormDirective,
  FormFeedbackComponent,
  FormControlDirective,
  ModalBodyComponent,
  ModalComponent,
  ModalFooterComponent,
  ModalHeaderComponent,
  ModalTitleDirective,
  SpinnerComponent,
} from '@coreui/angular';
import { IconDirective } from '@coreui/icons-angular';
import { ICON_SUBSET } from '../../@icons';
import {
  FullUserModel,
  PanelUserType,
  PanelUserStatus,
  ResultStatus,
  UserAccountRow,
  UserRow,
  VpnAccountStatus,
} from '../../@models';
import {
  SummaryEntry,
  TranslationPipe,
  TranslationService,
  UserService,
  accountStatusColor,
  accountStatusTitle,
  accountSummary,
  printMoney,
} from '../../@services';
import { RegisterService } from '../../register/register.service';
import { MenuItem } from './menu-item';

/// The user card (IDEAS 5 D7): one modal per user holding the profile form
/// (the existing `edit-user?target=` endpoint), the access facts, the wallet
/// (admin), one block per VPN account with its suspend/activate toggle, and
/// the same actions as the ⋮ menu. Emits intents only — the parent runs
/// them so the list, the card and the menu share one code path.
@Component({
  selector: 'app-user-detail-modal',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    IconDirective,
    FormControlDirective,
    ButtonDirective,
    BadgeComponent,
    CalloutComponent,
    FormDirective,
    FormFeedbackComponent,
    TranslationPipe,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    ButtonCloseDirective,
    SpinnerComponent,
  ],
  templateUrl: './user-detail-modal.component.html',
  styleUrl: './user-detail-modal.component.scss',
})
export class UserDetailModalComponent {
  readonly icons = ICON_SUBSET;
  readonly money = printMoney;
  readonly suspended = VpnAccountStatus.Suspended;
  readonly blocked = VpnAccountStatus.Blocked;
  readonly deactivated = PanelUserStatus.Deactivated;
  readonly admin_type = PanelUserType.Admin;
  readonly statusTitle = accountStatusTitle;
  readonly statusColor = accountStatusColor;

  @Input() busy = false;
  @Input() actions: MenuItem[] = [];
  @Input() visible = false;

  @Output() readonly visibleChange = new EventEmitter<boolean>();
  @Output() readonly action = new EventEmitter<MenuItem>();
  @Output() readonly accountToggled = new EventEmitter<UserAccountRow>();
  @Output() readonly onBehalf = new EventEmitter<UserRow>();
  @Output() readonly saved = new EventEmitter<void>();

  readonly form: FormGroup;
  submitted = false;
  saving = false;

  private readonly register_service = inject(RegisterService);
  private readonly user_service = inject(UserService);
  private current_row?: UserRow;

  constructor(form_builder: FormBuilder) {
    this.form = form_builder.group({
      firstname: ['', [Validators.maxLength(15)]],
      lastname: ['', [Validators.maxLength(15)]],
      email: ['', [Validators.required, Validators.email]],
      mobile: [
        '',
        [
          Validators.minLength(5),
          Validators.maxLength(16),
          Validators.pattern('^\\+?\\d+$'),
        ],
      ],
    });
  }

  /// A pristine form follows the row (the list reloads under an open card
  /// after a toggle or a save); a dirty one keeps the operator's unsaved edits.
  @Input()
  set row(row: UserRow | undefined) {
    this.current_row = row;

    if (row && this.form.pristine) {
      this.submitted = false;
      this.form.reset(this.profileOf(row));
    }
  }

  get row(): UserRow | undefined {
    return this.current_row;
  }

  get isAdmin(): boolean {
    return this.user_service.isAdmin;
  }

  /// The endpoint refuses inactive targets (AccountApplication.GetActiveUser).
  get readonly(): boolean {
    return this.row?.status === PanelUserStatus.Deactivated;
  }

  get canSave(): boolean {
    return (
      !!this.row &&
      !this.readonly &&
      !this.saving &&
      !this.busy &&
      this.form.valid &&
      this.form.dirty
    );
  }

  summary(account: UserAccountRow): SummaryEntry[] {
    return accountSummary(account);
  }

  typeTitle(type: PanelUserType): string {
    return TranslationService.translate(`management.users.types.${type}`);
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

  userStatusTitle(status: PanelUserStatus): string {
    return TranslationService.translate(
      `management.users.status.${status === PanelUserStatus.Active ? 'active' : 'inactive'}`,
    );
  }

  userStatusColor(status: PanelUserStatus): string {
    return status === PanelUserStatus.Active ? 'success' : 'danger';
  }

  /// Docs/22 D12 + Docs/15 review phase: Deactivated is terminal here and
  /// Blocked opens by settling the wallet debt, never by hand.
  canToggle(account: UserAccountRow): boolean {
    return (
      account.status === VpnAccountStatus.Active ||
      account.status === VpnAccountStatus.Suspended
    );
  }

  toggleTitle(account: UserAccountRow): string {
    const key =
      account.status === VpnAccountStatus.Active ? 'suspend-vpn' : 'activate-vpn';

    return TranslationService.translate(`management.users.actions.${key}`);
  }

  isInvalid(name: string): boolean {
    const control = this.form.get(name);

    return (
      !!control && control.invalid && (this.submitted || control.touched)
    );
  }

  /// Docs/22 D12: a deactivated user cannot act on the portal.
  emitOnBehalf(): void {
    if (this.row && !this.readonly && !this.busy) this.onBehalf.emit(this.row);
  }

  /// The modal echoes every visible change; only a dismiss (backdrop, Esc,
  /// close button) reaches the parent — it already knows it opened the card.
  onModalVisibleChange(value: boolean): void {
    if (!value) this.visibleChange.emit(false);
  }

  save(): void {
    this.submitted = true;
    if (!this.canSave || !this.row) return;

    const value = this.form.value;
    // the validity flags ride along for the model type only — the endpoint
    // reads the four profile fields and derives the flags itself
    const model: FullUserModel = {
      username: this.row.username,
      firstname: value.firstname ?? '',
      lastname: value.lastname ?? '',
      email: value.email,
      mobile: value.mobile ?? '',
      emailValid: this.row.isEmailValid ?? false,
      mobileValid: this.row.isMobileValid ?? false,
    };

    this.saving = true;
    this.register_service.edit(model, this.row.username).subscribe((result) => {
      this.saving = false;
      if (result.status() !== ResultStatus.success) return;

      // the parent reloads the list: the refreshed row re-patches the form
      // (server normalization, reset validity flags) and the card stays open
      this.form.markAsPristine();
      this.saved.emit();
    });
  }

  private profileOf(row: UserRow): Record<string, string> {
    return {
      firstname: row.name ?? '',
      lastname: row.surname ?? '',
      email: row.email ?? '',
      mobile: row.mobile ?? '',
    };
  }
}
