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

                await SendReviewRemindersSafelyAsync(ride, cancellationToken);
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

    private async Task SendReviewRemindersSafelyAsync(
        DueRideCompletionInfo ride,
        CancellationToken cancellationToken)
    {
        try
        {
            var alreadyNotified = await _unitOfWork.Notifications.GetNotifiedUserIdsForTransportAsync(
                ride.TransportId,
                ride.PassengerUserId,
                ride.DriverUserId,
                ENotificationType.ReviewReminder,
                cancellationToken);

            var alreadyReviewed = await _unitOfWork.Reviews.GetReviewerIdsForTransportAsync(
                ride.TransportId,
                cancellationToken);

            var hasRoute = !string.IsNullOrWhiteSpace(ride.OriginCity)
                           && !string.IsNullOrWhiteSpace(ride.DestinationCity);
            var routeLabel = hasRoute
                ? $"{ride.OriginCity.Trim()} → {ride.DestinationCity.Trim()}"
                : "your recent ride";
            var title = $"Rate your ride: {routeLabel}";
            var linkUrl = $"/my-schedule?reviewTransportId={ride.TransportId}";

            var recipients = new List<NotificationRecipientPayload>(2);

            if (!ride.PassengerIsDeleted
                && !alreadyNotified.Contains(ride.PassengerUserId)
                && !alreadyReviewed.Contains(ride.PassengerUserId))
            {
                recipients.Add(new NotificationRecipientPayload(
                    ride.PassengerUserId,
                    ride.PassengerEmail,
                    ride.PassengerFullName,
                    title,
                    BuildReminderBody(routeLabel, ride.DriverFullName),
                    linkUrl,
                    ride.TransportId));
            }

            if (!ride.DriverIsDeleted
                && !alreadyNotified.Contains(ride.DriverUserId)
                && !alreadyReviewed.Contains(ride.DriverUserId))
            {
                recipients.Add(new NotificationRecipientPayload(
                    ride.DriverUserId,
                    ride.DriverEmail,
                    ride.DriverFullName,
                    title,
                    BuildReminderBody(routeLabel, ride.PassengerFullName),
                    linkUrl,
                    ride.TransportId));
            }

            if (recipients.Count > 0)
            {
                await _notificationService.NotifyManyAsync(
                    ENotificationType.ReviewReminder,
                    recipients,
                    cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to enqueue review reminder notifications for completed transport {TransportId}.",
                ride.TransportId);
        }
    }

    private static string BuildReminderBody(string routeLabel, string counterpartName)
    {
        return string.IsNullOrWhiteSpace(counterpartName)
            ? $"Your ride ({routeLabel}) is complete. Leave a rating and review to help the community."
            : $"Your ride ({routeLabel}) with {counterpartName.Trim()} is complete. Leave a rating and review to help the community.";
    }
}