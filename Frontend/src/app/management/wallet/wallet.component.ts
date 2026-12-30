import { CommonModule } from '@angular/common';
import { Component, OnInit, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  MatPaginator,
  MatPaginatorIntl,
  MatPaginatorModule,
  PageEvent,
} from '@angular/material/paginator';
import { MatTableModule } from '@angular/material/table';
import {
    BadgeComponent,
    ButtonDirective,
    ButtonGroupComponent,
    CardBodyComponent,
  CardComponent,
  CardHeaderComponent,
  ColComponent,
  FormControlDirective,
  FormLabelDirective,
  FormCheckLabelDirective,
  RowComponent,
  SpinnerComponent,
} from '@coreui/angular';
import { IconDirective } from '@coreui/icons-angular';
import { ActivatedRoute } from '@angular/router';
import { ICON_SUBSET } from '../../@icons';
import { UserPickerComponent } from '../../@components/user-picker/user-picker.component';
import {
  BalanceDirection,
  BalanceStatus,
  PagedResult,
  ResultStatus,
  WalletTransaction,
} from '../../@models';
import {
  MessageService,
  TranslationPipe,
  TranslationService,
  printMoney,
} from '../../@services';
import { PaginatorInt } from '../../history/paginator-int';
import { WalletService } from './wallet.service';

enum EvidenceMode {
  File = 'file',
  Text = 'text',
}

@Component({
  selector: 'app-wallet',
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
    FormCheckLabelDirective,
    ButtonDirective,
    ButtonGroupComponent,
    BadgeComponent,
    UserPickerComponent,
    TranslationPipe,
    MatTableModule,
    MatPaginatorModule,
    SpinnerComponent,
  ],
  templateUrl: './wallet.component.html',
  styleUrl: './wallet.component.scss',
  providers: [{ provide: MatPaginatorIntl, useClass: PaginatorInt }],
})
export class WalletComponent implements OnInit {
  readonly icons = ICON_SUBSET;
  readonly page_size = 20;
  readonly evidence_modes = EvidenceMode;

  displayedColumns: string[] = [
    'time',
    'amount',
    'direction',
    'status',
    'description',
    'actor',
    'invoice',
  ];

  result?: PagedResult<WalletTransaction>;

  target = '';
  /// The target of the last loaded page (Docs/47 D8): `applyTarget` no-ops when
  /// unchanged, so an Enter-pick (selected + keyup.enter) loads history once.
  private loaded_target?: string;

  page = 1;
  loading = false;

  // the bank-deposit form (Docs/51 §1.3): evidence attaches to the invoice
  deposit_amount?: number;
  evidence_mode: EvidenceMode = EvidenceMode.Text;
  evidence_file?: File;
  evidence_text = '';

  // the gift form (Docs/51 §1.4)
  gift_amount?: number;

  busy = false;

  @ViewChild(MatPaginator) paginator?: MatPaginator;

  constructor(
    private readonly service: WalletService,
    private readonly messages: MessageService,
    private readonly translation: TranslationService,
    private readonly route: ActivatedRoute,
  ) {}

  get rows(): WalletTransaction[] {
    return this.result?.items ?? [];
  }

  ngOnInit(): void {
    // deep link from the user card (IDEAS 5 D7): /wallet?target=username
    this.target = this.route.snapshot.queryParamMap.get('target') ?? '';
    this.loadHistory();
  }

  loadHistory(page: number = this.page, target: string = this.target): void {
    this.loading = true;

    this.service.history(target.trim() || undefined, page).subscribe({
      next: (result) => {
        this.loading = false;
        this.result = result ?? undefined;
        this.page = result?.page ?? page;
        this.loaded_target = target;
      },
      error: () => (this.loading = false),
    });
  }

  onPage(event: PageEvent): void {
    this.loadHistory(event.pageIndex + 1);
  }

  applyTarget(): void {
    if (this.target.trim() === this.loaded_target) return;

    this.paginator?.firstPage();
    this.loadHistory(1, this.target);
  }

  onFileChange(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.evidence_file = input.files?.[0];
  }

  submitDeposit(): void {
    if (this.busy) return;

    const target = this.target.trim();
    const amount = this.deposit_amount ?? 0;
    const file = this.evidence_mode === EvidenceMode.File ? this.evidence_file : undefined;
    const text =
      this.evidence_mode === EvidenceMode.Text
        ? this.evidence_text?.trim() || undefined
        : undefined;

    if (!target || amount < 1) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.wallet.credit.title'),
        this.translation.translate('management.wallet.credit.invalid'),
      );
      return;
    }

    if (!file && !text) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.wallet.deposit.title'),
        this.translation.translate('management.wallet.credit.invalid-evidence'),
      );
      return;
    }

    this.busy = true;

    this.service.adminDeposit(target, amount, file, text).subscribe({
      next: () => {
        this.deposit_amount = undefined;
        this.evidence_file = undefined;
        this.evidence_text = '';
        this.paginator?.firstPage();
        this.loadHistory(1, target);
      },
      error: () => (this.busy = false),
      complete: () => (this.busy = false),
    });
  }

  submitGift(): void {
    if (this.busy) return;

    const target = this.target.trim();
    const amount = this.gift_amount ?? 0;

    if (!target || amount < 1) {
      this.messages.messageHandler(
        ResultStatus.error,
        this.translation.translate('management.wallet.gift.title'),
        this.translation.translate('management.wallet.credit.invalid'),
      );
      return;
    }

    this.busy = true;

    this.service.gift(target, amount).subscribe({
      next: () => {
        this.gift_amount = undefined;
        this.paginator?.firstPage();
        this.loadHistory(1, target);
      },
      error: () => (this.busy = false),
      complete: () => (this.busy = false),
    });
  }

  amountTitle(row: WalletTransaction): string {
    const sign = row.direction === BalanceDirection.Credit ? '+' : '−';
    return `${sign} ${printMoney(row.amount)}`;
  }

  showMoney(value?: number): string {
    return printMoney(value);
  }

  directionTitle(row: WalletTransaction): string {
    return this.translation.translate(
      'management.wallet.direction.' +
        (row.direction === BalanceDirection.Credit ? 'credit' : 'debit'),
    );
  }

  statusTitle(row: WalletTransaction): string {
    return this.translation.translate(
      'management.wallet.status.' + BalanceStatus[row.status],
    );
  }
}
