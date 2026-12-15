using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

internal static class ReviewReminderHelper
{
    public static readonly TimeSpan ClaimLeaseDuration = TimeSpan.FromMinutes(2);

    public static async Task<bool> SendAndFinalizeClaimedReviewRemindersAsync(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger logger,
        DueRideCompletionInfo ride,
        DateTime processedAtUtc,
        CancellationToken cancellationToken)
    {
        bool remindersHandled;
        try
        {
            remindersHandled = ride.PassengerUserId == ride.DriverUserId
                || await SendReviewRemindersSafelyAsync(
                    unitOfWork,
                    notificationService,
                    logger,
                    ride,
                    cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            unitOfWork.ClearChangeTracker();
            await ReleaseReviewRemindersClaimSafelyAsync(unitOfWork, logger, ride.TransportId);
            throw;
        }

        if (!remindersHandled)
        {
            await ReleaseReviewRemindersClaimSafelyAsync(unitOfWork, logger, ride.TransportId);
            return false;
        }

        return await MarkReviewRemindersProcessedSafelyAsync(
            unitOfWork,
            logger,
            ride.TransportId,
            processedAtUtc,
            cancellationToken);
    }

    public static async Task<bool> MarkReviewRemindersProcessedSafelyAsync(
        IUnitOfWork unitOfWork,
        ILogger logger,
        Guid transportId,
        DateTime processedAtUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.Transports.MarkReviewRemindersProcessedAsync(
                transportId,
                processedAtUtc,
                cancellationToken);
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
                "Failed to record review reminder completion state for transport {TransportId}.",
                transportId);
            return false;
        }
    }

    public static async Task ReleaseReviewRemindersClaimSafelyAsync(
        IUnitOfWork unitOfWork,
        ILogger logger,
        Guid transportId)
    {
        try
        {
            await unitOfWork.Transports.ReleaseReviewRemindersClaimAsync(
                transportId,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            unitOfWork.ClearChangeTracker();
            logger.LogWarning(
                ex,
                "Failed to release review reminder claim for transport {TransportId}.",
                transportId);
        }
    }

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