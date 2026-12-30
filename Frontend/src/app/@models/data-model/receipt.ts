import { BalanceStatus } from './wallet-transaction';

/// Invoice kind (backend `InvoiceKind`): 1 = top-up, 2 = plan purchase,
/// 3 = admin bank deposit, 4 = gift (Docs/51 §1.2–§1.4).
export enum InvoiceKind {
  TopUp = 1,
  Plan = 2,
  BankDeposit = 3,
  Gift = 4,
}

/// Receipt queue filter (Docs/15 review phase, D8): the three review states
/// the admin switches between, plus the whole list (`status=all`).
export enum ReceiptFilter {
  Completed = BalanceStatus.Completed,
  Failed = BalanceStatus.Failed,
  Verifying = BalanceStatus.Verifying,
  All = -1,
}

/// One row of the admin receipt queue (backend `ReceiptRowModel`). The
/// receipt image never travels with the row — `hasImage` only says there is
/// one to fetch through the image endpoint.
export interface ReceiptRow {
  code: number;
  userId: number;
  username: string;
  fullname?: string | null;
  kind: InvoiceKind;
  title: string;
  totalPrice: number;
  walletDeduction: number;
  payable: number;
  status: BalanceStatus;
  receiptAt?: number | null;
  receiptAtTitle?: string | null;
  hasImage: boolean;
  receiptText?: string | null;
  /// The plan purchase was never delivered (the renewal after the receipt
  /// failed): recovery is a new invoice, an approval never re-runs it.
  planNotDelivered: boolean;
  /// Counted balance of the payer.
  balance: number;
}
