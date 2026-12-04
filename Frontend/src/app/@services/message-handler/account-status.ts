import { VpnAccountStatus } from '../../@models';
import { TranslationService } from '../translation/translation-service';

/// Shape both account models satisfy (Docs/31): the stored status plus the
/// derived «اتمام پلن» flag the backend computes from the latest plan.
export interface AccountStatusLike {
  status: number | VpnAccountStatus;
  planExhausted?: boolean | null;
}

/// The display state of a VPN account (Docs/31 D2): the four stored
/// statuses of Docs/22 D12, plus the derived fifth state «اتمام پلن» that
/// replaces «فعال» while the account is still Active — Blocked, Suspended
/// and Deactivated keep their own badge whatever the plan says.
export function accountDisplayStatus(account: AccountStatusLike): { key: string; color: string } {
  const status = account.status;

  if (status === VpnAccountStatus.Active) {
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
