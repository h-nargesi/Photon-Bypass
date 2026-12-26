using System.Text.Json;
using Moq;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Plan.Model;
using PhotonBypass.Test.MockOptions;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class RenewalRepositoryMoq : Mock<IRenewalRepository>, IUnitLevelService
{
    public readonly List<RenewalEntity> Data;

    public RenewalRepositoryMoq(TransactionalMockDbContext db_context, WalletRepositoryMoq wallet_repo,
        VpnAccountRepositoryMoq vpn_account_repo, TrafficDataRepositoryMoq traffic_data_repo)
        : this(db_context, wallet_repo, vpn_account_repo, traffic_data_repo, FilePath)
    {
    }

    protected RenewalRepositoryMoq(TransactionalMockDbContext db_context, WalletRepositoryMoq waller_repo,
        VpnAccountRepositoryMoq vpn_account_repo, TrafficDataRepositoryMoq traffic_data_repo, string file_path)
    {
        var raw_text = File.ReadAllText(file_path)
            .PrepareAllDateTimes();
        Data = JsonSerializer.Deserialize<List<RenewalEntity>>(raw_text) ?? [];

        Setup(repository => repository.GetByWalletCredit(It.IsAny<int>()))
            .Returns<int>(wallet_id => Task.FromResult(Data.FirstOrDefault(r => r.WalletCredit == wallet_id)));

        Setup(repository => repository.GetPurchasesByDebitStatus(It.IsAny<int>(), It.IsAny<BalanceStatus>()))
            .Returns<int, BalanceStatus>((user_id, debit_status) =>
            {
                var result = Purchases(waller_repo, vpn_account_repo)
                    .Where(purchase => purchase.UserId == user_id && purchase.Row.Status == debit_status)
                    .OrderByDescending(purchase => purchase.Row.Id)
                    .Select(purchase => purchase.ToRow())
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(repository => repository.GetAccountIdsWithRejectedPurchase(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(account_ids =>
            {
                var mask = account_ids.ToHashSet();

                var result = Purchases(waller_repo, vpn_account_repo)
                    .Where(purchase => mask.Contains(purchase.Account.Id) && purchase.Row.Status == BalanceStatus.Rejected)
                    .Select(purchase => purchase.Account.Id)
                    .ToHashSet();

                return Task.FromResult(result);
            });

        Setup(repository => repository.GetLatestByAccountIds(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(account_ids =>
            {
                var mask = account_ids.ToHashSet();

                var result = Data.Where(r => mask.Contains(r.VpnAccountId))
                    .GroupBy(r => r.VpnAccountId)
                    .ToDictionary(group => group.Key, group => Clone(group.MaxBy(r => r.Id)!));

                return Task.FromResult(result);
            });

        Setup(repository => repository.GetFirstTrafficSessionStarts(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(renewal_ids =>
            {
                var ids = renewal_ids.ToHashSet();
                var result = Data
                    .Where(renewal => ids.Contains(renewal.Id) && renewal.FirstAuth && renewal.ActivationDate == null)
                    .Join(traffic_data_repo.Data,
                        renewal => renewal.VpnAccountId,
                        traffic => traffic.VpnAccountId,
                        (renewal, traffic) => new { renewal.Id, Floor = renewal.StartAt ?? renewal.Created, traffic.StartSession })
                    .Where(row => row.StartSession >= row.Floor)
                    .GroupBy(row => row.Id)
                    .ToDictionary(group => group.Key, group => group.Min(row => row.StartSession));

                return Task.FromResult(result);
            });

        Setup(repository => repository.GetByAccountIds(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(account_ids =>
            {
                var mask = account_ids.ToHashSet();

                var result = Data.Where(r => mask.Contains(r.VpnAccountId))
                    .OrderBy(r => r.Id)
                    .Select(Clone)
                    .ToList();

                return Task.FromResult(result);
            });

        // Docs/50 phase 7: the transition service's working set — accounts with a
        // live sequential grant (Queued or Active)
        Setup(repository => repository.GetLiveGrantAccountIds())
            .Returns(() => Task.FromResult(Data
                .Where(r => r.State is RenewalState.Queued or RenewalState.Active)
                .Select(r => r.VpnAccountId)
                .Distinct()
                .ToList()));

        // Docs/50 phase 7: the transition service writes only the columns it owns
        Setup(repository => repository.StampGrants(It.IsAny<IEnumerable<GrantStamp>>()))
            .Returns<IEnumerable<GrantStamp>>(stamps =>
            {
                var changed = new List<int>();

                foreach (var stamp in stamps)
                {
                    var row = Data.FirstOrDefault(r => r.Id == stamp.RenewalId);

                    // conditional on the previous state, like the SQL write
                    if (row == null || row.State != stamp.FromState) continue;

                    row.State = stamp.State;
                    row.StartAt ??= stamp.StartAt;
                    row.UsageAtStart ??= stamp.UsageAtStart;

                    if (stamp.PendingDeadline is { } deadline && row.ActivationDate is null)
                    {
                        row.ExpirationDate = deadline;
                    }

                    changed.Add(row.Id);
                }

                return Task.FromResult(changed);
            });

        Setup(repository => repository.GetByIds(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(renewal_ids =>
            {
                var mask = renewal_ids.ToHashSet();

                return Task.FromResult(Data.Where(r => mask.Contains(r.Id)).OrderBy(r => r.Id).Select(Clone).ToList());
            });

        // Docs/50 D8: the push marker is stamped once
        Setup(repository => repository.MarkApplied(It.IsAny<int>(), It.IsAny<DateTime>()))
            .Returns<int, DateTime>((renewal_id, applied_at) =>
            {
                var row = Data.FirstOrDefault(r => r.Id == renewal_id);

                if (row is not { AppliedAt: null }) return Task.FromResult(0);

                row.AppliedAt = applied_at;

                return Task.FromResult(1);
            });

        // Docs/50 phase 5: the one-account timeline read (hot-path safe, queue-capped)
        Setup(repository => repository.GetTimelineByAccount(It.IsAny<int>()))
            .Returns<int>(account_id =>
            {
                var result = Data.Where(r => r.VpnAccountId == account_id)
                    .OrderBy(r => r.Id)
                    .Select(Clone)
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(repository => repository.Save(It.IsAny<RenewalEntity>()))
            .Returns<RenewalEntity>(renewal =>
            {
                var existed = Data.FirstOrDefault(r => r.Id == renewal.Id);

                if (existed == null)
                {
                    renewal.Id = Data.Count > 0 ? Data.Max(r => r.Id) + 1 : 1;
                    Data.Add(renewal);
                    db_context.RegisterUndo(() => Data.Remove(renewal));
                }
                else
                {
                    Data.Remove(existed);
                    Data.Add(renewal);
                    db_context.RegisterUndo(() =>
                    {
                        Data.Remove(renewal);
                        Data.Add(existed);
                    });
                }

                return Task.CompletedTask;
            });

        Setup(repository => repository.Save(It.IsAny<IEnumerable<RenewalEntity>>()))
            .Returns<IEnumerable<RenewalEntity>>(renewals =>
            {
                foreach (var renewal in renewals)
                {
                    var existed = Data.FirstOrDefault(r => r.Id == renewal.Id);

                    if (existed == null)
                    {
                        renewal.Id = Data.Count > 0 ? Data.Max(r => r.Id) + 1 : 1;
                        Data.Add(renewal);
                        db_context.RegisterUndo(() => Data.Remove(renewal));
                    }
                    else
                    {
                        Data.Remove(existed);
                        Data.Add(renewal);
                        db_context.RegisterUndo(() =>
                        {
                            Data.Remove(renewal);
                            Data.Add(existed);
                        });
                    }
                }

                return Task.CompletedTask;
            });

        Setup(repository => repository.DbContext).Returns(db_context);

        // mirror of the SQL join of GetPendingFirstAuth (Docs/39 D7, amended Docs/50 D8):
        // the pending first-auth HEAD of each account — never a queued row — joined to
        // an active account for the username and realm
        Setup(repository => repository.GetPendingFirstAuth())
            .Returns(() =>
            {
                // the head, as AccountEntitlementService.MapFacts orders it: the first live
                // sequential row, else the account's last NULL row
                var latest = Data
                    .GroupBy(renewal => renewal.VpnAccountId)
                    .Select(group =>
                    {
                        var sequential = group
                            .Where(renewal => renewal.State is RenewalState.Queued or RenewalState.Active)
                            .OrderBy(renewal => renewal.Id)
                            .FirstOrDefault();

                        return sequential ?? group.Where(renewal => renewal.State == null).MaxBy(renewal => renewal.Id);
                    })
                    .Where(head => head is { State: null or RenewalState.Active })
                    .Select(head => head!)
                    .ToDictionary(head => head.VpnAccountId);

                var result = latest.Values.Join(vpn_account_repo.Data,
                        renewal => renewal.VpnAccountId,
                        account => account.Id,
                        (renewal, account) => (renewal, account))
                    .Where(pair => pair.renewal.FirstAuth && pair.renewal.ActivationDate == null &&
                                   pair.account.Status == VpnAccountStatus.Active)
                    .Select(pair => new PendingFirstAuthRow
                    {
                        RenewalId = pair.renewal.Id,
                        AccountId = pair.account.Id,
                        Username = pair.account.Username,
                        RealmId = pair.account.RealmId,
                        RenewalCreated = pair.renewal.StartAt ?? pair.renewal.Created,
                        Connections = pair.renewal.SimultaneousUser,
                        Days = pair.renewal.TimeLimitInDays,
                        TrafficBytes = pair.renewal.TrafficLimit,
                        Rate = pair.renewal.RateLimitInMeg,
                        Burst = pair.renewal.RateLimitBurstInMeg,
                    })
                    .ToList();

                return Task.FromResult(result);
            });
    }

    private const string FilePath = "Data/Local/renewal.json";

    /// <summary>
    /// Mirror of the purchase join of <c>RenewalRepository.GetPurchasesByDebitStatus</c>:
    /// every renewal with its debit row, payer and VPN account (missing rows are skipped).
    /// </summary>
    private IEnumerable<PurchaseJoin> Purchases(WalletRepositoryMoq wallet_repo, VpnAccountRepositoryMoq vpn_account_repo)
    {
        var wallets = wallet_repo.Data.Values.SelectMany(x => x).ToDictionary(w => w.Id);
        var accounts = vpn_account_repo.Data.ToDictionary(a => a.Id);

        foreach (var renewal in Data)
        {
            if (!wallets.TryGetValue(renewal.WalletDebit, out var row) || !accounts.TryGetValue(renewal.VpnAccountId, out var account))
            {
                continue;
            }

            yield return new PurchaseJoin(renewal, row, row.UserId, account);
        }
    }

    private sealed record PurchaseJoin(RenewalEntity Renewal, WalletEntity Row, int UserId, VpnAccountEntity Account)
    {
        public PurchaseDebitRow ToRow() => new()
        {
            DebitId = Row.Id,
            Amount = Row.Amount,
            InvoiceCode = Row.InvoiceCode,
            VpnAccountId = Account.Id,
            Username = Account.Username,
            AccountStatus = Account.Status,
            OwnerUserId = Account.UserId,
        };
    }

    public static RenewalEntity Clone(RenewalEntity renewal)
    {
        return new RenewalEntity
        {
            Id = renewal.Id,
            VpnAccountId = renewal.VpnAccountId,
            
            SimultaneousUser = renewal.SimultaneousUser,
            TrafficLimit = renewal.TrafficLimit,
            TimeLimitInDays = renewal.TimeLimitInDays,
            RateLimitInMeg = renewal.RateLimitInMeg,
            RateLimitBurstInMeg = renewal.RateLimitBurstInMeg,
            WalletDebit = renewal.WalletDebit,
            WalletCredit = renewal.WalletCredit,
            Comment = renewal.Comment,
            LastSeenCounter = renewal.LastSeenCounter,
            LastPollTime = renewal.LastPollTime,
            TrafficUsed = renewal.TrafficUsed,
            LastActiveTime = renewal.LastActiveTime,
            ExpirationDate = renewal.ExpirationDate,
            CumulativeTrafficLeft = renewal.CumulativeTrafficLeft,
            // Docs/39: the first-auth lifecycle rides the clone like every axis
            FirstAuth = renewal.FirstAuth,
            ActivationDate = renewal.ActivationDate,
            // Docs/50 phase 5/7: the sequential-queue state and its observed start ride the clone
            State = renewal.State,
            StartAt = renewal.StartAt,
            ActivationDeadlineDays = renewal.ActivationDeadlineDays,
            // Docs/50 phase 7 (2026-12-26): the push marker and the usage offset ride the clone
            AppliedAt = renewal.AppliedAt,
            UsageAtStart = renewal.UsageAtStart,
            Created = renewal.Created,
        };
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<RenewalRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<RenewalRepositoryMoq>().Object);
    }
}
