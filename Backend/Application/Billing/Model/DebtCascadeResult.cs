using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Application.Billing.Model;

/// <summary>
/// Outcome of one debt-cascade step (Docs/15 review phase, amended Docs/51
/// §4): the purchases it revoked or restored. The account statuses those
/// purchases imply are computed by the financial-blocking evaluation, not
/// here.
/// </summary>
public class DebtCascadeResult
{
    public List<PurchaseDebitRow> RevokedPurchases { get; } = [];

    public List<PurchaseDebitRow> RestoredPurchases { get; } = [];
}
