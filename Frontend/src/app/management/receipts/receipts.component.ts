import { CommonModule } from '@angular/common';
import { Component, OnDestroy, OnInit, ViewChild, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';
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
import { TranslationPipe, TranslationService, printMoney } from '../../@services';
import { PaginatorInt } from '../../history/paginator-int';
import { ReceiptsService } from './receipts.service';

/// Admin receipt review queue (Docs/15 review phase, D8): the card-to-card
/// receipts with the stored image or text, approve and reject. Reject runs
/// the debt cascade server-side — the response message carries the counts.
@Component({
  selector: 'app-receipts',
  imports: [
    CommonModule,
    FormsModule,
    RowComponent,
    ColComponent,
    CardComponent,
    CardHeaderComponent,
    CardBodyComponent,
    InputGroupComponent,
    InputGroupTextDirective,
    IconDirective,
    FormSelectDirective,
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

  @ViewChild(MatPaginator) paginator?: MatPaginator;

  private readonly destroy$ = new Subject<void>();
  private readonly service = inject(ReceiptsService);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly translation = inject(TranslationService);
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
    return this.translation.translate(
      `management.receipts.kind.${row.kind === InvoiceKind.Plan ? 'plan' : 'topup'}`,
    );
  }

  /// Opens a receipt: its details, the stored image (or the text) and the review actions.
  openDetail(row: ReceiptRow): void {
    this.revokeImage();
    this.detail = row;
    this.detail_image = undefined;
    this.detail_image_loading = row.hasImage;
    this.detail_visible = true;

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
  }

  review(approve: boolean): void {
    const row = this.detail;
    if (!row || this.busy) return;

    this.busy = true;

    const call = approve ? this.service.approve(row.code) : this.service.reject(row.code);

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
