import { CommonModule } from '@angular/common';
import { Component, OnDestroy, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';
import {
  MatPaginator,
  MatPaginatorIntl,
  MatPaginatorModule,
  PageEvent,
} from '@angular/material/paginator';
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
import { Subject, takeUntil } from 'rxjs';
import { ICON_SUBSET } from '../../@icons';
import {
  BalanceStatus,
  InvoiceKind,
  ReceiptFilter,
  ReceiptRow,
  ResultStatus,
} from '../../@models';
import {
  MessageService,
  TranslationPipe,
  TranslationService,
  printMoney,
} from '../../@services';
import { PaginatorInt } from '../../history/paginator-int';
import { ReceiptsService } from './receipts.service';

/// Admin money-document review (Docs/15 review phase, amended Docs/51
/// §1.5/§3): the card-to-card receipts and the Gift rows with their stored
/// image or text; approve counts the credit, reject refuses the evidence with
/// a mandatory reason, and rejecting a previously approved credit removes it
/// from the balance and runs the debt cascade server-side — the response
/// message carries the counts.
@Component({
  selector: 'app-receipts',
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    RowComponent,
    ColComponent,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    InputGroupComponent,
    InputGroupTextDirective,
    IconDirective,
    FormSelectDirective,
    FormControlDirective,
    FormLabelDirective,
    ButtonDirective,
    BadgeComponent,
    CalloutComponent,
    TranslationPipe,
    TooltipDirective,
    ModalComponent,
    ModalHeaderComponent,
    ModalTitleDirective,
    ModalBodyComponent,
    ModalFooterComponent,
    ButtonCloseDirective,
    SpinnerComponent,
    MatTableModule,
    MatPaginatorModule,
  ],
  templateUrl: './receipts.component.html',
  styleUrl: './receipts.component.scss',
  providers: [{ provide: MatPaginatorIntl, useClass: PaginatorInt }],
})
export class ReceiptsComponent implements OnInit, OnDestroy {
  readonly icons = ICON_SUBSET;
  readonly page_size = 20;
  readonly filters = [
    ReceiptFilter.Verifying,
    ReceiptFilter.Completed,
    ReceiptFilter.Failed,
    ReceiptFilter.All,
  ];
  readonly displayedColumns = ['code', 'payer', 'invoice', 'amount', 'balance', 'receipt', 'status'];

  filter: ReceiptFilter = ReceiptFilter.Verifying;
  rows: ReceiptRow[] = [];
  total = 0;
  page = 1;
  loading = false;

  detail_visible = false;
  detail?: ReceiptRow;
  detail_image?: SafeUrl;
  detail_image_loading = false;
  busy = false;

  /// The reason-entry mode of the detail footer (Docs/51 §1.5): every
  /// rejection carries a mandatory reason kept in History.
  reject_confirm = false;
  reject_reason = '';
  rejecting_credit = false;

  @ViewChild(MatPaginator) paginator?: MatPaginator;

  private readonly destroy$ = new Subject<void>();
  private readonly service = inject(ReceiptsService);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly translation = inject(TranslationService);
  private readonly messages = inject(MessageService);
  private image_url?: string;

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
    this.revokeImage();
  }

  load(page: number = this.page): void {
    this.loading = true;

    this.service.receipts(this.filter, page).subscribe({
      next: (result) => {
        this.loading = false;
        this.rows = result?.items ?? [];
        this.total = result?.totalCount ?? 0;
        this.page = result?.page ?? page;
      },
      error: () => (this.loading = false),
    });
  }

  onPage(event: PageEvent): void {
    this.load(event.pageIndex + 1);
  }

  onFilterChange(): void {
    this.paginator?.firstPage();
    this.load(1);
  }

  money(value: number): string {
    return printMoney(value);
  }

  filterTitle(filter: ReceiptFilter): string {
    const key = filter === ReceiptFilter.All ? 'all' : BalanceStatus[filter].toLowerCase();
    return this.translation.translate(`management.receipts.filters.${key}`);
  }

  statusTitle(status: BalanceStatus): string {
    return this.translation.translate(`management.wallet.status.${BalanceStatus[status]}`);
  }

  statusColor(status: BalanceStatus): string {
    switch (status) {
      case BalanceStatus.Completed:
        return 'success';
      case BalanceStatus.Failed:
        return 'danger';
      case BalanceStatus.Verifying:
        return 'warning';
      default:
        return 'secondary';
    }
  }

  kindTitle(row: ReceiptRow): string {
    return this.kindTitleOf(row.kind);
  }

  kindColor(kind: InvoiceKind): string {
    switch (kind) {
      case InvoiceKind.Plan:
        return 'info';
      case InvoiceKind.BankDeposit:
        return 'primary';
      case InvoiceKind.Gift:
        return 'success';
      default:
        return 'secondary';
    }
  }

  private kindTitleOf(kind: InvoiceKind): string {
    const key = kind === InvoiceKind.Plan
      ? 'plan'
      : kind === InvoiceKind.BankDeposit
        ? 'bank-deposit'
        : kind === InvoiceKind.Gift
          ? 'gift'
          : 'topup';
    return this.translation.translate(`management.receipts.kind.${key}`);
  }

  /// Whether the detail row's review is still open (Docs/51 §3): approve and
  /// reject apply; a reviewed row only allows the credit's rejection.
  get can_review(): boolean {
    return this.detail?.status === BalanceStatus.Verifying;
  }

  /// Whether the detail row carries a rejectable approved credit (Docs/51
  /// §1.5): a receipt that was approved, a bank deposit or a gift.
  get can_reject_credit(): boolean {
    return this.detail?.status === BalanceStatus.Completed;
  }

  /// Opens a receipt: its details, the stored image (or the text) and the review actions.
  openDetail(row: ReceiptRow): void {
    this.revokeImage();
    this.detail = row;
    this.detail_image = undefined;
    this.detail_image_loading = row.hasImage;
    this.detail_visible = true;
    this.resetReject();

    if (!row.hasImage) return;

    this.service
      .image(row.code)
      .pipe(takeUntil(this.destroy$))
      .subscribe((blob) => {
        this.detail_image_loading = false;
        if (!blob) return;

        // Angular sanitizes blob: URLs away as unsafe — this is the admin's
        // own data from the auth-carrying download, trusted for the <img> only
        this.image_url = URL.createObjectURL(blob);
        this.detail_image = this.sanitizer.bypassSecurityTrustUrl(this.image_url);
      });
  }

  closeDetail(): void {
    this.detail_visible = false;
    this.revokeImage();
    this.resetReject();
  }

  /// Enters the reason-entry mode for a rejection (Docs/51 §1.5). The
  /// `credit` variant rejects a previously approved credit and runs the debt
  /// cascade server-side.
  startReject(credit: boolean): void {
    if (this.busy || !(credit ? this.can_reject_credit : this.can_review)) return;

    this.reject_confirm = true;
    this.rejecting_credit = credit;
  }

  resetReject(): void {
    this.reject_confirm = false;
    this.reject_reason = '';
    this.rejecting_credit = false;
  }

  review(): void {
    const row = this.detail;
    if (!row || this.busy || !this.can_review) return;

    this.busy = true;

    this.service.approve(row.code).subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.closeDetail();
      this.load();
    });
  }

  submitRejection(): void {
    const row = this.detail;
    if (!row || this.busy || !this.reject_confirm) return;

    const reason = this.reject_reason.trim();

    if (!reason) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.receipts.title'),
        this.translation.translate('management.receipts.messages.reason-required'),
      );
      return;
    }

    this.busy = true;

    const call = this.rejecting_credit
      ? this.service.rejectApproved(row.code, reason)
      : this.service.reject(row.code, reason);

    call.subscribe((result) => {
      this.busy = false;
      if (result.status() !== ResultStatus.success) return;

      this.closeDetail();
      this.load();
    });
  }

  private revokeImage(): void {
    if (this.image_url) URL.revokeObjectURL(this.image_url);
    this.image_url = undefined;
  }
}
