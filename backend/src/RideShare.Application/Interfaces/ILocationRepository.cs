using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ILocationRepository
{
    Task<IReadOnlyList<Location>> GetAllByUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<Location?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Location Add(Location location);
    void Update(Location location);
    void Remove(Location location);
}