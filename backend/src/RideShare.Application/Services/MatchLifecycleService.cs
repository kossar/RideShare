using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class MatchLifecycleService : IMatchLifecycleService
{
    private const int MaxCancellationReasonLength = 300;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly ILogger<MatchLifecycleService> _logger;

    public MatchLifecycleService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<MatchLifecycleService>? logger = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _logger = logger ?? NullLogger<MatchLifecycleService>.Instance;
    }

    public async Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string cancellationReason,
        string notificationBodyReason,
        CancellationToken cancellationToken = default)
    {
        if (activeMatches.Count == 0)
        {
            return MatchCascadeResult.Empty;
        }

        var safeReason = Truncate(cancellationReason.Trim(), MaxCancellationReasonLength);
        var uniqueIds = new List<Guid>(activeMatches.Count);
        var notifications = new List<NotificationRecipientPayload>(activeMatches.Count);
        var realtimeEvents = new List<(Guid, Guid, MatchStatusChangedEvent)>(activeMatches.Count);
        var seenIds = new HashSet<Guid>();
        var now = DateTime.UtcNow;

        foreach (var match in activeMatches)
        {
            if (!seenIds.Add(match.TransportId))
            {
                continue;
            }

            uniqueIds.Add(match.TransportId);
            var counterpart = match.Passenger.UserId == ownerUserId
                ? match.Driver
                : match.Passenger;

            if (!counterpart.IsDeleted)
            {
                var routeLabel = BuildRouteLabel(match.OriginCity, match.DestinationCity);
                notifications.Add(new NotificationRecipientPayload(
                    counterpart.UserId,
                    counterpart.Email,
                    counterpart.FullName,
                    "Ride match cancelled",
                    $"Your ride match ({routeLabel}) was cancelled because {notificationBodyReason}",
                    "/my-schedule",
                    match.TransportId));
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

        await _unitOfWork.Transports.CancelMatchesAsync(uniqueIds, safeReason, cancellationToken);
        return new MatchCascadeResult(notifications, realtimeEvents);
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
        var upcomingMatches = await _unitOfWork.Transports.GetUpcomingActiveMatchInfosForUserAsync(userId, utcNow, cancellationToken);

        var deletedOfferIds = futureOffers.Select(o => o.Id).ToHashSet();
        var deletedNeedIds = futureNeeds.Select(n => n.Id).ToHashSet();

        var matchesOnFutureOffers = deletedOfferIds.Count > 0
            ? await _unitOfWork.Transports.GetActiveMatchInfosForOffersAsync(deletedOfferIds, cancellationToken)
            : [];
        var matchesOnFutureNeeds = deletedNeedIds.Count > 0
            ? await _unitOfWork.Transports.GetActiveMatchInfosForNeedsAsync(deletedNeedIds, cancellationToken)
            : [];

        if (futureOffers.Count > 0)
        {
            _unitOfWork.TransportOffers.RemoveRange(futureOffers);
        }

        if (futureNeeds.Count > 0)
        {
            _unitOfWork.TransportNeeds.RemoveRange(futureNeeds);
        }

        var allMatches = upcomingMatches
            .Concat(matchesOnFutureOffers)
            .Concat(matchesOnFutureNeeds)
            .ToList();

        if (allMatches.Count == 0)
        {
            return MatchCascadeResult.Empty;
        }

        var safeReason = Truncate(cancellationReason.Trim(), MaxCancellationReasonLength);
        var uniqueIds = new List<Guid>(allMatches.Count);
        var notifications = new List<NotificationRecipientPayload>(allMatches.Count);
        var realtimeEvents = new List<(Guid, Guid, MatchStatusChangedEvent)>(allMatches.Count);
        var seenIds = new HashSet<Guid>();
        var now = DateTime.UtcNow;

        foreach (var match in allMatches)
        {
            if (!seenIds.Add(match.TransportId))
            {
                continue;
            }

            uniqueIds.Add(match.TransportId);
            var counterpart = match.Passenger.UserId == userId
                ? match.Driver
                : match.Passenger;

            if (!counterpart.IsDeleted)
            {
                var routeLabel = BuildRouteLabel(match.OriginCity, match.DestinationCity);
                var targetAdDeleted =
                    (!match.IsNeedAd && deletedOfferIds.Contains(match.TransportOfferId))
                    || (match.IsNeedAd && deletedNeedIds.Contains(match.TransportNeedId));
                var linkUrl = targetAdDeleted
                    ? "/my-schedule"
                    : match.IsNeedAd
                        ? $"/transportneeds/{match.TransportNeedId}"
                        : $"/transportoffers/{match.TransportOfferId}";

                notifications.Add(new NotificationRecipientPayload(
                    counterpart.UserId,
                    counterpart.Email,
                    counterpart.FullName,
                    "Ride match cancelled",
                    $"Your ride match ({routeLabel}) was cancelled because {notificationBodyReason}",
                    linkUrl,
                    match.TransportId));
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

        await _unitOfWork.Transports.CancelMatchesAsync(uniqueIds, safeReason, cancellationToken);
        return new MatchCascadeResult(notifications, realtimeEvents);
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

            payloads.Add(new NotificationRecipientPayload(
                counterpart.UserId,
                counterpart.Email,
                counterpart.FullName,
                $"Ride details updated: {routeLabel}",
                $"The listing owner updated {changedFieldsSummary} for {routeLabel}. Please review the ride details.",
                linkUrl,
                match.TransportId));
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
            await _notificationService.NotifyManyAsync(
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

    private static string BuildRouteLabel(string? origin, string? destination)
    {
        if (!string.IsNullOrWhiteSpace(origin) && !string.IsNullOrWhiteSpace(destination))
        {
            return $"{origin.Trim()} → {destination.Trim()}";
        }

        return "upcoming ride";
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}