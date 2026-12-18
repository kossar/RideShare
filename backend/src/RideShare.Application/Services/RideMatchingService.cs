using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class RideMatchingService : IRideMatchingService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IUserBlockPolicy _userBlockPolicy;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly ILogger<RideMatchingService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _scheduleConflictWindow;

    public RideMatchingService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<RideMatchingService>? logger = null,
        TimeProvider? timeProvider = null,
        ScheduleConflictOptions? scheduleConflictOptions = null,
        IUserBlockPolicy? userBlockPolicy = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger ?? NullLogger<RideMatchingService>.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _scheduleConflictWindow = (scheduleConflictOptions ?? new ScheduleConflictOptions()).ResolveDepartureWindow();
        _userBlockPolicy = userBlockPolicy ?? new UserBlockPolicy(unitOfWork);
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, notificationService, realtimeNotifier);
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

    private sealed record RequestUpdateCommitInfo(
        Guid TransportId,
        Guid TransportNeedId,
        Guid TransportOfferId,
        Guid NeedOwnerUserId,
        Guid OfferOwnerUserId,
        bool HasChanged);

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

                var blockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    driverUserId,
                    need.UserId,
                    "You cannot submit an offer because this user has blocked you.",
                    "You cannot submit an offer to a user you have blocked.",
                    ct);
                if (blockFailure != null)
                {
                    return (Failure: blockFailure, CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (need.StartAt <= utcNow)
                {
                    return (
                        Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot make an offer on a ride need that has already departed."),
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

                if (request.ExistingOfferId.HasValue)
                {
                    if (request.VehicleId.HasValue || request.Vehicle != null)
                    {
                        return (
                            Failure: ServiceResult.BadRequest<TransportMatchModel>(
                                "Cannot provide VehicleId or Vehicle details when ExistingOfferId is specified."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    var existingOffer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(
                        request.ExistingOfferId.Value,
                        ct);
                    if (existingOffer == null || !existingOffer.IsAd)
                    {
                        return (
                            Failure: ServiceResult.NotFound<TransportMatchModel>("Selected ride offer was not found."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    if (existingOffer.UserId != driverUserId)
                    {
                        return (
                            Failure: ServiceResult.Forbidden<TransportMatchModel>("You can only link your own active ride offer."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    await _unitOfWork.TransportOffers.LockForUpdateAsync(existingOffer, ct);

                    if (existingOffer.IsDeleted || !existingOffer.IsAd)
                    {
                        return (
                            Failure: ServiceResult.NotFound<TransportMatchModel>("Selected ride offer was not found."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    if (existingOffer.UserId != driverUserId)
                    {
                        return (
                            Failure: ServiceResult.Forbidden<TransportMatchModel>("You can only link your own active ride offer."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    if (existingOffer.StartAt <= utcNow)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot link a ride offer that has already departed."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    if (!RideMatchHelper.AreLinkedDepartureTimesCompatible(existingOffer.StartAt, need.StartAt))
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                $"Selected ride offer departure time must be within {(int)RideMatchHelper.LinkedOfferDepartureCompatibilityWindow.TotalHours} hours of the ride need departure time."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    var routeData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(existingOffer.Id, ct);
                    var stops = routeData?.Stops ?? [];
                    var (boardIndex, _, segmentError) = MultiStopRouteHelper.ResolveSegmentBounds(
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

                    var (segmentRemaining, _) = await RideMatchHelper.EvaluatePersistedOfferSegmentAsync(
                        _unitOfWork,
                        existingOffer,
                        request.PickupStopId,
                        request.DropoffStopId,
                        ct);
                    if (segmentRemaining < need.PersonCount)
                    {
                        return (
                            Failure: ServiceResult.Conflict<TransportMatchModel>(
                                "Not enough available seats on the selected ride offer."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    var estimatedPickupAt = MultiStopRouteHelper.ComputeEstimatedPickupAt(
                        existingOffer.StartAt,
                        stops,
                        boardIndex);

                    await _unitOfWork.Users.LockUsersForUpdateAsync(
                        RideMatchHelper.GetOrderedParticipantIds(driverUserId, need.UserId),
                        ct);

                    if (!await _unitOfWork.Users.IsActiveAsync(driverUserId, ct))
                    {
                        return (
                            Failure: ServiceResult.Unauthorized<TransportMatchModel>("Your account is not active."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    if (!await _unitOfWork.Users.IsActiveAsync(need.UserId, ct))
                    {
                        return (
                            Failure: ServiceResult.NotFound<TransportMatchModel>("Ride need listing not found."),
                            CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    var postLockLinkedBlockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                        driverUserId,
                        need.UserId,
                        "You cannot submit an offer because this user has blocked you.",
                        "You cannot submit an offer to a user you have blocked.",
                        ct);
                    if (postLockLinkedBlockFailure != null)
                    {
                        return (Failure: postLockLinkedBlockFailure, CommitInfo: (SubmissionCommitInfo?)null);
                    }

                    var linkedTransport = new Transport
                    {
                        UserId = driverUserId,
                        TransportNeedId = need.Id,
                        TransportOfferId = existingOffer.Id,
                        PickupStopId = request.PickupStopId,
                        DropoffStopId = request.DropoffStopId,
                        EstimatedPickupAt = estimatedPickupAt
                    };

                    _unitOfWork.Transports.Add(linkedTransport);
                    await _unitOfWork.SaveChangesAsync(ct);

                    return (
                        Failure: (ServiceResult<TransportMatchModel>?)null,
                        CommitInfo: new SubmissionCommitInfo(
                            need.UserId,
                            ENotificationType.OfferReceived,
                            new NotificationTemplate(NotificationContentKey.OfferReceived, new Dictionary<string, string>()),
                            $"/transportneeds/{need.Id}",
                            linkedTransport.Id,
                            need.Id,
                            existingOffer.Id,
                            need.UserId,
                            driverUserId));
                }

                if (!request.AvailableSeatCount.HasValue || request.AvailableSeatCount.Value < need.PersonCount)
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>(
                            $"Available seat count must be at least {need.PersonCount}."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (!request.Price.HasValue)
                {
                    return (
                        Failure: ServiceResult.BadRequest<TransportMatchModel>("Price is required."),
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

                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    RideMatchHelper.GetOrderedParticipantIds(driverUserId, need.UserId),
                    ct);

                if (!await _unitOfWork.Users.IsActiveAsync(driverUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Unauthorized<TransportMatchModel>("Your account is not active."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (!await _unitOfWork.Users.IsActiveAsync(need.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride need listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var postLockBlockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    driverUserId,
                    need.UserId,
                    "You cannot submit an offer because this user has blocked you.",
                    "You cannot submit an offer to a user you have blocked.",
                    ct);
                if (postLockBlockFailure != null)
                {
                    return (Failure: postLockBlockFailure, CommitInfo: (SubmissionCommitInfo?)null);
                }

                var counterOffer = new TransportOffer
                {
                    UserId = driverUserId,
                    StartLocationId = need.StartLocationId,
                    DestinationLocationId = need.DestinationLocationId,
                    VehicleId = vehicleId,
                    Vehicle = inlineVehicle,
                    AvailableSeatCount = request.AvailableSeatCount.Value,
                    Price = request.Price.Value,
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

        return await CompleteSubmissionAsync(outcome.CommitInfo!, driverUserId);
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

                var blockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    passengerUserId,
                    offer.UserId,
                    "You cannot request a seat because this user has blocked you.",
                    "You cannot request a seat from a user you have blocked.",
                    ct);
                if (blockFailure != null)
                {
                    return (Failure: blockFailure, CommitInfo: (SubmissionCommitInfo?)null);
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

                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    RideMatchHelper.GetOrderedParticipantIds(offer.UserId, passengerUserId),
                    ct);

                if (!await _unitOfWork.Users.IsActiveAsync(passengerUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Unauthorized<TransportMatchModel>("Your account is not active."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (!await _unitOfWork.Users.IsActiveAsync(offer.UserId, ct))
                {
                    return (
                        Failure: ServiceResult.NotFound<TransportMatchModel>("Ride offer listing not found."),
                        CommitInfo: (SubmissionCommitInfo?)null);
                }

                var postLockBlockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                    passengerUserId,
                    offer.UserId,
                    "You cannot request a seat because this user has blocked you.",
                    "You cannot request a seat from a user you have blocked.",
                    ct);
                if (postLockBlockFailure != null)
                {
                    return (Failure: postLockBlockFailure, CommitInfo: (SubmissionCommitInfo?)null);
                }

                if (offer.InstantBookEnabled)
                {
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

        return await CompleteSubmissionAsync(outcome.CommitInfo!, passengerUserId);
    }

    public async Task<ServiceResult<TransportMatchModel>> UpdateRequestAsync(
        Guid transportId,
        UpdateTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var transport = await _unitOfWork.Transports.GetByIdForDecisionAsync(transportId, ct);
            if (RideMatchHelper.IsMissingOrDeleted(transport, allowDeletedParentAds: false))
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

            if (RideMatchHelper.IsMissingOrDeleted(transport, allowDeletedParentAds: false))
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

            var blockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<TransportMatchModel>(
                actingUserId,
                transport.TransportOffer.UserId,
                "You cannot update this request because this user has blocked you.",
                "You cannot update a request for a user you have blocked.",
                ct);
            if (blockFailure != null)
            {
                return (Failure: blockFailure, CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            if (transport.Status != ETransportStatus.Submitted)
            {
                return (
                    Failure: ServiceResult.Conflict<TransportMatchModel>($"Cannot update a ride request in status '{transport.Status}'."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (RideMatchHelper.ResolveStartAt(transport) <= utcNow)
            {
                return (
                    Failure: ServiceResult.Conflict<TransportMatchModel>("Cannot update a ride request after the scheduled departure time."),
                    CommitInfo: (RequestUpdateCommitInfo?)null);
            }

            var (segmentRemaining, segmentUnitPrice) = await RideMatchHelper.EvaluatePersistedOfferSegmentAsync(
                _unitOfWork,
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
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.OfferOwnerUserId,
                ENotificationType.RideUpdated,
                new NotificationTemplate(NotificationContentKey.SeatRequestUpdated, new Dictionary<string, string>()),
                $"/transportoffers/{commitInfo.TransportOfferId}",
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);

            await _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
                [commitInfo.NeedOwnerUserId, commitInfo.OfferOwnerUserId],
                new MatchStatusChangedEvent(
                    commitInfo.TransportId,
                    commitInfo.TransportNeedId,
                    commitInfo.TransportOfferId,
                    nameof(ETransportStatus.Submitted),
                    _timeProvider.GetUtcNow().UtcDateTime),
                _logger,
                CancellationToken.None);
        }

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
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

    private async Task<ServiceResult<TransportMatchModel>> CompleteSubmissionAsync(
        SubmissionCommitInfo commitInfo,
        Guid actingUserId)
    {
        await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
            commitInfo.NotifyRecipientId,
            commitInfo.NotificationType,
            commitInfo.Template,
            commitInfo.NotifyLink,
            commitInfo.TransportId,
            _logger,
            cancellationToken: CancellationToken.None);

        if (commitInfo.SecondaryNotifyRecipientId.HasValue && commitInfo.SecondaryTemplate != null)
        {
            await _postCommitDispatcher.NotifyTemplatedSafelyAsync(
                commitInfo.SecondaryNotifyRecipientId.Value,
                commitInfo.NotificationType,
                commitInfo.SecondaryTemplate,
                commitInfo.NotifyLink,
                commitInfo.TransportId,
                _logger,
                cancellationToken: CancellationToken.None);
        }

        await _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
            [commitInfo.NeedOwnerUserId, commitInfo.OfferOwnerUserId],
            new MatchStatusChangedEvent(
                commitInfo.TransportId,
                commitInfo.TransportNeedId,
                commitInfo.TransportOfferId,
                commitInfo.ResultingStatus.ToString(),
                _timeProvider.GetUtcNow().UtcDateTime),
            _logger,
            CancellationToken.None);

        var dto = await _unitOfWork.Transports.GetMatchDtoByIdAsync(commitInfo.TransportId, actingUserId, CancellationToken.None);
        if (dto != null)
        {
            dto.InstantBookFallback = commitInfo.InstantBookFallback;
            dto.InstantBookFallbackReason = commitInfo.InstantBookFallbackReason;
        }

        return ServiceResult.Ok(dto!);
    }
}