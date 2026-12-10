using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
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

    public TransportNeedService(
        IUnitOfWork unitOfWork,
        ISavedAlertService savedAlertService,
        IMatchLifecycleService matchLifecycleService,
        ILogger<TransportNeedService> logger)
    {
        _unitOfWork = unitOfWork;
        _savedAlertService = savedAlertService;
        _matchLifecycleService = matchLifecycleService;
        _logger = logger;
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

    public Task<TransportNeedModel?> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.TransportNeeds.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
    }

    public async Task<TransportNeedModel?> CreateAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        if (model.StartLocationId.HasValue
            && !await _unitOfWork.Locations.ExistsAsync(model.StartLocationId.Value, userId, cancellationToken))
        {
            return null;
        }

        if (model.DestinationLocationId.HasValue
            && !await _unitOfWork.Locations.ExistsAsync(model.DestinationLocationId.Value, userId, cancellationToken))
        {
            return null;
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

        var sharedStartLocation = model.StartLocationId.HasValue ? null : model.StartLocation?.ToEntity(userId);
        var sharedDestLocation = model.DestinationLocationId.HasValue ? null : model.DestinationLocation?.ToEntity(userId);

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

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        var dto = await _unitOfWork.TransportNeeds.GetDtoByIdAsync(primary!.Id, userId, cancellationToken)
                  ?? primary.ToDto();

        if (model.IsAd)
        {
            var originCity = dto.StartLocation?.City ?? string.Empty;
            var destinationCity = dto.DestinationLocation?.City ?? string.Empty;
            var matchOccurrences = createdEntities.Select(e => new AlertMatchOccurrence(e.Id, e.StartAt)).ToList();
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
                        matchOccurrences),
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Saved alert matching failed for created transport need {TransportNeedId}.", primary!.Id);
            }
        }

        return dto;
    }

    public async Task<bool> UpdateAsync(Guid id, TransportNeedModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var updateState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await _unitOfWork.TransportNeeds.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return (
                    Found: false,
                    MaterialChanged: false,
                    RouteLabel: string.Empty,
                    ChangedFieldsSummary: string.Empty,
                    ActiveMatches: (IReadOnlyList<ActiveMatchCascadeInfo>)[]);
            }

            var normalizedStartAt = AdFilterParams.ToUtc(model.StartAt);
            var changedFields = new List<string>(5);
            if (Math.Abs((existing.StartAt - normalizedStartAt).TotalMilliseconds) >= 1)
            {
                changedFields.Add("departure time");
            }

            var startLocationChanged = model.StartLocation != null && HasLocationChanged(existing.StartLocation, model.StartLocation);
            if (startLocationChanged)
            {
                changedFields.Add("origin location");
            }

            var destLocationChanged = model.DestinationLocation != null && HasLocationChanged(existing.DestinationLocation, model.DestinationLocation);
            if (destLocationChanged)
            {
                changedFields.Add("destination location");
            }

            if (existing.Price != model.Price)
            {
                changedFields.Add("price");
            }

            if (existing.PersonCount != model.PersonCount)
            {
                changedFields.Add("passenger count");
            }

            existing.PersonCount = model.PersonCount;
            existing.Price = model.Price;
            existing.Description = model.Description;
            existing.StartAt = normalizedStartAt;
            existing.LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(model.LuggageSize);
            existing.PetsAllowed = model.PetsAllowed;
            existing.SmokingAllowed = model.SmokingAllowed;
            existing.FlexiblePickup = model.FlexiblePickup;

            if (startLocationChanged)
            {
                var clonedStartEntity = model.StartLocation!.ToEntity(userId);
                clonedStartEntity.Id = Guid.Empty;
                var clonedStart = _unitOfWork.Locations.Add(clonedStartEntity);
                existing.StartLocation = clonedStart;
                existing.StartLocationId = clonedStart.Id;
            }

            if (destLocationChanged)
            {
                var clonedDestEntity = model.DestinationLocation!.ToEntity(userId);
                clonedDestEntity.Id = Guid.Empty;
                var clonedDest = _unitOfWork.Locations.Add(clonedDestEntity);
                existing.DestinationLocation = clonedDest;
                existing.DestinationLocationId = clonedDest.Id;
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
                Found: true,
                MaterialChanged: changedFields.Count > 0,
                RouteLabel: routeLabel,
                ChangedFieldsSummary: string.Join(", ", changedFields),
                ActiveMatches: activeMatches);
        }, cancellationToken);

        if (!updateState.Found)
        {
            return false;
        }

        if (updateState.MaterialChanged && updateState.ActiveMatches.Count > 0)
        {
            await _matchLifecycleService.NotifyMaterialRideUpdateAsync(
                updateState.ActiveMatches,
                userId,
                $"/transportneeds/{id}",
                updateState.RouteLabel,
                updateState.ChangedFieldsSummary,
                cancellationToken);
        }

        return true;
    }

    private static bool HasLocationChanged(Location? existing, DTOs.Location.CreateUpdateLocationModel incoming)
    {
        if (existing == null)
        {
            return true;
        }

        return !string.Equals(existing.Country, incoming.Country, StringComparison.Ordinal)
               || !string.Equals(existing.Province, incoming.Province, StringComparison.Ordinal)
               || !string.Equals(existing.City, incoming.City, StringComparison.Ordinal)
               || !string.Equals(existing.Address, incoming.Address, StringComparison.Ordinal)
               || !string.Equals(existing.Description, incoming.Description, StringComparison.Ordinal)
               || existing.Latitude != incoming.Latitude
               || existing.Longitude != incoming.Longitude;
    }

    public async Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var cascadeState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var need = await _unitOfWork.TransportNeeds.GetByIdForDeleteAsync(id, userId, ct);
            if (need == null)
            {
                return (Found: false, Cascade: MatchCascadeResult.Empty);
            }

            var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForNeedAsync(need.Id, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                need.UserId,
                "Ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                ct);

            _unitOfWork.TransportNeeds.Remove(need);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Found: true, Cascade: cascade);
        }, cancellationToken);

        if (!cascadeState.Found)
        {
            return false;
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(cascadeState.Cascade, cancellationToken);
        return true;
    }

    public async Task<bool> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancellationToken cancellationToken = default)
    {
        if (scheduleId == Guid.Empty)
        {
            return false;
        }

        var cascadeState = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var needs = await _unitOfWork.TransportNeeds.GetFutureByScheduleForDeleteAsync(
                scheduleId,
                userId,
                DateTime.UtcNow,
                ct);
            if (needs.Count == 0)
            {
                return (Found: false, Cascade: MatchCascadeResult.Empty);
            }

            var needIds = needs.Select(n => n.Id).ToArray();
            var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForNeedsAsync(needIds, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                activeMatches,
                userId,
                "Recurring ride listing was deleted by its owner.",
                "the listing was deleted by its owner.",
                ct);

            _unitOfWork.TransportNeeds.RemoveRange(needs);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Found: true, Cascade: cascade);
        }, cancellationToken);

        if (!cascadeState.Found)
        {
            return false;
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(cascadeState.Cascade, cancellationToken);
        return true;
    }
}