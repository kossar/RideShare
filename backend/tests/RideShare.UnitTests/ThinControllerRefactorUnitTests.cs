using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class ThinControllerRefactorUnitTests
{
    [Fact]
    public void FrontendUrlProvider_ResolvesBaseUrlAndEscapesQueryParams()
    {
        var configured = new FrontendUrlProvider(Options.Create(new FrontendOptions
        {
            BaseUrl = "https://app.rideshare.ee///"
        }));
        configured.BaseUrl.Should().Be("https://app.rideshare.ee");
        configured.BuildUrl("/identity/confirm-email", ("email", "a+b@test.ee"), ("token", "abc/def="))
            .Should().Be("https://app.rideshare.ee/identity/confirm-email?email=a%2Bb%40test.ee&token=abc%2Fdef%3D");
        configured.BuildUrl("transportoffers/123").Should().Be("https://app.rideshare.ee/transportoffers/123");

        var invalidFallback = new FrontendUrlProvider(Options.Create(new FrontendOptions
        {
            BaseUrl = "javascript:alert(1)"
        }));
        invalidFallback.BaseUrl.Should().Be(FrontendOptions.DefaultBaseUrl);

        var emptyFallback = new FrontendUrlProvider(Options.Create(new FrontendOptions { BaseUrl = "   " }));
        emptyFallback.BaseUrl.Should().Be(FrontendOptions.DefaultBaseUrl);
    }

    [Fact]
    public void IdempotencyHeaders_TryExtractKey_ValidatesAbsentEmptyTooLongAndDuplicate()
    {
        var emptyHeaders = new HeaderDictionary();
        IdempotencyHeaders.TryExtractKey(emptyHeaders, out var absentKey, out var absentError).Should().BeTrue();
        absentKey.Should().BeNull();
        absentError.Should().BeNull();

        var validHeaders = new HeaderDictionary { [IdempotencyHeaders.Key] = "  key-123  " };
        IdempotencyHeaders.TryExtractKey(validHeaders, out var trimmedKey, out var validError).Should().BeTrue();
        trimmedKey.Should().Be("key-123");
        validError.Should().BeNull();

        var blankHeaders = new HeaderDictionary { [IdempotencyHeaders.Key] = "   " };
        IdempotencyHeaders.TryExtractKey(blankHeaders, out _, out var blankError).Should().BeFalse();
        blankError.Should().Be("Idempotency-Key header cannot be empty.");

        var overlongHeaders = new HeaderDictionary { [IdempotencyHeaders.Key] = new string('x', IdempotencyHeaders.MaxKeyLength + 1) };
        IdempotencyHeaders.TryExtractKey(overlongHeaders, out _, out var overlongError).Should().BeFalse();
        overlongError.Should().Contain("cannot exceed");

        var duplicateHeaders = new HeaderDictionary
        {
            [IdempotencyHeaders.Key] = new Microsoft.Extensions.Primitives.StringValues(["k1", "k2"])
        };
        IdempotencyHeaders.TryExtractKey(duplicateHeaders, out _, out var dupError).Should().BeFalse();
        dupError.Should().Be("Multiple Idempotency-Key headers are not supported.");
    }

    [Fact]
    public void QueryValidators_ValidateEnumsAndRequiredParameters()
    {
        var reportsValidator = new GetReportsQueryValidator();
        reportsValidator.Validate(new GetReportsQuery { Status = "Open", Category = "Harassment" }).IsValid.Should().BeTrue();
        reportsValidator.Validate(new GetReportsQuery { Status = "Invalid" }).Errors.Should().Contain(e => e.PropertyName == "status");
        reportsValidator.Validate(new GetReportsQuery { Category = "Invalid" }).Errors.Should().Contain(e => e.PropertyName == "category");

        var myAdsValidator = new MyAdsQueryParamsValidator();
        myAdsValidator.Validate(new MyAdsQueryParams { Status = "active" }).IsValid.Should().BeTrue();
        myAdsValidator.Validate(new MyAdsQueryParams { Status = "bogus" }).Errors.Should().Contain(e => e.PropertyName == "status");

        var suggestionsValidator = new TransportSuggestionsQueryValidator();
        suggestionsValidator.Validate(new TransportSuggestionsQuery { AdType = "Need", AdId = Guid.NewGuid() }).IsValid.Should().BeTrue();
        suggestionsValidator.Validate(new TransportSuggestionsQuery { AdType = "Any", AdId = Guid.NewGuid() }).Errors.Should().Contain(e => e.PropertyName == "adType");
        suggestionsValidator.Validate(new TransportSuggestionsQuery { AdType = "Offer", AdId = Guid.Empty }).Errors.Should().Contain(e => e.PropertyName == "adId");

        var matchFilterValidator = new TransportMatchFilterQueryValidator();
        matchFilterValidator.Validate(new TransportMatchFilterQuery { Status = "Accepted" }).IsValid.Should().BeTrue();
        matchFilterValidator.Validate(new TransportMatchFilterQuery { Status = "10" }).Errors.Should().Contain(e => e.PropertyName == "status");

        var scheduleValidator = new ScheduleQueryParamsValidator();
        scheduleValidator.Validate(new ScheduleQueryParams { Timeframe = "upcoming", Role = "Driver", Status = "CancelledOrDenied" }).IsValid.Should().BeTrue();
        scheduleValidator.Validate(new ScheduleQueryParams { Timeframe = "later" }).Errors.Should().Contain(e => e.PropertyName == "timeframe");
        scheduleValidator.Validate(new ScheduleQueryParams { Role = "Pilot" }).Errors.Should().Contain(e => e.PropertyName == "role");
        scheduleValidator.Validate(new ScheduleQueryParams { Status = "Bogus" }).Errors.Should().Contain(e => e.PropertyName == "status");

        var countValidator = new ScheduleNeedsActionCountQueryValidator();
        countValidator.Validate(new ScheduleNeedsActionCountQuery { Role = "Passenger" }).IsValid.Should().BeTrue();
        countValidator.Validate(new ScheduleNeedsActionCountQuery { Role = "Bogus" }).Errors.Should().Contain(e => e.PropertyName == "role");

        var deviceTokenValidator = new UnregisterDeviceByTokenQueryValidator();
        deviceTokenValidator.Validate(new UnregisterDeviceByTokenQuery { PushToken = "fcm-token-1" }).IsValid.Should().BeTrue();
        deviceTokenValidator.Validate(new UnregisterDeviceByTokenQuery { PushToken = "  " }).Errors.Should().Contain(e => e.PropertyName == "pushToken");
    }

    [Fact]
    public async Task ChatService_AuthorizeRideChannelAsync_EnforcesValidationExistenceAndParticipation()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var bystanderId = Guid.NewGuid();

        var accessRepo = new StubChatAccessTransportRepository(
            new TransportChatAccessInfo(transportId, ETransportStatus.Submitted, passengerId, driverId, Guid.NewGuid(), true));
        var uow = new StubChatUnitOfWork(accessRepo);
        var service = new ChatService(uow, new StubNotificationService());

        var emptyResult = await service.AuthorizeRideChannelAsync(Guid.Empty, passengerId);
        emptyResult.Outcome.Should().Be(ServiceOutcome.BadRequest);

        var notFoundResult = await service.AuthorizeRideChannelAsync(Guid.NewGuid(), passengerId);
        notFoundResult.Outcome.Should().Be(ServiceOutcome.NotFound);

        var forbiddenResult = await service.AuthorizeRideChannelAsync(transportId, bystanderId);
        forbiddenResult.Outcome.Should().Be(ServiceOutcome.Forbidden);

        var passengerResult = await service.AuthorizeRideChannelAsync(transportId, passengerId);
        passengerResult.Outcome.Should().Be(ServiceOutcome.Success);

        var driverResult = await service.AuthorizeRideChannelAsync(transportId, driverId);
        driverResult.Outcome.Should().Be(ServiceOutcome.Success);
    }

    [Fact]
    public async Task ModerationService_LockUserAndClearCooldown_RejectSelfLockAndReturnMappedModel()
    {
        var adminId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var callOrder = new List<string>();
        var gateway = new FakeIdentityAdminGateway(new AdminUserModel
        {
            Id = targetId,
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            NoShowCooldownUntilUtc = DateTime.UtcNow.AddDays(2)
        }, callOrder);
        var uow = new StubModerationUnitOfWork(callOrder);
        var lifecycle = new MatchLifecycleService(uow, new StubNotificationService());
        var service = new ModerationService(uow, lifecycle, identityAdminGateway: gateway);

        var selfLock = await service.LockUserAsync(adminId, adminId);
        selfLock.Outcome.Should().Be(ServiceOutcome.BadRequest);
        selfLock.ErrorMessage.Should().Be("You cannot lock your own account.");

        var clearResult = await service.ClearNoShowCooldownAsync(targetId, adminId);
        clearResult.Outcome.Should().Be(ServiceOutcome.Success);
        clearResult.Data.Should().NotBeNull();
        clearResult.Data!.Id.Should().Be(targetId);
        clearResult.Data.Email.Should().Be("mari@rideshare.ee");
        clearResult.Data.FirstName.Should().Be("Mari");
        clearResult.Data.NoShowCooldownUntilUtc.Should().BeNull();
        uow.UserRepo.LastClearedUserId.Should().Be(targetId);
        uow.TransactionCount.Should().Be(1);
        uow.UserRepo.LockedUserIds.Should().ContainSingle().Which.Should().Be(targetId);
        uow.CallOrder.Should().ContainInOrder("tx-begin", "lock-user", "get-admin-user", "set-cooldown", "tx-end");
    }

    private sealed class FakeIdentityAdminGateway(AdminUserModel model, List<string>? callOrder = null) : IIdentityAdminGateway
    {
        public Task<ServiceResult<AdminUserModel>> LockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(model));

        public Task<ServiceResult<AdminUserModel>> UnlockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(model));

        public Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(Guid targetUserId, CancellationToken cancellationToken = default)
        {
            callOrder?.Add("get-admin-user");
            return Task.FromResult(targetUserId == model.Id
                ? ServiceResult.Ok(model)
                : ServiceResult.NotFound<AdminUserModel>("User not found."));
        }
    }

    private sealed class StubChatAccessTransportRepository(TransportChatAccessInfo accessInfo) : ITransportRepository
    {
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == accessInfo.Id ? accessInfo : null);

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
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<bool> TryRestoreCompletedFromNoShowAsync(Transport transport, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid accusedUserId, DateTime windowStartUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }

        public Transport Add(Transport transport)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubChatUnitOfWork(ITransportRepository transports) : IUnitOfWork
    {
        public ITransportRepository Transports { get; } = transports;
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
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class StubModerationUnitOfWork(List<string>? callOrder = null) : IUnitOfWork
    {
        public List<string> CallOrder { get; } = callOrder ?? [];
        public int TransactionCount { get; private set; }
        public RecordingUserRepository UserRepo { get; } = new(callOrder);
        public IUserRepository Users => UserRepo;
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
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public async Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull
        {
            TransactionCount++;
            CallOrder.Add("tx-begin");
            var result = await action(cancellationToken);
            CallOrder.Add("tx-end");
            return result;
        }
    }

    private sealed class RecordingUserRepository(List<string>? callOrder = null) : IUserRepository
    {
        public Guid? LastClearedUserId { get; private set; }
        public List<Guid> LockedUserIds { get; } = [];
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<DateTime?>(null);

        public Task SetNoShowCooldownUntilAsync(Guid userId, DateTime? cooldownUntilUtc, CancellationToken cancellationToken = default)
        {
            callOrder?.Add("set-cooldown");
            LastClearedUserId = userId;
            return Task.CompletedTask;
        }

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            callOrder?.Add("lock-user");
            LockedUserIds.AddRange(userIds);
            return Task.CompletedTask;
        }
    }

    private sealed class StubNotificationService : INotificationService
    {
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}