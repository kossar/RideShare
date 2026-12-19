using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using Xunit;

namespace RideShare.UnitTests;

public class OfferWaitlistUnitTests
{
    [Fact]
    public void Create_WithValidInputs_ShouldInitializeActiveEntry()
    {
        var offerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var pickupStopId = Guid.NewGuid();
        var dropoffStopId = Guid.NewGuid();

        var entry = OfferWaitlistEntry.Create(offerId, userId, 2, pickupStopId, dropoffStopId);

        entry.TransportOfferId.Should().Be(offerId);
        entry.UserId.Should().Be(userId);
        entry.RequestedSeats.Should().Be(2);
        entry.PickupStopId.Should().Be(pickupStopId);
        entry.DropoffStopId.Should().Be(dropoffStopId);
        entry.NotifiedAt.Should().BeNull();
    }

    [Fact]
    public void Create_WithInvalidInputs_ShouldThrow()
    {
        var offerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var sameStopId = Guid.NewGuid();

        Action emptyOffer = () => OfferWaitlistEntry.Create(Guid.Empty, userId, 1);
        Action emptyUser = () => OfferWaitlistEntry.Create(offerId, Guid.Empty, 1);
        Action zeroSeats = () => OfferWaitlistEntry.Create(offerId, userId, 0);
        Action tooManySeats = () => OfferWaitlistEntry.Create(offerId, userId, 51);
        Action emptyPickupStop = () => OfferWaitlistEntry.Create(offerId, userId, 1, pickupStopId: Guid.Empty);
        Action emptyDropoffStop = () => OfferWaitlistEntry.Create(offerId, userId, 1, dropoffStopId: Guid.Empty);
        Action sameStops = () => OfferWaitlistEntry.Create(offerId, userId, 1, sameStopId, sameStopId);

        emptyOffer.Should().Throw<ArgumentException>();
        emptyUser.Should().Throw<ArgumentException>();
        zeroSeats.Should().Throw<ArgumentOutOfRangeException>();
        tooManySeats.Should().Throw<ArgumentOutOfRangeException>();
        emptyPickupStop.Should().Throw<ArgumentException>();
        emptyDropoffStop.Should().Throw<ArgumentException>();
        sameStops.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MarkNotified_ShouldSetUtcTimestampOnce()
    {
        var entry = OfferWaitlistEntry.Create(Guid.NewGuid(), Guid.NewGuid(), 1);
        var firstTime = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
        var secondTime = firstTime.AddMinutes(5);

        entry.MarkNotified(firstTime);
        entry.MarkNotified(secondTime);

        entry.NotifiedAt.Should().Be(firstTime);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(51, false)]
    public void JoinOfferWaitlistRequestValidator_ShouldValidateRequestedSeats(int requestedSeats, bool expectedValid)
    {
        var validator = new JoinOfferWaitlistRequestValidator();
        var result = validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = requestedSeats });

        result.IsValid.Should().Be(expectedValid);
    }

    [Theory]
    [InlineData("en", "Seat available: Tallinn → Tartu", "1 seat opened up")]
    [InlineData("et", "Koht vabanes: Tallinn → Tartu", "vaba 1 koht")]
    public void NotificationLocalizer_WaitlistSeatOpened_ShouldLocalizeEnAndEt(
        string locale,
        string expectedTitle,
        string expectedBodyFragment)
    {
        var template = new NotificationTemplate(
            NotificationContentKey.WaitlistSeatOpened,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = "2026-12-20T10:00:00.0000000Z",
                ["remainingSeats"] = "1"
            });

        var rendered = NotificationLocalizer.Render(template, locale);

        rendered.TemplateKey.Should().Be("notification.waitlistSeatOpened");
        rendered.Title.Should().Be(expectedTitle);
        rendered.Body.Should().Contain(expectedBodyFragment);
    }

    [Fact]
    public void ComputeOfferRemainingSeats_MultiStopPartialAndFullLegs_ShouldReturnMinimumAcrossLegs()
    {
        var paideStopId = Guid.NewGuid();
        var stops = new[]
        {
            new RouteStopInfo(paideStopId, 1, "Paide", null, 58.8856, 25.5572, 60, null)
        };

        // Leg 0 (Origin -> Paide) has 0 remaining, Leg 1 (Paide -> Destination) has 3 remaining
        var partialFull = OfferWaitlistNotificationHelper.ComputeOfferRemainingSeats(
            availableSeatCount: 3,
            orderedStops: stops,
            acceptedSegments: [new BookedSegmentInfo(null, paideStopId, 3)]);
        partialFull.Should().Be(0);

        // Leg 0 has 1 remaining, Leg 1 has 3 remaining -> min is 1 (so 2-seat waitlist join is eligible)
        var partialInsufficient = OfferWaitlistNotificationHelper.ComputeOfferRemainingSeats(
            availableSeatCount: 3,
            orderedStops: stops,
            acceptedSegments: [new BookedSegmentInfo(null, paideStopId, 2)]);
        partialInsufficient.Should().Be(1);

        // All legs full -> min is 0
        var allFull = OfferWaitlistNotificationHelper.ComputeOfferRemainingSeats(
            availableSeatCount: 3,
            orderedStops: stops,
            acceptedSegments: [new BookedSegmentInfo(null, null, 3)]);
        allFull.Should().Be(0);
    }

    [Fact]
    public void JoinOfferWaitlistRequestValidator_ShouldValidateSegmentStopIds()
    {
        var validator = new JoinOfferWaitlistRequestValidator();
        var stopA = Guid.NewGuid();
        var stopB = Guid.NewGuid();

        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = stopA, DropoffStopId = stopB })
            .IsValid.Should().BeTrue();
        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = stopA })
            .IsValid.Should().BeTrue();
        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, DropoffStopId = stopB })
            .IsValid.Should().BeTrue();

        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = Guid.Empty })
            .IsValid.Should().BeFalse();
        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, DropoffStopId = Guid.Empty })
            .IsValid.Should().BeFalse();
        validator.Validate(new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = stopA, DropoffStopId = stopA })
            .IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(new[] { 0, 0 }, new[] { 0, 3 }, true)]
    [InlineData(new[] { 0, 1 }, new[] { 0, 3 }, true)]
    [InlineData(new[] { 1, 0 }, new[] { 1, 3 }, true)]
    [InlineData(new[] { 0, 0 }, new[] { 0, 0 }, false)]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2 }, false)]
    [InlineData(new[] { 2, 2 }, new[] { 1, 2 }, false)]
    [InlineData(new[] { 1, 2 }, new[] { 0, 0, 1 }, true)]
    [InlineData(new[] { 1, 2 }, new[] { 0, 0, 0 }, false)]
    public void HasAnyLegSeatIncrease_ShouldDetectPerLegIncreases(
        int[] previousLegRemaining,
        int[] currentLegRemaining,
        bool expected)
    {
        OfferWaitlistNotificationHelper
            .HasAnyLegSeatIncrease(previousLegRemaining, currentLegRemaining)
            .Should().Be(expected);
    }
}