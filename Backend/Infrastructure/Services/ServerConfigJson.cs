using System.Text.Json;

namespace PhotonBypass.Infra.Services;

/// <summary>
/// The JSON form of the server configuration files (Docs/20 D7): written
/// indented and in the camel case the admin sees in the config modal, read
/// case-insensitively — a file is meant to be hand-editable, and a hand edit
/// arrives in any casing.
/// </summary>
internal static class ServerConfigJson
{
    public static readonly JsonSerializerOptions Read = new() { PropertyNameCaseInsensitive = true };

    public static readonly JsonSerializerOptions Write = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}
