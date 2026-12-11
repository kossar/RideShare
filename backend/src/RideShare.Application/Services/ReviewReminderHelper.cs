using Microsoft.Extensions.Logging;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

internal static class ReviewReminderHelper
{
    public static async Task<bool> SendReviewRemindersSafelyAsync(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger logger,
        DueRideCompletionInfo ride,
        CancellationToken cancellationToken)
    {
        try
        {
            var alreadyNotified = await unitOfWork.Notifications.GetNotifiedUserIdsForTransportAsync(
                ride.TransportId,
                ride.PassengerUserId,
                ride.DriverUserId,
                ENotificationType.ReviewReminder,
                cancellationToken);

            var alreadyReviewed = await unitOfWork.Reviews.GetReviewerIdsForTransportAsync(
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
                await notificationService.NotifyManyAsync(
                    ENotificationType.ReviewReminder,
                    recipients,
                    cancellationToken);
            }

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            unitOfWork.ClearChangeTracker();
            logger.LogWarning(
                ex,
                "Failed to enqueue review reminder notifications for completed transport {TransportId}.",
                ride.TransportId);
            return false;
        }
    }

    private static string BuildReminderBody(string routeLabel, string counterpartName)
    {
        return string.IsNullOrWhiteSpace(counterpartName)
            ? $"Your ride ({routeLabel}) is complete. Leave a rating and review to help the community."
            : $"Your ride ({routeLabel}) with {counterpartName.Trim()} is complete. Leave a rating and review to help the community.";
    }
}