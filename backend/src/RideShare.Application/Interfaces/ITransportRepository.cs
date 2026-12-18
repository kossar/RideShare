using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Interfaces;

public sealed record TransportChatAccessInfo(
    Guid Id,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    Guid TargetAdId,
    bool IsNeedAd);

public sealed record TransportReviewAccessInfo(
    Guid Id,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    DateTime StartAt,
    bool NeedUserIsDeleted = false,
    bool OfferUserIsDeleted = false,
    string? NeedUserFullName = null,
    string? OfferUserFullName = null,
    string? OriginCity = null,
    string? DestinationCity = null);

public sealed record DueRideCompletionInfo(
    Guid TransportId,
    Guid PassengerUserId,
    string? PassengerEmail,
    string PassengerFullName,
    bool PassengerIsDeleted,
    Guid DriverUserId,
    string? DriverEmail,
    string DriverFullName,
    bool DriverIsDeleted,
    string OriginCity,
    string DestinationCity,
    DateTime StartAtUtc,
    Guid TransportNeedId = default,
    Guid TransportOfferId = default);

public sealed record OverdueSubmittedMatchInfo(
    Guid TransportId,
    Guid SubmitterUserId,
    string? SubmitterEmail,
    string SubmitterFullName,
    bool SubmitterIsDeleted,
    Guid NeedUserId,
    Guid OfferUserId,
    string OriginCity,
    string DestinationCity,
    DateTime StartAtUtc,
    Guid TransportNeedId,
    Guid TransportOfferId);

public sealed record ActiveMatchParticipantInfo(
    Guid UserId,
    string? Email,
    string FullName,
    bool IsDeleted);

public sealed record ActiveMatchCascadeInfo(
    Guid TransportId,
    Guid TransportNeedId,
    Guid TransportOfferId,
    bool IsNeedAd,
    string OriginCity,
    string DestinationCity,
    ActiveMatchParticipantInfo Passenger,
    ActiveMatchParticipantInfo Driver,
    ETransportStatus Status = ETransportStatus.Submitted,
    DateTime StartAt = default);

public sealed record AcceptedOfferMatchInfo(
    Guid TransportId,
    Guid PassengerUserId,
    DateTime StartAtUtc);

public sealed record AcceptedNeedMatchInfo(
    Guid TransportId,
    Guid TransportOfferId,
    bool OfferIsAd,
    int OfferAvailableSeatCount,
    Guid? PickupStopId,
    Guid? DropoffStopId,
    Guid OfferUserId = default);

public sealed record OfferBroadcastInfo(
    Guid OfferId,
    Guid OwnerUserId);

public sealed record OfferAcceptedMatchBroadcastTarget(
    Guid TransportId,
    Guid PassengerUserId,
    Guid TargetAdId,
    bool IsNeedAd);

public sealed record TransportCalendarExportInfo(
    Guid TransportId,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    Guid TargetAdId,
    bool IsNeedAd,
    string OriginCity,
    string? OriginAddress,
    double? OriginLatitude,
    double? OriginLongitude,
    string DestinationCity,
    string? DestinationAddress,
    double? DestinationLatitude,
    double? DestinationLongitude,
    DateTime StartAtUtc,
    string PassengerFullName,
    string DriverFullName,
    string? VehicleSummary,
    IReadOnlyList<(double Latitude, double Longitude)> StopWaypoints);

public sealed record TransportShareAccessInfo(
    Guid TransportId,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    DateTime StartAtUtc);

public sealed record DueDepartureReminderCandidate(
    Guid TransportId,
    Guid TargetAdId,
    bool IsNeedAd,
    DateTime StartAtUtc,
    string OriginCity,
    string DestinationCity,
    Guid PassengerUserId,
    string? PassengerEmail,
    string PassengerFullName,
    string? PassengerPreferredLocale,
    string? PassengerDepartureReminderMinutes,
    bool PassengerIsActive,
    Guid DriverUserId,
    string? DriverEmail,
    string DriverFullName,
    string? DriverPreferredLocale,
    string? DriverDepartureReminderMinutes,
    bool DriverIsActive);

public sealed record PendingMatchTriageCandidate(
    Guid TransportId,
    Guid TargetAdId,
    bool IsNeedAd,
    DateTime StartAtUtc,
    string OriginCity,
    string DestinationCity,
    Guid OwnerUserId,
    string? OwnerEmail,
    string OwnerFullName,
    string? OwnerPreferredLocale,
    bool OwnerIsActive);

public interface ITransportRepository
{
    Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(
        Guid needId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(
        Guid offerId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default);

    Task<TransportMatchModel?> GetMatchDtoByIdAsync(
        Guid id,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default);
    Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default);
    Task<bool> TryTransitionDecisionStatusAsync(
        Transport transport,
        ETransportStatus expectedStatus,
        ETransportStatus newStatus,
        string? cancellationReason = null,
        DateTime? respondedAtUtc = null,
        Guid? cancelledByUserId = null,
        DateTime? cancelledAtUtc = null,
        bool? isLateCancellation = null,
        bool? wasAccepted = null,
        CancellationToken cancellationToken = default);
    Task<bool> TryCompleteAndClaimReviewRemindersAsync(
        Transport transport,
        DateTime completedAtUtc,
        DateTime reviewRemindersClaimedUntilUtc,
        CancellationToken cancellationToken = default) =>
        TryTransitionDecisionStatusAsync(
            transport,
            ETransportStatus.Accepted,
            ETransportStatus.Completed,
            cancellationToken: cancellationToken);
    Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default);
    Task LockForReviewSubmissionAsync(Guid transportId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
    Task LockForShareLinkAsync(Guid transportId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
    Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> HasOverlappingAcceptedMatchAsync(
        Guid userId,
        DateTime startAtUtc,
        TimeSpan conflictWindow,
        Guid? excludeOfferIdForDriver = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
    Task<bool> HasOverlappingAcceptedMatchAsync(
        Guid userId,
        DateTime startAtUtc,
        TimeSpan conflictWindow,
        Guid? excludeOfferIdForDriver,
        Guid? excludeOfferId,
        Guid? excludeNeedId,
        CancellationToken cancellationToken = default) =>
        HasOverlappingAcceptedMatchAsync(
            userId,
            startAtUtc,
            conflictWindow,
            excludeOfferIdForDriver,
            cancellationToken);
    Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default);
    Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default);
    async Task<AcceptedNeedMatchInfo?> GetAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
    {
        var seatCount = await GetAcceptedOfferSeatCountForNeedAsync(needId, cancellationToken);
        return seatCount.HasValue
            ? new AcceptedNeedMatchInfo(Guid.Empty, Guid.Empty, false, seatCount.Value, null, null)
            : null;
    }
    Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BookedSegmentInfo>>([]);
    Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(
        Guid offerId,
        Guid? excludeTransportId,
        CancellationToken cancellationToken = default) =>
        GetAcceptedBookedSegmentsForOfferAsync(offerId, cancellationToken);
    Task<IReadOnlyList<BookedSegmentInfo>> GetActiveBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BookedSegmentInfo>>([]);
    Task UpdateOfferActiveEstimatedPickupsAsync(
        Guid offerId,
        DateTime offerStartAtUtc,
        IReadOnlyList<RouteStopInfo> activeStops,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast = false,
        ScheduleTimeframeFilter? timeframe = null,
        ScheduleStatusFilter? status = null,
        bool needsReview = false,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast,
        ScheduleTimeframeFilter? timeframe,
        ScheduleStatusFilter? status,
        bool needsReview,
        ScheduleRoleFilter? role,
        CancellationToken cancellationToken = default) =>
        GetSchedulePagedAsync(userId, page, pageSize, includePast, timeframe, status, needsReview, cancellationToken);

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast,
        ScheduleTimeframeFilter? timeframe,
        ScheduleStatusFilter? status,
        bool needsReview,
        ScheduleRoleFilter? role,
        bool needsAction,
        CancellationToken cancellationToken = default) =>
        GetSchedulePagedAsync(userId, page, pageSize, includePast, timeframe, status, needsReview, role, cancellationToken);

    Task<int> GetScheduleNeedsActionCountAsync(
        Guid userId,
        ScheduleRoleFilter? role = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<ConversationsResponse> GetConversationsPagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(
        Guid offerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(
        Guid offerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(
        DateTime cutoffUtc,
        int batchSize,
        CancellationToken cancellationToken = default);

    Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken = default);

    Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        DateTime? reviewRemindersClaimedUntilUtc,
        CancellationToken cancellationToken = default) =>
        TryMarkAsCompletedAsync(transportId, completedAtUtc, cancellationToken);

    Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(
        Guid transportId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(
        int batchSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken = default) =>
        GetPendingReviewRemindersAsync(batchSize, cancellationToken);

    Task<bool> TryClaimReviewRemindersAsync(
        Guid transportId,
        DateTime utcNow,
        DateTime leaseUntilUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    Task ReleaseReviewRemindersClaimAsync(
        Guid transportId,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task MarkReviewRemindersProcessedAsync(
        Guid transportId,
        DateTime processedAtUtc,
        CancellationToken cancellationToken = default);

    Task<bool> TryReportNoShowAsync(
        Transport transport,
        ETransportStatus expectedStatus,
        Guid reportedByUserId,
        DateTime reportedAtUtc,
        string? reason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken = default);

    Task<bool> TryMarkAsExpiredAsync(
        Guid transportId,
        DateTime expiredAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> GetCompletedRidesCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> GetPriorCompletedRidesCountAsync(
        Guid viewerUserId,
        Guid counterpartUserId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(
        Guid userId,
        int maxCount = 3,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<FrequentRouteModel>>([]);

    Task<int> GetNoShowCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> GetConfirmedNoShowCountInWindowAsync(
        Guid userId,
        DateTime windowStartUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<int> GetLateCancellationCountInWindowAsync(
        Guid userId,
        DateTime windowStartUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<bool> TryRestoreCompletedFromNoShowAsync(
        Transport transport,
        DateTime restoredAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    Task<bool> TryUpdateCheckInAsync(
        Transport transport,
        bool isDriver,
        RideCheckIn checkIn,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> GetActiveUpcomingMatchCountForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(
        IReadOnlyCollection<Guid> offerIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(
        Guid needId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(
        IReadOnlyCollection<Guid> needIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        GetUpcomingActiveMatchInfosForUserAsync(userId, utcNow, cancellationToken);

    Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(
        Guid offerId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    async Task<bool> HasHistoricalOrPastAcceptedMatchForOffersAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        foreach (var offerId in offerIds)
        {
            if (await HasHistoricalOrPastAcceptedMatchForOfferAsync(offerId, utcNow, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(
        Guid needId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    async Task<bool> HasHistoricalOrPastAcceptedMatchForNeedsAsync(
        IReadOnlyCollection<Guid> needIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        foreach (var needId in needIds)
        {
            if (await HasHistoricalOrPastAcceptedMatchForNeedAsync(needId, utcNow, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(
        Guid offerId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(
        Guid needId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> CancelMatchesAsync(
        IReadOnlyCollection<Guid> transportIds,
        IReadOnlyCollection<ETransportStatus> allowedStatuses,
        string cancellationReason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> CancelMatchesAsync(
        IReadOnlyCollection<Guid> transportIds,
        IReadOnlyCollection<ETransportStatus> allowedStatuses,
        string cancellationReason,
        Guid? cancelledByUserId,
        DateTime? cancelledAtUtc,
        IReadOnlyCollection<Guid>? lateCancellationTransportIds = null,
        CancellationToken cancellationToken = default) =>
        CancelMatchesAsync(transportIds, allowedStatuses, cancellationReason, cancellationToken);

    Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        CancellationToken cancellationToken = default);

    Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(
        Guid transportId,
        CancellationToken cancellationToken = default);

    Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(
        Guid transportId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        int batchSize,
        DateTime? afterStartAtUtc = null,
        Guid? afterTransportId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PendingMatchTriageCandidate>> GetPendingMatchesForTriageRemindersAsync(
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        int batchSize,
        DateTime? afterStartAtUtc = null,
        Guid? afterTransportId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PendingMatchTriageCandidate>>([]);

    Task<IReadOnlyList<AcceptedOfferMatchInfo>> GetAcceptedOfferMatchesAsync(
        Guid offerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AcceptedOfferMatchInfo>>([]);

    Transport Add(Transport transport);
}