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
        UserGroupRepositoryMoq group_moq)
        : this(db_context, panel_user_moq, group_moq, FilePath)
    {
    }

    protected WalletRepositoryMoq(TransactionalMockDbContext db_context, PanelUserRepositoryMoq panel_user_moq,
        UserGroupRepositoryMoq group_moq, string file_path)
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

        Setup(x => x.GetUserIdsBelowGroupThreshold())
            .Returns(() =>
            {
                var thresholds = group_moq.Data.ToDictionary(group => group.Id, group => group.Threshold);

                var result = panel_user_moq.Data.Values
                    .Where(user =>
                    {
                        if (user.GroupId is not int group_id
                            || !thresholds.TryGetValue(group_id, out var threshold)
                            || threshold == null)
                        {
                            return false;
                        }

                        var rows = Data.TryGetValue(user.Id, out var found) ? found : [];

                        return CountedBalance(rows, true) < threshold;
                    })
                    .Select(user => user.Id)
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(x => x.GetUserIdsWithGroupThreshold())
            .Returns(() =>
            {
                var ruled = group_moq.Data.Where(group => group.Threshold != null).Select(group => group.Id).ToHashSet();

                var result = panel_user_moq.Data.Values
                    .Where(user => user.GroupId is int group_id && ruled.Contains(group_id))
                    .Select(user => user.Id)
                    .ToList();

                return Task.FromResult(result);
            });

        Setup(x => x.GetBalance(It.IsAny<int>(), It.IsAny<bool>()))
            .Returns<int, bool>((user_id, include_verifying) =>
                Task.FromResult(Data.TryGetValue(user_id, out var list) ? CountedBalance(list, include_verifying) : 0));

        Setup(x => x.GetBalances(It.IsAny<IEnumerable<int>>()))
            .Returns<IEnumerable<int>>(user_ids =>
            {
                var result = user_ids.Distinct()
                    .Where(Data.ContainsKey)
                    .ToDictionary(user_id => user_id, user_id => CountedBalance(Data[user_id], true));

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

    /// <summary>Mirror of <c>WalletRepository.CountedRowSql</c> (Docs/15 note 4).</summary>
    public static int CountedBalance(List<WalletEntity> rows, bool include_verifying)
    {
        var has_rejected = rows.Any(w => w.Status == BalanceStatus.Rejected);

        return rows.Where(w => w.Status is BalanceStatus.Completed or BalanceStatus.Rejected
                                      || (w.Status == BalanceStatus.Verifying && include_verifying && !has_rejected))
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
