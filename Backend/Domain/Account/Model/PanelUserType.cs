namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// The ordered panel-user type ladder (Docs/40): exactly one value per user
/// and every level includes the capabilities of the levels below it.
/// Replaces the former <c>Role</c>+<c>UserType</c> pair: the ladder value
/// decides both authorization (via <see cref="PanelUserTypeExtensions.AtLeast"/>)
/// and the payer of an on-behalf purchase.
/// </summary>
public enum PanelUserType : byte
{
    /// <summary>
    /// A subordinate: carries an <c>Owner</c> and never pays its own
    /// purchases — the owner's manager does. An ownerless dependent (a
    /// promoted customer whose manager is detached) pays from its own wallet.
    /// </summary>
    Dependent = 0,

    /// <summary>A customer: renews and runs its own wallet, but buys no new accounts.</summary>
    Customer = 1,

    /// <summary>
    /// A customer that may also buy new VPN accounts — the website
    /// registration lands here because the first purchase is a new account.
    /// </summary>
    AccountCreator = 2,

    /// <summary>Manages its subordinates and pays their renewals from its own wallet.</summary>
    Manager = 3,

    /// <summary>The single admin: manages everyone and pays from any target's own wallet.</summary>
    Admin = 4,
}

public static class PanelUserTypeExtensions
{
    /// <summary>
    /// Ordered-ladder comparison: whether <paramref name="type"/> carries the
    /// capabilities of <paramref name="level"/>. The single gate helper —
    /// never compare raw values at the call sites.
    /// </summary>
    public static bool AtLeast(this PanelUserType type, PanelUserType level)
    {
        return type >= level;
    }
}
