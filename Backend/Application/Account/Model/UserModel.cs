using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Application.Account.Model;

public class UserModel : TargetModel
{
    public string? Picture { get; set; }

    public decimal Balance { get; set; }

    /// <summary>The user-type ladder value (Docs/40). The client renders the derived booleans, never the ladder itself.</summary>
    public PanelUserType Type { get; set; }

    /// <summary>Namespace root of the user's future VPN usernames (Docs/42); null = new-account creation frozen.</summary>
    public string? AccountPrefix { get; set; }

    /// <summary>Docs/40 D5: may renew its own accounts and run its own wallet (Type ≥ Customer).</summary>
    public bool CanRenew { get; set; }

    /// <summary>Docs/40 D5 + Docs/42: may buy new VPN accounts (Type ≥ AccountCreator and a set account prefix).</summary>
    public bool CanCreateAccount { get; set; }

    public bool IsManager { get; set; }

    public bool IsAdmin { get; set; }

    public IDictionary<string, TargetModel> TargetArea { get; set; } = null!;

    /// <summary>VPN accounts owned by the user (Docs/22 D2).</summary>
    public IList<UserVpnAccountModel> Accounts { get; set; } = [];
}
