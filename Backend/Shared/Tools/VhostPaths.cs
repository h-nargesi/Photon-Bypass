namespace PhotonBypass.Tools;

/// <summary>
/// Layout of a Plesk vhost as the application sees it (Docs/19, Docs/20 D7).
/// The content root is <c>httpdocs</c> — or <c>httpdocs/app</c> for a nested
/// application — and the vhost's <c>private</c> folder is a sibling of
/// <c>httpdocs</c>, outside the web root. Files that must never be served
/// (the secrets, the server configurations) live there or beside it.
/// </summary>
public static class VhostPaths
{
    /// <summary>The vhost's <c>private</c> folder relative to the content root, nearest candidate first.</summary>
    public static IReadOnlyList<string> PrivateDirectoryCandidates { get; } = ["../private", "../../private"];

    /// <summary>Relative path of the secrets file inside the <c>private</c> folder.</summary>
    public const string SecretsFileName = "secrets.json";

    /// <summary>
    /// The vhost's <c>private</c> folder, or null when no candidate exists
    /// (Development, tests): the host then has to be told where to look.
    /// </summary>
    public static string? ResolvePrivateDirectory(string contentRoot) =>
        PrivateDirectoryCandidates
            .Select(candidate => Path.GetFullPath(Path.Combine(contentRoot, candidate)))
            .FirstOrDefault(Directory.Exists);

    /// <summary>The secrets file of the vhost, or null when there is no <c>private</c> folder or no file in it.</summary>
    public static string? ResolveSecretsFile(string contentRoot)
    {
        var private_directory = ResolvePrivateDirectory(contentRoot);

        if (private_directory == null) return null;

        var file = Path.Combine(private_directory, SecretsFileName);

        return File.Exists(file) ? file : null;
    }
}
