using FluentAssertions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class ChatServiceTests
{
    [Fact]
    public async Task GetMessagesAsync_DoesNotMutateReadStateOrSaveChanges()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportChatAccessInfo(transportId, ETransportStatus.Accepted, passengerId, driverId, Guid.NewGuid(), true);

        var chatRepo = new StubChatMessageRepository
        {
            Messages =
            [
                new ChatMessageModel
                {
                    Id = Guid.NewGuid(),
                    TransportId = transportId,
                    SenderId = driverId,
                    SenderName = "Driver",
                    Content = "Hello",
                    CreatedAt = DateTime.UtcNow,
                    ReadAt = null,
                    IsOwnMessage = false
                }
            ]
        };
        var uow = new StubUnitOfWork(access, chatRepo);
        var service = new ChatService(uow, new StubNotificationService());

        var result = await service.GetMessagesAsync(transportId, passengerId, 50);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data.Should().HaveCount(1);
        result.Data![0].ReadAt.Should().BeNull();
        chatRepo.MarkIncomingCalls.Should().Be(0);
        uow.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task MarkMessagesAsReadAsync_MarksUnreadIncomingAndSavesOnlyWhenMarked()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportChatAccessInfo(transportId, ETransportStatus.Accepted, passengerId, driverId, Guid.NewGuid(), true);

        var chatRepo = new StubChatMessageRepository { MarkResult = 2 };
        var uow = new StubUnitOfWork(access, chatRepo);
        var service = new ChatService(uow, new StubNotificationService());

        var first = await service.MarkMessagesAsReadAsync(transportId, passengerId);

        first.Outcome.Should().Be(ServiceOutcome.Success);
        first.Data!.MarkedCount.Should().Be(2);
        chatRepo.MarkIncomingCalls.Should().Be(1);
        uow.SaveChangesCalls.Should().Be(1);

        chatRepo.MarkResult = 0;
        var second = await service.MarkMessagesAsReadAsync(transportId, passengerId);

        second.Outcome.Should().Be(ServiceOutcome.Success);
        second.Data!.MarkedCount.Should().Be(0);
        chatRepo.MarkIncomingCalls.Should().Be(2);
        uow.SaveChangesCalls.Should().Be(1);
    }

    private sealed class StubChatMessageRepository : IChatMessageRepository
    {
        public IReadOnlyList<ChatMessageModel> Messages { get; set; } = [];
        public int MarkResult { get; set; }
        public int MarkIncomingCalls { get; private set; }

        public Task<IReadOnlyList<ChatMessageModel>> GetForTransportAsync(Guid transportId, Guid viewerUserId, int limit, CancellationToken cancellationToken = default) =>
            Task.FromResult(Messages);

        public Task<ChatMessageModel?> GetDtoByIdAsync(Guid messageId, Guid viewerUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> MarkIncomingAsReadAsync(Guid transportId, Guid readerUserId, DateTime readAtUtc, CancellationToken cancellationToken = default)
        {
            MarkIncomingCalls++;
            return Task.FromResult(MarkResult);
        }

        public ChatMessage Add(ChatMessage message) => throw new NotSupportedException();
    }

    private sealed class StubUnitOfWork(TransportChatAccessInfo? access, StubChatMessageRepository chatRepo) : IUnitOfWork
    {
        public int SaveChangesCalls { get; private set; }
        public ITransportRepository Transports { get; } = new StubTransportRepository(access);
        public IChatMessageRepository ChatMessages => chatRepo;

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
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

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return Task.FromResult(1);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);
    }

    private sealed class StubTransportRepository(TransportChatAccessInfo? access) : ITransportRepository
    {
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(access);

        public Task<IReadOnlyList<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport transport) => throw new NotSupportedException();
    }

    private sealed class StubNotificationService : INotificationService
    {
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int limit = 30, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}