using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Account.Entity;

/// <summary>
/// Pricing and wallet-threshold group (Docs/28). Membership is
/// <see cref="PanelUserEntity.GroupId"/>, one group per user.
/// </summary>
[Table("UserGroup")]
public class UserGroupEntity : IBaseEntity
{
    public const string WebsiteCode = "website";

    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>Stable identifier. <see cref="WebsiteCode"/> cannot be deleted.</summary>
    public string Code { get; set; } = null!;

    public string Title { get; set; } = null!;

    /// <summary>
    /// The group's wallet floor (Docs/56 D4, amending Docs/28): mandatory,
    /// always &lt;= 0, default 0. Zero means no credit facility — a negative
    /// balance is below the floor. The personal override lives on
    /// <see cref="PanelUserEntity.PersonalThreshold"/>.
    /// </summary>
    public int Threshold { get; set; } = 0;

    public DateTime Created { get; init; } = DateTime.Now;
}
