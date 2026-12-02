using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ITransportOfferRepository
{
    Task<IReadOnlyList<TransportOffer>> GetActiveAdsAsync(Guid? userId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportOffer>> GetLatestActiveAdsAsync(int count, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetByIdAsync(Guid id, Guid? userId = null, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    TransportOffer Add(TransportOffer transportOffer);
    void Update(TransportOffer transportOffer);
    void Remove(TransportOffer transportOffer);
}