using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using Xunit;

namespace RideShare.UnitTests;

public class RideCheckInTests
{
    private readonly CheckInTransportRequestValidator _validator = new();

    [Fact]
    public void RideCheckIn_Create_EnforcesDelayCouplingAndBounds()
    {
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

        var confirmed = RideCheckIn.Create(ECheckInStatus.Confirmed, null, now);
        confirmed.Status.Should().Be(ECheckInStatus.Confirmed);
        confirmed.DelayMinutes.Should().BeNull();
        confirmed.UpdatedAtUtc.Should().Be(now);

        var onTheWay = RideCheckIn.Create(ECheckInStatus.OnTheWay, null, now);
        onTheWay.Status.Should().Be(ECheckInStatus.OnTheWay);
        onTheWay.DelayMinutes.Should().BeNull();
        onTheWay.UpdatedAtUtc.Should().Be(now);

        var runningLate = RideCheckIn.Create(ECheckInStatus.RunningLate, 15, now);
        runningLate.Status.Should().Be(ECheckInStatus.RunningLate);
        runningLate.DelayMinutes.Should().Be(15);

        var runningLateNoDelay = RideCheckIn.Create(ECheckInStatus.RunningLate, null, now);
        runningLateNoDelay.DelayMinutes.Should().BeNull();

        Assert.Throws<ArgumentException>(() => RideCheckIn.Create(ECheckInStatus.Confirmed, 5, now));
        Assert.Throws<ArgumentException>(() => RideCheckIn.Create(ECheckInStatus.OnTheWay, 10, now));
        Assert.Throws<ArgumentException>(() => RideCheckIn.Create(ECheckInStatus.ArrivedAtPickup, 5, now));
        Assert.Throws<ArgumentException>(() => RideCheckIn.Create(ECheckInStatus.None, 5, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => RideCheckIn.Create(ECheckInStatus.RunningLate, 4, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => RideCheckIn.Create(ECheckInStatus.RunningLate, 61, now));
    }

    [Theory]
    [InlineData(-121, false)]
    [InlineData(-120, true)]
    [InlineData(-30, true)]
    [InlineData(0, true)]
    [InlineData(360, true)]
    [InlineData(361, false)]
    public void RideCheckIn_IsWithinWindow_ChecksTwoHoursBeforeThroughSixHoursAfter(int offsetMinutes, bool expected)
    {
        var startAt = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var now = startAt.AddMinutes(offsetMinutes);

        RideCheckIn.IsWithinWindow(startAt, now).Should().Be(expected);
    }

    [Theory]
    [InlineData(-1441, false)]
    [InlineData(-1440, true)]
    [InlineData(-720, true)]
    [InlineData(-121, true)]
    [InlineData(0, true)]
    [InlineData(360, true)]
    [InlineData(361, false)]
    public void RideCheckIn_IsWithinConfirmationWindow_Checks24HoursBeforeThroughSixHoursAfter(int offsetMinutes, bool expected)
    {
        var startAt = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        var now = startAt.AddMinutes(offsetMinutes);

        RideCheckIn.IsWithinConfirmationWindow(startAt, now).Should().Be(expected);
        RideCheckIn.IsWithinWindowForStatus(ECheckInStatus.Confirmed, startAt, now).Should().Be(expected);
    }

    [Theory]
    [InlineData("Confirmed", null, true)]
    [InlineData("confirmed", null, true)]
    [InlineData("OnTheWay", null, true)]
    [InlineData("ontheway", null, true)]
    [InlineData("ArrivedAtPickup", null, true)]
    [InlineData("RunningLate", null, true)]
    [InlineData("RunningLate", 5, true)]
    [InlineData("RunningLate", 60, true)]
    [InlineData("None", null, false)]
    [InlineData("1", null, false)]
    [InlineData("4", null, false)]
    [InlineData("", null, false)]
    [InlineData("Unknown", null, false)]
    [InlineData("Confirmed", 10, false)]
    [InlineData("OnTheWay", 10, false)]
    [InlineData("ArrivedAtPickup", 15, false)]
    [InlineData("RunningLate", 4, false)]
    [InlineData("RunningLate", 61, false)]
    public void CheckInValidator_EnforcesAllowedStatusesAndDelayMinutesBounds(
        string status,
        int? delayMinutes,
        bool expectedValid)
    {
        var result = _validator.Validate(new CheckInTransportRequest
        {
            Status = status,
            DelayMinutes = delayMinutes
        });

        result.IsValid.Should().Be(expectedValid);
    }

    [Fact]
    public void NotificationLocalizer_RendersRideCheckInUpdated_InEnglishAndEstonian()
    {
        var template = new NotificationTemplate(
            NotificationContentKey.RideCheckInUpdated,
            new Dictionary<string, string>
            {
                ["actorRole"] = "Driver",
                ["actorName"] = "Jaan Tamm",
                ["checkInStatus"] = "RunningLate",
                ["delayMinutes"] = "15",
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu"
            });

        var en = NotificationLocalizer.Render(template, SupportedLocales.EnglishUk);
        en.Title.Should().Be("Driver running ~15 min late: Tallinn → Tartu");
        en.Body.Should().Contain("Jaan Tamm").And.Contain("15 minutes late");

        var et = NotificationLocalizer.Render(template, SupportedLocales.Estonian);
        et.Title.Should().Be("Juht hilineb ~15 min: Tallinn → Tartu");
        et.Body.Should().Contain("Jaan Tamm").And.Contain("15 minutit");

        var confirmedTemplate = new NotificationTemplate(
            NotificationContentKey.RideCheckInUpdated,
            new Dictionary<string, string>
            {
                ["actorRole"] = "Passenger",
                ["actorName"] = "Kati Kask",
                ["checkInStatus"] = "Confirmed",
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu"
            });

        var confirmedEn = NotificationLocalizer.Render(confirmedTemplate, SupportedLocales.EnglishUk);
        confirmedEn.Title.Should().Be("Passenger confirmed attendance: Tallinn → Tartu");
        confirmedEn.Body.Should().Contain("Kati Kask").And.Contain("still going");

        var confirmedEt = NotificationLocalizer.Render(confirmedTemplate, SupportedLocales.Estonian);
        confirmedEt.Title.Should().Be("Reisija kinnitas osalemise: Tallinn → Tartu");
        confirmedEt.Body.Should().Contain("Kati Kask").And.Contain("osaleb");
    }

    [Fact]
    public async Task CheckInAsync_RejectsNonParticipant_WithForbidden()
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromMinutes(-30));
        var outsiderId = Guid.NewGuid();

        var result = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "OnTheWay" },
            outsiderId);

        result.Outcome.Should().Be(ServiceOutcome.Forbidden);
        harness.Notifications.TemplatedCalls.Should().Be(0);
        harness.Realtime.CheckInEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ETransportStatus.Submitted)]
    [InlineData(ETransportStatus.Denied)]
    [InlineData(ETransportStatus.Cancelled)]
    [InlineData(ETransportStatus.Completed)]
    [InlineData(ETransportStatus.NoShow)]
    [InlineData(ETransportStatus.Expired)]
    public async Task CheckInAsync_RejectsNonAcceptedStatuses_WithConflict(ETransportStatus status)
    {
        var harness = CreateHarness(status, offsetFromStart: TimeSpan.FromMinutes(-30));

        var result = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "OnTheWay" },
            harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.Notifications.TemplatedCalls.Should().Be(0);
        harness.Realtime.CheckInEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-121, false)]
    [InlineData(-120, true)]
    [InlineData(360, true)]
    [InlineData(361, false)]
    public async Task CheckInAsync_EnforcesActiveRideDayWindowBoundaries(int offsetMinutes, bool shouldSucceed)
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromMinutes(offsetMinutes));

        var result = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "ArrivedAtPickup" },
            harness.PassengerId);

        if (shouldSucceed)
        {
            result.Outcome.Should().Be(ServiceOutcome.Success);
            result.Data!.PassengerCheckIn!.Status.Should().Be("ArrivedAtPickup");
            result.Data.DriverCheckIn!.Status.Should().Be("None");
            harness.Notifications.TemplatedCalls.Should().Be(1);
            harness.Notifications.LastRecipientId.Should().Be(harness.DriverId);
            harness.Realtime.CheckInEvents.Should().ContainSingle(e =>
                e.Event.ParticipantRole == "Passenger"
                && e.Event.Status == "ArrivedAtPickup"
                && e.Event.ActorUserId == harness.PassengerId);
        }
        else
        {
            result.Outcome.Should().Be(ServiceOutcome.Conflict);
            harness.Notifications.TemplatedCalls.Should().Be(0);
            harness.Realtime.CheckInEvents.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task CheckInAsync_WhenConcurrentStatusChangeCausesUpdateFailure_ReturnsConflictWithoutNotifications()
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromMinutes(-15));
        harness.Repo.RejectCheckInUpdate = true;

        var result = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "RunningLate", DelayMinutes = 20 },
            harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.Notifications.TemplatedCalls.Should().Be(0);
        harness.Realtime.CheckInEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task CheckInAsync_SkipsDuplicateNotificationWhenStatusAndDelayUnchanged_AndSendsWhenDelayChanges()
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromMinutes(-20));

        var first = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "RunningLate", DelayMinutes = 10 },
            harness.DriverId);
        first.Outcome.Should().Be(ServiceOutcome.Success);
        harness.Notifications.TemplatedCalls.Should().Be(1);

        // Same status + same delayMinutes -> no duplicate push/in-app notification
        var duplicate = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "RunningLate", DelayMinutes = 10 },
            harness.DriverId);
        duplicate.Outcome.Should().Be(ServiceOutcome.Success);
        harness.Notifications.TemplatedCalls.Should().Be(1);

        // Updated delayMinutes -> sends updated notification
        var updatedDelay = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "RunningLate", DelayMinutes = 25 },
            harness.DriverId);
        updatedDelay.Outcome.Should().Be(ServiceOutcome.Success);
        updatedDelay.Data!.DriverCheckIn!.DelayMinutes.Should().Be(25);
        harness.Notifications.TemplatedCalls.Should().Be(2);
    }

    [Theory]
    [InlineData(-1441, false)]
    [InlineData(-1440, true)]
    [InlineData(-300, true)]
    [InlineData(360, true)]
    [InlineData(361, false)]
    public async Task CheckInAsync_ConfirmedStatus_Enforces24HourPreDepartureWindow(int offsetMinutes, bool shouldSucceed)
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromMinutes(offsetMinutes));

        var result = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "Confirmed" },
            harness.DriverId);

        if (shouldSucceed)
        {
            result.Outcome.Should().Be(ServiceOutcome.Success);
            result.Data!.DriverCheckIn!.Status.Should().Be("Confirmed");
            result.Data.CanConfirmAttendance.Should().BeTrue();
            harness.Notifications.TemplatedCalls.Should().Be(1);
            harness.Realtime.CheckInEvents.Should().ContainSingle(e =>
                e.Event.ParticipantRole == "Driver"
                && e.Event.Status == "Confirmed"
                && e.Event.ActorUserId == harness.DriverId);
        }
        else
        {
            result.Outcome.Should().Be(ServiceOutcome.Conflict);
            harness.Notifications.TemplatedCalls.Should().Be(0);
            harness.Realtime.CheckInEvents.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task CheckInAsync_ConfirmedAt12Hours_AllowsTransitionToRideDayStatusesWithin2Hours()
    {
        var harness = CreateHarness(ETransportStatus.Accepted, offsetFromStart: TimeSpan.FromHours(-12));

        // 12 hours before departure: Confirmed allowed, OnTheWay rejected
        var onTheWayTooEarly = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "OnTheWay" },
            harness.DriverId);
        onTheWayTooEarly.Outcome.Should().Be(ServiceOutcome.Conflict);

        var confirmed = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "Confirmed" },
            harness.DriverId);
        confirmed.Outcome.Should().Be(ServiceOutcome.Success);
        confirmed.Data!.DriverCheckIn!.Status.Should().Be("Confirmed");
        confirmed.Data.CanConfirmAttendance.Should().BeTrue();
        confirmed.Data.CanCheckIn.Should().BeFalse();

        // Advance into the 2-hour ride-day window -> transition Confirmed -> OnTheWay succeeds
        harness.TimeProvider.SetUtcNow(harness.Transport.TransportOffer!.StartAt.AddHours(-1));

        var onTheWay = await harness.Service.CheckInAsync(
            harness.Transport.Id,
            new CheckInTransportRequest { Status = "OnTheWay" },
            harness.DriverId);
        onTheWay.Outcome.Should().Be(ServiceOutcome.Success);
        onTheWay.Data!.DriverCheckIn!.Status.Should().Be("OnTheWay");
        onTheWay.Data.CanCheckIn.Should().BeTrue();
        harness.Notifications.TemplatedCalls.Should().Be(2);
    }

    private static TestHarness CreateHarness(ETransportStatus status, TimeSpan offsetFromStart)
    {
        var startAt = new DateTime(2026, 12, 15, 14, 0, 0, DateTimeKind.Utc);
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = driverId,
            IsAd = true,
            StartAt = startAt,
            AvailableSeatCount = 3,
            Price = 12m
        };
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = passengerId,
            IsAd = false,
            StartAt = startAt,
            PersonCount = 1,
            Price = 12m
        };
        var transport = new Transport
        {
            Id = Guid.NewGuid(),
            UserId = passengerId,
            TransportNeedId = need.Id,
            TransportNeed = need,
            TransportOfferId = offer.Id,
            TransportOffer = offer,
            CreatedAt = startAt.AddDays(-1)
        };
        switch (status)
        {
            case ETransportStatus.Submitted:
                break;
            case ETransportStatus.Accepted:
                transport.Accept(startAt.AddHours(-12));
                break;
            case ETransportStatus.Denied:
                transport.Decline(startAt.AddHours(-12));
                break;
            case ETransportStatus.Completed:
                transport.Accept(startAt.AddHours(-12));
                transport.Complete();
                break;
            case ETransportStatus.Cancelled:
                transport.Accept(startAt.AddHours(-12));
                transport.Cancel("Cancelled in test", passengerId, startAt.AddHours(-6));
                break;
            case ETransportStatus.NoShow:
                transport.Accept(startAt.AddHours(-12));
                transport.ReportNoShow(passengerId, startAt.AddHours(1));
                break;
            case ETransportStatus.Expired:
                transport.Expire();
                break;
        }

        var timeProvider = new FixedTimeProvider(startAt + offsetFromStart);
        var repo = new FakeTransportRepository(transport, timeProvider);
        var uow = new FakeUnitOfWork(repo);
        var notifications = new FakeNotificationService();
        var realtime = new FakeRealtimeNotifier();
        var service = new RideLifecycleService(
            uow,
            notifications,
            realtime,
            NullLogger<RideLifecycleService>.Instance,
            timeProvider);

        return new TestHarness(service, transport, driverId, passengerId, repo, notifications, realtime, timeProvider);
    }

    private sealed record TestHarness(
        RideLifecycleService Service,
        Transport Transport,
        Guid DriverId,
        Guid PassengerId,
        FakeTransportRepository Repo,
        FakeNotificationService Notifications,
        FakeRealtimeNotifier Realtime,
        FixedTimeProvider TimeProvider);

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void SetUtcNow(DateTime utcNow) => _utcNow = new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }

    private sealed class FakeRealtimeNotifier : IRealtimeNotifier
    {
        public List<(IReadOnlyCollection<Guid> Participants, RideCheckInUpdatedEvent Event)> CheckInEvents { get; } = [];
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyRideCheckInUpdatedAsync(
            IReadOnlyCollection<Guid> participantUserIds,
            RideCheckInUpdatedEvent rideCheckInUpdated,
            CancellationToken cancellationToken = default)
        {
            CheckInEvents.Add((participantUserIds, rideCheckInUpdated));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public int TemplatedCalls { get; private set; }
        public Guid? LastRecipientId { get; private set; }

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            TemplatedCalls++;
            LastRecipientId = recipientUserId;
            return Task.CompletedTask;
        }

        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeUnitOfWork(FakeTransportRepository repo) : IUnitOfWork
    {
        public ITransportRepository Transports => repo;
        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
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
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class FakeTransportRepository(Transport transport, TimeProvider timeProvider) : ITransportRepository
    {
        public bool RejectCheckInUpdate { get; set; }

        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == transport.Id ? transport : null);

        public Task LockParentListingForDecisionAsync(Transport target, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> TryUpdateCheckInAsync(
            Transport target,
            bool isDriver,
            RideCheckIn checkIn,
            DateTime modifiedAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (RejectCheckInUpdate || target.IsDeleted || target.Status != ETransportStatus.Accepted)
            {
                return Task.FromResult(false);
            }

            if (isDriver)
            {
                target.RecordDriverCheckIn(checkIn);
            }
            else
            {
                target.RecordPassengerCheckIn(checkIn);
            }

            return Task.FromResult(true);
        }

        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult<DueRideCompletionInfo?>(new DueRideCompletionInfo(
                transport.Id,
                transport.TransportNeed!.UserId,
                "p@rideshare.ee",
                "Passenger One",
                false,
                transport.TransportOffer!.UserId,
                "d@rideshare.ee",
                "Driver One",
                false,
                "Tallinn",
                "Tartu",
                transport.TransportOffer.StartAt,
                transport.TransportNeedId,
                transport.TransportOfferId));

        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default)
        {
            var driverCheckIn = transport.GetDriverCheckIn();
            var passengerCheckIn = transport.GetPassengerCheckIn();
            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            return Task.FromResult<TransportMatchModel?>(new TransportMatchModel
            {
                Id = transport.Id,
                TransportNeedId = transport.TransportNeedId,
                TransportOfferId = transport.TransportOfferId,
                SubmitterUserId = transport.UserId,
                Status = transport.Status.ToString(),
                CreatedAt = transport.CreatedAt,
                PersonCount = transport.TransportNeed!.PersonCount,
                AvailableSeatCount = transport.TransportOffer!.AvailableSeatCount,
                Price = transport.TransportOffer.Price,
                CanConfirmAttendance = transport.Status == ETransportStatus.Accepted
                                       && RideCheckIn.IsWithinConfirmationWindow(transport.TransportOffer.StartAt, utcNow),
                CanCheckIn = transport.Status == ETransportStatus.Accepted
                             && RideCheckIn.IsWithinWindow(transport.TransportOffer.StartAt, utcNow),
                DriverCheckIn = new RideCheckInModel
                {
                    Status = driverCheckIn.Status.ToString(),
                    DelayMinutes = driverCheckIn.DelayMinutes,
                    UpdatedAtUtc = driverCheckIn.UpdatedAtUtc
                },
                PassengerCheckIn = new RideCheckInModel
                {
                    Status = passengerCheckIn.Status.ToString(),
                    DelayMinutes = passengerCheckIn.DelayMinutes,
                    UpdatedAtUtc = passengerCheckIn.UpdatedAtUtc
                }
            });
        }

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = 1, int pageSize = 20, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = 1, int pageSize = 20, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport target, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryReportNoShowAsync(Transport target, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Identity.UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport entity) => entity;
    }
}