using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;

namespace RideShare.Application.Services;

public interface ILocationService
{
    Task<PagedResult<LocationModel>> GetAllByUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<ServiceResult<LocationModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<LocationModel>> CreateAsync(CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}