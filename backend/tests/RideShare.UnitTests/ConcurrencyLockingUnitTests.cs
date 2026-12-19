using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using Xunit;

namespace RideShare.UnitTests;

public class ConcurrencyLockingUnitTests
{
    [Fact]
    public async Task MarketplaceWriteServices_WhenEmailNotConfirmed_ReturnForbiddenWithEmailVerificationRequiredCode()
    {
        var userId = Guid.NewGuid();
        var uow = new LockingTestUnitOfWork
        {
            UserRepo = { EmailConfirmed = false }
        };

        var offerService = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance);
        var needService = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance);
        var transportService = new RideMatchingService(uow, new NoOpNotificationService());

        var offerResult = await offerService.CreateResultAsync(
            new CreateUpdateTransportOfferModel
            {
                AvailableSeatCount = 2,
                Price = 10m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            },
            userId);
        offerResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        offerResult.ErrorCode.Should().Be(ApiErrorCodes.EmailVerificationRequired);

        var needResult = await needService.CreateResultAsync(
            new CreateUpdateTransportNeedModel
            {
                PersonCount = 1,
                Price = 10m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            },
            userId);
        needResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        needResult.ErrorCode.Should().Be(ApiErrorCodes.EmailVerificationRequired);

        var offerForNeedResult = await transportService.OfferForNeedAsync(
            Guid.NewGuid(),
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "123ABC" },
                AvailableSeatCount = 2,
                Price = 10m
            },
            userId);
        offerForNeedResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        offerForNeedResult.ErrorCode.Should().Be(ApiErrorCodes.EmailVerificationRequired);

        var requestForOfferResult = await transportService.RequestForOfferAsync(
            Guid.NewGuid(),
            new RequestForOfferRequest { PersonCount = 1, Price = 10m },
            userId);
        requestForOfferResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        requestForOfferResult.ErrorCode.Should().Be(ApiErrorCodes.EmailVerificationRequired);

        uow.TransactionCount.Should().Be(0);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task OfferForNeedAsync_WhenLockedNeedBecomesDeleted_ReturnsNotFoundWithoutSaving()
    {
        var needOwnerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = needOwnerId,
            IsAd = true,
            PersonCount = 1,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo =
            {
                Need = need,
                OnLock = n => n.SoftDelete(DateTime.UtcNow)
            }
        };

        var service = new RideMatchingService(uow, new NoOpNotificationService());
        var result = await service.OfferForNeedAsync(
            need.Id,
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "123ABC" },
                AvailableSeatCount = 2,
                Price = 10m
            },
            driverId);

        result.Outcome.Should().Be(ServiceOutcome.NotFound);
        uow.TransactionCount.Should().Be(1);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task OfferForNeedAsync_WhenLockedVehicleBecomesSnapshot_ReturnsBadRequestWithoutSaving()
    {
        var needOwnerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = needOwnerId,
            IsAd = true,
            PersonCount = 1,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            Make = "Honda",
            Model = "Civic",
            Number = "777DRV"
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            VehicleRepo =
            {
                Vehicle = vehicle,
                OnLock = v => v.IsSnapshot = true
            }
        };

        var service = new RideMatchingService(uow, new NoOpNotificationService());
        var result = await service.OfferForNeedAsync(
            need.Id,
            new OfferForNeedRequest
            {
                VehicleId = vehicle.Id,
                AvailableSeatCount = 2,
                Price = 10m
            },
            driverId);

        result.Outcome.Should().Be(ServiceOutcome.BadRequest);
        uow.TransactionCount.Should().Be(1);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.VehicleRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task RequestForOfferAsync_WhenLockedOfferBecomesDeleted_ReturnsNotFoundWithoutSaving()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = o => o.SoftDelete(DateTime.UtcNow)
            }
        };

        var service = new RideMatchingService(uow, new NoOpNotificationService());
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.NotFound);
        uow.TransactionCount.Should().Be(1);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task RequestForOfferAsync_WhenLockedOfferReducesSeatsBelowRequested_ReturnsConflictWithoutSaving()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 2,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = o => o.AvailableSeatCount = 1
            },
            TransportRepo = { AcceptedSeatsForOffer = 1 }
        };

        var service = new RideMatchingService(uow, new NoOpNotificationService());
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.TransactionCount.Should().Be(1);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBook_WhenLockedOfferReducesSeatsBelowRequested_ReturnsConflictWithoutSaving()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 2,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, minRating: 4.0m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = o => o.AvailableSeatCount = 1
            },
            TransportRepo = { AcceptedSeatsForOffer = 1 },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.8, ReviewCount = 3 }
        };

        var service = new RideMatchingService(uow, new NoOpNotificationService());
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.TransactionCount.Should().Be(1);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBook_WhenEligibleUnderLock_CreatesAcceptedMatchAndSendsMatchAccepted()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, minRating: 4.5m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = offer },
            TransportRepo = { AcceptedSeatsForOffer = 1 },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.5, ReviewCount = 2 }
        };
        var notifications = new RecordingNotificationService();

        var service = new RideMatchingService(uow, notifications);
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        result.Data.InstantBookFallback.Should().BeFalse();
        uow.TransportRepo.AddedTransport!.Status.Should().Be(ETransportStatus.Accepted);
        notifications.Recipients.Should().BeEquivalentTo([(passengerId, ENotificationType.MatchAccepted), (driverId, ENotificationType.MatchAccepted)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29.99)]
    public async Task RequestForOfferAsync_InstantBook_WhenPriceBelowExpectedFare_FallsBackToSubmittedWithoutAutoAccepting(
        decimal underpricedTotal)
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, minRating: 4.5m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = offer },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.9, ReviewCount = 5 }
        };
        var notifications = new RecordingNotificationService();

        var service = new RideMatchingService(uow, notifications);
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 2, Price = underpricedTotal },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Submitted");
        result.Data.InstantBookFallback.Should().BeTrue();
        result.Data.InstantBookFallbackReason.Should().Be("PriceBelowListedFare");
        uow.TransportRepo.AddedTransport!.Status.Should().Be(ETransportStatus.Submitted);
        uow.TransportRepo.AddedTransport.TransportNeed!.Price.Should().Be(underpricedTotal);
        notifications.Recipients.Should().BeEquivalentTo([(driverId, ENotificationType.RequestReceived)]);
    }

    [Theory]
    [InlineData(null, 15d, 2, 30d)]
    [InlineData(30d, 15d, 2, 30d)]
    [InlineData(35d, 15d, 2, 35d)]
    [InlineData(0d, 0d, 1, 0d)]
    public async Task RequestForOfferAsync_InstantBook_WhenPriceOmittedOrMeetsExpectedFare_AutoAccepts(
        double? requestedPriceDouble,
        double offerPriceDouble,
        int personCount,
        double expectedStoredPriceDouble)
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = (decimal)offerPriceDouble,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, minRating: 4.5m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = offer },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.9, ReviewCount = 5 }
        };
        var notifications = new RecordingNotificationService();

        var service = new RideMatchingService(uow, notifications);
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest
            {
                PersonCount = personCount,
                Price = requestedPriceDouble.HasValue ? (decimal)requestedPriceDouble.Value : null
            },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        result.Data.InstantBookFallback.Should().BeFalse();
        result.Data.InstantBookFallbackReason.Should().BeNull();
        uow.TransportRepo.AddedTransport!.Status.Should().Be(ETransportStatus.Accepted);
        uow.TransportRepo.AddedTransport.TransportNeed!.Price.Should().Be((decimal)expectedStoredPriceDouble);
        notifications.Recipients.Should().BeEquivalentTo([(passengerId, ENotificationType.MatchAccepted), (driverId, ENotificationType.MatchAccepted)]);
    }

    [Theory]
    [InlineData(true, 5.0, 2, true, 4.5, true, null)]
    [InlineData(false, 5.0, 2, true, 4.5, false, InstantBookEligibilityHelper.EmailNotVerifiedReason)]
    [InlineData(true, null, 0, false, 4.5, false, InstantBookEligibilityHelper.MinRatingNotMetReason)]
    [InlineData(true, 3.9, 4, true, 4.0, false, InstantBookEligibilityHelper.MinRatingNotMetReason)]
    [InlineData(false, null, 0, true, 4.0, false, InstantBookEligibilityHelper.EmailNotVerifiedAndMinRatingNotMetReason)]
    [InlineData(false, 4.0, 1, false, null, true, null)]
    public async Task InstantBookEligibilityHelper_EvaluatesEmailAndRatingRulesConsistently(
        bool emailConfirmed,
        double? averageRating,
        int reviewCount,
        bool verifiedOnly,
        double? minRatingDouble,
        bool expectedEligible,
        string? expectedReason)
    {
        var uow = new LockingTestUnitOfWork
        {
            UserRepo = { EmailConfirmed = emailConfirmed },
            ReviewRepo = { AverageRating = averageRating, ReviewCount = reviewCount }
        };

        var (isEligible, reason) = await InstantBookEligibilityHelper.EvaluateViewerEligibilityAsync(
            uow,
            Guid.NewGuid(),
            verifiedOnly,
            minRatingDouble.HasValue ? (decimal)minRatingDouble.Value : null);

        isEligible.Should().Be(expectedEligible);
        reason.Should().Be(expectedReason);
    }

    [Theory]
    [InlineData(1, 0, true, false, InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason)]
    [InlineData(0, 2, true, false, InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason)]
    [InlineData(0, 1, true, true, null)]
    [InlineData(2, 3, false, true, null)]
    public async Task InstantBookEligibilityHelper_EvaluatesReliabilityGuardrailConsistently(
        int confirmedNoShowsIn90Days,
        int lateCancellationsIn90Days,
        bool excludeRecentNoShows,
        bool expectedEligible,
        string? expectedReason)
    {
        var fixedNow = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var uow = new LockingTestUnitOfWork
        {
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 5.0, ReviewCount = 4 },
            TransportRepo =
            {
                ConfirmedNoShowCountInWindow = confirmedNoShowsIn90Days,
                LateCancellationCountInWindow = lateCancellationsIn90Days
            }
        };

        var (isEligible, reason) = await InstantBookEligibilityHelper.EvaluateViewerEligibilityAsync(
            uow,
            Guid.NewGuid(),
            instantBookVerifiedOnly: true,
            instantBookMinRating: 4.5m,
            instantBookExcludeRecentNoShows: excludeRecentNoShows,
            utcNow: fixedNow);

        isEligible.Should().Be(expectedEligible);
        reason.Should().Be(expectedReason);
        uow.TransportRepo.GetReliabilityMetricsCalls.Should().Be(0);
        if (excludeRecentNoShows)
        {
            uow.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(1);
            uow.TransportRepo.LastNoShowWindowStartUtc.Should().Be(fixedNow.AddDays(-90));
            if (confirmedNoShowsIn90Days == 0)
            {
                uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(1);
                uow.TransportRepo.LastLateCancelWindowStartUtc.Should().Be(fixedNow.AddDays(-90));
            }
            else
            {
                uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
            }
        }
        else
        {
            uow.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(0);
            uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
        }
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBook_WhenReliabilityGuardrailNotMet_FallsBackToSubmittedAndNotifiesDriver()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = fixedNow.UtcDateTime.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, excludeRecentNoShows: true, minRating: 4.5m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = offer },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.9, ReviewCount = 5 },
            TransportRepo = { ConfirmedNoShowCountInWindow = 1 }
        };
        var notifications = new RecordingNotificationService();

        var service = new RideMatchingService(
            uow,
            notifications,
            timeProvider: new FixedTimeProvider(fixedNow.UtcDateTime));
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Submitted");
        result.Data.InstantBookFallback.Should().BeTrue();
        result.Data.InstantBookFallbackReason.Should().Be(InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason);
        uow.TransportRepo.AddedTransport!.Status.Should().Be(ETransportStatus.Submitted);
        uow.TransportRepo.LastNoShowWindowStartUtc.Should().Be(fixedNow.UtcDateTime.AddDays(-90));
        uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
        uow.TransportRepo.GetReliabilityMetricsCalls.Should().Be(0);
        notifications.Recipients.Should().BeEquivalentTo([(driverId, ENotificationType.RequestReceived)]);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBook_WhenLateCancellationGuardrailNotMet_FallsBackToSubmittedWithoutReliabilityFanOut()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = fixedNow.UtcDateTime.AddDays(2)
        };
        offer.ConfigureInstantBook(InstantBookPolicy.Create(true, verifiedOnly: true, excludeRecentNoShows: true, minRating: 4.5m));

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = offer },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.9, ReviewCount = 5 },
            TransportRepo =
            {
                ConfirmedNoShowCountInWindow = 0,
                LateCancellationCountInWindow = 2
            }
        };
        var notifications = new RecordingNotificationService();

        var service = new RideMatchingService(
            uow,
            notifications,
            timeProvider: new FixedTimeProvider(fixedNow.UtcDateTime));
        var result = await service.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Submitted");
        result.Data.InstantBookFallback.Should().BeTrue();
        result.Data.InstantBookFallbackReason.Should().Be(InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason);
        uow.TransportRepo.AddedTransport!.Status.Should().Be(ETransportStatus.Submitted);
        uow.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(1);
        uow.TransportRepo.LastNoShowWindowStartUtc.Should().Be(fixedNow.UtcDateTime.AddDays(-90));
        uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(1);
        uow.TransportRepo.LastLateCancelWindowStartUtc.Should().Be(fixedNow.UtcDateTime.AddDays(-90));
        uow.TransportRepo.GetReliabilityMetricsCalls.Should().Be(0);
        notifications.Recipients.Should().BeEquivalentTo([(driverId, ENotificationType.RequestReceived)]);
    }

    [Theory]
    [InlineData(0, 2, true, false, InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason)]
    [InlineData(0, 1, true, true, null)]
    [InlineData(1, 0, true, false, InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason)]
    [InlineData(0, 3, false, true, null)]
    public async Task TransportOfferService_GetByIdAsync_EvaluatesLateCancellationGuardrailWithoutReliabilityFanOut(
        int confirmedNoShowsIn90Days,
        int lateCancellationsIn90Days,
        bool excludeRecentNoShows,
        bool expectedEligible,
        string? expectedReason)
    {
        var fixedNow = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var driverId = Guid.NewGuid();
        var viewerId = Guid.NewGuid();
        var offerId = Guid.NewGuid();

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                OfferDto = new TransportOfferModel
                {
                    Id = offerId,
                    UserId = driverId,
                    IsOwner = false,
                    InstantBookEnabled = true,
                    InstantBookVerifiedOnly = true,
                    InstantBookMinRating = 4.5m,
                    InstantBookExcludeRecentNoShows = excludeRecentNoShows,
                    AvailableSeatCount = 3,
                    Price = 15m,
                    StartAt = fixedNow.AddDays(2)
                }
            },
            UserRepo = { EmailConfirmed = true },
            ReviewRepo = { AverageRating = 4.9, ReviewCount = 5 },
            TransportRepo =
            {
                ConfirmedNoShowCountInWindow = confirmedNoShowsIn90Days,
                LateCancellationCountInWindow = lateCancellationsIn90Days
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            new FixedTimeProvider(fixedNow));

        var result = await service.GetByIdAsync(offerId, viewerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.InstantBookEligible.Should().Be(expectedEligible);
        result.Data.InstantBookIneligibleReason.Should().Be(expectedReason);
        uow.TransportRepo.GetReliabilityMetricsCalls.Should().Be(0);
        if (excludeRecentNoShows)
        {
            uow.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(1);
            uow.TransportRepo.LastNoShowWindowStartUtc.Should().Be(fixedNow.AddDays(-90));
            if (confirmedNoShowsIn90Days == 0)
            {
                uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(1);
                uow.TransportRepo.LastLateCancelWindowStartUtc.Should().Be(fixedNow.AddDays(-90));
            }
            else
            {
                uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
            }
        }
        else
        {
            uow.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(0);
            uow.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
        }
    }

    [Fact]
    public async Task RequestForOfferAsync_WhenPriceOmitted_DefaultsToPersonCountTimesOfferPrice_AndPreservesCustomPrice()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 4,
            Price = 12.50m,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var uowDefault = new LockingTestUnitOfWork { OfferRepo = { Offer = offer } };
        var serviceDefault = new RideMatchingService(uowDefault, new NoOpNotificationService());
        var defaultResult = await serviceDefault.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 3, Price = null },
            passengerId);

        defaultResult.Outcome.Should().Be(ServiceOutcome.Success);
        uowDefault.TransportRepo.AddedTransport!.TransportNeed!.PersonCount.Should().Be(3);
        uowDefault.TransportRepo.AddedTransport.TransportNeed.Price.Should().Be(37.50m);

        var uowCustom = new LockingTestUnitOfWork { OfferRepo = { Offer = offer } };
        var serviceCustom = new RideMatchingService(uowCustom, new NoOpNotificationService());
        var customResult = await serviceCustom.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 3, Price = 30m },
            passengerId);

        customResult.Outcome.Should().Be(ServiceOutcome.Success);
        uowCustom.TransportRepo.AddedTransport!.TransportNeed!.PersonCount.Should().Be(3);
        uowCustom.TransportRepo.AddedTransport.TransportNeed.Price.Should().Be(30m);
    }

    [Fact]
    public async Task TransportOfferService_CreateAsync_WhenLockedLocationBecomesDeleted_ReturnsNullWithoutSaving()
    {
        var userId = Guid.NewGuid();
        var loc = new Location
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };

        var uow = new LockingTestUnitOfWork
        {
            LocationRepo =
            {
                Locations = { [loc.Id] = loc },
                OnLock = l => l.SoftDelete(DateTime.UtcNow)
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance);

        var created = await service.CreateAsync(new CreateUpdateTransportOfferModel
        {
            StartLocationId = loc.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Ford", Model = "Focus", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        }, userId);

        created.Should().BeNull();
        uow.TransactionCount.Should().Be(1);
        uow.LocationRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportNeedService_CreateAsync_WhenLockedLocationBecomesSnapshot_ReturnsNullWithoutSaving()
    {
        var userId = Guid.NewGuid();
        var loc = new Location
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };

        var uow = new LockingTestUnitOfWork
        {
            LocationRepo =
            {
                Locations = { [loc.Id] = loc },
                OnLock = l => l.IsSnapshot = true
            }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance);

        var created = await service.CreateAsync(new CreateUpdateTransportNeedModel
        {
            StartLocationId = loc.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        }, userId);

        created.Should().BeNull();
        uow.TransactionCount.Should().Be(1);
        uow.LocationRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportOfferService_DeleteScheduleAsync_LocksAllAndExcludesConcurrentlyDeletedOccurrences()
    {
        var userId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var offer1 = new TransportOffer
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            UserId = userId,
            ScheduleId = scheduleId,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        var offer2 = new TransportOffer
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000002"),
            UserId = userId,
            ScheduleId = scheduleId,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        };

        var callLog = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                ScheduleOffers = [offer2, offer1],
                OnLock = o =>
                {
                    callLog.Add($"lock:{o.Id}");
                    if (o.Id == offer1.Id)
                    {
                        o.SoftDelete(DateTime.UtcNow);
                    }
                }
            },
            TransportRepo =
            {
                OnQueryOfferMatches = ids =>
                {
                    callLog.Add($"query:{string.Join(",", ids)}");
                }
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance);

        var deleted = await service.DeleteScheduleAsync(scheduleId, userId);

        deleted.IsSuccess.Should().BeTrue();
        uow.OfferRepo.LockCalls.Should().Be(2);
        callLog.Should().ContainInOrder($"lock:{offer1.Id}", $"lock:{offer2.Id}", $"query:{offer2.Id}");
        uow.OfferRepo.RemovedOffers.Should().ContainSingle(o => o.Id == offer2.Id);
    }

    [Fact]
    public async Task TransportOfferService_DeleteScheduleAsync_WhenOccurrenceHasHistoricalMatch_ReturnsConflictWithoutDeleting()
    {
        var userId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ScheduleId = scheduleId,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { ScheduleOffers = [offer] },
            TransportRepo = { HasHistoricalMatchForOffer = true }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance);

        var result = await service.DeleteScheduleAsync(scheduleId, userId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.OfferRepo.RemovedOffers.Should().BeEmpty();
    }

    [Fact]
    public async Task MatchLifecycleService_CancelActiveMatchesAndFutureAdsForUserAsync_LocksAdsBeforeQueryingMatches()
    {
        var userId = Guid.NewGuid();
        var utcNow = DateTime.UtcNow;
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            StartAt = utcNow.AddDays(2)
        };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            StartAt = utcNow.AddDays(3)
        };

        var callLog = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                FutureOpenAds = [offer],
                OnLock = _ => callLog.Add("lock-offer")
            },
            NeedRepo =
            {
                FutureOpenAds = [need],
                OnLock = _ => callLog.Add("lock-need")
            },
            TransportRepo =
            {
                OnQueryUserMatches = () => callLog.Add("query-user"),
                OnQueryOfferMatches = _ => callLog.Add("query-offers"),
                OnQueryNeedMatches = _ => callLog.Add("query-needs")
            }
        };

        var service = new MatchLifecycleService(uow, new NoOpNotificationService());
        await service.CancelActiveMatchesAndFutureAdsForUserAsync(userId, utcNow, "Locked", "locked");

        callLog.Should().ContainInOrder("lock-offer", "lock-need", "query-user", "query-offers", "query-needs");
        uow.OfferRepo.RemovedOffers.Should().ContainSingle(o => o.Id == offer.Id);
        uow.NeedRepo.RemovedNeeds.Should().ContainSingle(n => n.Id == need.Id);
    }

    [Fact]
    public async Task MatchLifecycleService_CancelActiveMatchesAndFutureAdsForUserAsync_PassesSubmittedAndAcceptedStatuses_AndSkipsUncancelledMatches()
    {
        var userId = Guid.NewGuid();
        var otherAcceptedUserId = Guid.NewGuid();
        var otherNoShowUserId = Guid.NewGuid();
        var utcNow = DateTime.UtcNow;

        var stillActiveMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(otherAcceptedUserId, "a@test.com", "Alice", false),
            new ActiveMatchParticipantInfo(userId, "u@test.com", "User", false));
        var concurrentlyNoShowMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Pärnu",
            new ActiveMatchParticipantInfo(otherNoShowUserId, "b@test.com", "Bob", false),
            new ActiveMatchParticipantInfo(userId, "u@test.com", "User", false));

        var uow = new LockingTestUnitOfWork
        {
            TransportRepo =
            {
                UpcomingActiveMatches = [stillActiveMatch, concurrentlyNoShowMatch],
                CancelMatchesHandler = (ids, _, _) =>
                    Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid> { stillActiveMatch.TransportId })
            }
        };

        var service = new MatchLifecycleService(uow, new NoOpNotificationService());
        var cascade = await service.CancelActiveMatchesAndFutureAdsForUserAsync(
            userId,
            utcNow,
            "Participant account was deleted.",
            "the other participant deleted their account.");

        uow.TransportRepo.CancelCalls.Should().ContainSingle();
        uow.TransportRepo.CancelCalls[0].AllowedStatuses.Should()
            .BeEquivalentTo([ETransportStatus.Submitted, ETransportStatus.Accepted]);
        cascade.Notifications.Should().ContainSingle(n => n.RelatedTransportId == stillActiveMatch.TransportId);
        cascade.RealtimeEvents.Should().ContainSingle(e => e.Event.TransportId == stillActiveMatch.TransportId);
        uow.TripShareRepo.ExpiredTransportIds.Should().Equal(stillActiveMatch.TransportId);
    }

    [Fact]
    public async Task MatchLifecycleService_CancelActiveMatchesAndFutureAdsForUserAsync_ClaimsWaitlistAfterCancelAndDispatchesWithCancellationTokenNone()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var waitlistedUserId = Guid.NewGuid();
        var utcNow = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

        var survivingOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 2,
            StartAt = utcNow.AddDays(2),
            StartLocation = new Location { Id = Guid.NewGuid(), City = "Tallinn", Country = "Estonia" },
            DestinationLocation = new Location { Id = Guid.NewGuid(), City = "Tartu", Country = "Estonia" }
        };

        var acceptedMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            survivingOffer.Id,
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(passengerId, "pax@test.com", "Passenger", false),
            new ActiveMatchParticipantInfo(driverId, "drv@test.com", "Driver", false),
            Status: ETransportStatus.Accepted,
            StartAt: survivingOffer.StartAt);

        var callLog = new List<string>();
        var uow = new LockingTestUnitOfWork();
        uow.OfferRepo.Offer = survivingOffer;
        uow.OfferRepo.OnLock = o => callLog.Add($"lock-offer:{o.Id}");
        uow.TransportRepo.UpcomingActiveMatches = [acceptedMatch];
        uow.TransportRepo.AcceptedSeatsForOffer = 2;
        uow.TransportRepo.CancelMatchesHandler = (ids, _, _) =>
        {
            callLog.Add("cancel-matches");
            uow.TransportRepo.AcceptedSeatsForOffer = 1;
            return Task.FromResult<IReadOnlySet<Guid>>(ids.ToHashSet());
        };
        uow.OfferWaitlistRepo.ClaimHandler = (offerId, ownerId, _, legRemaining, _) =>
        {
            callLog.Add($"claim-waitlist:{offerId}:{legRemaining[0]}");
            return Task.FromResult<IReadOnlyList<WaitlistNotificationRecipient>>(
            [
                new WaitlistNotificationRecipient(waitlistedUserId, "wait@test.com", "Waiter", "en", 1, legRemaining[0])
            ]);
        };

        var recordingNotifications = new RecordingWaitlistNotificationService();
        var service = new MatchLifecycleService(uow, recordingNotifications);

        var cascade = await service.CancelActiveMatchesAndFutureAdsForUserAsync(
            passengerId,
            utcNow,
            "Participant account was suspended.",
            "the other participant's account was suspended.");

        callLog.Should().ContainInOrder(
            $"lock-offer:{survivingOffer.Id}",
            "cancel-matches",
            $"claim-waitlist:{survivingOffer.Id}:1");
        cascade.WaitlistBatches.Should().ContainSingle(b =>
            b.OfferId == survivingOffer.Id
            && b.OriginCity == "Tallinn"
            && b.DestinationCity == "Tartu"
            && b.Recipients.Count == 1
            && b.Recipients[0].UserId == waitlistedUserId);

        using var cancelledCts = new CancellationTokenSource();
        cancelledCts.Cancel();
        await service.DispatchCancellationNotificationsAsync(cascade, cancelledCts.Token);

        recordingNotifications.Calls.Should().ContainSingle(c =>
            c.Type == ENotificationType.AlertMatched
            && c.CancellationToken == CancellationToken.None
            && c.Recipients.Count == 1
            && c.Recipients[0].RecipientUserId == waitlistedUserId
            && c.Recipients[0].LinkUrl == $"/transportoffers/{survivingOffer.Id}");
    }

    [Fact]
    public async Task UserBlockService_BlockUserAsync_PassesSubmittedOnlyStatusPredicate_AndBroadcastsOnlyCancelledIds()
    {
        var blockerId = Guid.NewGuid();
        var blockedUserId = Guid.NewGuid();
        var stillSubmittedMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(blockedUserId, "b@test.com", "Bob", false),
            new ActiveMatchParticipantInfo(blockerId, "a@test.com", "Alice", false));
        var concurrentlyAcceptedMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Narva",
            new ActiveMatchParticipantInfo(blockedUserId, "b@test.com", "Bob", false),
            new ActiveMatchParticipantInfo(blockerId, "a@test.com", "Alice", false));

        var uow = new LockingTestUnitOfWork
        {
            UserBlockRepo = { ActiveUserExists = true },
            TransportRepo =
            {
                SubmittedMatchesBetweenUsers = [stillSubmittedMatch, concurrentlyAcceptedMatch],
                HasUpcomingAcceptedRideBetweenUsers = true,
                CancelMatchesHandler = (_, _, _) =>
                    Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid> { stillSubmittedMatch.TransportId })
            }
        };
        var realtime = new RecordingRealtimeNotifier();
        var service = new UserBlockService(uow, realtime);

        var result = await service.BlockUserAsync(
            blockerId,
            new RideShare.Application.DTOs.Identity.CreateUserBlockRequest { BlockedUserId = blockedUserId });

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.HasUpcomingAcceptedRide.Should().BeTrue();
        uow.TransportRepo.CancelCalls.Should().ContainSingle();
        uow.TransportRepo.CancelCalls[0].AllowedStatuses.Should().Equal(ETransportStatus.Submitted);
        realtime.BroadcastedEvents.Should().ContainSingle(e => e.TransportId == stillSubmittedMatch.TransportId);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_LocksNeedRow_AndRejectsPersonCountExceedingAcceptedOfferSeats()
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 2,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            TransportRepo = { AcceptedOfferSeatCountForNeed = 2 }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.TransactionCount.Should().Be(1);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_WhenConcurrentAcceptCommitsBeforeLock_RejectsExceedingPersonCount()
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };

        var uow = new LockingTestUnitOfWork();
        uow.NeedRepo.Need = need;
        uow.NeedRepo.OnLock = _ => uow.TransportRepo.AcceptedOfferSeatCountForNeed = 2;

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_AllowsPersonCountWithinAcceptedOfferSeats()
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            TransportRepo = { AcceptedOfferSeatCountForNeed = 3 }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        need.PersonCount.Should().Be(3);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_ForLinkedOffer_LocksOfferRowAndRejectsOverbookingRemainingSeats()
    {
        var userId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var linkedOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocation = startLoc,
            DestinationLocation = destLoc
        };
        var selfTransportId = Guid.NewGuid();
        var otherTransportId = Guid.NewGuid();
        var lockOrder = new List<string>();

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo =
            {
                Need = need,
                OnLock = _ => lockOrder.Add("need")
            },
            OfferRepo =
            {
                Offer = linkedOffer,
                OnLock = _ => lockOrder.Add("offer")
            },
            TransportRepo =
            {
                AcceptedMatchForNeed = new AcceptedNeedMatchInfo(
                    selfTransportId,
                    linkedOffer.Id,
                    OfferIsAd: true,
                    OfferAvailableSeatCount: 3,
                    PickupStopId: null,
                    DropoffStopId: null),
                AcceptedSegmentsWithIds =
                [
                    (selfTransportId, new BookedSegmentInfo(null, null, 1)),
                    (otherTransportId, new BookedSegmentInfo(null, null, 2))
                ]
            }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        // 3 total seats - 2 occupied by another passenger = 1 remaining -> PersonCount 2 must be rejected
        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 2,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        lockOrder.Should().Equal("need", "offer");
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_ForLinkedOffer_WhenConcurrentBookingCommitsBeforeOfferLock_RejectsOverbooking()
    {
        var userId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var linkedOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocation = startLoc,
            DestinationLocation = destLoc
        };
        var selfTransportId = Guid.NewGuid();

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            OfferRepo = { Offer = linkedOffer },
            TransportRepo =
            {
                AcceptedMatchForNeed = new AcceptedNeedMatchInfo(
                    selfTransportId,
                    linkedOffer.Id,
                    OfferIsAd: true,
                    OfferAvailableSeatCount: 3,
                    PickupStopId: null,
                    DropoffStopId: null),
                AcceptedSegmentsWithIds = [(selfTransportId, new BookedSegmentInfo(null, null, 1))]
            }
        };
        uow.OfferRepo.OnLock = _ =>
        {
            // Another passenger's 2-seat booking commits right before we acquire the offer row lock
            uow.TransportRepo.AcceptedSegmentsWithIds.Add((Guid.NewGuid(), new BookedSegmentInfo(null, null, 2)));
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 2,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_ForLinkedOffer_AllowsIncreaseWithinRemainingSegmentCapacity()
    {
        var userId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var linkedOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 4,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocation = startLoc,
            DestinationLocation = destLoc
        };
        var selfTransportId = Guid.NewGuid();
        var otherTransportId = Guid.NewGuid();

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            OfferRepo = { Offer = linkedOffer },
            TransportRepo =
            {
                AcceptedMatchForNeed = new AcceptedNeedMatchInfo(
                    selfTransportId,
                    linkedOffer.Id,
                    OfferIsAd: true,
                    OfferAvailableSeatCount: 4,
                    PickupStopId: null,
                    DropoffStopId: null),
                AcceptedSegmentsWithIds =
                [
                    (selfTransportId, new BookedSegmentInfo(null, null, 1)),
                    (otherTransportId, new BookedSegmentInfo(null, null, 2))
                ]
            }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        // 4 total seats - 2 occupied by another passenger = 2 remaining -> PersonCount 2 succeeds
        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 2,
            Price = 15m,
            StartAt = now.AddDays(2)
        }, userId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        need.PersonCount.Should().Be(2);
        uow.NeedRepo.LockCalls.Should().Be(1);
        uow.OfferRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task TransportOfferService_UpdateAsync_ReschedulingWithAcceptedMatches_LocksUsersDeterministicallyAfterOfferAndEnforcesConflictWindow()
    {
        var ownerId = Guid.Parse("00000000-0000-0000-0000-000000000020");
        var passengerHigh = Guid.Parse("00000000-0000-0000-0000-000000000030");
        var passengerLow = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var originalStart = now.AddDays(2);
        var rescheduledStart = now.AddDays(3);

        var startLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "501AAA" };
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = originalStart,
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = _ => events.Add("lock-offer")
            },
            UserRepo =
            {
                OnLockUsers = ids => events.Add($"lock-users:{string.Join(",", ids)}")
            },
            TransportRepo =
            {
                AcceptedOfferMatches =
                [
                    new AcceptedOfferMatchInfo(Guid.NewGuid(), passengerHigh, originalStart),
                    new AcceptedOfferMatchInfo(Guid.NewGuid(), passengerLow, originalStart)
                ],
                OverlappingUserIds = { passengerHigh },
                OnOverlapCheck = uid => events.Add($"check-overlap:{uid}")
            }
        };

        var customWindow = TimeSpan.FromMinutes(90);
        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now),
            scheduleConflictOptions: new ScheduleConflictOptions { DepartureWindow = customWindow });

        var result = await service.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = rescheduledStart,
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = vehicle.Id
        }, ownerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be(ApiErrorCodes.ScheduleConflict);
        uow.SaveChangesCount.Should().Be(0);

        events[0].Should().Be("lock-offer");
        events[1].Should().Be($"lock-users:{passengerLow},{ownerId},{passengerHigh}");
        uow.TransportRepo.OverlapChecks.Should().OnlyContain(c =>
            c.StartAtUtc == rescheduledStart
            && c.ConflictWindow == customWindow
            && c.ExcludeOfferId == offer.Id
            && c.ExcludeNeedId == null);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_ReschedulingWithAcceptedMatch_LocksUsersDeterministicallyAfterNeedAndEnforcesConflictWindow()
    {
        var ownerId = Guid.Parse("00000000-0000-0000-0000-000000000040");
        var driverId = Guid.Parse("00000000-0000-0000-0000-000000000015");
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var originalStart = now.AddDays(2);
        var rescheduledStart = now.AddDays(3);

        var startLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = originalStart,
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            NeedRepo =
            {
                Need = need,
                OnLock = _ => events.Add("lock-need")
            },
            UserRepo =
            {
                OnLockUsers = ids => events.Add($"lock-users:{string.Join(",", ids)}")
            },
            TransportRepo =
            {
                AcceptedMatchForNeed = new AcceptedNeedMatchInfo(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    OfferIsAd: false,
                    OfferAvailableSeatCount: 3,
                    PickupStopId: null,
                    DropoffStopId: null,
                    OfferUserId: driverId),
                OverlappingUserIds = { driverId },
                OnOverlapCheck = uid => events.Add($"check-overlap:{uid}")
            }
        };

        var customWindow = TimeSpan.FromMinutes(75);
        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            timeProvider: new FixedTimeProvider(now),
            scheduleConflictOptions: new ScheduleConflictOptions { DepartureWindow = customWindow });

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            PersonCount = 1,
            Price = 15m,
            StartAt = rescheduledStart,
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id
        }, ownerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be(ApiErrorCodes.ScheduleConflict);
        uow.SaveChangesCount.Should().Be(0);

        events[0].Should().Be("lock-need");
        events[1].Should().Be($"lock-users:{driverId},{ownerId}");
        uow.TransportRepo.OverlapChecks.Should().OnlyContain(c =>
            c.StartAtUtc == rescheduledStart
            && c.ConflictWindow == customWindow
            && c.ExcludeOfferId == null
            && c.ExcludeNeedId == need.Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    public async Task UpdateAsync_WhenListingAlreadyDepartedOrAtBoundary_ReturnsConflictForOfferAndNeed(int offsetMinutesFromNow)
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = userId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };

        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddMinutes(offsetMinutesFromNow),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddMinutes(offsetMinutesFromNow),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            OfferRepo = { Offer = offer }
        };
        var clock = new FixedTimeProvider(now);
        var needService = new TransportNeedService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportNeedService>.Instance, clock);
        var offerService = new TransportOfferService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportOfferService>.Instance, clock);

        var needRes = await needService.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 1,
            Price = 20m,
            StartAt = now.AddDays(1)
        }, userId);

        var offerRes = await offerService.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddDays(1)
        }, userId);

        needRes.Outcome.Should().Be(ServiceOutcome.Conflict);
        offerRes.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task UpdateAsync_WhenHistoricalCompletedOrNoShowMatchesExist_ReturnsConflictForOfferAndNeed()
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = userId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };

        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            OfferRepo = { Offer = offer },
            TransportRepo =
            {
                HasHistoricalMatchForNeed = true,
                HasHistoricalMatchForOffer = true
            }
        };
        var clock = new FixedTimeProvider(now);
        var needService = new TransportNeedService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportNeedService>.Instance, clock);
        var offerService = new TransportOfferService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportOfferService>.Instance, clock);

        var needRes = await needService.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 1,
            Price = 20m,
            StartAt = now.AddDays(3)
        }, userId);

        var offerRes = await offerService.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddDays(3)
        }, userId);

        needRes.Outcome.Should().Be(ServiceOutcome.Conflict);
        offerRes.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public async Task UpdateAsync_WhenMovingStartAtToPastOrPresent_ReturnsBadRequestForOfferAndNeed(int offsetMinutesFromNow)
    {
        var userId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var startLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var destLoc = new Location { Id = Guid.NewGuid(), UserId = userId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = userId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };

        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc
        };
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = startLoc.Id,
            StartLocation = startLoc,
            DestinationLocationId = destLoc.Id,
            DestinationLocation = destLoc,
            VehicleId = vehicle.Id,
            Vehicle = vehicle
        };

        var uow = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = need },
            OfferRepo = { Offer = offer }
        };
        var clock = new FixedTimeProvider(now);
        var needService = new TransportNeedService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportNeedService>.Instance, clock);
        var offerService = new TransportOfferService(uow, new NoOpSavedAlertService(), new NoOpMatchLifecycleService(), NullLogger<TransportOfferService>.Instance, clock);

        var needRes = await needService.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddMinutes(offsetMinutesFromNow)
        }, userId);

        var offerRes = await offerService.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddMinutes(offsetMinutesFromNow)
        }, userId);

        needRes.Outcome.Should().Be(ServiceOutcome.BadRequest);
        offerRes.Outcome.Should().Be(ServiceOutcome.BadRequest);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Theory]
    [InlineData(ETransportStatus.Cancelled)]
    [InlineData(ETransportStatus.Completed)]
    [InlineData(ETransportStatus.NoShow)]
    public async Task TripShareService_CreateOrGetShareLinkAsync_LocksTransportAndReturnsConflict_WhenRideBecomesTerminal(
        ETransportStatus terminalStatus)
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var uow = new LockingTestUnitOfWork
        {
            TransportRepo =
            {
                ShareAccessInfo = new TransportShareAccessInfo(
                    transportId,
                    ETransportStatus.Accepted,
                    passengerId,
                    driverId,
                    now.AddDays(1)),
                OnLockForShareLink = current => current with { Status = terminalStatus }
            }
        };

        var service = new TripShareService(uow, timeProvider: new FixedTimeProvider(now));
        var result = await service.CreateOrGetShareLinkAsync(transportId, passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.TransactionCount.Should().Be(1);
        uow.TransportRepo.ShareLockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
        uow.TripShareRepo.AddedShares.Should().BeEmpty();
    }

    [Fact]
    public async Task TripShareService_CreateOrGetShareLinkAsync_OnUniqueConstraintViolation_ClearsTrackerAndReturnsCommittedShare()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var committedShare = new TripShare
        {
            Id = Guid.NewGuid(),
            TransportId = transportId,
            CreatedByUserId = passengerId,
            Token = "committed-concurrent-token-123456",
            ExpiresAtUtc = now.AddDays(1).AddHours(24),
            CreatedAt = now
        };

        var uow = new LockingTestUnitOfWork
        {
            TransportRepo =
            {
                ShareAccessInfo = new TransportShareAccessInfo(
                    transportId,
                    ETransportStatus.Accepted,
                    passengerId,
                    driverId,
                    now.AddDays(1))
            }
        };
        uow.OnSaveChanges = () =>
        {
            uow.TripShareRepo.ActiveShare = committedShare;
            throw new UniqueConstraintViolationException(
                "IX_TripShares_Transport_User_Active",
                new InvalidOperationException("Simulated duplicate active TripShare."));
        };

        var service = new TripShareService(uow, timeProvider: new FixedTimeProvider(now));
        var result = await service.CreateOrGetShareLinkAsync(transportId, passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Token.Should().Be(committedShare.Token);
        uow.ClearChangeTrackerCount.Should().Be(1);
        uow.TransactionCount.Should().Be(1);
        uow.TransportRepo.ShareLockCalls.Should().Be(1);
    }

    [Fact]
    public async Task TripShareService_CreateOrGetShareLinkAsync_RevokesExpiredShareBeforeInsertingNewActiveShare()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var uow = new LockingTestUnitOfWork
        {
            TransportRepo =
            {
                ShareAccessInfo = new TransportShareAccessInfo(
                    transportId,
                    ETransportStatus.Accepted,
                    passengerId,
                    driverId,
                    now.AddDays(1))
            }
        };

        var service = new TripShareService(uow, timeProvider: new FixedTimeProvider(now));
        var result = await service.CreateOrGetShareLinkAsync(transportId, passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        uow.TripShareRepo.RevokeExpiredCalls.Should().Be(1);
        uow.TripShareRepo.AddedShares.Should().ContainSingle();
        uow.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_CommitsUserLockAndRevocationInFirstTx_ThenCancelsAdsAndMatchesInSecondTx()
    {
        var adminId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = targetUserId,
            IsAd = true,
            AvailableSeatCount = 2,
            Price = 15m,
            StartAt = now.AddDays(2)
        };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = targetUserId,
            IsAd = true,
            PersonCount = 1,
            Price = 10m,
            StartAt = now.AddDays(3)
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                FutureOpenAds = [offer],
                OnLock = o => events.Add($"lock-offer:{o.Id}")
            },
            NeedRepo =
            {
                FutureOpenAds = [need],
                OnLock = n => events.Add($"lock-need:{n.Id}")
            },
            UserRepo =
            {
                OnLockUsers = ids => events.Add($"lock-users:{string.Join(",", ids)}")
            },
            OnSaveChanges = () => events.Add("save-changes")
        };

        var timeProvider = new FixedTimeProvider(now);
        var matchLifecycle = new MatchLifecycleService(uow, new NoOpNotificationService(), timeProvider: timeProvider);
        var gateway = new RecordingIdentityAdminGateway(
            getResult: ServiceResult.Ok(new AdminUserModel { Id = targetUserId, IsAdmin = false }),
            lockResult: ServiceResult.Ok(new AdminUserModel { Id = targetUserId, IsLockedOut = true }),
            events: events);
        var sessionRevocation = new RecordingSessionRevocationService(events);
        var service = new ModerationService(
            uow,
            matchLifecycle,
            timeProvider: timeProvider,
            identityAdminGateway: gateway,
            sessionRevocationService: sessionRevocation);

        var result = await service.LockUserAsync(targetUserId, adminId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.IsLockedOut.Should().BeTrue();
        uow.TransactionCount.Should().Be(2);
        uow.SaveChangesCount.Should().Be(2);
        events.Should().Equal(
            "get-admin-user",
            $"lock-users:{targetUserId}",
            "gateway-lock-user",
            "revoke-sessions",
            "save-changes",
            $"lock-offer:{offer.Id}",
            $"lock-need:{need.Id}",
            "save-changes",
            "disconnect-user");
    }

    [Fact]
    public async Task CreationAndMatchingServices_RejectInactiveActingUser_AfterAcquiringUserRowLock()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FixedTimeProvider(now);
        var actingUserId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var startLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = actingUserId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };
        var destLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = actingUserId,
            Country = "Estonia",
            City = "Tartu",
            Address = "Raekoja 1"
        };
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            UserId = actingUserId,
            Make = "Skoda",
            Model = "Octavia",
            Number = "123ABC"
        };

        // 1. RideMatchingService.RequestForOfferAsync rejects acting user suspended before User row lock
        {
            var offer = new TransportOffer
            {
                Id = Guid.NewGuid(),
                UserId = otherUserId,
                StartLocationId = startLocation.Id,
                DestinationLocationId = destLocation.Id,
                VehicleId = vehicle.Id,
                AvailableSeatCount = 3,
                Price = 15m,
                IsAd = true,
                StartAt = now.AddDays(2)
            };
            var actingUserLockedOut = false;
            var uow = new LockingTestUnitOfWork
            {
                OfferRepo = { Offer = offer },
                UserRepo =
                {
                    OnLockUsers = _ => actingUserLockedOut = true,
                    IsActiveHandler = id => id != actingUserId || !actingUserLockedOut
                }
            };
            var service = new RideMatchingService(uow, new NoOpNotificationService(), timeProvider: timeProvider);
            var result = await service.RequestForOfferAsync(
                offer.Id,
                new RequestForOfferRequest { PersonCount = 1 },
                actingUserId);

            result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
            uow.SaveChangesCount.Should().Be(0);
        }

        // 2. RideMatchingService.OfferForNeedAsync rejects acting user suspended before User row lock
        {
            var need = new TransportNeed
            {
                Id = Guid.NewGuid(),
                UserId = otherUserId,
                StartLocationId = startLocation.Id,
                DestinationLocationId = destLocation.Id,
                PersonCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = now.AddDays(2)
            };
            var actingUserLockedOut = false;
            var uow = new LockingTestUnitOfWork
            {
                NeedRepo = { Need = need },
                VehicleRepo = { Vehicle = vehicle },
                UserRepo =
                {
                    OnLockUsers = _ => actingUserLockedOut = true,
                    IsActiveHandler = id => id != actingUserId || !actingUserLockedOut
                }
            };
            var service = new RideMatchingService(uow, new NoOpNotificationService(), timeProvider: timeProvider);
            var result = await service.OfferForNeedAsync(
                need.Id,
                new OfferForNeedRequest
                {
                    VehicleId = vehicle.Id,
                    AvailableSeatCount = 2,
                    Price = 15m
                },
                actingUserId);

            result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
            uow.SaveChangesCount.Should().Be(0);
        }

        // 3. TransportOfferService.CreateResultAsync locks User and rejects inactive acting user
        {
            var lockedIds = new List<Guid>();
            var actingUserLockedOut = false;
            var uow = new LockingTestUnitOfWork
            {
                LocationRepo = { Locations = { [startLocation.Id] = startLocation, [destLocation.Id] = destLocation } },
                VehicleRepo = { Vehicle = vehicle },
                UserRepo =
                {
                    OnLockUsers = ids =>
                    {
                        lockedIds.AddRange(ids);
                        actingUserLockedOut = true;
                    },
                    IsActiveHandler = id => id != actingUserId || !actingUserLockedOut
                }
            };
            var service = new TransportOfferService(
                uow,
                new NoOpSavedAlertService(),
                new MatchLifecycleService(uow, new NoOpNotificationService(), timeProvider: timeProvider),
                NullLogger<TransportOfferService>.Instance,
                timeProvider: timeProvider);
            var result = await service.CreateResultAsync(
                new CreateUpdateTransportOfferModel
                {
                    StartLocationId = startLocation.Id,
                    DestinationLocationId = destLocation.Id,
                    VehicleId = vehicle.Id,
                    AvailableSeatCount = 3,
                    Price = 15m,
                    IsAd = true,
                    StartAt = now.AddDays(2)
                },
                actingUserId);

            result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
            lockedIds.Should().Equal(actingUserId);
            uow.SaveChangesCount.Should().Be(0);
        }

        // 4. TransportOfferService.JoinWaitlistAsync rejects inactive acting user after User lock
        {
            var offer = new TransportOffer
            {
                Id = Guid.NewGuid(),
                UserId = otherUserId,
                StartLocationId = startLocation.Id,
                DestinationLocationId = destLocation.Id,
                VehicleId = vehicle.Id,
                AvailableSeatCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = now.AddDays(2)
            };
            var actingUserLockedOut = false;
            var uow = new LockingTestUnitOfWork
            {
                OfferRepo = { Offer = offer },
                TransportRepo = { AcceptedSeatsForOffer = 1 },
                UserRepo =
                {
                    OnLockUsers = _ => actingUserLockedOut = true,
                    IsActiveHandler = id => id != actingUserId || !actingUserLockedOut
                }
            };
            var service = new TransportOfferService(
                uow,
                new NoOpSavedAlertService(),
                new MatchLifecycleService(uow, new NoOpNotificationService(), timeProvider: timeProvider),
                NullLogger<TransportOfferService>.Instance,
                timeProvider: timeProvider);
            var result = await service.JoinWaitlistAsync(
                offer.Id,
                new JoinOfferWaitlistRequest { RequestedSeats = 1 },
                actingUserId);

            result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
            uow.SaveChangesCount.Should().Be(0);
        }

        // 5. TransportNeedService.CreateResultAsync locks User and rejects inactive acting user
        {
            var lockedIds = new List<Guid>();
            var actingUserLockedOut = false;
            var uow = new LockingTestUnitOfWork
            {
                LocationRepo = { Locations = { [startLocation.Id] = startLocation, [destLocation.Id] = destLocation } },
                UserRepo =
                {
                    OnLockUsers = ids =>
                    {
                        lockedIds.AddRange(ids);
                        actingUserLockedOut = true;
                    },
                    IsActiveHandler = id => id != actingUserId || !actingUserLockedOut
                }
            };
            var service = new TransportNeedService(
                uow,
                new NoOpSavedAlertService(),
                new MatchLifecycleService(uow, new NoOpNotificationService(), timeProvider: timeProvider),
                NullLogger<TransportNeedService>.Instance,
                timeProvider: timeProvider);
            var result = await service.CreateResultAsync(
                new CreateUpdateTransportNeedModel
                {
                    StartLocationId = startLocation.Id,
                    DestinationLocationId = destLocation.Id,
                    PersonCount = 1,
                    Price = 15m,
                    IsAd = true,
                    StartAt = now.AddDays(2)
                },
                actingUserId);

            result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
            lockedIds.Should().Equal(actingUserId);
            uow.SaveChangesCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_WhenTargetIsAdminOrNotFound_FailsFastWithoutAcquiringLocks()
    {
        var adminId = Guid.NewGuid();
        var otherAdminId = Guid.NewGuid();
        var missingUserId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FixedTimeProvider(now);

        // Case 1: Target is an Admin
        var adminEvents = new List<string>();
        var uowAdmin = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                FutureOpenAds = [new TransportOffer { Id = Guid.NewGuid(), UserId = otherAdminId, IsAd = true, StartAt = now.AddDays(2) }],
                OnLock = _ => adminEvents.Add("lock-offer")
            },
            UserRepo = { OnLockUsers = _ => adminEvents.Add("lock-users") }
        };
        var adminService = new ModerationService(
            uowAdmin,
            new MatchLifecycleService(uowAdmin, new NoOpNotificationService(), timeProvider: timeProvider),
            timeProvider: timeProvider,
            identityAdminGateway: new RecordingIdentityAdminGateway(
                ServiceResult.Ok(new AdminUserModel { Id = otherAdminId, IsAdmin = true }),
                ServiceResult.Ok(new AdminUserModel { Id = otherAdminId, IsLockedOut = true }),
                adminEvents),
            sessionRevocationService: new RecordingSessionRevocationService(adminEvents));

        var adminResult = await adminService.LockUserAsync(otherAdminId, adminId);
        adminResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        adminResult.Errors.Should().Contain("Cannot lock an Admin account.");
        adminEvents.Should().Equal("get-admin-user");
        uowAdmin.OfferRepo.LockCalls.Should().Be(0);
        uowAdmin.OfferRepo.RemovedOffers.Should().BeEmpty();
        uowAdmin.SaveChangesCount.Should().Be(0);

        // Case 2: Target does not exist
        var missingEvents = new List<string>();
        var uowMissing = new LockingTestUnitOfWork
        {
            UserRepo = { OnLockUsers = _ => missingEvents.Add("lock-users") }
        };
        var missingService = new ModerationService(
            uowMissing,
            new MatchLifecycleService(uowMissing, new NoOpNotificationService(), timeProvider: timeProvider),
            timeProvider: timeProvider,
            identityAdminGateway: new RecordingIdentityAdminGateway(
                ServiceResult.NotFound<AdminUserModel>("User not found."),
                ServiceResult.NotFound<AdminUserModel>("User not found."),
                missingEvents),
            sessionRevocationService: new RecordingSessionRevocationService(missingEvents));

        var missingResult = await missingService.LockUserAsync(missingUserId, adminId);
        missingResult.Outcome.Should().Be(ServiceOutcome.NotFound);
        missingEvents.Should().Equal("get-admin-user");
        uowMissing.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task UserBlockService_BlockUserAsync_LocksOrderedUsersInFirstTx_AndCleansUpInSecondTx()
    {
        var userHigh = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var userLow = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var events = new List<string>();
        var submittedMatch = new ActiveMatchCascadeInfo(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(userLow, "low@test.com", "Low", false),
            new ActiveMatchParticipantInfo(userHigh, "high@test.com", "High", false));

        var uow = new LockingTestUnitOfWork
        {
            UserRepo =
            {
                OnLockUsers = ids => events.Add($"lock-users:{string.Join(",", ids)}")
            },
            UserBlockRepo =
            {
                ActiveUserExists = true,
                OnAdd = _ => events.Add("add-block")
            },
            TransportRepo =
            {
                SubmittedMatchesBetweenUsers = [submittedMatch],
                HasUpcomingAcceptedRideBetweenUsers = false,
                CancelMatchesHandler = (ids, _, _) =>
                {
                    events.Add("cancel-submitted");
                    return Task.FromResult<IReadOnlySet<Guid>>(ids.ToHashSet());
                }
            },
            OnSaveChanges = () => events.Add("save-changes")
        };

        var service = new UserBlockService(uow);
        var result = await service.BlockUserAsync(
            userHigh,
            new CreateUserBlockRequest { BlockedUserId = userLow });

        result.Outcome.Should().Be(ServiceOutcome.Success);
        uow.TransactionCount.Should().Be(2);
        events.Should().Equal(
            $"lock-users:{userLow},{userHigh}",
            "add-block",
            "save-changes",
            "cancel-submitted",
            "save-changes");
    }

    [Fact]
    public async Task RideMatchingService_OfferForNeedAndRequestForOffer_LockUsersAfterListing_AndRejectBlockCommittedBeforeUserLock()
    {
        var ownerId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var orderedPair = new[] { ownerId, actorId }.OrderBy(id => id).ToArray();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FixedTimeProvider(now);

        // Case 1: RequestForOfferAsync (non-Instant-Book) locks TransportOffer -> Users, then re-checks block
        var reqEvents = new List<string>();
        var reqBlockedAfterLock = false;
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2)
        };
        var uowReq = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = _ => reqEvents.Add("lock-offer")
            },
            UserRepo =
            {
                OnLockUsers = ids =>
                {
                    reqEvents.Add($"lock-users:{string.Join(",", ids)}");
                    reqBlockedAfterLock = true;
                }
            },
            UserBlockRepo =
            {
                IsBlockedHandler = (blocker, blocked) => reqBlockedAfterLock && blocker == ownerId && blocked == actorId
            }
        };

        var reqService = new RideMatchingService(uowReq, new NoOpNotificationService(), timeProvider: timeProvider);
        var reqResult = await reqService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            actorId);

        reqResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        reqEvents.Should().Equal("lock-offer", $"lock-users:{string.Join(",", orderedPair)}");
        uowReq.TransportRepo.AddedTransport.Should().BeNull();
        uowReq.SaveChangesCount.Should().Be(0);

        // Case 2: OfferForNeedAsync locks TransportNeed -> Users, then re-checks block
        var offerEvents = new List<string>();
        var offerBlockedAfterLock = false;
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2)
        };
        var uowOffer = new LockingTestUnitOfWork
        {
            NeedRepo =
            {
                Need = need,
                OnLock = _ => offerEvents.Add("lock-need")
            },
            UserRepo =
            {
                OnLockUsers = ids =>
                {
                    offerEvents.Add($"lock-users:{string.Join(",", ids)}");
                    offerBlockedAfterLock = true;
                }
            },
            UserBlockRepo =
            {
                IsBlockedHandler = (blocker, blocked) => offerBlockedAfterLock && blocker == ownerId && blocked == actorId
            }
        };

        var offerService = new RideMatchingService(uowOffer, new NoOpNotificationService(), timeProvider: timeProvider);
        var offerResult = await offerService.OfferForNeedAsync(
            need.Id,
            new OfferForNeedRequest
            {
                AvailableSeatCount = 3,
                Price = 15m,
                Vehicle = new RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel
                {
                    Make = "Volvo",
                    Model = "V60",
                    Number = "123BLK"
                }
            },
            actorId);

        offerResult.Outcome.Should().Be(ServiceOutcome.Forbidden);
        offerEvents.Should().Equal("lock-need", $"lock-users:{string.Join(",", orderedPair)}");
        uowOffer.TransportRepo.AddedTransport.Should().BeNull();
        uowOffer.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task RideLifecycleService_AcceptAsync_ReChecksBlockAfterLockingUsers_AndRejectsConcurrentlyBlockedPair()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var orderedPair = new[] { driverId, passengerId }.OrderBy(id => id).ToArray();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FixedTimeProvider(now);
        var events = new List<string>();
        var blockedAfterUserLock = false;

        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2)
        };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = passengerId,
            IsAd = false,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2)
        };
        var transport = new Transport
        {
            Id = Guid.NewGuid(),
            UserId = passengerId,
            TransportOfferId = offer.Id,
            TransportOffer = offer,
            TransportNeedId = need.Id,
            TransportNeed = need
        };

        var uow = new LockingTestUnitOfWork
        {
            TransportRepo =
            {
                DecisionTransport = transport,
                OnLockParent = _ => events.Add("lock-parent")
            },
            UserRepo =
            {
                OnLockUsers = ids =>
                {
                    events.Add($"lock-users:{string.Join(",", ids)}");
                    blockedAfterUserLock = true;
                }
            },
            UserBlockRepo =
            {
                IsBlockedHandler = (blocker, blocked) => blockedAfterUserLock && blocker == passengerId && blocked == driverId
            }
        };

        var service = new RideLifecycleService(uow, new NoOpNotificationService(), timeProvider: timeProvider);
        var result = await service.AcceptAsync(transport.Id, driverId);

        result.Outcome.Should().Be(ServiceOutcome.Forbidden);
        events.Should().Equal("lock-parent", $"lock-users:{string.Join(",", orderedPair)}");
        transport.Status.Should().Be(ETransportStatus.Submitted);
    }

    [Fact]
    public async Task TransportOfferService_JoinWaitlistAsync_LocksUsersAfterOffer_AndRejectsBlockCommittedBeforeUserLock()
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var orderedPair = new[] { driverId, passengerId }.OrderBy(id => id).ToArray();
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FixedTimeProvider(now);
        var events = new List<string>();
        var blockedAfterUserLock = false;

        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2)
        };

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = _ => events.Add("lock-offer")
            },
            TransportRepo =
            {
                AcceptedSeatsForOffer = 1
            },
            UserRepo =
            {
                OnLockUsers = ids =>
                {
                    events.Add($"lock-users:{string.Join(",", ids)}");
                    blockedAfterUserLock = true;
                }
            },
            UserBlockRepo =
            {
                IsBlockedHandler = (blocker, blocked) => blockedAfterUserLock && blocker == driverId && blocked == passengerId
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider);

        var result = await service.JoinWaitlistAsync(
            offer.Id,
            new JoinOfferWaitlistRequest { RequestedSeats = 1 },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Forbidden);
        events.Should().Equal("lock-offer", $"lock-users:{string.Join(",", orderedPair)}");
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task TransportOfferService_UpdateAsync_LocksLocationsInDeterministicIdOrderAndVehicleBeforeOffer()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

        var oldStart = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Old Start 1" };
        var oldDest = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Old Dest 1" };
        var oldVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "111AAA" };

        var lowLocId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var highLocId = Guid.Parse("00000000-0000-0000-0000-000000000090");
        var newStart = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Parnu", Address = "New Start 2" };
        var newDest = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Narva", Address = "New Dest 2" };
        var newVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Toyota", Model = "Corolla", Number = "222BBB" };

        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = oldStart.Id,
            StartLocation = oldStart,
            DestinationLocationId = oldDest.Id,
            DestinationLocation = oldDest,
            VehicleId = oldVehicle.Id,
            Vehicle = oldVehicle
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            LocationRepo =
            {
                Locations =
                {
                    [newStart.Id] = newStart,
                    [newDest.Id] = newDest
                },
                OnLock = loc => events.Add($"lock-location:{loc.Id}")
            },
            VehicleRepo =
            {
                Vehicle = newVehicle,
                OnLock = veh => events.Add($"lock-vehicle:{veh.Id}")
            },
            OfferRepo =
            {
                Offer = offer,
                OnLock = o => events.Add($"lock-offer:{o.Id}")
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            StartLocationId = newStart.Id,
            DestinationLocationId = newDest.Id,
            VehicleId = newVehicle.Id,
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddDays(2)
        }, ownerId);

        result.IsSuccess.Should().BeTrue();
        events.Should().Equal(
            $"lock-location:{lowLocId}",
            $"lock-location:{highLocId}",
            $"lock-vehicle:{newVehicle.Id}",
            $"lock-offer:{offer.Id}");
        offer.StartLocationId.Should().Be(newStart.Id);
        offer.DestinationLocationId.Should().Be(newDest.Id);
        offer.VehicleId.Should().Be(newVehicle.Id);
    }

    [Fact]
    public async Task TransportOfferService_UpdateAsync_EchoingSnapshotStartWhileSwitchingDest_PreLocksDestBeforeOffer()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

        // Snapshot ID sorts BEFORE newDest ID; TryLockActiveLocationsAsync must not short-circuit on the snapshot.
        var snapshotStartId = Guid.Parse("00000000-0000-0000-0000-000000000005");
        var newDestId = Guid.Parse("00000000-0000-0000-0000-000000000050");
        var snapshotStart = new Location { Id = snapshotStartId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Snap 1", IsSnapshot = true };
        var oldDest = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Old Dest 1" };
        var newDest = new Location { Id = newDestId, UserId = ownerId, Country = "Estonia", City = "Viljandi", Address = "New Dest 2" };
        var snapshotVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Fabia", Number = "333CCC", IsSnapshot = true };

        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = snapshotStart.Id,
            StartLocation = snapshotStart,
            DestinationLocationId = oldDest.Id,
            DestinationLocation = oldDest,
            VehicleId = snapshotVehicle.Id,
            Vehicle = snapshotVehicle
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            LocationRepo =
            {
                Locations =
                {
                    [snapshotStart.Id] = snapshotStart,
                    [newDest.Id] = newDest
                },
                OnLock = loc => events.Add($"lock-location:{loc.Id}")
            },
            OfferRepo =
            {
                Offer = offer,
                OnLock = o => events.Add($"lock-offer:{o.Id}")
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            StartLocationId = snapshotStart.Id,
            DestinationLocationId = newDest.Id,
            VehicleId = snapshotVehicle.Id,
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddDays(2)
        }, ownerId);

        result.IsSuccess.Should().BeTrue();
        events.Should().Equal($"lock-location:{newDestId}", $"lock-offer:{offer.Id}");
        offer.StartLocationId.Should().Be(snapshotStart.Id);
        offer.DestinationLocationId.Should().Be(newDest.Id);
        offer.VehicleId.Should().Be(snapshotVehicle.Id);
    }

    [Fact]
    public async Task TransportOfferService_UpdateAsync_PreservesPostLockCoWReassignmentWhenNoLocationIdOverrideProvided()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

        var savedStart = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var snapshotStart = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = true };
        var dest = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2" };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "123ABC" };

        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = savedStart.Id,
            StartLocation = savedStart,
            DestinationLocationId = dest.Id,
            DestinationLocation = dest,
            VehicleId = vehicle.Id,
            Vehicle = vehicle
        };

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo =
            {
                Offer = offer,
                OnLock = o =>
                {
                    // Simulate concurrent CopyOnWriteSnapshotHelper.ReassignReferencesAsync committed before lock reload.
                    o.StartLocationId = snapshotStart.Id;
                    o.StartLocation = snapshotStart;
                }
            }
        };

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.UpdateAsync(offer.Id, new UpdateTransportOfferRequest
        {
            AvailableSeatCount = 3,
            Price = 22m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = now.AddDays(2)
        }, ownerId);

        result.IsSuccess.Should().BeTrue();
        offer.Price.Should().Be(22m);
        offer.StartLocationId.Should().Be(snapshotStart.Id);
        offer.StartLocation.Should().BeSameAs(snapshotStart);
    }

    [Fact]
    public async Task TransportNeedService_UpdateAsync_LocksLocationsInDeterministicIdOrderBeforeNeedAndLinkedOffer()
    {
        var ownerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var now = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

        var oldStart = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Old Start 1" };
        var oldDest = new Location { Id = Guid.NewGuid(), UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Old Dest 1" };

        var lowLocId = Guid.Parse("00000000-0000-0000-0000-000000000020");
        var highLocId = Guid.Parse("00000000-0000-0000-0000-000000000080");
        var newStart = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Parnu", Address = "New Start 2" };
        var newDest = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Narva", Address = "New Dest 2" };

        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            PersonCount = 1,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = oldStart.Id,
            StartLocation = oldStart,
            DestinationLocationId = oldDest.Id,
            DestinationLocation = oldDest
        };
        var linkedOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            AvailableSeatCount = 4,
            Price = 15m,
            StartAt = now.AddDays(2),
            StartLocationId = oldStart.Id,
            DestinationLocationId = oldDest.Id,
            VehicleId = Guid.NewGuid()
        };

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            LocationRepo =
            {
                Locations =
                {
                    [newStart.Id] = newStart,
                    [newDest.Id] = newDest
                },
                OnLock = loc => events.Add($"lock-location:{loc.Id}")
            },
            NeedRepo =
            {
                Need = need,
                OnLock = n => events.Add($"lock-need:{n.Id}")
            },
            OfferRepo =
            {
                Offer = linkedOffer,
                OnLock = o => events.Add($"lock-offer:{o.Id}")
            },
            TransportRepo =
            {
                AcceptedMatchForNeed = new AcceptedNeedMatchInfo(
                    Guid.NewGuid(),
                    linkedOffer.Id,
                    OfferIsAd: true,
                    OfferAvailableSeatCount: 4,
                    PickupStopId: null,
                    DropoffStopId: null,
                    OfferUserId: driverId)
            }
        };

        var service = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.UpdateAsync(need.Id, new UpdateTransportNeedRequest
        {
            StartLocationId = newStart.Id,
            DestinationLocationId = newDest.Id,
            PersonCount = 2,
            Price = 18m,
            StartAt = now.AddDays(2)
        }, ownerId);

        result.IsSuccess.Should().BeTrue();
        events.Should().Equal(
            $"lock-location:{lowLocId}",
            $"lock-location:{highLocId}",
            $"lock-need:{need.Id}",
            $"lock-offer:{linkedOffer.Id}");
        need.StartLocationId.Should().Be(newStart.Id);
        need.DestinationLocationId.Should().Be(newDest.Id);
    }

    [Fact]
    public async Task TransportOfferService_CloneAsync_LocksReusedLocationsInDeterministicOrderVehicleAndUserBeforeSaving()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var lowLocId = new Guid("00000000-0000-0000-0000-000000000101");
        var highLocId = new Guid("00000000-0000-0000-0000-000000000202");

        // Source uses highLocId as StartLocation and lowLocId as DestinationLocation so locking must sort them ascending.
        var sourceStart = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var sourceDest = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };
        var sourceVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "559AAA", IsSnapshot = false };

        var trackedStart = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var trackedDest = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };
        var trackedVehicle = new Vehicle { Id = sourceVehicle.Id, UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "559AAA", IsSnapshot = false };

        var sourceOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            StartLocationId = sourceStart.Id,
            StartLocation = sourceStart,
            DestinationLocationId = sourceDest.Id,
            DestinationLocation = sourceDest,
            VehicleId = sourceVehicle.Id,
            Vehicle = sourceVehicle,
            AvailableSeatCount = 3,
            Price = 15m,
            StartAt = now.AddDays(-2)
        };
        sourceOffer.ConfigurePayment(15m, [EPaymentMethod.Cash], null);

        var events = new List<string>();
        var uow = new LockingTestUnitOfWork
        {
            OnSaveChanges = () => events.Add("save"),
            OfferRepo = { Offer = sourceOffer },
            LocationRepo =
            {
                OnLock = l => events.Add($"lock-location:{l.Id}")
            },
            VehicleRepo =
            {
                Vehicle = trackedVehicle,
                OnLock = v => events.Add($"lock-vehicle:{v.Id}")
            },
            UserRepo =
            {
                OnLockUsers = ids => events.Add($"lock-user:{string.Join(',', ids)}")
            }
        };
        uow.LocationRepo.Locations[trackedStart.Id] = trackedStart;
        uow.LocationRepo.Locations[trackedDest.Id] = trackedDest;

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.CloneAsync(
            sourceOffer.Id,
            new CloneTransportAdRequest { StartAt = now.AddDays(3), ReverseRoute = false, CopyStopLocations = false },
            ownerId);

        result.IsSuccess.Should().BeTrue();
        events.Should().Equal(
            $"lock-location:{lowLocId}",
            $"lock-location:{highLocId}",
            $"lock-vehicle:{sourceVehicle.Id}",
            $"lock-user:{ownerId}",
            "save");

        var added = uow.OfferRepo.AddedOffer;
        added.Should().NotBeNull();
        added!.StartLocationId.Should().Be(highLocId);
        added.StartLocation.Should().BeNull();
        added.DestinationLocationId.Should().Be(lowLocId);
        added.DestinationLocation.Should().BeNull();
        added.VehicleId.Should().Be(sourceVehicle.Id);
        added.Vehicle.Should().BeNull();
    }

    [Fact]
    public async Task TransportOfferService_CloneAsync_WhenLockedLocationOrVehicleBecomesDeletedSnapshotOrMutated_FallsBackToSnapshotCopy()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var startId = new Guid("00000000-0000-0000-0000-000000000101");
        var destId = new Guid("00000000-0000-0000-0000-000000000202");

        var sourceStart = new Location { Id = startId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var sourceDest = new Location { Id = destId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };
        var sourceVehicle = new Vehicle { Id = Guid.NewGuid(), UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "559BBB", IsSnapshot = false };

        var trackedStart = new Location { Id = startId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var trackedDest = new Location { Id = destId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };
        var trackedVehicle = new Vehicle { Id = sourceVehicle.Id, UserId = ownerId, Make = "Skoda", Model = "Octavia", Number = "559BBB", IsSnapshot = false };

        var sourceOffer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            StartLocationId = sourceStart.Id,
            StartLocation = sourceStart,
            DestinationLocationId = sourceDest.Id,
            DestinationLocation = sourceDest,
            VehicleId = sourceVehicle.Id,
            Vehicle = sourceVehicle,
            AvailableSeatCount = 2,
            Price = 15m,
            StartAt = now.AddDays(-2)
        };
        sourceOffer.ConfigurePayment(15m, [EPaymentMethod.Cash], null);

        var uow = new LockingTestUnitOfWork
        {
            OfferRepo = { Offer = sourceOffer },
            LocationRepo =
            {
                OnLock = l =>
                {
                    if (l.Id == startId)
                    {
                        // Concurrent DeleteAsync soft-deleted the location before lock reload.
                        l.SoftDelete(now);
                    }
                    else if (l.Id == destId)
                    {
                        // Concurrent DeleteAsync converted referenced location to a snapshot before lock reload.
                        l.IsSnapshot = true;
                    }
                }
            },
            VehicleRepo =
            {
                Vehicle = trackedVehicle,
                OnLock = v =>
                {
                    // Concurrent CopyOnWriteSnapshotHelper.UpdateAsync mutated the saved vehicle in place.
                    v.Model = "Superb (Mutated)";
                }
            }
        };
        uow.LocationRepo.Locations[trackedStart.Id] = trackedStart;
        uow.LocationRepo.Locations[trackedDest.Id] = trackedDest;

        var service = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var result = await service.CloneAsync(
            sourceOffer.Id,
            new CloneTransportAdRequest { StartAt = now.AddDays(3), ReverseRoute = false, CopyStopLocations = false },
            ownerId);

        result.IsSuccess.Should().BeTrue();
        uow.LocationRepo.LockCalls.Should().Be(2);
        uow.VehicleRepo.LockCalls.Should().Be(1);

        var added = uow.OfferRepo.AddedOffer;
        added.Should().NotBeNull();
        added!.StartLocationId.Should().Be(Guid.Empty);
        added.StartLocation.Should().NotBeNull();
        added.StartLocation!.IsSnapshot.Should().BeTrue();
        added.StartLocation.IsDeleted.Should().BeFalse();
        added.StartLocation.Address.Should().Be("Viru 1");

        added.DestinationLocationId.Should().Be(Guid.Empty);
        added.DestinationLocation.Should().NotBeNull();
        added.DestinationLocation!.IsSnapshot.Should().BeTrue();
        added.DestinationLocation.IsDeleted.Should().BeFalse();
        added.DestinationLocation.Address.Should().Be("Riia 2");

        added.VehicleId.Should().Be(Guid.Empty);
        added.Vehicle.Should().NotBeNull();
        added.Vehicle!.IsSnapshot.Should().BeTrue();
        added.Vehicle.IsDeleted.Should().BeFalse();
        added.Vehicle.Model.Should().Be("Octavia");
    }

    [Fact]
    public async Task TransportNeedService_CloneAsync_LocksReusedLocationsInDeterministicOrderAndFallsBackToSnapshotOnConcurrentMutationOrDelete()
    {
        var ownerId = Guid.NewGuid();
        var now = new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var lowLocId = new Guid("00000000-0000-0000-0000-000000000101");
        var highLocId = new Guid("00000000-0000-0000-0000-000000000202");

        var sourceStart = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        var sourceDest = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };

        var sourceNeed = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            IsAd = true,
            StartLocationId = sourceStart.Id,
            StartLocation = sourceStart,
            DestinationLocationId = sourceDest.Id,
            DestinationLocation = sourceDest,
            PersonCount = 2,
            Price = 12m,
            StartAt = now.AddDays(-1)
        };

        // Case 1: Active unchanged locations are locked in ascending ID order (even when ReverseRoute = true) and reused.
        var events = new List<string>();
        var uow1 = new LockingTestUnitOfWork
        {
            OnSaveChanges = () => events.Add("save"),
            NeedRepo = { Need = sourceNeed },
            LocationRepo = { OnLock = l => events.Add($"lock-location:{l.Id}") },
            UserRepo = { OnLockUsers = ids => events.Add($"lock-user:{string.Join(',', ids)}") }
        };
        uow1.LocationRepo.Locations[highLocId] = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        uow1.LocationRepo.Locations[lowLocId] = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };

        var needService1 = new TransportNeedService(
            uow1,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var reuseResult = await needService1.CloneAsync(
            sourceNeed.Id,
            new CloneTransportAdRequest { StartAt = now.AddDays(4), ReverseRoute = true },
            ownerId);

        reuseResult.IsSuccess.Should().BeTrue();
        events.Should().Equal(
            $"lock-location:{lowLocId}",
            $"lock-location:{highLocId}",
            $"lock-user:{ownerId}",
            "save");
        uow1.NeedRepo.AddedNeed!.StartLocationId.Should().Be(lowLocId);
        uow1.NeedRepo.AddedNeed.StartLocation.Should().BeNull();
        uow1.NeedRepo.AddedNeed.DestinationLocationId.Should().Be(highLocId);
        uow1.NeedRepo.AddedNeed.DestinationLocation.Should().BeNull();

        // Case 2: Concurrent CoW mutation on start + CoW delete (IsSnapshot = true) on dest fall back to snapshot copies.
        var uow2 = new LockingTestUnitOfWork
        {
            NeedRepo = { Need = sourceNeed },
            LocationRepo =
            {
                OnLock = l =>
                {
                    if (l.Id == highLocId)
                    {
                        l.Address = "Mutated Address 99";
                    }
                    else if (l.Id == lowLocId)
                    {
                        l.IsSnapshot = true;
                    }
                }
            }
        };
        uow2.LocationRepo.Locations[highLocId] = new Location { Id = highLocId, UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", IsSnapshot = false };
        uow2.LocationRepo.Locations[lowLocId] = new Location { Id = lowLocId, UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Riia 2", IsSnapshot = false };

        var needService2 = new TransportNeedService(
            uow2,
            new NoOpSavedAlertService(),
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            timeProvider: new FixedTimeProvider(now));

        var fallbackResult = await needService2.CloneAsync(
            sourceNeed.Id,
            new CloneTransportAdRequest { StartAt = now.AddDays(4), ReverseRoute = false },
            ownerId);

        fallbackResult.IsSuccess.Should().BeTrue();
        uow2.LocationRepo.LockCalls.Should().Be(2);
        var fallbackNeed = uow2.NeedRepo.AddedNeed!;
        fallbackNeed.StartLocationId.Should().Be(Guid.Empty);
        fallbackNeed.StartLocation.Should().NotBeNull();
        fallbackNeed.StartLocation!.IsSnapshot.Should().BeTrue();
        fallbackNeed.StartLocation.Address.Should().Be("Viru 1");
        fallbackNeed.DestinationLocationId.Should().Be(Guid.Empty);
        fallbackNeed.DestinationLocation.Should().NotBeNull();
        fallbackNeed.DestinationLocation!.IsSnapshot.Should().BeTrue();
        fallbackNeed.DestinationLocation.Address.Should().Be("Riia 2");
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }

    private sealed class LockingTestUnitOfWork : IUnitOfWork
    {
        public int TransactionCount { get; private set; }
        public int SaveChangesCount { get; private set; }
        public int ClearChangeTrackerCount { get; private set; }
        public Action? OnSaveChanges { get; set; }
        public StubLocationRepository LocationRepo { get; } = new();
        public StubVehicleRepository VehicleRepo { get; } = new();
        public StubTransportNeedRepository NeedRepo { get; } = new();
        public StubTransportOfferRepository OfferRepo { get; } = new();
        public StubTransportRepository TransportRepo { get; } = new();
        public StubUserRepository UserRepo { get; } = new();
        public StubReviewRepository ReviewRepo { get; } = new();
        public StubUserBlockRepository UserBlockRepo { get; } = new();
        public NoOpTripShareRepository TripShareRepo { get; } = new();
        public StubOfferWaitlistRepository OfferWaitlistRepo { get; } = new();

        public ILocationRepository Locations => LocationRepo;
        public IVehicleRepository Vehicles => VehicleRepo;
        public ITransportNeedRepository TransportNeeds => NeedRepo;
        public ITransportOfferRepository TransportOffers => OfferRepo;
        public ITransportRepository Transports => TransportRepo;
        public IOfferWaitlistRepository OfferWaitlists => OfferWaitlistRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => TripShareRepo;
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => ReviewRepo;
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => UserBlockRepo;
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => UserRepo;

        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCount++;

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCount++;
            OnSaveChanges?.Invoke();
            return Task.FromResult(1);
        }

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public Task<ServiceResult> ExecuteInTransactionAsync(
            Func<CancellationToken, Task<ServiceResult>> action,
            CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<ServiceResult<T>>> action,
            CancellationToken cancellationToken = default) where T : notnull
        {
            TransactionCount++;
            return action(cancellationToken);
        }
    }

    private sealed class StubLocationRepository : ILocationRepository
    {
        public Dictionary<Guid, Location> Locations { get; } = new();
        public int LockCalls { get; private set; }
        public Action<Location>? OnLock { get; set; }

        public Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Locations.TryGetValue(id, out var loc) && loc.UserId == userId && !loc.IsDeleted && !loc.IsSnapshot ? loc : null);

        public Task LockForUpdateAsync(Location location, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(location);
            return Task.CompletedTask;
        }

        public Task<PagedResult<LocationModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid locationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReassignReferencesAsync(Guid fromLocationId, Guid toLocationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Location Add(Location location) => location;
        public void Update(Location location) { }
        public void Remove(Location location) { }
    }

    private sealed class StubOfferWaitlistRepository : IOfferWaitlistRepository
    {
        public Func<Guid, Guid, IReadOnlyList<RouteStopInfo>, int[], DateTime, Task<IReadOnlyList<WaitlistNotificationRecipient>>>? ClaimHandler { get; set; }

        public Task<OfferWaitlistEntry?> GetActiveEntryForUpdateAsync(Guid transportOfferId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OfferWaitlistEntry?>(null);

        public Task<bool> HasActiveEntryAsync(Guid transportOfferId, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<WaitlistNotificationRecipient>> ClaimEligibleEntriesForNotificationAsync(
            Guid transportOfferId,
            Guid offerOwnerUserId,
            IReadOnlyList<RouteStopInfo> orderedStops,
            int[] legRemainingSeats,
            DateTime utcNow,
            CancellationToken cancellationToken = default) =>
            ClaimHandler != null
                ? ClaimHandler(transportOfferId, offerOwnerUserId, orderedStops, legRemainingSeats, utcNow)
                : Task.FromResult<IReadOnlyList<WaitlistNotificationRecipient>>([]);

        public Task<int> SoftDeleteByOfferIdsAsync(IReadOnlyCollection<Guid> offerIds, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<int> SoftDeleteBetweenUsersAsync(Guid userAId, Guid userBId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public OfferWaitlistEntry Add(OfferWaitlistEntry entry) => entry;
        public void Remove(OfferWaitlistEntry entry) { }
    }

    private sealed class RecordingWaitlistNotificationService : INotificationService
    {
        public List<(ENotificationType Type, IReadOnlyList<NotificationRecipientPayload> Recipients, CancellationToken CancellationToken)> Calls { get; } = [];

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyTemplatedAsync(Guid userId, ENotificationType type, NotificationTemplate template, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyManyTemplatedAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            Calls.Add((type, recipients.ToList(), cancellationToken));
            return Task.CompletedTask;
        }
    }

    private sealed class StubVehicleRepository : IVehicleRepository
    {
        public Vehicle? Vehicle { get; set; }
        public int LockCalls { get; private set; }
        public Action<Vehicle>? OnLock { get; set; }

        public Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Vehicle != null && Vehicle.Id == id && Vehicle.UserId == userId && !Vehicle.IsDeleted && !Vehicle.IsSnapshot ? Vehicle : null);

        public Task LockForUpdateAsync(Vehicle vehicle, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(vehicle);
            return Task.CompletedTask;
        }

        public Task<PagedResult<VehicleModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid vehicleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReassignReferencesAsync(Guid fromVehicleId, Guid toVehicleId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Vehicle Add(Vehicle vehicle) => vehicle;
        public void Update(Vehicle vehicle) { }
        public void Remove(Vehicle vehicle) { }
    }

    private sealed class StubTransportNeedRepository : ITransportNeedRepository
    {
        public TransportNeed? Need { get; set; }
        public TransportNeed? AddedNeed { get; private set; }
        public List<TransportNeed> FutureOpenAds { get; set; } = [];
        public List<TransportNeed> RemovedNeeds { get; } = [];
        public int LockCalls { get; private set; }
        public Action<TransportNeed>? OnLock { get; set; }

        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Need != null && Need.Id == id && !Need.IsDeleted ? Need : null);

        public Task<TransportNeed?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Need != null && Need.Id == id && Need.IsAd && !Need.IsDeleted ? Need : null);

        public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(need);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportNeed>>(FutureOpenAds);

        public TransportNeed Add(TransportNeed transportNeed)
        {
            AddedNeed = transportNeed;
            return transportNeed;
        }
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) => RemovedNeeds.AddRange(transportNeeds);

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportNeedModel? NeedDto { get; set; }
        public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(NeedDto != null && NeedDto.Id == id ? NeedDto : null);
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Need != null && Need.Id == id && Need.IsAd && Need.UserId == userId && !Need.IsDeleted ? Need : null);
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(TransportNeed transportNeed) { }
        public void Remove(TransportNeed transportNeed) { }
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public TransportOffer? Offer { get; set; }
        public TransportOffer? AddedOffer { get; private set; }
        public List<TransportOffer> ScheduleOffers { get; set; } = [];
        public List<TransportOffer> FutureOpenAds { get; set; } = [];
        public List<TransportOffer> RemovedOffers { get; } = [];
        public int LockCalls { get; private set; }
        public Action<TransportOffer>? OnLock { get; set; }

        public Task<OfferRouteData?> GetRouteDataForBookingAsync(Guid offerId, CancellationToken cancellationToken = default)
        {
            if (Offer == null || Offer.Id != offerId || Offer.IsDeleted)
            {
                return Task.FromResult<OfferRouteData?>(null);
            }

            var stops = Offer.StopLocations?
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .Select(s => new RouteStopInfo(
                    s.Id,
                    s.OrderIndex,
                    s.City,
                    s.Address,
                    s.Coordinates?.Latitude,
                    s.Coordinates?.Longitude,
                    s.EstimatedOffsetMinutes,
                    s.PriceFromStart))
                .ToList() ?? [];

            return Task.FromResult<OfferRouteData?>(new OfferRouteData(
                new RouteEndpointInfo(Offer.StartLocation?.City ?? string.Empty, Offer.StartLocation?.Address, Offer.StartLocation?.Coordinates?.Latitude, Offer.StartLocation?.Coordinates?.Longitude),
                new RouteEndpointInfo(Offer.DestinationLocation?.City ?? string.Empty, Offer.DestinationLocation?.Address, Offer.DestinationLocation?.Coordinates?.Latitude, Offer.DestinationLocation?.Coordinates?.Longitude),
                stops));
        }

        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Offer != null && Offer.Id == id && !Offer.IsDeleted ? Offer : null);

        public Task<TransportOffer?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Offer != null && Offer.Id == id && Offer.IsAd && !Offer.IsDeleted ? Offer : null);

        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(offer);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportOffer>>(ScheduleOffers);

        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportOffer>>(FutureOpenAds);

        public TransportOffer Add(TransportOffer transportOffer)
        {
            AddedOffer = transportOffer;
            return transportOffer;
        }
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) => RemovedOffers.AddRange(transportOffers);
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportOfferModel? OfferDto { get; set; }
        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(OfferDto != null && OfferDto.Id == id ? OfferDto : null);
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Offer != null && Offer.Id == id && Offer.IsAd && Offer.UserId == userId && !Offer.IsDeleted ? Offer : null);
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) { }
    }

    private sealed class StubTransportRepository : ITransportRepository
    {
        public int AcceptedSeatsForOffer { get; set; }
        public int? AcceptedOfferSeatCountForNeed { get; set; }
        public AcceptedNeedMatchInfo? AcceptedMatchForNeed { get; set; }
        public List<(Guid TransportId, BookedSegmentInfo Segment)> AcceptedSegmentsWithIds { get; set; } = [];
        public bool HasHistoricalMatchForOffer { get; set; }
        public bool HasHistoricalMatchForNeed { get; set; }
        public Action? OnQueryUserMatches { get; set; }
        public Action<IReadOnlyCollection<Guid>>? OnQueryOfferMatches { get; set; }
        public Action<IReadOnlyCollection<Guid>>? OnQueryNeedMatches { get; set; }
        public List<ActiveMatchCascadeInfo> UpcomingActiveMatches { get; set; } = [];
        public List<ActiveMatchCascadeInfo> SubmittedMatchesBetweenUsers { get; set; } = [];
        public bool HasUpcomingAcceptedRideBetweenUsers { get; set; }
        public List<(IReadOnlyCollection<Guid> Ids, IReadOnlyCollection<ETransportStatus> AllowedStatuses)> CancelCalls { get; } = [];
        public Func<IReadOnlyCollection<Guid>, IReadOnlyCollection<ETransportStatus>, string, Task<IReadOnlySet<Guid>>>? CancelMatchesHandler { get; set; }
        public int ConfirmedNoShowCountInWindow { get; set; }
        public DateTime? LastNoShowWindowStartUtc { get; private set; }
        public int LateCancellationCountInWindow { get; set; }
        public DateTime? LastLateCancelWindowStartUtc { get; private set; }
        public int GetConfirmedNoShowCountCalls { get; private set; }
        public int GetLateCancellationCountCalls { get; private set; }
        public int GetReliabilityMetricsCalls { get; private set; }
        public List<AcceptedOfferMatchInfo> AcceptedOfferMatches { get; set; } = [];
        public HashSet<Guid> OverlappingUserIds { get; } = [];
        public Action<Guid>? OnOverlapCheck { get; set; }
        public List<(Guid UserId, DateTime StartAtUtc, TimeSpan ConflictWindow, Guid? ExcludeOfferIdForDriver, Guid? ExcludeOfferId, Guid? ExcludeNeedId)> OverlapChecks { get; } = [];

        public Task<bool> HasOverlappingAcceptedMatchAsync(
            Guid userId,
            DateTime startAtUtc,
            TimeSpan conflictWindow,
            Guid? excludeOfferIdForDriver = null,
            CancellationToken cancellationToken = default) =>
            HasOverlappingAcceptedMatchAsync(userId, startAtUtc, conflictWindow, excludeOfferIdForDriver, null, null, cancellationToken);

        public Task<bool> HasOverlappingAcceptedMatchAsync(
            Guid userId,
            DateTime startAtUtc,
            TimeSpan conflictWindow,
            Guid? excludeOfferIdForDriver,
            Guid? excludeOfferId,
            Guid? excludeNeedId,
            CancellationToken cancellationToken = default)
        {
            OnOverlapCheck?.Invoke(userId);
            OverlapChecks.Add((userId, startAtUtc, conflictWindow, excludeOfferIdForDriver, excludeOfferId, excludeNeedId));
            return Task.FromResult(OverlappingUserIds.Contains(userId));
        }

        public Task<IReadOnlyList<AcceptedOfferMatchInfo>> GetAcceptedOfferMatchesAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AcceptedOfferMatchInfo>>(AcceptedOfferMatches);

        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult(AcceptedOfferSeatCountForNeed);
        public Task<AcceptedNeedMatchInfo?> GetAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
        {
            if (AcceptedMatchForNeed != null)
            {
                return Task.FromResult<AcceptedNeedMatchInfo?>(AcceptedMatchForNeed);
            }

            return Task.FromResult(AcceptedOfferSeatCountForNeed.HasValue
                ? new AcceptedNeedMatchInfo(Guid.Empty, Guid.Empty, false, AcceptedOfferSeatCountForNeed.Value, null, null)
                : null);
        }
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult(AcceptedSeatsForOffer);
        public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            GetAcceptedBookedSegmentsForOfferAsync(offerId, excludeTransportId: null, cancellationToken);
        public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, Guid? excludeTransportId, CancellationToken cancellationToken = default)
        {
            if (AcceptedSegmentsWithIds.Count > 0)
            {
                IReadOnlyList<BookedSegmentInfo> filtered = AcceptedSegmentsWithIds
                    .Where(x => !excludeTransportId.HasValue || x.TransportId != excludeTransportId.Value)
                    .Select(x => x.Segment)
                    .ToList();
                return Task.FromResult(filtered);
            }

            return Task.FromResult<IReadOnlyList<BookedSegmentInfo>>(AcceptedSeatsForOffer > 0
                ? [new BookedSegmentInfo(null, null, AcceptedSeatsForOffer)]
                : []);
        }

        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default)
        {
            OnQueryUserMatches?.Invoke();
            return Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>(UpcomingActiveMatches);
        }

        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default)
        {
            OnQueryOfferMatches?.Invoke(offerIds);
            return Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        }

        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default)
        {
            OnQueryNeedMatches?.Invoke(needIds);
            return Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        }

        public Transport? AddedTransport { get; private set; }

        public Transport Add(Transport transport)
        {
            AddedTransport = transport;
            return transport;
        }

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TransportMatchModel?>(AddedTransport == null
                ? null
                : new TransportMatchModel
                {
                    Id = AddedTransport.Id,
                    TransportNeedId = AddedTransport.TransportNeedId,
                    TransportOfferId = AddedTransport.TransportOfferId,
                    SubmitterUserId = AddedTransport.UserId,
                    Status = AddedTransport.Status.ToString(),
                    CreatedAt = DateTime.UtcNow,
                    PersonCount = AddedTransport.TransportNeed?.PersonCount ?? 1,
                    AvailableSeatCount = 3,
                    Price = AddedTransport.TransportNeed?.Price ?? 15m,
                    ContactUnlocked = AddedTransport.Status == ETransportStatus.Accepted
                });
        public Transport? DecisionTransport { get; set; }
        public Action<Transport>? OnLockParent { get; set; }
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(DecisionTransport);
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default)
        {
            OnLockParent?.Invoke(transport);
            return Task.CompletedTask;
        }
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryReportNoShowAsync(Transport transport, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            GetConfirmedNoShowCountCalls++;
            LastNoShowWindowStartUtc = windowStartUtc;
            return Task.FromResult(ConfirmedNoShowCountInWindow);
        }
        public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            GetLateCancellationCountCalls++;
            LastLateCancelWindowStartUtc = windowStartUtc;
            return Task.FromResult(LateCancellationCountInWindow);
        }
        public Task<RideShare.Application.DTOs.Identity.UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            GetReliabilityMetricsCalls++;
            throw new NotSupportedException("Full reliability metrics fan-out should not be invoked during Instant Book eligibility evaluation.");
        }
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(HasHistoricalMatchForOffer);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(HasHistoricalMatchForNeed);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default)
        {
            CancelCalls.Add((transportIds.ToArray(), allowedStatuses.ToArray()));
            if (CancelMatchesHandler != null)
            {
                return CancelMatchesHandler(transportIds, allowedStatuses, cancellationReason);
            }

            return Task.FromResult<IReadOnlySet<Guid>>(transportIds.ToHashSet());
        }
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>(SubmittedMatchesBetweenUsers);
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(HasUpcomingAcceptedRideBetweenUsers);
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public TransportShareAccessInfo? ShareAccessInfo { get; set; }
        public int ShareLockCalls { get; private set; }
        public Func<TransportShareAccessInfo, TransportShareAccessInfo>? OnLockForShareLink { get; set; }

        public Task LockForShareLinkAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            ShareLockCalls++;
            if (ShareAccessInfo != null && OnLockForShareLink != null)
            {
                ShareAccessInfo = OnLockForShareLink(ShareAccessInfo);
            }

            return Task.CompletedTask;
        }

        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ShareAccessInfo != null && ShareAccessInfo.TransportId == transportId ? ShareAccessInfo : null);
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NoOpTripShareRepository : ITripShareRepository
    {
        public List<Guid> ExpiredTransportIds { get; } = [];
        public List<TripShare> AddedShares { get; } = [];
        public TripShare? ActiveShare { get; set; }
        public int RevokeExpiredCalls { get; private set; }
        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult(ActiveShare != null && ActiveShare.TransportId == transportId && ActiveShare.CreatedByUserId == userId && ActiveShare.RevokedAtUtc == null && ActiveShare.ExpiresAtUtc > utcNow ? ActiveShare : null);
        public Task<PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<PublicTripShareModel?>(null);
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeExpiredForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default)
        {
            RevokeExpiredCalls++;
            return Task.FromResult(0);
        }
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            ExpiredTransportIds.AddRange(transportIds);
            return Task.FromResult(transportIds.Count);
        }
        public TripShare Add(TripShare share)
        {
            AddedShares.Add(share);
            return share;
        }
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public bool EmailConfirmed { get; set; } = true;
        public Action<IReadOnlyCollection<Guid>>? OnLockUsers { get; set; }
        public Func<Guid, bool>? IsActiveHandler { get; set; }

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PublicUserBasicInfo?>(new PublicUserBasicInfo(userId, "Pas", DateTime.UtcNow.AddDays(-10), EmailConfirmed));

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(IsActiveHandler?.Invoke(userId) ?? true);

        public Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(EmailConfirmed);

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            OnLockUsers?.Invoke(userIds);
            return Task.CompletedTask;
        }
    }

    private sealed class StubReviewRepository : IReviewRepository
    {
        public double? AverageRating { get; set; }
        public int ReviewCount { get; set; }

        public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Review.ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Review.UserRatingSummaryModel> GetSummaryForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, RideShare.Application.DTOs.Review.ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Review.ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, RideShare.Application.DTOs.Review.ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult((AverageRating, ReviewCount));
        public Review Add(Review review) => throw new NotSupportedException();
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<(Guid UserId, ENotificationType Type)> Recipients { get; } = [];
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            Recipients.Add((recipientUserId, type));
            return Task.CompletedTask;
        }
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        public bool ActiveUserExists { get; set; }
        public Func<Guid, Guid, bool>? IsBlockedHandler { get; set; }
        public Action<UserBlock>? OnAdd { get; set; }
        public List<UserBlock> AddedBlocks { get; } = [];
        public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(IsBlockedHandler?.Invoke(blockerId, blockedUserId) ?? false);
        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(Guid actingUserId, IReadOnlyCollection<Guid> candidateUserIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
        public Task<PagedResult<BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<BlockedUserModel?>(AddedBlocks.Where(b => b.Id == id).Select(b => new BlockedUserModel { Id = b.Id, BlockedUserId = b.BlockedUserId, CreatedAt = DateTime.UtcNow }).FirstOrDefault());
        public Task<UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(ActiveUserExists);
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserBlock Add(UserBlock userBlock)
        {
            if (userBlock.Id == Guid.Empty)
            {
                userBlock.Id = Guid.NewGuid();
            }
            OnAdd?.Invoke(userBlock);
            AddedBlocks.Add(userBlock);
            return userBlock;
        }
        public void Remove(UserBlock userBlock) => throw new NotSupportedException();
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public List<MatchStatusChangedEvent> BroadcastedEvents { get; } = [];
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default)
        {
            BroadcastedEvents.Add(matchStatusChanged);
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpNotificationService : INotificationService
    {
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpSavedAlertService : ISavedAlertService
    {
        public Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> CreateAsync(CreateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> UpdateAsync(Guid id, UpdateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> SetActiveAsync(Guid id, bool isActive, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<PagedResult<TransportAdListModel>>> GetMatchesAsync(Guid id, Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyMatchingAlertsAsync(AlertMatchContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RecordingIdentityAdminGateway(
        ServiceResult<AdminUserModel> getResult,
        ServiceResult<AdminUserModel> lockResult,
        List<string> events) : IIdentityAdminGateway
    {
        public Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(Guid targetUserId, CancellationToken cancellationToken = default)
        {
            events.Add("get-admin-user");
            return Task.FromResult(getResult);
        }

        public Task<ServiceResult<AdminUserModel>> LockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default)
        {
            events.Add("gateway-lock-user");
            return Task.FromResult(lockResult);
        }

        public Task<ServiceResult<AdminUserModel>> UnlockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingSessionRevocationService(List<string> events) : ISessionRevocationService
    {
        public Task RevokeAllUserSessionsPersistenceAsync(Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            events.Add("revoke-sessions");
            return Task.CompletedTask;
        }

        public Task RevokeSessionFamilyPersistenceAsync(Guid userId, Guid sessionFamilyId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RevokeAllUserSessionsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RevokeSessionFamilyAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task RevokeOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DisconnectUserSafelyAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            events.Add("disconnect-user");
            return Task.CompletedTask;
        }

        public Task DisconnectSessionFamilyAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class NoOpMatchLifecycleService : IMatchLifecycleService
    {
        public Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) =>
            Task.FromResult(MatchCascadeResult.Empty);

        public Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(Guid userId, DateTime utcNow, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) =>
            Task.FromResult(MatchCascadeResult.Empty);

        public Task DispatchCancellationNotificationsAsync(MatchCascadeResult cascade, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMaterialRideUpdateAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string linkUrl, string routeLabel, string changedFieldsSummary, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}