using System.Globalization;
using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Helpers;

public sealed record WaitlistDispatchBatch(
    Guid OfferId,
    string OriginCity,
    string DestinationCity,
    DateTime StartAtUtc,
    IReadOnlyList<WaitlistNotificationRecipient> Recipients);

public static class OfferWaitlistNotificationHelper
{
    public static int ComputeOfferRemainingSeats(
        int availableSeatCount,
        IReadOnlyList<RouteStopInfo> orderedStops,
        IReadOnlyList<BookedSegmentInfo> acceptedSegments)
    {
        var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
            availableSeatCount,
            orderedStops,
            acceptedSegments);

        return legRemaining.Length > 0 ? legRemaining.Min() : Math.Max(0, availableSeatCount);
    }

    public static bool HasAnyLegSeatIncrease(
        int[] previousLegRemainingSeats,
        int[] currentLegRemainingSeats)
    {
        if (currentLegRemainingSeats.Length == 0)
        {
            return false;
        }

        if (previousLegRemainingSeats.Length != currentLegRemainingSeats.Length)
        {
            return currentLegRemainingSeats.Any(seats => seats > 0);
        }

        for (var i = 0; i < currentLegRemainingSeats.Length; i++)
        {
            if (currentLegRemainingSeats[i] > previousLegRemainingSeats[i])
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<WaitlistDispatchBatch?> ClaimWaitlistBatchAsync(
        IUnitOfWork unitOfWork,
        TransportOffer offer,
        string originCity,
        string destinationCity,
        IReadOnlyList<RouteStopInfo> orderedStops,
        int[] currentLegRemainingSeats,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (!offer.IsAd
            || offer.IsDeleted
            || offer.StartAt <= utcNow
            || currentLegRemainingSeats.Length == 0
            || currentLegRemainingSeats.Max() <= 0)
        {
            return null;
        }

        var recipients = await unitOfWork.OfferWaitlists.ClaimEligibleEntriesForNotificationAsync(
            offer.Id,
            offer.UserId,
            orderedStops,
            currentLegRemainingSeats,
            utcNow,
            cancellationToken);

        if (recipients.Count == 0)
        {
            return null;
        }

        return new WaitlistDispatchBatch(
            offer.Id,
            originCity.Trim(),
            destinationCity.Trim(),
            DateTime.SpecifyKind(offer.StartAt, DateTimeKind.Utc),
            recipients);
    }

    public static async Task DispatchWaitlistNotificationsSafelyAsync(
        INotificationService? notificationService,
        ILogger logger,
        WaitlistDispatchBatch? batch)
    {
        if (notificationService == null || batch == null || batch.Recipients.Count == 0)
        {
            return;
        }

        var startAtIso = batch.StartAtUtc.ToString("O", CultureInfo.InvariantCulture);
        var linkUrl = $"/transportoffers/{batch.OfferId}";
        var payloads = new List<NotificationRecipientPayload>(batch.Recipients.Count);
        foreach (var recipient in batch.Recipients)
        {
            var template = new NotificationTemplate(
                NotificationContentKey.WaitlistSeatOpened,
                new Dictionary<string, string>
                {
                    ["originCity"] = batch.OriginCity,
                    ["destinationCity"] = batch.DestinationCity,
                    ["startAtUtc"] = startAtIso,
                    ["remainingSeats"] = recipient.RemainingSeats.ToString(CultureInfo.InvariantCulture)
                });
            var rendered = NotificationLocalizer.Render(template, recipient.PreferredLocale);
            payloads.Add(new NotificationRecipientPayload(
                recipient.UserId,
                recipient.Email,
                recipient.FullName,
                rendered.Title,
                rendered.Body,
                linkUrl,
                Template: template,
                PreferredLocale: recipient.PreferredLocale));
        }

        try
        {
            await notificationService.NotifyManyTemplatedAsync(
                ENotificationType.AlertMatched,
                payloads,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to dispatch waitlist notifications for transport offer {TransportOfferId}.",
                batch.OfferId);
        }
    }
}