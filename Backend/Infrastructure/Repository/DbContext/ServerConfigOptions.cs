namespace PhotonBypass.Infra.Repository.DbContext;

/// <summary>
/// Where the server configurations live as files (Docs/20 D7–D9): one
/// <c>&lt;id&gt;.config</c> JSON per server and, beside it, its
/// <c>&lt;id&gt;.key</c>. Null: the <c>config</c> folder next to the vhost's
/// <c>private</c> folder (the Plesk layout of Docs/19). Development has no
/// such folder and must set <see cref="Path"/>.
/// </summary>
public class ServerConfigOptions
{
    /// <summary>The folder of the files; relative paths resolve against the content root. Null: the vhost's default.</summary>
    public string? Path { get; init; }
}
