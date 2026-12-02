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
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: null,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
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
            cancellationToken);
    }

    public Task<TransportNeedModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.TransportNeeds.GetDtoByIdAsync(id, cancellationToken);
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
        if (!await _unitOfWork.TransportNeeds.ExistsAsync(id, userId, cancellationToken))
        {
            return false;
        }

        var entity = model.ToEntity(userId);
        entity.Id = id;
        _unitOfWork.TransportNeeds.Update(entity);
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