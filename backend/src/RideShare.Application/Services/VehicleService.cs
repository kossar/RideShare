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

    public async Task<IReadOnlyList<VehicleModel>> GetAllByUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var vehicles = await _unitOfWork.Vehicles.GetAllByUserAsync(userId, cancellationToken);
        return vehicles.Select(v => v.ToDto()).ToList();
    }

    public async Task<VehicleModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _unitOfWork.Vehicles.GetByIdAsync(id, userId, cancellationToken);
        return vehicle?.ToDto();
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
        if (!await _unitOfWork.Vehicles.ExistsAsync(id, userId, cancellationToken))
        {
            return false;
        }

        var entity = model.ToEntity(userId);
        entity.Id = id;
        _unitOfWork.Vehicles.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<VehicleModel?> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _unitOfWork.Vehicles.GetByIdAsync(id, userId, cancellationToken);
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