using FluentAssertions;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;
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
    }
}