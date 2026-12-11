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
  MobileValidators,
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
    this.form = form_builder.group(
      {
        firstname: ['', [Validators.maxLength(15)]],
        lastname: ['', [Validators.maxLength(15)]],
        // email is no longer unconditionally required — the group validator
        // mirrors the backend rule «ایمیل یا موبایل» (Docs/43 D4)
        email: ['', [Validators.email]],
        // the strict backend mobile shape (Docs/43 D1); the exact length the
        // pattern enforces makes the old min/max bounds redundant
        mobile: ['', [Validators.pattern(MobileValidators.Pattern)]],
      },
      { validators: [MobileValidators.emailOrMobile] },
    );
  }

  /// A pristine form follows the row (the list reloads under an open card
  /// after a toggle or a save); a dirty one keeps the operator's unsaved edits.
  @Input()
  set row(row: UserRow | undefined) {
    this.current_row = row;

    if (row && this.form.pristine) {
      this.submitted = false;
      this.form.reset(this.profileOf(row));
      // Docs/43 D3: a stored non-conforming value (migrated data) would keep
      // the save button disabled with no explanation — touching the controls
      // makes the field feedback visible from the moment the card opens.
      // Touched is not dirty: the canSave gate is unchanged.
      if (this.form.invalid) this.form.markAllAsTouched();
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

  /// Blur of the mobile field: the Persian/pasted shape becomes the wire
  /// shape before save is ever pressed (Docs/43 D1).
  normalizeMobile(): void {
    MobileValidators.normalizeControl(this.form.controls['mobile']);
  }

  /// The email feedback text: the pair rule («ایمیل یا موبایل») when both
  /// fields are empty, the plain invalid message otherwise (Docs/43 D4).
  get emailFeedback(): string {
    return this.form.controls['email'].hasError('emailOrMobile')
      ? TranslationService.translate('global.validations.email-or-mobile')
      : TranslationService.translate('global.validations.invalid', [
          'management.users.fields.email',
        ]);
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
    // a Persian-digit or pasted mobile is normalized before the guard so a
    // valid number is never silently refused (Docs/43 D1)
    this.normalizeMobile();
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
    this.register_service.edit(model, this.row.username).subscribe({
      next: (result) => {
        this.saving = false;
        if (result.status() !== ResultStatus.success) return;

        // the parent reloads the list: the refreshed row re-patches the form
        // (server normalization, reset validity flags) and the card stays open
        this.form.markAsPristine();
        this.saved.emit();
      },
      // Docs/43 D5: a pipeline error must never leave `saving` stuck true —
      // the save button guards on it
      error: (error: unknown) => {
        console.error(error);
        this.saving = false;
      },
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
