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

    public Task<ServiceResult> UpdateAsync(Guid id, UpdateVehicleRequest model, Guid userId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _unitOfWork.Vehicles.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return ServiceResult.NotFound("Vehicle not found.");
            }

            await _unitOfWork.Vehicles.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted || existing.IsSnapshot)
            {
                return ServiceResult.NotFound("Vehicle not found.");
            }

            var isReferenced = await _unitOfWork.Vehicles.IsReferencedByAdOrBookingAsync(existing.Id, ct);
            if (isReferenced && EntityComparisonHelper.HasVehicleChanged(existing, model))
            {
                var snapshot = new Vehicle
                {
                    UserId = existing.UserId,
                    Make = existing.Make,
                    Model = existing.Model,
                    Color = existing.Color,
                    DefaultSeatCount = existing.DefaultSeatCount,
                    Number = existing.Number,
                    IsSnapshot = true
                };
                _unitOfWork.Vehicles.Add(snapshot);

                ApplyUpdate(existing, model);
                await _unitOfWork.SaveChangesAsync(ct);
                await _unitOfWork.Vehicles.ReassignReferencesAsync(existing.Id, snapshot.Id, ct);
                return ServiceResult.Ok();
            }

            ApplyUpdate(existing, model);
            await _unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }

    public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var vehicle = await _unitOfWork.Vehicles.GetByIdForDeleteAsync(id, userId, ct);
            if (vehicle == null)
            {
                return ServiceResult.NotFound("Vehicle not found.");
            }

            await _unitOfWork.Vehicles.LockForUpdateAsync(vehicle, ct);
            if (vehicle.IsDeleted || vehicle.IsSnapshot)
            {
                return ServiceResult.NotFound("Vehicle not found.");
            }

            if (await _unitOfWork.Vehicles.IsReferencedByAdOrBookingAsync(vehicle.Id, ct))
            {
                vehicle.IsSnapshot = true;
            }
            else
            {
                _unitOfWork.Vehicles.Remove(vehicle);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }

    private static void ApplyUpdate(Vehicle existing, UpdateVehicleRequest model)
    {
        existing.Make = model.Make;
        existing.Model = model.Model;
        existing.Color = string.IsNullOrWhiteSpace(model.Color) ? null : model.Color.Trim();
        existing.DefaultSeatCount = model.DefaultSeatCount;
        existing.Number = model.Number;
    }
}