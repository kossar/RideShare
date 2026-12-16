using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;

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

    public async Task<ServiceResult<VehicleModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _unitOfWork.Vehicles.GetDtoByIdAsync(id, userId, cancellationToken);
        return vehicle == null
            ? ServiceResult.NotFound<VehicleModel>("Vehicle not found.")
            : ServiceResult.Ok(vehicle);
    }

    public async Task<ServiceResult<VehicleModel>> CreateAsync(CreateUpdateVehicleModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.Vehicles.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok(added.ToDto());
    }

    public Task<ServiceResult> UpdateAsync(Guid id, UpdateVehicleRequest model, Guid userId, CancellationToken cancellationToken = default) =>
        CopyOnWriteSnapshotHelper.UpdateAsync(
            _unitOfWork,
            _unitOfWork.Vehicles,
            id,
            userId,
            model,
            "Vehicle not found.",
            (existing, incoming) => EntityComparisonHelper.HasVehicleChanged(existing, incoming),
            ApplyUpdate,
            cancellationToken);

    public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        CopyOnWriteSnapshotHelper.DeleteAsync(
            _unitOfWork,
            _unitOfWork.Vehicles,
            id,
            userId,
            "Vehicle not found.",
            cancellationToken);

    private static void ApplyUpdate(Vehicle existing, UpdateVehicleRequest model)
    {
        existing.Make = model.Make;
        existing.Model = model.Model;
        existing.Color = string.IsNullOrWhiteSpace(model.Color) ? null : model.Color.Trim();
        existing.DefaultSeatCount = model.DefaultSeatCount;
        existing.Number = model.Number;
    }
}