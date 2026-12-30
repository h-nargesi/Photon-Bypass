using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Test.MockOptions;
using PhotonBypass.Tools;
using System.Data;
using System.Text.Json;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class WalletRepositoryMoq : Mock<IWalletRepository>, IUnitLevelService
{
    public readonly Dictionary<int, List<WalletEntity>> Data;

    public WalletRepositoryMoq(TransactionalMockDbContext db_context, PanelUserRepositoryMoq panel_user_moq,
        UserGroupRepositoryMoq group_moq, VpnAccountRepositoryMoq vpn_account_moq, IServiceProvider services)
        : this(db_context, panel_user_moq, group_moq, vpn_account_moq, services, FilePath)
    {
    }

    protected WalletRepositoryMoq(TransactionalMockDbContext db_context, PanelUserRepositoryMoq panel_user_moq,
        UserGroupRepositoryMoq group_moq, VpnAccountRepositoryMoq vpn_account_moq, IServiceProvider services,
        string file_path)
    {
        var raw_text = File.ReadAllText(file_path)
            .PrepareAllDateTimes();
        Data = JsonSerializer.Deserialize<List<WalletEntity>>(raw_text)
                       ?.GroupBy(x => x.UserId).ToDictionary(k => k.Key, v => v.ToList())
                   ?? [];

        Setup(x => x.GetTransactions(It.IsAny<int>()))
            .Returns<int>(user_id =>
            {
                if (!Data.TryGetValue(user_id, out var list))
                {
                    list = [];
                }

                return Task.FromResult(list);
            });

        Setup(x => x.GetInvoice(It.IsAny<string>(), It.IsAny<int>()))
            .Returns<string, int>((user, code) =>
            {
                if (!panel_user_moq.Data.TryGetValue(user, out var account))
                {
                    return Task.FromResult(new List<WalletEntity>());
                }

                if (!Data.TryGetValue(account.Id, out var wallets))
                {
                    return Task.FromResult(new List<WalletEntity>());
                }

                var result = wallets.Where(r => r.InvoiceCode == code)
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(x => x.GetHistory(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()))
            .Returns<int, int, int>((user_id, page, page_size) =>
            {
                var rows = Data.TryGetValue(user_id, out var list)
                    ? list.OrderByDescending(w => w.Id).ToList()
                    : [];

                return Task.FromResult((rows.Skip((page - 1) * page_size).Take(page_size).ToList(), rows.Count));
            });

        Setup(x => x.GetWalletsAmount(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(ids =>
            {
                var mask_id = ids.ToHashSet();

                var result = Data.Values.SelectMany(x => x.Where(r => mask_id.Contains(r.Id)))
                     .ToDictionary(k => k.Id, v => v.Amount);

                return Task.FromResult(result);
            });

        // the scope query mirror (Docs/51 §4 / Docs/52 §6): causes per account
        // resolved by payer — ownerless users pay for themselves, an Owner
        // set is a dependent who cannot renew and resolves on the owner
        Setup(x => x.GetFinancialBlockingScope(It.IsAny<IReadOnlyCollection<int>?>()))
            .Returns<IReadOnlyCollection<int>?>(payer_ids =>
            {
                // resolved lazily: the renewal moq depends on this moq, so a
                // constructor dependency would be a cycle
                var renewal_moq = services.GetRequiredService<RenewalRepositoryMoq>();
                var historical_accounts = payer_ids is { Count: > 0 }
                    ? renewal_moq.Data
                        .Where(r => payer_ids.Any(id => Data.TryGetValue(id, out var wallet) && wallet.Any(w => w.Id == r.WalletDebit)))
                        .Select(r => r.VpnAccountId)
                        .ToHashSet()
                    : [];
                var users = panel_user_moq.Data.Values
                    .Where(user => user.Status != PanelUserStatus.Deactivated)
                    .Select(user => (User: user, PayerId: user.Owner is int owner ? owner : user.Id));

                var rejected_purchases = renewal_moq.Data
                    .Where(r => Data.Values.SelectMany(x => x).Any(w => w.Id == r.WalletDebit && w.Status == BalanceStatus.Rejected))
                    .Select(r => r.VpnAccountId)
                    .ToHashSet();

                var result = users.SelectMany(entry =>
                    {
                        var payer = panel_user_moq.Data.Values.FirstOrDefault(p => p.Id == entry.PayerId);
                        var payer_rows = Data.TryGetValue(entry.PayerId, out var found) ? found : [];
                        var payer_wallet = CountedBalance(payer_rows);
                        var payer_threshold = payer?.PersonalThreshold
                            ?? (payer?.GroupId is int group_id ? group_moq.Data.FirstOrDefault(g => g.Id == group_id)?.Threshold : null);
                        var payer_has_rejected = payer_rows.Any(w => w.Status == BalanceStatus.Rejected && w.Direction == BalanceDirection.Debit);

                        return vpn_account_moq.Data
                            .Where(account => account.UserId == entry.User.Id
                                && account.Status is VpnAccountStatus.Active or VpnAccountStatus.Blocked
                                && (payer_ids is not { Count: > 0 } || payer_ids.Contains(entry.PayerId)
                                    || historical_accounts.Contains(account.Id)))
                            .Select(account => new FinancialBlockingRow
                            {
                                VpnAccountId = account.Id,
                                Username = account.Username,
                                OwnerUserId = entry.User.Id,
                                PayerId = entry.PayerId,
                                AccountStatus = account.Status,
                                BelowFloor = payer_threshold is int threshold && payer_wallet < threshold,
                                DirectCascade = rejected_purchases.Contains(account.Id),
                                InheritedCascade = entry.User.Id != entry.PayerId && payer_has_rejected,
                            });
                    })
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(x => x.GetBalance(It.IsAny<int>()))
            .Returns<int>(user_id =>
                Task.FromResult(Data.TryGetValue(user_id, out var list) ? CountedBalance(list) : 0));

        Setup(x => x.GetBalances(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(user_ids =>
            {
                var result = user_ids.Distinct()
                    .Where(Data.ContainsKey)
                    .ToDictionary(user_id => user_id, user_id => CountedBalance(Data[user_id]));

                return Task.FromResult(result);
            });

        Setup(x => x.SetInvoiceRowsStatus(It.IsAny<int>(), It.IsAny<BalanceDirection>(), It.IsAny<BalanceStatus>(), It.IsAny<BalanceStatus>()))
            .Returns<int, BalanceDirection, BalanceStatus, BalanceStatus>((invoice_code, direction, from, to) =>
            {
                var rows = Data.Values.SelectMany(x => x)
                    .Where(r => r.InvoiceCode == invoice_code && r.Direction == direction && r.Status == from)
                    .ToList();

                SetStatus(db_context, rows, from, to);

                return Task.FromResult(rows.Count);
            });

        Setup(x => x.SetRowsStatus(It.IsAny<IEnumerable<int>>(), It.IsAny<BalanceStatus>(), It.IsAny<BalanceStatus>()))
            .Returns<IEnumerable<int>, BalanceStatus, BalanceStatus>((ids, from, to) =>
            {
                var mask_id = ids.ToHashSet();

                var rows = Data.Values.SelectMany(x => x)
                    .Where(r => mask_id.Contains(r.Id) && r.Status == from)
                    .ToList();

                SetStatus(db_context, rows, from, to);

                return Task.FromResult(rows.Count);
            });

        Setup(x => x.Save(It.IsAny<WalletEntity>()))
            .Returns<WalletEntity>(wallet =>
            {
                Add(db_context, Data, wallet);

                return Task.CompletedTask;
            });

        Setup(x => x.Save(It.IsAny<IEnumerable<WalletEntity>>()))
            .Returns<IEnumerable<WalletEntity>>(wallets =>
            {
                foreach (var wallet in wallets)
                    Add(db_context, Data, wallet);

                return Task.CompletedTask;
            });

        Setup(x => x.DbContext).Returns(db_context);
    }

    /// <summary>Mirror of <c>WalletRepository.CountedRowSql</c> (Docs/52 §0): a Verifying receipt never counts.</summary>
    public static int CountedBalance(List<WalletEntity> rows)
    {
        return rows.Where(w => w.Status is BalanceStatus.Completed or BalanceStatus.Rejected)
            .Sum(w => w.Amount * (int)w.Direction);
    }

    private static void SetStatus(TransactionalMockDbContext db_context, List<WalletEntity> rows, BalanceStatus from, BalanceStatus to)
    {
        foreach (var row in rows)
        {
            row.Status = to;
            db_context.RegisterUndo(() => row.Status = from);
        }
    }

    private static void Add(TransactionalMockDbContext db_context, Dictionary<int, List<WalletEntity>> data,
        WalletEntity wallet)
    {
        if (!data.TryGetValue(wallet.UserId, out var list))
        {
            data[wallet.UserId] = list = [];
        }

        if (wallet.Id < 1)
        {
            wallet.Id = data.Values.SelectMany(x => x).Select(i => i.Id).DefaultIfEmpty(0).Max() + 1;
            list.Add(wallet);
            db_context.RegisterUndo(() => list.Remove(wallet));
        }
        else
        {
            var ex = list.FirstOrDefault(w => w.Id == wallet.Id);
            if (ex != null)
            {
                var snapshot = new WalletEntity
                {
                    Id = ex.Id,
                    UserId = ex.UserId,
                    Action = ex.Action,
                    ActorId = ex.ActorId,
                    Status = ex.Status,
                    Amount = ex.Amount,
                    Description = ex.Description,
                    Direction = ex.Direction,
                    InvoiceCode = ex.InvoiceCode,
                    ReferenceCode = ex.ReferenceCode,
                    RenewId = ex.RenewId,
                };
                db_context.RegisterUndo(() =>
                {
                    ex.Action = snapshot.Action;
                    ex.ActorId = snapshot.ActorId;
                    ex.Status = snapshot.Status;
                    ex.Amount = snapshot.Amount;
                    ex.Description = snapshot.Description;
                    ex.Direction = snapshot.Direction;
                    ex.InvoiceCode = snapshot.InvoiceCode;
                    ex.ReferenceCode = snapshot.ReferenceCode;
                    ex.RenewId = snapshot.RenewId;
                });

                ex.Action = wallet.Action;
                ex.ActorId = wallet.ActorId;
                ex.Status = wallet.Status;
                ex.Amount = wallet.Amount;
                ex.Description = wallet.Description;
                ex.Direction = wallet.Direction;
                ex.InvoiceCode = wallet.InvoiceCode;
                ex.ReferenceCode = wallet.ReferenceCode;
                ex.RenewId = wallet.RenewId;
            }
        }
    }

    private const string FilePath = "Data/Local/wallet.json";

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<WalletRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<WalletRepositoryMoq>().Object);
    }
}
