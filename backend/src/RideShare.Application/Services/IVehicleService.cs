using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.Services;

public interface IVehicleService
{
    Task<PagedResult<VehicleModel>> GetAllByUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<VehicleModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<VehicleModel> CreateAsync(CreateUpdateVehicleModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, UpdateVehicleRequest model, Guid userId, CancellationToken cancellationToken = default);
    Task<VehicleModel?> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}