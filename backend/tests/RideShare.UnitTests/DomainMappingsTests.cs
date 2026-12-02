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
    public void TransportNeed_ToAdListDto_Sets_UserCanView_Correctly()
    {
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            PersonCount = 3,
            Price = 25.50m,
            StartAt = DateTime.UtcNow.AddDays(1),
            CreatedAt = DateTime.UtcNow,
            StartLocation = new Location { City = "Tallinn", Country = "Estonia", Address = "Viru 1" },
            DestinationLocation = new Location { City = "Tartu", Country = "Estonia", Address = "Raekoja 1" }
        };

        var anonymousView = need.ToAdListDto(viewerUserId: null);
        var authenticatedView = need.ToAdListDto(viewerUserId: Guid.NewGuid());

        anonymousView.UserCanView.Should().BeFalse();
        anonymousView.IsTransportNeed.Should().BeTrue();
        anonymousView.StartLocationCity.Should().Be("Tallinn");
        anonymousView.DestinationLocationCity.Should().Be("Tartu");
        anonymousView.PersonSeatCount.Should().Be(3);

        authenticatedView.UserCanView.Should().BeTrue();
    }

    [Fact]
    public void TransportOffer_ToAdListDto_Sets_IsTransportNeed_False_And_SeatCount()
    {
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            AvailableSeatCount = 4,
            Price = 15.00m,
            StartAt = DateTime.UtcNow.AddDays(2),
            CreatedAt = DateTime.UtcNow,
            StartLocation = new Location { City = "Parnu", Country = "Estonia", Address = "Ranna 1" },
            DestinationLocation = new Location { City = "Tallinn", Country = "Estonia", Address = "Kesklinn 1" }
        };

        var dto = offer.ToAdListDto(viewerUserId: Guid.NewGuid());

        dto.IsTransportNeed.Should().BeFalse();
        dto.PersonSeatCount.Should().Be(4);
        dto.UserCanView.Should().BeTrue();
        dto.StartLocationCity.Should().Be("Parnu");
        dto.DestinationLocationCity.Should().Be("Tallinn");
    }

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
}