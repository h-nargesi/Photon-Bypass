using PhotonBypass.Tools;
using System.Text.Json.Serialization;

namespace PhotonBypass.Application.Management.Model;

/// <summary>API row of the admin realm list. Customers never receive this shape.</summary>
public class RealmRowModel
{
    public int Id { get; set; }

    public string Name { get; set; } = null!;

    /// <summary>Stored title; null when the customer-facing text falls back to <see cref="Name"/>.</summary>
    public string? Title { get; set; }

    public bool IsActive { get; set; }

    public long? CapacityOverrideBytes { get; set; }

    [JsonConverter(typeof(UnixTimestampConverter))]
    public DateTime Created { get; set; }

    public string CreatedTitle { get; set; } = null!;
}
