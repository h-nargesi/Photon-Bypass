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
    /// null = the hourly sweep ignores members and the purchase floor is 0.
    /// A value is the floor and is always &lt;= 0.
    /// </summary>
    public int? Threshold { get; set; }

    public DateTime Created { get; init; } = DateTime.Now;
}
