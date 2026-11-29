using System.Globalization;

namespace PhotonBypass.ServerBridge.Tunnel;

/// <summary>
/// One SSH destination of the connection test as a literal <c>host:port</c>
/// pair: the address of a server row and its configured SSH port.
/// </summary>
internal readonly record struct HostPort(string Host, int Port)
{
    public static bool TryParse(string? value, out HostPort target)
    {
        target = default;

        if (string.IsNullOrWhiteSpace(value)) return false;

        var separator = value.IndexOf(':');

        if (separator < 1 || separator != value.LastIndexOf(':')) return false;

        var host = value[..separator];
        var port_text = value[(separator + 1)..];

        if (host.Any(char.IsWhiteSpace)) return false;

        if (!int.TryParse(port_text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port < 1 || port > 65535)
            return false;

        target = new HostPort(host, port);

        return true;
    }

    public override string ToString() => $"{Host}:{Port}";
}
