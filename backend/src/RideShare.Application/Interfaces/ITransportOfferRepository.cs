using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public sealed record OfferRouteData(
    RouteEndpointInfo StartLocation,
    RouteEndpointInfo DestinationLocation,
    IReadOnlyList<RouteStopInfo> Stops);

public interface ITransportOfferRepository
{
    Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default);
    Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default);
    Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<TransportOffer?>(null);
    Task<OfferRouteData?> GetRouteDataForBookingAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult<OfferRouteData?>(null);
    Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default);
    Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
    TransportOffer Add(TransportOffer transportOffer);
    void Update(TransportOffer transportOffer);
    void Remove(TransportOffer transportOffer);
    void RemoveRange(IEnumerable<TransportOffer> transportOffers);
    void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations);

    Task<int> ClearLiveLocationIfNoAcceptedMatchesAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<int> ClearLiveLocationForUserAsync(
        Guid userId,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<int> ClearExpiredLiveLocationsAsync(
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);
}