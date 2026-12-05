using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;

namespace RideShare.Application.Mappings;

public static class DomainMappings
{
    public static CreateUpdateLocationModel ToDto(this Location entity) => new()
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

    public static Location ToEntity(this CreateUpdateLocationModel dto, Guid userId) => new()
    {
        Id = dto.Id ?? Guid.Empty,
        UserId = userId,
        Country = dto.Country,
        Province = dto.Province,
        City = dto.City,
        Address = dto.Address,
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
        Number = entity.Number
    };

    public static CreateUpdateVehicleModel ToCreateUpdateDto(this Vehicle entity) => new()
    {
        Id = entity.Id,
        Make = entity.Make,
        Model = entity.Model,
        Number = entity.Number
    };

    public static Vehicle ToEntity(this CreateUpdateVehicleModel dto, Guid userId) => new()
    {
        Id = dto.Id ?? Guid.Empty,
        UserId = userId,
        Make = dto.Make,
        Model = dto.Model,
        Number = dto.Number
    };

    public static Vehicle ToEntity(this VehicleModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        Make = dto.Make,
        Model = dto.Model,
        Number = dto.Number
    };

    public static TransportNeedModel ToDto(this TransportNeed entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        ScheduleId = entity.ScheduleId,
        StartLocationId = entity.StartLocationId == Guid.Empty ? null : entity.StartLocationId,
        DestinationLocationId = entity.DestinationLocationId == Guid.Empty ? null : entity.DestinationLocationId,
        StartLocation = entity.StartLocation?.ToDto(),
        DestinationLocation = entity.DestinationLocation?.ToDto(),
        PersonCount = entity.PersonCount,
        Price = entity.Price,
        IsAd = entity.IsAd,
        Description = entity.Description,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt
    };

    public static TransportNeed ToEntity(this CreateUpdateTransportNeedModel dto, Guid userId) => new()
    {
        UserId = userId,
        StartLocationId = dto.StartLocationId ?? Guid.Empty,
        DestinationLocationId = dto.DestinationLocationId ?? Guid.Empty,
        StartLocation = dto.StartLocationId.HasValue ? null : dto.StartLocation?.ToEntity(userId),
        DestinationLocation = dto.DestinationLocationId.HasValue ? null : dto.DestinationLocation?.ToEntity(userId),
        PersonCount = dto.PersonCount,
        Price = dto.Price,
        IsAd = dto.IsAd,
        Description = dto.Description,
        StartAt = dto.StartAt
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
        StartAt = dto.StartAt
    };

    public static TransportAdListModel ToAdListDto(this TransportNeed entity, Guid? viewerUserId) => new()
    {
        Id = entity.Id,
        StartLocationCity = entity.StartLocation?.City ?? string.Empty,
        DestinationLocationCity = entity.DestinationLocation?.City ?? string.Empty,
        StartLatitude = entity.StartLocation?.Latitude,
        StartLongitude = entity.StartLocation?.Longitude,
        DestinationLatitude = entity.DestinationLocation?.Latitude,
        DestinationLongitude = entity.DestinationLocation?.Longitude,
        PersonSeatCount = entity.PersonCount,
        Price = entity.Price,
        IsTransportNeed = true,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt,
        UserCanView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty
    };

    public static TransportOfferModel ToDto(this TransportOffer entity) => new()
    {
        Id = entity.Id,
        UserId = entity.UserId,
        ScheduleId = entity.ScheduleId,
        StartLocationId = entity.StartLocationId == Guid.Empty ? null : entity.StartLocationId,
        DestinationLocationId = entity.DestinationLocationId == Guid.Empty ? null : entity.DestinationLocationId,
        VehicleId = entity.VehicleId == Guid.Empty ? null : entity.VehicleId,
        StartLocation = entity.StartLocation?.ToDto(),
        DestinationLocation = entity.DestinationLocation?.ToDto(),
        Vehicle = entity.Vehicle?.ToCreateUpdateDto(),
        AvailableSeatCount = entity.AvailableSeatCount,
        Price = entity.Price,
        IsAd = entity.IsAd,
        Description = entity.Description,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt
    };

    public static TransportOffer ToEntity(this CreateUpdateTransportOfferModel dto, Guid userId) => new()
    {
        UserId = userId,
        StartLocationId = dto.StartLocationId ?? Guid.Empty,
        DestinationLocationId = dto.DestinationLocationId ?? Guid.Empty,
        VehicleId = dto.VehicleId ?? Guid.Empty,
        StartLocation = dto.StartLocationId.HasValue ? null : dto.StartLocation?.ToEntity(userId),
        DestinationLocation = dto.DestinationLocationId.HasValue ? null : dto.DestinationLocation?.ToEntity(userId),
        Vehicle = dto.VehicleId.HasValue ? null : dto.Vehicle?.ToEntity(userId),
        AvailableSeatCount = dto.AvailableSeatCount,
        Price = dto.Price,
        IsAd = dto.IsAd,
        Description = dto.Description,
        StartAt = dto.StartAt
    };

    public static TransportOffer ToEntity(this TransportOfferModel dto, Guid userId) => new()
    {
        Id = dto.Id,
        UserId = userId,
        StartLocation = dto.StartLocation?.ToEntity(userId),
        DestinationLocation = dto.DestinationLocation?.ToEntity(userId),
        Vehicle = dto.Vehicle?.ToEntity(userId),
        AvailableSeatCount = dto.AvailableSeatCount,
        Price = dto.Price,
        IsAd = dto.IsAd,
        Description = dto.Description,
        StartAt = dto.StartAt
    };

    public static TransportAdListModel ToAdListDto(this TransportOffer entity, Guid? viewerUserId) => new()
    {
        Id = entity.Id,
        StartLocationCity = entity.StartLocation?.City ?? string.Empty,
        DestinationLocationCity = entity.DestinationLocation?.City ?? string.Empty,
        StartLatitude = entity.StartLocation?.Latitude,
        StartLongitude = entity.StartLocation?.Longitude,
        DestinationLatitude = entity.DestinationLocation?.Latitude,
        DestinationLongitude = entity.DestinationLocation?.Longitude,
        PersonSeatCount = entity.AvailableSeatCount,
        Price = entity.Price,
        IsTransportNeed = false,
        StartAt = entity.StartAt,
        CreatedAt = entity.CreatedAt,
        UserCanView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty
    };
}