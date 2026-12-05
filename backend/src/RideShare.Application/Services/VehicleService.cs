using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;

namespace RideShare.Application.Services;

public class VehicleService : IVehicleService
{
    private readonly IUnitOfWork _unitOfWork;

    public VehicleService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<PagedResult<VehicleModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Vehicles.GetPagedByUserAsync(userId, normalizedPage, normalizedPageSize, cancellationToken);
    }

    public Task<VehicleModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.Vehicles.GetDtoByIdAsync(id, userId, cancellationToken);
    }

    public async Task<VehicleModel> CreateAsync(CreateUpdateVehicleModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.Vehicles.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return added.ToDto();
    }

    public async Task<bool> UpdateAsync(Guid id, VehicleModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Vehicles.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        existing.Make = model.Make;
        existing.Model = model.Model;
        existing.Number = model.Number;

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<VehicleModel?> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _unitOfWork.Vehicles.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (vehicle == null)
        {
            return null;
        }

        var dto = vehicle.ToDto();
        _unitOfWork.Vehicles.Remove(vehicle);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return dto;
    }
}