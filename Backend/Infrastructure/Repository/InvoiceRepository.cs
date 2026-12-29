using Dapper;
using PhotonBypass.Domain.Account;
using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Domain.Plan.Entity;
using PhotonBypass.Domain.Repository;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;

namespace PhotonBypass.Infra.Repository;

class InvoiceRepository(LocalDbContext context) : DapperRepository<InvoiceEntity>(context), IInvoiceRepository
{
    public IDbContext DbContext { get; } = context;

    public Task<int> GenerateNewInvoiceCode()
    {
        return ExecuteScalarAsync<int>("select next value for InvoiceSequence");
    }

    public Task<int> Insert(InvoiceEntity invoice)
    {
        // the quote snapshot (Docs/29) is written here once and never recomputed;
        // the first-auth twin rides it too (Docs/39 D3)
        var sql = $"""
                   insert into {TableName} ({nameof(InvoiceEntity.Code)}, {nameof(InvoiceEntity.UserId)}, {nameof(InvoiceEntity.VpnAccountId)}, {nameof(InvoiceEntity.Kind)},
                                              {nameof(InvoiceEntity.Title)}, {nameof(InvoiceEntity.TotalPrice)}, {nameof(InvoiceEntity.WalletDeduction)},
                                              {nameof(InvoiceEntity.Payable)}, {nameof(InvoiceEntity.Action)}, {nameof(InvoiceEntity.Status)},
                                              {nameof(InvoiceEntity.PlanId)}, {nameof(InvoiceEntity.QuoteUsers)}, {nameof(InvoiceEntity.QuoteDays)},
                                              {nameof(InvoiceEntity.QuoteTraffic)}, {nameof(InvoiceEntity.QuoteBandwidth)}, {nameof(InvoiceEntity.QuoteBandwidthBurst)},
                                              {nameof(InvoiceEntity.QuoteStartsOnFirstAuth)}, {nameof(InvoiceEntity.QuoteActivationDeadlineDays)}, {nameof(InvoiceEntity.ActorId)})
                   values (@code, @user_id, @vpn_account_id, @kind, @title, @total_price, @wallet_deduction, @payable, @action, @status,
                           @plan_id, @quote_users, @quote_days, @quote_traffic, @quote_bandwidth, @quote_bandwidth_burst,
                           @quote_starts_on_first_auth, @quote_activation_deadline_days, @actor_id)
                   """;

        return ExecuteAsync(sql, new
        {
            code = invoice.Code,
            user_id = invoice.UserId,
            vpn_account_id = invoice.VpnAccountId,
            kind = invoice.Kind,
            title = invoice.Title,
            total_price = invoice.TotalPrice,
            wallet_deduction = invoice.WalletDeduction,
            payable = invoice.Payable,
            action = invoice.Action,
            status = invoice.Status,
            plan_id = invoice.PlanId,
            quote_users = invoice.QuoteUsers,
            quote_days = invoice.QuoteDays,
            quote_traffic = invoice.QuoteTraffic,
            quote_bandwidth = invoice.QuoteBandwidth,
            quote_bandwidth_burst = invoice.QuoteBandwidthBurst,
            quote_starts_on_first_auth = invoice.QuoteStartsOnFirstAuth,
            quote_activation_deadline_days = invoice.QuoteActivationDeadlineDays,
            actor_id = invoice.ActorId,
        });
    }

    /// <summary>
    /// The column list of every ordinary invoice read, qualified with the
    /// row alias: the receipt blob and text (VARBINARY(MAX)/NVARCHAR —
    /// Docs/15 D8) stay out — existence is <see cref="InvoiceEntity.ReceiptAt"/>
    /// and the bytes are served by <see cref="GetReceiptImage"/> alone.
    /// </summary>
    private static readonly string ReadColumns = $"""
                                                 i.{nameof(InvoiceEntity.Code)}
                                                 , i.{nameof(InvoiceEntity.UserId)}
                                                 , i.{nameof(InvoiceEntity.VpnAccountId)}
                                                 , i.{nameof(InvoiceEntity.Kind)}
                                                 , i.{nameof(InvoiceEntity.Title)}
                                                 , i.{nameof(InvoiceEntity.TotalPrice)}
                                                 , i.{nameof(InvoiceEntity.WalletDeduction)}
                                                 , i.{nameof(InvoiceEntity.Payable)}
                                                 , i.{nameof(InvoiceEntity.Action)}
                                                 , i.{nameof(InvoiceEntity.PlanId)}
                                                 , i.{nameof(InvoiceEntity.QuoteUsers)}
                                                 , i.{nameof(InvoiceEntity.QuoteDays)}
                                                 , i.{nameof(InvoiceEntity.QuoteTraffic)}
                                                 , i.{nameof(InvoiceEntity.QuoteBandwidth)}
                                                 , i.{nameof(InvoiceEntity.QuoteBandwidthBurst)}
                                                 , i.{nameof(InvoiceEntity.QuoteStartsOnFirstAuth)}
                                                 , i.{nameof(InvoiceEntity.QuoteActivationDeadlineDays)}
                                                 , i.{nameof(InvoiceEntity.ActorId)}
                                                 , i.{nameof(InvoiceEntity.Status)}
                                                 , i.{nameof(InvoiceEntity.PurchaseOutcome)}
                                                 , i.{nameof(InvoiceEntity.ReceiptAmount)}
                                                 , i.{nameof(InvoiceEntity.ReceiptAt)}
                                                 , i.{nameof(InvoiceEntity.Created)}
                                                 """;

    public async Task<InvoiceEntity?> GetByCode(int code)
    {
        var sql = $"""
                   select {ReadColumns}
                   from {TableName} i
                   where i.{nameof(InvoiceEntity.Code)} = @code
                   """;

        var result = await QueryAsync<InvoiceEntity>(sql, new { code });

        return result.FirstOrDefault();
    }

    public async Task<InvoiceEntity?> GetByCodeOwner(string target, int code)
    {
        var sql = $"""
                   select {ReadColumns}
                   from {TableName} i
                   join {PanelUserRepository.TableName} a on i.{nameof(InvoiceEntity.UserId)} = a.{nameof(PanelUserEntity.Id)}
                   where i.{nameof(InvoiceEntity.Code)} = @code
                     and a.{nameof(PanelUserEntity.Username)} = @target
                   """;

        var result = await QueryAsync<InvoiceEntity>(sql, new { target, code });

        return result.FirstOrDefault();
    }

    public async Task<List<InvoiceEntity>> GetPendingByUser(int user_id)
    {
        var sql = $"""
                   select {ReadColumns}
                   from {TableName} i
                   where i.{nameof(InvoiceEntity.UserId)} = @user_id
                     and i.{nameof(InvoiceEntity.Status)} = @status
                   """;

        var result = await QueryAsync<InvoiceEntity>(sql, new { user_id, status = (byte)InvoiceStatus.Pending });

        return [.. result];
    }

    public Task<int> CancelPreviousPending(int user_id, InvoiceKind? kind = null)
    {
        // Only invoice rows are touched: wallet rows never carry Pending
        // (credits are Verifying, debits Completed), so the old wallet sweep
        // here was dead code (Docs/34 D5).
        var sql = $"""
                   update {TableName}
                   set {nameof(InvoiceEntity.Status)} = @canceled
                   where {nameof(InvoiceEntity.UserId)} = @user_id
                      and {nameof(InvoiceEntity.Status)} = @pending
                      and (@kind is null or {nameof(InvoiceEntity.Kind)} = @kind);
                   """;

        return ExecuteAsync(sql, new
        {
            user_id,
            pending = (byte)InvoiceStatus.Pending,
            canceled = (byte)InvoiceStatus.Canceled,
            kind = (byte?)kind,
        });
    }

    public Task<int> TransitionStatus(int code, InvoiceStatus from, InvoiceStatus to)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(InvoiceEntity.Status)} = @to
                   where {nameof(InvoiceEntity.Code)} = @code
                     and {nameof(InvoiceEntity.Status)} = @from
                   """;

        return ExecuteAsync(sql, new { code, from, to });
    }

    public Task<int> RegisterReceipt(int code, byte[]? image, string? text)
    {
        var sql = $"""
                   update {TableName}
                   set {nameof(InvoiceEntity.Status)} = @verifying,
                       {nameof(InvoiceEntity.ReceiptImage)} = @image,
                       {nameof(InvoiceEntity.ReceiptText)} = @text,
                       {nameof(InvoiceEntity.ReceiptAt)} = GETDATE()
                   where {nameof(InvoiceEntity.Code)} = @code
                     and {nameof(InvoiceEntity.Status)} = @pending
                     and {nameof(InvoiceEntity.ReceiptAt)} is null
                   """;

        return ExecuteAsync(sql, new { code, image, text, verifying = InvoiceStatus.Verifying, pending = InvoiceStatus.Pending });
    }

    public async Task<(List<ReceiptRowModel> Rows, int TotalCount)> Search(ReceiptSearchFilter filter, int page, int page_size)
    {
        var parameters = new DynamicParameters();

        // the receipt image is a VARBINARY(MAX) blob: the queue never selects it,
        // only whether one exists (Docs/15 review phase, D8)
        var status_filter = string.Empty;

        if (filter.Status is { } status)
        {
            status_filter = $"and i.{nameof(InvoiceEntity.Status)} = @status";
            parameters.Add("status", (byte)status);
        }

        var receipt_filter = $"i.{nameof(InvoiceEntity.ReceiptAt)} is not null";

        var total = await ExecuteScalarAsync<int>($"select count(*) from {TableName} i where {receipt_filter} {status_filter}", parameters);

        var sql = $"""
                   select i.{nameof(InvoiceEntity.Code)}
                          , i.{nameof(InvoiceEntity.UserId)}
                          , pu.{nameof(PanelUserEntity.Username)}
                          , ltrim(rtrim(isnull(pu.{nameof(PanelUserEntity.Name)}, '') + ' ' + isnull(pu.{nameof(PanelUserEntity.Surname)}, ''))) as {nameof(ReceiptRowModel.Fullname)}
                          , i.{nameof(InvoiceEntity.Kind)}
                          , i.{nameof(InvoiceEntity.Title)}
                          , i.{nameof(InvoiceEntity.TotalPrice)}
                          , i.{nameof(InvoiceEntity.WalletDeduction)}
                          , i.{nameof(InvoiceEntity.Payable)}
                          , i.{nameof(InvoiceEntity.Status)}
                          , i.{nameof(InvoiceEntity.ReceiptAt)}
                          , cast(case when i.{nameof(InvoiceEntity.ReceiptImage)} is null then 0 else 1 end as bit) as {nameof(ReceiptRowModel.HasImage)}
                          , i.{nameof(InvoiceEntity.ReceiptText)}
                          , cast(case when i.{nameof(InvoiceEntity.Kind)} = @plan
                                        and not exists (select 1
                                                        from {RenewalRepository.TableName} rn
                                                        join {WalletRepository.TableName} w on w.{nameof(WalletEntity.Id)} = rn.{nameof(RenewalEntity.WalletCredit)}
                                                        where w.{nameof(WalletEntity.InvoiceCode)} = i.{nameof(InvoiceEntity.Code)})
                                       then 1 else 0 end as bit) as {nameof(ReceiptRowModel.PlanNotDelivered)}
                   from {TableName} i
                   left join {PanelUserRepository.TableName} pu on pu.{nameof(PanelUserEntity.Id)} = i.{nameof(InvoiceEntity.UserId)}
                   where {receipt_filter} {status_filter}
                   order by i.{nameof(InvoiceEntity.ReceiptAt)}, i.{nameof(InvoiceEntity.Code)}
                   offset @skip rows fetch next @take rows only
                   """;

        parameters.Add("plan", (byte)InvoiceKind.Plan);
        parameters.Add("skip", (page - 1) * page_size);
        parameters.Add("take", page_size);

        var rows = await QueryAsync<ReceiptRowModel>(sql, parameters);

        return ([.. rows], total);
    }

    public async Task<byte[]?> GetReceiptImage(int code)
    {
        var sql = $"""
                   select {nameof(InvoiceEntity.ReceiptImage)}
                   from {TableName}
                   where {nameof(InvoiceEntity.Code)} = @code
                   """;

        return await ExecuteScalarAsync<byte[]>(sql, new { code });
    }
}
