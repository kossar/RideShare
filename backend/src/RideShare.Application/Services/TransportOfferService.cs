using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;

namespace RideShare.Application.Services;

public class TransportOfferService : ITransportOfferService
{
    private readonly IUnitOfWork _unitOfWork;

    public TransportOfferService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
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
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(
            filterUserId: userId,
            viewerUserId: userId,
            normalizedPage,
            normalizedPageSize,
            filter: null,
            cancellationToken);
    }

    public Task<TransportOfferModel?> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.TransportOffers.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
    }

    public async Task<TransportOfferModel?> CreateAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default)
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

        if (model.VehicleId.HasValue
            && !await _unitOfWork.Vehicles.ExistsAsync(model.VehicleId.Value, userId, cancellationToken))
        {
            return null;
        }

        var occurrences = BuildOccurrences(model.StartAt, model.RecurrenceDates);
        Schedule? schedule = null;
        if (occurrences.Count > 1)
        {
            var scheduleName = string.IsNullOrWhiteSpace(model.ScheduleName)
                ? $"Recurring offer ({occurrences.Count})"
                : model.ScheduleName.Trim();
            schedule = _unitOfWork.AddSchedule(new Schedule { Name = scheduleName });
        }

        var sharedStartLocation = model.StartLocationId.HasValue ? null : model.StartLocation?.ToEntity(userId);
        var sharedDestLocation = model.DestinationLocationId.HasValue ? null : model.DestinationLocation?.ToEntity(userId);
        var sharedVehicle = model.VehicleId.HasValue ? null : model.Vehicle?.ToEntity(userId);

        TransportOffer? primary = null;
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
                Vehicle = sharedVehicle,
                Schedule = schedule,
                AvailableSeatCount = model.AvailableSeatCount,
                Price = model.Price,
                IsAd = model.IsAd,
                Description = model.Description,
                StartAt = occurrenceStart
            };

            var added = _unitOfWork.TransportOffers.Add(entity);
            primary ??= added;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return await _unitOfWork.TransportOffers.GetDtoByIdAsync(primary!.Id, userId, cancellationToken)
               ?? primary.ToDto();
    }

    private static List<DateTime> BuildOccurrences(DateTime primaryStartAt, List<DateTime>? recurrenceDates)
    {
        var dates = new List<DateTime> { AdFilterParams.ToUtc(primaryStartAt) };
        if (recurrenceDates != null)
        {
            foreach (var d in recurrenceDates)
            {
                var utc = AdFilterParams.ToUtc(d);
                if (!dates.Contains(utc))
                {
                    dates.Add(utc);
                }
            }
        }

        dates.Sort();
        return dates;
    }

    public async Task<bool> UpdateAsync(Guid id, TransportOfferModel model, Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.TransportOffers.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        existing.AvailableSeatCount = model.AvailableSeatCount;
        existing.Price = model.Price;
        existing.Description = model.Description;
        existing.StartAt = AdFilterParams.ToUtc(model.StartAt);

        if (model.StartLocation != null && HasLocationChanged(existing.StartLocation, model.StartLocation))
        {
            var clonedStartEntity = model.StartLocation.ToEntity(userId);
            clonedStartEntity.Id = Guid.Empty;
            var clonedStart = _unitOfWork.Locations.Add(clonedStartEntity);
            existing.StartLocation = clonedStart;
            existing.StartLocationId = clonedStart.Id;
        }

        if (model.DestinationLocation != null && HasLocationChanged(existing.DestinationLocation, model.DestinationLocation))
        {
            var clonedDestEntity = model.DestinationLocation.ToEntity(userId);
            clonedDestEntity.Id = Guid.Empty;
            var clonedDest = _unitOfWork.Locations.Add(clonedDestEntity);
            existing.DestinationLocation = clonedDest;
            existing.DestinationLocationId = clonedDest.Id;
        }

        if (model.Vehicle != null && HasVehicleChanged(existing.Vehicle, model.Vehicle))
        {
            var clonedVehicleEntity = model.Vehicle.ToEntity(userId);
            clonedVehicleEntity.Id = Guid.Empty;
            var clonedVehicle = _unitOfWork.Vehicles.Add(clonedVehicleEntity);
            existing.Vehicle = clonedVehicle;
            existing.VehicleId = clonedVehicle.Id;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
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

    private static bool HasVehicleChanged(Vehicle? existing, DTOs.Vehicle.CreateUpdateVehicleModel incoming)
    {
        if (existing == null)
        {
            return true;
        }

        return !string.Equals(existing.Make, incoming.Make, StringComparison.Ordinal)
               || !string.Equals(existing.Model, incoming.Model, StringComparison.Ordinal)
               || !string.Equals(existing.Number, incoming.Number, StringComparison.Ordinal);
    }

    public async Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        var offer = await _unitOfWork.TransportOffers.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (offer == null)
        {
            return false;
        }

        _unitOfWork.TransportOffers.Remove(offer);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}