namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// VPN-account status (Docs/22 D12): independent of the owner's portal
/// status. Suspended keeps the panel reachable but blocks renewal (D-A);
/// Deactivated is the terminal 40-day abandonment state; Blocked is the
/// system-only debt state after a receipt rejection (Docs/15 review phase):
/// the renewal record stays untouched, renewal/purchase is refused until the
/// wallet debt is settled, and only the cascade sets or clears it.
/// </summary>
public enum VpnAccountStatus : byte
{
    Active = 0,

    Suspended = 1,

    Deactivated = 2,

    Blocked = 3,
}
