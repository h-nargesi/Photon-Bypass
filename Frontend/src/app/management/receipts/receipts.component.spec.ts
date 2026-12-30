import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SecurityContext } from '@angular/core';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { DomSanitizer } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import {
  BalanceStatus,
  InvoiceKind,
  ReceiptFilter,
  ReceiptRow,
} from '../../@models';
import { ResultStatus } from '../../@models';
import { ReceiptsService } from './receipts.service';
import { ReceiptsComponent } from './receipts.component';
import { MessageService } from '../../@services';

describe('ReceiptsComponent (Docs/15 review phase)', () => {
  let fixture: ComponentFixture<ReceiptsComponent>;
  let component: ReceiptsComponent;
  let service: jasmine.SpyObj<ReceiptsService>;
  let sanitizer: DomSanitizer;

  const row: ReceiptRow = {
    code: 1001,
    userId: 7,
    username: 'payer',
    fullname: 'Payer One',
    kind: InvoiceKind.TopUp,
    title: 'T-topup',
    totalPrice: 50_000,
    walletDeduction: 0,
    payable: 50_000,
    status: BalanceStatus.Verifying,
    receiptAt: 1_700_000_000_000,
    receiptAtTitle: '۱۴۰۵/۰۸/۱۰',
    hasImage: true,
    receiptText: null,
    planNotDelivered: false,
    balance: 50_000,
  };

  const textRow: ReceiptRow = { ...row, hasImage: false, receiptText: 'card-to-card 12' };

  const ok = (message: string) => ({ code: 200, status: () => ResultStatus.success, message });

  const empty = { page: 1, pageSize: 20, totalCount: 0, totalPages: 0, items: [] as ReceiptRow[] };

  beforeAll(() => {
    spyOn(URL, 'createObjectURL').and.returnValue('blob:receipt');
    spyOn(URL, 'revokeObjectURL');
  });

  beforeEach(async () => {
    service = jasmine.createSpyObj('ReceiptsService', ['receipts', 'image', 'approve', 'reject', 'rejectApproved']);

    await TestBed.configureTestingModule({
      imports: [ReceiptsComponent],
      providers: [
        provideNoopAnimations(),
        provideRouter([]),
        { provide: ReceiptsService, useValue: service },
        { provide: MessageService, useValue: jasmine.createSpyObj('MessageService', ['messageHandler']) },
      ],
    }).compileComponents();

    sanitizer = TestBed.inject(DomSanitizer);
    fixture = TestBed.createComponent(ReceiptsComponent);
    component = fixture.componentInstance;
  });

  it('loads the unreviewed queue on start and switches the filter from the first page', () => {
    service.receipts.and.returnValue(of({ ...empty, totalCount: 1, totalPages: 1, items: [row] }));

    fixture.detectChanges();

    expect(component.filter).toBe(ReceiptFilter.Verifying);
    expect(service.receipts).toHaveBeenCalledWith(ReceiptFilter.Verifying, 1);

    // Docs/38 phase 8: the filter select lives in the card header; the hint stays in the body
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('c-card-header select')).not.toBeNull();
    expect(el.querySelector('c-card-body c-callout')).not.toBeNull();
    expect(el.querySelector('.mat-elevation-z8')).toBeNull();
    expect(component.rows).toEqual([row]);
    expect(component.total).toBe(1);
    expect(component.filterTitle(ReceiptFilter.All)).toBe('همه');

    component.filter = ReceiptFilter.Failed;
    component.onFilterChange();

    expect(service.receipts).toHaveBeenCalledWith(ReceiptFilter.Failed, 1);
  });

  it('maps every review state to its wallet-status label', () => {
    expect(component.statusColor(BalanceStatus.Completed)).toBe('success');
    expect(component.statusColor(BalanceStatus.Failed)).toBe('danger');
    expect(component.statusColor(BalanceStatus.Verifying)).toBe('warning');
    expect(component.statusTitle(BalanceStatus.Verifying)).toBe('در حال بررسی');
    expect(component.statusTitle(BalanceStatus.Rejected)).toBe('باطل‌شده (بدهی)');
    expect(component.kindTitle({ ...row, kind: InvoiceKind.Plan })).toBe('خرید پلن');
    expect(component.kindTitle(row)).toBe('شارژ کیف پول');
  });

  it('opens the detail with a trusted blob image and revokes it on close', () => {
    service.image.and.returnValue(of(new Blob(['bytes'])));

    component.openDetail(row);

    expect(service.image).toHaveBeenCalledWith(row.code);
    expect(component.detail).toBe(row);
    expect(component.detail_image_loading).toBeFalse();
    // Angular sanitizes blob: URLs away — the component hands the <img> a trusted value
    expect(sanitizer.sanitize(SecurityContext.URL, component.detail_image ?? null)).toBe('blob:receipt');
    expect(component.detail_visible).toBeTrue();

    component.closeDetail();

    expect(component.detail_visible).toBeFalse();
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:receipt');
  });

  it('keeps a text-only receipt readable when the image is unavailable (service resolves null)', () => {
    service.image.and.returnValue(of(null));

    component.openDetail({ ...row, hasImage: true, receiptText: 'card-to-card 12' });

    expect(component.detail_image_loading).toBeFalse();
    expect(component.detail_image).toBeUndefined();
    expect(component.detail?.receiptText).toBe('card-to-card 12');
  });

  it('does not fetch an image the receipt does not have', () => {
    component.openDetail(textRow);

    expect(service.image).not.toHaveBeenCalled();
    expect(component.detail_image_loading).toBeFalse();
  });

  it('approve and reject call the service, close the dialog and reload the queue', () => {
    service.receipts.and.returnValue(of(empty));
    service.approve.and.returnValue(of(ok('رسید تایید شد.')) as never);
    service.reject.and.returnValue(of(ok('رسید رد شد.')) as never);

    component.openDetail(textRow);
    component.review();

    expect(service.approve).toHaveBeenCalledWith(textRow.code);
    expect(component.detail_visible).toBeFalse();
    expect(service.receipts.calls.count()).toBe(1);

    component.openDetail(textRow);
    component.startReject(false);
    component.submitRejection();
    expect(service.reject).not.toHaveBeenCalled();

    component.reject_reason = ' Wrong receipt ';
    component.submitRejection();

    expect(service.reject).toHaveBeenCalledWith(textRow.code, 'Wrong receipt');
    expect(component.detail_visible).toBeFalse();
    expect(service.receipts.calls.count()).toBe(2);
  });

  it('keeps the dialog open when the review fails', () => {
    service.reject.and.returnValue(of({ code: 400, status: () => ResultStatus.error, message: 'x' }) as never);

    component.openDetail(textRow);
    component.startReject(false);
    component.reject_reason = 'Wrong receipt';
    component.submitRejection();

    expect(component.detail_visible).toBeTrue();
    expect(service.receipts).not.toHaveBeenCalled();
    expect(component.busy).toBeFalse();
  });

  it('ignores a review while another one is running', () => {
    service.approve.and.returnValue(of(ok('ok')) as never);

    component.openDetail(textRow);
    component.busy = true;
    component.review();

    expect(service.approve).not.toHaveBeenCalled();
  });

  it('offers credit reversal for a completed gift and keeps its reason', () => {
    service.receipts.and.returnValue(of(empty));
    service.rejectApproved.and.returnValue(of(ok('ok')) as never);
    component.openDetail({ ...textRow, kind: InvoiceKind.Gift, status: BalanceStatus.Completed });

    expect(component.can_review).toBeFalse();
    expect(component.can_reject_credit).toBeTrue();
    component.startReject(true);
    component.reject_reason = 'Credit reversed';
    component.submitRejection();

    expect(service.rejectApproved).toHaveBeenCalledWith(textRow.code, 'Credit reversed');
    expect(service.reject).not.toHaveBeenCalled();
    expect(component.detail_visible).toBeFalse();
  });
});
