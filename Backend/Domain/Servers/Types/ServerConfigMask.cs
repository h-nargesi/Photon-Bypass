using System.Text;
using PhotonBypass.Domain.Servers.JsonType;
using PhotonBypass.ErrorHandler;

namespace PhotonBypass.Domain.Servers.Types;

/// <summary>
/// Read-mask and write-merge of a server configuration (Docs/20 D8 kept: a
/// secret never leaves the server). A config handed to the admin carries
/// <see cref="Secret"/> in place of every stored secret and never the SSH
/// private key; a config written back is merged on the stored one — an
/// untouched sentinel keeps the stored value, any other value replaces it
/// and a removed key or null clears it. The private key is never part of the
/// config content: <see cref="Mask"/> drops it, <see cref="Restore"/> always
/// carries the stored one, <see cref="RejectInlineKey"/> refuses one sent
/// inside a config and <see cref="NormalizeKey"/> is the validation of the
/// key's own channel (<c>set-ssh-key</c> / <c>sshKey</c>).
/// </summary>
public static class ServerConfigMask
{
    public const string Secret = "••••••";

    /// <summary>A copy with every secret replaced by <see cref="Secret"/> (null stays null) and no private key.</summary>
    public static ServerConfiguration Mask(ServerConfiguration source)
    {
        var masked = Copy(source);

        if (masked.SshConfig is { } ssh)
        {
            ssh.Password = Hide(ssh.Password);
            ssh.PassPhrase = Hide(ssh.PassPhrase);
            ssh.PrivateKey = null;
        }

        if (masked.WebApiConfig is { } web)
        {
            web.Password = Hide(web.Password);
        }

        if (masked.DataBaseInfo is { } database)
        {
            database.ConnectionString = Hide(database.ConnectionString);
        }

        return masked;
    }

    /// <summary>A copy without the private key (D5): the form that is stored as a config file or JSON.</summary>
    public static ServerConfiguration WithoutKey(ServerConfiguration source)
    {
        var copy = Copy(source);

        if (copy.SshConfig != null) copy.SshConfig.PrivateKey = null;

        return copy;
    }

    /// <summary>Whether any of the four secret fields still carries the sentinel.</summary>
    public static bool Contains(ServerConfiguration config) =>
        IsMask(config.SshConfig?.Password) ||
        IsMask(config.SshConfig?.PassPhrase) ||
        IsMask(config.WebApiConfig?.Password) ||
        IsMask(config.DataBaseInfo?.ConnectionString);

    /// <summary>
    /// A copy of <paramref name="sent"/> whose sentinel fields take the
    /// <paramref name="stored"/> value (null when none is stored); the private
    /// key is always the stored one — a config never carries it (D5).
    /// </summary>
    public static ServerConfiguration Restore(ServerConfiguration sent, ServerConfiguration? stored)
    {
        var merged = Copy(sent);
        var stored_ssh = stored?.SshConfig;

        if (merged.SshConfig is { } ssh)
        {
            ssh.Password = Reveal(ssh.Password, stored_ssh?.Password);
            ssh.PassPhrase = Reveal(ssh.PassPhrase, stored_ssh?.PassPhrase);
            ssh.PrivateKey = stored_ssh?.PrivateKey;
        }

        if (merged.WebApiConfig is { } web)
        {
            web.Password = Reveal(web.Password, stored?.WebApiConfig?.Password);
        }

        if (merged.DataBaseInfo is { } database)
        {
            database.ConnectionString = Reveal(database.ConnectionString, stored?.DataBaseInfo?.ConnectionString);
        }

        return merged;
    }

    /// <summary>Refuses a config that carries its private key inline (400): the key only travels through its own channel.</summary>
    public static void RejectInlineKey(ServerConfiguration? config)
    {
        if (config?.SshConfig?.PrivateKey == null) return;

        throw new UserException(
            "کلید خصوصی SSH فقط با آپلود فایل ثبت می‌شود؛ داخل کانفیگ پذیرفته نمی‌شود!",
            $"An inline {nameof(SshConfig.PrivateKey)} is not accepted (Docs/20 D5): send the key through set-ssh-key or the sshKey field.",
            400);
    }

    /// <summary>
    /// The key text of the key channel: trimmed, blank → null, otherwise an
    /// OpenSSH private key of at most <see cref="SshTunnelConfig.MaxKeyBytes"/>.
    /// </summary>
    public static string? NormalizeKey(string? key)
    {
        key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();

        if (key == null) return null;

        if (!SshTunnelConfig.HasOpenSshKey(key))
        {
            throw new UserException("کلید خصوصی SSH معتبر نیست!",
                $"The SSH private key must be an OpenSSH one ({SshTunnelConfig.OpenSshKeyHeader}).");
        }

        if (Encoding.UTF8.GetByteCount(key) > SshTunnelConfig.MaxKeyBytes)
        {
            throw new UserException("حجم فایل کلید بیش از حد مجاز است!",
                $"The SSH private key exceeds {SshTunnelConfig.MaxKeyBytes} bytes.");
        }

        return key;
    }

    private static ServerConfiguration Copy(ServerConfiguration source) => new()
    {
        Transport = source.Transport,
        SshConfig = source.SshConfig == null ? null : new SshConfig
        {
            Username = source.SshConfig.Username,
            Password = source.SshConfig.Password,
            Port = source.SshConfig.Port,
            PrivateKey = source.SshConfig.PrivateKey,
            PassPhrase = source.SshConfig.PassPhrase,
            HostKeySha256 = source.SshConfig.HostKeySha256,
        },
        WebApiConfig = source.WebApiConfig == null ? null : new WebApiConfig
        {
            HostName = source.WebApiConfig.HostName,
            Port = source.WebApiConfig.Port,
            Username = source.WebApiConfig.Username,
            Password = source.WebApiConfig.Password,
            Ssl = source.WebApiConfig.Ssl,
            BasePath = source.WebApiConfig.BasePath,
            InboundId = source.WebApiConfig.InboundId,
        },
        DataBaseInfo = source.DataBaseInfo == null ? null : new DataBaseInfo
        {
            Type = source.DataBaseInfo.Type,
            ConnectionString = source.DataBaseInfo.ConnectionString,
        },
    };

    private static string? Hide(string? value) => value == null ? null : Secret;

    private static string? Reveal(string? sent, string? stored) => IsMask(sent) ? stored : sent;

    private static bool IsMask(string? value) => string.Equals(value, Secret, StringComparison.Ordinal);
}
