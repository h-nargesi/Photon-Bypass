namespace PhotonBypass.Application.Management.Model;

/// <summary>
/// Admin realm create/update payload. Id = 0 means create.
/// <see cref="CapacityOverrideBytes"/> keeps the three stored meanings:
/// null = sum of the realm's active NAS servers, 0 = closed to new sales, a positive value replaces that sum.
/// The admin form sends bytes; it converts gigabytes itself.
/// </summary>
public class SaveRealmModel
{
    public int Id { get; set; }

    public string Name { get; set; } = null!;

    public string? Title { get; set; }

    public bool IsActive { get; set; }

    public long? CapacityOverrideBytes { get; set; }
}
