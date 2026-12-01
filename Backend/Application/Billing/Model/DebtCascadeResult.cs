using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Application.Billing.Model;

/// <summary>
/// One VPN account the debt cascade moved in or out of <see cref="VpnAccountStatus.Blocked"/>
/// (Docs/15 review phase, D4/D5), with the owner the History row belongs to.
/// </summary>
public record AccountDebtChange(int VpnAccountId, string Username, int OwnerUserId);

/// <summary>
/// Outcome of one debt-cascade step (Docs/15 review phase): the purchases it
/// revoked or restored and the accounts it blocked or unblocked — the input of
/// the post-commit side effects (radius sync, History rows).
/// </summary>
public class DebtCascadeResult
{
    public List<PurchaseDebitRow> RevokedPurchases { get; } = [];

    public List<PurchaseDebitRow> RestoredPurchases { get; } = [];

    public List<AccountDebtChange> BlockedAccounts { get; } = [];

    public List<AccountDebtChange> UnblockedAccounts { get; } = [];
}
