using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Services;

public class LocationService : ILocationService
{
    private readonly IUnitOfWork _unitOfWork;

    public LocationService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<PagedResult<LocationModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Locations.GetPagedByUserAsync(userId, normalizedPage, normalizedPageSize, cancellationToken);
    }

    public async Task<ServiceResult<LocationModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var location = await _unitOfWork.Locations.GetDtoByIdAsync(id, userId, cancellationToken);
        return location == null
            ? ServiceResult.NotFound<LocationModel>("Location not found.")
            : ServiceResult.Ok(location);
    }

    public async Task<ServiceResult<LocationModel>> CreateAsync(CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.Locations.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok(added.ToDto());
    }

    public Task<ServiceResult> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _unitOfWork.Locations.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return ServiceResult.NotFound("Location not found.");
            }

            await _unitOfWork.Locations.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted || existing.IsSnapshot)
            {
                return ServiceResult.NotFound("Location not found.");
            }

            var isReferenced = await _unitOfWork.Locations.IsReferencedByAdOrBookingAsync(existing.Id, ct);
            if (isReferenced && EntityComparisonHelper.HasLocationChanged(existing, model))
            {
                var snapshot = new Location
                {
                    UserId = existing.UserId,
                    Country = existing.Country,
                    Province = existing.Province,
                    City = existing.City,
                    Address = existing.Address,
                    Description = existing.Description,
                    Coordinates = existing.Coordinates is null
                        ? null
                        : GeoPoint.Create(existing.Coordinates.Latitude, existing.Coordinates.Longitude),
                    IsSnapshot = true
                };
                _unitOfWork.Locations.Add(snapshot);

                ApplyUpdate(existing, model);
                await _unitOfWork.SaveChangesAsync(ct);
                await _unitOfWork.Locations.ReassignReferencesAsync(existing.Id, snapshot.Id, ct);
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
            var location = await _unitOfWork.Locations.GetByIdForDeleteAsync(id, userId, ct);
            if (location == null)
            {
                return ServiceResult.NotFound("Location not found.");
            }

            await _unitOfWork.Locations.LockForUpdateAsync(location, ct);
            if (location.IsDeleted || location.IsSnapshot)
            {
                return ServiceResult.NotFound("Location not found.");
            }

            if (await _unitOfWork.Locations.IsReferencedByAdOrBookingAsync(location.Id, ct))
            {
                location.IsSnapshot = true;
            }
            else
            {
                _unitOfWork.Locations.Remove(location);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }

    private static void ApplyUpdate(Location existing, CreateUpdateLocationModel model)
    {
        existing.Country = model.Country;
        existing.Province = model.Province;
        existing.City = model.City;
        existing.Address = model.Address;
        existing.Description = model.Description;
        existing.Coordinates = GeoPoint.FromNullable(model.Latitude, model.Longitude);
    }
}