using Microsoft.Extensions.Logging;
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

    public TransportNeedService(
        IUnitOfWork unitOfWork,
        ISavedAlertService savedAlertService,
        IMatchLifecycleService matchLifecycleService,
        ILogger<TransportNeedService> logger,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _savedAlertService = savedAlertService;
        _matchLifecycleService = matchLifecycleService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
        if (!await _unitOfWork.Users.IsEmailConfirmedAsync(userId, cancellationToken))
        {
            return ServiceResult.Forbidden<TransportNeedModel>(
                "You must verify your email address before posting a ride request.",
                ApiErrorCode.EmailVerificationRequired);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var cooldownUntil = await _unitOfWork.Users.GetNoShowCooldownUntilAsync(userId, cancellationToken);
        if (NoShowPolicyHelper.IsCooldownActive(cooldownUntil, utcNow))
        {
            return ServiceResult.Forbidden<TransportNeedModel>(
                NoShowPolicyHelper.FormatCooldownRestrictionMessage(cooldownUntil!.Value),
                ApiErrorCode.NoShowCooldown);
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
            var originCity = created.Dto.StartLocation?.City ?? string.Empty;
            var destinationCity = created.Dto.DestinationLocation?.City ?? string.Empty;
            try
            {
                await _savedAlertService.NotifyMatchingAlertsAsync(
                    new AlertMatchContext(
                        EAlertAdType.Need,
                        userId,
                        originCity,
                        destinationCity,
                        model.Price,
                        model.PersonCount,
                        created.MatchOccurrences,
                        RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize),
                        model.PetsAllowed,
                        model.SmokingAllowed,
                        model.FlexiblePickup),
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Saved alert matching failed for created transport need {TransportNeedId}.", created.Dto.Id);
            }
        }

        return ServiceResult.Ok(created.Dto);
    }

    public async Task<ServiceResult> UpdateAsync(Guid id, UpdateTransportNeedRequest model, Guid userId, CancellationToken cancellationToken = default)
    {
        var updateState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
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

            var acceptedOfferSeatCount = await _unitOfWork.Transports.GetAcceptedOfferSeatCountForNeedAsync(existing.Id, ct);
            if (acceptedOfferSeatCount.HasValue && model.PersonCount > acceptedOfferSeatCount.Value)
            {
                return UpdateFailure(
                    ServiceResult.Conflict(
                        $"Passenger count cannot exceed the accepted offer's available seat count ({acceptedOfferSeatCount.Value})."));
            }

            var normalizedStartAt = AdFilterParams.ToUtc(model.StartAt);
            if (normalizedStartAt <= utcNow)
            {
                return UpdateFailure(ServiceResult.BadRequest("Departure time must be in the future."));
            }

            var startResult = await AdReferenceHelper.ResolveUpdatedLocationAsync(
                _unitOfWork,
                userId,
                existing.StartLocation,
                existing.StartLocationId,
                model.StartLocationId,
                model.StartLocation,
                ct);
            if (!startResult.Found)
            {
                return UpdateFailure(ServiceResult.NotFound("Referenced start location was not found."));
            }

            var destResult = await AdReferenceHelper.ResolveUpdatedLocationAsync(
                _unitOfWork,
                userId,
                existing.DestinationLocation,
                existing.DestinationLocationId,
                model.DestinationLocationId,
                model.DestinationLocation,
                ct);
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
            if (Math.Abs((existing.StartAt - normalizedStartAt).TotalMilliseconds) >= 1)
            {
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
                ActiveMatches: activeMatches);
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

        return updateState.Result;
    }

    private static (
        ServiceResult Result,
        bool MaterialChanged,
        string RouteLabel,
        string ChangedFieldsSummary,
        IReadOnlyList<ActiveMatchCascadeInfo> ActiveMatches) UpdateFailure(ServiceResult result) =>
        (result, false, string.Empty, string.Empty, []);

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
                return (Found: false, Cascade: MatchCascadeResult.Empty);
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
                return (Found: false, Cascade: MatchCascadeResult.Empty);
            }

            var needIds = activeNeeds.Select(n => n.Id).ToArray();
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
            return (Found: true, Cascade: cascade);
        }, cancellationToken);

        if (!cascadeState.Found)
        {
            return ServiceResult.NotFound("No future occurrences found for this schedule.");
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(cascadeState.Cascade, CancellationToken.None);
        return ServiceResult.Ok();
    }
}