namespace PhotonBypass.Domain.Management.Model;

public class DataPlaneInfoModel
{
    public string? Kind { get; init; }

    public bool SupportsOvpnCert { get; init; }

    public bool SupportsPasswordChange { get; init; }

    /// <summary>
    /// True for x-ui data-planes, where the credential-change path is an
    /// automatic UUID rotation (Docs/16 D4) instead of a password change.
    /// </summary>
    public bool SupportsCredentialRotation { get; init; }

    /// <summary>
    /// True when the realm's data plane can sync one account's usage on demand
    /// (Docs/43 D4): the dashboard offers the refresh action by this flag alone.
    /// </summary>
    public bool SupportsTrafficRefresh { get; init; }
}
