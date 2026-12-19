using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Services;

public class TransportOfferService : ITransportOfferService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISavedAlertService _savedAlertService;
    private readonly IMatchLifecycleService _matchLifecycleService;
    private readonly ILogger<TransportOfferService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly INotificationService? _notificationService;
    private readonly IUserBlockPolicy _userBlockPolicy;
    private readonly TimeSpan _scheduleConflictWindow;

    public TransportOfferService(
        IUnitOfWork unitOfWork,
        ISavedAlertService savedAlertService,
        IMatchLifecycleService matchLifecycleService,
        ILogger<TransportOfferService> logger,
        TimeProvider? timeProvider = null,
        IRealtimeNotifier? realtimeNotifier = null,
        INotificationService? notificationService = null,
        IUserBlockPolicy? userBlockPolicy = null,
        ScheduleConflictOptions? scheduleConflictOptions = null)
    {
        _unitOfWork = unitOfWork;
        _savedAlertService = savedAlertService;
        _matchLifecycleService = matchLifecycleService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _notificationService = notificationService;
        _userBlockPolicy = userBlockPolicy ?? new UserBlockPolicy(unitOfWork);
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
        return _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(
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
        return _unitOfWork.TransportOffers.GetPagedUserAdsAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            status,
            cancellationToken);
    }

    public async Task<ServiceResult<TransportOfferModel>> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
        if (offer == null)
        {
            return ServiceResult.NotFound<TransportOfferModel>("Ride offer listing not found.");
        }

        if (viewerUserId.HasValue
            && !offer.IsOwner
            && offer.UserId != viewerUserId.Value
            && offer.InstantBookEnabled)
        {
            var (isEligible, ineligibleReason) = await InstantBookEligibilityHelper.EvaluateViewerEligibilityAsync(
                _unitOfWork,
                viewerUserId.Value,
                offer.InstantBookVerifiedOnly,
                offer.InstantBookMinRating,
                offer.InstantBookExcludeRecentNoShows,
                _timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken);
            offer.InstantBookEligible = isEligible;
            offer.InstantBookIneligibleReason = ineligibleReason;
        }

        return ServiceResult.Ok(offer);
    }

    public async Task<TransportOfferModel?> CreateAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var result = await CreateResultAsync(model, userId, cancellationToken);
        return result.IsSuccess ? result.Data : null;
    }

    public async Task<ServiceResult<TransportOfferModel>> CreateResultAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var eligibilityError = await AdReferenceHelper.ValidateAdPostingEligibilityAsync<TransportOfferModel>(
            _unitOfWork,
            userId,
            utcNow,
            "You must verify your email address before posting a ride offer.",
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
                    Dto: (TransportOfferModel?)null,
                    Error: ServiceResult.NotFound<TransportOfferModel>("Referenced location or vehicle was not found."),
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            if (AdReferenceHelper.AreResolvedLocationsIdentical(
                    locationCheck.StartLocation,
                    model.StartLocationId.HasValue ? null : model.StartLocation,
                    locationCheck.DestinationLocation,
                    model.DestinationLocationId.HasValue ? null : model.DestinationLocation))
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: ServiceResult.BadRequest<TransportOfferModel>(
                        "Start location and destination location cannot be identical.",
                        ApiErrorCode.ValidationFailed),
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            if (model.VehicleId.HasValue)
            {
                var vehicle = await AdReferenceHelper.LockActiveVehicleAsync(
                    _unitOfWork,
                    model.VehicleId.Value,
                    userId,
                    ct);
                if (vehicle == null)
                {
                    return (
                        Dto: (TransportOfferModel?)null,
                        Error: ServiceResult.NotFound<TransportOfferModel>("Referenced location or vehicle was not found."),
                        MatchOccurrences: (List<AlertMatchOccurrence>?)null);
                }
            }

            var userInactiveError = await AdReferenceHelper.LockAndEnsureActingUserActiveAsync<TransportOfferModel>(
                _unitOfWork,
                userId,
                ct);
            if (userInactiveError != null)
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: userInactiveError,
                    MatchOccurrences: (List<AlertMatchOccurrence>?)null);
            }

            var occurrences = OccurrenceHelper.BuildOccurrences(model.StartAt, model.RecurrenceDates);
            Schedule? schedule = null;
            if (occurrences.Count > 1)
            {
                var scheduleName = string.IsNullOrWhiteSpace(model.ScheduleName)
                    ? $"Recurring offer ({occurrences.Count})"
                    : model.ScheduleName.Trim();
                schedule = _unitOfWork.AddSchedule(new Schedule { Name = scheduleName });
            }

            var sharedStartLocation = model.StartLocationId.HasValue
                ? null
                : model.StartLocation?.ToEntity(userId, isSnapshot: model.SaveStartLocationToProfile != true);
            var sharedDestLocation = model.DestinationLocationId.HasValue
                ? null
                : model.DestinationLocation?.ToEntity(userId, isSnapshot: model.SaveDestinationLocationToProfile != true);
            var sharedVehicle = model.VehicleId.HasValue
                ? null
                : model.Vehicle?.ToEntity(userId, isSnapshot: model.SaveVehicleToProfile != true);

            TransportOffer? primary = null;
            var createdEntities = new List<TransportOffer>(occurrences.Count);
            foreach (var occurrenceStart in occurrences)
            {
                var entity = new TransportOffer
                {
                    UserId = userId,
                    StartLocationId = model.StartLocationId ?? Guid.Empty,
                    DestinationLocationId = model.DestinationLocationId ?? Guid.Empty,
                    VehicleId = model.VehicleId ?? Guid.Empty,
                    StartLocation = sharedStartLocation,
                    DestinationLocation = sharedDestLocation,
                    StopLocations = DomainMappings.BuildStopEntities(model.StopLocations),
                    Vehicle = sharedVehicle,
                    Schedule = schedule,
                    AvailableSeatCount = model.AvailableSeatCount,
                    Price = model.Price,
                    IsAd = model.IsAd,
                    Description = model.Description,
                    StartAt = occurrenceStart,
                    LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize),
                    PetsAllowed = model.PetsAllowed,
                    SmokingAllowed = model.SmokingAllowed,
                    FlexiblePickup = model.FlexiblePickup
                };
                entity.ConfigureInstantBook(InstantBookPolicy.Create(
                    model.InstantBookEnabled,
                    model.InstantBookVerifiedOnly,
                    model.InstantBookExcludeRecentNoShows,
                    model.InstantBookMinRating));
                entity.ConfigurePayment(
                    model.Price,
                    PaymentMethodHelper.ParseMethods(model.AcceptedPaymentMethods),
                    model.PaymentInstructions);

                var added = _unitOfWork.TransportOffers.Add(entity);
                createdEntities.Add(added);
                primary ??= added;
            }

            await _unitOfWork.SaveChangesAsync(ct);
            var dto = await _unitOfWork.TransportOffers.GetDtoByIdAsync(primary!.Id, userId, ct)
                      ?? primary.ToDto();
            var matchOccurrences = model.IsAd
                ? createdEntities.Select(e => new AlertMatchOccurrence(e.Id, e.StartAt)).ToList()
                : null;

            return (Dto: (TransportOfferModel?)dto, Error: (ServiceResult<TransportOfferModel>?)null, MatchOccurrences: matchOccurrences);
        }, cancellationToken);

        if (created.Error != null)
        {
            return created.Error;
        }

        if (created.Dto == null)
        {
            return ServiceResult.NotFound<TransportOfferModel>("Referenced location or vehicle was not found.");
        }

        if (model.IsAd && created.MatchOccurrences != null)
        {
            await NotifyMatchingAlertsForOfferAsync(created.Dto, userId, created.MatchOccurrences);
        }

        return ServiceResult.Ok(created.Dto);
    }

    public async Task<ServiceResult<TransportOfferModel>> CloneAsync(
        Guid id,
        CloneTransportAdRequest request,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var eligibilityError = await AdReferenceHelper.ValidateAdPostingEligibilityAsync<TransportOfferModel>(
            _unitOfWork,
            userId,
            utcNow,
            "You must verify your email address before posting a ride offer.",
            cancellationToken);
        if (eligibilityError != null)
        {
            return eligibilityError;
        }

        var normalizedStartAt = AdFilterParams.ToUtc(request.StartAt);
        if (normalizedStartAt <= utcNow)
        {
            return ServiceResult.BadRequest<TransportOfferModel>(
                "Departure time must be in the future.",
                ApiErrorCode.ValidationFailed);
        }

        var cloned = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var source = await _unitOfWork.TransportOffers.GetByIdForCloneAsync(id, ct);
            if (source == null || !source.IsAd)
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: ServiceResult.NotFound<TransportOfferModel>("Ride offer listing not found."));
            }

            if (source.UserId != userId)
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: ServiceResult.Forbidden<TransportOfferModel>("You can only clone your own ride offer listings."));
            }

            if (source.StartLocation == null || source.DestinationLocation == null || source.Vehicle == null)
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: ServiceResult.BadRequest<TransportOfferModel>("Source listing is missing required route or vehicle details."));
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
            var (vehicleId, vehicleSnapshot) = await AdReferenceHelper.LockAndResolveClonedVehicleAsync(
                _unitOfWork,
                source.Vehicle,
                userId,
                ct);

            var userInactiveError = await AdReferenceHelper.LockAndEnsureActingUserActiveAsync<TransportOfferModel>(
                _unitOfWork,
                userId,
                ct);
            if (userInactiveError != null)
            {
                return (
                    Dto: (TransportOfferModel?)null,
                    Error: userInactiveError);
            }

            var entity = source.CloneAsActiveAd(
                userId,
                normalizedStartAt,
                request.ReverseRoute,
                request.CopyStopLocations,
                startLocationId,
                startLocationSnapshot,
                destLocationId,
                destLocationSnapshot,
                vehicleId,
                vehicleSnapshot);

            var added = _unitOfWork.TransportOffers.Add(entity);
            await _unitOfWork.SaveChangesAsync(ct);

            var dto = await _unitOfWork.TransportOffers.GetDtoByIdAsync(added.Id, userId, ct)
                      ?? added.ToDto();
            return (Dto: (TransportOfferModel?)dto, Error: (ServiceResult<TransportOfferModel>?)null);
        }, cancellationToken);

        if (cloned.Error != null)
        {
            return cloned.Error;
        }

        if (cloned.Dto == null)
        {
            return ServiceResult.NotFound<TransportOfferModel>("Ride offer listing not found.");
        }

        await NotifyMatchingAlertsForOfferAsync(
            cloned.Dto,
            userId,
            [new AlertMatchOccurrence(cloned.Dto.Id, cloned.Dto.StartAt)]);

        return ServiceResult.Ok(cloned.Dto);
    }

    private async Task NotifyMatchingAlertsForOfferAsync(
        TransportOfferModel dto,
        Guid userId,
        List<AlertMatchOccurrence> matchOccurrences)
    {
        var originCity = dto.StartLocation?.City ?? string.Empty;
        var destinationCity = dto.DestinationLocation?.City ?? string.Empty;
        var stopLocations = (dto.StopLocations ?? [])
            .OrderBy(s => s.OrderIndex)
            .Select(s => new RouteStopInfo(
                s.Id ?? Guid.Empty,
                s.OrderIndex,
                s.City,
                s.Address,
                s.Latitude,
                s.Longitude,
                s.EstimatedOffsetMinutes,
                s.PriceFromStart))
            .ToList();
        try
        {
            await _savedAlertService.NotifyMatchingAlertsAsync(
                new AlertMatchContext(
                    EAlertAdType.Offer,
                    userId,
                    originCity,
                    destinationCity,
                    dto.Price,
                    dto.AvailableSeatCount,
                    matchOccurrences,
                    RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
                    dto.PetsAllowed,
                    dto.SmokingAllowed,
                    dto.FlexiblePickup,
                    dto.StartLocation?.Latitude,
                    dto.StartLocation?.Longitude,
                    dto.DestinationLocation?.Latitude,
                    dto.DestinationLocation?.Longitude,
                    stopLocations),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Saved alert matching failed for created transport offer {TransportOfferId}.", dto.Id);
        }
    }

    public async Task<ServiceResult> UpdateAsync(Guid id, UpdateTransportOfferRequest model, Guid userId, CancellationToken cancellationToken = default)
    {
        var updateState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Lock referenced saved Location(s) (in deterministic ID order) and Vehicle BEFORE locking
            // TransportOffer to match CopyOnWriteSnapshotHelper's Location/Vehicle -> TransportNeed -> TransportOffer order.
            var (preLockedStartLocation, preLockedDestLocation) = await AdReferenceHelper.TryLockActiveLocationsAsync(
                _unitOfWork,
                userId,
                model.StartLocationId,
                model.DestinationLocationId,
                ct);
            var preLockedVehicle = model.VehicleId.HasValue
                ? await AdReferenceHelper.LockActiveVehicleAsync(_unitOfWork, model.VehicleId.Value, userId, ct)
                : null;

            var existing = await _unitOfWork.TransportOffers.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return UpdateFailure(ServiceResult.NotFound("Ride offer listing not found."));
            }

            await _unitOfWork.TransportOffers.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted)
            {
                return UpdateFailure(ServiceResult.NotFound("Ride offer listing not found."));
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (existing.StartAt <= utcNow)
            {
                return UpdateFailure(
                    ServiceResult.Conflict("Cannot update a ride offer after its scheduled departure time."));
            }

            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForOfferAsync(existing.Id, utcNow, ct))
            {
                return UpdateFailure(
                    ServiceResult.Conflict(
                        "Cannot update a ride offer that has completed, no-show, or past accepted matches."));
            }

            var activeExistingStops = existing.StopLocations?
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .ToList() ?? new List<TransportOfferStop>();
            var activeStopInfos = activeExistingStops
                .Select(s => new RouteStopInfo(
                    s.Id,
                    s.OrderIndex,
                    s.City,
                    s.Address,
                    s.Coordinates?.Latitude,
                    s.Coordinates?.Longitude,
                    s.EstimatedOffsetMinutes,
                    s.PriceFromStart))
                .ToList();
            var acceptedSegments = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(existing.Id, ct);
            var activeSegments = await _unitOfWork.Transports.GetActiveBookedSegmentsForOfferAsync(existing.Id, ct);
            var protectedSegments = activeSegments.Count > 0 ? activeSegments : acceptedSegments;
            var previousLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                existing.AvailableSeatCount,
                activeStopInfos,
                acceptedSegments);
            var legOccupiedAtCurrentOrder = MultiStopRouteHelper.ComputeLegOccupiedSeats(
                activeStopInfos,
                acceptedSegments);
            var maxOccupiedSeats = legOccupiedAtCurrentOrder.Length > 0
                ? legOccupiedAtCurrentOrder.Max()
                : 0;
            if (model.AvailableSeatCount < maxOccupiedSeats)
            {
                return UpdateFailure(
                    ServiceResult.Conflict(
                        $"Available seat count cannot be reduced below currently accepted seats ({maxOccupiedSeats})."));
            }

            var stopLocationsChanged = HasStopLocationsChanged(activeExistingStops, model.StopLocations);
            if (stopLocationsChanged)
            {
                var stopValidationError = ValidateStopUpdatesAgainstBookings(
                    activeExistingStops,
                    model.StopLocations,
                    protectedSegments,
                    acceptedSegments,
                    model.AvailableSeatCount);
                if (stopValidationError != null)
                {
                    return UpdateFailure(stopValidationError);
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

            var vehicleResult = AdReferenceHelper.ResolvePreLockedUpdatedVehicle(
                _unitOfWork,
                userId,
                existing.Vehicle,
                existing.VehicleId,
                model.VehicleId,
                preLockedVehicle,
                model.Vehicle);
            if (!vehicleResult.Found)
            {
                return UpdateFailure(ServiceResult.NotFound("Referenced vehicle was not found."));
            }

            var changedFields = new List<string>(5);
            var startTimeChanged = Math.Abs((existing.StartAt - normalizedStartAt).TotalMilliseconds) >= 1;
            if (startTimeChanged)
            {
                var acceptedMatches = await _unitOfWork.Transports.GetAcceptedOfferMatchesAsync(existing.Id, ct);
                if (acceptedMatches.Count > 0)
                {
                    var conflictResult = await RideMatchHelper.ValidateRescheduleScheduleConflictsAsync(
                        _unitOfWork,
                        existing.UserId,
                        acceptedMatches.Select(m => m.PassengerUserId),
                        normalizedStartAt,
                        _scheduleConflictWindow,
                        excludeOfferId: existing.Id,
                        excludeNeedId: null,
                        excludeOfferIdForCounterpartDriver: null,
                        "An accepted passenger already has an accepted ride overlapping this departure time.",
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

            if (vehicleResult.Changed)
            {
                changedFields.Add("vehicle");
            }

            if (stopLocationsChanged)
            {
                changedFields.Add("intermediateStops");
            }

            existing.AvailableSeatCount = model.AvailableSeatCount;
            existing.Price = model.Price;
            existing.ConfigurePayment(
                model.Price,
                PaymentMethodHelper.ParseMethods(model.AcceptedPaymentMethods),
                model.PaymentInstructions);
            existing.Description = model.Description;
            existing.StartAt = normalizedStartAt;
            existing.LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize);
            existing.PetsAllowed = model.PetsAllowed;
            existing.SmokingAllowed = model.SmokingAllowed;
            existing.FlexiblePickup = model.FlexiblePickup;
            existing.ConfigureInstantBook(InstantBookPolicy.Create(
                model.InstantBookEnabled,
                model.InstantBookVerifiedOnly,
                model.InstantBookExcludeRecentNoShows,
                model.InstantBookMinRating));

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

            if (vehicleResult.Vehicle != null)
            {
                existing.Vehicle = vehicleResult.Vehicle;
                existing.VehicleId = vehicleResult.Vehicle.Id;
            }

            if (stopLocationsChanged)
            {
                ApplyStopUpdatesInPlace(existing, activeExistingStops, model.StopLocations);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            var updatedActiveStopInfos = stopLocationsChanged
                ? existing.StopLocations?
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new RouteStopInfo(
                        s.Id,
                        s.OrderIndex,
                        s.City,
                        s.Address,
                        s.Coordinates?.Latitude,
                        s.Coordinates?.Longitude,
                        s.EstimatedOffsetMinutes,
                        s.PriceFromStart))
                    .ToList() ?? activeStopInfos
                : activeStopInfos;

            if (startTimeChanged || stopLocationsChanged)
            {
                await _unitOfWork.Transports.UpdateOfferActiveEstimatedPickupsAsync(
                    existing.Id,
                    normalizedStartAt,
                    updatedActiveStopInfos,
                    ct);
            }

            var activeMatches = changedFields.Count > 0
                ? await _unitOfWork.Transports.GetActiveMatchInfosForOfferAsync(existing.Id, ct)
                : (IReadOnlyList<ActiveMatchCascadeInfo>)[];

            var originCity = existing.StartLocation?.City?.Trim() ?? string.Empty;
            var destCity = existing.DestinationLocation?.City?.Trim() ?? string.Empty;
            var routeLabel = !string.IsNullOrWhiteSpace(originCity) && !string.IsNullOrWhiteSpace(destCity)
                ? $"{originCity} → {destCity}"
                : "your ride";

            var currentLegRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                existing.AvailableSeatCount,
                updatedActiveStopInfos,
                acceptedSegments);

            WaitlistDispatchBatch? waitlistBatch = null;
            if (OfferWaitlistNotificationHelper.HasAnyLegSeatIncrease(previousLegRemainingSeats, currentLegRemainingSeats))
            {
                waitlistBatch = await OfferWaitlistNotificationHelper.ClaimWaitlistBatchAsync(
                    _unitOfWork,
                    existing,
                    originCity,
                    destCity,
                    updatedActiveStopInfos,
                    currentLegRemainingSeats,
                    utcNow,
                    ct);
            }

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
                $"/transportoffers/{id}",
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

    private static bool HasStopLocationsChanged(
        List<TransportOfferStop> existing,
        IReadOnlyList<StopLocationModel>? incoming)
    {
        var orderedIncoming = incoming?
            .OrderBy(s => s.OrderIndex)
            .ToList() ?? new List<StopLocationModel>();

        if (existing.Count != orderedIncoming.Count)
        {
            return true;
        }

        for (var i = 0; i < existing.Count; i++)
        {
            var e = existing[i];
            var inc = orderedIncoming[i];
            var incCity = inc.City.Trim();
            var incAddress = string.IsNullOrWhiteSpace(inc.Address) ? null : inc.Address.Trim();

            if ((inc.Id.HasValue && inc.Id.Value != Guid.Empty && e.Id != inc.Id.Value)
                || !string.Equals(e.City, incCity, StringComparison.Ordinal)
                || !string.Equals(e.Address, incAddress, StringComparison.Ordinal)
                || e.Coordinates?.Latitude != inc.Latitude
                || e.Coordinates?.Longitude != inc.Longitude
                || e.EstimatedOffsetMinutes != inc.EstimatedOffsetMinutes
                || e.PriceFromStart != inc.PriceFromStart)
            {
                return true;
            }
        }

        return false;
    }

    private static ServiceResult? ValidateStopUpdatesAgainstBookings(
        List<TransportOfferStop> activeExistingStops,
        IReadOnlyList<StopLocationModel>? incoming,
        IReadOnlyList<BookedSegmentInfo> protectedSegments,
        IReadOnlyList<BookedSegmentInfo> acceptedSegments,
        int availableSeatCount)
    {
        var orderedIncoming = incoming?
            .OrderBy(s => s.OrderIndex)
            .ToList() ?? new List<StopLocationModel>();
        var existingById = activeExistingStops.ToDictionary(s => s.Id);
        var seenIds = new HashSet<Guid>();

        foreach (var inc in orderedIncoming)
        {
            if (inc.Id.HasValue && inc.Id.Value != Guid.Empty)
            {
                if (!seenIds.Add(inc.Id.Value))
                {
                    return ServiceResult.BadRequest("Duplicate stop identifiers are not allowed.");
                }

                if (!existingById.ContainsKey(inc.Id.Value))
                {
                    return ServiceResult.BadRequest("Referenced stop location was not found on this offer.");
                }
            }
        }

        if (protectedSegments.Count == 0 && acceptedSegments.Count == 0)
        {
            return null;
        }

        var nextRouteInfos = new List<RouteStopInfo>(orderedIncoming.Count);
        for (var i = 0; i < orderedIncoming.Count; i++)
        {
            var inc = orderedIncoming[i];
            nextRouteInfos.Add(new RouteStopInfo(
                inc.Id ?? Guid.Empty,
                i,
                inc.City.Trim(),
                string.IsNullOrWhiteSpace(inc.Address) ? null : inc.Address.Trim(),
                inc.Latitude,
                inc.Longitude,
                inc.EstimatedOffsetMinutes,
                inc.PriceFromStart));
        }

        foreach (var segment in protectedSegments)
        {
            if (segment.PickupStopId.HasValue && !seenIds.Contains(segment.PickupStopId.Value))
            {
                return ServiceResult.Conflict(
                    "Cannot remove intermediate stops that are referenced by active bookings.");
            }

            if (segment.DropoffStopId.HasValue && !seenIds.Contains(segment.DropoffStopId.Value))
            {
                return ServiceResult.Conflict(
                    "Cannot remove intermediate stops that are referenced by active bookings.");
            }

            var (_, _, resolutionError) = MultiStopRouteHelper.ResolveSegmentBounds(
                nextRouteInfos,
                segment.PickupStopId,
                segment.DropoffStopId);
            if (resolutionError != SegmentResolutionError.None)
            {
                return ServiceResult.Conflict(
                    "Cannot reorder intermediate stops in a way that invalidates active bookings.");
            }
        }

        if (acceptedSegments.Count > 0)
        {
            var nextLegOccupied = MultiStopRouteHelper.ComputeLegOccupiedSeats(nextRouteInfos, acceptedSegments);
            var maxOccupiedUnderNewOrder = nextLegOccupied.Length > 0 ? nextLegOccupied.Max() : 0;
            if (maxOccupiedUnderNewOrder > availableSeatCount)
            {
                return ServiceResult.Conflict(
                    $"Cannot reorder intermediate stops because accepted bookings on an overlapping leg ({maxOccupiedUnderNewOrder} seats) would exceed available seat count ({availableSeatCount}).");
            }
        }

        return null;
    }

    private void ApplyStopUpdatesInPlace(
        TransportOffer existing,
        List<TransportOfferStop> activeExistingStops,
        IReadOnlyList<StopLocationModel>? incoming)
    {
        var orderedIncoming = incoming?
            .OrderBy(s => s.OrderIndex)
            .ToList() ?? new List<StopLocationModel>();
        var existingById = activeExistingStops.ToDictionary(s => s.Id);
        var keptIds = new HashSet<Guid>();

        existing.StopLocations ??= new List<TransportOfferStop>();

        for (var i = 0; i < orderedIncoming.Count; i++)
        {
            var inc = orderedIncoming[i];
            var city = inc.City.Trim();
            var address = string.IsNullOrWhiteSpace(inc.Address) ? null : inc.Address.Trim();

            if (inc.Id.HasValue && existingById.TryGetValue(inc.Id.Value, out var tracked))
            {
                keptIds.Add(tracked.Id);
                tracked.OrderIndex = i;
                tracked.City = city;
                tracked.Address = address;
                tracked.Coordinates = GeoPoint.FromNullable(inc.Latitude, inc.Longitude);
                tracked.EstimatedOffsetMinutes = inc.EstimatedOffsetMinutes;
                tracked.PriceFromStart = inc.PriceFromStart;
            }
            else
            {
                var added = inc.ToEntity(i);
                added.TransportOfferId = existing.Id;
                existing.StopLocations.Add(added);
            }
        }

        var removedStops = activeExistingStops
            .Where(s => !keptIds.Contains(s.Id))
            .ToList();
        if (removedStops.Count > 0)
        {
            _unitOfWork.TransportOffers.RemoveStopLocations(removedStops);
        }
    }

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
            var offer = await _unitOfWork.TransportOffers.GetByIdForDeleteAsync(id, userId, ct);
            if (offer == null)
            {
                return (
                    Result: ServiceResult.NotFound("Ride offer listing not found."),
                    Cascade: MatchCascadeResult.Empty);
            }

            await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, ct);
            if (offer.IsDeleted)
            {
                return (
                    Result: ServiceResult.NotFound("Ride offer listing not found."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForOfferAsync(offer.Id, utcNow, ct))
            {
                return (
                    Result: ServiceResult.Conflict(
                        "Cannot delete a ride offer that has completed, no-show, or past accepted matches."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var activeMatches = await _unitOfWork.Transports.GetCancellableMatchInfosForOfferAsync(offer.Id, utcNow, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                offer.UserId,
                "Ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                cancelledAtUtc: utcNow,
                customCancellationReason: request?.Reason,
                attributeToOwner: true,
                ct);

            if (offer.StopLocations != null && offer.StopLocations.Count > 0)
            {
                _unitOfWork.TransportOffers.RemoveStopLocations(offer.StopLocations.Where(s => !s.IsDeleted));
            }
            await _unitOfWork.OfferWaitlists.SoftDeleteByOfferIdsAsync([offer.Id], utcNow, ct);
            _unitOfWork.TransportOffers.Remove(offer);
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
            var offers = await _unitOfWork.TransportOffers.GetFutureByScheduleForDeleteAsync(
                scheduleId,
                userId,
                utcNow,
                ct);
            if (offers.Count == 0)
            {
                return (
                    Result: ServiceResult.NotFound("No future occurrences found for this schedule."),
                    Cascade: MatchCascadeResult.Empty);
            }

            foreach (var offer in offers.OrderBy(o => o.Id))
            {
                await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, ct);
            }

            var activeOffers = offers
                .Where(o => !o.IsDeleted && o.IsAd && o.StartAt > utcNow)
                .ToList();
            if (activeOffers.Count == 0)
            {
                return (
                    Result: ServiceResult.NotFound("No future occurrences found for this schedule."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var offerIds = activeOffers.Select(o => o.Id).ToArray();
            if (await _unitOfWork.Transports.HasHistoricalOrPastAcceptedMatchForOffersAsync(offerIds, utcNow, ct))
            {
                return (
                    Result: ServiceResult.Conflict(
                        "Cannot delete a ride schedule that has completed, no-show, or past accepted matches."),
                    Cascade: MatchCascadeResult.Empty);
            }

            var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForOffersAsync(offerIds, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                userId,
                "Recurring ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                cancelledAtUtc: utcNow,
                customCancellationReason: request?.Reason,
                attributeToOwner: true,
                ct);

            foreach (var offer in activeOffers)
            {
                if (offer.StopLocations != null && offer.StopLocations.Count > 0)
                {
                    _unitOfWork.TransportOffers.RemoveStopLocations(offer.StopLocations.Where(s => !s.IsDeleted));
                }
            }
            await _unitOfWork.OfferWaitlists.SoftDeleteByOfferIdsAsync(offerIds, utcNow, ct);
            _unitOfWork.TransportOffers.RemoveRange(activeOffers);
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

    public async Task<ServiceResult<LiveLocationModel>> UpdateLiveLocationAsync(
        Guid id,
        UpdateLiveLocationRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        if (request == null
            || !LiveDriverLocation.IsValidCoordinate(request.Latitude, request.Longitude)
            || !LiveDriverLocation.IsValidHeading(request.Heading))
        {
            return ServiceResult.BadRequest<LiveLocationModel>(
                "Valid finite Latitude (-90..90), Longitude (-180..180), and optional Heading (0..360) are required.");
        }

        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var gate = await ValidateLiveLocationAccessAsync(id, actingUserId, ct);
            if (gate.Failure != null)
            {
                return (
                    Failure: gate.Failure.ToFailure<LiveLocationModel>(),
                    Location: (LiveDriverLocation?)null,
                    PassengerIds: Array.Empty<Guid>());
            }

            var offer = gate.Offer!;
            var utcNow = gate.UtcNow;
            var maxWindowEnd = gate.ActiveMatches.Max(m => m.StartAtUtc) + LiveDriverLocation.AfterDepartureGraceWindow;
            var location = LiveDriverLocation.Create(
                request.Latitude,
                request.Longitude,
                request.Heading,
                utcNow,
                maxWindowEnd);

            offer.UpdateLiveLocation(location);
            await _unitOfWork.SaveChangesAsync(ct);

            var passengerIds = gate.ActiveMatches
                .Select(m => m.PassengerUserId)
                .Where(pid => pid != actingUserId)
                .Distinct()
                .ToArray();

            return (
                Failure: (ServiceResult<LiveLocationModel>?)null,
                Location: (LiveDriverLocation?)location,
                PassengerIds: passengerIds);
        }, cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var committed = outcome.Location!;
        await BroadcastRideLocationUpdatedSafelyAsync(
            outcome.PassengerIds,
            new RideLocationUpdatedEvent(
                id,
                IsActive: true,
                committed.Latitude,
                committed.Longitude,
                committed.Heading,
                committed.UpdatedAtUtc,
                committed.ExpiresAtUtc));

        return ServiceResult.Ok(new LiveLocationModel
        {
            Latitude = committed.Latitude,
            Longitude = committed.Longitude,
            Heading = committed.Heading,
            UpdatedAtUtc = committed.UpdatedAtUtc,
            ExpiresAtUtc = committed.ExpiresAtUtc
        });
    }

    public async Task<ServiceResult> StopLiveLocationAsync(
        Guid id,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var gate = await ValidateLiveLocationAccessAsync(id, actingUserId, ct);
            if (gate.Failure != null)
            {
                return (
                    Result: gate.Failure,
                    WasSharing: false,
                    UtcNow: gate.UtcNow,
                    PassengerIds: Array.Empty<Guid>());
            }

            var offer = gate.Offer!;
            var wasSharing = offer.LiveLatitude.HasValue
                             || offer.LiveLongitude.HasValue
                             || offer.LiveLocationUpdatedAtUtc.HasValue
                             || offer.LiveLocationExpiresAtUtc.HasValue;

            if (wasSharing)
            {
                offer.ClearLiveLocation();
                await _unitOfWork.SaveChangesAsync(ct);
            }

            var passengerIds = gate.ActiveMatches
                .Select(m => m.PassengerUserId)
                .Where(pid => pid != actingUserId)
                .Distinct()
                .ToArray();

            return (
                Result: ServiceResult.Ok(),
                WasSharing: wasSharing,
                UtcNow: gate.UtcNow,
                PassengerIds: passengerIds);
        }, cancellationToken);

        if (!outcome.Result.IsSuccess)
        {
            return outcome.Result;
        }

        if (outcome.WasSharing)
        {
            await BroadcastRideLocationUpdatedSafelyAsync(
                outcome.PassengerIds,
                new RideLocationUpdatedEvent(
                    id,
                    IsActive: false,
                    Latitude: null,
                    Longitude: null,
                    Heading: null,
                    UpdatedAtUtc: outcome.UtcNow,
                    ExpiresAtUtc: null));
        }

        return ServiceResult.Ok();
    }

    private async Task<(
        ServiceResult? Failure,
        TransportOffer? Offer,
        IReadOnlyList<AcceptedOfferMatchInfo> ActiveMatches,
        DateTime UtcNow)> ValidateLiveLocationAccessAsync(
        Guid offerId,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        var offer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(offerId, cancellationToken);
        if (offer == null)
        {
            return (ServiceResult.NotFound("Ride offer listing not found."), null, Array.Empty<AcceptedOfferMatchInfo>(), default);
        }

        await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, cancellationToken);
        if (offer.IsDeleted)
        {
            return (ServiceResult.NotFound("Ride offer listing not found."), null, Array.Empty<AcceptedOfferMatchInfo>(), default);
        }

        if (offer.UserId != actingUserId)
        {
            return (ServiceResult.Forbidden("Only the driver of this ride offer can share live location."), null, Array.Empty<AcceptedOfferMatchInfo>(), default);
        }

        var acceptedMatches = await _unitOfWork.Transports.GetAcceptedOfferMatchesAsync(offer.Id, cancellationToken);
        if (acceptedMatches.Count == 0)
        {
            return (ServiceResult.Conflict("Live location sharing requires at least one accepted passenger on this ride."), null, Array.Empty<AcceptedOfferMatchInfo>(), default);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var activeMatches = acceptedMatches
            .Where(m => LiveDriverLocation.IsWithinWindow(m.StartAtUtc, utcNow))
            .ToList();
        if (activeMatches.Count == 0)
        {
            var earliestStartAt = acceptedMatches.Min(m => m.StartAtUtc);
            var message = utcNow < earliestStartAt - LiveDriverLocation.BeforeDepartureWindow
                ? "Live location sharing opens 1 hour before the scheduled departure time."
                : "The live location sharing window has closed.";
            return (ServiceResult.Conflict(message), null, Array.Empty<AcceptedOfferMatchInfo>(), utcNow);
        }

        return (null, offer, activeMatches, utcNow);
    }

    private async Task BroadcastRideLocationUpdatedSafelyAsync(
        Guid[] passengerUserIds,
        RideLocationUpdatedEvent locationEvent)
    {
        if (passengerUserIds.Length == 0)
        {
            return;
        }

        try
        {
            await _realtimeNotifier.NotifyRideLocationUpdatedAsync(
                passengerUserIds,
                locationEvent,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to broadcast live location update for transport offer {TransportOfferId}.",
                locationEvent.TransportOfferId);
        }
    }

    public async Task<ServiceResult<OfferWaitlistEntryModel>> JoinWaitlistAsync(
        Guid offerId,
        JoinOfferWaitlistRequest? request,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var requestedSeats = request?.RequestedSeats ?? OfferWaitlistEntry.MinRequestedSeats;
        var pickupStopId = request?.PickupStopId;
        var dropoffStopId = request?.DropoffStopId;
        if (requestedSeats is < OfferWaitlistEntry.MinRequestedSeats or > OfferWaitlistEntry.MaxRequestedSeats)
        {
            return ServiceResult.BadRequest<OfferWaitlistEntryModel>(
                $"Requested seats must be between {OfferWaitlistEntry.MinRequestedSeats} and {OfferWaitlistEntry.MaxRequestedSeats}.",
                ApiErrorCode.ValidationFailed);
        }

        if (pickupStopId == Guid.Empty || dropoffStopId == Guid.Empty)
        {
            return ServiceResult.BadRequest<OfferWaitlistEntryModel>(
                "Stop identifiers must be valid non-empty GUIDs.",
                ApiErrorCode.ValidationFailed);
        }

        if (pickupStopId.HasValue && dropoffStopId.HasValue && pickupStopId.Value == dropoffStopId.Value)
        {
            return ServiceResult.BadRequest<OfferWaitlistEntryModel>(
                "PickupStopId and DropoffStopId cannot be the same stop.",
                ApiErrorCode.ValidationFailed);
        }

        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var accessError = await ValidateWaitlistOfferAccessAsync(offerId, userId, ct);
                if (accessError.Failure != null)
                {
                    return accessError.Failure.ToFailure<OfferWaitlistEntryModel>();
                }

                var offer = accessError.Offer!;
                if (requestedSeats > offer.AvailableSeatCount)
                {
                    return ServiceResult.BadRequest<OfferWaitlistEntryModel>(
                        $"Requested seats ({requestedSeats}) cannot exceed the ride offer capacity ({offer.AvailableSeatCount}).",
                        ApiErrorCode.ValidationFailed);
                }

                if (await _unitOfWork.OfferWaitlists.HasActiveEntryAsync(offer.Id, userId, ct))
                {
                    return ServiceResult.Conflict<OfferWaitlistEntryModel>(
                        "You are already on the waitlist for this ride offer.");
                }

                var routeData = await _unitOfWork.TransportOffers.GetRouteDataForBookingAsync(offer.Id, ct);
                var stops = routeData?.Stops ?? [];
                var (boardIndex, alightIndex, segmentError) = MultiStopRouteHelper.ResolveSegmentBounds(
                    stops,
                    pickupStopId,
                    dropoffStopId);
                if (segmentError != SegmentResolutionError.None)
                {
                    var segmentMessage = segmentError switch
                    {
                        SegmentResolutionError.PickupStopNotFound => "Selected pickup stop was not found on this ride offer.",
                        SegmentResolutionError.DropoffStopNotFound => "Selected drop-off stop was not found on this ride offer.",
                        _ => "Pickup stop must come before drop-off stop along the route."
                    };
                    return ServiceResult.BadRequest<OfferWaitlistEntryModel>(segmentMessage, ApiErrorCode.ValidationFailed);
                }

                var acceptedSegments = await _unitOfWork.Transports.GetAcceptedBookedSegmentsForOfferAsync(offer.Id, ct);
                var legRemainingSeats = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    offer.AvailableSeatCount,
                    stops,
                    acceptedSegments);
                var remainingSeatCount = MultiStopRouteHelper.GetSegmentRemainingSeats(
                    legRemainingSeats,
                    boardIndex,
                    alightIndex);

                if (remainingSeatCount > 0 && requestedSeats <= remainingSeatCount)
                {
                    return ServiceResult.Conflict<OfferWaitlistEntryModel>(
                        "Seats are currently available on this ride offer. Please submit a seat request directly.");
                }

                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    RideMatchHelper.GetOrderedParticipantIds(offer.UserId, userId),
                    ct);

                if (!await _unitOfWork.Users.IsActiveAsync(userId, ct))
                {
                    return ServiceResult.Unauthorized<OfferWaitlistEntryModel>("Your account is not active.");
                }

                if (!await _unitOfWork.Users.IsActiveAsync(offer.UserId, ct))
                {
                    return ServiceResult.NotFound<OfferWaitlistEntryModel>("Ride offer listing not found.");
                }

                var postLockBlockFailure = await _userBlockPolicy.EnsureNotBlockedAsync<OfferWaitlistEntryModel>(
                    userId,
                    offer.UserId,
                    "You cannot access this waitlist because this user has blocked you.",
                    "You cannot access the waitlist for a user you have blocked.",
                    ct);
                if (postLockBlockFailure != null)
                {
                    return postLockBlockFailure;
                }

                var entry = OfferWaitlistEntry.Create(offer.Id, userId, requestedSeats, pickupStopId, dropoffStopId);
                _unitOfWork.OfferWaitlists.Add(entry);
                await _unitOfWork.SaveChangesAsync(ct);

                return ServiceResult.Ok(new OfferWaitlistEntryModel
                {
                    Id = entry.Id,
                    TransportOfferId = entry.TransportOfferId,
                    UserId = entry.UserId,
                    RequestedSeats = entry.RequestedSeats,
                    PickupStopId = entry.PickupStopId,
                    DropoffStopId = entry.DropoffStopId,
                    CreatedAt = entry.CreatedAt
                });
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return ServiceResult.Conflict<OfferWaitlistEntryModel>(
                "You are already on the waitlist for this ride offer.");
        }
    }

    public async Task<ServiceResult> LeaveWaitlistAsync(
        Guid offerId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var accessError = await ValidateWaitlistOfferAccessAsync(offerId, userId, ct);
            if (accessError.Failure != null)
            {
                return accessError.Failure;
            }

            var entry = await _unitOfWork.OfferWaitlists.GetActiveEntryForUpdateAsync(offerId, userId, ct);
            if (entry == null)
            {
                return ServiceResult.NotFound("You are not on the waitlist for this ride offer.");
            }

            _unitOfWork.OfferWaitlists.Remove(entry);
            await _unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }

    private async Task<(ServiceResult? Failure, TransportOffer? Offer)> ValidateWaitlistOfferAccessAsync(
        Guid offerId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var offer = await _unitOfWork.TransportOffers.GetActiveEntityForUpdateAsync(offerId, cancellationToken);
        if (offer == null || !offer.IsAd)
        {
            return (ServiceResult.NotFound("Ride offer listing not found."), null);
        }

        await _unitOfWork.TransportOffers.LockForUpdateAsync(offer, cancellationToken);
        if (offer.IsDeleted || !offer.IsAd || !await _unitOfWork.Users.IsActiveAsync(offer.UserId, cancellationToken))
        {
            return (ServiceResult.NotFound("Ride offer listing not found."), null);
        }

        if (offer.UserId == userId)
        {
            return (ServiceResult.BadRequest("You cannot join or leave the waitlist on your own ride offer."), null);
        }

        var blockFailure = await _userBlockPolicy.EnsureNotBlockedAsync(
            userId,
            offer.UserId,
            "You cannot access this waitlist because this user has blocked you.",
            "You cannot access the waitlist for a user you have blocked.",
            cancellationToken);
        if (blockFailure != null)
        {
            return (blockFailure, null);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        if (offer.StartAt <= utcNow)
        {
            return (ServiceResult.Conflict("Cannot update waitlist for a ride offer that has already departed."), null);
        }

        return (null, offer);
    }
}