using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;

namespace RideShare.Application.Mappings;

public static class DomainMappings
{
    public static LocationModel ToDto(this Location entity) => new()
    {
        Id = entity.Id,
        Country = entity.Country,
        Province = entity.Province,
        City = entity.City,
        Address = entity.Address,
        Description = entity.Description,
        Latitude = entity.Latitude,
        Longitude = entity.Longitude
    };

    public static MaskedLocationModel ToMaskedDto(this Location entity) => new()
    {
        Id = entity.Id,
        Country = entity.Country,
        Province = entity.Province,
        City = entity.City,
        Address = entity.Address,
        Description = entity.Description,
        Latitude = entity.Latitude,
        Longitude = entity.Longitude
    };

    public static Location ToEntity(this CreateUpdateLocationModel dto, Guid userId, bool isSnapshot = false) => new()
    {
        // Ignore any client-supplied Id so EF Core always generates a fresh server-side PK on creation.
        Id = Guid.Empty,
        UserId = userId,
        Country = dto.Country,
        Province = dto.Province,
        City = dto.City,
        Address = dto.Address,
        Description = dto.Description,
        Latitude = dto.Latitude,
        Longitude = dto.Longitude,
        IsSnapshot = isSnapshot
    };

    public static Location ToEntity(this MaskedLocationModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        Country = dto.Country,
        Province = dto.Province,
        City = dto.City,
        Address = dto.Address ?? string.Empty,
        Description = dto.Description,
        Latitude = dto.Latitude,
        Longitude = dto.Longitude
    };

    public static VehicleModel ToDto(this Vehicle entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        Make = entity.Make,
        Model = entity.Model,
        Color = entity.Color,
        DefaultSeatCount = entity.DefaultSeatCount,
        Number = entity.Number
    };

    public static MaskedVehicleModel ToMaskedDto(this Vehicle entity) => new()
    {
        Id = entity.Id,
        Make = entity.Make,
        Model = entity.Model,
        Color = entity.Color,
        DefaultSeatCount = entity.DefaultSeatCount,
        Number = entity.Number
    };

    public static CreateUpdateVehicleModel ToCreateUpdateDto(this Vehicle entity) => new()
    {
        Id = entity.Id,
        Make = entity.Make,
        Model = entity.Model,
        Color = entity.Color,
        DefaultSeatCount = entity.DefaultSeatCount,
        Number = entity.Number
    };

    public static Vehicle ToEntity(this CreateUpdateVehicleModel dto, Guid userId, bool isSnapshot = false) => new()
    {
        // Ignore any client-supplied Id so EF Core always generates a fresh server-side PK on creation.
        Id = Guid.Empty,
        UserId = userId,
        Make = dto.Make,
        Model = dto.Model,
        Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim(),
        DefaultSeatCount = dto.DefaultSeatCount,
        Number = dto.Number,
        IsSnapshot = isSnapshot
    };

    public static Vehicle ToEntity(this MaskedVehicleModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        Make = dto.Make,
        Model = dto.Model,
        Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim(),
        DefaultSeatCount = dto.DefaultSeatCount,
        Number = dto.Number ?? string.Empty
    };

    public static Vehicle ToEntity(this VehicleModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        Make = dto.Make,
        Model = dto.Model,
        Color = string.IsNullOrWhiteSpace(dto.Color) ? null : dto.Color.Trim(),
        DefaultSeatCount = dto.DefaultSeatCount,
        Number = dto.Number
    };

    public static TransportNeedModel ToDto(this TransportNeed entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        ScheduleId = entity.ScheduleId,
        StartLocationId = entity.StartLocationId == Guid.Empty ? null : entity.StartLocationId,
        DestinationLocationId = entity.DestinationLocationId == Guid.Empty ? null : entity.DestinationLocationId,
        StartLocation = entity.StartLocation?.ToMaskedDto(),
        DestinationLocation = entity.DestinationLocation?.ToMaskedDto(),
        PersonCount = entity.PersonCount,
        Price = entity.Price,
        IsAd = entity.IsAd,
        Description = entity.Description,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt,
        LuggageSize = entity.LuggageSize?.ToString(),
        PetsAllowed = entity.PetsAllowed,
        SmokingAllowed = entity.SmokingAllowed,
        FlexiblePickup = entity.FlexiblePickup
    };

    public static TransportNeed ToEntity(this CreateUpdateTransportNeedModel dto, Guid userId) => new()
    {
        UserId = userId,
        StartLocationId = dto.StartLocationId ?? Guid.Empty,
        DestinationLocationId = dto.DestinationLocationId ?? Guid.Empty,
        StartLocation = dto.StartLocationId.HasValue ? null : dto.StartLocation?.ToEntity(userId, isSnapshot: dto.SaveStartLocationToProfile != true),
        DestinationLocation = dto.DestinationLocationId.HasValue ? null : dto.DestinationLocation?.ToEntity(userId, isSnapshot: dto.SaveDestinationLocationToProfile != true),
        PersonCount = dto.PersonCount,
        Price = dto.Price,
        IsAd = dto.IsAd,
        Description = dto.Description,
        StartAt = dto.StartAt,
        LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
        PetsAllowed = dto.PetsAllowed,
        SmokingAllowed = dto.SmokingAllowed,
        FlexiblePickup = dto.FlexiblePickup
    };

    public static TransportNeed ToEntity(this TransportNeedModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        StartLocation = dto.StartLocation?.ToEntity(userId),
        DestinationLocation = dto.DestinationLocation?.ToEntity(userId),
        PersonCount = dto.PersonCount,
        Price = dto.Price,
        IsAd = dto.IsAd,
        Description = dto.Description,
        StartAt = dto.StartAt,
        LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
        PetsAllowed = dto.PetsAllowed,
        SmokingAllowed = dto.SmokingAllowed,
        FlexiblePickup = dto.FlexiblePickup
    };

    public static StopLocationModel ToDto(this TransportOfferStop entity) => new()
    {
        Id = entity.Id,
        OrderIndex = entity.OrderIndex,
        City = entity.City,
        Address = entity.Address,
        Latitude = entity.Latitude,
        Longitude = entity.Longitude,
        EstimatedOffsetMinutes = entity.EstimatedOffsetMinutes,
        PriceFromStart = entity.PriceFromStart
    };

    public static TransportOfferStop ToEntity(this StopLocationModel dto, int orderIndex) => new()
    {
        Id = Guid.Empty,
        OrderIndex = orderIndex,
        City = dto.City.Trim(),
        Address = string.IsNullOrWhiteSpace(dto.Address) ? null : dto.Address.Trim(),
        Latitude = dto.Latitude,
        Longitude = dto.Longitude,
        EstimatedOffsetMinutes = dto.EstimatedOffsetMinutes,
        PriceFromStart = dto.PriceFromStart
    };

    public static List<TransportOfferStop> BuildStopEntities(IEnumerable<StopLocationModel>? stops)
    {
        if (stops == null)
        {
            return new List<TransportOfferStop>();
        }

        return stops
            .OrderBy(s => s.OrderIndex)
            .Select((s, idx) => s.ToEntity(idx))
            .ToList();
    }

    public static TransportOfferModel ToDto(this TransportOffer entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        ScheduleId = entity.ScheduleId,
        StartLocationId = entity.StartLocationId == Guid.Empty ? null : entity.StartLocationId,
        DestinationLocationId = entity.DestinationLocationId == Guid.Empty ? null : entity.DestinationLocationId,
        VehicleId = entity.VehicleId == Guid.Empty ? null : entity.VehicleId,
        StartLocation = entity.StartLocation?.ToMaskedDto(),
        DestinationLocation = entity.DestinationLocation?.ToMaskedDto(),
        StopLocations = entity.StopLocations?
            .Where(s => !s.IsDeleted)
            .OrderBy(s => s.OrderIndex)
            .Select(s => s.ToDto())
            .ToList() ?? new List<StopLocationModel>(),
        Vehicle = entity.Vehicle?.ToMaskedDto(),
        AvailableSeatCount = entity.AvailableSeatCount,
        RemainingSeatCount = entity.AvailableSeatCount,
        Price = entity.Price,
        AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(entity.AcceptsCash, entity.AcceptsBankTransfer),
        IsAd = entity.IsAd,
        Description = entity.Description,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt,
        LuggageSize = entity.LuggageSize?.ToString(),
        PetsAllowed = entity.PetsAllowed,
        SmokingAllowed = entity.SmokingAllowed,
        FlexiblePickup = entity.FlexiblePickup,
        InstantBookEnabled = entity.InstantBookEnabled,
        InstantBookVerifiedOnly = entity.InstantBookVerifiedOnly,
        InstantBookExcludeRecentNoShows = entity.InstantBookExcludeRecentNoShows,
        InstantBookMinRating = entity.InstantBookMinRating,
        ConfirmedPassengers = new List<ConfirmedPassengerModel>(),
        HasBlockedCoPassenger = false
    };

    public static TransportOffer ToEntity(this CreateUpdateTransportOfferModel dto, Guid userId)
    {
        var entity = new TransportOffer
        {
            UserId = userId,
            StartLocationId = dto.StartLocationId ?? Guid.Empty,
            DestinationLocationId = dto.DestinationLocationId ?? Guid.Empty,
            VehicleId = dto.VehicleId ?? Guid.Empty,
            StartLocation = dto.StartLocationId.HasValue ? null : dto.StartLocation?.ToEntity(userId, isSnapshot: dto.SaveStartLocationToProfile != true),
            DestinationLocation = dto.DestinationLocationId.HasValue ? null : dto.DestinationLocation?.ToEntity(userId, isSnapshot: dto.SaveDestinationLocationToProfile != true),
            StopLocations = BuildStopEntities(dto.StopLocations),
            Vehicle = dto.VehicleId.HasValue ? null : dto.Vehicle?.ToEntity(userId, isSnapshot: dto.SaveVehicleToProfile != true),
            AvailableSeatCount = dto.AvailableSeatCount,
            Price = dto.Price,
            IsAd = dto.IsAd,
            Description = dto.Description,
            StartAt = dto.StartAt,
            LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
            PetsAllowed = dto.PetsAllowed,
            SmokingAllowed = dto.SmokingAllowed,
            FlexiblePickup = dto.FlexiblePickup,
            InstantBookEnabled = dto.InstantBookEnabled,
            InstantBookVerifiedOnly = dto.InstantBookEnabled && dto.InstantBookVerifiedOnly,
            InstantBookExcludeRecentNoShows = dto.InstantBookEnabled && dto.InstantBookExcludeRecentNoShows,
            InstantBookMinRating = dto.InstantBookEnabled ? dto.InstantBookMinRating : null
        };
        entity.ConfigurePayment(
            dto.Price,
            PaymentMethodHelper.ParseMethods(dto.AcceptedPaymentMethods),
            dto.PaymentInstructions);
        return entity;
    }

    public static TransportOffer ToEntity(this TransportOfferModel dto, Guid userId)
    {
        var entity = new TransportOffer
        {
            Id = dto.Id,
            UserId = userId,
            StartLocation = dto.StartLocation?.ToEntity(userId),
            DestinationLocation = dto.DestinationLocation?.ToEntity(userId),
            StopLocations = BuildStopEntities(dto.StopLocations),
            Vehicle = dto.Vehicle?.ToEntity(userId),
            AvailableSeatCount = dto.AvailableSeatCount,
            Price = dto.Price,
            IsAd = dto.IsAd,
            Description = dto.Description,
            StartAt = dto.StartAt,
            LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(dto.LuggageSize),
            PetsAllowed = dto.PetsAllowed,
            SmokingAllowed = dto.SmokingAllowed,
            FlexiblePickup = dto.FlexiblePickup,
            InstantBookEnabled = dto.InstantBookEnabled,
            InstantBookVerifiedOnly = dto.InstantBookEnabled && dto.InstantBookVerifiedOnly,
            InstantBookExcludeRecentNoShows = dto.InstantBookEnabled && dto.InstantBookExcludeRecentNoShows,
            InstantBookMinRating = dto.InstantBookEnabled ? dto.InstantBookMinRating : null
        };
        entity.ConfigurePayment(
            dto.Price,
            PaymentMethodHelper.ParseMethods(dto.AcceptedPaymentMethods),
            dto.PaymentInstructions);
        return entity;
    }
}