using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Helpers;

internal static class RideMatchHelper
{
    public static readonly TimeSpan LinkedOfferDepartureCompatibilityWindow = TimeSpan.FromHours(2);

    public static bool AreLinkedDepartureTimesCompatible(DateTime offerStartAtUtc, DateTime needStartAtUtc)
    {
        var diff = (AdFilterParams.ToUtc(offerStartAtUtc) - AdFilterParams.ToUtc(needStartAtUtc)).Duration();
        return diff <= LinkedOfferDepartureCompatibilityWindow;
    }
    public static Guid[] GetOrderedParticipantIds(Guid firstUserId, Guid secondUserId) =>
        firstUserId.CompareTo(secondUserId) <= 0
            ? [firstUserId, secondUserId]
            : [secondUserId, firstUserId];

    public static Guid[] GetOrderedParticipantIds(IEnumerable<Guid> userIds) =>
        userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

    public static async Task<ServiceResult?> ValidateRescheduleScheduleConflictsAsync(
        IUnitOfWork unitOfWork,
        Guid ownerUserId,
        IEnumerable<Guid> counterpartUserIds,
        DateTime nextStartAtUtc,
        TimeSpan conflictWindow,
        Guid? excludeOfferId,
        Guid? excludeNeedId,
        Guid? excludeOfferIdForCounterpartDriver,
        string counterpartConflictMessage,
        CancellationToken cancellationToken)
    {
        var orderedCounterparts = counterpartUserIds
            .Where(id => id != Guid.Empty && id != ownerUserId)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        var orderedParticipants = GetOrderedParticipantIds(orderedCounterparts.Prepend(ownerUserId));
        await unitOfWork.Users.LockUsersForUpdateAsync(orderedParticipants, cancellationToken);

        if (await unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                ownerUserId,
                nextStartAtUtc,
                conflictWindow,
                excludeOfferIdForDriver: null,
                excludeOfferId: excludeOfferId,
                excludeNeedId: excludeNeedId,
                cancellationToken: cancellationToken))
        {
            return ServiceResult.Conflict(
                "You already have an accepted ride overlapping this departure time.",
                ApiErrorCode.ScheduleConflict);
        }

        foreach (var counterpartUserId in orderedCounterparts)
        {
            if (await unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                    counterpartUserId,
                    nextStartAtUtc,
                    conflictWindow,
                    excludeOfferIdForDriver: excludeOfferIdForCounterpartDriver,
                    excludeOfferId: excludeOfferId,
                    excludeNeedId: excludeNeedId,
                    cancellationToken: cancellationToken))
            {
                return ServiceResult.Conflict(
                    counterpartConflictMessage,
                    ApiErrorCode.ScheduleConflict);
            }
        }

        return null;
    }

    public static DateTime ResolveStartAt(Transport transport) =>
        transport.TransportOffer!.IsAd
            ? transport.TransportOffer.StartAt
            : transport.TransportNeed!.StartAt;

    public static bool IsMissingOrDeleted(Transport? transport, bool allowDeletedParentAds) =>
        transport == null
        || transport.TransportNeed == null
        || transport.TransportOffer == null
        || transport.IsDeleted
        || (!allowDeletedParentAds
            && (transport.TransportNeed.IsDeleted || transport.TransportOffer.IsDeleted));

    public static Guid ResolveDeciderUserId(Transport transport) =>
        transport.UserId == transport.TransportOffer!.UserId
            ? transport.TransportNeed!.UserId
            : transport.TransportOffer.UserId;

    public static string ResolveTargetAdLink(Transport transport) =>
        transport.TransportNeed!.IsAd
            ? $"/transportneeds/{transport.TransportNeedId}"
            : $"/transportoffers/{transport.TransportOfferId}";

    public static async Task<(int SegmentRemaining, decimal SegmentUnitPrice)> EvaluatePersistedOfferSegmentAsync(
        IUnitOfWork unitOfWork,
        TransportOffer offer,
        Guid? pickupStopId,
        Guid? dropoffStopId,
        CancellationToken cancellationToken,
        Guid? excludeTransportId = null)
    {
        var routeData = await unitOfWork.TransportOffers.GetRouteDataForBookingAsync(offer.Id, cancellationToken);
        var stops = routeData?.Stops ?? [];
        var (boardIndex, alightIndex) = MultiStopRouteHelper.ResolvePersistedSegmentBounds(
            stops,
            pickupStopId,
            dropoffStopId);
        var acceptedSegments = excludeTransportId.HasValue
            ? await unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                offer.Id,
                excludeTransportId,
                cancellationToken)
            : await unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(offer.Id, cancellationToken);
        var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
            offer.AvailableSeatCount,
            stops,
            acceptedSegments);
        var segmentRemaining = MultiStopRouteHelper.GetSegmentRemainingSeats(legRemaining, boardIndex, alightIndex);

        var startEndpoint = routeData?.StartLocation ?? new RouteEndpointInfo(string.Empty, null, null, null);
        var destEndpoint = routeData?.DestinationLocation ?? new RouteEndpointInfo(string.Empty, null, null, null);
        var segmentUnitPrice = MultiStopRouteHelper.ComputeSegmentPrice(
            offer.Price,
            startEndpoint,
            stops,
            destEndpoint,
            boardIndex,
            alightIndex);

        return (segmentRemaining, segmentUnitPrice);
    }
}