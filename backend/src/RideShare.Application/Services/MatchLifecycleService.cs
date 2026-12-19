using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class MatchLifecycleService : IMatchLifecycleService
{
    private const int MaxCancellationReasonLength = 300;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MatchLifecycleService> _logger;

    private sealed record SurvivingOfferWaitlistCandidate(
        TransportOffer Offer,
        string OriginCity,
        string DestinationCity,
        IReadOnlyList<RouteStopInfo> Stops,
        int[] PreviousLegRemainingSeats);

    public MatchLifecycleService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<MatchLifecycleService>? logger = null,
        TimeProvider? timeProvider = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger ?? NullLogger<MatchLifecycleService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, notificationService, realtimeNotifier);
    }

    public Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string cancellationReason,
        string notificationBodyReason,
        CancellationToken cancellationToken = default) =>
        CancelMatchesForDeletedAdAsync(
            activeMatches,
            ownerUserId,
            cancellationReason,
            notificationBodyReason,
            cancelledAtUtc: null,
            customCancellationReason: null,
            attributeToOwner: true,
            cancellationToken);

    public async Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string cancellationReason,
        string notificationBodyReason,
        DateTime? cancelledAtUtc,
        string? customCancellationReason = null,
        bool attributeToOwner = true,
        CancellationToken cancellationToken = default)
    {
        var effectiveUtcNow = cancelledAtUtc.HasValue
            ? DateTime.SpecifyKind(cancelledAtUtc.Value, DateTimeKind.Utc)
            : _timeProvider.GetUtcNow().UtcDateTime;
        var trimmedCustomReason = string.IsNullOrWhiteSpace(customCancellationReason)
            ? null
            : customCancellationReason.Trim().Truncate(MaxCancellationReasonLength);
        var effectivePersistedReason = trimmedCustomReason ?? cancellationReason;

        return await CancelMatchesCoreAsync(
            activeMatches,
            ownerUserId,
            effectivePersistedReason,
            notificationBodyReason,
            _ => "/my-schedule",
            cancelledByUserId: attributeToOwner ? ownerUserId : null,
            cancelledAtUtc: attributeToOwner ? effectiveUtcNow : null,
            customNotificationReason: trimmedCustomReason,
            deletedOfferIds: null,
            waitlistEvaluationUtcNow: null,
            cancellationToken);
    }

    public async Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(
        Guid userId,
        DateTime utcNow,
        string cancellationReason,
        string notificationBodyReason,
        CancellationToken cancellationToken = default)
    {
        var futureOffers = await _unitOfWork.TransportOffers.GetFutureOpenAdsForUserAsync(userId, utcNow, cancellationToken);
        var futureNeeds = await _unitOfWork.TransportNeeds.GetFutureOpenAdsForUserAsync(userId, utcNow, cancellationToken);

        foreach (var offer in futureOffers.OrderBy(o => o.Id))
        {
            await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, cancellationToken);
        }

        foreach (var need in futureNeeds.OrderBy(n => n.Id))
        {
            await _unitOfWork.TransportNeeds.LockForUpdateAsync(need, cancellationToken);
        }

        var activeFutureOffers = futureOffers
            .Where(o => !o.IsDeleted && o.IsAd && o.StartAt > utcNow)
            .ToList();
        var activeFutureNeeds = futureNeeds
            .Where(n => !n.IsDeleted && n.IsAd && n.StartAt > utcNow)
            .ToList();

        var activeUserMatches = await _unitOfWork.Transports.GetActiveMatchInfosForUserAsync(userId, utcNow, cancellationToken);

        var deletedOfferIds = activeFutureOffers.Select(o => o.Id).ToHashSet();
        var deletedNeedIds = activeFutureNeeds.Select(n => n.Id).ToHashSet();

        var matchesOnFutureOffers = deletedOfferIds.Count > 0
            ? await _unitOfWork.Transports.GetActiveMatchInfosForOffersAsync(deletedOfferIds, cancellationToken)
            : [];
        var matchesOnFutureNeeds = deletedNeedIds.Count > 0
            ? await _unitOfWork.Transports.GetActiveMatchInfosForNeedsAsync(deletedNeedIds, cancellationToken)
            : [];

        if (activeFutureOffers.Count > 0)
        {
            _unitOfWork.TransportOffers.RemoveRange(activeFutureOffers);
        }

        if (activeFutureNeeds.Count > 0)
        {
            _unitOfWork.TransportNeeds.RemoveRange(activeFutureNeeds);
        }

        var allMatches = activeUserMatches
            .Concat(matchesOnFutureOffers)
            .Concat(matchesOnFutureNeeds)
            .ToList();

        var normalizedUtcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return await CancelMatchesCoreAsync(
            allMatches,
            userId,
            cancellationReason,
            notificationBodyReason,
            match =>
            {
                var targetAdDeleted =
                    (!match.IsNeedAd && deletedOfferIds.Contains(match.TransportOfferId))
                    || (match.IsNeedAd && deletedNeedIds.Contains(match.TransportNeedId));
                return targetAdDeleted
                    ? "/my-schedule"
                    : match.IsNeedAd
                        ? $"/transportneeds/{match.TransportNeedId}"
                        : $"/transportoffers/{match.TransportOfferId}";
            },
            cancelledByUserId: null,
            cancelledAtUtc: null,
            customNotificationReason: null,
            deletedOfferIds: deletedOfferIds,
            waitlistEvaluationUtcNow: normalizedUtcNow,
            cancellationToken);
    }

    private async Task<MatchCascadeResult> CancelMatchesCoreAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid actingUserId,
        string cancellationReason,
        string notificationBodyReason,
        Func<ActiveMatchCascadeInfo, string> resolveLinkUrl,
        Guid? cancelledByUserId,
        DateTime? cancelledAtUtc,
        string? customNotificationReason,
        HashSet<Guid>? deletedOfferIds,
        DateTime? waitlistEvaluationUtcNow,
        CancellationToken cancellationToken)
    {
        if (activeMatches.Count == 0)
        {
            return MatchCascadeResult.Empty;
        }

        var safeReason = cancellationReason.Trim().Truncate(MaxCancellationReasonLength);
        var uniqueMatches = new List<ActiveMatchCascadeInfo>(activeMatches.Count);
        var uniqueIds = new List<Guid>(activeMatches.Count);
        var seenIds = new HashSet<Guid>();

        foreach (var match in activeMatches)
        {
            if (seenIds.Add(match.TransportId))
            {
                uniqueMatches.Add(match);
                uniqueIds.Add(match.TransportId);
            }
        }

        var waitlistCandidates = new List<SurvivingOfferWaitlistCandidate>();
        if (waitlistEvaluationUtcNow.HasValue)
        {
            var effectiveWaitlistUtcNow = waitlistEvaluationUtcNow.Value;
            var survivingAcceptedOfferIds = uniqueMatches
                .Where(m => m.Status == ETransportStatus.Accepted
                            && (deletedOfferIds == null || !deletedOfferIds.Contains(m.TransportOfferId)))
                .Select(m => m.TransportOfferId)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();

            foreach (var offerId in survivingAcceptedOfferIds)
            {
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(offerId, cancellationToken);
                if (offer == null || !offer.IsAd || offer.IsDeleted || offer.StartAt <= effectiveWaitlistUtcNow)
                {
                    continue;
                }

                await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, cancellationToken);
                if (offer.IsDeleted || !offer.IsAd || offer.StartAt <= effectiveWaitlistUtcNow)
                {
                    continue;
                }

                var routeData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(offer.Id, cancellationToken);
                var stops = routeData?.Stops ?? [];
                var acceptedBefore = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                    offer.Id,
                    cancellationToken);
                var previousLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    offer.AvailableSeatCount,
                    stops,
                    acceptedBefore);

                waitlistCandidates.Add(new SurvivingOfferWaitlistCandidate(
                    offer,
                    routeData?.StartLocation.City ?? string.Empty,
                    routeData?.DestinationLocation.City ?? string.Empty,
                    stops,
                    previousLegRemainingSeats));
            }
        }

        IReadOnlySet<Guid> cancelledIds;
        var lateIds = Array.Empty<Guid>();
        if (cancelledByUserId.HasValue && cancelledAtUtc.HasValue)
        {
            var effectiveCancelledAt = cancelledAtUtc.Value;
            lateIds = uniqueMatches
                .Where(m => m.Status == ETransportStatus.Accepted
                            && m.StartAt != default
                            && (DateTime.SpecifyKind(m.StartAt, DateTimeKind.Utc) - effectiveCancelledAt) < TimeSpan.FromHours(24))
                .Select(m => m.TransportId)
                .ToArray();

            cancelledIds = await _unitOfWork.Transports.CancelMatchesAsync(
                uniqueIds,
                [ETransportStatus.Submitted, ETransportStatus.Accepted],
                safeReason,
                cancelledByUserId,
                effectiveCancelledAt,
                lateIds,
                cancellationToken);
        }
        else
        {
            cancelledIds = await _unitOfWork.Transports.CancelMatchesAsync(
                uniqueIds,
                [ETransportStatus.Submitted, ETransportStatus.Accepted],
                safeReason,
                cancellationToken);
        }
        if (cancelledIds.Count == 0)
        {
            return MatchCascadeResult.Empty;
        }

        var cancelledIdList = uniqueIds.Where(cancelledIds.Contains).ToArray();
        var notifications = new List<NotificationRecipientPayload>(cancelledIdList.Length);
        var realtimeEvents = new List<(Guid, Guid, MatchStatusChangedEvent)>(cancelledIdList.Length);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var match in uniqueMatches)
        {
            if (!cancelledIds.Contains(match.TransportId))
            {
                continue;
            }

            var counterpart = match.Passenger.UserId == actingUserId
                ? match.Driver
                : match.Passenger;

            if (!counterpart.IsDeleted)
            {
                notifications.Add(BuildCascadeCancelledPayload(
                    counterpart,
                    match.OriginCity,
                    match.DestinationCity,
                    notificationBodyReason,
                    resolveLinkUrl(match),
                    match.TransportId,
                    customNotificationReason));
            }

            realtimeEvents.Add((
                match.Passenger.UserId,
                match.Driver.UserId,
                new MatchStatusChangedEvent(
                    match.TransportId,
                    match.TransportNeedId,
                    match.TransportOfferId,
                    nameof(ETransportStatus.Cancelled),
                    now)));
        }

        await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
            cancelledIdList,
            now + TripShareService.PostTerminalGracePeriod,
            cancellationToken);

        var cancelledAcceptedOfferIds = uniqueMatches
            .Where(m => cancelledIds.Contains(m.TransportId) && m.Status == ETransportStatus.Accepted)
            .Select(m => m.TransportOfferId)
            .Distinct()
            .ToArray();
        if (cancelledAcceptedOfferIds.Length > 0)
        {
            await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                cancelledAcceptedOfferIds,
                now,
                cancellationToken);
        }

        List<WaitlistDispatchBatch>? waitlistBatches = null;
        if (waitlistEvaluationUtcNow.HasValue && waitlistCandidates.Count > 0 && cancelledAcceptedOfferIds.Length > 0)
        {
            var effectiveWaitlistUtcNow = waitlistEvaluationUtcNow.Value;
            var cancelledAcceptedOfferIdSet = cancelledAcceptedOfferIds.ToHashSet();
            foreach (var candidate in waitlistCandidates)
            {
                if (!cancelledAcceptedOfferIdSet.Contains(candidate.Offer.Id))
                {
                    continue;
                }

                var acceptedAfter = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                    candidate.Offer.Id,
                    cancellationToken);
                var currentLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    candidate.Offer.AvailableSeatCount,
                    candidate.Stops,
                    acceptedAfter);
                if (!OfferWaitlistNotificationHelper.HasAnyLegSeatIncrease(
                        candidate.PreviousLegRemainingSeats,
                        currentLegRemainingSeats))
                {
                    continue;
                }

                var batch = await OfferWaitlistNotificationHelper.ClaimWaitlistBatchAsync(
                    _unitOfWork,
                    candidate.Offer,
                    candidate.OriginCity,
                    candidate.DestinationCity,
                    candidate.Stops,
                    currentLegRemainingSeats,
                    effectiveWaitlistUtcNow,
                    cancellationToken);
                if (batch != null)
                {
                    waitlistBatches ??= [];
                    waitlistBatches.Add(batch);
                }
            }
        }

        MatchCooldownNotification? cooldownNotification = null;
        if (cancelledByUserId.HasValue && cancelledAtUtc.HasValue)
        {
            var lateCancelledIds = lateIds.Where(cancelledIds.Contains).ToArray();
            if (lateCancelledIds.Length > 0)
            {
                var effectiveCancelledAt = cancelledAtUtc.Value;
                await _unitOfWork.Users.LockUsersForUpdateAsync([cancelledByUserId.Value], cancellationToken);
                var lateCancelCount = await _unitOfWork.Transports.GetLateCancellationCountInWindowAsync(
                    cancelledByUserId.Value,
                    effectiveCancelledAt - NoShowPolicyHelper.RollingWindow,
                    cancellationToken);
                if (lateCancelCount >= NoShowPolicyHelper.LateCancellationCooldownThreshold)
                {
                    var cooldownWarningTemplate = await NoShowPolicyHelper.ApplyCooldownAsync(
                        _unitOfWork.Users,
                        cancelledByUserId.Value,
                        effectiveCancelledAt,
                        NotificationContentKey.LateCancellationCooldownWarning,
                        cancellationToken);
                    if (cooldownWarningTemplate != null)
                    {
                        cooldownNotification = new MatchCooldownNotification(
                            cancelledByUserId.Value,
                            cooldownWarningTemplate,
                            "/profile",
                            lateCancelledIds[0]);
                    }
                }
            }
        }

        return new MatchCascadeResult(notifications, realtimeEvents, cooldownNotification, waitlistBatches);
    }

    public async Task DispatchCancellationNotificationsAsync(
        MatchCascadeResult cascade,
        CancellationToken cancellationToken = default)
    {
        if (cascade.Notifications.Count > 0)
        {
            await _postCommitDispatcher.NotifyManyTemplatedSafelyAsync(
                ENotificationType.MatchCancelled,
                cascade.Notifications,
                _logger,
                cancellationToken: cancellationToken);
        }

        if (cascade.CooldownNotification is { } cooldown)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                cooldown.RecipientUserId,
                ENotificationType.RideUpdated,
                cooldown.Template,
                cooldown.LinkUrl,
                cooldown.RelatedTransportId,
                _logger,
                cancellationToken: cancellationToken);
        }

        foreach (var (passengerUserId, driverUserId, evt) in cascade.RealtimeEvents)
        {
            await _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
                [passengerUserId, driverUserId],
                evt,
                _logger,
                cancellationToken);
        }

        if (cascade.WaitlistBatches is { Count: > 0 })
        {
            foreach (var waitlistBatch in cascade.WaitlistBatches)
            {
                await OfferWaitlistNotificationHelper.DispatchWaitlistNotificationsSafelyAsync(
                    _notificationService,
                    _logger,
                    waitlistBatch);
            }
        }
    }

    public async Task NotifyMaterialRideUpdateAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string linkUrl,
        string routeLabel,
        string changedFieldsSummary,
        CancellationToken cancellationToken = default)
    {
        if (activeMatches.Count == 0)
        {
            return;
        }

        var payloads = new List<NotificationRecipientPayload>(activeMatches.Count);
        var seenIds = new HashSet<Guid>();

        foreach (var match in activeMatches)
        {
            if (!seenIds.Add(match.TransportId))
            {
                continue;
            }

            var counterpart = match.Passenger.UserId == ownerUserId
                ? match.Driver
                : match.Passenger;

            if (counterpart.IsDeleted)
            {
                continue;
            }

            var templateParams = new Dictionary<string, string>
            {
                ["changedFields"] = changedFieldsSummary
            };
            if (!string.IsNullOrWhiteSpace(match.OriginCity) && !string.IsNullOrWhiteSpace(match.DestinationCity))
            {
                templateParams["originCity"] = match.OriginCity.Trim();
                templateParams["destinationCity"] = match.DestinationCity.Trim();
            }

            var template = new NotificationTemplate(NotificationContentKey.RideDetailsUpdated, templateParams);
            var rendered = NotificationLocalizer.Render(template, SupportedLocales.DefaultLocale);

            payloads.Add(new NotificationRecipientPayload(
                counterpart.UserId,
                counterpart.Email,
                counterpart.FullName,
                rendered.Title,
                rendered.Body,
                linkUrl,
                match.TransportId,
                Template: template));
        }

        if (payloads.Count > 0)
        {
            await _postCommitDispatcher.NotifyManyTemplatedSafelyAsync(
                ENotificationType.RideUpdated,
                payloads,
                _logger,
                cancellationToken: cancellationToken);
        }
    }

    private static NotificationRecipientPayload BuildCascadeCancelledPayload(
        ActiveMatchParticipantInfo counterpart,
        string? originCity,
        string? destinationCity,
        string notificationBodyReason,
        string linkUrl,
        Guid transportId,
        string? customNotificationReason = null)
    {
        var templateParams = new Dictionary<string, string>
        {
            ["reason"] = notificationBodyReason
        };
        if (!string.IsNullOrWhiteSpace(originCity) && !string.IsNullOrWhiteSpace(destinationCity))
        {
            templateParams["originCity"] = originCity.Trim();
            templateParams["destinationCity"] = destinationCity.Trim();
        }

        var reasonKey = ResolveCascadeReasonKey(notificationBodyReason);
        if (reasonKey != null)
        {
            templateParams["reasonKey"] = reasonKey;
        }

        if (!string.IsNullOrWhiteSpace(customNotificationReason))
        {
            templateParams["ownerReason"] = customNotificationReason.Trim();
        }

        var template = new NotificationTemplate(NotificationContentKey.MatchCancelledByCascade, templateParams);
        var rendered = NotificationLocalizer.Render(template, SupportedLocales.DefaultLocale);

        return new NotificationRecipientPayload(
            counterpart.UserId,
            counterpart.Email,
            counterpart.FullName,
            rendered.Title,
            rendered.Body,
            linkUrl,
            transportId,
            Template: template);
    }

    private static string? ResolveCascadeReasonKey(string notificationBodyReason) =>
        notificationBodyReason.Trim() switch
        {
            "the listing was deleted by its owner." => "listingDeletedByOwner",
            "the other participant deleted their account." => "accountDeletedByParticipant",
            "the listing was removed by moderation." => "listingRemovedByModeration",
            "the other participant's account was suspended." => "accountLockedByModeration",
            _ => null
        };
}