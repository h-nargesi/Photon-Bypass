using PhotonBypass.Domain.OutSource;
using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Application.Plan;

/// <summary>
/// Docs/50 D13: the next-grant notice. When a queued grant starts, its owner is told
/// «پلن بعدی شما شروع شد» through the warning channel — social first, then email, with the
/// same dispatch and stamp-after-success contract as the finish-service warning — and a
/// History row records every delivered notice.
/// </summary>
public interface IGrantNoticeService
{
    /// <param name="grants">The grants that have just started; one notice per grant.</param>
    Task NotifyStartedAsync(IReadOnlyList<RenewalEntity> grants);
}
