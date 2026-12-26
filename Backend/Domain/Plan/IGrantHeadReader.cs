using PhotonBypass.Domain.Plan.Entity;

namespace PhotonBypass.Domain.Plan;

/// <summary>
/// The head grant of each account (Docs/50 phase 7, 2026-12-26): the first live sequential
/// row, else the legacy head. The x-ui collector charges usage to the head, never to the
/// account's latest renewal — a queued grant behind the head owns no usage yet.
/// </summary>
public interface IGrantHeadReader
{
    Task<Dictionary<int, RenewalEntity>> GetHeadByAccountIds(IEnumerable<int> account_ids);
}
