namespace PhotonBypass.Portal.Requests;

public class SetPrefixRequest
{
    public string? Target { get; set; }

    /// <summary>Null/empty clears the prefix — new-account creation for the target is frozen then.</summary>
    public string? Prefix { get; set; }
}
