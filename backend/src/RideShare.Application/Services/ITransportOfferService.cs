using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.TransportOffer;

namespace RideShare.Application.Services;

public interface ITransportOfferService
{
    Task<IReadOnlyList<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportAdListModel>> GetUserAdsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<TransportOfferModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportOfferModel> CreateAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}