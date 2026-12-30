import { PanelUserType, PanelUserStatus, VpnAccountStatus } from './user-info';

/// One row of the management user list (backend `UserRowModel`, Docs/20
/// phase 4 + Docs/22 §3.6 + IDEAS 5): panel-user scalars with nested VPN accounts.
export interface UserRow {
  username: string;
  name?: string;
  surname?: string;
  email?: string;
  mobile?: string | null;
  isEmailValid?: boolean;
  isMobileValid?: boolean;
  type: PanelUserType;
  /// Docs/42: namespace root of the user's future VPN usernames; null = the
  /// admin froze new-account creation for this user.
  accountPrefix?: string | null;
  /// Docs/40 D5: may renew its own accounts and run its own wallet.
  canRenew: boolean;
  /// Docs/40 D5 + Docs/42: may buy new VPN accounts (ladder level and a set
  /// account prefix) — arrives derived, the UI never re-derives it.
  canCreateAccount: boolean;
  status: PanelUserStatus;
  owner?: string;
  groupId?: number;
  groupTitle?: string;
  /// Docs/51 §4: the personal threshold override in Toman — admin only; null
  /// (absent from the payload) = the group floor applies.
  personalThreshold?: number | null;
  /// Counted balance in the wire unit (thousand tomans) — admin only (IDEAS 5
  /// D2): the key is absent from the payload for a manager and for a user
  /// without wallet rows.
  balance?: number;
  created: number;
  createdTitle: string;
  accounts: UserAccountRow[];
}

/// One VPN account nested under a user row (backend `UserAccountRowModel`).
export interface UserAccountRow {
  id: number;
  username: string;
  realmId: number;
  realmName?: string | null;
  status: VpnAccountStatus;
  created: number;
  /// False until the first purchase (IDEAS 5): the card prints «بدون پلن».
  hasPlan?: boolean;
  /// Derived «اتمام پلن» state (Docs/31 D2, amended Docs/50 phase 5) — the
  /// timeline holds no usable current grant while the stored status is Active.
  planExhausted?: boolean;
  /// Derived «شروع نشده» state (Docs/39 D8) — first-auth activation pending.
  activationPending?: boolean;
  /// Docs/50 D3: the grants queued behind the current one (0 without a queue).
  queuedCount?: number;
  simultaneousUser?: number;
  expirationDate?: number;
  /// Traffic figures are bytes on the wire; the client picks the unit (Docs/24 D8).
  trafficLimit?: number | null;
  trafficLeft?: number | null;
  trafficUsed?: number | null;
  /// Null on a settled renewal = unlimited time (IDEAS 1 semantics).
  timeLimitInDays?: number | null;
  rateLimitInMeg?: number | null;
  lastConnectTime?: number;
}
