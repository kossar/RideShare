using FluentAssertions;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class DomainMappingsTests
{
    [Fact]
    public void CreateUpdateTransportOfferModel_ToEntity_Propagates_UserId_To_Nested_Entities()
    {
        var userId = Guid.NewGuid();
        var model = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(5)
        };

        var entity = model.ToEntity(userId);

        entity.UserId.Should().Be(userId);
        entity.StartLocation!.UserId.Should().Be(userId);
        entity.DestinationLocation!.UserId.Should().Be(userId);
        entity.Vehicle!.UserId.Should().Be(userId);
    }

    [Fact]
    public void CreateUpdateTransportNeedModel_ToEntity_Propagates_UserId_To_Nested_Locations()
    {
        var userId = Guid.NewGuid();
        var model = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(5)
        };

        var entity = model.ToEntity(userId);

        entity.UserId.Should().Be(userId);
        entity.StartLocation!.UserId.Should().Be(userId);
        entity.DestinationLocation!.UserId.Should().Be(userId);
    }

    [Fact]
    public void TransportOffer_ToDto_Sets_RemainingSeatCount_To_AvailableSeatCount()
    {
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AvailableSeatCount = 4,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };

        var dto = offer.ToDto();

        dto.AvailableSeatCount.Should().Be(4);
        dto.RemainingSeatCount.Should().Be(4);
        dto.LuggageSize.Should().BeNull();
        dto.PetsAllowed.Should().BeNull();
        dto.SmokingAllowed.Should().BeNull();
        dto.FlexiblePickup.Should().BeNull();
    }

    [Fact]
    public void RidePreferences_Map_Between_Entities_And_Dtos()
    {
        var userId = Guid.NewGuid();
        var offerModel = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            LuggageSize = "medium",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        };

        var offerEntity = offerModel.ToEntity(userId);
        offerEntity.LuggageSize.Should().Be(ELuggageSize.Medium);
        offerEntity.PetsAllowed.Should().BeTrue();
        offerEntity.SmokingAllowed.Should().BeFalse();
        offerEntity.FlexiblePickup.Should().BeTrue();

        var offerDto = offerEntity.ToDto();
        offerDto.LuggageSize.Should().Be("Medium");
        offerDto.PetsAllowed.Should().BeTrue();
        offerDto.SmokingAllowed.Should().BeFalse();
        offerDto.FlexiblePickup.Should().BeTrue();

        var needModel = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            LuggageSize = "Large",
            PetsAllowed = false,
            SmokingAllowed = false,
            FlexiblePickup = false
        };

        var needEntity = needModel.ToEntity(userId);
        needEntity.LuggageSize.Should().Be(ELuggageSize.Large);
        needEntity.PetsAllowed.Should().BeFalse();
        needEntity.SmokingAllowed.Should().BeFalse();
        needEntity.FlexiblePickup.Should().BeFalse();

        var needDto = needEntity.ToDto();
        needDto.LuggageSize.Should().Be("Large");
        needDto.PetsAllowed.Should().BeFalse();
        needDto.SmokingAllowed.Should().BeFalse();
        needDto.FlexiblePickup.Should().BeFalse();
    }

    [Fact]
    public void CreateUpdateLocationAndVehicle_ToEntity_IgnoreClientSuppliedIds()
    {
        var userId = Guid.NewGuid();
        var suppliedLocationId = Guid.NewGuid();
        var suppliedVehicleId = Guid.NewGuid();

        var locationModel = new CreateUpdateLocationModel
        {
            Id = suppliedLocationId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };
        var vehicleModel = new CreateUpdateVehicleModel
        {
            Id = suppliedVehicleId,
            Make = "Toyota",
            Model = "Corolla",
            Number = "123ABC"
        };

        var locationEntity = locationModel.ToEntity(userId);
        var vehicleEntity = vehicleModel.ToEntity(userId);

        locationEntity.Id.Should().Be(Guid.Empty);
        vehicleEntity.Id.Should().Be(Guid.Empty);

        var needModel = new CreateUpdateTransportNeedModel
        {
            StartLocation = locationModel,
            DestinationLocation = new CreateUpdateLocationModel
            {
                Id = Guid.NewGuid(),
                Country = "Estonia",
                City = "Tartu",
                Address = "Riia 2"
            },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        var needEntity = needModel.ToEntity(userId);
        needEntity.Id.Should().Be(Guid.Empty);
        needEntity.StartLocation!.Id.Should().Be(Guid.Empty);
        needEntity.DestinationLocation!.Id.Should().Be(Guid.Empty);

        var offerModel = new CreateUpdateTransportOfferModel
        {
            StartLocation = locationModel,
            DestinationLocation = new CreateUpdateLocationModel
            {
                Id = Guid.NewGuid(),
                Country = "Estonia",
                City = "Tartu",
                Address = "Riia 2"
            },
            Vehicle = vehicleModel,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        var offerEntity = offerModel.ToEntity(userId);
        offerEntity.Id.Should().Be(Guid.Empty);
        offerEntity.StartLocation!.Id.Should().Be(Guid.Empty);
        offerEntity.DestinationLocation!.Id.Should().Be(Guid.Empty);
        offerEntity.Vehicle!.Id.Should().Be(Guid.Empty);
    }

    [Fact]
    public void VehicleColorAndDefaultSeatCount_AndSnapshotOptIn_MapCorrectly()
    {
        var userId = Guid.NewGuid();
        var vehicleModel = new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Color = "  Midnight Blue  ",
            DefaultSeatCount = 4,
            Number = "123ABC"
        };

        var vehicleEntity = vehicleModel.ToEntity(userId, isSnapshot: true);
        vehicleEntity.Color.Should().Be("Midnight Blue");
        vehicleEntity.DefaultSeatCount.Should().Be(4);
        vehicleEntity.IsSnapshot.Should().BeTrue();

        var vehicleDto = vehicleEntity.ToDto();
        vehicleDto.Color.Should().Be("Midnight Blue");
        vehicleDto.DefaultSeatCount.Should().Be(4);

        var createUpdateDto = vehicleEntity.ToCreateUpdateDto();
        createUpdateDto.Color.Should().Be("Midnight Blue");
        createUpdateDto.DefaultSeatCount.Should().Be(4);

        var maskedVehicleDto = vehicleEntity.ToMaskedDto();
        maskedVehicleDto.Color.Should().Be("Midnight Blue");
        maskedVehicleDto.DefaultSeatCount.Should().Be(4);
        maskedVehicleDto.Number.Should().Be("123ABC");

        var defaultOffer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = vehicleModel,
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        }.ToEntity(userId);

        defaultOffer.StartLocation!.IsSnapshot.Should().BeTrue();
        defaultOffer.DestinationLocation!.IsSnapshot.Should().BeTrue();
        defaultOffer.Vehicle!.IsSnapshot.Should().BeTrue();

        var optedInOffer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = vehicleModel,
            SaveStartLocationToProfile = true,
            SaveDestinationLocationToProfile = false,
            SaveVehicleToProfile = true,
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        }.ToEntity(userId);

        optedInOffer.StartLocation!.IsSnapshot.Should().BeFalse();
        optedInOffer.DestinationLocation!.IsSnapshot.Should().BeTrue();
        optedInOffer.Vehicle!.IsSnapshot.Should().BeFalse();
    }

    [Fact]
    public void InstantBookPolicy_And_GeoPoint_Map_And_Normalize_Through_DomainMappings()
    {
        var userId = Guid.NewGuid();
        var offer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 1"
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            InstantBookEnabled = false,
            InstantBookVerifiedOnly = true,
            InstantBookExcludeRecentNoShows = true,
            InstantBookMinRating = 4.5m
        }.ToEntity(userId);

        offer.StartLocation!.Coordinates.Should().NotBeNull();
        offer.StartLocation.Coordinates!.Latitude.Should().Be(59.437);
        offer.StartLocation.Coordinates.Longitude.Should().Be(24.7536);
        offer.DestinationLocation!.Coordinates.Should().BeNull();
        offer.InstantBookEnabled.Should().BeFalse();
        offer.InstantBookVerifiedOnly.Should().BeFalse();
        offer.InstantBookExcludeRecentNoShows.Should().BeFalse();
        offer.InstantBookMinRating.Should().BeNull();
    }
}