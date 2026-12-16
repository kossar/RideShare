using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class MatchLifecycleService : IMatchLifecycleService
{
    private const int MaxCancellationReasonLength = 300;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<MatchLifecycleService> _logger;

    public MatchLifecycleService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<MatchLifecycleService>? logger = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _logger = logger ?? NullLogger<MatchLifecycleService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
            : Truncate(customCancellationReason.Trim(), MaxCancellationReasonLength);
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

        var upcomingMatches = await _unitOfWork.Transports.GetUpcomingActiveMatchInfosForUserAsync(userId, utcNow, cancellationToken);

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

        var allMatches = upcomingMatches
            .Concat(matchesOnFutureOffers)
            .Concat(matchesOnFutureNeeds)
            .ToList();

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
        CancellationToken cancellationToken)
    {
        if (activeMatches.Count == 0)
        {
            return MatchCascadeResult.Empty;
        }

        var safeReason = Truncate(cancellationReason.Trim(), MaxCancellationReasonLength);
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

        return new MatchCascadeResult(notifications, realtimeEvents, cooldownNotification);
    }

    public async Task DispatchCancellationNotificationsAsync(
        MatchCascadeResult cascade,
        CancellationToken cancellationToken = default)
    {
        if (cascade.Notifications.Count > 0)
        {
            await NotifyManySafelyAsync(
                ENotificationType.MatchCancelled,
                cascade.Notifications,
                cancellationToken);
        }

        if (cascade.CooldownNotification is { } cooldown)
        {
            await NotifyTemplatedSafelyAsync(
                cooldown.RecipientUserId,
                ENotificationType.RideUpdated,
                cooldown.Template,
                cooldown.LinkUrl,
                cooldown.RelatedTransportId,
                cancellationToken);
        }

        foreach (var (passengerUserId, driverUserId, evt) in cascade.RealtimeEvents)
        {
            try
            {
                await _realtimeNotifier.NotifyMatchStatusChangedAsync(
                    [passengerUserId, driverUserId],
                    evt,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to broadcast cancellation status change for transport {TransportId}.",
                    evt.TransportId);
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
            await NotifyManySafelyAsync(
                ENotificationType.RideUpdated,
                payloads,
                cancellationToken);
        }
    }

    private async Task NotifyManySafelyAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> payloads,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.NotifyManyTemplatedAsync(
                type,
                payloads,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to dispatch {NotificationType} notifications for {RecipientCount} recipient(s).",
                type,
                payloads.Count);
        }
    }

    private async Task NotifyTemplatedSafelyAsync(
        Guid recipientUserId,
        ENotificationType type,
        NotificationTemplate template,
        string? linkUrl,
        Guid? relatedTransportId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.NotifyTemplatedAsync(
                recipientUserId,
                type,
                template,
                linkUrl,
                relatedTransportId,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to dispatch {NotificationType} notification for transport {TransportId} to user {RecipientUserId}.",
                type,
                relatedTransportId,
                recipientUserId);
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

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}