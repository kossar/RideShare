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

    public Task<ServiceResult> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default) =>
        CopyOnWriteSnapshotHelper.UpdateAsync(
            _unitOfWork,
            _unitOfWork.Locations,
            id,
            userId,
            model,
            "Location not found.",
            EntityComparisonHelper.HasLocationChanged,
            ApplyUpdate,
            cancellationToken);

    public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        CopyOnWriteSnapshotHelper.DeleteAsync(
            _unitOfWork,
            _unitOfWork.Locations,
            id,
            userId,
            "Location not found.",
            cancellationToken);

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