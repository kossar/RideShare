using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.Services;

public interface IVehicleService
{
    Task<PagedResult<VehicleModel>> GetAllByUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<ServiceResult<VehicleModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<VehicleModel>> CreateAsync(CreateUpdateVehicleModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateAsync(Guid id, UpdateVehicleRequest model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}