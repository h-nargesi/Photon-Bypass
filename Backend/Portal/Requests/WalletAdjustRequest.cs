using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Portal.Requests;

public class WalletAdjustRequest
{
    public string? Target { get; set; }

    public BalanceDirection Direction { get; set; }

    public int Amount { get; set; }

    public string? Description { get; set; }
}
