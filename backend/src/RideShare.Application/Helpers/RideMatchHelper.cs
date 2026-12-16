using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Helpers;

internal static class RideMatchHelper
{
    public static Guid[] GetOrderedParticipantIds(Guid firstUserId, Guid secondUserId) =>
        firstUserId.CompareTo(secondUserId) <= 0
            ? [firstUserId, secondUserId]
            : [secondUserId, firstUserId];

    public static DateTime ResolveStartAt(Transport transport) =>
        transport.TransportNeed!.IsAd
            ? transport.TransportNeed.StartAt
            : transport.TransportOffer!.StartAt;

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