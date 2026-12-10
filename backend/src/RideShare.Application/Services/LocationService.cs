using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;

namespace RideShare.Application.Services;

public class LocationService : ILocationService
{
    private readonly IUnitOfWork _unitOfWork;

    public LocationService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<PagedResult<CreateUpdateLocationModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Locations.GetPagedByUserAsync(userId, normalizedPage, normalizedPageSize, cancellationToken);
    }

    public Task<CreateUpdateLocationModel?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.Locations.GetDtoByIdAsync(id, userId, cancellationToken);
    }

    public async Task<CreateUpdateLocationModel> CreateAsync(CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.Locations.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return added.ToDto();
    }

    public async Task<bool> UpdateAsync(Guid id, CreateUpdateLocationModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Locations.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        existing.Country = model.Country;
        existing.Province = model.Province;
        existing.City = model.City;
        existing.Address = model.Address ?? string.Empty;
        existing.Description = model.Description;
        existing.Latitude = model.Latitude;
        existing.Longitude = model.Longitude;

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var location = await _unitOfWork.Locations.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (location == null)
        {
            return false;
        }

        _unitOfWork.Locations.Remove(location);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}