using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class StopAwareSavedAlertTests
{
    private const double TallinnLat = 59.4370;
    private const double TallinnLon = 24.7536;
    private const double PaideLat = 58.8856;
    private const double PaideLon = 25.5572;
    private const double PoltsamaaLat = 58.6525;
    private const double PoltsamaaLon = 25.9706;
    private const double TartuLat = 58.3780;
    private const double TartuLon = 26.7290;

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    private static List<RouteStopInfo> BuildSampleStops(decimal? paidePrice = 7m, decimal? poltsamaaPrice = 13m) =>
    [
        new(Guid.NewGuid(), 0, "Paide", "Keskväljak 5", PaideLat, PaideLon, 60, paidePrice),
        new(Guid.NewGuid(), 1, "Põltsamaa", "Kesk 3", PoltsamaaLat, PoltsamaaLon, 90, poltsamaaPrice)
    ];

    [Fact]
    public async Task NotifyMatchingAlertsAsync_MatchesIntermediateSegment_RendersSegmentPayload_AndDispatchesAtMostOncePerUser()
    {
        var now = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var departure = new DateTime(2027, 5, 11, 10, 0, 0, DateTimeKind.Utc);
        var offerId = Guid.NewGuid();
        var posterId = Guid.NewGuid();
        var midUserId = Guid.NewGuid();
        var multiAlertUserId = Guid.NewGuid();

        var repo = new RecordingSavedAlertRepository
        {
            Candidates =
            [
                // Intermediate segment: Paide -> Põltsamaa (segment price 13 - 7 = 6, pickup departure + 60m = 11:00Z)
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    midUserId,
                    "mid@rideshare.ee",
                    "Mid Rider",
                    "Paide",
                    "Põltsamaa",
                    FromDate: new DateTime(2027, 5, 11, 10, 45, 0, DateTimeKind.Utc),
                    ToDate: new DateTime(2027, 5, 11, 11, 15, 0, DateTimeKind.Utc),
                    IsToDateWholeDay: false,
                    PreferredLocale: "et-EE",
                    MaxPrice: 6m),
                // First alert fails MaxPrice (Tallinn -> Paide = 7 > 5), second alert (Paide -> Tartu = 13 <= 15) matches, third (Tallinn -> Tartu = 20 <= 25) must be deduplicated
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    multiAlertUserId,
                    "multi@rideshare.ee",
                    "Multi Rider",
                    "Tallinn",
                    "Paide",
                    null,
                    null,
                    MaxPrice: 5m),
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    multiAlertUserId,
                    "multi@rideshare.ee",
                    "Multi Rider",
                    "Paide",
                    "Tartu",
                    null,
                    null,
                    PreferredLocale: "en-GB",
                    MaxPrice: 15m),
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    multiAlertUserId,
                    "multi@rideshare.ee",
                    "Multi Rider",
                    "Tallinn",
                    "Tartu",
                    null,
                    null,
                    PreferredLocale: "en-GB",
                    MaxPrice: 25m)
            ]
        };

        var notifier = new RecordingNotificationService();
        var service = new SavedAlertService(
            new StubUnitOfWork(repo),
            notifier,
            NullLogger<SavedAlertService>.Instance,
            new FixedTimeProvider(now));

        var stops = BuildSampleStops();
        await service.NotifyMatchingAlertsAsync(new AlertMatchContext(
            EAlertAdType.Offer,
            posterId,
            "Tallinn",
            "Tartu",
            Price: 20m,
            SeatOrPersonCount: 3,
            Occurrences: [new AlertMatchOccurrence(offerId, departure)],
            OriginLatitude: TallinnLat,
            OriginLongitude: TallinnLon,
            DestinationLatitude: TartuLat,
            DestinationLongitude: TartuLon,
            StopLocations: stops));

        repo.LastStopLocations.Should().NotBeNull();
        repo.LastStopLocations!.Select(s => s.City).Should().Equal(["Paide", "Põltsamaa"]);

        notifier.BatchCalls.Should().ContainSingle();
        notifier.BatchCalls[0].Type.Should().Be(ENotificationType.AlertMatched);
        notifier.BatchCalls[0].Recipients.Should().HaveCount(2);

        var midPayload = notifier.BatchCalls[0].Recipients.Single(r => r.RecipientUserId == midUserId);
        midPayload.LinkUrl.Should().Be($"/transportoffers/{offerId}");
        midPayload.Template!.Key.Should().Be(NotificationContentKey.AlertMatchedOffer);
        midPayload.Template.Params["originCity"].Should().Be("Paide");
        midPayload.Template.Params["destinationCity"].Should().Be("Põltsamaa");
        midPayload.Template.Params["price"].Should().Be("6");
        midPayload.Template.Params["startAtUtc"].Should().Be(
            departure.AddMinutes(60).ToString("O", CultureInfo.InvariantCulture));
        midPayload.Title.Should().Contain("Paide → Põltsamaa");
        midPayload.Body.Should().Contain("6 €");
        midPayload.Body.Should().Contain("11.05.2027 14:00 (UTC+03:00)");

        var multiPayload = notifier.BatchCalls[0].Recipients.Single(r => r.RecipientUserId == multiAlertUserId);
        multiPayload.Template!.Params["originCity"].Should().Be("Paide");
        multiPayload.Template.Params["destinationCity"].Should().Be("Tartu");
        multiPayload.Template.Params["price"].Should().Be("13");
        multiPayload.Title.Should().Contain("Paide → Tartu");
        multiPayload.Body.Should().Contain("€13");
    }

    [Fact]
    public async Task NotifyMatchingAlertsAsync_RejectsReverseOrderSameStopExceedingMaxPriceAndOutOfWindowPickup()
    {
        var now = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        // Offer starts at 23:30Z; Paide (+60m) is next day 00:30Z
        var departure = new DateTime(2027, 5, 10, 23, 30, 0, DateTimeKind.Utc);
        var offerId = Guid.NewGuid();

        var reverseUser = Guid.NewGuid();
        var reverseToOriginUser = Guid.NewGuid();
        var sameStopUser = Guid.NewGuid();
        var overBudgetUser = Guid.NewGuid();
        var outOfWindowUser = Guid.NewGuid();
        var inWindowNextDayUser = Guid.NewGuid();
        var endBoardOnlyUser = Guid.NewGuid();
        var startAlightOnlyUser = Guid.NewGuid();

        var repo = new RecordingSavedAlertRepository
        {
            Candidates =
            [
                // Reverse stop order
                new SavedAlertMatchCandidate(Guid.NewGuid(), reverseUser, "rev@test.ee", "Rev", "Põltsamaa", "Paide", null, null),
                new SavedAlertMatchCandidate(Guid.NewGuid(), reverseToOriginUser, "rev2@test.ee", "Rev2", "Paide", "Tallinn", null, null),
                // Same single stop
                new SavedAlertMatchCandidate(Guid.NewGuid(), sameStopUser, "same@test.ee", "Same", "Paide", "Paide", null, null),
                // Exceeds segment MaxPrice (Tallinn -> Paide = 7m > 6.99m)
                new SavedAlertMatchCandidate(Guid.NewGuid(), overBudgetUser, "cheap@test.ee", "Cheap", "Tallinn", "Paide", null, null, MaxPrice: 6.99m),
                // Pickup at Paide is May 11 00:30Z, outside whole-day May 10 ToDate
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    outOfWindowUser,
                    "early@test.ee",
                    "Early",
                    "Paide",
                    "Tartu",
                    FromDate: new DateTime(2027, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    ToDate: new DateTime(2027, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    IsToDateWholeDay: true),
                // Pickup at Paide (May 11 00:30Z) matches FromDate May 11 00:00Z
                new SavedAlertMatchCandidate(
                    Guid.NewGuid(),
                    inWindowNextDayUser,
                    "nextday@test.ee",
                    "NextDay",
                    "Paide",
                    "Tartu",
                    FromDate: new DateTime(2027, 5, 11, 0, 0, 0, DateTimeKind.Utc),
                    ToDate: null),
                // Origin-only at final destination cannot board
                new SavedAlertMatchCandidate(Guid.NewGuid(), endBoardOnlyUser, "end@test.ee", "End", "Tartu", null, null, null),
                // Destination-only at initial origin cannot alight
                new SavedAlertMatchCandidate(Guid.NewGuid(), startAlightOnlyUser, "start@test.ee", "Start", null, "Tallinn", null, null)
            ]
        };

        var notifier = new RecordingNotificationService();
        var service = new SavedAlertService(
            new StubUnitOfWork(repo),
            notifier,
            NullLogger<SavedAlertService>.Instance,
            new FixedTimeProvider(now));

        await service.NotifyMatchingAlertsAsync(new AlertMatchContext(
            EAlertAdType.Offer,
            Guid.NewGuid(),
            "Tallinn",
            "Tartu",
            Price: 20m,
            SeatOrPersonCount: 2,
            Occurrences: [new AlertMatchOccurrence(offerId, departure)],
            StopLocations: BuildSampleStops()));

        notifier.BatchCalls.Should().ContainSingle();
        notifier.BatchCalls[0].Recipients.Should().ContainSingle(r => r.RecipientUserId == inWindowNextDayUser);
    }

    [Fact]
    public async Task NotifyMatchingAlertsAsync_ProratesSegmentPriceViaCoordinatesWhenPriceFromStartOmitted()
    {
        var now = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var departure = new DateTime(2027, 5, 12, 9, 0, 0, DateTimeKind.Utc);
        var passUser = Guid.NewGuid();
        var failUser = Guid.NewGuid();

        var stopsWithoutExplicitPrice = BuildSampleStops(paidePrice: null, poltsamaaPrice: null);
        var start = new RouteEndpointInfo("Tallinn", null, TallinnLat, TallinnLon);
        var dest = new RouteEndpointInfo("Tartu", null, TartuLat, TartuLon);
        var expectedSegmentPrice = MultiStopRouteHelper.ComputeSegmentPrice(20m, start, stopsWithoutExplicitPrice, dest, 0, 1);

        var repo = new RecordingSavedAlertRepository
        {
            Candidates =
            [
                new SavedAlertMatchCandidate(Guid.NewGuid(), passUser, "pass@test.ee", "Pass", "Tallinn", "Paide", null, null, MaxPrice: expectedSegmentPrice),
                new SavedAlertMatchCandidate(Guid.NewGuid(), failUser, "fail@test.ee", "Fail", "Tallinn", "Paide", null, null, MaxPrice: expectedSegmentPrice - 0.01m)
            ]
        };

        var notifier = new RecordingNotificationService();
        var service = new SavedAlertService(
            new StubUnitOfWork(repo),
            notifier,
            NullLogger<SavedAlertService>.Instance,
            new FixedTimeProvider(now));

        await service.NotifyMatchingAlertsAsync(new AlertMatchContext(
            EAlertAdType.Offer,
            Guid.NewGuid(),
            "Tallinn",
            "Tartu",
            Price: 20m,
            SeatOrPersonCount: 2,
            Occurrences: [new AlertMatchOccurrence(Guid.NewGuid(), departure)],
            OriginLatitude: TallinnLat,
            OriginLongitude: TallinnLon,
            DestinationLatitude: TartuLat,
            DestinationLongitude: TartuLon,
            StopLocations: stopsWithoutExplicitPrice));

        notifier.BatchCalls.Should().ContainSingle();
        notifier.BatchCalls[0].Recipients.Should().ContainSingle(r => r.RecipientUserId == passUser);
        notifier.BatchCalls[0].Recipients[0].Template!.Params["price"].Should().Be(
            expectedSegmentPrice.ToString("0.##", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task TransportOfferService_CreateResultAsync_PassesStopLocationsAndCoordinatesToSavedAlertService()
    {
        var now = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);
        var departure = now.AddDays(2);
        var userId = Guid.NewGuid();

        var offerRepo = new StubTransportOfferRepository();
        var alertService = new RecordingSavedAlertService();
        var service = new TransportOfferService(
            new StubCreateOfferUnitOfWork(offerRepo),
            alertService,
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            new FixedTimeProvider(now));

        var result = await service.CreateResultAsync(new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = TallinnLat,
                Longitude = TallinnLon
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 1",
                Latitude = TartuLat,
                Longitude = TartuLon
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Latitude = PoltsamaaLat,
                    Longitude = PoltsamaaLon,
                    EstimatedOffsetMinutes = 95,
                    PriceFromStart = 13m
                },
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Latitude = PaideLat,
                    Longitude = PaideLon,
                    EstimatedOffsetMinutes = 55,
                    PriceFromStart = 7m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        }, userId);

        result.IsSuccess.Should().BeTrue();
        alertService.LastContext.Should().NotBeNull();
        var ctx = alertService.LastContext!;
        ctx.OriginCity.Should().Be("Tallinn");
        ctx.DestinationCity.Should().Be("Tartu");
        ctx.OriginLatitude.Should().Be(TallinnLat);
        ctx.OriginLongitude.Should().Be(TallinnLon);
        ctx.DestinationLatitude.Should().Be(TartuLat);
        ctx.DestinationLongitude.Should().Be(TartuLon);
        ctx.StopLocations.Should().NotBeNull();
        var capturedStops = ctx.StopLocations!;
        capturedStops.Select(s => s.City).Should().Equal(["Paide", "Põltsamaa"]);
        capturedStops[0].EstimatedOffsetMinutes.Should().Be(55);
        capturedStops[0].PriceFromStart.Should().Be(7m);
        capturedStops[1].EstimatedOffsetMinutes.Should().Be(95);
        capturedStops[1].PriceFromStart.Should().Be(13m);
    }

    private sealed class RecordingSavedAlertRepository : ISavedAlertRepository
    {
        public List<SavedAlertMatchCandidate> Candidates { get; init; } = [];
        public IReadOnlyList<RouteStopInfo>? LastStopLocations { get; private set; }

        public Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(
            EAlertAdType targetAdType,
            Guid posterUserId,
            string originCity,
            string destinationCity,
            decimal price,
            int seatOrPersonCount,
            DateTime minStartAtUtc,
            DateTime maxStartAtUtc,
            ELuggageSize? luggageSize = null,
            bool? petsAllowed = null,
            bool? smokingAllowed = null,
            bool? flexiblePickup = null,
            IReadOnlyList<RouteStopInfo>? stopLocations = null,
            CancellationToken cancellationToken = default)
        {
            LastStopLocations = stopLocations;
            return Task.FromResult<IReadOnlyList<SavedAlertMatchCandidate>>(Candidates);
        }

        public Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public SavedAlert Add(SavedAlert entity) => entity;
        public void Remove(SavedAlert entity) { }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<(ENotificationType Type, IReadOnlyList<NotificationRecipientPayload> Recipients)> BatchCalls { get; } = [];

        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            BatchCalls.Add((type, recipients));
            return Task.CompletedTask;
        }

        public Task NotifyManyTemplatedAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            BatchCalls.Add((type, recipients));
            return Task.CompletedTask;
        }

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubUnitOfWork(ISavedAlertRepository savedAlerts) : IUnitOfWork
    {
        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => savedAlerts;
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();

        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class RecordingSavedAlertService : ISavedAlertService
    {
        public AlertMatchContext? LastContext { get; private set; }

        public Task NotifyMatchingAlertsAsync(AlertMatchContext context, CancellationToken cancellationToken = default)
        {
            LastContext = context;
            return Task.CompletedTask;
        }

        public Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> CreateAsync(CreateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> UpdateAsync(Guid id, UpdateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<SavedAlertModel>> SetActiveAsync(Guid id, bool isActive, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<PagedResult<TransportAdListModel>>> GetMatchesAsync(Guid id, Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubCreateOfferUnitOfWork(ITransportOfferRepository offerRepo) : IUnitOfWork
    {
        public ILocationRepository Locations => new NoOpLocationRepository();
        public IVehicleRepository Vehicles => new NoOpVehicleRepository();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => offerRepo;
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => new StubUserRepository();

        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        private TransportOffer? _added;

        public TransportOffer Add(TransportOffer transportOffer)
        {
            if (transportOffer.Id == Guid.Empty)
            {
                transportOffer.Id = Guid.NewGuid();
            }

            foreach (var stop in transportOffer.StopLocations ?? [])
            {
                if (stop.Id == Guid.Empty)
                {
                    stop.Id = Guid.NewGuid();
                }
            }

            _added = transportOffer;
            return transportOffer;
        }

        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
        {
            if (_added == null || _added.Id != id)
            {
                return Task.FromResult<TransportOfferModel?>(null);
            }

            return Task.FromResult<TransportOfferModel?>(new TransportOfferModel
            {
                Id = _added.Id,
                UserId = _added.UserId,
                AvailableSeatCount = _added.AvailableSeatCount,
                RemainingSeatCount = _added.AvailableSeatCount,
                Price = _added.Price,
                IsAd = _added.IsAd,
                StartAt = _added.StartAt,
                StartLocation = _added.StartLocation == null
                    ? null
                    : new MaskedLocationModel
                    {
                        Id = _added.StartLocation.Id,
                        Country = _added.StartLocation.Country,
                        City = _added.StartLocation.City,
                        Address = _added.StartLocation.Address,
                        Latitude = _added.StartLocation.Coordinates?.Latitude,
                        Longitude = _added.StartLocation.Coordinates?.Longitude
                    },
                DestinationLocation = _added.DestinationLocation == null
                    ? null
                    : new MaskedLocationModel
                    {
                        Id = _added.DestinationLocation.Id,
                        Country = _added.DestinationLocation.Country,
                        City = _added.DestinationLocation.City,
                        Address = _added.DestinationLocation.Address,
                        Latitude = _added.DestinationLocation.Coordinates?.Latitude,
                        Longitude = _added.DestinationLocation.Coordinates?.Longitude
                    },
                StopLocations = _added.StopLocations?
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new StopLocationModel
                    {
                        Id = s.Id,
                        OrderIndex = s.OrderIndex,
                        City = s.City,
                        Address = s.Address,
                        Latitude = s.Coordinates?.Latitude,
                        Longitude = s.Coordinates?.Longitude,
                        EstimatedOffsetMinutes = s.EstimatedOffsetMinutes,
                        PriceFromStart = s.PriceFromStart
                    })
                    .ToList() ?? []
            });
        }

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) { }
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) { }
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<DateTime?>(null);
    }

    private sealed class NoOpLocationRepository : ILocationRepository
    {
        public Task<PagedResult<LocationModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<Location?>(null);
        public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<Location?>(null);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task LockForUpdateAsync(Location location, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid locationId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task ReassignReferencesAsync(Guid fromLocationId, Guid toLocationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Location Add(Location location) => location;
        public void Update(Location location) { }
        public void Remove(Location location) { }
    }

    private sealed class NoOpVehicleRepository : IVehicleRepository
    {
        public Task<PagedResult<VehicleModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<Vehicle?>(null);
        public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<Vehicle?>(null);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task LockForUpdateAsync(Vehicle vehicle, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid vehicleId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task ReassignReferencesAsync(Guid fromVehicleId, Guid toVehicleId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Vehicle Add(Vehicle vehicle) => vehicle;
        public void Update(Vehicle vehicle) { }
        public void Remove(Vehicle vehicle) { }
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