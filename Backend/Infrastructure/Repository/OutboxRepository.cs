using PhotonBypass.Domain.Outbox;
using PhotonBypass.Domain.Outbox.Entity;
using PhotonBypass.Domain.Outbox.Model;
using PhotonBypass.Infra.Database;
using PhotonBypass.Infra.Repository.DbContext;
using PhotonBypass.Tools;

namespace PhotonBypass.Infra.Repository;

/// <summary>
/// Transactional-outbox storage (Docs/52 §9, Docs/56 D6–D8). Every statement
/// enlists in the caller's open transaction. The claim is one atomic UPDATE;
/// each outcome write guards its transition by the claim's run and attempt
/// (the fence — a superseded claim changes nothing) and appends the attempt's
/// audit row only when its own transition landed (<c>@@ROWCOUNT</c>).
/// </summary>
class OutboxRepository(LocalDbContext context) : DapperRepository<OutboxEntity>(context), IOutboxRepository
{
    private const byte Pending = (byte)OutboxStatus.Pending;
    private const byte Running = (byte)OutboxStatus.Running;
    private const byte Applied = (byte)OutboxStatus.Applied;
    private const byte Failed = (byte)OutboxStatus.Failed;
    private const byte Closed = (byte)OutboxStatus.Closed;

    private static string AttemptTable => EntityExtensions.GetTableName<OutboxAttemptEntity>();

    private static string AttemptId => EntityExtensions.GetColumnName<OutboxAttemptEntity>(x => x.Id);

    public async Task<OutboxEntity> Enqueue(OutboxEffectKind kind, int source_id, int destination_id)
    {
        // MERGE under HOLDLOCK is the atomic upsert: the key range is locked,
        // so two concurrent first-time dispatches serialize on the unique
        // work key and the loser's merge finds the winner's row. A terminal
        // row is reset for a new run; an open row is returned unchanged.
        var sql = $"""
                   merge into {TableName} with (holdlock) as target
                   using (select @kind as Kind, @source_id as SourceId, @destination_id as DestinationId) as src
                      on  target.{nameof(OutboxEntity.Kind)} = src.Kind
                      and target.{nameof(OutboxEntity.SourceId)} = src.SourceId
                      and target.{nameof(OutboxEntity.DestinationId)} = src.DestinationId
                   when matched and target.{nameof(OutboxEntity.Status)} in ({Applied}, {Failed}, {Closed}) then
                       update set {nameof(OutboxEntity.Status)} = {Pending},
                                  {nameof(OutboxEntity.Run)} = target.{nameof(OutboxEntity.Run)} + 1,
                                  {nameof(OutboxEntity.Attempts)} = 0,
                                  {nameof(OutboxEntity.NextDueAt)} = null,
                                  {nameof(OutboxEntity.AppliedAt)} = null,
                                  {nameof(OutboxEntity.Reason)} = null,
                                  {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   when not matched then
                       insert ({nameof(OutboxEntity.Kind)}, {nameof(OutboxEntity.SourceId)}, {nameof(OutboxEntity.DestinationId)},
                               {nameof(OutboxEntity.Status)}, {nameof(OutboxEntity.Run)}, {nameof(OutboxEntity.Attempts)})
                       values (src.Kind, src.SourceId, src.DestinationId, {Pending}, 1, 0);

                   select * from {TableName}
                    where {nameof(OutboxEntity.Kind)} = @kind
                      and {nameof(OutboxEntity.SourceId)} = @source_id
                      and {nameof(OutboxEntity.DestinationId)} = @destination_id;
                   """;

        var result = await QueryAsync<OutboxEntity>(sql, new
        {
            kind = (byte)kind,
            source_id,
            destination_id,
        });

        return result.Single();
    }

    public async Task<OutboxEntity?> ClaimNextDue(DateTime now, TimeSpan lease)
    {
        // One UPDATE over a CTE is the exclusive claim (Docs/56 D8): the row
        // lock plus the state guard serialize concurrent workers, TOP (1) with
        // ORDER BY takes the oldest due item, and OUTPUT returns the claimed
        // row from the same statement. A Running row whose lease expired is
        // reclaimed, and that reclaim counts as the dead claim's attempt.
        var sql = $"""
                   with due as (
                       select top (1) *
                       from {TableName} as o
                       where (o.{nameof(OutboxEntity.Status)} = {Pending} and (o.{nameof(OutboxEntity.NextDueAt)} is null or o.{nameof(OutboxEntity.NextDueAt)} <= @now))
                          or (o.{nameof(OutboxEntity.Status)} = {Running} and o.{nameof(OutboxEntity.NextDueAt)} <= @now)
                       order by o.{Id}
                   )
                   update due
                   set    {nameof(OutboxEntity.Status)} = {Running},
                          {nameof(OutboxEntity.Attempts)} = {nameof(OutboxEntity.Attempts)} + 1,
                          {nameof(OutboxEntity.NextDueAt)} = @lease_until,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   output inserted.{Id}, inserted.{nameof(OutboxEntity.Kind)}, inserted.{nameof(OutboxEntity.SourceId)},
                          inserted.{nameof(OutboxEntity.DestinationId)}, inserted.{nameof(OutboxEntity.Status)}, inserted.{nameof(OutboxEntity.Run)},
                          inserted.{nameof(OutboxEntity.Attempts)}, inserted.{nameof(OutboxEntity.NextDueAt)}, inserted.{nameof(OutboxEntity.AppliedAt)},
                          inserted.{nameof(OutboxEntity.Reason)}, inserted.{nameof(OutboxEntity.Created)}, inserted.{nameof(OutboxEntity.UpdatedAt)};
                   """;

        var result = await QueryAsync<OutboxEntity>(sql, new
        {
            now,
            lease_until = now.Add(lease),
        });

        return result.FirstOrDefault();
    }

    public Task MarkApplied(int id, int run, byte attempt, DateTime at)
    {
        var sql = $"""
                   update {TableName}
                   set    {nameof(OutboxEntity.Status)} = {Applied},
                          {nameof(OutboxEntity.AppliedAt)} = @at,
                          {nameof(OutboxEntity.NextDueAt)} = null,
                          {nameof(OutboxEntity.Reason)} = null,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   where  {Id} = @id
                     and  {nameof(OutboxEntity.Status)} = {Running}
                     and  {nameof(OutboxEntity.Run)} = @run
                     and  {nameof(OutboxEntity.Attempts)} = @attempt;

                   insert into {AttemptTable} ({nameof(OutboxAttemptEntity.OutboxId)}, {nameof(OutboxAttemptEntity.Run)},
                                                  {nameof(OutboxAttemptEntity.Attempt)}, {nameof(OutboxAttemptEntity.Outcome)},
                                                  {nameof(OutboxAttemptEntity.At)})
                   select @id, @run, @attempt, @succeeded, @at
                   where  @@rowcount = 1;
                   """;

        return ExecuteAsync(sql, new { id, run, attempt, at, succeeded = (byte)OutboxAttemptOutcome.Succeeded });
    }

    public Task MarkRetry(int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason, DateTime next_due, DateTime at)
    {
        var sql = $"""
                   update {TableName}
                   set    {nameof(OutboxEntity.Status)} = {Pending},
                          {nameof(OutboxEntity.NextDueAt)} = @next_due,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   where  {Id} = @id
                     and  {nameof(OutboxEntity.Status)} = {Running}
                     and  {nameof(OutboxEntity.Run)} = @run
                     and  {nameof(OutboxEntity.Attempts)} = @attempt;

                   insert into {AttemptTable} ({nameof(OutboxAttemptEntity.OutboxId)}, {nameof(OutboxAttemptEntity.Run)},
                                                  {nameof(OutboxAttemptEntity.Attempt)}, {nameof(OutboxAttemptEntity.Outcome)},
                                                  {nameof(OutboxAttemptEntity.Reason)}, {nameof(OutboxAttemptEntity.At)})
                   select @id, @run, @attempt, @outcome, @reason, @at
                   where  @@rowcount = 1;
                   """;

        return ExecuteAsync(sql, new
        {
            id,
            run,
            attempt,
            outcome = (byte)outcome,
            reason,
            next_due,
            at,
        });
    }

    public Task MarkFailed(int id, int run, byte attempt, OutboxAttemptOutcome outcome, string? reason, DateTime at)
    {
        var sql = $"""
                   update {TableName}
                   set    {nameof(OutboxEntity.Status)} = {Failed},
                          {nameof(OutboxEntity.Reason)} = @reason,
                          {nameof(OutboxEntity.NextDueAt)} = null,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   where  {Id} = @id
                     and  {nameof(OutboxEntity.Status)} = {Running}
                     and  {nameof(OutboxEntity.Run)} = @run
                     and  {nameof(OutboxEntity.Attempts)} = @attempt;

                   insert into {AttemptTable} ({nameof(OutboxAttemptEntity.OutboxId)}, {nameof(OutboxAttemptEntity.Run)},
                                                  {nameof(OutboxAttemptEntity.Attempt)}, {nameof(OutboxAttemptEntity.Outcome)},
                                                  {nameof(OutboxAttemptEntity.Reason)}, {nameof(OutboxAttemptEntity.At)})
                   select @id, @run, @attempt, @outcome, @reason, @at
                   where  @@rowcount = 1;
                   """;

        return ExecuteAsync(sql, new
        {
            id,
            run,
            attempt,
            outcome = (byte)outcome,
            reason,
            at,
        });
    }

    public Task<bool> Reactivate(int id)
    {
        var sql = $"""
                   update {TableName}
                   set    {nameof(OutboxEntity.Status)} = {Pending},
                          {nameof(OutboxEntity.Run)} = {nameof(OutboxEntity.Run)} + 1,
                          {nameof(OutboxEntity.Attempts)} = 0,
                          {nameof(OutboxEntity.NextDueAt)} = null,
                          {nameof(OutboxEntity.Reason)} = null,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   where  {Id} = @id
                     and  {nameof(OutboxEntity.Status)} = {Failed};

                   select cast(@@rowcount as bit);
                   """;

        return ExecuteScalarAsync<bool>(sql, new { id });
    }

    public Task<bool> Close(int id, string reason)
    {
        var sql = $"""
                   update {TableName}
                   set    {nameof(OutboxEntity.Status)} = {Closed},
                          {nameof(OutboxEntity.Reason)} = @reason,
                          {nameof(OutboxEntity.NextDueAt)} = null,
                          {nameof(OutboxEntity.UpdatedAt)} = GETDATE()
                   where  {Id} = @id
                     and  {nameof(OutboxEntity.Status)} in ({Pending}, {Running}, {Failed});

                   select cast(@@rowcount as bit);
                   """;

        return ExecuteScalarAsync<bool>(sql, new { reason, id });
    }

    public async Task<OutboxEntity?> GetById(int id)
    {
        var sql = $"select * from {TableName} where {Id} = @id";

        var result = await QueryAsync<OutboxEntity>(sql, new { id });

        return result.FirstOrDefault();
    }

    public async Task<List<OutboxAttemptEntity>> GetAttempts(int outbox_id)
    {
        var sql = $"""
                   select * from {AttemptTable}
                    where {nameof(OutboxAttemptEntity.OutboxId)} = @outbox_id
                    order by {AttemptId};
                   """;

        var result = await QueryAsync<OutboxAttemptEntity>(sql, new { outbox_id });

        return [.. result];
    }
}
