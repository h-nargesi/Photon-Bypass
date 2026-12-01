import { VpnAccountStatus } from '../../@models';
import { TranslationService } from '../../@services';

/// Badge text of a VPN-account status (Docs/22 D12; Blocked is the
/// system-only debt state of Docs/15's review phase).
export function accountStatusTitle(status: VpnAccountStatus): string {
  const key =
    status === VpnAccountStatus.Active
      ? 'active'
      : status === VpnAccountStatus.Suspended
        ? 'vpn-suspended'
        : status === VpnAccountStatus.Blocked
          ? 'blocked'
          : 'inactive';

  return TranslationService.translate(`management.users.status.${key}`);
}

export function accountStatusColor(status: VpnAccountStatus): string {
  switch (status) {
    case VpnAccountStatus.Active:
      return 'success';
    case VpnAccountStatus.Suspended:
      return 'warning';
    case VpnAccountStatus.Blocked:
      return 'dark';
    default:
      return 'danger';
  }
}
