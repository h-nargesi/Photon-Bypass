namespace PhotonBypass.Application.Billing.Model;

/// <summary>
/// One account whose financial blocking state changed, with the causes that
/// held for it (Docs/51 §4).
/// </summary>
public record BlockedAccount(int VpnAccountId, string Username, int OwnerUserId, bool BelowFloor, bool Cascade);

/// <summary>
/// The committed outcome of a financial-blocking evaluation: the accounts
/// that entered or left <see cref="Domain.Account.Model.VpnAccountStatus.Blocked"/>.
/// </summary>
public class FinancialBlockingResult
{
    public List<BlockedAccount> BlockedAccounts { get; } = [];

    public List<BlockedAccount> UnblockedAccounts { get; } = [];
}
