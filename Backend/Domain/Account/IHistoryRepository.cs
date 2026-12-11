using PhotonBypass.Domain.Account.Entity;
using PhotonBypass.Domain.Repository;

namespace PhotonBypass.Domain.Account;

public interface IHistoryRepository : IEditableRepository<HistoryEntity>
{
    Task<List<HistoryEntity>> GetHistory(int user_id, DateTime? from, DateTime? to);

    /// <summary>
    /// Admin all-records listing (Docs/43 D1/D5): every user's rows, newest
    /// first, server-paged like the wallet history. The optional search
    /// matches Title/Description/Value or the target user's username.
    /// </summary>
    Task<(List<HistoryEntity> Rows, int TotalCount)> GetAllHistory(DateTime? from, DateTime? to, string? search, int page, int page_size);

    Task<Dictionary<int, HistoryEntity>> GetLastByTitle(string title);

    Task<HistoryEntity?> GetLastByTitle(int user_id, string title);

    Task Save(string issuer_name, HistoryEntity entity);
}
