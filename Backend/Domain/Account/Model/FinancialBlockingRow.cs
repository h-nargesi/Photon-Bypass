namespace PhotonBypass.Domain.Account.Model;

/// <summary>
/// One account row of the financial-blocking scope (Docs/51 §4, Docs/52 §6):
/// the causes that apply to the account, resolved by payer. The account is
/// <see cref="VpnAccountStatus.Blocked"/> while any cause holds; the causes
/// clear independently (Q9), and only their union decides the release.
/// </summary>
public class FinancialBlockingRow
{
    public int VpnAccountId { get; set; }

    public string Username { get; set; } = string.Empty;

    /// <summary>The panel user the account belongs to.</summary>
    public int OwnerUserId { get; set; }

    /// <summary>
    /// The payer the causes resolve on: the owner themself, or the owner's
    /// manager for a dependent who cannot renew (Docs/40).
    /// </summary>
    public int PayerId { get; set; }

    public VpnAccountStatus AccountStatus { get; set; }

    /// <summary>The payer's counted balance is below their effective floor.</summary>
    public bool BelowFloor { get; set; }

    /// <summary>A cascade-rejected purchase belongs to this account.</summary>
    public bool DirectCascade { get; set; }

    /// <summary>
    /// The owner is a dependent who cannot renew and the payer still has an
    /// outstanding cascade-rejected purchase (the inherited cause, Q9).
    /// </summary>
    public bool InheritedCascade { get; set; }

    /// <summary>The union of the applicable financial causes.</summary>
    public bool Blocked => BelowFloor || DirectCascade || InheritedCascade;
}
