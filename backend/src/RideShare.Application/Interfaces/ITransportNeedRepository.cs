using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ITransportNeedRepository
{
    Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default);
    Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default);
    Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<TransportNeed?>(null);
    Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    TransportNeed Add(TransportNeed transportNeed);
    void Update(TransportNeed transportNeed);
    void Remove(TransportNeed transportNeed);
    void RemoveRange(IEnumerable<TransportNeed> transportNeeds);
}