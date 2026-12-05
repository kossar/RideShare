using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface ITransportService
{
    Task<TransportActionResult<TransportMatchModel>> OfferForNeedAsync(
        Guid needId,
        OfferForNeedRequest request,
        Guid driverUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<TransportMatchModel>> RequestForOfferAsync(
        Guid offerId,
        RequestForOfferRequest request,
        Guid passengerUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<TransportMatchModel>> AcceptAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<TransportMatchModel>> DeclineAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<TransportMatchModel>> CancelAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<IReadOnlyList<TransportMatchModel>>> GetForNeedAsync(
        Guid needId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<IReadOnlyList<TransportMatchModel>>> GetForOfferAsync(
        Guid offerId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScheduleItemModel>> GetScheduleAsync(
        Guid userId,
        int limit = 50,
        bool includePast = false,
        CancellationToken cancellationToken = default);
}