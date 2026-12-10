using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class TransportServiceTests
{
    [Fact]
    public async Task DeclineAsync_WhenLockedReloadShowsCancelled_ReturnsConflictWithoutTransitionOrNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.OnLockAction = t => t.Status = ETransportStatus.Cancelled;

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenLockedReloadShowsDenied_ReturnsConflictWithoutTransitionOrNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.OnLockAction = t => t.Status = ETransportStatus.Denied;

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Changed mind" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task AcceptAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task DeclineAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Too late" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenSubmittedAndLockSucceeds_TransitionsInTransactionAndNotifiesOtherParticipant()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "  Flight delayed  " },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Cancelled");
        result.Data.CancellationReason.Should().Be("Flight delayed");
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
        harness.Notifications.LastRecipientId.Should().Be(harness.DriverId);
    }

    [Fact]
    public async Task AcceptAsync_WhenAlreadyAccepted_ReturnsConflictWithAlreadyAcceptedCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_accepted");
        result.ErrorMessage.Should().Be("Transport match is already accepted.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task DeclineAsync_WhenAlreadyDeclined_ReturnsConflictWithAlreadyDeclinedCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Denied);

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_declined");
        result.ErrorMessage.Should().Be("Transport match is already declined.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenAlreadyCancelled_ReturnsConflictWithAlreadyCancelledCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Cancelled);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Retry" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_cancelled");
        result.ErrorMessage.Should().Be("Transport match is already cancelled.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    private static TestHarness CreateOfferMatchHarness(ETransportStatus initialStatus)
    {
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var transportId = Guid.NewGuid();

        var need = new TransportNeed
        {
            Id = needId,
            UserId = passengerId,
            PersonCount = 1,
            IsAd = false,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var offer = new TransportOffer
        {
            Id = offerId,
            UserId = driverId,
            AvailableSeatCount = 2,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

        var transport = new Transport
        {
            Id = transportId,
            UserId = passengerId,
            TransportNeedId = needId,
            TransportNeed = need,
            TransportOfferId = offerId,
            TransportOffer = offer,
            Status = initialStatus
        };

        var unitOfWork = new StubUnitOfWork(transport);
        var notifications = new StubNotificationService();
        var service = new TransportService(unitOfWork, notifications);
        var harness = new TestHarness(driverId, passengerId, transport, unitOfWork, notifications, service);
        unitOfWork.TransportRepo.OnLock = t => harness.OnLockAction?.Invoke(t);
        return harness;
    }

    private sealed class TestHarness(
        Guid driverId,
        Guid passengerId,
        Transport transport,
        StubUnitOfWork unitOfWork,
        StubNotificationService notifications,
        TransportService service)
    {
        public Guid DriverId { get; } = driverId;
        public Guid PassengerId { get; } = passengerId;
        public Transport Transport { get; } = transport;
        public StubUnitOfWork UnitOfWork { get; } = unitOfWork;
        public StubNotificationService Notifications { get; } = notifications;
        public TransportService Service { get; } = service;
        public Action<Transport>? OnLockAction { get; set; }
    }

    private sealed class StubUnitOfWork(Transport transport) : IUnitOfWork
    {
        public int TransactionCount { get; private set; }
        public StubTransportRepository TransportRepo { get; } = new(transport);

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }
    }

    private sealed class StubTransportRepository(Transport transport) : ITransportRepository
    {
        public int LockCalls { get; private set; }
        public int TransitionCalls { get; private set; }
        public bool RejectTransition { get; set; }
        public Action<Transport>? OnLock { get; set; }

        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transport?>(id == transport.Id ? transport : null);

        public Task LockParentListingForDecisionAsync(Transport target, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(target);
            return Task.CompletedTask;
        }

        public Task<bool> TryTransitionDecisionStatusAsync(
            Transport target,
            ETransportStatus expectedStatus,
            ETransportStatus newStatus,
            string? cancellationReason = null,
            CancellationToken cancellationToken = default)
        {
            TransitionCalls++;
            if (RejectTransition || target.IsDeleted || target.Status != expectedStatus)
            {
                return Task.FromResult(false);
            }

            target.Status = newStatus;
            if (newStatus == ETransportStatus.Cancelled)
            {
                target.CancellationReason = cancellationReason;
            }

            return Task.FromResult(true);
        }

        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default)
        {
            if (id != transport.Id)
            {
                return Task.FromResult<TransportMatchModel?>(null);
            }

            return Task.FromResult<TransportMatchModel?>(new TransportMatchModel
            {
                Id = transport.Id,
                TransportNeedId = transport.TransportNeedId,
                TransportOfferId = transport.TransportOfferId,
                SubmitterUserId = transport.UserId,
                Status = transport.Status.ToString(),
                CancellationReason = transport.CancellationReason
            });
        }

        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ScheduleItemModel>> GetScheduleAsync(Guid userId, int limit, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, string cancellationReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport entity) => throw new NotSupportedException();
    }

    private sealed class StubNotificationService : INotificationService
    {
        public int SentCalls { get; private set; }
        public Guid? LastRecipientId { get; private set; }

        public Task NotifyAsync(
            Guid recipientUserId,
            ENotificationType type,
            string title,
            string body,
            string? linkUrl = null,
            Guid? relatedTransportId = null,
            CancellationToken cancellationToken = default)
        {
            SentCalls++;
            LastRecipientId = recipientUserId;
            return Task.CompletedTask;
        }

        public Task<RideShare.Application.DTOs.Notification.NotificationsResponse> GetForUserAsync(Guid userId, int limit = 30, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<RideShare.Application.DTOs.Notification.NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, RideShare.Application.DTOs.Notification.UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}