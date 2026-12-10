using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

/// <summary>
/// Completes past accepted rides after a configurable grace period and notifies both participants to review.
/// </summary>
public class RideCompletionService : IRideCompletionService
{
    private const int DefaultBatchSize = 100;
    private const int MaxBatchSize = 500;
    private const int MaxBatchesPerSweep = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly ILogger<RideCompletionService> _logger;
    private readonly IRealtimeNotifier _realtimeNotifier;

    public RideCompletionService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger<RideCompletionService> logger,
        IRealtimeNotifier? realtimeNotifier = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
    }

    public async Task<int> CompleteDueRidesAsync(
        TimeSpan gracePeriod,
        int batchSize = DefaultBatchSize,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = utcNow ?? DateTime.UtcNow;
        var effectiveGrace = gracePeriod < TimeSpan.Zero ? TimeSpan.Zero : gracePeriod;
        var effectiveBatchSize = batchSize <= 0 ? DefaultBatchSize : Math.Min(batchSize, MaxBatchSize);
        var cutoffUtc = nowUtc - effectiveGrace;

        var totalCompleted = await CompleteDueAcceptedRidesAsync(
            cutoffUtc,
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        var totalExpired = await ExpireOverdueSubmittedMatchesAsync(
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        return totalCompleted + totalExpired;
    }

    private async Task<int> CompleteDueAcceptedRidesAsync(
        DateTime cutoffUtc,
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var totalCompleted = 0;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var dueRides = await _unitOfWork.Transports.GetDueForCompletionAsync(
                cutoffUtc,
                effectiveBatchSize,
                cancellationToken);

            if (dueRides.Count == 0)
            {
                break;
            }

            var transitionedInBatch = 0;
            foreach (var ride in dueRides)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var transitioned = await _unitOfWork.Transports.TryMarkAsCompletedAsync(
                    ride.TransportId,
                    nowUtc,
                    cancellationToken);

                if (!transitioned)
                {
                    continue;
                }

                transitionedInBatch++;
                totalCompleted++;

                await _realtimeNotifier.NotifyMatchStatusChangedAsync(
                    [ride.PassengerUserId, ride.DriverUserId],
                    new MatchStatusChangedEvent(
                        ride.TransportId,
                        ride.TransportNeedId,
                        ride.TransportOfferId,
                        ETransportStatus.Completed.ToString(),
                        nowUtc),
                    cancellationToken);

                if (ride.PassengerUserId == ride.DriverUserId)
                {
                    continue;
                }

                await ReviewReminderHelper.SendReviewRemindersSafelyAsync(
                    _unitOfWork,
                    _notificationService,
                    _logger,
                    ride,
                    cancellationToken);
            }

            if (dueRides.Count < effectiveBatchSize || transitionedInBatch == 0)
            {
                break;
            }
        }

        if (totalCompleted > 0)
        {
            _logger.LogInformation(
                "Automatically completed {CompletedCount} overdue accepted ride(s) with cutoff {CutoffUtc}.",
                totalCompleted,
                cutoffUtc);
        }

        return totalCompleted;
    }

    private async Task<int> ExpireOverdueSubmittedMatchesAsync(
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var totalExpired = 0;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var overdueMatches = await _unitOfWork.Transports.GetOverdueSubmittedAsync(
                nowUtc,
                effectiveBatchSize,
                cancellationToken);

            if (overdueMatches.Count == 0)
            {
                break;
            }

            var transitionedInBatch = 0;
            foreach (var match in overdueMatches)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var transitioned = await _unitOfWork.Transports.TryMarkAsExpiredAsync(
                    match.TransportId,
                    nowUtc,
                    cancellationToken);

                if (!transitioned)
                {
                    continue;
                }

                transitionedInBatch++;
                totalExpired++;

                await _realtimeNotifier.NotifyMatchStatusChangedAsync(
                    [match.NeedUserId, match.OfferUserId],
                    new MatchStatusChangedEvent(
                        match.TransportId,
                        match.TransportNeedId,
                        match.TransportOfferId,
                        ETransportStatus.Expired.ToString(),
                        nowUtc),
                    cancellationToken);

                await SendExpirationNotificationSafelyAsync(match, cancellationToken);
            }

            if (overdueMatches.Count < effectiveBatchSize || transitionedInBatch == 0)
            {
                break;
            }
        }

        if (totalExpired > 0)
        {
            _logger.LogInformation(
                "Automatically expired {ExpiredCount} overdue submitted match(es) at {UtcNow}.",
                totalExpired,
                nowUtc);
        }

        return totalExpired;
    }

    private async Task SendExpirationNotificationSafelyAsync(
        OverdueSubmittedMatchInfo match,
        CancellationToken cancellationToken)
    {
        if (match.SubmitterIsDeleted)
        {
            return;
        }

        try
        {
            var hasRoute = !string.IsNullOrWhiteSpace(match.OriginCity)
                           && !string.IsNullOrWhiteSpace(match.DestinationCity);
            var routeLabel = hasRoute
                ? $"{match.OriginCity.Trim()} → {match.DestinationCity.Trim()}"
                : "your ride";
            var isDriverOffer = match.SubmitterUserId == match.OfferUserId;
            var title = isDriverOffer
                ? $"Ride offer expired: {routeLabel}"
                : $"Ride request expired: {routeLabel}";
            var body = isDriverOffer
                ? $"Your pending ride offer ({routeLabel}) expired because the departure time passed without confirmation."
                : $"Your pending seat request ({routeLabel}) expired because the departure time passed without confirmation.";

            await _notificationService.NotifyAsync(
                match.SubmitterUserId,
                ENotificationType.RideUpdated,
                title,
                body,
                "/my-schedule",
                match.TransportId,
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
                "Failed to send expiration notification for submitted transport {TransportId}.",
                match.TransportId);
        }
    }
}