using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Model;

namespace PhotonBypass.Domain.Account.Entity;

/// <summary>
/// Panel-user half of the old <c>Account</c> split (Docs/22 D1): portal
/// login, identity and wallet live here; every VPN identity lives on a
/// <see cref="VpnAccountEntity"/> owned by this user.
/// </summary>
[Table("PanelUser")]
public class PanelUserEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>Portal-only status (Docs/22 D12): 0=Active, 2=Deactivated (login blocked).</summary>
    public PanelUserStatus Status { get; set; } = PanelUserStatus.Active;

    public string Username { get; init; } = null!;

    public string Password { get; set; } = null!;

    /// <summary>Manager this user is a subordinate of (Docs/20 §3); null = independent.</summary>
    public int? Owner { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;

    // Account Personal Info

    public string? Name { get; set; }

    public string? Surname { get; set; }

    [NotMapped]
    public string Fullname => (Name + " " + Surname).Trim();

    public string? Mobile { get; set; }

    public bool IsMobileValid { get; set; }

    [NotMapped]
    public string? MobileNumber => IsMobileValid ? Mobile : null;

    public string? Email { get; set; }

    public bool IsEmailValid { get; set; }

    [NotMapped]
    public string? EmailAddress => IsEmailValid ? Email : null;

    // Telegram: the chat bound through the one-time deep-link flow; null = not
    // connected. No validity flag — unlike email/mobile, reaching this column
    // means the chat authenticated itself via the bot link.
    public long? TelegramChatId { get; set; }

    [NotMapped]
    public string Picture => AccountBusiness.PicturePath + Id;

    // Profile Info

    /// <summary>Pricing group (Docs/28). Null only for the admin account.</summary>
    public int? GroupId { get; set; }

    /// <summary>
    /// The user-type ladder (Docs/40): Dependent &lt; Customer &lt;
    /// AccountCreator &lt; Manager &lt; Admin. An Owner forces Dependent —
    /// the database CHECK and the application keep that invariant.
    /// </summary>
    public PanelUserType Type { get; set; } = PanelUserType.Dependent;

    /// <summary>
    /// Namespace root of this user's future VPN usernames (Docs/42): a new
    /// username = <c>AccountPrefix</c> + suffix. Register, Create and the
    /// migration default it to <see cref="Username"/>; NULL only ever comes
    /// from the admin's deliberate clear (set-prefix) and freezes new-account
    /// creation for this user. Existing VPN account names never change.
    /// </summary>
    public string? AccountPrefix { get; set; }

    /// <summary>
    /// The payer's personal threshold override (Docs/56 D5, Docs/51 §4): null
    /// inherits the group floor, a set value (always &lt;= 0) overrides it for
    /// this payer alone. Admin-edited.
    /// </summary>
    public int? PersonalThreshold { get; set; }
}
