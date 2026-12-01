namespace PhotonBypass.Domain.Account.Model;

public enum BalanceStatus : byte
{
    Pending = 0,
    Completed,
    Failed,
    Canceled,
    Verifying,

    /// <summary>
    /// A plan purchase revoked by the debt cascade (Docs/15 review phase, D3):
    /// written only on purchase debit rows. The row stays counted in the
    /// balance — rejecting a purchase does not return money — and is
    /// restorable to <see cref="Completed"/> when real money arrives.
    /// </summary>
    Rejected,
}