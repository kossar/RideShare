using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public interface IRideScheduleQueryService
{
    Task<ServiceResult<PagedResult<TransportAdListModel>>> GetSuggestionsAsync(
        EAlertAdType adType,
        Guid adId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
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