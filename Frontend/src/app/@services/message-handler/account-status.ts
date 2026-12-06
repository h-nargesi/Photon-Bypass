import { VpnAccountStatus } from '../../@models';
import { TranslationService } from '../translation/translation-service';

/// Shape both account models satisfy (Docs/31): the stored status plus the
/// derived flags the backend computes from the latest plan.
export interface AccountStatusLike {
  status: number | VpnAccountStatus;
  planExhausted?: boolean | null;
  /// Docs/39 D8: the latest plan is first-auth and its activation is pending.
  activationPending?: boolean | null;
}

/// The display state of a VPN account (Docs/31 D2): the four stored
/// statuses of Docs/22 D12, the derived fifth state «اتمام پلن» and the
/// derived sixth state «شروع نشده» (Docs/39 D8) that replace «فعال» while
/// the account is still Active — Blocked, Suspended and Deactivated keep
/// their own badge whatever the plan says. A pending first-auth plan wins
/// over «اتمام پلن»: its date is an activation deadline, not consumption.
export function accountDisplayStatus(account: AccountStatusLike): { key: string; color: string } {
  const status = account.status;

  if (status === VpnAccountStatus.Active) {
    if (account.activationPending) return { key: 'plan-pending', color: 'info' };

    return account.planExhausted
      ? { key: 'plan-finished', color: 'warning' }
      : { key: 'active', color: 'success' };
  }

  if (status === VpnAccountStatus.Suspended) {
    return { key: 'vpn-suspended', color: 'warning' };
  }

  if (status === VpnAccountStatus.Blocked) {
    return { key: 'blocked', color: 'dark' };
  }

  return { key: 'inactive', color: 'danger' };
}

export function accountStatusTitle(account: AccountStatusLike): string {
  return TranslationService.translate(
    `management.users.status.${accountDisplayStatus(account).key}`,
  );
}

export function accountStatusColor(account: AccountStatusLike): string {
  return accountDisplayStatus(account).color;
}
