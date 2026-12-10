using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface ITransportService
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

    Task<ServiceResult<TransportMatchModel>> AcceptAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> DeclineAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CancelAsync(
        Guid transportId,
        CancelTransportRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CompleteAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> ReportNoShowAsync(
        Guid transportId,
        ReportNoShowRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<IReadOnlyList<TransportMatchModel>>> GetForNeedAsync(
        Guid needId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<IReadOnlyList<TransportMatchModel>>> GetForOfferAsync(
        Guid offerId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool includePast = false,
        CancellationToken cancellationToken = default);
}