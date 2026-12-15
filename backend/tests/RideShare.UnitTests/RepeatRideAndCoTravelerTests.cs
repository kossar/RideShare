using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class RepeatRideAndCoTravelerTests
{
    [Fact]
    public void CloneTransportAdRequestValidator_RequiresExplicitUtcOffsetStartAt()
    {
        var validator = new CloneTransportAdRequestValidator();

        validator.Validate(new CloneTransportAdRequest
        {
            StartAt = default,
            ReverseRoute = false,
            CopyStopLocations = true
        }).IsValid.Should().BeFalse();

        validator.Validate(new CloneTransportAdRequest
        {
            StartAt = new DateTime(2027, 1, 10, 8, 0, 0, DateTimeKind.Unspecified),
            ReverseRoute = false,
            CopyStopLocations = true
        }).IsValid.Should().BeFalse();

        validator.Validate(new CloneTransportAdRequest
        {
            StartAt = new DateTime(2027, 1, 10, 8, 0, 0, DateTimeKind.Utc),
            ReverseRoute = true,
            CopyStopLocations = false
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void TransportOffer_CloneAsActiveAd_HandlesForwardAndReversedStopsAndPaymentFallback()
    {
        var ownerId = Guid.NewGuid();
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };
        var deletedStop = new TransportOfferStop { Id = Guid.NewGuid(), OrderIndex = 2, City = "Deleted" };
        deletedStop.SoftDelete(DateTime.UtcNow);
        var source = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            ScheduleId = Guid.NewGuid(),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle,
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = false,
            Description = "Warm car",
            StartAt = DateTime.UtcNow.AddDays(-5),
            LuggageSize = ELuggageSize.Medium,
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true,
            InstantBookEnabled = true,
            InstantBookVerifiedOnly = true,
            InstantBookExcludeRecentNoShows = true,
            InstantBookMinRating = 4.5m,
            StopLocations =
            [
                new TransportOfferStop { Id = Guid.NewGuid(), OrderIndex = 0, City = "Mäo", Address = "Mäo terminal", Latitude = 58.9, Longitude = 25.6, EstimatedOffsetMinutes = 55, PriceFromStart = 7m },
                new TransportOfferStop { Id = Guid.NewGuid(), OrderIndex = 1, City = "Põltsamaa", Address = "Kesk 2", Latitude = 58.65, Longitude = 25.97, EstimatedOffsetMinutes = 80, PriceFromStart = 10m },
                deletedStop
            ]
        };

        var futureUtc = DateTime.UtcNow.AddDays(3);

        // 1. Forward clone with stops copied + payment fallback when source had none configured
        var forwardClone = source.CloneAsActiveAd(
            ownerId,
            futureUtc,
            reverseRoute: false,
            copyStopLocations: true,
            startLoc.Id,
            null,
            destLoc.Id,
            null,
            vehicle.Id,
            null);

        forwardClone.IsAd.Should().BeTrue();
        forwardClone.ScheduleId.Should().BeNull();
        forwardClone.AvailableSeatCount.Should().Be(3);
        forwardClone.Price.Should().Be(15m);
        forwardClone.GetAcceptedPaymentMethods().Should().ContainSingle().Which.Should().Be(EPaymentMethod.Cash);
        forwardClone.LuggageSize.Should().Be(ELuggageSize.Medium);
        forwardClone.PetsAllowed.Should().BeTrue();
        forwardClone.SmokingAllowed.Should().BeFalse();
        forwardClone.FlexiblePickup.Should().BeTrue();
        forwardClone.InstantBookEnabled.Should().BeTrue();
        forwardClone.InstantBookMinRating.Should().Be(4.5m);
        forwardClone.StopLocations.Should().HaveCount(2);
        forwardClone.StopLocations!.Select(s => s.City).Should().ContainInOrder("Mäo", "Põltsamaa");
        forwardClone.StopLocations!.Select(s => s.EstimatedOffsetMinutes).Should().ContainInOrder(55, 80);
        forwardClone.StopLocations!.Select(s => s.PriceFromStart).Should().ContainInOrder(7m, 10m);

        // 2. Reverse clone with stops reverses order and clears offsets & cumulative prices
        var reverseClone = source.CloneAsActiveAd(
            ownerId,
            futureUtc,
            reverseRoute: true,
            copyStopLocations: true,
            destLoc.Id,
            null,
            startLoc.Id,
            null,
            vehicle.Id,
            null);

        reverseClone.StartLocationId.Should().Be(destLoc.Id);
        reverseClone.DestinationLocationId.Should().Be(startLoc.Id);
        reverseClone.StopLocations.Should().HaveCount(2);
        reverseClone.StopLocations!.Select(s => (s.OrderIndex, s.City, s.EstimatedOffsetMinutes, s.PriceFromStart))
            .Should().ContainInOrder(
                (0, "Põltsamaa", (int?)null, (decimal?)null),
                (1, "Mäo", (int?)null, (decimal?)null));

        // 3. CopyStopLocations = false omits all stops
        var noStopsClone = source.CloneAsActiveAd(
            ownerId,
            futureUtc,
            reverseRoute: false,
            copyStopLocations: false,
            startLoc.Id,
            null,
            destLoc.Id,
            null,
            vehicle.Id,
            null);
        noStopsClone.StopLocations.Should().BeEmpty();
    }

    [Fact]
    public void AdReferenceHelper_ResolveClonedLocationAndVehicle_ReusesSavedOwnedOrSnapshotsOthers()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        var savedOwned = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var (reusedLocId, reusedLocSnap) = AdReferenceHelper.ResolveClonedLocation(savedOwned, ownerId);
        reusedLocId.Should().Be(savedOwned.Id);
        reusedLocSnap.Should().BeNull();

        var otherUserLoc = new Location { Id = Guid.NewGuid(), UserId = otherUserId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1", IsSnapshot = false };
        var (otherLocId, otherLocSnap) = AdReferenceHelper.ResolveClonedLocation(otherUserLoc, ownerId);
        otherLocId.Should().Be(Guid.Empty);
        otherLocSnap.Should().NotBeNull();
        otherLocSnap!.UserId.Should().Be(ownerId);
        otherLocSnap.IsSnapshot.Should().BeTrue();
        otherLocSnap.City.Should().Be("Tartu");

        var deletedVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Number = "999AAA", IsSnapshot = false };
        deletedVehicle.SoftDelete(DateTime.UtcNow);
        var (vehId, vehSnap) = AdReferenceHelper.ResolveClonedVehicle(deletedVehicle, ownerId);
        vehId.Should().Be(Guid.Empty);
        vehSnap.Should().NotBeNull();
        vehSnap!.IsSnapshot.Should().BeTrue();
        vehSnap.Number.Should().Be("999AAA");
    }

    [Fact]
    public async Task CloneAsync_WhenRepositoryReturnsNonAdCounterRecord_ReturnsNotFoundWithoutSaving()
    {
        var ownerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = otherId, Country = "Estonia", City = "Tallinn", Address = "Secret 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = otherId, Country = "Estonia", City = "Tartu", Address = "Secret 2" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };

        var counterNeed = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = false,
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            PersonCount = 1,
            Price = 10m,
            StartAt = now.AddDays(1)
        };
        var counterOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = false,
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle,
            AvailableSeatCount = 2,
            Price = 12m,
            StartAt = now.AddDays(1)
        };

        var needRepo = CreateProxy<ITransportNeedRepository>((method, _) => method.Name switch
        {
            nameof(ITransportNeedRepository.GetByIdForCloneAsync) => Task.FromResult<TransportNeed?>(counterNeed),
            _ => throw new NotSupportedException(method.Name)
        });
        var offerRepo = CreateProxy<ITransportOfferRepository>((method, _) => method.Name switch
        {
            nameof(ITransportOfferRepository.GetByIdForCloneAsync) => Task.FromResult<TransportOffer?>(counterOffer),
            _ => throw new NotSupportedException(method.Name)
        });
        var userRepo = CreateProxy<IUserRepository>((method, _) => method.Name switch
        {
            nameof(IUserRepository.IsEmailConfirmedAsync) => Task.FromResult(true),
            nameof(IUserRepository.GetNoShowCooldownUntilAsync) => Task.FromResult<DateTime?>(null),
            _ => throw new NotSupportedException(method.Name)
        });
        var saveChangesCalled = false;
        var uow = CreateProxy<IUnitOfWork>((method, args) =>
        {
            if (method.Name == $"get_{nameof(IUnitOfWork.TransportNeeds)}") return needRepo;
            if (method.Name == $"get_{nameof(IUnitOfWork.TransportOffers)}") return offerRepo;
            if (method.Name == $"get_{nameof(IUnitOfWork.Users)}") return userRepo;
            if (method.Name == nameof(IUnitOfWork.SaveChangesAsync))
            {
                saveChangesCalled = true;
                return Task.FromResult(0);
            }

            if (method.Name == nameof(IUnitOfWork.ExecuteInTransactionAsync))
            {
                var action = args![0]!;
                var ct = (CancellationToken)args[1]!;
                return action.GetType().GetMethod("Invoke")!.Invoke(action, [ct]);
            }

            throw new NotSupportedException(method.Name);
        });
        var savedAlerts = CreateProxy<ISavedAlertService>((method, _) => throw new NotSupportedException(method.Name));
        var lifecycle = CreateProxy<IMatchLifecycleService>((method, _) => throw new NotSupportedException(method.Name));
        var clock = new FixedTimeProvider(now);

        var needService = new TransportNeedService(uow, savedAlerts, lifecycle, NullLogger<TransportNeedService>.Instance, clock);
        var offerService = new TransportOfferService(uow, savedAlerts, lifecycle, NullLogger<TransportOfferService>.Instance, clock);

        var request = new CloneTransportAdRequest { StartAt = now.AddDays(3), ReverseRoute = false, CopyStopLocations = true };
        var needResult = await needService.CloneAsync(counterNeed.Id, request, ownerId);
        var offerResult = await offerService.CloneAsync(counterOffer.Id, request, ownerId);

        needResult.Outcome.Should().Be(ServiceOutcome.NotFound);
        offerResult.Outcome.Should().Be(ServiceOutcome.NotFound);
        saveChangesCalled.Should().BeFalse();
    }

    private static T CreateProxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, FakeProxy>();
        ((FakeProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    public class FakeProxy : DispatchProxy
    {
        internal Func<MethodInfo, object?[]?, object?> Handler { get; set; } = default!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
    }
}