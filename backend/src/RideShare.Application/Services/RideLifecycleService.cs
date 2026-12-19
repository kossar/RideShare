using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Services;

public class RideLifecycleService : IRideLifecycleService
{
    public static readonly TimeSpan NoShowReportingWindow = TimeSpan.FromHours(24);

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IUserBlockPolicy _userBlockPolicy;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly ILogger<RideLifecycleService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _scheduleConflictWindow;

    public RideLifecycleService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<RideLifecycleService>? logger = null,
        TimeProvider? timeProvider = null,
        ScheduleConflictOptions? scheduleConflictOptions = null,
        IUserBlockPolicy? userBlockPolicy = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger ?? NullLogger<RideLifecycleService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _scheduleConflictWindow = (scheduleConflictOptions ?? new ScheduleConflictOptions()).ResolveDepartureWindow();
        _userBlockPolicy = userBlockPolicy ?? new UserBlockPolicy(unitOfWork);
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, notificationService, realtimeNotifier);
    }

    private sealed record DecisionCommitInfo(
        Guid NotifyRecipientId,
        ENotificationType NotificationType,
        NotificationTemplate? Template,
        string NotifyLink,
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        ETransportStatus ResultingStatus,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        NotificationTemplate? SecondaryTemplate = null,
        bool ReviewRemindersClaimed = false,
        Guid? SecondaryNotifyRecipientId = null,
        string? SecondaryNotifyLink = null,
        WaitlistDispatchBatch? WaitlistBatch = null);

    private sealed record CheckInCommitInfo(
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        Guid CounterpartUserId,
        bool IsDriver,
        RideCheckIn CheckIn,
        string NotifyLink,
        bool HasMeaningfulChange);

    public Task<ServiceResult<TransportMatchModel>> AcceptAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        return ExecuteDecisionAsync(
            transportId,
            actingUserId,
            allowSubmitter: false,
            forbiddenMessage: "Only the listing owner can accept this request.",
            applyTransitionAsync: async (transport, ct) =>
            {
                if (transport.Status == ETransportStatus.Accepted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Transport match is already accepted.",
                        ApiErrorCode.AlreadyAccepted);
                }

                if (transport.Status != ETransportStatus.Submitted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>($"Cannot accept a match in status '{transport.Status}'.");
                }

                var counterpartUserId = transport.UserId;
                if (!await _unitOfWork.Users.IsActiveAsync(counterpartUserId, ct))
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Cannot accept a match because the submitter account is no longer active.");
                }

                var blockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    actingUserId,
                    counterpartUserId,
                    "You cannot accept this request because this user has blocked you.",
                    "You cannot accept a request from a user you have blocked.",
                    ct);
                if (blockFailure != null)
                {
                    return blockFailure;
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                if (RideMatchHelper.ResolveStartAt(transport) <= utcNow
                    || (transport.TransportNeed!.IsAd && transport.TransportNeed.StartAt <= utcNow)
                    || (transport.TransportOffer!.IsAd && transport.TransportOffer.StartAt <= utcNow))
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Cannot accept a match after the scheduled departure time.");
                }

                if (transport.TransportNeed.IsAd
                    && transport.TransportOffer.IsAd
                    && !RideMatchHelper.AreLinkedDepartureTimesCompatible(
                        transport.TransportOffer.StartAt,
                        transport.TransportNeed.StartAt))
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        $"Cannot accept this linked offer because its departure time is not within {(int)RideMatchHelper.LinkedOfferDepartureCompatibilityWindow.TotalHours} hours of the ride need departure time.");
                }

                if (transport.UserId == transport.TransportOffer.UserId)
                {
                    if (await _unitOfWork.Transports.HasAcceptedMatchForNeedAsync(transport.TransportNeedId, ct))
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("This ride need already has an accepted offer.");
                    }

                    if (transport.TransportOffer.IsAd)
                    {
                        var (segmentRemaining, _) = await RideMatchHelper.EvaluatePersistedOfferSegmentAsync(
                            _unitOfWork,
                            transport.TransportOffer,
                            transport.PickupStopId,
                            transport.DropoffStopId,
                            ct);
                        if (transport.TransportNeed!.PersonCount > segmentRemaining)
                        {
                            return ServiceResult.Conflict<TransportMatchModel>("Not enough available seats to accept this offer.");
                        }
                    }
                    else if (transport.TransportOffer.AvailableSeatCount < transport.TransportNeed!.PersonCount)
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("Offered seats no longer cover the requested person count.");
                    }
                }
                else
                {
                    var (segmentRemaining, _) = await RideMatchHelper.EvaluatePersistedOfferSegmentAsync(
                        _unitOfWork,
                        transport.TransportOffer,
                        transport.PickupStopId,
                        transport.DropoffStopId,
                        ct);
                    if (transport.TransportNeed!.PersonCount > segmentRemaining)
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("Not enough available seats to accept this request.");
                    }
                }

                var driverUserId = transport.TransportOffer.UserId;
                var passengerUserId = transport.TransportNeed.UserId;
                var startAtUtc = RideMatchHelper.ResolveStartAt(transport);

                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    RideMatchHelper.GetOrderedParticipantIds(driverUserId, passengerUserId),
                    ct);

                var postLockBlockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    actingUserId,
                    counterpartUserId,
                    "You cannot accept this request because this user has blocked you.",
                    "You cannot accept a request from a user you have blocked.",
                    ct);
                if (postLockBlockFailure != null)
                {
                    return postLockBlockFailure;
                }

                var participantChecks = actingUserId == driverUserId
                    ? new (Guid UserId, Guid? ExcludeOfferId, string Message)[]
                    {
                        (driverUserId, transport.TransportOfferId, "You already have an accepted ride overlapping this departure time."),
                        (passengerUserId, null, "The passenger already has an accepted ride overlapping this departure time.")
                    }
                    : new (Guid UserId, Guid? ExcludeOfferId, string Message)[]
                    {
                        (passengerUserId, null, "You already have an accepted ride overlapping this departure time."),
                        (driverUserId, transport.TransportOfferId, "The driver already has an accepted ride overlapping this departure time.")
                    };

                foreach (var (participantUserId, excludeOfferId, conflictMessage) in participantChecks)
                {
                    if (await _unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                            participantUserId,
                            startAtUtc,
                            _scheduleConflictWindow,
                            excludeOfferIdForDriver: excludeOfferId,
                            cancellationToken: ct))
                    {
                        return ServiceResult.Conflict<TransportMatchModel>(
                            conflictMessage,
                            ApiErrorCode.ScheduleConflict);
                    }
                }

                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    ETransportStatus.Submitted,
                    ETransportStatus.Accepted,
                    respondedAtUtc: utcNow,
                    wasAccepted: true,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again.");
                }

                return null;
            },
            buildCommitInfo: (transport, _) => new DecisionCommitInfo(
                transport.UserId,
                ENotificationType.MatchAccepted,
                new NotificationTemplate(NotificationContentKey.MatchAccepted, new Dictionary<string, string>()),
                RideMatchHelper.ResolveTargetAdLink(transport),
                transport.Id,
                transport.TransportNeedId,
                transport.TransportOfferId,
                ETransportStatus.Accepted,
                transport.TransportNeed!.UserId,
                transport.TransportOffer!.UserId),
            cancellationToken);
    }

    public Task<ServiceResult<TransportMatchModel>> DeclineAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        return ExecuteDecisionAsync(
            transportId,
            actingUserId,
            allowSubmitter: false,
            forbiddenMessage: "Only the listing owner can decline this request.",
            applyTransitionAsync: async (transport, ct) =>
            {
                if (transport.Status == ETransportStatus.Denied)
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Transport match is already declined.",
                        ApiErrorCode.AlreadyDeclined);
                }

                if (transport.Status != ETransportStatus.Submitted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>($"Cannot decline a match in status '{transport.Status}'.");
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    ETransportStatus.Submitted,
                    ETransportStatus.Denied,
                    respondedAtUtc: utcNow,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again.");
                }

                return null;
            },
            buildCommitInfo: (transport, _) => new DecisionCommitInfo(
                transport.UserId,
                ENotificationType.MatchDeclined,
                new NotificationTemplate(NotificationContentKey.MatchDeclined, new Dictionary<string, string>()),
                RideMatchHelper.ResolveTargetAdLink(transport),
                transport.Id,
                transport.TransportNeedId,
                transport.TransportOfferId,
                ETransportStatus.Denied,
                transport.TransportNeed!.UserId,
                transport.TransportOffer!.UserId),
            cancellationToken);
    }

    public async Task<ServiceResult<TransportMatchModel>> CancelAsync(
        Guid transportId,
        CancelTransportRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = string.IsNullOrWhiteSpace(request?.Reason)
            ? null
            : request.Reason.Trim();
        var cancelParams = normalizedReason == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["reason"] = normalizedReason };
        var cancelTemplate = new NotificationTemplate(NotificationContentKey.MatchCancelled, cancelParams);

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "You are not authorized to cancel this match.",
            actionAsync: async (transport, deciderUserId, ct) =>
            {
                if (transport.Status == ETransportStatus.Cancelled)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already cancelled.",
                            ApiErrorCode.AlreadyCancelled),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Submitted && transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>($"Cannot cancel a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = RideMatchHelper.ResolveStartAt(transport);
                if (transport.Status == ETransportStatus.Accepted && startAt <= utcNow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot cancel an accepted match after the scheduled departure time."),
                        CommitInfo: null);
                }

                var wasAccepted = transport.Status == ETransportStatus.Accepted;
                var isLateCancellation = wasAccepted && (startAt - utcNow) < TimeSpan.FromHours(24);
                var shouldCheckWaitlist = wasAccepted
                    && transport.TransportOffer != null
                    && transport.TransportOffer.IsAd
                    && !transport.TransportOffer.IsDeleted
                    && transport.TransportOffer.StartAt > utcNow;

                OfferRouteData? waitlistRouteData = null;
                int[] previousLegRemainingSeats = [];
                if (shouldCheckWaitlist)
                {
                    waitlistRouteData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(
                        transport.TransportOfferId,
                        ct);
                    var stops = waitlistRouteData?.Stops ?? [];
                    var acceptedBefore = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                        transport.TransportOfferId,
                        ct);
                    previousLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                        transport.TransportOffer!.AvailableSeatCount,
                        stops,
                        acceptedBefore);
                }

                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    transport.Status,
                    ETransportStatus.Cancelled,
                    cancellationReason: normalizedReason,
                    cancelledByUserId: actingUserId,
                    cancelledAtUtc: utcNow,
                    isLateCancellation: isLateCancellation,
                    wasAccepted: wasAccepted ? true : null,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                if (wasAccepted)
                {
                    await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                        [transport.TransportOfferId],
                        utcNow,
                        ct);
                }

                WaitlistDispatchBatch? waitlistBatch = null;
                if (shouldCheckWaitlist)
                {
                    var stops = waitlistRouteData?.Stops ?? [];
                    var acceptedAfter = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                        transport.TransportOfferId,
                        ct);
                    var currentLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                        transport.TransportOffer!.AvailableSeatCount,
                        stops,
                        acceptedAfter);
                    if (OfferWaitlistNotificationHelper.HasAnyLegSeatIncrease(previousLegRemainingSeats, currentLegRemainingSeats))
                    {
                        waitlistBatch = await OfferWaitlistNotificationHelper.ClaimWaitlistBatchAsync(
                            _unitOfWork,
                            transport.TransportOffer,
                            waitlistRouteData?.StartLocation.City ?? string.Empty,
                            waitlistRouteData?.DestinationLocation.City ?? string.Empty,
                            stops,
                            currentLegRemainingSeats,
                            utcNow,
                            ct);
                    }
                }

                NotificationTemplate? cooldownWarningTemplate = null;
                if (isLateCancellation)
                {
                    await _unitOfWork.Users.LockUsersForUpdateAsync([actingUserId], ct);
                    var lateCancelCount = await _unitOfWork.Transports.GetLateCancellationCountInWindowAsync(
                        actingUserId,
                        utcNow - NoShowPolicyHelper.RollingWindow,
                        ct);
                    if (lateCancelCount >= NoShowPolicyHelper.LateCancellationCooldownThreshold)
                    {
                        cooldownWarningTemplate = await NoShowPolicyHelper.ApplyCooldownAsync(
                            _unitOfWork.Users,
                            actingUserId,
                            utcNow,
                            NotificationContentKey.LateCancellationCooldownWarning,
                            ct);
                    }
                }

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        actingUserId == transport.UserId ? deciderUserId : transport.UserId,
                        ENotificationType.MatchCancelled,
                        cancelTemplate,
                        RideMatchHelper.ResolveTargetAdLink(transport),
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.Cancelled,
                        transport.TransportNeed!.UserId,
                        transport.TransportOffer!.UserId,
                        SecondaryTemplate: cooldownWarningTemplate,
                        SecondaryNotifyRecipientId: cooldownWarningTemplate != null ? actingUserId : null,
                        SecondaryNotifyLink: cooldownWarningTemplate != null ? "/profile" : null,
                        WaitlistBatch: waitlistBatch));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.Template != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        if (commitInfo.SecondaryTemplate != null && commitInfo.SecondaryNotifyRecipientId.HasValue)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.SecondaryNotifyRecipientId.Value,
                ENotificationType.RideUpdated,
                commitInfo.SecondaryTemplate,
                commitInfo.SecondaryNotifyLink ?? "/profile",
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await BroadcastMatchStatusAsync(commitInfo, ETransportStatus.Cancelled);

        await OfferWaitlistNotificationHelper.DispatchWaitlistNotificationsSafelyAsync(
            _notificationService,
            _logger,
            commitInfo.WaitlistBatch);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> CompleteAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can confirm completion.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status == ETransportStatus.Completed)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already completed.",
                            ApiErrorCode.AlreadyCompleted),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Cannot complete a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = RideMatchHelper.ResolveStartAt(transport);
                if (startAt > utcNow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot confirm ride completion before the scheduled departure time."),
                        CommitInfo: null);
                }

                var transitioned = await _unitOfWork.Transports.TryCompleteAndClaimReviewRemindersAsync(
                    transport,
                    utcNow,
                    utcNow + ReviewReminderHelper.ClaimLeaseDuration,
                    ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                    [transport.TransportOfferId],
                    utcNow,
                    ct);

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        Guid.Empty,
                        ENotificationType.ReviewReminder,
                        null,
                        string.Empty,
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.Completed,
                        transport.TransportNeed!.UserId,
                        transport.TransportOffer!.UserId,
                        ReviewRemindersClaimed: true));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        await BroadcastMatchStatusAsync(commitInfo, ETransportStatus.Completed);

        if (commitInfo.ReviewRemindersClaimed)
        {
            var processedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (commitInfo.NeedOwnerUserId != commitInfo.OfferOwnerUserId)
            {
                var dueInfo = await _postCommitDispatcher.RunUnitOfWorkQuerySafelyAsync(
                    ct => _unitOfWork.Transports.GetDueCompletionInfoByIdAsync(commitInfo.TransportId, ct),
                    fallback: (DueRideCompletionInfo?)null,
                    $"Failed post-commit review reminder lookup for completed transport {commitInfo.TransportId}.",
                    _logger,
                    CancellationToken.None);

                if (dueInfo != null)
                {
                    await ReviewReminderHelper.SendAndFinalizeClaimedReviewRemindersAsync(
                        _unitOfWork,
                        _notificationService,
                        _logger,
                        dueInfo,
                        processedAtUtc,
                        CancellationToken.None);
                }
                else
                {
                    await ReviewReminderHelper.ReleaseReviewRemindersClaimSafelyAsync(
                        _unitOfWork,
                        _logger,
                        commitInfo.TransportId);
                }
            }
            else
            {
                await ReviewReminderHelper.MarkReviewRemindersProcessedSafelyAsync(
                    _unitOfWork,
                    _logger,
                    commitInfo.TransportId,
                    processedAtUtc,
                    CancellationToken.None);
            }
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> ReportNoShowAsync(
        Guid transportId,
        ReportNoShowRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = string.IsNullOrWhiteSpace(request?.Reason)
            ? null
            : request.Reason.Trim();
        var noShowParams = normalizedReason == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["reason"] = normalizedReason };
        var noShowTemplate = new NotificationTemplate(NotificationContentKey.NoShowReported, noShowParams);

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can report a no-show.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status == ETransportStatus.NoShow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already marked as no-show.",
                            ApiErrorCode.AlreadyNoShow),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Cannot report a no-show for a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = RideMatchHelper.ResolveStartAt(transport);
                if (utcNow < startAt)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot report a no-show before the scheduled departure time."),
                        CommitInfo: null);
                }

                if (utcNow > startAt + NoShowReportingWindow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "The 24-hour post-departure window to report a no-show has expired."),
                        CommitInfo: null);
                }

                var transitioned = await _unitOfWork.Transports.TryReportNoShowAsync(
                    transport,
                    transport.Status,
                    actingUserId,
                    utcNow,
                    normalizedReason,
                    ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                    [transport.TransportOfferId],
                    utcNow,
                    ct);

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                var counterpartUserId = actingUserId == needUserId ? offerUserId : needUserId;
                if (counterpartUserId != actingUserId)
                {
                    // Lock User rows before inserting Report so FK checks do not acquire FOR KEY SHARE and deadlock on FOR UPDATE.
                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        RideMatchHelper.GetOrderedParticipantIds(actingUserId, counterpartUserId),
                        ct);
                }

                var targetAdId = transport.TransportNeed.IsAd ? transport.TransportNeedId : transport.TransportOfferId;
                var targetAdType = transport.TransportNeed.IsAd ? EReportTargetAdType.Need : EReportTargetAdType.Offer;
                var reportReason = normalizedReason == null
                    ? $"No-show reported on ride match {transport.Id}."
                    : $"No-show reported: {normalizedReason}";

                _unitOfWork.Reports.Add(Report.CreateForNoShow(
                    actingUserId,
                    transport.Id,
                    counterpartUserId != actingUserId ? counterpartUserId : null,
                    targetAdId,
                    targetAdType,
                    reportReason.Truncate(Report.MaxReasonLength)));
                await _unitOfWork.SaveChangesAsync(ct);

                NotificationTemplate? cooldownWarningTemplate = null;
                if (counterpartUserId != actingUserId)
                {
                    var confirmedCount = await _unitOfWork.Transports.GetConfirmedNoShowCountInWindowAsync(
                        counterpartUserId,
                        utcNow - NoShowPolicyHelper.RollingWindow,
                        ct);
                    if (confirmedCount >= NoShowPolicyHelper.CooldownThreshold)
                    {
                        cooldownWarningTemplate = await NoShowPolicyHelper.ApplyCooldownAsync(
                            _unitOfWork.Users,
                            counterpartUserId,
                            utcNow,
                            NotificationContentKey.NoShowCooldownWarning,
                            ct);
                    }
                }

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        counterpartUserId,
                        ENotificationType.RideUpdated,
                        noShowTemplate,
                        "/my-schedule",
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.NoShow,
                        needUserId,
                        offerUserId,
                        cooldownWarningTemplate));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.Template != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.SecondaryTemplate != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                ENotificationType.RideUpdated,
                commitInfo.SecondaryTemplate,
                "/my-schedule",
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await BroadcastMatchStatusAsync(commitInfo, ETransportStatus.NoShow);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> DisputeNoShowAsync(
        Guid transportId,
        DisputeNoShowRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedReason))
        {
            return ServiceResult.BadRequest<TransportMatchModel>("Dispute reason is required.");
        }

        if (normalizedReason.Length > 500)
        {
            return ServiceResult.BadRequest<TransportMatchModel>("Dispute reason cannot exceed 500 characters.");
        }

        var disputeTemplate = new NotificationTemplate(
            NotificationContentKey.NoShowDisputed,
            new Dictionary<string, string> { ["reason"] = normalizedReason });

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can dispute a no-show.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status != ETransportStatus.NoShow
                    || !transport.NoShowReportedByUserId.HasValue
                    || !transport.NoShowReportedAt.HasValue)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Only a ride match marked as no-show can be disputed."),
                        CommitInfo: null);
                }

                if (transport.NoShowReportedByUserId.Value == actingUserId)
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(
                            "Only the reported participant can dispute a no-show."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                if (utcNow > transport.NoShowReportedAt.Value + NoShowPolicyHelper.DisputeWindow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "The 48-hour window to dispute this no-show has expired."),
                        CommitInfo: null);
                }

                var report = await _unitOfWork.Reports.GetLatestNoShowReportByTransportIdAsync(transport.Id, ct);
                if (report != null)
                {
                    await _unitOfWork.Reports.LockForUpdateAsync(report, ct);
                }

                if (report != null && !report.IsDeleted)
                {
                    if (report.Status != EReportStatus.Open)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                "This no-show report has already been reviewed by moderation."),
                            CommitInfo: null);
                    }

                    if (report.DisputedAt.HasValue)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                "This no-show report has already been disputed."),
                            CommitInfo: null);
                    }

                    report.FileNoShowDispute(actingUserId, normalizedReason, utcNow);
                    await _unitOfWork.Users.LockUsersForUpdateAsync([actingUserId], ct);
                }
                else
                {
                    // Lock User rows before inserting fallbackReport so FK checks do not acquire FOR KEY SHARE before FOR UPDATE.
                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        RideMatchHelper.GetOrderedParticipantIds(actingUserId, transport.NoShowReportedByUserId.Value),
                        ct);

                    var targetAdId = transport.TransportNeed!.IsAd ? transport.TransportNeedId : transport.TransportOfferId;
                    var targetAdType = transport.TransportNeed.IsAd ? EReportTargetAdType.Need : EReportTargetAdType.Offer;
                    var fallbackReason = string.IsNullOrWhiteSpace(transport.NoShowReason)
                        ? $"No-show reported on ride match {transport.Id}."
                        : $"No-show reported: {transport.NoShowReason}";
                    var fallbackReport = Report.CreateForNoShow(
                        transport.NoShowReportedByUserId.Value,
                        transport.Id,
                        actingUserId,
                        targetAdId,
                        targetAdType,
                        fallbackReason.Truncate(Report.MaxReasonLength));
                    fallbackReport.FileNoShowDispute(actingUserId, normalizedReason, utcNow);
                    _unitOfWork.Reports.Add(fallbackReport);
                }

                await _unitOfWork.SaveChangesAsync(ct);

                await NoShowPolicyHelper.ClearCooldownIfBelowThresholdsAsync(
                    _unitOfWork.Transports,
                    _unitOfWork.Users,
                    actingUserId,
                    utcNow,
                    ct);

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        transport.NoShowReportedByUserId.Value,
                        ENotificationType.RideUpdated,
                        disputeTemplate,
                        "/my-schedule",
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.NoShow,
                        needUserId,
                        offerUserId));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.Template != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await BroadcastMatchStatusAsync(commitInfo, ETransportStatus.NoShow);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> CheckInAsync(
        Guid transportId,
        CheckInTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        if (request == null || !CheckInTransportRequestValidator.TryParseActionStatus(request.Status, out var status))
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                "Status must be 'Confirmed', 'OnTheWay', 'ArrivedAtPickup', or 'RunningLate'.");
        }

        if (status != ECheckInStatus.RunningLate && request.DelayMinutes.HasValue)
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                "DelayMinutes can only be provided when Status is 'RunningLate'.");
        }

        if (request.DelayMinutes.HasValue
            && (request.DelayMinutes.Value < RideCheckIn.MinDelayMinutes || request.DelayMinutes.Value > RideCheckIn.MaxDelayMinutes))
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                $"DelayMinutes must be between {RideCheckIn.MinDelayMinutes} and {RideCheckIn.MaxDelayMinutes}.");
        }

        var outcome = await ExecuteLockedParticipantActionAsync<CheckInCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can update check-in status.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Check-in is only available for accepted rides (current status: '{transport.Status}')."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAtUtc = DateTime.SpecifyKind(RideMatchHelper.ResolveStartAt(transport), DateTimeKind.Utc);
                if (!RideCheckIn.IsWithinWindowForStatus(status, startAtUtc, utcNow))
                {
                    string windowMessage;
                    if (status == ECheckInStatus.Confirmed)
                    {
                        windowMessage = utcNow < startAtUtc - RideCheckIn.ConfirmationBeforeDepartureWindow
                            ? "Attendance confirmation opens 24 hours before the scheduled departure time."
                            : "The attendance confirmation window has closed.";
                    }
                    else
                    {
                        windowMessage = utcNow < startAtUtc - RideCheckIn.BeforeDepartureWindow
                            ? "Ride-day check-in opens 2 hours before the scheduled departure time."
                            : "The ride-day check-in window has closed.";
                    }

                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(windowMessage),
                        CommitInfo: null);
                }

                var isDriver = transport.TransportOffer!.UserId == actingUserId;
                var checkIn = RideCheckIn.Create(status, request.DelayMinutes, utcNow);
                var existing = isDriver ? transport.GetDriverCheckIn() : transport.GetPassengerCheckIn();
                var hasMeaningfulChange = existing.Status != checkIn.Status
                                          || existing.DelayMinutes != checkIn.DelayMinutes;

                var updated = await _unitOfWork.Transports.TryUpdateCheckInAsync(
                    transport,
                    isDriver,
                    checkIn,
                    utcNow,
                    ct);
                if (!updated)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                var counterpartUserId = isDriver ? needUserId : offerUserId;

                return (
                    Failure: null,
                    CommitInfo: new CheckInCommitInfo(
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        needUserId,
                        offerUserId,
                        counterpartUserId,
                        isDriver,
                        checkIn,
                        RideMatchHelper.ResolveTargetAdLink(transport),
                        hasMeaningfulChange));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.HasMeaningfulChange && commitInfo.CounterpartUserId != actingUserId)
        {
            var rideInfo = await _postCommitDispatcher.RunUnitOfWorkQuerySafelyAsync(
                ct => _unitOfWork.Transports.GetDueCompletionInfoByIdAsync(commitInfo.TransportId, ct),
                fallback: (DueRideCompletionInfo?)null,
                $"Failed post-commit check-in metadata lookup for transport {commitInfo.TransportId}.",
                _logger,
                CancellationToken.None);

            var templateParams = new Dictionary<string, string>
            {
                ["actorRole"] = commitInfo.IsDriver ? "Driver" : "Passenger",
                ["checkInStatus"] = commitInfo.CheckIn.Status.ToString()
            };
            var actorName = commitInfo.IsDriver ? rideInfo?.DriverFullName : rideInfo?.PassengerFullName;
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                templateParams["actorName"] = actorName.Trim();
            }

            if (rideInfo != null
                && !string.IsNullOrWhiteSpace(rideInfo.OriginCity)
                && !string.IsNullOrWhiteSpace(rideInfo.DestinationCity))
            {
                templateParams["originCity"] = rideInfo.OriginCity.Trim();
                templateParams["destinationCity"] = rideInfo.DestinationCity.Trim();
            }

            if (commitInfo.CheckIn.DelayMinutes.HasValue)
            {
                templateParams["delayMinutes"] = commitInfo.CheckIn.DelayMinutes.Value.ToString(CultureInfo.InvariantCulture);
            }

            var template = new NotificationTemplate(NotificationContentKey.RideCheckInUpdated, templateParams);
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.CounterpartUserId,
                ENotificationType.RideUpdated,
                template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await _postCommitDispatcher.BroadcastRideCheckInUpdatedSafelyAsync(
            [commitInfo.NeedOwnerUserId, commitInfo.OfferOwnerUserId],
            new RideCheckInUpdatedEvent(
                commitInfo.TransportId,
                commitInfo.TransportNeedId,
                commitInfo.TransportOfferId,
                commitInfo.IsDriver ? "Driver" : "Passenger",
                actingUserId,
                commitInfo.CheckIn.Status.ToString(),
                commitInfo.CheckIn.DelayMinutes,
                commitInfo.CheckIn.UpdatedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime),
            _logger,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private async Task<ServiceResult<TransportMatchModel>> ExecuteDecisionAsync(
        Guid transportId,
        Guid actingUserId,
        bool allowSubmitter,
        string forbiddenMessage,
        Func<Transport, CancellationToken, Task<ServiceResult<TransportMatchModel>?>> applyTransitionAsync,
        Func<Transport, Guid, DecisionCommitInfo> buildCommitInfo,
        CancellationToken cancellationToken)
    {
        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter,
            forbiddenMessage,
            async (transport, deciderUserId, ct) =>
            {
                var transitionError = await applyTransitionAsync(transport, ct);
                return transitionError != null
                    ? (Failure: transitionError, CommitInfo: null)
                    : (Failure: null, CommitInfo: buildCommitInfo(transport, deciderUserId));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.Template != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await BroadcastMatchStatusAsync(commitInfo, commitInfo.ResultingStatus);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private Task BroadcastMatchStatusAsync(DecisionCommitInfo commitInfo, ETransportStatus status) =>
        _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
            [commitInfo.NeedOwnerUserId, commitInfo.OfferOwnerUserId],
            new MatchStatusChangedEvent(
                commitInfo.TransportId,
                commitInfo.TransportNeedId,
                commitInfo.TransportOfferId,
                status.ToString(),
                _timeProvider.GetUtcNow().UtcDateTime),
            _logger,
            CancellationToken.None);

    private async Task<(ServiceResult<TransportMatchModel>? Failure, TCommit? CommitInfo)> ExecuteLockedParticipantActionAsync<TCommit>(
        Guid transportId,
        Guid actingUserId,
        bool allowSubmitter,
        string forbiddenMessage,
        Func<Transport, Guid, CancellationToken, Task<(ServiceResult<TransportMatchModel>? Failure, TCommit? CommitInfo)>> actionAsync,
        bool allowDeletedParentAds,
        CancellationToken cancellationToken)
        where TCommit : class
    {
        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var transport = await _unitOfWork.Transports.GetByIdForDecisionAsync(transportId, ct);
                if (RideMatchHelper.IsMissingOrDeleted(transport, allowDeletedParentAds))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                        CommitInfo: (TCommit?)null);
                }

                var deciderUserId = RideMatchHelper.ResolveDeciderUserId(transport!);
                var isAuthorized = deciderUserId == actingUserId || (allowSubmitter && transport!.UserId == actingUserId);
                if (!isAuthorized)
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(forbiddenMessage),
                        CommitInfo: (TCommit?)null);
                }

                await _unitOfWork.Transports.LockParentListingForDecisionAsync(transport!, ct);

                if (RideMatchHelper.IsMissingOrDeleted(transport, allowDeletedParentAds))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                        CommitInfo: (TCommit?)null);
                }

                return await actionAsync(transport!, deciderUserId, ct);
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return (
                Failure: ServiceResult.Conflict<TransportMatchModel>("This ride listing already has a conflicting accepted match."),
                CommitInfo: null);
        }
    }
}