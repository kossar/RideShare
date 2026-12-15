using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IVehicleRepository
{
    Task<PagedResult<VehicleModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task LockForUpdateAsync(Vehicle vehicle, CancellationToken cancellationToken = default);
    Task<bool> IsReferencedByAdOrBookingAsync(Guid vehicleId, CancellationToken cancellationToken = default);
    Task ReassignReferencesAsync(Guid fromVehicleId, Guid toVehicleId, CancellationToken cancellationToken = default);
    Vehicle Add(Vehicle vehicle);
    void Update(Vehicle vehicle);
    void Remove(Vehicle vehicle);
}