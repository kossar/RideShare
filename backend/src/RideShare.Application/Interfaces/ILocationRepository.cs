using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ILocationRepository : ICopyOnWriteRepository<Location>
{
    Task<PagedResult<LocationModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<LocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    void Update(Location location);
}