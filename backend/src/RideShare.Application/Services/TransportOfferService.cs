using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;

namespace RideShare.Application.Services;

public class TransportOfferService : ITransportOfferService
{
    private readonly IUnitOfWork _unitOfWork;

    public TransportOfferService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, CancellationToken cancellationToken = default)
    {
        var offers = await _unitOfWork.TransportOffers.GetActiveAdsAsync(userId: null, cancellationToken);
        return offers.Select(o => o.ToAdListDto(viewerUserId)).ToList();
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetUserAdsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var offers = await _unitOfWork.TransportOffers.GetActiveAdsAsync(userId, cancellationToken);
        return offers.Select(o => o.ToAdListDto(userId)).ToList();
    }

    public async Task<TransportOfferModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetByIdAsync(id, userId: null, cancellationToken);
        return offer?.ToDto();
    }

    public async Task<TransportOfferModel> CreateAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = model.ToEntity(userId);
        var added = _unitOfWork.TransportOffers.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return added.ToDto();
    }

    public async Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetByIdAsync(id, userId, cancellationToken);
        if (offer == null)
        {
            return false;
        }

        _unitOfWork.TransportOffers.Remove(offer);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}