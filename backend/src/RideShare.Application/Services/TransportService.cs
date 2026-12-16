using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Services;

public class TransportService : ITransportService
{
    public static readonly TimeSpan NoShowReportingWindow = TimeSpan.FromHours(24);

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly ILogger<TransportService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _scheduleConflictWindow;

    public TransportService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<TransportService>? logger = null,
        TimeProvider? timeProvider = null,
        ScheduleConflictOptions? scheduleConflictOptions = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _logger = logger ?? NullLogger<TransportService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _scheduleConflictWindow = (scheduleConflictOptions ?? new ScheduleConflictOptions()).ResolveDepartureWindow();
    }

    private sealed record SubmissionCommitInfo(
        Guid NotifyRecipientId,
        ENotificationType NotificationType,
        NotificationTemplate Template,
        string NotifyLink,
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        ETransportStatus ResultingStatus = ETransportStatus.Submitted,
        Guid? SecondaryNotifyRecipientId = null,
        NotificationTemplate? SecondaryTemplate = null,
        bool InstantBookFallback = false,
        string? InstantBookFallbackReason = null);

    public async Task<ServiceResult<TransportMatchModel>> OfferForNeedAsync(
        Guid needId,
        OfferForNeedRequest request,
        Guid driverUserId,
        CancellationToken cancellationToken = default)
    {
        if (!await _unitOfWork.Users.IsEmailConfirmedAsync(driverUserId, cancellationToken))
        {
            return ServiceResult.Forbidden<TransportMatchModel>(
                "You must verify your email address before offering a ride.",
                ApiErrorCode.EmailVerificationRequired);
        }

        (ServiceResult<TransportMatchModel>? Failure, SubmissionCommitInfo? CommitInfo) outcome;
        try
        {
            outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var need = await _unitOfWork.TransportNeeds.GetActiveEntityForUpdateAsync(needId, ct);
                if (need == null || !need.IsAd)
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride need listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                await _unitOfWork.TransportNeeds.LockForUpdateAsync(need, ct);

                if (need.IsDeleted
                    || !need.IsAd
                    || !await _unitOfWork.Users.IsActiveAsync(need.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride need listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (need.UserId == driverUserId)
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>("You cannot make an offer on your own ride need."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var cooldownUntil = await _unitOfWork.Users.GetNoShowCooldownUntilAsync(driverUserId, ct);
                if (NoShowPolicyHelper.IsCooldownActive(cooldownUntil, utcNow))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(
                            NoShowPolicyHelper.FormatCooldownRestrictionMessage(cooldownUntil!.Value),
                            ApiErrorCode.NoShowCooldown),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(need.UserId, driverUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot submit an offer because this user has blocked you."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(driverUserId, need.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot submit an offer to a user you have blocked."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (need.StartAt <= _timeProvider.GetUtcNow().UtcDateTime)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot make an offer on a ride need that has already departed."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (request.AvailableSeatCount < need.PersonCount)
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>(
                            $"Available seat count must be at least {need.PersonCount}."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.Transports.HasAcceptedMatchForNeedAsync(needId, ct))
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("This ride need already has an accepted offer."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.Transports.HasActiveSubmissionForNeedAsync(needId, driverUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("You already have an active offer for this ride need."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                Vehicle? inlineVehicle = null;
                var vehicleId = Guid.Empty;
                if (request.VehicleId.HasValue)
                {
                    var savedVehicle = await AdReferenceHelper.LockActiveVehicleAsync(
                        _unitOfWork,
                        request.VehicleId.Value,
                        driverUserId,
                        ct);
                    if (savedVehicle == null)
                    {
                        return (
                            Failure: ServiceResult.BadRequest<TransportMatchModel>("Selected vehicle was not found."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    vehicleId = savedVehicle.Id;
                }
                else if (request.Vehicle != null)
                {
                    inlineVehicle = new Vehicle
                    {
                        UserId = driverUserId,
                        Make = request.Vehicle.Make?.Trim(),
                        Model = request.Vehicle.Model?.Trim(),
                        Color = string.IsNullOrWhiteSpace(request.Vehicle.Color) ? null : request.Vehicle.Color.Trim(),
                        DefaultSeatCount = request.Vehicle.DefaultSeatCount,
                        Number = request.Vehicle.Number?.Trim() ?? string.Empty,
                        IsSnapshot = request.SaveVehicleToProfile != true
                    };
                }
                else
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>("Either VehicleId or Vehicle details must be provided."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var counterOffer = new TransportOffer
                {
                    UserId = driverUserId,
                    StartLocationId = need.StartLocationId,
                    DestinationLocationId = need.DestinationLocationId,
                    VehicleId = vehicleId,
                    Vehicle = inlineVehicle,
                    AvailableSeatCount = request.AvailableSeatCount,
                    Price = request.Price,
                    IsAd = false,
                    Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                    StartAt = need.StartAt
                };

                var transport = new Transport
                {
                    UserId = driverUserId,
                    TransportNeedId = need.Id,
                    TransportOffer = counterOffer
                };

                _unitOfWork.Transports.Add(transport);
                await _unitOfWork.SaveChangesAsync(ct);

                return (
                    Failure: (ServiceResult<TransportMatchModel>?)null,
                    CommitInfo: new SubmissionCommitInfo(
                        need.UserId,
                        ENotificationType.OfferReceived,
                        new NotificationTemplate(NotificationContentKey.OfferReceived, new Dictionary<string, string>()),
                        $"/transportneeds/{need.Id}",
                        transport.Id,
                        need.Id,
                        counterOffer.Id,
                        need.UserId,
                        driverUserId));
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return ServiceResult.Conflict<TransportMatchModel>("You already have an active offer for this ride need.");
        }

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        return await CompleteSubmissionAsync(outcome.CommitInfo!, driverUserId, cancellationToken);
    }

    public async Task<ServiceResult<TransportMatchModel>> RequestForOfferAsync(
        Guid offerId,
        RequestForOfferRequest request,
        Guid passengerUserId,
        CancellationToken cancellationToken = default)
    {
        if (!await _unitOfWork.Users.IsEmailConfirmedAsync(passengerUserId, cancellationToken))
        {
            return ServiceResult.Forbidden<TransportMatchModel>(
                "You must verify your email address before requesting a seat.",
                ApiErrorCode.EmailVerificationRequired);
        }

        (ServiceResult<TransportMatchModel>? Failure, SubmissionCommitInfo? CommitInfo) outcome;
        try
        {
            outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(offerId, ct);
                if (offer == null || !offer.IsAd)
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride offer listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, ct);

                if (offer.IsDeleted
                    || !offer.IsAd
                    || !await _unitOfWork.Users.IsActiveAsync(offer.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride offer listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (offer.UserId == passengerUserId)
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>("You cannot request a seat on your own ride offer."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var cooldownUntil = await _unitOfWork.Users.GetNoShowCooldownUntilAsync(passengerUserId, ct);
                if (NoShowPolicyHelper.IsCooldownActive(cooldownUntil, utcNow))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(
                            NoShowPolicyHelper.FormatCooldownRestrictionMessage(cooldownUntil!.Value),
                            ApiErrorCode.NoShowCooldown),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(offer.UserId, passengerUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot request a seat because this user has blocked you."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(passengerUserId, offer.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot request a seat from a user you have blocked."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (offer.StartAt <= _timeProvider.GetUtcNow().UtcDateTime)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot request a seat on a ride offer that has already departed."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (await _unitOfWork.Transports.HasActiveSubmissionForOfferAsync(offerId, passengerUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("You already have an active request for this ride offer."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var routeData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(offerId, ct);
                var stops = routeData?.Stops ?? [];
                var (boardIndex, alightIndex, segmentError) = MultiStopRouteHelper.ResolveSegmentBounds(
                    stops,
                    request.PickupStopId,
                    request.DropoffStopId);
                if (segmentError != SegmentResolutionError.None)
                {
                    var message = segmentError switch
                    {
                        SegmentResolutionError.PickupStopNotFound => "Selected pickup stop was not found on this ride offer.",
                        SegmentResolutionError.DropoffStopNotFound => "Selected drop-off stop was not found on this ride offer.",
                        _ => "Drop-off stop must come after the pickup stop along the route."
                    };
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>(message),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var acceptedSegments = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(offerId, ct);
                var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    offer.AvailableSeatCount,
                    stops,
                    acceptedSegments);
                var segmentRemaining = MultiStopRouteHelper.GetSegmentRemainingSeats(legRemaining, boardIndex, alightIndex);
                if (request.PersonCount > segmentRemaining)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Not enough available seats on this ride offer."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var startEndpoint = routeData?.StartLocation ?? new RouteEndpointInfo(string.Empty, null, null, null);
                var destEndpoint = routeData?.DestinationLocation ?? new RouteEndpointInfo(string.Empty, null, null, null);
                var segmentUnitPrice = MultiStopRouteHelper.ComputeSegmentPrice(
                    offer.Price,
                    startEndpoint,
                    stops,
                    destEndpoint,
                    boardIndex,
                    alightIndex);
                var expectedFare = segmentUnitPrice * request.PersonCount;
                var estimatedPickupAt = MultiStopRouteHelper.ComputeEstimatedPickupAt(offer.StartAt, stops, boardIndex);

                var status = ETransportStatus.Submitted;
                var instantBookFallback = false;
                string? instantBookFallbackReason = null;

                if (offer.InstantBookEnabled)
                {
                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        GetOrderedParticipantIds(offer.UserId, passengerUserId),
                        ct);
                    (status, instantBookFallback, instantBookFallbackReason) =
                        await EvaluateInstantBookEligibilityAsync(offer, passengerUserId, request.Price, expectedFare, ct);
                }

                var counterNeed = new TransportNeed
                {
                    UserId = passengerUserId,
                    StartLocationId = offer.StartLocationId,
                    DestinationLocationId = offer.DestinationLocationId,
                    PersonCount = request.PersonCount,
                    Price = request.Price ?? expectedFare,
                    IsAd = false,
                    Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                    StartAt = offer.StartAt
                };

                var transport = new Transport
                {
                    UserId = passengerUserId,
                    TransportOfferId = offer.Id,
                    TransportNeed = counterNeed,
                    PickupStopId = request.PickupStopId,
                    DropoffStopId = request.DropoffStopId,
                    EstimatedPickupAt = estimatedPickupAt
                };
                if (status == ETransportStatus.Accepted)
                {
                    transport.ConfirmInstantBooking();
                }

                _unitOfWork.Transports.Add(transport);
                var activeWaitlistEntry = await _unitOfWork.OfferWaitlists.GetActiveEntryForUpdateAsync(
                    offer.Id,
                    passengerUserId,
                    ct);
                if (activeWaitlistEntry != null)
                {
                    _unitOfWork.OfferWaitlists.Remove(activeWaitlistEntry);
                }

                await _unitOfWork.SaveChangesAsync(ct);

                var isAccepted = status == ETransportStatus.Accepted;
                return (
                    Failure: (ServiceResult<TransportMatchModel>?)null,
                    CommitInfo: new SubmissionCommitInfo(
                        isAccepted ? passengerUserId : offer.UserId,
                        isAccepted ? ENotificationType.MatchAccepted : ENotificationType.RequestReceived,
                        new NotificationTemplate(
                            isAccepted ? NotificationContentKey.MatchAccepted : NotificationContentKey.RequestReceived,
                            new Dictionary<string, string>()),
                        $"/transportoffers/{offer.Id}",
                        transport.Id,
                        counterNeed.Id,
                        offer.Id,
                        passengerUserId,
                        offer.UserId,
                        status,
                        isAccepted ? offer.UserId : null,
                        isAccepted
                            ? new NotificationTemplate(NotificationContentKey.InstantBookDriverConfirmed, new Dictionary<string, string>())
                            : null,
                        instantBookFallback,
                        instantBookFallbackReason));
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return ServiceResult.Conflict<TransportMatchModel>("You already have an active request for this ride offer.");
        }

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        return await CompleteSubmissionAsync(outcome.CommitInfo!, passengerUserId, cancellationToken);
    }

    private sealed record RequestUpdateCommitInfo(
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        bool HasChanged);

    public async Task<ServiceResult<TransportMatchModel>> UpdateRequestAsync(
        Guid transportId,
        UpdateTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var transport = await _unitOfWork.Transports.GetByIdForDecisionAsync(transportId, ct);
            if (IsMissingOrDeleted(transport, allowDeletedParentAds: false))
            {
                return (
                    Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport!.UserId != actingUserId)
            {
                return (
                    Failure: ServiceResult.Forbidden<TransportMatchModel>("Only the request submitter can update this ride request."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport.TransportNeed!.IsAd
                || !transport.TransportOffer!.IsAd
                || transport.TransportNeed.UserId != actingUserId)
            {
                return (
                    Failure: ServiceResult.BadRequest<TransportMatchModel>("Only passenger seat requests can be updated."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            await _unitOfWork.Transports.LockParentListingForDecisionAsync(transport, ct);

            if (IsMissingOrDeleted(transport, allowDeletedParentAds: false))
            {
                return (
                    Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport.UserId != actingUserId)
            {
                return (
                    Failure: ServiceResult.Forbidden<TransportMatchModel>("Only the request submitter can update this ride request."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport.TransportNeed!.IsAd
                || !transport.TransportOffer!.IsAd
                || transport.TransportNeed.UserId != actingUserId)
            {
                return (
                    Failure: ServiceResult.BadRequest<TransportMatchModel>("Only passenger seat requests can be updated."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (!await _unitOfWork.Users.IsActiveAsync(transport.TransportOffer.UserId, ct))
            {
                return (
                    Failure: ServiceResult.NotFound<TransportMatchModel>("Ride offer listing not found."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (await _unitOfWork.UserBlocks.IsBlockedAsync(transport.TransportOffer.UserId, actingUserId, ct))
            {
                return (
                    Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot update this request because this user has blocked you."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (await _unitOfWork.UserBlocks.IsBlockedAsync(actingUserId, transport.TransportOffer.UserId, ct))
            {
                return (
                    Failure: ServiceResult.Forbidden<TransportMatchModel>("You cannot update a request for a user you have blocked."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport.Status != ETransportStatus.Submitted)
            {
                return (
                    Failure: ServiceResult.Conflict<TransportMatchModel>($"Cannot update a ride request in status '{transport.Status}'."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (ResolveStartAt(transport) <= utcNow)
            {
                return (
                    Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot update a ride request after the scheduled departure time."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            var (segmentRemaining, segmentUnitPrice) = await EvaluatePersistedOfferSegmentAsync(
                transport.TransportOffer,
                transport.PickupStopId,
                transport.DropoffStopId,
                ct);

            if (request.PersonCount > segmentRemaining)
            {
                return (
                    Failure: ServiceResult.Conflict<TransportMatchModel>("Not enough available seats on this ride offer."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            var nextPrice = request.Price ?? (segmentUnitPrice * request.PersonCount);
            var nextDescription = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim();

            var need = transport.TransportNeed;
            var hasChanged = need.PersonCount != request.PersonCount
                             || need.Price != nextPrice
                             || !string.Equals(need.Description, nextDescription, StringComparison.Ordinal);

            if (hasChanged)
            {
                need.PersonCount = request.PersonCount;
                need.Price = nextPrice;
                need.Description = nextDescription;
                need.ModifiedAt = utcNow;
                transport.ModifiedAt = utcNow;
                await _unitOfWork.SaveChangesAsync(ct);
            }

            return (
                Failure: (ServiceResult<TransportMatchModel>?)null,
                CommitInfo: new RequestUpdateCommitInfo(
                    transport.Id,
                    transport.TransportNeedId,
                    transport.TransportOfferId,
                    need.UserId,
                    transport.TransportOffer.UserId,
                    hasChanged));
        }, cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.HasChanged)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.OfferOwnerUserId,
                ENotificationType.RideUpdated,
                new NotificationTemplate(NotificationContentKey.SeatRequestUpdated, new Dictionary<string, string>()),
                $"/transportoffers/{commitInfo.TransportOfferId}",
                commitInfo.TransportId,
                CancellationToken.None);

            await BroadcastMatchStatusChangedSafelyAsync(
                commitInfo.TransportId,
                commitInfo.TransportNeedId,
                commitInfo.TransportOfferId,
                ETransportStatus.Submitted,
                commitInfo.NeedOwnerUserId,
                commitInfo.OfferOwnerUserId,
                CancellationToken.None);
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private async Task<(int SegmentRemaining, decimal SegmentUnitPrice)> EvaluatePersistedOfferSegmentAsync(
        TransportOffer offer,
        Guid? pickupStopId,
        Guid? dropoffStopId,
        CancellationToken cancellationToken)
    {
        var routeData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(offer.Id, cancellationToken);
        var stops = routeData?.Stops ?? [];
        var (boardIndex, alightIndex) = MultiStopRouteHelper.ResolvePersistedSegmentBounds(
            stops,
            pickupStopId,
            dropoffStopId);
        var acceptedSegments = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(offer.Id, cancellationToken);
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

    private async Task<(ETransportStatus Status, bool Fallback, string? FallbackReason)> EvaluateInstantBookEligibilityAsync(
        TransportOffer offer,
        Guid passengerUserId,
        decimal? requestedPrice,
        decimal expectedFare,
        CancellationToken cancellationToken)
    {
        var priceOk = !requestedPrice.HasValue || requestedPrice.Value >= expectedFare;

        var (isEligible, ineligibleReason) = await InstantBookEligibilityHelper.EvaluateViewerEligibilityAsync(
            _unitOfWork,
            passengerUserId,
            offer.InstantBookVerifiedOnly,
            offer.InstantBookMinRating,
            offer.InstantBookExcludeRecentNoShows,
            _timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);

        if (!isEligible)
        {
            return (ETransportStatus.Submitted, true, ineligibleReason);
        }

        if (!priceOk)
        {
            return (ETransportStatus.Submitted, true, "PriceBelowListedFare");
        }

        if (await _unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                passengerUserId,
                offer.StartAt,
                _scheduleConflictWindow,
                excludeOfferIdForDriver: null,
                cancellationToken: cancellationToken)
            || await _unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                offer.UserId,
                offer.StartAt,
                _scheduleConflictWindow,
                excludeOfferIdForDriver: offer.Id,
                cancellationToken: cancellationToken))
        {
            return (ETransportStatus.Submitted, true, "ScheduleConflict");
        }

        return (ETransportStatus.Accepted, false, null);
    }

    private static Guid[] GetOrderedParticipantIds(Guid firstUserId, Guid secondUserId) =>
        firstUserId.CompareTo(secondUserId) <= 0
            ? [firstUserId, secondUserId]
            : [secondUserId, firstUserId];

    private async Task<ServiceResult<TransportMatchModel>> CompleteSubmissionAsync(
        SubmissionCommitInfo commitInfo,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        await NotifyTemplatedSafelyAsync(
            commitInfo.NotifyRecipientId,
            commitInfo.NotificationType,
            commitInfo.Template,
            commitInfo.NotifyLink,
            commitInfo.TransportId,
            CancellationToken.None);

        if (commitInfo.SecondaryNotifyRecipientId.HasValue && commitInfo.SecondaryTemplate != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.SecondaryNotifyRecipientId.Value,
                commitInfo.NotificationType,
                commitInfo.SecondaryTemplate,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            commitInfo.ResultingStatus,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        if (dto != null)
        {
            dto.InstantBookFallback = commitInfo.InstantBookFallback;
            dto.InstantBookFallbackReason = commitInfo.InstantBookFallbackReason;
        }

        return ServiceResult.Ok(dto!);
    }

    public Task<ServiceResult<TransportMatchModel>> AcceptAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        return ExecuteDecisionAsync(
            transportId,
            actingUserId,
            allowSubmitter: false,
            forbiddenMessage: "Only the listing owner can accept this request.",
            applyTransitionAsync: async (transport, ct) =>
            {
                if (transport.Status == ETransportStatus.Accepted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Transport match is already accepted.",
                        ApiErrorCode.AlreadyAccepted);
                }

                if (transport.Status != ETransportStatus.Submitted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>($"Cannot accept a match in status '{transport.Status}'.");
                }

                var counterpartUserId = transport.UserId;
                if (!await _unitOfWork.Users.IsActiveAsync(counterpartUserId, ct))
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Cannot accept a match because the submitter account is no longer active.");
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(counterpartUserId, actingUserId, ct))
                {
                    return ServiceResult.Forbidden<TransportMatchModel>(
                        "You cannot accept this request because this user has blocked you.");
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(actingUserId, counterpartUserId, ct))
                {
                    return ServiceResult.Forbidden<TransportMatchModel>(
                        "You cannot accept a request from a user you have blocked.");
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                if (ResolveStartAt(transport) <= utcNow)
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Cannot accept a match after the scheduled departure time.");
                }

                if (transport.UserId == transport.TransportOffer!.UserId)
                {
                    if (transport.TransportOffer.AvailableSeatCount < transport.TransportNeed!.PersonCount)
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("Offered seats no longer cover the requested person count.");
                    }

                    if (await _unitOfWork.Transports.HasAcceptedMatchForNeedAsync(transport.TransportNeedId, ct))
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("This ride need already has an accepted offer.");
                    }
                }
                else
                {
                    var (segmentRemaining, _) = await EvaluatePersistedOfferSegmentAsync(
                        transport.TransportOffer,
                        transport.PickupStopId,
                        transport.DropoffStopId,
                        ct);
                    if (transport.TransportNeed!.PersonCount > segmentRemaining)
                    {
                        return ServiceResult.Conflict<TransportMatchModel>("Not enough available seats to accept this request.");
                    }
                }

                var driverUserId = transport.TransportOffer.UserId;
                var passengerUserId = transport.TransportNeed.UserId;
                var startAtUtc = ResolveStartAt(transport);

                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    GetOrderedParticipantIds(driverUserId, passengerUserId),
                    ct);

                var participantChecks = actingUserId == driverUserId
                    ? new (Guid UserId, Guid? ExcludeOfferId, string Message)[]
                    {
                        (driverUserId, transport.TransportOfferId, "You already have an accepted ride overlapping this departure time."),
                        (passengerUserId, null, "The passenger already has an accepted ride overlapping this departure time.")
                    }
                    : new (Guid UserId, Guid? ExcludeOfferId, string Message)[]
                    {
                        (passengerUserId, null, "You already have an accepted ride overlapping this departure time."),
                        (driverUserId, transport.TransportOfferId, "The driver already has an accepted ride overlapping this departure time.")
                    };

                foreach (var (participantUserId, excludeOfferId, conflictMessage) in participantChecks)
                {
                    if (await _unitOfWork.Transports.HasOverlappingAcceptedMatchAsync(
                            participantUserId,
                            startAtUtc,
                            _scheduleConflictWindow,
                            excludeOfferIdForDriver: excludeOfferId,
                            cancellationToken: ct))
                    {
                        return ServiceResult.Conflict<TransportMatchModel>(
                            conflictMessage,
                            ApiErrorCode.ScheduleConflict);
                    }
                }

                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    ETransportStatus.Submitted,
                    ETransportStatus.Accepted,
                    respondedAtUtc: utcNow,
                    wasAccepted: true,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again.");
                }

                return null;
            },
            buildCommitInfo: (transport, _) => new DecisionCommitInfo(
                transport.UserId,
                ENotificationType.MatchAccepted,
                new NotificationTemplate(NotificationContentKey.MatchAccepted, new Dictionary<string, string>()),
                ResolveTargetAdLink(transport),
                transport.Id,
                transport.TransportNeedId,
                transport.TransportOfferId,
                ETransportStatus.Accepted,
                transport.TransportNeed!.UserId,
                transport.TransportOffer!.UserId),
            cancellationToken);
    }

    public Task<ServiceResult<TransportMatchModel>> DeclineAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        return ExecuteDecisionAsync(
            transportId,
            actingUserId,
            allowSubmitter: false,
            forbiddenMessage: "Only the listing owner can decline this request.",
            applyTransitionAsync: async (transport, ct) =>
            {
                if (transport.Status == ETransportStatus.Denied)
                {
                    return ServiceResult.Conflict<TransportMatchModel>(
                        "Transport match is already declined.",
                        ApiErrorCode.AlreadyDeclined);
                }

                if (transport.Status != ETransportStatus.Submitted)
                {
                    return ServiceResult.Conflict<TransportMatchModel>($"Cannot decline a match in status '{transport.Status}'.");
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    ETransportStatus.Submitted,
                    ETransportStatus.Denied,
                    respondedAtUtc: utcNow,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again.");
                }

                return null;
            },
            buildCommitInfo: (transport, _) => new DecisionCommitInfo(
                transport.UserId,
                ENotificationType.MatchDeclined,
                new NotificationTemplate(NotificationContentKey.MatchDeclined, new Dictionary<string, string>()),
                ResolveTargetAdLink(transport),
                transport.Id,
                transport.TransportNeedId,
                transport.TransportOfferId,
                ETransportStatus.Denied,
                transport.TransportNeed!.UserId,
                transport.TransportOffer!.UserId),
            cancellationToken);
    }

    public async Task<ServiceResult<TransportMatchModel>> CancelAsync(
        Guid transportId,
        CancelTransportRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = string.IsNullOrWhiteSpace(request?.Reason)
            ? null
            : request.Reason.Trim();
        var cancelParams = normalizedReason == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["reason"] = normalizedReason };
        var cancelTemplate = new NotificationTemplate(NotificationContentKey.MatchCancelled, cancelParams);

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "You are not authorized to cancel this match.",
            actionAsync: async (transport, deciderUserId, ct) =>
            {
                if (transport.Status == ETransportStatus.Cancelled)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already cancelled.",
                            ApiErrorCode.AlreadyCancelled),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Submitted && transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>($"Cannot cancel a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = ResolveStartAt(transport);
                if (transport.Status == ETransportStatus.Accepted && startAt <= utcNow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot cancel an accepted match after the scheduled departure time."),
                        CommitInfo: null);
                }

                var wasAccepted = transport.Status == ETransportStatus.Accepted;
                var isLateCancellation = wasAccepted && (startAt - utcNow) < TimeSpan.FromHours(24);
                var shouldCheckWaitlist = wasAccepted
                    && transport.TransportOffer != null
                    && transport.TransportOffer.IsAd
                    && !transport.TransportOffer.IsDeleted
                    && transport.TransportOffer.StartAt > utcNow;

                OfferRouteData? waitlistRouteData = null;
                var previousRemainingSeats = 0;
                if (shouldCheckWaitlist)
                {
                    waitlistRouteData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(
                        transport.TransportOfferId,
                        ct);
                    var stops = waitlistRouteData?.Stops ?? [];
                    var acceptedBefore = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                        transport.TransportOfferId,
                        ct);
                    previousRemainingSeats = OfferWaitlistNotificationHelper.ComputeOfferRemainingSeats(
                        transport.TransportOffer!.AvailableSeatCount,
                        stops,
                        acceptedBefore);
                }

                var transitioned = await _unitOfWork.Transports.TryTransitionDecisionStatusAsync(
                    transport,
                    transport.Status,
                    ETransportStatus.Cancelled,
                    cancellationReason: normalizedReason,
                    cancelledByUserId: actingUserId,
                    cancelledAtUtc: utcNow,
                    isLateCancellation: isLateCancellation,
                    wasAccepted: wasAccepted ? true : null,
                    cancellationToken: ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                if (wasAccepted)
                {
                    await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                        [transport.TransportOfferId],
                        utcNow,
                        ct);
                }

                WaitlistDispatchBatch? waitlistBatch = null;
                if (shouldCheckWaitlist)
                {
                    var stops = waitlistRouteData?.Stops ?? [];
                    var acceptedAfter = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                        transport.TransportOfferId,
                        ct);
                    var currentRemainingSeats = OfferWaitlistNotificationHelper.ComputeOfferRemainingSeats(
                        transport.TransportOffer!.AvailableSeatCount,
                        stops,
                        acceptedAfter);
                    if (currentRemainingSeats > previousRemainingSeats)
                    {
                        waitlistBatch = await OfferWaitlistNotificationHelper.ClaimWaitlistBatchAsync(
                            _unitOfWork,
                            transport.TransportOffer,
                            waitlistRouteData?.StartLocation.City ?? string.Empty,
                            waitlistRouteData?.DestinationLocation.City ?? string.Empty,
                            currentRemainingSeats,
                            utcNow,
                            ct);
                    }
                }

                NotificationTemplate? cooldownWarningTemplate = null;
                if (isLateCancellation)
                {
                    await _unitOfWork.Users.LockUsersForUpdateAsync([actingUserId], ct);
                    var lateCancelCount = await _unitOfWork.Transports.GetLateCancellationCountInWindowAsync(
                        actingUserId,
                        utcNow - NoShowPolicyHelper.RollingWindow,
                        ct);
                    if (lateCancelCount >= NoShowPolicyHelper.LateCancellationCooldownThreshold)
                    {
                        cooldownWarningTemplate = await NoShowPolicyHelper.ApplyCooldownAsync(
                            _unitOfWork.Users,
                            actingUserId,
                            utcNow,
                            NotificationContentKey.LateCancellationCooldownWarning,
                            ct);
                    }
                }

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        actingUserId == transport.UserId ? deciderUserId : transport.UserId,
                        ENotificationType.MatchCancelled,
                        cancelTemplate,
                        ResolveTargetAdLink(transport),
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.Cancelled,
                        transport.TransportNeed!.UserId,
                        transport.TransportOffer!.UserId,
                        SecondaryTemplate: cooldownWarningTemplate,
                        SecondaryNotifyRecipientId: cooldownWarningTemplate != null ? actingUserId : null,
                        SecondaryNotifyLink: cooldownWarningTemplate != null ? "/profile" : null,
                        WaitlistBatch: waitlistBatch));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.Template != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        if (commitInfo.SecondaryTemplate != null && commitInfo.SecondaryNotifyRecipientId.HasValue)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.SecondaryNotifyRecipientId.Value,
                ENotificationType.RideUpdated,
                commitInfo.SecondaryTemplate,
                commitInfo.SecondaryNotifyLink ?? "/profile",
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            ETransportStatus.Cancelled,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        await OfferWaitlistNotificationHelper.DispatchWaitlistNotificationsSafelyAsync(
            _notificationService,
            _logger,
            commitInfo.WaitlistBatch);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> CompleteAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can confirm completion.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status == ETransportStatus.Completed)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already completed.",
                            ApiErrorCode.AlreadyCompleted),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Cannot complete a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = ResolveStartAt(transport);
                if (startAt > utcNow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot confirm ride completion before the scheduled departure time."),
                        CommitInfo: null);
                }

                var transitioned = await _unitOfWork.Transports.TryCompleteAndClaimReviewRemindersAsync(
                    transport,
                    utcNow,
                    utcNow + ReviewReminderHelper.ClaimLeaseDuration,
                    ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                    [transport.TransportOfferId],
                    utcNow,
                    ct);

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        Guid.Empty,
                        ENotificationType.ReviewReminder,
                        null,
                        string.Empty,
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.Completed,
                        transport.TransportNeed!.UserId,
                        transport.TransportOffer!.UserId,
                        ReviewRemindersClaimed: true));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            ETransportStatus.Completed,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        if (commitInfo.ReviewRemindersClaimed)
        {
            var processedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            if (commitInfo.NeedOwnerUserId != commitInfo.OfferOwnerUserId)
            {
                DueRideCompletionInfo? dueInfo = null;
                try
                {
                    dueInfo = await _unitOfWork.Transports.GetDueCompletionInfoByIdAsync(
                        commitInfo.TransportId,
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _unitOfWork.ClearChangeTracker();
                    _logger.LogWarning(
                        ex,
                        "Failed post-commit review reminder lookup for completed transport {TransportId}.",
                        commitInfo.TransportId);
                }

                if (dueInfo != null)
                {
                    await ReviewReminderHelper.SendAndFinalizeClaimedReviewRemindersAsync(
                        _unitOfWork,
                        _notificationService,
                        _logger,
                        dueInfo,
                        processedAtUtc,
                        CancellationToken.None);
                }
                else
                {
                    await ReviewReminderHelper.ReleaseReviewRemindersClaimSafelyAsync(
                        _unitOfWork,
                        _logger,
                        commitInfo.TransportId);
                }
            }
            else
            {
                await ReviewReminderHelper.MarkReviewRemindersProcessedSafelyAsync(
                    _unitOfWork,
                    _logger,
                    commitInfo.TransportId,
                    processedAtUtc,
                    CancellationToken.None);
            }
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> ReportNoShowAsync(
        Guid transportId,
        ReportNoShowRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = string.IsNullOrWhiteSpace(request?.Reason)
            ? null
            : request.Reason.Trim();
        var noShowParams = normalizedReason == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { ["reason"] = normalizedReason };
        var noShowTemplate = new NotificationTemplate(NotificationContentKey.NoShowReported, noShowParams);

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can report a no-show.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status == ETransportStatus.NoShow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match is already marked as no-show.",
                            ApiErrorCode.AlreadyNoShow),
                        CommitInfo: null);
                }

                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Cannot report a no-show for a match in status '{transport.Status}'."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAt = ResolveStartAt(transport);
                if (utcNow < startAt)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Cannot report a no-show before the scheduled departure time."),
                        CommitInfo: null);
                }

                if (utcNow > startAt + NoShowReportingWindow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "The 24-hour post-departure window to report a no-show has expired."),
                        CommitInfo: null);
                }

                var transitioned = await _unitOfWork.Transports.TryReportNoShowAsync(
                    transport,
                    transport.Status,
                    actingUserId,
                    utcNow,
                    normalizedReason,
                    ct);
                if (!transitioned)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transport.Id],
                    utcNow + TripShareService.PostTerminalGracePeriod,
                    ct);

                await _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                    [transport.TransportOfferId],
                    utcNow,
                    ct);

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                var counterpartUserId = actingUserId == needUserId ? offerUserId : needUserId;
                if (counterpartUserId != actingUserId)
                {
                    // Lock User rows before inserting Report so FK checks do not acquire FOR KEY SHARE and deadlock on FOR UPDATE.
                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        GetOrderedParticipantIds(actingUserId, counterpartUserId),
                        ct);
                }

                var targetAdId = transport.TransportNeed.IsAd ? transport.TransportNeedId : transport.TransportOfferId;
                var targetAdType = transport.TransportNeed.IsAd ? EReportTargetAdType.Need : EReportTargetAdType.Offer;
                var reportReason = normalizedReason == null
                    ? $"No-show reported on ride match {transport.Id}."
                    : $"No-show reported: {normalizedReason}";

                _unitOfWork.Reports.Add(Report.CreateForNoShow(
                    actingUserId,
                    transport.Id,
                    counterpartUserId != actingUserId ? counterpartUserId : null,
                    targetAdId,
                    targetAdType,
                    reportReason.Length <= Report.MaxReasonLength ? reportReason : reportReason[..Report.MaxReasonLength]));
                await _unitOfWork.SaveChangesAsync(ct);

                NotificationTemplate? cooldownWarningTemplate = null;
                if (counterpartUserId != actingUserId)
                {
                    var confirmedCount = await _unitOfWork.Transports.GetConfirmedNoShowCountInWindowAsync(
                        counterpartUserId,
                        utcNow - NoShowPolicyHelper.RollingWindow,
                        ct);
                    if (confirmedCount >= NoShowPolicyHelper.CooldownThreshold)
                    {
                        cooldownWarningTemplate = await NoShowPolicyHelper.ApplyCooldownAsync(
                            _unitOfWork.Users,
                            counterpartUserId,
                            utcNow,
                            NotificationContentKey.NoShowCooldownWarning,
                            ct);
                    }
                }

                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        counterpartUserId,
                        ENotificationType.RideUpdated,
                        noShowTemplate,
                        "/my-schedule",
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.NoShow,
                        needUserId,
                        offerUserId,
                        cooldownWarningTemplate));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.Template != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.SecondaryTemplate != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                ENotificationType.RideUpdated,
                commitInfo.SecondaryTemplate,
                "/my-schedule",
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            ETransportStatus.NoShow,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<TransportMatchModel>> DisputeNoShowAsync(
        Guid transportId,
        DisputeNoShowRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedReason = request.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedReason))
        {
            return ServiceResult.BadRequest<TransportMatchModel>("Dispute reason is required.");
        }

        if (normalizedReason.Length > 500)
        {
            return ServiceResult.BadRequest<TransportMatchModel>("Dispute reason cannot exceed 500 characters.");
        }

        var disputeTemplate = new NotificationTemplate(
            NotificationContentKey.NoShowDisputed,
            new Dictionary<string, string> { ["reason"] = normalizedReason });

        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can dispute a no-show.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status != ETransportStatus.NoShow
                    || !transport.NoShowReportedByUserId.HasValue
                    || !transport.NoShowReportedAt.HasValue)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Only a ride match marked as no-show can be disputed."),
                        CommitInfo: null);
                }

                if (transport.NoShowReportedByUserId.Value == actingUserId)
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(
                            "Only the reported participant can dispute a no-show."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                if (utcNow > transport.NoShowReportedAt.Value + NoShowPolicyHelper.DisputeWindow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "The 48-hour window to dispute this no-show has expired."),
                        CommitInfo: null);
                }

                var report = await _unitOfWork.Reports.GetLatestNoShowReportByTransportIdAsync(transport.Id, ct);
                if (report != null)
                {
                    await _unitOfWork.Reports.LockForUpdateAsync(report, ct);
                }

                if (report != null && !report.IsDeleted)
                {
                    if (report.Status != EReportStatus.Open)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                "This no-show report has already been reviewed by moderation."),
                            CommitInfo: null);
                    }

                    if (report.DisputedAt.HasValue)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                "This no-show report has already been disputed."),
                            CommitInfo: null);
                    }

                    report.FileNoShowDispute(actingUserId, normalizedReason, utcNow);
                    await _unitOfWork.Users.LockUsersForUpdateAsync([actingUserId], ct);
                }
                else
                {
                    // Lock User rows before inserting fallbackReport so FK checks do not acquire FOR KEY SHARE before FOR UPDATE.
                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        GetOrderedParticipantIds(actingUserId, transport.NoShowReportedByUserId.Value),
                        ct);

                    var targetAdId = transport.TransportNeed!.IsAd ? transport.TransportNeedId : transport.TransportOfferId;
                    var targetAdType = transport.TransportNeed.IsAd ? EReportTargetAdType.Need : EReportTargetAdType.Offer;
                    var fallbackReason = string.IsNullOrWhiteSpace(transport.NoShowReason)
                        ? $"No-show reported on ride match {transport.Id}."
                        : $"No-show reported: {transport.NoShowReason}";
                    var fallbackReport = Report.CreateForNoShow(
                        transport.NoShowReportedByUserId.Value,
                        transport.Id,
                        actingUserId,
                        targetAdId,
                        targetAdType,
                        fallbackReason.Length <= Report.MaxReasonLength ? fallbackReason : fallbackReason[..Report.MaxReasonLength]);
                    fallbackReport.FileNoShowDispute(actingUserId, normalizedReason, utcNow);
                    _unitOfWork.Reports.Add(fallbackReport);
                }

                await _unitOfWork.SaveChangesAsync(ct);

                await NoShowPolicyHelper.ClearCooldownIfBelowThresholdsAsync(
                    _unitOfWork.Transports,
                    _unitOfWork.Users,
                    actingUserId,
                    utcNow,
                    ct);

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                return (
                    Failure: null,
                    CommitInfo: new DecisionCommitInfo(
                        transport.NoShowReportedByUserId.Value,
                        ENotificationType.RideUpdated,
                        disputeTemplate,
                        "/my-schedule",
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        ETransportStatus.NoShow,
                        needUserId,
                        offerUserId));
            },
            allowDeletedParentAds: true,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.NotifyRecipientId != actingUserId && commitInfo.Template != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            ETransportStatus.NoShow,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private sealed record DecisionCommitInfo(
        Guid NotifyRecipientId,
        ENotificationType NotificationType,
        NotificationTemplate? Template,
        string NotifyLink,
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        ETransportStatus ResultingStatus,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        NotificationTemplate? SecondaryTemplate = null,
        bool ReviewRemindersClaimed = false,
        Guid? SecondaryNotifyRecipientId = null,
        string? SecondaryNotifyLink = null,
        WaitlistDispatchBatch? WaitlistBatch = null);

    private sealed record CheckInCommitInfo(
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        Guid CounterpartUserId,
        bool IsDriver,
        RideCheckIn CheckIn,
        string NotifyLink,
        bool HasMeaningfulChange);

    public async Task<ServiceResult<TransportMatchModel>> CheckInAsync(
        Guid transportId,
        CheckInTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        if (request == null || !CheckInTransportRequestValidator.TryParseActionStatus(request.Status, out var status))
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                "Status must be 'OnTheWay', 'ArrivedAtPickup', or 'RunningLate'.");
        }

        if (status != ECheckInStatus.RunningLate && request.DelayMinutes.HasValue)
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                "DelayMinutes can only be provided when Status is 'RunningLate'.");
        }

        if (request.DelayMinutes.HasValue
            && (request.DelayMinutes.Value < RideCheckIn.MinDelayMinutes || request.DelayMinutes.Value > RideCheckIn.MaxDelayMinutes))
        {
            return ServiceResult.BadRequest<TransportMatchModel>(
                $"DelayMinutes must be between {RideCheckIn.MinDelayMinutes} and {RideCheckIn.MaxDelayMinutes}.");
        }

        var outcome = await ExecuteLockedParticipantActionAsync<CheckInCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter: true,
            forbiddenMessage: "Only ride participants can update check-in status.",
            actionAsync: async (transport, _, ct) =>
            {
                if (transport.Status != ETransportStatus.Accepted)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            $"Check-in is only available for accepted rides (current status: '{transport.Status}')."),
                        CommitInfo: null);
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var startAtUtc = DateTime.SpecifyKind(ResolveStartAt(transport), DateTimeKind.Utc);
                if (!RideCheckIn.IsWithinWindow(startAtUtc, utcNow))
                {
                    var windowMessage = utcNow < startAtUtc - RideCheckIn.BeforeDepartureWindow
                        ? "Ride-day check-in opens 2 hours before the scheduled departure time."
                        : "The ride-day check-in window has closed.";
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(windowMessage),
                        CommitInfo: null);
                }

                var isDriver = transport.TransportOffer!.UserId == actingUserId;
                var checkIn = RideCheckIn.Create(status, request.DelayMinutes, utcNow);
                var existing = isDriver ? transport.GetDriverCheckIn() : transport.GetPassengerCheckIn();
                var hasMeaningfulChange = existing.Status != checkIn.Status
                                          || existing.DelayMinutes != checkIn.DelayMinutes;

                var updated = await _unitOfWork.Transports.TryUpdateCheckInAsync(
                    transport,
                    isDriver,
                    checkIn,
                    utcNow,
                    ct);
                if (!updated)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>(
                            "Transport match status changed concurrently. Please refresh and try again."),
                        CommitInfo: null);
                }

                var needUserId = transport.TransportNeed!.UserId;
                var offerUserId = transport.TransportOffer!.UserId;
                var counterpartUserId = isDriver ? needUserId : offerUserId;

                return (
                    Failure: null,
                    CommitInfo: new CheckInCommitInfo(
                        transport.Id,
                        transport.TransportNeedId,
                        transport.TransportOfferId,
                        needUserId,
                        offerUserId,
                        counterpartUserId,
                        isDriver,
                        checkIn,
                        ResolveTargetAdLink(transport),
                        hasMeaningfulChange));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.HasMeaningfulChange && commitInfo.CounterpartUserId != actingUserId)
        {
            DueRideCompletionInfo? rideInfo = null;
            try
            {
                rideInfo = await _unitOfWork.Transports.GetDueCompletionInfoByIdAsync(
                    commitInfo.TransportId,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _unitOfWork.ClearChangeTracker();
                _logger.LogWarning(
                    ex,
                    "Failed post-commit check-in metadata lookup for transport {TransportId}.",
                    commitInfo.TransportId);
            }

            var templateParams = new Dictionary<string, string>
            {
                ["actorRole"] = commitInfo.IsDriver ? "Driver" : "Passenger",
                ["checkInStatus"] = commitInfo.CheckIn.Status.ToString()
            };
            var actorName = commitInfo.IsDriver ? rideInfo?.DriverFullName : rideInfo?.PassengerFullName;
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                templateParams["actorName"] = actorName.Trim();
            }

            if (rideInfo != null
                && !string.IsNullOrWhiteSpace(rideInfo.OriginCity)
                && !string.IsNullOrWhiteSpace(rideInfo.DestinationCity))
            {
                templateParams["originCity"] = rideInfo.OriginCity.Trim();
                templateParams["destinationCity"] = rideInfo.DestinationCity.Trim();
            }

            if (commitInfo.CheckIn.DelayMinutes.HasValue)
            {
                templateParams["delayMinutes"] = commitInfo.CheckIn.DelayMinutes.Value.ToString(CultureInfo.InvariantCulture);
            }

            var template = new NotificationTemplate(NotificationContentKey.RideCheckInUpdated, templateParams);
            await NotifyTemplatedSafelyAsync(
                commitInfo.CounterpartUserId,
                ENotificationType.RideUpdated,
                template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastRideCheckInUpdatedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            commitInfo.IsDriver ? "Driver" : "Passenger",
            actingUserId,
            commitInfo.CheckIn,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private async Task<ServiceResult<TransportMatchModel>> ExecuteDecisionAsync(
        Guid transportId,
        Guid actingUserId,
        bool allowSubmitter,
        string forbiddenMessage,
        Func<Transport, CancellationToken, Task<ServiceResult<TransportMatchModel>?>> applyTransitionAsync,
        Func<Transport, Guid, DecisionCommitInfo> buildCommitInfo,
        CancellationToken cancellationToken)
    {
        var outcome = await ExecuteLockedParticipantActionAsync<DecisionCommitInfo>(
            transportId,
            actingUserId,
            allowSubmitter,
            forbiddenMessage,
            async (transport, deciderUserId, ct) =>
            {
                var transitionError = await applyTransitionAsync(transport, ct);
                return transitionError != null
                    ? (Failure: transitionError, CommitInfo: null)
                    : (Failure: null, CommitInfo: buildCommitInfo(transport, deciderUserId));
            },
            allowDeletedParentAds: false,
            cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var commitInfo = outcome.CommitInfo!;
        if (commitInfo.Template != null)
        {
            await NotifyTemplatedSafelyAsync(
                commitInfo.NotifyRecipientId,
                commitInfo.NotificationType,
                commitInfo.Template,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                CancellationToken.None);
        }

        await BroadcastMatchStatusChangedSafelyAsync(
            commitInfo.TransportId,
            commitInfo.TransportNeedId,
            commitInfo.TransportOfferId,
            commitInfo.ResultingStatus,
            commitInfo.NeedOwnerUserId,
            commitInfo.OfferOwnerUserId,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private async Task<(ServiceResult<TransportMatchModel>? Failure, TCommit? CommitInfo)> ExecuteLockedParticipantActionAsync<TCommit>(
        Guid transportId,
        Guid actingUserId,
        bool allowSubmitter,
        string forbiddenMessage,
        Func<Transport, Guid, CancellationToken, Task<(ServiceResult<TransportMatchModel>? Failure, TCommit? CommitInfo)>> actionAsync,
        bool allowDeletedParentAds,
        CancellationToken cancellationToken)
        where TCommit : class
    {
        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var transport = await _unitOfWork.Transports.GetByIdForDecisionAsync(transportId, ct);
                if (IsMissingOrDeleted(transport, allowDeletedParentAds))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                        CommitInfo: (TCommit?)null);
                }

                var deciderUserId = ResolveDeciderUserId(transport!);
                var isAuthorized = deciderUserId == actingUserId || (allowSubmitter && transport!.UserId == actingUserId);
                if (!isAuthorized)
                {
                    return (
                        Failure: ServiceResult.Forbidden<TransportMatchModel>(forbiddenMessage),
                        CommitInfo: (TCommit?)null);
                }

                await _unitOfWork.Transports.LockParentListingForDecisionAsync(transport!, ct);

                if (IsMissingOrDeleted(transport, allowDeletedParentAds))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Transport match not found."),
                        CommitInfo: (TCommit?)null);
                }

                return await actionAsync(transport!, deciderUserId, ct);
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return (
                Failure: ServiceResult.Conflict<TransportMatchModel>("This ride listing already has a conflicting accepted match."),
                CommitInfo: null);
        }
    }

    private static DateTime ResolveStartAt(Transport transport) =>
        transport.TransportNeed!.IsAd
            ? transport.TransportNeed.StartAt
            : transport.TransportOffer!.StartAt;

    private static bool IsMissingOrDeleted(Transport? transport, bool allowDeletedParentAds) =>
        transport == null
        || transport.TransportNeed == null
        || transport.TransportOffer == null
        || transport.IsDeleted
        || (!allowDeletedParentAds
            && (transport.TransportNeed.IsDeleted || transport.TransportOffer.IsDeleted));

    public async Task<ServiceResult<TransportMatchModel>> GetByIdAsync(
        Guid transportId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<TransportMatchModel>("Transport match not found.");
        }

        if (access.NeedUserId != viewerUserId && access.OfferUserId != viewerUserId)
        {
            return ServiceResult.Forbidden<TransportMatchModel>("You are not a participant of this ride match.");
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(transportId, viewerUserId, cancellationToken);
        if (dto == null)
        {
            return ServiceResult.NotFound<TransportMatchModel>("Transport match not found.");
        }

        return ServiceResult.Ok(dto);
    }

    public async Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForNeedAsync(
        Guid needId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var need = await _unitOfWork.TransportNeeds.GetActiveEntityByIdAsync(needId, cancellationToken);
        if (need == null || !need.IsAd || !await _unitOfWork.Users.IsActiveAsync(need.UserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportMatchModel>>("Ride need listing not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        Guid? onlySubmitter = need.UserId == viewerUserId ? null : viewerUserId;
        var matches = await _unitOfWork.Transports.GetMatchesForNeedAsync(
            needId,
            onlySubmitter,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
        return ServiceResult.Ok(matches);
    }

    public async Task<ServiceResult<PagedResult<TransportMatchModel>>> GetForOfferAsync(
        Guid offerId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(offerId, cancellationToken);
        if (offer == null || !offer.IsAd || !await _unitOfWork.Users.IsActiveAsync(offer.UserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportMatchModel>>("Ride offer listing not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        Guid? onlySubmitter = offer.UserId == viewerUserId ? null : viewerUserId;
        var matches = await _unitOfWork.Transports.GetMatchesForOfferAsync(
            offerId,
            onlySubmitter,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
        return ServiceResult.Ok(matches);
    }

    public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool includePast = false,
        ScheduleTimeframeFilter? timeframe = null,
        ScheduleStatusFilter? status = null,
        bool needsReview = false,
        ScheduleRoleFilter? role = null,
        bool needsAction = false,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Transports.GetSchedulePagedAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            includePast,
            timeframe,
            status,
            needsReview,
            role,
            needsAction,
            cancellationToken);
    }

    public async Task<ScheduleNeedsActionCountModel> GetScheduleNeedsActionCountAsync(
        Guid userId,
        ScheduleRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        var count = await _unitOfWork.Transports.GetScheduleNeedsActionCountAsync(userId, role, cancellationToken);
        return new ScheduleNeedsActionCountModel { Count = count };
    }

    public Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(
        Guid userId,
        int maxCount = 3,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.Transports.GetFrequentRoutesAsync(userId, Math.Clamp(maxCount, 1, 10), cancellationToken);

    public async Task<ServiceResult<PagedResult<TransportAdListModel>>> GetSuggestionsAsync(
        EAlertAdType adType,
        Guid adId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (adType is not (EAlertAdType.Need or EAlertAdType.Offer))
        {
            return ServiceResult.BadRequest<PagedResult<TransportAdListModel>>(
                "AdType must be 'Need' or 'Offer'.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        if (adType == EAlertAdType.Need)
        {
            var need = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(adId, viewerUserId, cancellationToken);
            if (need == null || await IsMutuallyBlockedAsync(need.UserId, viewerUserId, cancellationToken))
            {
                return ServiceResult.NotFound<PagedResult<TransportAdListModel>>("Ride need listing not found.");
            }

            var originCity = need.StartLocation?.City?.Trim();
            var destCity = need.DestinationLocation?.City?.Trim();
            if (need.StartAt <= utcNow
                || string.IsNullOrWhiteSpace(originCity)
                || string.IsNullOrWhiteSpace(destCity))
            {
                return ServiceResult.Ok(
                    PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, 0));
            }

            var filter = BuildSuggestionFilter(
                originCity,
                destCity,
                need.StartAt,
                minSeats: Math.Max(1, need.PersonCount));
            var offers = await _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(
                filterUserId: null,
                viewerUserId: viewerUserId,
                normalizedPage,
                normalizedPageSize,
                filter,
                excludeUserId: need.UserId,
                cancellationToken);
            return ServiceResult.Ok(offers);
        }

        var offer = await _unitOfWork.TransportOffers.GetDtoByIdAsync(adId, viewerUserId, cancellationToken);
        if (offer == null || await IsMutuallyBlockedAsync(offer.UserId, viewerUserId, cancellationToken))
        {
            return ServiceResult.NotFound<PagedResult<TransportAdListModel>>("Ride offer listing not found.");
        }

        var remainingSeats = offer.RemainingSeatCount;
        var offerOriginCity = offer.StartLocation?.City?.Trim();
        var offerDestCity = offer.DestinationLocation?.City?.Trim();
        if (offer.StartAt <= utcNow
            || remainingSeats <= 0
            || string.IsNullOrWhiteSpace(offerOriginCity)
            || string.IsNullOrWhiteSpace(offerDestCity))
        {
            return ServiceResult.Ok(
                PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, 0));
        }

        var needFilter = BuildSuggestionFilter(offerOriginCity, offerDestCity, offer.StartAt);
        var needs = await _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: null,
            viewerUserId: viewerUserId,
            normalizedPage,
            normalizedPageSize,
            needFilter,
            excludeUserId: offer.UserId,
            maxPersonCount: remainingSeats,
            cancellationToken);
        return ServiceResult.Ok(needs);
    }

    private async Task<bool> IsMutuallyBlockedAsync(
        Guid sourceUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken)
    {
        if (sourceUserId == viewerUserId)
        {
            return false;
        }

        return await _unitOfWork.UserBlocks.IsBlockedAsync(sourceUserId, viewerUserId, cancellationToken)
               || await _unitOfWork.UserBlocks.IsBlockedAsync(viewerUserId, sourceUserId, cancellationToken);
    }

    private static AdFilterParams BuildSuggestionFilter(
        string originCity,
        string destinationCity,
        DateTime startAtUtc,
        int? minSeats = null)
    {
        var utcStart = AdFilterParams.ToUtc(startAtUtc);
        return new AdFilterParams
        {
            OriginCity = originCity,
            DestinationCity = destinationCity,
            FromDate = new ApiDateInput(new DateTimeOffset(utcStart.AddHours(-12), TimeSpan.Zero), isDateOnly: false),
            ToDate = new ApiDateInput(new DateTimeOffset(utcStart.AddHours(12), TimeSpan.Zero), isDateOnly: false),
            MinSeats = minSeats,
            SortBy = "startAtAsc"
        };
    }

    private async Task NotifyTemplatedSafelyAsync(
        Guid recipientUserId,
        ENotificationType type,
        NotificationTemplate template,
        string? linkUrl,
        Guid transportId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _notificationService.NotifyTemplatedAsync(
                recipientUserId,
                type,
                template,
                linkUrl,
                transportId,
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
                "Failed to send {NotificationType} notification for transport {TransportId} to user {RecipientUserId}.",
                type,
                transportId,
                recipientUserId);
        }
    }

    private async Task BroadcastMatchStatusChangedSafelyAsync(
        Guid transportId,
        Guid transportNeedId,
        Guid transportOfferId,
        ETransportStatus status,
        Guid passengerUserId,
        Guid driverUserId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _realtimeNotifier.NotifyMatchStatusChangedAsync(
                [passengerUserId, driverUserId],
                new MatchStatusChangedEvent(
                    transportId,
                    transportNeedId,
                    transportOfferId,
                    status.ToString(),
                    _timeProvider.GetUtcNow().UtcDateTime),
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
                "Failed to broadcast realtime status change {Status} for transport {TransportId}.",
                status,
                transportId);
        }
    }

    private async Task BroadcastRideCheckInUpdatedSafelyAsync(
        Guid transportId,
        Guid transportNeedId,
        Guid transportOfferId,
        string participantRole,
        Guid actorUserId,
        RideCheckIn checkIn,
        Guid passengerUserId,
        Guid driverUserId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _realtimeNotifier.NotifyRideCheckInUpdatedAsync(
                [passengerUserId, driverUserId],
                new RideCheckInUpdatedEvent(
                    transportId,
                    transportNeedId,
                    transportOfferId,
                    participantRole,
                    actorUserId,
                    checkIn.Status.ToString(),
                    checkIn.DelayMinutes,
                    checkIn.UpdatedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime),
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
                "Failed to broadcast realtime check-in update {Status} for transport {TransportId}.",
                checkIn.Status,
                transportId);
        }
    }

    private static Guid ResolveDeciderUserId(Transport transport)
    {
        return transport.UserId == transport.TransportOffer!.UserId
            ? transport.TransportNeed!.UserId
            : transport.TransportOffer.UserId;
    }

    private static string ResolveTargetAdLink(Transport transport)
    {
        return transport.TransportNeed!.IsAd
            ? $"/transportneeds/{transport.TransportNeedId}"
            : $"/transportoffers/{transport.TransportOfferId}";
    }
}