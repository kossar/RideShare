using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class DeviceServiceTests
{
    [Fact]
    public async Task RegisterAsync_DetachesFailedEntityAndRecovers_WhenConcurrentInsertTriggersUniqueViolation()
    {
        var userId = Guid.NewGuid();
        var concurrentId = Guid.NewGuid();
        var token = $"fcm-concurrent-{Guid.NewGuid():N}";

        var uow = new ConcurrentInsertStubUnitOfWork(concurrentId, userId, token);
        var service = new DeviceService(uow, NullLogger<DeviceService>.Instance);

        var result = await service.RegisterAsync(userId, new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = token,
            DeviceName = "Pixel 9"
        });

        result.Id.Should().Be(concurrentId);
        result.Platform.Should().Be("Android");
        result.DeviceName.Should().Be("Pixel 9");
        uow.DeviceRepo.PendingAddedDevices.Should().BeEmpty();
        uow.DeviceRepo.PersistedDevices.Should().ContainSingle(d => d.Id == concurrentId && d.PushToken == token);
        uow.SaveAttempts.Should().Be(2);
    }

    [Fact]
    public async Task RegisterAsync_TracksSessionFamilyId_AndReplacesOnOwnershipTransfer()
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var sessionA1 = Guid.NewGuid();
        var sessionA2 = Guid.NewGuid();
        var sessionB1 = Guid.NewGuid();
        var token = $"fcm-session-{Guid.NewGuid():N}";

        var repo = new InMemoryDeviceRepo();
        var uow = new SimpleStubUnitOfWork(repo);
        var service = new DeviceService(uow, NullLogger<DeviceService>.Instance);

        var first = await service.RegisterAsync(userA, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = token,
            DeviceName = "iPhone"
        }, sessionA1);
        repo.Devices.Single(d => d.Id == first.Id).SessionFamilyId.Should().Be(sessionA1);

        // Same user re-registering without a sessionFamilyId preserves existing SessionFamilyId
        await service.RegisterAsync(userA, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = token,
            DeviceName = "iPhone Updated"
        });
        repo.Devices.Single(d => d.Id == first.Id).SessionFamilyId.Should().Be(sessionA1);

        // Same user re-registering with a new sessionFamilyId updates it
        await service.RegisterAsync(userA, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = token
        }, sessionA2);
        repo.Devices.Single(d => d.Id == first.Id).SessionFamilyId.Should().Be(sessionA2);

        // Ownership transfer to User B replaces SessionFamilyId (even if User B's sessionFamilyId is null)
        await service.RegisterAsync(userB, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = token
        }, sessionB1);
        var transferred = repo.Devices.Single(d => d.Id == first.Id);
        transferred.UserId.Should().Be(userB);
        transferred.SessionFamilyId.Should().Be(sessionB1);

        await service.RegisterAsync(userA, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = token
        }, sessionFamilyId: null);
        repo.Devices.Single(d => d.Id == first.Id).SessionFamilyId.Should().BeNull();
    }

    private sealed class SimpleStubUnitOfWork(IUserDeviceRepository deviceRepo) : IUnitOfWork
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
        public IUserDeviceRepository UserDevices => deviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class InMemoryDeviceRepo : IUserDeviceRepository
    {
        public List<UserDevice> Devices { get; } = [];
        public UserDevice Add(UserDevice device) { Devices.Add(device); return device; }
        public void Detach(UserDevice device) => Devices.Remove(device);
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(Devices.FirstOrDefault(d => !d.IsDeleted && d.PushToken == pushToken));
        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ConcurrentInsertStubUnitOfWork : IUnitOfWork
    {
        public ConcurrentInsertStubDeviceRepository DeviceRepo { get; }
        public int SaveAttempts { get; private set; }

        public ConcurrentInsertStubUnitOfWork(Guid concurrentId, Guid userId, string pushToken)
        {
            DeviceRepo = new ConcurrentInsertStubDeviceRepository(concurrentId, userId, pushToken);
        }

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
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveAttempts++;

            foreach (var pending in DeviceRepo.PendingAddedDevices)
            {
                if (DeviceRepo.PersistedDevices.Any(d => !d.IsDeleted && d.PushToken == pending.PushToken))
                {
                    throw new UniqueConstraintViolationException("IX_UserDevices_Active_PushToken", new InvalidOperationException("Duplicate push token."));
                }
            }

            if (SaveAttempts == 1)
            {
                // Simulate a concurrent request committing the same PushToken right before this SaveChanges completes
                DeviceRepo.SimulateConcurrentWinnerCommit();
                throw new UniqueConstraintViolationException("IX_UserDevices_Active_PushToken", new InvalidOperationException("Duplicate push token."));
            }

            DeviceRepo.CommitPending();
            return Task.FromResult(1);
        }
    }

    private sealed class ConcurrentInsertStubDeviceRepository : IUserDeviceRepository
    {
        private readonly Guid _concurrentId;
        private readonly Guid _userId;
        private readonly string _pushToken;
        private bool _winnerCommitted;

        public List<UserDevice> PendingAddedDevices { get; } = [];
        public List<UserDevice> PersistedDevices { get; } = [];

        public ConcurrentInsertStubDeviceRepository(Guid concurrentId, Guid userId, string pushToken)
        {
            _concurrentId = concurrentId;
            _userId = userId;
            _pushToken = pushToken;
        }

        public void SimulateConcurrentWinnerCommit()
        {
            if (_winnerCommitted)
            {
                return;
            }

            _winnerCommitted = true;
            PersistedDevices.Add(new UserDevice
            {
                Id = _concurrentId,
                UserId = _userId,
                Platform = EDevicePlatform.Android,
                PushToken = _pushToken,
                DeviceName = "Old Name",
                LastSeenAt = DateTime.UtcNow.AddSeconds(-1),
                CreatedAt = DateTime.UtcNow.AddSeconds(-1)
            });
        }

        public void CommitPending()
        {
            PersistedDevices.AddRange(PendingAddedDevices);
            PendingAddedDevices.Clear();
        }

        public UserDevice Add(UserDevice device)
        {
            PendingAddedDevices.Add(device);
            return device;
        }

        public void Detach(UserDevice device)
        {
            PendingAddedDevices.Remove(device);
        }

        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(PersistedDevices.FirstOrDefault(d => !d.IsDeleted && d.PushToken == pushToken));

        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}