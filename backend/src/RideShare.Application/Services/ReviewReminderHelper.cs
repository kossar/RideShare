using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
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

            var linkUrl = $"/my-schedule?reviewTransportId={ride.TransportId}";
            var recipients = new List<NotificationRecipientPayload>(2);

            if (!ride.PassengerIsDeleted
                && !alreadyNotified.Contains(ride.PassengerUserId)
                && !alreadyReviewed.Contains(ride.PassengerUserId))
            {
                recipients.Add(BuildRecipient(
                    ride.PassengerUserId,
                    ride.PassengerEmail,
                    ride.PassengerFullName,
                    ride.OriginCity,
                    ride.DestinationCity,
                    ride.DriverFullName,
                    linkUrl,
                    ride.TransportId));
            }

            if (!ride.DriverIsDeleted
                && !alreadyNotified.Contains(ride.DriverUserId)
                && !alreadyReviewed.Contains(ride.DriverUserId))
            {
                recipients.Add(BuildRecipient(
                    ride.DriverUserId,
                    ride.DriverEmail,
                    ride.DriverFullName,
                    ride.OriginCity,
                    ride.DestinationCity,
                    ride.PassengerFullName,
                    linkUrl,
                    ride.TransportId));
            }

            if (recipients.Count > 0)
            {
                await notificationService.NotifyManyTemplatedAsync(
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

    private static NotificationRecipientPayload BuildRecipient(
        Guid userId,
        string? email,
        string fullName,
        string? originCity,
        string? destinationCity,
        string counterpartName,
        string linkUrl,
        Guid transportId)
    {
        var templateParams = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(originCity) && !string.IsNullOrWhiteSpace(destinationCity))
        {
            templateParams["originCity"] = originCity.Trim();
            templateParams["destinationCity"] = destinationCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(counterpartName))
        {
            templateParams["counterpartName"] = counterpartName.Trim();
        }

        var template = new NotificationTemplate(NotificationContentKey.ReviewReminder, templateParams);
        var rendered = NotificationLocalizer.Render(template, SupportedLocales.DefaultLocale);

        return new NotificationRecipientPayload(
            userId,
            email,
            fullName,
            rendered.Title,
            rendered.Body,
            linkUrl,
            transportId,
            Template: template);
    }
}