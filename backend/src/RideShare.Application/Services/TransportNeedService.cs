using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class TransportNeedService : ITransportNeedService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISavedAlertService _savedAlertService;
    private readonly IMatchLifecycleService _matchLifecycleService;
    private readonly ILogger<TransportNeedService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationService? _notificationService;
    private readonly TimeSpan _scheduleConflictWindow;

    public TransportNeedService(
        IUnitOfWork unitOfWork,
        ISavedAlertService savedAlertService,
        IMatchLifecycleService matchLifecycleService,
        ILogger<TransportNeedService> logger,
        TimeProvider? timeProvider = null,
        ScheduleConflictOptions? scheduleConflictOptions = null,
        INotificationService? notificationService = null)
    {
        _unitOfWork = unitOfWork;
        _savedAlertService = savedAlertService;
        _matchLifecycleService = matchLifecycleService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _notificationService = notificationService;
        _scheduleConflictWindow = (scheduleConflictOptions ?? new ScheduleConflictOptions()).ResolveDepartureWindow();
    }

    public Task<PagedResult<TransportAdListModel>> GetPublicAdsAsync(
        Guid? viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        AdFilterParams? filter = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
            filterUserId: null,
            viewerUserId,
            normalizedPage,
            normalizedPageSize,
            filter,
            cancellationToken);
    }

    public Task<PagedResult<TransportAdListModel>> GetUserAdsAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportNeeds.GetPagedUserAdsAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
    }

    public async Task<ServiceResult<TransportNeedModel>> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var need = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
        return need == null
            ? ServiceResult.NotFound<TransportNeedModel>("Ride need listing not found.")
            : ServiceResult.Ok(need);
    }

    public async Task<TransportNeedModel?> CreateAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var result = await CreateResultAsync(model, userId, cancellationToken);
        return result.IsSuccess ? result.Data : null;
    }

    public async Task<ServiceResult<TransportNeedModel>> CreateResultAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var eligibilityError = await AdReferenceHelper.ValidateAdPostingEligibilityAsync<TransportNeedModel>(
            _unitOfWork,
            userId,
            utcNow,
            "You must verify your email address before posting a ride request.",
            cancellationToken);
        if (eligibilityError != null)
        {
            return eligibilityError;
        }

        var created = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var locationCheck = await AdReferenceHelper.LockActiveLocationsAsync(
                _unitOfWork,
                userId,
                model.StartLocationId,
                model.DestinationLocationId,
                ct);
            if (!locationCheck.Found)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: ServiceResult.NotFound<TransportNeedModel>("Referenced location was not found."),
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            if (AdReferenceHelper.AreResolvedLocationsIdentical(
                    locationCheck.StartLocation,
                    model.StartLocationId.HasValue ? null : model.StartLocation,
                    locationCheck.DestinationLocation,
                    model.DestinationLocationId.HasValue ? null : model.DestinationLocation))
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: ServiceResult.BadRequest<TransportNeedModel>(
                        "Start location and destination location cannot be identical.",
                        ApiErrorCode.ValidationFailed),
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            var userInactiveError = await AdReferenceHelper.LockAndEnsureActingUserActiveAsync<TransportNeedModel>(
                _unitOfWork,
                userId,
                ct);
            if (userInactiveError != null)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: userInactiveError,
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            var occurrences = OccurrenceHelper.BuildOccurrences(model.StartAt, model.RecurrenceDates);
            Schedule? schedule = null;
            if (occurrences.Count > 1)
            {
                var scheduleName = string.IsNullOrWhiteSpace(model.ScheduleName)
                    ? $"Recurring need ({occurrences.Count})"
                    : model.ScheduleName.Trim();
                schedule = _unitOfWork.AddSchedule(new Schedule { Name = scheduleName });
            }

            var sharedStartLocation = model.StartLocationId.HasValue
                ? null
                : model.StartLocation?.ToEntity(userId, isSnapshot: model.SaveStartLocationToProfile != true);
            var sharedDestLocation = model.DestinationLocationId.HasValue
                ? null
                : model.DestinationLocation?.ToEntity(userId, isSnapshot: model.SaveDestinationLocationToProfile != true);

            TransportNeed? primary = null;
            var createdEntities = new List<TransportNeed>(occurrences.Count);
            foreach (var occurrenceStart in occurrences)
            {
                var entity = new TransportNeed
                {
                    UserId = userId,
                    StartLocationId = model.StartLocationId ?? Guid.Empty,
                    DestinationLocationId = model.DestinationLocationId ?? Guid.Empty,
                    StartLocation = sharedStartLocation,
                    DestinationLocation = sharedDestLocation,
                    Schedule = schedule,
                    PersonCount = model.PersonCount,
                    Price = model.Price,
                    IsAd = model.IsAd,
                    Description = model.Description,
                    StartAt = occurrenceStart,
                    LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize),
                    PetsAllowed = model.PetsAllowed,
                    SmokingAllowed = model.SmokingAllowed,
                    FlexiblePickup = model.FlexiblePickup
                };

                var added = _unitOfWork.TransportNeeds.Add(entity);
                createdEntities.Add(added);
                primary ??= added;
            }

            await _unitOfWork.SaveChangesAsync(ct);
            var dto = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(primary!.Id, userId, ct)
                      ?? primary.ToDto();
            var matchOccurrences = model.IsAd
                ? createdEntities.Select(e => new AlertMatchOccurrence(e.Id, e.StartAt)).ToList()
                : null;

            return (Dto: (TransportNeedModel?)dto, Error: (ServiceResult<TransportNeedModel>?)null, MatchOccurrences: matchOccurrences);
        }, cancellationToken);

        if (created.Error != null)
        {
            return created.Error;
        }

        if (created.Dto == null)
        {
            return ServiceResult.NotFound<TransportNeedModel>("Referenced location was not found.");
        }

        if (model.IsAd && created.MatchOccurrences != null)
        {
            await NotifyMatchingAlertsForNeedAsync(created.Dto, userId, created.MatchOccurrences);
        }

        return ServiceResult.Ok(created.Dto);
    }

    public async Task<ServiceResult<TransportNeedModel>> CloneAsync(
        Guid id,
        CloneTransportAdRequest request,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var eligibilityError = await AdReferenceHelper.ValidateAdPostingEligibilityAsync<TransportNeedModel>(
            _unitOfWork,
            userId,
            utcNow,
            "You must verify your email address before posting a ride request.",
            cancellationToken);
        if (eligibilityError != null)
        {
            return eligibilityError;
        }

        var normalizedStartAt = AdFilterParams.ToUtc(request.StartAt);
        if (normalizedStartAt <= utcNow)
        {
            return ServiceResult.BadRequest<TransportNeedModel>(
                "Departure time must be in the future.",
                ApiErrorCode.ValidationFailed);
        }

        var cloned = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var source = await _unitOfWork.TransportNeeds.GetByIdForCloneAsync(id, ct);
            if (source == null || !source.IsAd)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: ServiceResult.NotFound<TransportNeedModel>("Ride need listing not found."));
            }

            if (source.UserId != userId)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: ServiceResult.Forbidden<TransportNeedModel>("You can only clone your own ride need listings."));
            }

            if (source.StartLocation == null || source.DestinationLocation == null)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: ServiceResult.BadRequest<TransportNeedModel>("Source listing is missing required route details."));
            }

            var targetSourceStart = request.ReverseRoute ? source.DestinationLocation : source.StartLocation;
            var targetSourceDest = request.ReverseRoute ? source.StartLocation : source.DestinationLocation;

            var ((startLocationId, startLocationSnapshot), (destLocationId, destLocationSnapshot)) =
                await AdReferenceHelper.LockAndResolveClonedLocationsAsync(
                    _unitOfWork,
                    targetSourceStart,
                    targetSourceDest,
                    userId,
                    ct);

            var userInactiveError = await AdReferenceHelper.LockAndEnsureActingUserActiveAsync<TransportNeedModel>(
                _unitOfWork,
                userId,
                ct);
            if (userInactiveError != null)
            {
                return (
                    Dto: (TransportNeedModel?)null,
                    Error: userInactiveError);
            }

            var entity = source.CloneAsActiveAd(
                userId,
                normalizedStartAt,
                startLocationId,
                startLocationSnapshot,
                destLocationId,
                destLocationSnapshot);

            var added = _unitOfWork.TransportNeeds.Add(entity);
            await _unitOfWork.SaveChangesAsync(ct);

            var dto = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(added.Id, userId, ct)
                      ?? added.ToDto();
            return (Dto: (TransportNeedModel?)dto, Error: (ServiceResult<TransportNeedModel>?)null);
        }, cancellationToken);

        if (cloned.Error != null)
        {
            return cloned.Error;
        }

        if (cloned.Dto == null)
        {
            return ServiceResult.NotFound<TransportNeedModel>("Ride need listing not found.");
        }

        await NotifyMatchingAlertsForNeedAsync(
            cloned.Dto,
            userId,
            [new AlertMatchOccurrence(cloned.Dto.Id, cloned.Dto.StartAt)]);

        return ServiceResult.Ok(cloned.Dto);
    }

    private async Task NotifyMatchingAlertsForNeedAsync(
        TransportNeedModel dto,
        Guid userId,
        List<AlertMatchOccurrence> matchOccurrences)
    {
        var originCity = dto.StartLocation?.City ?? string.Empty;
        var destinationCity = dto.DestinationLocation?.City ?? string.Empty;
        try
        {
            await _savedAlertService.NotifyMatchingAlertsAsync(
                new AlertMatchContext(
                    EAlertAdType.Need,
                    userId,
                    originCity,
                    destinationCity,
                    dto.Price,
                    dto.PersonCount,
                    matchOccurrences,
                    RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
                    dto.PetsAllowed,
                    dto.SmokingAllowed,
                    dto.FlexiblePickup),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Saved alert matching failed for created transport need {TransportNeedId}.", dto.Id);
        }
    }

    public async Task<ServiceResult> UpdateAsync(Guid id, UpdateTransportNeedRequest model, Guid userId, CancellationToken cancellationToken = default)
    {
        var updateState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Lock referenced saved Location(s) in deterministic ID order BEFORE locking TransportNeed
            // to match CopyOnWriteSnapshotHelper's Location -> TransportNeed -> TransportOffer order.
            var (preLockedStartLocation, preLockedDestLocation) = await AdReferenceHelper.TryLockActiveLocationsAsync(
                _unitOfWork,
                userId,
                model.StartLocationId,
                model.DestinationLocationId,
                ct);

            var existing = await _unitOfWork.TransportNeeds.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return UpdateFailure(ServiceResult.NotFound("Ride need listing not found."));
            }

            await _unitOfWork.TransportNeeds.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted)
            {
                return UpdateFailure(ServiceResult.NotFound("Ride need listing not found."));
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (existing.StartAt <= utcNow)
            {
                return UpdateFailure(
                    ServiceResult.Conflict("Cannot update a ride need after its scheduled departure time."));
            }

            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForNeedAsync(existing.Id, utcNow, ct))
            {
                return UpdateFailure(
                    ServiceResult.Conflict(
                        "Cannot update a ride need that has completed, no-show, or past accepted matches."));
            }

            var acceptedMatch = await _unitOfWork.Transports.GetAcceptedMatchForNeedAsync(existing.Id, ct);
            TransportOffer? lockedLinkedOffer = null;
            if (acceptedMatch != null)
            {
                int? maxAllowedSeats = acceptedMatch.OfferAvailableSeatCount;
                if (acceptedMatch.OfferIsAd)
                {
                    var linkedOffer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(
                        acceptedMatch.TransportOfferId,
                        ct);
                    if (linkedOffer != null)
                    {
                        await _unitOfWork.TransportOffers.LockForUpdateAsync(linkedOffer, ct);
                        if (!linkedOffer.IsDeleted)
                        {
                            lockedLinkedOffer = linkedOffer;
                            var (segmentRemaining, _) = await RideMatchHelper.EvaluatePersistedOfferSegmentAsync(
                                _unitOfWork,
                                linkedOffer,
                                acceptedMatch.PickupStopId,
                                acceptedMatch.DropoffStopId,
                                ct,
                                excludeTransportId: acceptedMatch.TransportId);
                            maxAllowedSeats = segmentRemaining;
                        }
                        else
                        {
                            maxAllowedSeats = null;
                        }
                    }
                    else
                    {
                        maxAllowedSeats = null;
                    }
                }

                if (maxAllowedSeats.HasValue && model.PersonCount > maxAllowedSeats.Value)
                {
                    return UpdateFailure(
                        ServiceResult.Conflict(
                            $"Passenger count cannot exceed the accepted offer's available seat count ({maxAllowedSeats.Value})."));
                }
            }

            var normalizedStartAt = AdFilterParams.ToUtc(model.StartAt);
            if (normalizedStartAt <= utcNow)
            {
                return UpdateFailure(ServiceResult.BadRequest("Departure time must be in the future."));
            }

            var startResult = AdReferenceHelper.ResolvePreLockedUpdatedLocation(
                _unitOfWork,
                userId,
                existing.StartLocation,
                existing.StartLocationId,
                model.StartLocationId,
                preLockedStartLocation,
                model.StartLocation);
            if (!startResult.Found)
            {
                return UpdateFailure(ServiceResult.NotFound("Referenced start location was not found."));
            }

            var destResult = AdReferenceHelper.ResolvePreLockedUpdatedLocation(
                _unitOfWork,
                userId,
                existing.DestinationLocation,
                existing.DestinationLocationId,
                model.DestinationLocationId,
                preLockedDestLocation,
                model.DestinationLocation);
            if (!destResult.Found)
            {
                return UpdateFailure(ServiceResult.NotFound("Referenced destination location was not found."));
            }

            var effectiveStart = startResult.Location ?? existing.StartLocation;
            var effectiveDest = destResult.Location ?? existing.DestinationLocation;
            if (EntityComparisonHelper.AreLocationsIdentical(effectiveStart, effectiveDest))
            {
                return UpdateFailure(
                    ServiceResult.BadRequest(
                        "Start location and destination location cannot be identical.",
                        ApiErrorCode.ValidationFailed));
            }

            var changedFields = new List<string>(5);
            var startTimeChanged = Math.Abs((existing.StartAt - normalizedStartAt).TotalMilliseconds) >= 1;
            if (startTimeChanged)
            {
                if (acceptedMatch != null)
                {
                    var counterpartIds = acceptedMatch.OfferUserId != Guid.Empty
                        ? new[] { acceptedMatch.OfferUserId }
                        : Array.Empty<Guid>();
                    var conflictResult = await RideMatchHelper.ValidateRescheduleScheduleConflictsAsync(
                        _unitOfWork,
                        existing.UserId,
                        counterpartIds,
                        normalizedStartAt,
                        _scheduleConflictWindow,
                        excludeOfferId: null,
                        excludeNeedId: existing.Id,
                        excludeOfferIdForCounterpartDriver: acceptedMatch.OfferIsAd
                            ? acceptedMatch.TransportOfferId
                            : null,
                        "The accepted driver already has an accepted ride overlapping this departure time.",
                        ct);
                    if (conflictResult != null)
                    {
                        return UpdateFailure(conflictResult);
                    }
                }

                changedFields.Add("departureTime");
            }

            if (startResult.Changed)
            {
                changedFields.Add("originLocation");
            }

            if (destResult.Changed)
            {
                changedFields.Add("destinationLocation");
            }

            if (existing.Price != model.Price)
            {
                changedFields.Add("price");
            }

            if (existing.PersonCount != model.PersonCount)
            {
                changedFields.Add("passengerCount");
            }

            var shouldCheckWaitlist = model.PersonCount < existing.PersonCount
                && lockedLinkedOffer != null
                && lockedLinkedOffer.IsAd
                && !lockedLinkedOffer.IsDeleted
                && lockedLinkedOffer.StartAt > utcNow;
            OfferRouteData? waitlistRouteData = null;
            int[] previousLegRemainingSeats = [];
            if (shouldCheckWaitlist)
            {
                waitlistRouteData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(
                    lockedLinkedOffer!.Id,
                    ct);
                var stops = waitlistRouteData?.Stops ?? [];
                var acceptedBefore = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                    lockedLinkedOffer.Id,
                    ct);
                previousLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    lockedLinkedOffer.AvailableSeatCount,
                    stops,
                    acceptedBefore);
            }

            existing.PersonCount = model.PersonCount;
            existing.Price = model.Price;
            existing.Description = model.Description;
            existing.StartAt = normalizedStartAt;
            existing.LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize);
            existing.PetsAllowed = model.PetsAllowed;
            existing.SmokingAllowed = model.SmokingAllowed;
            existing.FlexiblePickup = model.FlexiblePickup;

            if (startResult.Location != null)
            {
                existing.StartLocation = startResult.Location;
                existing.StartLocationId = startResult.Location.Id;
            }

            if (destResult.Location != null)
            {
                existing.DestinationLocation = destResult.Location;
                existing.DestinationLocationId = destResult.Location.Id;
            }

            await _unitOfWork.SaveChangesAsync(ct);

            WaitlistDispatchBatch? waitlistBatch = null;
            if (shouldCheckWaitlist)
            {
                var stops = waitlistRouteData?.Stops ?? [];
                var acceptedAfter = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(
                    lockedLinkedOffer!.Id,
                    ct);
                var currentLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    lockedLinkedOffer.AvailableSeatCount,
                    stops,
                    acceptedAfter);
                if (OfferWaitlistNotificationHelper.HasAnyLegSeatIncrease(previousLegRemainingSeats, currentLegRemainingSeats))
                {
                    waitlistBatch = await OfferWaitlistNotificationHelper.ClaimWaitlistBatchAsync(
                        _unitOfWork,
                        lockedLinkedOffer,
                        waitlistRouteData?.StartLocation.City ?? string.Empty,
                        waitlistRouteData?.DestinationLocation.City ?? string.Empty,
                        stops,
                        currentLegRemainingSeats,
                        utcNow,
                        ct);
                }
            }

            var activeMatches = changedFields.Count > 0
                ? await _unitOfWork.Transports.GetActiveMatchInfosForNeedAsync(existing.Id, ct)
                : (IReadOnlyList<ActiveMatchCascadeInfo>)[];

            var originCity = existing.StartLocation?.City?.Trim() ?? string.Empty;
            var destCity = existing.DestinationLocation?.City?.Trim() ?? string.Empty;
            var routeLabel = !string.IsNullOrWhiteSpace(originCity) && !string.IsNullOrWhiteSpace(destCity)
                ? $"{originCity} → {destCity}"
                : "your ride";

            return (
                Result: ServiceResult.Ok(),
                MaterialChanged: changedFields.Count > 0,
                RouteLabel: routeLabel,
                ChangedFieldsSummary: string.Join(", ", changedFields),
                ActiveMatches: activeMatches,
                WaitlistBatch: waitlistBatch);
        }, cancellationToken);

        if (!updateState.Result.IsSuccess)
        {
            return updateState.Result;
        }

        if (updateState.MaterialChanged && updateState.ActiveMatches.Count > 0)
        {
            await _matchLifecycleService.NotifyMaterialRideUpdateAsync(
                updateState.ActiveMatches,
                userId,
                $"/transportneeds/{id}",
                updateState.RouteLabel,
                updateState.ChangedFieldsSummary,
                CancellationToken.None);
        }

        await OfferWaitlistNotificationHelper.DispatchWaitlistNotificationsSafelyAsync(
            _notificationService,
            _logger,
            updateState.WaitlistBatch);

        return updateState.Result;
    }

    private static (
        ServiceResult Result,
        bool MaterialChanged,
        string RouteLabel,
        string ChangedFieldsSummary,
        IReadOnlyList<ActiveMatchCascadeInfo> ActiveMatches,
        WaitlistDispatchBatch? WaitlistBatch) UpdateFailure(ServiceResult result) =>
        (result, false, string.Empty, string.Empty, [], null);

    public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteAsync(id, userId, request: null, cancellationToken);

    public async Task<ServiceResult> DeleteAsync(
        Guid id,
        Guid userId,
        CancelTransportRequest? request,
        CancellationToken cancellationToken = default)
    {
        var deleteState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var need = await _unitOfWork.TransportNeeds.GetByIdForDeleteAsync(id, userId, ct);
            if (need == null)
            {
                return (
                    Result: ServiceResult.NotFound("Ride need listing not found."),
                    Cascade: MatchCascadeResult.Empty);
            }

            await _unitOfWork.TransportNeeds.LockForUpdateAsync(need, ct);
            if (need.IsDeleted)
            {
                return (
                    Result: ServiceResult.NotFound("Ride need listing not found."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForNeedAsync(need.Id, utcNow, ct))
            {
                return (
                    Result: ServiceResult.Conflict(
                        "Cannot delete a ride need that has completed, no-show, or past accepted matches."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var activeMatches = await _unitOfWork.Transports.GetCancellableMatchInfosForNeedAsync(need.Id, utcNow, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                need.UserId,
                "Ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                cancelledAtUtc: utcNow,
                customCancellationReason: request?.Reason,
                attributeToOwner: true,
                ct);

            _unitOfWork.TransportNeeds.Remove(need);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Result: ServiceResult.Ok(), Cascade: cascade);
        }, cancellationToken);

        if (!deleteState.Result.IsSuccess)
        {
            return deleteState.Result;
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(deleteState.Cascade, CancellationToken.None);
        return deleteState.Result;
    }

    public Task<ServiceResult> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteScheduleAsync(scheduleId, userId, request: null, cancellationToken);

    public async Task<ServiceResult> DeleteScheduleAsync(
        Guid scheduleId,
        Guid userId,
        CancelTransportRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (scheduleId == Guid.Empty)
        {
            return ServiceResult.NotFound("No future occurrences found for this schedule.");
        }

        var cascadeState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var needs = await _unitOfWork.TransportNeeds.GetFutureByScheduleForDeleteAsync(
                scheduleId,
                userId,
                utcNow,
                ct);
            if (needs.Count == 0)
            {
                return (
                    Result: ServiceResult.NotFound("No future occurrences found for this schedule."),
                    Cascade: MatchCascadeResult.Empty);
            }

            foreach (var need in needs.OrderBy(n => n.Id))
            {
                await _unitOfWork.TransportNeeds.LockForUpdateAsync(need, ct);
            }

            var activeNeeds = needs
                .Where(n => !n.IsDeleted && n.IsAd && n.StartAt > utcNow)
                .ToList();
            if (activeNeeds.Count == 0)
            {
                return (
                    Result: ServiceResult.NotFound("No future occurrences found for this schedule."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var needIds = activeNeeds.Select(n => n.Id).ToArray();
            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForNeedsAsync(needIds, utcNow, ct))
            {
                return (
                    Result: ServiceResult.Conflict(
                        "Cannot delete a ride schedule that has completed, no-show, or past accepted matches."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForNeedsAsync(needIds, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                userId,
                "Recurring ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                cancelledAtUtc: utcNow,
                customCancellationReason: request?.Reason,
                attributeToOwner: true,
                ct);

            _unitOfWork.TransportNeeds.RemoveRange(activeNeeds);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Result: ServiceResult.Ok(), Cascade: cascade);
        }, cancellationToken);

        if (!cascadeState.Result.IsSuccess)
        {
            return cascadeState.Result;
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(cascadeState.Cascade, CancellationToken.None);
        return cascadeState.Result;
    }
}