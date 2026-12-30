using System.Data;
using Moq;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Tools;

namespace PhotonBypass.Test.Mock.MockLocalRepository;

internal class InvoiceRepositoryMoq : Mock<IInvoiceRepository>, IUnitLevelService
{
    public const int StartCode = 10000;

    public readonly List<InvoiceEntity> Data = [];

    public InvoiceRepositoryMoq(TransactionalMockDbContext db_context, PanelUserRepositoryMoq panel_user_moq,
        WalletRepositoryMoq wallet_repo, RenewalRepositoryMoq renewal_repo)
    {
        Setup(x => x.GenerateNewInvoiceCode())
            .Returns(() =>
            {
                var result = Data.Count > 0 ? Data.Max(i => i.Code) : StartCode;

                return Task.FromResult(result + 1);
            });

        Setup(x => x.Insert(It.IsAny<InvoiceEntity>()))
            .Returns<InvoiceEntity>(invoice =>
            {
                Data.Add(invoice);
                db_context.RegisterUndo(() => Data.Remove(invoice));

                return Task.FromResult(1);
            });

        Setup(x => x.GetByCode(It.IsAny<int>()))
            .Returns<int>(code => Task.FromResult(Data.FirstOrDefault(i => i.Code == code)));

        Setup(x => x.GetByCodeOwner(It.IsAny<string>(), It.IsAny<int>()))
            .Returns<string, int>((target, code) =>
            {
                var account = panel_user_moq.Data.Values.FirstOrDefault(a => a.Username == target);

                if (account == null)
                {
                    return Task.FromResult<InvoiceEntity?>(null);
                }

                var result = Data.FirstOrDefault(i => i.Code == code && i.UserId == account.Id);

                return Task.FromResult(result);
            });

        Setup(x => x.GetPendingByUser(It.IsAny<int>()))
            .Returns<int>(user_id => Task.FromResult(Data
                .Where(i => i.UserId == user_id && i.Status == InvoiceStatus.Pending)
                .ToList()));

        Setup(x => x.CancelOpenInvoices(It.IsAny<int>()))
            .Returns<int>(user_id =>
            {
                var updated = 0;

                // the single-open-invoice rule (Docs/52 D5): every unpaid
                // open invoice of the payer, any kind
                var open = Data.Where(i => i.UserId == user_id
                                           && i.Status is InvoiceStatus.Pending or InvoiceStatus.Delivered).ToList();

                foreach (var invoice in open)
                {
                    var previous_status = invoice.Status;

                    invoice.Status = InvoiceStatus.Canceled;
                    db_context.RegisterUndo(() => invoice.Status = previous_status);
                    updated++;
                }

                return Task.FromResult(updated);
            });

        Setup(x => x.HasVerifyingInvoice(It.IsAny<int>()))
            .Returns<int>(user_id => Task.FromResult(
                Data.Any(i => i.UserId == user_id && i.Status == InvoiceStatus.Verifying)));

        Setup(x => x.TransitionStatus(It.IsAny<int>(), It.IsAny<InvoiceStatus>(), It.IsAny<InvoiceStatus>()))
            .Returns<int, InvoiceStatus, InvoiceStatus>((code, from, to) =>
            {
                var invoice = Data.FirstOrDefault(i => i.Code == code && i.Status == from);

                if (invoice == null)
                {
                    return Task.FromResult(0);
                }

                invoice.Status = to;
                db_context.RegisterUndo(() => invoice.Status = from);

                return Task.FromResult(1);
            });

        Setup(x => x.RegisterReceipt(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<byte[]?>(), It.IsAny<string?>()))
            .Returns<int, int, byte[]?, string?>((code, amount, image, text) =>
            {
                var invoice = Data.FirstOrDefault(i =>
                    i.Code == code
                    && i.Status is InvoiceStatus.Pending or InvoiceStatus.Delivered
                    && i.ReceiptAt == null);

                if (invoice == null)
                {
                    return Task.FromResult(0);
                }

                var previous_status = invoice.Status;
                var previous_image = invoice.ReceiptImage;
                var previous_text = invoice.ReceiptText;
                var previous_amount = invoice.ReceiptAmount;

                invoice.Status = InvoiceStatus.Verifying;
                invoice.ReceiptAmount = amount;
                invoice.ReceiptImage = image;
                invoice.ReceiptText = text;
                invoice.ReceiptAt = DateTime.Now;

                db_context.RegisterUndo(() =>
                {
                    invoice.Status = previous_status;
                    invoice.ReceiptAmount = previous_amount;
                    invoice.ReceiptImage = previous_image;
                    invoice.ReceiptText = previous_text;
                    invoice.ReceiptAt = null;
                });

                return Task.FromResult(1);
            });

        Setup(x => x.EditReceipt(It.IsAny<int>(), It.IsAny<byte[]?>(), It.IsAny<string?>()))
            .Returns<int, byte[]?, string?>((code, image, text) =>
            {
                var invoice = Data.FirstOrDefault(i =>
                    i.Code == code && i.Status == InvoiceStatus.Verifying && i.ReceiptAt != null);

                if (invoice == null)
                {
                    return Task.FromResult(0);
                }

                var previous_image = invoice.ReceiptImage;
                var previous_text = invoice.ReceiptText;

                invoice.ReceiptImage = image;
                invoice.ReceiptText = text;

                db_context.RegisterUndo(() =>
                {
                    invoice.ReceiptImage = previous_image;
                    invoice.ReceiptText = previous_text;
                });

                return Task.FromResult(1);
            });

        Setup(x => x.Search(It.IsAny<ReceiptSearchFilter>(), It.IsAny<int>(), It.IsAny<int>()))
            .Returns<ReceiptSearchFilter, int, int>((filter, page, page_size) =>
            {
                // the queue is every money document with evidence plus the
                // Gift rows (Docs/51 §1.4)
                IEnumerable<InvoiceEntity> query = Data.Where(i => i.ReceiptAt != null || i.Kind == InvoiceKind.Gift);

                if (filter.Status is { } status)
                {
                    query = query.Where(i => i.Status == status);
                }

                // oldest first, like the real queue (Docs/15 D8); the payer's
                // username/fullname come from the panel-user mock
                var rows = query.OrderBy(i => i.ReceiptAt).ThenBy(i => i.Code)
                    .Select(i =>
                    {
                        var user = panel_user_moq.Data.Values.FirstOrDefault(u => u.Id == i.UserId);

                        return new ReceiptRowModel
                        {
                            Code = i.Code,
                            UserId = i.UserId,
                            Username = user?.Username ?? string.Empty,
                            Fullname = user?.Fullname,
                            Kind = i.Kind,
                            Title = i.Title,
                            TotalPrice = i.TotalPrice,
                            WalletDeduction = i.WalletDeduction,
                            Payable = i.Payable,
                            Status = i.Status,
                            ReceiptAt = i.ReceiptAt,
                            HasImage = i.ReceiptImage != null,
                            ReceiptText = i.ReceiptText,
                            PlanNotDelivered = i.Kind == InvoiceKind.Plan && !Delivered(i.Code),
                        };
                    })
                    .ToList();

                return Task.FromResult((rows.Skip((page - 1) * page_size).Take(page_size).ToList(), rows.Count));
            });

        Setup(x => x.GetReceiptImage(It.IsAny<int>()))
            .Returns<int>(code => Task.FromResult(Data.FirstOrDefault(i => i.Code == code)?.ReceiptImage));

        Setup(x => x.DbContext).Returns(db_context);

        // mirror of the NOT EXISTS of InvoiceRepository.Search: a plan receipt
        // is delivered when a renewal was paid by its credit row
        bool Delivered(int code) => renewal_repo.Data.Any(r =>
            wallet_repo.Data.Values.SelectMany(x => x).Any(w => w.Id == r.WalletCredit && w.InvoiceCode == code));
    }

    public static void CreateInstance(IServiceCollection services)
    {
        services.AddScoped<InvoiceRepositoryMoq>();
        services.AddLazyTransient(provider => provider.GetRequiredService<InvoiceRepositoryMoq>().Object);
    }
}
