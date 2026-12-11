using System.ComponentModel.DataAnnotations;

namespace PhotonBypass.Xui.Application;

public class XuiTrafficOptions
{
    public const int DefaultIntervalSeconds = 300;

    public const int DefaultLockThresholdSeconds = 240;

    public const int DefaultRefreshMinAgeSeconds = 30;

    public const int DefaultRefreshWaitSeconds = 15;

    [Range(60, 86_400)]
    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    [Range(30, 3_600)]
    public int LockThresholdSeconds { get; set; } = DefaultLockThresholdSeconds;

    /// <summary>Docs/43 D6: a successful poll younger than this answers <c>Fresh</c> without a remote read.</summary>
    [Range(0, 86_400)]
    public int RefreshMinAgeSeconds { get; set; } = DefaultRefreshMinAgeSeconds;

    /// <summary>Docs/43 D5: how long an on-demand sync queues for the realm token before it answers <c>Busy</c>.</summary>
    [Range(1, 86_400)]
    public int RefreshWaitSeconds { get; set; } = DefaultRefreshWaitSeconds;
}
