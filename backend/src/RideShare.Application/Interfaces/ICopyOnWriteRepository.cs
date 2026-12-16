using RideShare.Domain.Common;

namespace RideShare.Application.Interfaces;

public interface ICopyOnWriteRepository<TEntity> where TEntity : DomainEntity
{
    Task<TEntity?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<TEntity?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task LockForUpdateAsync(TEntity entity, CancellationToken cancellationToken = default);
    Task<bool> IsReferencedByAdOrBookingAsync(Guid entityId, CancellationToken cancellationToken = default);
    Task ReassignReferencesAsync(Guid fromId, Guid toId, CancellationToken cancellationToken = default);
    TEntity Add(TEntity entity);
    void Remove(TEntity entity);
}