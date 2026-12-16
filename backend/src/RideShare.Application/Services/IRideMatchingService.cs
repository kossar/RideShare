using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IRideMatchingService
{
    Task<ServiceResult<TransportMatchModel>> OfferForNeedAsync(
        Guid needId,
        OfferForNeedRequest request,
        Guid driverUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> RequestForOfferAsync(
        Guid offerId,
        RequestForOfferRequest request,
        Guid passengerUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> UpdateRequestAsync(
        Guid transportId,
        UpdateTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}