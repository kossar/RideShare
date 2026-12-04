using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;

namespace RideShare.Application.Services;

public class TransportNeedService : ITransportNeedService
{
    private readonly IUnitOfWork _unitOfWork;

    public TransportNeedService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<PagedResult<TransportAdListModel>> GetPublicAdsAsync(
        Guid? viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        AdFilterParams? filter = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: null,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            filter,
            cancellationToken);
    }

    public Task<PagedResult<TransportAdListModel>> GetUserAdsAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: userId,
            viewerUserId: userId,
            normalizedPage,
            normalizedPageSize,
            filter: null,
            cancellationToken);
    }

    public Task<TransportNeedModel?> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.TransportNeeds.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
    }

    public async Task<TransportNeedModel> CreateAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.TransportNeeds.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return added.ToDto();
    }

    public async Task<bool> UpdateAsync(Guid id, TransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.TransportNeeds.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        existing.PersonCount = model.PersonCount;
        existing.Price = model.Price;
        existing.Description = model.Description;
        existing.StartAt = model.StartAt;

        if (existing.StartLocation != null && model.StartLocation != null)
        {
            existing.StartLocation.Country = model.StartLocation.Country;
            existing.StartLocation.Province = model.StartLocation.Province;
            existing.StartLocation.City = model.StartLocation.City;
            existing.StartLocation.Address = model.StartLocation.Address;
            existing.StartLocation.Description = model.StartLocation.Description;
        }

        if (existing.DestinationLocation != null && model.DestinationLocation != null)
        {
            existing.DestinationLocation.Country = model.DestinationLocation.Country;
            existing.DestinationLocation.Province = model.DestinationLocation.Province;
            existing.DestinationLocation.City = model.DestinationLocation.City;
            existing.DestinationLocation.Address = model.DestinationLocation.Address;
            existing.DestinationLocation.Description = model.DestinationLocation.Description;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var need = await _unitOfWork.TransportNeeds.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (need == null)
        {
            return false;
        }

        _unitOfWork.TransportNeeds.Remove(need);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}