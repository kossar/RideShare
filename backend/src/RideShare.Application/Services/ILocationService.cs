using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;

namespace RideShare.Application.Services;

public interface ILocationService
{
    Task<PagedResult<LocationModel>> GetAllByUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<LocationModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<LocationModel> CreateAsync(CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}