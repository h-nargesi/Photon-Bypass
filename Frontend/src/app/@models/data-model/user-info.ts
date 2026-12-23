/// Panel-user type ladder (backend `PanelUserType`, Docs/40): one value per
/// user, every level includes the levels below. The server also sends the
/// derived `canRenew`/`canCreateAccount`/`isManager`/`isAdmin` booleans —
/// the UI renders those and never re-derives the ladder.
export enum PanelUserType {
  Dependent = 0,
  Customer = 1,
  AccountCreator = 2,
  Manager = 3,
  Admin = 4,
}

/// Panel-user status (backend `PanelUserStatus`, Docs/22 D12): only the
/// portal axis — VPN suspension is per VpnAccount.
export enum PanelUserStatus {
  Active = 0,
  Deactivated = 2,
}

/// VPN-account status (backend `VpnAccountStatus`, Docs/22 D12). `Blocked` is
/// the system-only debt state after a receipt rejection (Docs/15 review
/// phase): only settling the wallet debt clears it, so the manual toggle
/// never offers it.
export enum VpnAccountStatus {
  Active = 0,
  Suspended = 1,
  Deactivated = 2,
  Blocked = 3,
}

/// One VPN account of the user (backend `UserVpnAccountModel`, Docs/22 D2).
export interface UserVpnAccount {
  id: number;
  username: string;
  realmId: number;
  realmName?: string | null;
  /// Customer-facing realm text — the only one the UI renders (Docs/24 D6)
  realmTitle?: string | null;
  status: number;
  /// Derived «اتمام پلن» state (Docs/31 D2, amended Docs/50 phase 5) — the
  /// timeline holds no usable current grant while the stored status is Active.
  planExhausted?: boolean;
  /// Derived «شروع نشده» state (Docs/39 D8) — first-auth activation pending.
  activationPending?: boolean;
  /// Docs/50 D3: the grants queued behind the current one (0 without a queue).
  queuedCount?: number;
  created: number;
}

export interface TagetAction {
  target?: string;
}

export interface Target {
  username: string;
  fullname: string;
  email: string;
  /// Docs/44: namespace root of this user's future VPN usernames (null = the
  /// admin froze new-account creation for them) — the on-behalf first-purchase
  /// form renders it as its prepend.
  accountPrefix?: string | null;
}

export interface UserModel extends Target {
  picture?: string;
  balance: number;
  type: PanelUserType;
  /// Docs/42: namespace root of the user's future VPN usernames; null = the
  /// admin froze new-account creation for this user.
  accountPrefix?: string | null;
  /// Docs/40 D5: may renew its own accounts and run its own wallet.
  canRenew: boolean;
  /// Docs/40 D5 + Docs/42: may buy new VPN accounts (ladder level and a set
  /// account prefix) — arrives derived, the UI never re-derives it.
  canCreateAccount: boolean;
  isManager: boolean;
  isAdmin: boolean;
  targetArea?: SubUsers;
  accounts: UserVpnAccount[];
}

export interface CreateUserModel {
  username: string;
  password: string;
  email: string;
  mobile?: string;
  firstname?: string;
  lastname?: string;
  /// Requested ladder value (admin only; a manager always creates a Dependent).
  type?: PanelUserType;
  owner?: string;
  groupId?: number;
}

export interface FullUserModel {
  username: string;
  email: string;
  emailValid: boolean;
  mobile: string;
  mobileValid: boolean;
  firstname: string;
  lastname: string;
}

export interface RegisterModel extends FullUserModel {
  password: string;
}

export interface PasswordToken {
  token: string;
  password?: string;
}

export interface OvpnPasswordToken extends PasswordToken, TagetAction {}

export type SubUsers = { [username: string]: Target };
