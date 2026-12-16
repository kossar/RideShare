using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class RideScheduleQueryService : IRideScheduleQueryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserBlockPolicy _userBlockPolicy;
    private readonly TimeProvider _timeProvider;

    public RideScheduleQueryService(
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null,
        IUserBlockPolicy? userBlockPolicy = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _userBlockPolicy = userBlockPolicy ?? new UserBlockPolicy(unitOfWork);
    }

    public async Task<ServiceResult<TransportMatchModel>> GetByIdAsync(
        Guid transportId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<TransportMatchModel>("Transport match not found.");
        }

        if (access.NeedUserId != viewerUserId && access.OfferUserId != viewerUserId)
        {
            return ServiceResult.Forbidden<TransportMatchModel>("You are not a participant of this ride match.");
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(transportId, viewerUserId, cancellationToken);
        if (dto == null)
        {
            return ServiceResult.NotFound<TransportMatchModel>("Transport match not found.");
        }

        return ServiceResult.Ok(dto);
    }

    public async Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForNeedAsync(
        Guid needId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var need = await _unitOfWork.TransportNeeds.GetActiveEntityByIdAsync(needId, cancellationToken);
        if (need == null || !need.IsAd || !await _unitOfWork.Users.IsActiveAsync(need.UserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportMatchModel>>("Ride need listing not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        Guid? onlySubmitter = need.UserId == viewerUserId ? null : viewerUserId;
        var matches = await _unitOfWork.Transports.GetMatchesForNeedAsync(
            needId,
            onlySubmitter,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
        return ServiceResult.Ok(matches);
    }

    public async Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForOfferAsync(
        Guid offerId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(offerId, cancellationToken);
        if (offer == null || !offer.IsAd || !await _unitOfWork.Users.IsActiveAsync(offer.UserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportMatchModel>>("Ride offer listing not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        Guid? onlySubmitter = offer.UserId == viewerUserId ? null : viewerUserId;
        var matches = await _unitOfWork.Transports.GetMatchesForOfferAsync(
            offerId,
            onlySubmitter,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
        return ServiceResult.Ok(matches);
    }

    public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool includePast = false,
        ScheduleTimeframeFilter? timeframe = null,
        ScheduleStatusFilter? status = null,
        bool needsReview = false,
        ScheduleRoleFilter? role = null,
        bool needsAction = false,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Transports.GetSchedulePagedAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            includePast,
            timeframe,
            status,
            needsReview,
            role,
            needsAction,
            cancellationToken);
    }

    public async Task<ScheduleNeedsActionCountModel> GetScheduleNeedsActionCountAsync(
        Guid userId,
        ScheduleRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        var count = await _unitOfWork.Transports.GetScheduleNeedsActionCountAsync(userId, role, cancellationToken);
        return new ScheduleNeedsActionCountModel { Count = count };
    }

    public Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(
        Guid userId,
        int maxCount = 3,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.Transports.GetFrequentRoutesAsync(userId, Math.Clamp(maxCount, 1, 10), cancellationToken);

    public async Task<ServiceResult<PagedResult<TransportAdListModel>>> GetSuggestionsAsync(
        EAlertAdType adType,
        Guid adId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (adType is not (EAlertAdType.Need or EAlertAdType.Offer))
        {
            return ServiceResult.BadRequest<PagedResult<TransportAdListModel>>(
                "AdType must be 'Need' or 'Offer'.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        if (adType == EAlertAdType.Need)
        {
            var need = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(adId, viewerUserId, cancellationToken);
            if (need == null || await _userBlockPolicy.IsMutuallyBlockedAsync(need.UserId, viewerUserId, cancellationToken))
            {
                return ServiceResult.NotFound<PagedResult<TransportAdListModel>>("Ride need listing not found.");
            }

            var originCity = need.StartLocation?.City?.Trim();
            var destCity = need.DestinationLocation?.City?.Trim();
            if (need.StartAt <= utcNow
                || string.IsNullOrWhiteSpace(originCity)
                || string.IsNullOrWhiteSpace(destCity))
            {
                return ServiceResult.Ok(
                    PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, 0));
            }

            var filter = BuildSuggestionFilter(
                originCity,
                destCity,
                need.StartAt,
                minSeats: Math.Max(1, need.PersonCount));
            var offers = await _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(
                filterUserId: null,
                viewerUserId: viewerUserId,
                normalizedPage,
                normalizedPageSize,
                filter,
                excludeUserId: need.UserId,
                cancellationToken);
            return ServiceResult.Ok(offers);
        }

        var offer = await _unitOfWork.TransportOffers.GetDtoByIdAsync(adId, viewerUserId, cancellationToken);
        if (offer == null || await _userBlockPolicy.IsMutuallyBlockedAsync(offer.UserId, viewerUserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportAdListModel>>("Ride offer listing not found.");
        }

        var remainingSeats = offer.RemainingSeatCount;
        var offerOriginCity = offer.StartLocation?.City?.Trim();
        var offerDestCity = offer.DestinationLocation?.City?.Trim();
        if (offer.StartAt <= utcNow
            || remainingSeats <= 0
            || string.IsNullOrWhiteSpace(offerOriginCity)
            || string.IsNullOrWhiteSpace(offerDestCity))
        {
            return ServiceResult.Ok(
                PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, 0));
        }

        var needFilter = BuildSuggestionFilter(offerOriginCity, offerDestCity, offer.StartAt);
        var needs = await _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: null,
            viewerUserId: viewerUserId,
            normalizedPage,
            normalizedPageSize,
            needFilter,
            excludeUserId: offer.UserId,
            maxPersonCount: remainingSeats,
            cancellationToken);
        return ServiceResult.Ok(needs);
    }

    private static AdFilterParams BuildSuggestionFilter(
        string originCity,
        string destinationCity,
        DateTime startAtUtc,
        int? minSeats = null)
    {
        var utcStart = AdFilterParams.ToUtc(startAtUtc);
        return new AdFilterParams
        {
            OriginCity = originCity,
            DestinationCity = destinationCity,
            FromDate = new ApiDateInput(new DateTimeOffset(utcStart.AddHours(-12), TimeSpan.Zero), isDateOnly: false),
            ToDate = new ApiDateInput(new DateTimeOffset(utcStart.AddHours(12), TimeSpan.Zero), isDateOnly: false),
            MinSeats = minSeats,
            SortBy = "startAtAsc"
        };
    }
}