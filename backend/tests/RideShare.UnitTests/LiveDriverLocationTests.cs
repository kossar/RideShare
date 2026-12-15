using FluentAssertions;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.ValueObjects;
using Xunit;

namespace RideShare.UnitTests;

public class LiveDriverLocationTests
{
    [Fact]
    public void Create_NormalizesUtcAndCapsExpiryAtWindowEnd()
    {
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var farWindowEnd = now.AddHours(2);

        var loc = LiveDriverLocation.Create(59.437, 24.7536, 135.5, now, farWindowEnd);

        loc.Latitude.Should().Be(59.437);
        loc.Longitude.Should().Be(24.7536);
        loc.Heading.Should().Be(135.5);
        loc.UpdatedAtUtc.Should().Be(now);
        loc.ExpiresAtUtc.Should().Be(now + LiveDriverLocation.DefaultTtl);

        var nearWindowEnd = now.AddMinutes(4);
        var cappedLoc = LiveDriverLocation.Create(59.437, 24.7536, null, now, nearWindowEnd);
        cappedLoc.ExpiresAtUtc.Should().Be(nearWindowEnd);
        cappedLoc.Heading.Should().BeNull();
    }

    [Theory]
    [InlineData(-90.1, 24.7, null)]
    [InlineData(90.1, 24.7, null)]
    [InlineData(double.NaN, 24.7, null)]
    [InlineData(59.4, -180.1, null)]
    [InlineData(59.4, 180.1, null)]
    [InlineData(59.4, double.PositiveInfinity, null)]
    [InlineData(59.4, 24.7, -0.1)]
    [InlineData(59.4, 24.7, 360.1)]
    [InlineData(59.4, 24.7, double.NaN)]
    public void Create_InvalidCoordinatesOrHeading_Throws(double lat, double lng, double? heading)
    {
        var now = DateTime.UtcNow;
        var act = () => LiveDriverLocation.Create(lat, lng, heading, now);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void IsWithinWindow_EnforcesMinusOneHourToPlusSixHours()
    {
        var startAt = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

        LiveDriverLocation.IsWithinWindow(startAt, startAt.AddMinutes(-61)).Should().BeFalse();
        LiveDriverLocation.IsWithinWindow(startAt, startAt.AddMinutes(-60)).Should().BeTrue();
        LiveDriverLocation.IsWithinWindow(startAt, startAt).Should().BeTrue();
        LiveDriverLocation.IsWithinWindow(startAt, startAt.AddHours(6)).Should().BeTrue();
        LiveDriverLocation.IsWithinWindow(startAt, startAt.AddHours(6).AddMinutes(1)).Should().BeFalse();
    }

    [Fact]
    public void TransportOffer_UpdateAndClearLiveLocation_RespectsExpiry()
    {
        var now = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var offer = new TransportOffer { Id = Guid.NewGuid(), StartAt = now.AddMinutes(30) };
        var loc = LiveDriverLocation.Create(58.378, 26.729, 90, now);

        offer.UpdateLiveLocation(loc);
        offer.GetActiveLiveLocation(now.AddMinutes(5)).Should().NotBeNull();
        offer.GetActiveLiveLocation(now + LiveDriverLocation.DefaultTtl).Should().BeNull();

        offer.ClearLiveLocation();
        offer.LiveLatitude.Should().BeNull();
        offer.LiveLongitude.Should().BeNull();
        offer.LiveHeading.Should().BeNull();
        offer.LiveLocationUpdatedAtUtc.Should().BeNull();
        offer.LiveLocationExpiresAtUtc.Should().BeNull();
        offer.GetActiveLiveLocation(now).Should().BeNull();
    }

    [Fact]
    public void UpdateLiveLocationRequestValidator_ValidatesBoundsAndFiniteNumbers()
    {
        var validator = new UpdateLiveLocationRequestValidator();

        validator.Validate(new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536,
            Heading = 0
        }).IsValid.Should().BeTrue();

        validator.Validate(new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536,
            Heading = 360
        }).IsValid.Should().BeTrue();

        validator.Validate(new UpdateLiveLocationRequest
        {
            Latitude = 91,
            Longitude = 24.7536
        }).IsValid.Should().BeFalse();

        validator.Validate(new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = -181
        }).IsValid.Should().BeFalse();

        validator.Validate(new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536,
            Heading = 361
        }).IsValid.Should().BeFalse();
    }
}