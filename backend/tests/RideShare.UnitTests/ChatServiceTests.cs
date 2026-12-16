using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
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
        result.Data.Should().NotBeNull();
        result.Data!.Items.Should().HaveCount(1);
        result.Data.Items[0].ReadAt.Should().BeNull();
        chatRepo.MarkIncomingCalls.Should().Be(0);
        uow.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task GetMessagesAsync_RejectsConflictingEmptyOrUnknownCursors()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportChatAccessInfo(transportId, ETransportStatus.Accepted, passengerId, driverId, Guid.NewGuid(), true);

        var chatRepo = new StubChatMessageRepository { ReturnNullOnCursorLookup = true };
        var uow = new StubUnitOfWork(access, chatRepo);
        var service = new ChatService(uow, new StubNotificationService());

        var bothResult = await service.GetMessagesAsync(transportId, passengerId, 50, Guid.NewGuid(), Guid.NewGuid());
        bothResult.Outcome.Should().Be(ServiceOutcome.BadRequest);

        var emptyBeforeResult = await service.GetMessagesAsync(transportId, passengerId, 50, before: Guid.Empty);
        emptyBeforeResult.Outcome.Should().Be(ServiceOutcome.BadRequest);

        var emptyAfterResult = await service.GetMessagesAsync(transportId, passengerId, 50, after: Guid.Empty);
        emptyAfterResult.Outcome.Should().Be(ServiceOutcome.BadRequest);

        var missingCursorResult = await service.GetMessagesAsync(transportId, passengerId, 50, before: Guid.NewGuid());
        missingCursorResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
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

    [Fact]
    public async Task SendMessageAsync_WhenNotificationOrRealtimeThrows_StillCommitsAndReturnsSuccess()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportChatAccessInfo(transportId, ETransportStatus.Accepted, passengerId, driverId, Guid.NewGuid(), true);

        var chatRepo = new StubChatMessageRepository();
        var uow = new StubUnitOfWork(access, chatRepo);
        var notifier = new StubNotificationService { ThrowOnNotify = true };
        var realtime = new ThrowingRealtimeNotifier();
        var service = new ChatService(uow, notifier, realtime);

        var result = await service.SendMessageAsync(
            transportId,
            new SendChatMessageRequest { Content = "Hello, on my way!" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data.Should().NotBeNull();
        result.Data!.Content.Should().Be("Hello, on my way!");
        chatRepo.AddedMessages.Should().ContainSingle();
        uow.SaveChangesCalls.Should().Be(1);
        uow.ClearChangeTrackerCalls.Should().Be(1);
    }

    [Fact]
    public async Task SendMessageAsync_SetsOpenChatDeepLinkOnNotification()
    {
        var transportId = Guid.NewGuid();
        var adId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportChatAccessInfo(transportId, ETransportStatus.Accepted, passengerId, driverId, adId, IsNeedAd: false);

        var chatRepo = new StubChatMessageRepository();
        var uow = new StubUnitOfWork(access, chatRepo);
        var notifier = new StubNotificationService();
        var service = new ChatService(uow, notifier);

        var result = await service.SendMessageAsync(
            transportId,
            new SendChatMessageRequest { Content = "See you at 8" },
            driverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        notifier.TemplatedCalls.Should().ContainSingle();
        notifier.TemplatedCalls[0].RecipientUserId.Should().Be(passengerId);
        notifier.TemplatedCalls[0].LinkUrl.Should().Be($"/transportoffers/{adId}?openChat={transportId}");
        notifier.TemplatedCalls[0].RelatedTransportId.Should().Be(transportId);
    }

    [Fact]
    public async Task BroadcastToOfferAsync_FansOutToNonBlockedAcceptedPassengersAndSkipsBlocked()
    {
        var offerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var pBlocked = Guid.NewGuid();
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();
        var tBlocked = Guid.NewGuid();

        var chatRepo = new StubChatMessageRepository();
        var uow = new StubUnitOfWork(null, chatRepo);
        uow.TransportRepo.OfferBroadcastInfo = new OfferBroadcastInfo(offerId, driverId);
        uow.TransportRepo.OfferAcceptedTargets =
        [
            new OfferAcceptedMatchBroadcastTarget(t1, p1, offerId, IsNeedAd: false),
            new OfferAcceptedMatchBroadcastTarget(tBlocked, pBlocked, offerId, IsNeedAd: false),
            new OfferAcceptedMatchBroadcastTarget(t2, p2, offerId, IsNeedAd: false),
        ];
        uow.UserBlockRepo.BlockedPairs.Add((pBlocked, driverId));
        var notifier = new StubNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new ChatService(uow, notifier, realtime);

        var result = await service.BroadcastToOfferAsync(
            offerId,
            new SendChatMessageRequest { Content = "  Parked by main entrance!  " },
            driverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.OfferId.Should().Be(offerId);
        result.Data.DeliveredCount.Should().Be(2);
        result.Data.SkippedBlockedCount.Should().Be(1);
        result.Data.Messages.Select(m => m.TransportId).Should().Equal(t1, t2);
        chatRepo.AddedMessages.Should().HaveCount(2);
        uow.SaveChangesCalls.Should().Be(1);

        realtime.Broadcasts.Should().HaveCount(2);
        realtime.Broadcasts.Select(b => b.TransportId).Should().Equal(t1, t2);
        realtime.Broadcasts.Should().OnlyContain(b => !b.Message.IsOwnMessage);

        notifier.TemplatedCalls.Should().HaveCount(2);
        notifier.TemplatedCalls[0].RecipientUserId.Should().Be(p1);
        notifier.TemplatedCalls[0].LinkUrl.Should().Be($"/transportoffers/{offerId}?openChat={t1}");
        notifier.TemplatedCalls[1].RecipientUserId.Should().Be(p2);
        notifier.TemplatedCalls[1].LinkUrl.Should().Be($"/transportoffers/{offerId}?openChat={t2}");
        uow.UserBlockRepo.BatchLookupCalls.Should().Be(1);
        uow.UserBlockRepo.IsBlockedCalls.Should().Be(0);
    }

    [Fact]
    public async Task BroadcastToOfferAsync_EnforcesOwnershipConflictAndAllBlockedForbidden()
    {
        var offerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();

        var chatRepo = new StubChatMessageRepository();
        var uow = new StubUnitOfWork(null, chatRepo);
        var service = new ChatService(uow, new StubNotificationService());

        // Missing offer -> 404
        (await service.BroadcastToOfferAsync(offerId, new SendChatMessageRequest { Content = "Hi" }, driverId))
            .Outcome.Should().Be(ServiceOutcome.NotFound);

        // Non-owner -> 403
        uow.TransportRepo.OfferBroadcastInfo = new OfferBroadcastInfo(offerId, driverId);
        (await service.BroadcastToOfferAsync(offerId, new SendChatMessageRequest { Content = "Hi" }, strangerId))
            .Outcome.Should().Be(ServiceOutcome.Forbidden);

        // Empty content -> 400
        (await service.BroadcastToOfferAsync(offerId, new SendChatMessageRequest { Content = "   " }, driverId))
            .Outcome.Should().Be(ServiceOutcome.BadRequest);

        // No accepted passengers -> 409
        (await service.BroadcastToOfferAsync(offerId, new SendChatMessageRequest { Content = "Hi" }, driverId))
            .Outcome.Should().Be(ServiceOutcome.Conflict);

        // All accepted passengers blocked -> 403
        uow.TransportRepo.OfferAcceptedTargets =
        [
            new OfferAcceptedMatchBroadcastTarget(Guid.NewGuid(), passengerId, offerId, IsNeedAd: false)
        ];
        uow.UserBlockRepo.BlockedPairs.Add((passengerId, driverId));
        (await service.BroadcastToOfferAsync(offerId, new SendChatMessageRequest { Content = "Hi" }, driverId))
            .Outcome.Should().Be(ServiceOutcome.Forbidden);
    }

    private sealed class StubChatMessageRepository : IChatMessageRepository
    {
        public IReadOnlyList<ChatMessageModel> Messages { get; set; } = [];
        public List<ChatMessage> AddedMessages { get; } = [];
        public bool ReturnNullOnCursorLookup { get; set; }
        public int MarkResult { get; set; }
        public int MarkIncomingCalls { get; private set; }

        public Task<ChatMessagesResponse?> GetForTransportAsync(Guid transportId, Guid viewerUserId, int limit, Guid? before = null, Guid? after = null, CancellationToken cancellationToken = default)
        {
            if (ReturnNullOnCursorLookup && (before.HasValue || after.HasValue))
            {
                return Task.FromResult<ChatMessagesResponse?>(null);
            }

            return Task.FromResult<ChatMessagesResponse?>(new ChatMessagesResponse { Items = Messages });
        }

        public Task<ChatMessageModel?> GetDtoByIdAsync(Guid messageId, Guid viewerUserId, CancellationToken cancellationToken = default)
        {
            var added = AddedMessages.FirstOrDefault(m => m.Id == messageId);
            if (added == null)
            {
                return Task.FromResult<ChatMessageModel?>(null);
            }

            return Task.FromResult<ChatMessageModel?>(new ChatMessageModel
            {
                Id = added.Id,
                TransportId = added.TransportId,
                SenderId = added.SenderId,
                SenderName = "Passenger",
                Content = added.Content,
                CreatedAt = DateTime.UtcNow,
                IsOwnMessage = added.SenderId == viewerUserId
            });
        }

        public Task<IReadOnlyList<ChatMessageModel>> GetDtosByIdsAsync(IReadOnlyCollection<Guid> messageIds, Guid viewerUserId, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ChatMessageModel> result = AddedMessages
                .Where(m => messageIds.Contains(m.Id))
                .Select(added => new ChatMessageModel
                {
                    Id = added.Id,
                    TransportId = added.TransportId,
                    SenderId = added.SenderId,
                    SenderName = "Driver",
                    Content = added.Content,
                    CreatedAt = DateTime.UtcNow,
                    IsOwnMessage = added.SenderId == viewerUserId
                })
                .ToList();
            return Task.FromResult(result);
        }

        public Task<int> MarkIncomingAsReadAsync(Guid transportId, Guid readerUserId, DateTime readAtUtc, CancellationToken cancellationToken = default)
        {
            MarkIncomingCalls++;
            return Task.FromResult(MarkResult);
        }

        public ChatMessage Add(ChatMessage message)
        {
            if (message.Id == Guid.Empty)
            {
                message.Id = Guid.NewGuid();
            }

            AddedMessages.Add(message);
            return message;
        }
    }

    private sealed class StubUnitOfWork(TransportChatAccessInfo? access, StubChatMessageRepository chatRepo) : IUnitOfWork
    {
        public int SaveChangesCalls { get; private set; }
        public int ClearChangeTrackerCalls { get; private set; }
        public StubTransportRepository TransportRepo { get; } = new(access);
        public StubUserBlockRepository UserBlockRepo { get; } = new();
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => chatRepo;

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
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

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return Task.FromResult(1);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubTransportRepository(TransportChatAccessInfo? access) : ITransportRepository
    {
        public OfferBroadcastInfo? OfferBroadcastInfo { get; set; }
        public IReadOnlyList<OfferAcceptedMatchBroadcastTarget> OfferAcceptedTargets { get; set; } = [];
        public ConversationsResponse Conversations { get; set; } = new();

        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(access);

        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(Conversations);

        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OfferBroadcastInfo?.OfferId == offerId ? OfferBroadcastInfo : null);

        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(OfferAcceptedTargets);

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport transport) => throw new NotSupportedException();

        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        public HashSet<(Guid Blocker, Guid Blocked)> BlockedPairs { get; } = [];
        public int IsBlockedCalls { get; private set; }
        public int BatchLookupCalls { get; private set; }

        public Task<bool> IsBlockedAsync(Guid blockerUserId, Guid blockedUserId, CancellationToken cancellationToken = default)
        {
            IsBlockedCalls++;
            return Task.FromResult(BlockedPairs.Contains((blockerUserId, blockedUserId)));
        }

        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(
            Guid actingUserId,
            IReadOnlyCollection<Guid> candidateUserIds,
            CancellationToken cancellationToken = default)
        {
            BatchLookupCalls++;
            IReadOnlySet<Guid> blocked = candidateUserIds
                .Where(candidateId =>
                    BlockedPairs.Contains((actingUserId, candidateId))
                    || BlockedPairs.Contains((candidateId, actingUserId)))
                .ToHashSet();
            return Task.FromResult(blocked);
        }

        public Task<PagedResult<RideShare.Application.DTOs.Identity.BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RideShare.Application.DTOs.Identity.BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public UserBlock Add(UserBlock block) => throw new NotSupportedException();
        public void Remove(UserBlock block) => throw new NotSupportedException();
    }

    private sealed class ThrowingRealtimeNotifier : IRealtimeNotifier
    {
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public List<(Guid TransportId, ChatMessageModel Message)> Broadcasts { get; } = [];

        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default)
        {
            Broadcasts.Add((transportId, message));
            return Task.CompletedTask;
        }

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubNotificationService : INotificationService
    {
        public bool ThrowOnNotify { get; set; }
        public List<(Guid RecipientUserId, ENotificationType Type, string? LinkUrl, Guid? RelatedTransportId)> TemplatedCalls { get; } = [];

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            ThrowOnNotify ? throw new InvalidOperationException("Simulated notification DB failure.") : Task.CompletedTask;
        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate template, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            if (ThrowOnNotify)
            {
                throw new InvalidOperationException("Simulated notification DB failure.");
            }

            TemplatedCalls.Add((recipientUserId, type, linkUrl, relatedTransportId));
            return Task.CompletedTask;
        }
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}