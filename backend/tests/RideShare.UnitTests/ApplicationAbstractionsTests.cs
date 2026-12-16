using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class ApplicationAbstractionsTests
{
    [Fact]
    public void StringExtensions_TruncateAndTruncateOrNull_BehaveAsExpected()
    {
        "hello".Truncate(10).Should().Be("hello");
        "hello".Truncate(5).Should().Be("hello");
        "hello world".Truncate(5).Should().Be("hello");
        "hello".Truncate(0).Should().BeEmpty();

        ((string?)null).TruncateOrNull(5).Should().BeNull();
        "   \t ".TruncateOrNull(5).Should().BeNull();
        "  hello world  ".TruncateOrNull(5).Should().Be("hello");

        Action negativeTruncate = () => "abc".Truncate(-1);
        negativeTruncate.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void TextSanitizer_NormalizesLineEndingsStripsControlCharsAndTrims()
    {
        var sanitizer = new TextSanitizer();

        sanitizer.SanitizeOrNull(null).Should().BeNull();
        sanitizer.SanitizeOrNull("   \t\r\n  ").Should().BeNull();
        sanitizer.SanitizeOrNull("\u0001\u0007").Should().BeNull();
        sanitizer.SanitizeOrEmpty(null).Should().Be(string.Empty);
        sanitizer.SanitizeOrEmpty("\u0001\u0007").Should().Be(string.Empty);

        const string raw = "  Line 1\r\nLine\u0007 2\rLine\t 3  ";
        sanitizer.SanitizeOrNull(raw).Should().Be("Line 1\nLine 2\nLine 3");
        sanitizer.SanitizeOrEmpty(raw).Should().Be("Line 1\nLine 2\nLine 3");
    }

    [Fact]
    public async Task UserBlockPolicy_EnforcesBidirectionalChecksAndBatchLookup()
    {
        var actorId = Guid.NewGuid();
        var blockerId = Guid.NewGuid();
        var blockedByActorId = Guid.NewGuid();
        var clearUserId = Guid.NewGuid();

        var repo = new StubUserBlockRepository();
        repo.BlockedPairs.Add((blockerId, actorId));
        repo.BlockedPairs.Add((actorId, blockedByActorId));

        var uow = new StubUnitOfWork { UserBlockRepo = repo };
        var policy = new UserBlockPolicy(uow);

        var selfCheck = await policy.EnsureNotBlockedAsync<string>(actorId, actorId, "by-other", "by-actor");
        selfCheck.Should().BeNull();
        repo.IsBlockedCalls.Should().Be(0);

        var blockedByOther = await policy.EnsureNotBlockedAsync<string>(actorId, blockerId, "by-other", "by-actor");
        blockedByOther!.Outcome.Should().Be(ServiceOutcome.Forbidden);
        blockedByOther.ErrorMessage.Should().Be("by-other");

        var blockedByActor = await policy.EnsureNotBlockedAsync<string>(actorId, blockedByActorId, "by-other", "by-actor");
        blockedByActor!.Outcome.Should().Be(ServiceOutcome.Forbidden);
        blockedByActor.ErrorMessage.Should().Be("by-actor");

        var allowed = await policy.EnsureNotBlockedAsync<string>(actorId, clearUserId, "by-other", "by-actor");
        allowed.Should().BeNull();

        (await policy.IsMutuallyBlockedAsync(actorId, actorId)).Should().BeFalse();
        (await policy.IsMutuallyBlockedAsync(actorId, blockerId)).Should().BeTrue();
        (await policy.IsMutuallyBlockedAsync(actorId, blockedByActorId)).Should().BeTrue();
        (await policy.IsMutuallyBlockedAsync(actorId, clearUserId)).Should().BeFalse();

        var batchResult = await policy.GetMutuallyBlockedUserIdsAsync(
            actorId,
            [blockerId, blockedByActorId, clearUserId]);
        batchResult.Should().BeEquivalentTo([blockerId, blockedByActorId]);
        repo.BatchLookupCalls.Should().Be(1);
    }

    [Fact]
    public async Task PostCommitDispatcher_HandlesFailuresCancellationAndChangeTrackerCorrectly()
    {
        var uow = new StubUnitOfWork();
        var notifications = new StubNotificationService { ThrowOnNotify = true };
        var realtime = new ThrowingRealtimeNotifier();
        var logger = new RecordingLogger();
        var dispatcher = new PostCommitDispatcher(uow, notifications, realtime);

        var transportId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        // Notification failure clears change tracker and logs warning without throwing.
        await dispatcher.NotifyTemplatedSafelyAsync(
            userId,
            ENotificationType.RideUpdated,
            new NotificationTemplate(NotificationContentKey.OfferReceived, new Dictionary<string, string>()),
            "/test",
            transportId,
            logger);
        uow.ClearChangeTrackerCalls.Should().Be(1);
        logger.Warnings.Should().HaveCount(1);

        // Realtime failure logs warning WITHOUT clearing change tracker.
        await dispatcher.BroadcastMatchStatusChangedSafelyAsync(
            [userId],
            new MatchStatusChangedEvent(transportId, Guid.NewGuid(), Guid.NewGuid(), "Accepted", DateTime.UtcNow),
            logger);
        uow.ClearChangeTrackerCalls.Should().Be(1);
        logger.Warnings.Should().HaveCount(2);

        // Query fallback returns fallback value and clears change tracker on error.
        var queryResult = await dispatcher.RunUnitOfWorkQuerySafelyAsync<string?>(
            _ => throw new InvalidOperationException("DB transient error"),
            fallback: "fallback-val",
            "Query failed",
            logger);
        queryResult.Should().Be("fallback-val");
        uow.ClearChangeTrackerCalls.Should().Be(2);
        logger.Warnings.Should().HaveCount(3);

        // Caller cancellation is rethrown.
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var cancelledAct = () => dispatcher.RunUnitOfWorkEffectSafelyAsync(
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
            "Should rethrow cancellation",
            logger,
            cts.Token);
        await cancelledAct.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task LocationAndVehicleServices_CopyOnWriteSnapshotHelper_HandlesReferencedAndUnreferencedEntities()
    {
        var userId = Guid.NewGuid();
        var referencedLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Old St 1"
        };
        var unreferencedLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Country = "Estonia",
            City = "Tartu",
            Address = "Side St 2"
        };

        var uow = new StubUnitOfWork();
        uow.LocationRepo.Entities[referencedLocation.Id] = referencedLocation;
        uow.LocationRepo.Entities[unreferencedLocation.Id] = unreferencedLocation;
        uow.LocationRepo.ReferencedIds.Add(referencedLocation.Id);

        var locationService = new LocationService(uow);

        // Referenced + changed -> snapshot created, original updated, references reassigned.
        var updateResult = await locationService.UpdateAsync(
            referencedLocation.Id,
            new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "New St 9"
            },
            userId);
        updateResult.IsSuccess.Should().BeTrue();
        referencedLocation.Address.Should().Be("New St 9");
        uow.LocationRepo.AddedSnapshots.Should().ContainSingle(s => s.IsSnapshot && s.Address == "Old St 1");
        uow.LocationRepo.Reassigned.Should().ContainSingle(r =>
            r.FromId == referencedLocation.Id && r.ToId == uow.LocationRepo.AddedSnapshots[0].Id);

        // Referenced delete -> marks IsSnapshot instead of removing.
        var refDelete = await locationService.DeleteAsync(referencedLocation.Id, userId);
        refDelete.IsSuccess.Should().BeTrue();
        referencedLocation.IsSnapshot.Should().BeTrue();
        uow.LocationRepo.Removed.Should().NotContain(referencedLocation);

        // Unreferenced delete -> removes entity.
        var unrefDelete = await locationService.DeleteAsync(unreferencedLocation.Id, userId);
        unrefDelete.IsSuccess.Should().BeTrue();
        uow.LocationRepo.Removed.Should().Contain(unreferencedLocation);

        // Vehicle referenced update -> snapshot created & reassigned.
        var referencedVehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Make = "Toyota",
            Model = "Corolla",
            Number = "123ABC",
            DefaultSeatCount = 3
        };
        uow.VehicleRepo.Entities[referencedVehicle.Id] = referencedVehicle;
        uow.VehicleRepo.ReferencedIds.Add(referencedVehicle.Id);

        var vehicleService = new VehicleService(uow);
        var vehicleUpdate = await vehicleService.UpdateAsync(
            referencedVehicle.Id,
            new UpdateVehicleRequest
            {
                Make = "Toyota",
                Model = "Camry",
                Number = "123ABC",
                DefaultSeatCount = 4
            },
            userId);
        vehicleUpdate.IsSuccess.Should().BeTrue();
        referencedVehicle.Model.Should().Be("Camry");
        uow.VehicleRepo.AddedSnapshots.Should().ContainSingle(s => s.IsSnapshot && s.Model == "Corolla");
        uow.VehicleRepo.Reassigned.Should().ContainSingle(r =>
            r.FromId == referencedVehicle.Id && r.ToId == uow.VehicleRepo.AddedSnapshots[0].Id);
    }

    [Fact]
    public async Task NotificationService_SingleAndBatchTemplatedPaths_DeliverInAppEmailAndPushConsistently()
    {
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.NotificationRepo.Recipients[user1] = new NotificationRecipientInfo(user1, "u1@test.ee", "User One", "en");
        uow.NotificationRepo.Recipients[user2] = new NotificationRecipientInfo(user2, "u2@test.ee", "User Two", "et");
        uow.DeviceRepo.Targets.Add(new UserPushTarget(user1, nameof(EDevicePlatform.Web), "token-1", "en"));
        uow.DeviceRepo.Targets.Add(new UserPushTarget(user2, nameof(EDevicePlatform.Android), "token-2", "et"));

        var emailSender = new RecordingEmailSender();
        var pushSender = new RecordingPushSender();
        var realtime = new RecordingRealtimeNotifier();
        var service = new NotificationService(
            uow,
            emailSender,
            NullLogger<NotificationService>.Instance,
            realtime,
            pushSender);

        var template = new NotificationTemplate(NotificationContentKey.OfferReceived, new Dictionary<string, string>());

        await service.NotifyTemplatedAsync(
            user1,
            ENotificationType.OfferReceived,
            template,
            "/transportneeds/1",
            Guid.NewGuid());

        await service.NotifyManyTemplatedAsync(
            ENotificationType.MatchAccepted,
            [
                new NotificationRecipientPayload(user1, "u1@test.ee", "User One", "t", "b", "/transportoffers/1", Guid.NewGuid(), template, "en"),
                new NotificationRecipientPayload(user2, "u2@test.ee", "User Two", "t", "b", "/transportoffers/1", Guid.NewGuid(), template, "et")
            ]);

        uow.NotificationRepo.Persisted.Should().HaveCount(3);
        emailSender.Sent.Should().HaveCount(3);
        pushSender.Sent.Should().HaveCount(3);
        realtime.NotificationCount.Should().Be(3);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class StubNotificationService : INotificationService
    {
        public bool ThrowOnNotify { get; set; }
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            ThrowOnNotify ? throw new InvalidOperationException("Simulated failure.") : Task.CompletedTask;
        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            ThrowOnNotify ? throw new InvalidOperationException("Simulated failure.") : Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) =>
            ThrowOnNotify ? throw new InvalidOperationException("Simulated failure.") : Task.CompletedTask;
    }

    private sealed class ThrowingRealtimeNotifier : IRealtimeNotifier
    {
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public int NotificationCount { get; private set; }
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default)
        {
            NotificationCount++;
            return Task.CompletedTask;
        }
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPushSender : IPushNotificationSender
    {
        public List<PushNotificationMessage> Sent { get; } = [];
        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public int ClearChangeTrackerCalls { get; private set; }
        public StubUserBlockRepository UserBlockRepo { get; set; } = new();
        public StubLocationRepository LocationRepo { get; } = new();
        public StubVehicleRepository VehicleRepo { get; } = new();
        public StubNotificationRepository NotificationRepo { get; } = new();
        public StubNotificationPreferenceRepository PreferenceRepo { get; } = new();
        public StubUserDeviceRepository DeviceRepo { get; } = new();

        public ILocationRepository Locations => LocationRepo;
        public IVehicleRepository Vehicles => VehicleRepo;
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => PreferenceRepo;
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => UserBlockRepo;
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        public HashSet<(Guid Blocker, Guid Blocked)> BlockedPairs { get; } = [];
        public int IsBlockedCalls { get; private set; }
        public int BatchLookupCalls { get; private set; }

        public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default)
        {
            IsBlockedCalls++;
            return Task.FromResult(BlockedPairs.Contains((blockerId, blockedUserId)));
        }

        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(Guid actingUserId, IReadOnlyCollection<Guid> candidateUserIds, CancellationToken cancellationToken = default)
        {
            BatchLookupCalls++;
            IReadOnlySet<Guid> result = candidateUserIds
                .Where(c => BlockedPairs.Contains((actingUserId, c)) || BlockedPairs.Contains((c, actingUserId)))
                .ToHashSet();
            return Task.FromResult(result);
        }

        public Task<PagedResult<BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserBlock Add(UserBlock userBlock) => throw new NotSupportedException();
        public void Remove(UserBlock userBlock) => throw new NotSupportedException();
    }

    private sealed class StubLocationRepository : ILocationRepository
    {
        public Dictionary<Guid, Location> Entities { get; } = [];
        public HashSet<Guid> ReferencedIds { get; } = [];
        public List<Location> AddedSnapshots { get; } = [];
        public List<(Guid FromId, Guid ToId)> Reassigned { get; } = [];
        public List<Location> Removed { get; } = [];

        public Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Entities.GetValueOrDefault(id));
        public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Entities.GetValueOrDefault(id));
        public Task LockForUpdateAsync(Location entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid entityId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReferencedIds.Contains(entityId));
        public Task ReassignReferencesAsync(Guid fromId, Guid toId, CancellationToken cancellationToken = default)
        {
            Reassigned.Add((fromId, toId));
            return Task.CompletedTask;
        }
        public Location Add(Location entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }
            if (entity.IsSnapshot)
            {
                AddedSnapshots.Add(entity);
            }
            Entities[entity.Id] = entity;
            return entity;
        }
        public void Remove(Location entity) => Removed.Add(entity);
        public Task<PagedResult<LocationModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(Location location) { }
    }

    private sealed class StubVehicleRepository : IVehicleRepository
    {
        public Dictionary<Guid, Vehicle> Entities { get; } = [];
        public HashSet<Guid> ReferencedIds { get; } = [];
        public List<Vehicle> AddedSnapshots { get; } = [];
        public List<(Guid FromId, Guid ToId)> Reassigned { get; } = [];
        public List<Vehicle> Removed { get; } = [];

        public Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Entities.GetValueOrDefault(id));
        public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Entities.GetValueOrDefault(id));
        public Task LockForUpdateAsync(Vehicle entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> IsReferencedByAdOrBookingAsync(Guid entityId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ReferencedIds.Contains(entityId));
        public Task ReassignReferencesAsync(Guid fromId, Guid toId, CancellationToken cancellationToken = default)
        {
            Reassigned.Add((fromId, toId));
            return Task.CompletedTask;
        }
        public Vehicle Add(Vehicle entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }
            if (entity.IsSnapshot)
            {
                AddedSnapshots.Add(entity);
            }
            Entities[entity.Id] = entity;
            return entity;
        }
        public void Remove(Vehicle entity) => Removed.Add(entity);
        public Task<PagedResult<VehicleModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(Vehicle vehicle) { }
    }

    private sealed class StubNotificationRepository : INotificationRepository
    {
        public List<Notification> Persisted { get; } = [];
        public Dictionary<Guid, NotificationRecipientInfo> Recipients { get; } = [];

        public Notification Add(Notification notification)
        {
            if (notification.Id == Guid.Empty)
            {
                notification.Id = Guid.NewGuid();
            }
            Persisted.Add(notification);
            return notification;
        }
        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Recipients.GetValueOrDefault(userId));
        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string?>>(
                userIds.ToDictionary(id => id, id => Recipients.GetValueOrDefault(id)?.PreferredLocale));
        public Task<PagedResult<NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid firstUserId, Guid secondUserId, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        Task<HashSet<Guid>> INotificationRepository.GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid passengerUserId, Guid driverUserId, ENotificationType type, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubNotificationPreferenceRepository : INotificationPreferenceRepository
    {
        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult(NotificationChannelPreference.Default);
        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, NotificationChannelPreference>>(
                userIds.ToDictionary(id => id, _ => NotificationChannelPreference.Default));
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserNotificationPreference Add(UserNotificationPreference preference) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string? rawMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubUserDeviceRepository : IUserDeviceRepository
    {
        public List<UserPushTarget> Targets { get; } = [];
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(Targets.Where(t => t.UserId == userId).ToList());
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(Targets.Where(t => userIds.Contains(t.UserId)).ToList());
        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) { }
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}