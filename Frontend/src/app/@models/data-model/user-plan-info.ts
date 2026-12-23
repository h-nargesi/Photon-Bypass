export interface PlanState {
  remainsTitle: string;
  remainsTrafficPercent: number;
  remainsTimePercent: number;
  simultaneousUserCount: number;
  /// Docs/50 D3: the queue summary line — the queued grants' count, total days
  /// and traffic, and the queue's end as an upper bound («حداکثر تا …»). Absent
  /// when nothing is queued behind the current grant.
  queueTitle?: string | null;
}

/// Docs/22 target contract: per-account calls name the VPN account by id;
/// `target` stays the (optional) username for manager on-behalf flows.
export interface AccountAction {
  accountId?: number;
  target?: string;
}

/// Docs/29: the renewal/estimate target is the VPN account itself — the
/// request carries no user-level target (the payer derives from the account's
/// owner), except an account-less estimate (a first purchase), where
/// `target` names the on-behalf owner exactly like `NewAccountRequest`
/// (Docs/44). Only the axes the chosen plan constrains carry a value
/// (Docs/34); `realmId` is the stale re-pick or the first-purchase realm.
export interface RenewalRequest {
  accountId?: number;
  realmId?: number;
  target?: string;
  days?: number;
  gigabytes?: number;
  simultaneousUserCount?: number;
  /// Docs/36: bandwidth limit in Mbps — sent when the plan constrains the
  /// axis, absent when the calculator decides it.
  bandwidth?: number;
  planId?: number;
}

/// First purchase payload (Docs/22 D9): realm + username + plan. The
/// optional `target` buys on someone's behalf (access-checked server-side).
export interface NewAccountRequest {
  username?: string;
  realmId?: number;
  days?: number;
  gigabytes?: number;
  simultaneousUserCount?: number;
  target?: string;
  bandwidth?: number;
  planId?: number;
}

/// One selectable realm of the purchase flow (Docs/22 D4). `title` is the only
/// realm text customers see; `name` stays the system identifier (Docs/24 D6).
export interface RealmChoice {
  id: number;
  name: string;
  title: string;
  isSelectable: boolean;
}

/// One pricing plan of the purchase flow (backend `PlanChoiceModel`, Docs/34
/// D1): identity, caption and the axis bounds the form builds its menus from.
/// A null bound pair leaves that axis to the plan's calculator — the menu is
/// disabled and its value is not sent. Traffic bounds are bytes (Docs/24 D8).
export interface PlanChoice {
  id: number;
  title: string;
  description: string;
  daysBase?: number | null;
  daysCeiling?: number | null;
  trafficBaseBytes?: number | null;
  trafficCeilingBytes?: number | null;
  connectionsBase?: number | null;
  connectionsCeiling?: number | null;
  bandwidthBase?: number | null;
  bandwidthCeiling?: number | null;
  /// Docs/39: the time window starts at the first authentication — the card
  /// renders the «شروع با اولین اتصال» label.
  startsOnFirstAuth?: boolean | null;
}

export interface PlanInfo {
  target: string;
  accountId: number;
  realmId: number;
  requiresRealmChoice: boolean;
  days: number;
  gigabytes: number;
  simultaneousUserCount: number;
  /// Docs/36: the account's current rate limit in Mbps — the bandwidth
  /// axis default when the plan constrains the axis.
  bandwidth?: number | null;
  kind?: string | null;
  supportsOvpnCert?: boolean | null;
  supportsPasswordChange?: boolean | null;
  supportsCredentialRotation?: boolean | null;
  /// Docs/43 D2: the data plane can sync this account's usage on demand — the
  /// dashboard offers its refresh action by this flag alone.
  supportsTrafficRefresh?: boolean | null;
}

export interface VpnConfigInfo {
  kind?: string | null;
  vlessLink?: string | null;
}

export interface RenewalResult {
  /// Balance of the wallet that pays (Docs/29) — not necessarily the acting user's.
  currentPrice: number;
  invoiceCode?: number;
  /// Username of the wallet owner the invoice was issued on: the target user
  /// for an admin buying on their behalf, the acting user otherwise.
  payer?: string;
}

export interface EstimateResult {
  price: number;
  days: number;
  gigabytes: number;
  simultaneousUserCount: number;
}

export interface PaymentInvoiceItem {
  title: string;
  value: number;
}

export interface PaymentCard {
  bankName?: string;
  cardNumber?: string;
  holderName?: string;
}

export interface PaymentInvoice {
  code: number;
  kind: number;
  status: number;
  totalPrice: number;
  walletDeduction: number;
  payable: number;
  walletBalance: number;
  allowWallet: boolean;
  hasReceipt: boolean;
  items: PaymentInvoiceItem[];
  cardInfo: PaymentCard[];
}
