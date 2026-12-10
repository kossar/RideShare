using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ILocationRepository
{
    Task<PagedResult<CreateUpdateLocationModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<CreateUpdateLocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task LockForUpdateAsync(Location location, CancellationToken cancellationToken = default);
    Task<bool> IsReferencedByAdOrBookingAsync(Guid locationId, CancellationToken cancellationToken = default);
    Task ReassignReferencesAsync(Guid fromLocationId, Guid toLocationId, CancellationToken cancellationToken = default);
    Location Add(Location location);
    void Update(Location location);
    void Remove(Location location);
}