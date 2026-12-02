using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PhotonBypass.Domain.Static;

[Table("Price")]
public class PriceEntity : IBaseEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    public PriceStates State { get; set; } = PriceStates.Active;

    public string Title { get; set; } = null!;

    public string Caption { get; set; } = null!;

    public string Description { get; set; } = null!;

    public DateTime Created { get; init; } = DateTime.Now;
}

public enum PriceStates
{
    Inactive = 0,
    Active = 1,
}