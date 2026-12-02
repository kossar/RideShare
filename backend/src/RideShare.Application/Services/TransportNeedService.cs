using RideShare.Application.DTOs.Ad;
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

    public async Task<IReadOnlyList<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, CancellationToken cancellationToken = default)
    {
        var needs = await _unitOfWork.TransportNeeds.GetActiveAdsAsync(userId: null, cancellationToken);
        return needs.Select(n => n.ToAdListDto(viewerUserId)).ToList();
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetUserAdsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var needs = await _unitOfWork.TransportNeeds.GetActiveAdsAsync(userId, cancellationToken);
        return needs.Select(n => n.ToAdListDto(userId)).ToList();
    }

    public async Task<TransportNeedModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var need = await _unitOfWork.TransportNeeds.GetByIdAsync(id, userId: null, cancellationToken);
        return need?.ToDto();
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
        var need = await _unitOfWork.TransportNeeds.GetByIdAsync(id, userId, cancellationToken);
        if (need == null)
        {
            return false;
        }

        _unitOfWork.TransportNeeds.Remove(need);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}