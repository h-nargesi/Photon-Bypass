namespace PhotonBypass.Application.Plan;

/// <summary>
/// Writes the routing token of a plan invoice: who is bought for, and where.
/// A username cannot contain the token suffixes (Docs/22 D3), so the parts
/// are split on <c>|</c> and read by their last character.
/// </summary>
public static class PurchaseActionBuilder
{
    /// <summary>Renewal: <c>{vpn}t</c>, plus <c>{realm}r</c> when the account moves realm.</summary>
    public static string Renewal(string vpn_username, int? realm_id)
    {
        return realm_id is int realm ? $"{vpn_username}t|{realm}r" : $"{vpn_username}t";
    }

    /// <summary>
    /// New account: <c>n|{vpn}t|{owner}o|{realm}r</c>. The owner token is
    /// needed because the VPN username alone cannot identify the owner across
    /// prefix overlaps (user "al" vs "ali", Docs/22 D3).
    /// </summary>
    public static string NewAccount(string vpn_username, string owner_username, int realm_id)
    {
        return $"n|{vpn_username}t|{owner_username}o|{realm_id}r";
    }
}
