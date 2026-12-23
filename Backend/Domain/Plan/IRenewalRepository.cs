using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Plan;

public interface IRenewalRepository : IEditableRepository<RenewalEntity>
{
    Task<RenewalEntity?> GetByWalletCredit(int wallet_id);

    Task<Dictionary<int, RenewalEntity>> GetLatestByAccountIds(IEnumerable<int> account_ids);

    /// <summary>
    /// The earliest recorded traffic session for each first-auth renewal,
    /// starting no earlier than that renewal's creation time.
    /// </summary>
    Task<Dictionary<int, DateTime>> GetFirstTrafficSessionStarts(IEnumerable<int> renewal_ids);

    /// <summary>
    /// Every renewal of the accounts, oldest first per account. The
    /// re-baseline command (Docs/46 D2) sums their limits into the view's band
    /// end; nothing on the hot path may use it.
    /// </summary>
    Task<List<RenewalEntity>> GetByAccountIds(IEnumerable<int> account_ids);

    /// <summary>
    /// Every renewal of ONE account, oldest first (Docs/50 phase 5): the input
    /// of the sequential timeline evaluation. Hot-path safe — the queue cap
    /// (D9) keeps the row count of one account small, unlike the all-accounts
    /// <see cref="GetByAccountIds"/>.
    /// </summary>
    Task<List<RenewalEntity>> GetTimelineByAccount(int account_id);

    /// <summary>
    /// The accounts that hold at least one live sequential grant — a row in
    /// <see cref="RenewalState.Queued"/> or <see cref="RenewalState.Active"/> (Docs/50 D8):
    /// the working set of the transition service. Legacy NULL-state rows and terminal
    /// rows need no transition.
    /// </summary>
    Task<List<int>> GetLiveGrantAccountIds();

    /// <summary>
    /// Writes grant transitions (Docs/50 D8) — and nothing else: only the columns the
    /// transition service owns (<see cref="RenewalEntity.State"/>, <see cref="RenewalEntity.StartAt"/>
    /// and a still-pending first-auth grant's deadline) change, so a concurrent usage write on
    /// the same row is never overwritten. A start already stamped is kept.
    /// </summary>
    Task<int> StampGrants(IEnumerable<GrantStamp> stamps);

    /// <summary>
    /// Every plan purchase of a payer whose debit row carries
    /// <paramref name="debit_status"/>, newest-first by the debit row id
    /// (Docs/15 review phase, D2 — the cascade walks them in this order).
    /// </summary>
    Task<List<PurchaseDebitRow>> GetPurchasesByDebitStatus(int user_id, BalanceStatus debit_status);

    /// <summary>The subset of <paramref name="account_ids"/> that has at least one rejected purchase (any payer).</summary>
    Task<HashSet<int>> GetAccountIdsWithRejectedPurchase(IEnumerable<int> account_ids);

    /// <summary>
    /// Newest renewals. A null limit is unlimited and sorts as the largest
    /// value; a renewal without a wallet debit has no price and sorts last.
    /// </summary>
    Task<List<RenewalReportRow>> Search(string? username, string? sort, int take);

    /// <summary>
    /// The pending first-auth activations of active accounts (Docs/39 D7):
    /// the latest renewal of each account, <c>FirstAuth = 1</c> and
    /// <c>ActivationDate</c> still NULL — the input of the hourly read-back.
    /// </summary>
    Task<List<PendingFirstAuthRow>> GetPendingFirstAuth();
}

/// <summary>One pending first-auth activation the hourly job probes the router with (Docs/39 D7).</summary>
public class PendingFirstAuthRow
{
    public int RenewalId { get; set; }

    public int AccountId { get; set; }

    public string Username { get; set; } = "";

    public int RealmId { get; set; }

    /// <summary>
    /// The renewal's purchase time: the panel-side fallback only counts a
    /// connection after it (Docs/39 D7-fallback, Docs/31 D3 revival).
    /// </summary>
    public DateTime RenewalCreated { get; set; }

    public short? Days { get; set; }

    public long? TrafficBytes { get; set; }

    public int? Rate { get; set; }

    public int? Burst { get; set; }
}

public class RenewalReportRow
{
    public int Id { get; set; }

    public string Username { get; set; } = "";

    public byte? Connections { get; set; }

    public short? Days { get; set; }

    public long? TrafficBytes { get; set; }

    public int? Bandwidth { get; set; }

    /// <summary>Debit amount; null for a renewal without a wallet debit.</summary>
    public int? Price { get; set; }

    public DateTime Created { get; set; }

    /// <summary>Display form of <see cref="Created"/>, filled by the application.</summary>
    public string CreatedTitle { get; set; } = "";
}
