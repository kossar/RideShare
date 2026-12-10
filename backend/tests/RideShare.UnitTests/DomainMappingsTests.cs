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
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        var offerEntity = offerModel.ToEntity(userId);
        offerEntity.Id.Should().Be(Guid.Empty);
        offerEntity.StartLocation!.Id.Should().Be(Guid.Empty);
        offerEntity.DestinationLocation!.Id.Should().Be(Guid.Empty);
        offerEntity.Vehicle!.Id.Should().Be(Guid.Empty);
    }
}