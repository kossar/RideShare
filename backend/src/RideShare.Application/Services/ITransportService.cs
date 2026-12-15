using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public interface ITransportService
{
    Task<ServiceResult<PagedResult<TransportAdListModel>>> GetSuggestionsAsync(
        EAlertAdType adType,
        Guid adId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);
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

    Task<ServiceResult<TransportMatchModel>> DisputeNoShowAsync(
        Guid transportId,
        DisputeNoShowRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CheckInAsync(
        Guid transportId,
        CheckInTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> GetByIdAsync(
        Guid transportId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForNeedAsync(
        Guid needId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForOfferAsync(
        Guid offerId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool includePast = false,
        ScheduleTimeframeFilter? timeframe = null,
        ScheduleStatusFilter? status = null,
        bool needsReview = false,
        ScheduleRoleFilter? role = null,
        bool needsAction = false,
        CancellationToken cancellationToken = default);

    Task<ScheduleNeedsActionCountModel> GetScheduleNeedsActionCountAsync(
        Guid userId,
        ScheduleRoleFilter? role = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(
        Guid userId,
        int maxCount = 3,
        CancellationToken cancellationToken = default);
}