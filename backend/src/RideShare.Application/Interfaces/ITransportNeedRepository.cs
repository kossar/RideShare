using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ITransportNeedRepository
{
    Task<IReadOnlyList<TransportNeed>> GetActiveAdsAsync(Guid? userId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportNeed>> GetLatestActiveAdsAsync(int count, CancellationToken cancellationToken = default);
    Task<TransportNeed?> GetByIdAsync(Guid id, Guid? userId = null, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    TransportNeed Add(TransportNeed transportNeed);
    void Update(TransportNeed transportNeed);
    void Remove(TransportNeed transportNeed);
}