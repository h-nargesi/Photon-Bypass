using System.ComponentModel.DataAnnotations;

namespace PhotonBypass.ServerBridge;

public class ServerBridgeOptions
{
    public int SshConnectTimeoutSeconds { get; set; } = 15;

    public int SshKeepAliveIntervalSeconds { get; set; } = 30;

    public int SshCommandTimeoutSeconds { get; set; } = 30;

    public int Tik4NetOpenTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Idle lifetime of a pooled SSH tunnel session (Docs/25 D5): a session
    /// with no activity for this long is disconnected by the sweep. The traffic
    /// collector and the hourly job keep a live server's session warm.
    /// </summary>
    [Range(60, 86400)]
    public int SshTunnelIdleSeconds { get; set; } = 900;
}
