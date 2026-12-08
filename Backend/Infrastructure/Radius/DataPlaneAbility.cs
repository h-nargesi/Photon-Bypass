namespace PhotonBypass.Infra.Radius;

/// <summary>
/// What a data plane can do beyond the base contract (Docs/43 D4). An adapter
/// declares its abilities on the keyed sync service; a plane that lacks one
/// stubs the matching member. The dispatcher is the only reader — the layers
/// above never learn which kind answered.
/// </summary>
[Flags]
public enum DataPlaneAbility
{
    None = 0,

    /// <summary>The usage of a single account can be synced on demand (Docs/43).</summary>
    AccountTrafficRefresh = 1,
}
