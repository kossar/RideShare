using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;

namespace RideShare.Application.Services;

public interface ILocationService
{
    Task<PagedResult<CreateUpdateLocationModel>> GetAllByUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<CreateUpdateLocationModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<CreateUpdateLocationModel> CreateAsync(CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}