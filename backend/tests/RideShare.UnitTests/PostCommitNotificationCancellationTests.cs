using FluentAssertions;
using Microsoft.Extensions.Logging;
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
using Xunit;

namespace RideShare.UnitTests;

public class PostCommitNotificationCancellationTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task TransportNeedService_UpdateAsync_CompletesPostCommitNotifications_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var need = CreateNeed(ownerId);
        var match = CreateActiveMatch(need.Id, Guid.NewGuid(), isNeedAd: true, ownerId, counterpartId);

        var harness = CreateHarness(need: need, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var request = new UpdateTransportNeedRequest
        {
            StartLocationId = need.StartLocationId,
            DestinationLocationId = need.DestinationLocationId,
            PersonCount = need.PersonCount,
            Price = need.Price + 5m,
            StartAt = need.StartAt.AddHours(1),
            Description = "Updated"
        };

        var result = await harness.NeedService.UpdateAsync(need.Id, request, ownerId, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.NotificationService.ManyCalls.Should().ContainSingle(c =>
            c.Type == ENotificationType.RideUpdated
            && c.CancellationToken == CancellationToken.None
            && c.Recipients.Count == 1
            && c.Recipients[0].RecipientUserId == counterpartId);
    }

    [Fact]
    public async Task TransportNeedService_DeleteAsync_CompletesNotificationsAndMatchStatusChanged_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var need = CreateNeed(ownerId);
        var match = CreateActiveMatch(need.Id, Guid.NewGuid(), isNeedAd: true, ownerId, counterpartId);

        var harness = CreateHarness(need: need, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.NeedService.DeleteAsync(need.Id, ownerId, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Fact]
    public async Task TransportNeedService_DeleteScheduleAsync_CompletesNotificationsAndMatchStatusChanged_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var need = CreateNeed(ownerId, scheduleId: scheduleId);
        var match = CreateActiveMatch(need.Id, Guid.NewGuid(), isNeedAd: true, ownerId, counterpartId);

        var harness = CreateHarness(need: need, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var deleted = await harness.NeedService.DeleteScheduleAsync(scheduleId, ownerId, cts.Token);

        deleted.IsSuccess.Should().BeTrue();
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Fact]
    public async Task TransportOfferService_UpdateAsync_CompletesPostCommitNotifications_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var offer = CreateOffer(ownerId);
        var match = CreateActiveMatch(Guid.NewGuid(), offer.Id, isNeedAd: false, counterpartId, ownerId);

        var harness = CreateHarness(offer: offer, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var request = new UpdateTransportOfferRequest
        {
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            AvailableSeatCount = offer.AvailableSeatCount,
            Price = offer.Price + 3m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = offer.StartAt.AddHours(1),
            Description = "Updated offer"
        };

        var result = await harness.OfferService.UpdateAsync(offer.Id, request, ownerId, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.NotificationService.ManyCalls.Should().ContainSingle(c =>
            c.Type == ENotificationType.RideUpdated
            && c.CancellationToken == CancellationToken.None
            && c.Recipients.Count == 1
            && c.Recipients[0].RecipientUserId == counterpartId);
    }

    [Fact]
    public async Task TransportOfferService_DeleteAsync_CompletesNotificationsAndMatchStatusChanged_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var offer = CreateOffer(ownerId);
        var match = CreateActiveMatch(Guid.NewGuid(), offer.Id, isNeedAd: false, counterpartId, ownerId);

        var harness = CreateHarness(offer: offer, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.OfferService.DeleteAsync(offer.Id, ownerId, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Fact]
    public async Task TransportOfferService_DeleteScheduleAsync_CompletesNotificationsAndMatchStatusChanged_WhenCallerCancelsAfterCommit()
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var offer = CreateOffer(ownerId, scheduleId: scheduleId);
        var match = CreateActiveMatch(Guid.NewGuid(), offer.Id, isNeedAd: false, counterpartId, ownerId);

        var harness = CreateHarness(offer: offer, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var deleted = await harness.OfferService.DeleteScheduleAsync(scheduleId, ownerId, cts.Token);

        deleted.IsSuccess.Should().BeTrue();
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Theory]
    [InlineData("OfferSingle")]
    [InlineData("OfferSchedule")]
    [InlineData("NeedSingle")]
    [InlineData("NeedSchedule")]
    public async Task DeletePaths_WhenRollingLateCancellationThresholdReached_CompletesCooldownWarningAfterCommitCancellation(string scenario)
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var scheduleId = Guid.NewGuid();
        var startAt = FixedNow.AddHours(6);

        var offer = scenario.StartsWith("Offer", StringComparison.Ordinal)
            ? CreateOffer(ownerId, scheduleId: scenario == "OfferSchedule" ? scheduleId : null, startAt: startAt)
            : null;
        var need = scenario.StartsWith("Need", StringComparison.Ordinal)
            ? CreateNeed(ownerId, scheduleId: scenario == "NeedSchedule" ? scheduleId : null, startAt: startAt)
            : null;

        var match = CreateActiveMatch(
            need?.Id ?? Guid.NewGuid(),
            offer?.Id ?? Guid.NewGuid(),
            isNeedAd: need != null,
            passengerId: need != null ? ownerId : counterpartId,
            driverId: offer != null ? ownerId : counterpartId,
            status: ETransportStatus.Accepted,
            startAt: startAt);

        var harness = CreateHarness(
            need: need,
            offer: offer,
            activeMatches: [match],
            lateCancellationCountInWindow: NoShowPolicyHelper.LateCancellationCooldownThreshold);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = scenario switch
        {
            "OfferSingle" => await harness.OfferService.DeleteAsync(offer!.Id, ownerId, cts.Token),
            "OfferSchedule" => await harness.OfferService.DeleteScheduleAsync(scheduleId, ownerId, cts.Token),
            "NeedSingle" => await harness.NeedService.DeleteAsync(need!.Id, ownerId, cts.Token),
            "NeedSchedule" => await harness.NeedService.DeleteScheduleAsync(scheduleId, ownerId, cts.Token),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserRepo.Cooldowns.Should().ContainKey(ownerId)
            .WhoseValue.Should().Be(FixedNow + NoShowPolicyHelper.CooldownDuration);
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
        harness.NotificationService.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == ownerId
            && c.Type == ENotificationType.RideUpdated
            && c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning
            && c.LinkUrl == "/profile"
            && c.RelatedTransportId == match.TransportId
            && c.CancellationToken == CancellationToken.None);
    }

    [Theory]
    [InlineData("Need")]
    [InlineData("Offer")]
    public async Task ModerationService_HideAdAsync_CompletesNotificationsAndMatchStatusChanged_WhenCallerCancelsAfterCommit(string adType)
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var need = adType == "Need" ? CreateNeed(ownerId) : null;
        var offer = adType == "Offer" ? CreateOffer(ownerId) : null;
        var adId = need?.Id ?? offer!.Id;
        var match = adType == "Need"
            ? CreateActiveMatch(adId, Guid.NewGuid(), isNeedAd: true, ownerId, counterpartId)
            : CreateActiveMatch(Guid.NewGuid(), adId, isNeedAd: false, counterpartId, ownerId);

        var harness = CreateHarness(need: need, offer: offer, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.ModerationService.HideAdAsync(adType, adId, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Theory]
    [InlineData("Need")]
    [InlineData("Offer")]
    public async Task ModerationService_HideAdAsync_ReturnsNotFound_ForNonAdCounterRecord(string adType)
    {
        var ownerId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var need = adType == "Need" ? CreateNeed(ownerId) : null;
        if (need != null)
        {
            need.IsAd = false;
        }

        var offer = adType == "Offer" ? CreateOffer(ownerId) : null;
        if (offer != null)
        {
            offer.IsAd = false;
        }

        var entityId = need?.Id ?? offer!.Id;
        var match = adType == "Need"
            ? CreateActiveMatch(entityId, Guid.NewGuid(), isNeedAd: false, ownerId, counterpartId)
            : CreateActiveMatch(Guid.NewGuid(), entityId, isNeedAd: true, counterpartId, ownerId);

        var harness = CreateHarness(need: need, offer: offer, activeMatches: [match]);

        var result = await harness.ModerationService.HideAdAsync(adType, entityId);

        result.Outcome.Should().Be(ServiceOutcome.NotFound);
        (need?.IsDeleted ?? offer!.IsDeleted).Should().BeFalse();
        harness.NotificationService.ManyCalls.Should().BeEmpty();
        harness.NotificationService.TemplatedCalls.Should().BeEmpty();
        harness.RealtimeNotifier.StatusEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_CompletesSessionRevocationNotificationsAndBroadcasts_WhenCallerCancelsAfterCommit()
    {
        var adminUserId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var offer = CreateOffer(targetUserId);
        var match = CreateActiveMatch(Guid.NewGuid(), offer.Id, isNeedAd: false, counterpartId, targetUserId);

        var harness = CreateHarness(offer: offer, activeMatches: [match]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.ModerationService.LockUserAsync(
            targetUserId,
            adminUserId,
            cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.SessionRevoker.DisconnectUserCalls.Should().ContainSingle(c =>
            c.UserId == targetUserId && c.CancellationToken == CancellationToken.None);
        AssertCascadeCancellationDispatched(harness, match.TransportId, counterpartId);
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_LogsPostCommitErrorsWithoutFailingMutation_WhenCallerCancelsAfterCommit()
    {
        var adminUserId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var counterpartId = Guid.NewGuid();
        var offer = CreateOffer(targetUserId);
        var match = CreateActiveMatch(Guid.NewGuid(), offer.Id, isNeedAd: false, counterpartId, targetUserId);

        var harness = CreateHarness(offer: offer, activeMatches: [match]);
        harness.SessionRevoker.ThrowOnDisconnectUser = true;
        harness.NotificationService.ThrowOnNotifyMany = true;
        harness.RealtimeNotifier.ThrowOnMatchStatusChanged = true;

        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.ModerationService.LockUserAsync(
            targetUserId,
            adminUserId,
            cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.SessionRevoker.DisconnectUserCalls.Should().ContainSingle(c => c.CancellationToken == CancellationToken.None);
        harness.NotificationService.AttemptedCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.RealtimeNotifier.AttemptedCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);
        harness.ModerationLogger.WarningMessages.Should().ContainSingle(m => m.Contains(targetUserId.ToString()));
        harness.LifecycleLogger.WarningMessages.Should().HaveCount(2);
    }

    private static void AssertCascadeCancellationDispatched(TestHarness harness, Guid transportId, Guid counterpartId)
    {
        harness.NotificationService.ManyCalls.Should().ContainSingle(c =>
            c.Type == ENotificationType.MatchCancelled
            && c.CancellationToken == CancellationToken.None
            && c.Recipients.Count == 1
            && c.Recipients[0].RecipientUserId == counterpartId
            && c.Recipients[0].RelatedTransportId == transportId);

        harness.RealtimeNotifier.StatusEvents.Should().ContainSingle(e =>
            e.Event.TransportId == transportId
            && e.Event.Status == nameof(ETransportStatus.Cancelled)
            && e.CancellationToken == CancellationToken.None);
    }

    private static TransportNeed CreateNeed(Guid userId, Guid? scheduleId = null, DateTime? startAt = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        IsAd = true,
        ScheduleId = scheduleId,
        StartLocationId = Guid.NewGuid(),
        DestinationLocationId = Guid.NewGuid(),
        StartLocation = new Location { Id = Guid.NewGuid(), UserId = userId, City = "Tallinn", Address = "Start" },
        DestinationLocation = new Location { Id = Guid.NewGuid(), UserId = userId, City = "Tartu", Address = "End" },
        PersonCount = 1,
        Price = 15m,
        StartAt = startAt ?? FixedNow.AddDays(1)
    };

    private static TransportOffer CreateOffer(Guid userId, Guid? scheduleId = null, DateTime? startAt = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        IsAd = true,
        ScheduleId = scheduleId,
        StartLocationId = Guid.NewGuid(),
        DestinationLocationId = Guid.NewGuid(),
        VehicleId = Guid.NewGuid(),
        StartLocation = new Location { Id = Guid.NewGuid(), UserId = userId, City = "Tallinn", Address = "Start" },
        DestinationLocation = new Location { Id = Guid.NewGuid(), UserId = userId, City = "Tartu", Address = "End" },
        Vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = userId, Make = "Toyota", Model = "Corolla" },
        AvailableSeatCount = 3,
        Price = 15m,
        StartAt = startAt ?? FixedNow.AddDays(1)
    };

    private static ActiveMatchCascadeInfo CreateActiveMatch(
        Guid needId,
        Guid offerId,
        bool isNeedAd,
        Guid passengerId,
        Guid driverId,
        ETransportStatus status = ETransportStatus.Submitted,
        DateTime startAt = default) => new(
            Guid.NewGuid(),
            needId,
            offerId,
            isNeedAd,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(passengerId, "passenger@rideshare.test", "Passenger User", false),
            new ActiveMatchParticipantInfo(driverId, "driver@rideshare.test", "Driver User", false),
            status,
            startAt);

    private static TestHarness CreateHarness(
        TransportNeed? need = null,
        TransportOffer? offer = null,
        IReadOnlyList<ActiveMatchCascadeInfo>? activeMatches = null,
        int lateCancellationCountInWindow = 0)
    {
        var clock = new FixedTimeProvider(FixedNow);
        var uow = new StubUnitOfWork(need, offer, activeMatches ?? [], lateCancellationCountInWindow);
        var notificationService = new RecordingNotificationService();
        var realtimeNotifier = new RecordingRealtimeNotifier();
        var lifecycleLogger = new RecordingLogger<MatchLifecycleService>();
        var lifecycleService = new MatchLifecycleService(uow, notificationService, realtimeNotifier, lifecycleLogger, clock);
        var sessionRevoker = new RecordingRealtimeSessionRevoker();
        var moderationLogger = new RecordingLogger<ModerationService>();

        var needService = new TransportNeedService(
            uow,
            new NoOpSavedAlertService(),
            lifecycleService,
            new RecordingLogger<TransportNeedService>(),
            clock);
        var offerService = new TransportOfferService(
            uow,
            new NoOpSavedAlertService(),
            lifecycleService,
            new RecordingLogger<TransportOfferService>(),
            clock);
        var identityAdminGateway = new StubIdentityAdminGateway();
        var moderationService = new ModerationService(
            uow,
            lifecycleService,
            sessionRevoker,
            notificationService,
            realtimeNotifier,
            clock,
            moderationLogger,
            identityAdminGateway);

        return new TestHarness(
            uow,
            needService,
            offerService,
            moderationService,
            notificationService,
            realtimeNotifier,
            sessionRevoker,
            lifecycleLogger,
            moderationLogger);
    }

    private sealed record TestHarness(
        StubUnitOfWork UnitOfWork,
        TransportNeedService NeedService,
        TransportOfferService OfferService,
        ModerationService ModerationService,
        RecordingNotificationService NotificationService,
        RecordingRealtimeNotifier RealtimeNotifier,
        RecordingRealtimeSessionRevoker SessionRevoker,
        RecordingLogger<MatchLifecycleService> LifecycleLogger,
        RecordingLogger<ModerationService> ModerationLogger);

    private sealed class StubIdentityAdminGateway : IIdentityAdminGateway
    {
        public Task<ServiceResult<AdminUserModel>> LockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(new AdminUserModel { Id = targetUserId, IsLockedOut = true }));

        public Task<ServiceResult<AdminUserModel>> UnlockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(new AdminUserModel { Id = targetUserId, IsLockedOut = false }));

        public Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(new AdminUserModel { Id = targetUserId }));
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> WarningMessages { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                WarningMessages.Add(formatter(state, exception));
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public bool ThrowOnNotifyMany { get; set; }
        public List<CancellationToken> AttemptedCancellationTokens { get; } = [];
        public List<(ENotificationType Type, IReadOnlyList<NotificationRecipientPayload> Recipients, CancellationToken CancellationToken)> ManyCalls { get; } = [];
        public List<(Guid RecipientUserId, ENotificationType Type, NotificationTemplate Template, string? LinkUrl, Guid? RelatedTransportId, CancellationToken CancellationToken)> TemplatedCalls { get; } = [];

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TemplatedCalls.Add((recipientUserId, type, notificationTemplate, linkUrl, relatedTransportId, cancellationToken));
            return Task.CompletedTask;
        }

        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            AttemptedCancellationTokens.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnNotifyMany)
            {
                throw new InvalidOperationException("Simulated notification failure.");
            }

            ManyCalls.Add((type, recipients, cancellationToken));
            return Task.CompletedTask;
        }

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public bool ThrowOnMatchStatusChanged { get; set; }
        public List<CancellationToken> AttemptedCancellationTokens { get; } = [];
        public List<(IReadOnlyCollection<Guid> Participants, MatchStatusChangedEvent Event, CancellationToken CancellationToken)> StatusEvents { get; } = [];

        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default)
        {
            AttemptedCancellationTokens.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnMatchStatusChanged)
            {
                throw new InvalidOperationException("Simulated SignalR broadcast failure.");
            }

            StatusEvents.Add((participantUserIds, matchStatusChanged, cancellationToken));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingRealtimeSessionRevoker : IRealtimeSessionRevoker
    {
        public bool ThrowOnDisconnectUser { get; set; }
        public List<(Guid UserId, CancellationToken CancellationToken)> DisconnectUserCalls { get; } = [];

        public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            DisconnectUserCalls.Add((userId, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnDisconnectUser)
            {
                throw new InvalidOperationException("Simulated SignalR disconnect failure.");
            }

            return Task.CompletedTask;
        }

        public Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public Action? OnAfterTransactionCommitted { get; set; }
        public int ClearChangeTrackerCalls { get; private set; }
        public StubUserRepository UserRepo { get; } = new();

        public StubUnitOfWork(
            TransportNeed? need,
            TransportOffer? offer,
            IReadOnlyList<ActiveMatchCascadeInfo> activeMatches,
            int lateCancellationCountInWindow = 0)
        {
            TransportNeeds = new StubTransportNeedRepository(need);
            TransportOffers = new StubTransportOfferRepository(offer);
            Transports = new StubTransportRepository(activeMatches, lateCancellationCountInWindow);
        }

        public ILocationRepository Locations => new StubLocationRepository();
        public IVehicleRepository Vehicles => new StubVehicleRepository();
        public ITransportNeedRepository TransportNeeds { get; }
        public ITransportOfferRepository TransportOffers { get; }
        public ITransportRepository Transports { get; }
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => new NoOpTripShareRepository();
        public IUserDeviceRepository UserDevices => new NoOpUserDeviceRepository();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => new NoOpRefreshTokenRepository();
        public IUserRepository Users => UserRepo;

        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(1);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            var result = await action(cancellationToken);
            OnAfterTransactionCommitted?.Invoke();
            return result;
        }

        public async Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default)
        {
            var result = await action(cancellationToken);
            if (result.IsSuccess)
            {
                OnAfterTransactionCommitted?.Invoke();
            }

            return result;
        }

        public async Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull
        {
            var result = await action(cancellationToken);
            if (result.IsSuccess)
            {
                OnAfterTransactionCommitted?.Invoke();
            }

            return result;
        }
    }

    private sealed class StubLocationRepository : ILocationRepository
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

    private sealed class StubVehicleRepository : IVehicleRepository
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

    private sealed class StubTransportNeedRepository(TransportNeed? need) : ITransportNeedRepository
    {
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id ? need : null);
        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id ? need : null);
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id ? need : null);
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id && need.UserId == userId ? need : null);
        public Task LockForUpdateAsync(TransportNeed entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id && need.UserId == userId ? need : null);
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportNeed>>(need != null && need.ScheduleId == scheduleId && need.UserId == userId ? [need] : []);
        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportNeed>>(need != null && need.UserId == userId && need.StartAt > utcNow ? [need] : []);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(need?.Id == id);
        public TransportNeed Add(TransportNeed transportNeed) => transportNeed;
        public void Update(TransportNeed transportNeed) { }
        public void Remove(TransportNeed transportNeed) => transportNeed.SoftDelete(DateTime.UtcNow);
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) { foreach (var item in transportNeeds) item.SoftDelete(DateTime.UtcNow); }
    }

    private sealed class StubTransportOfferRepository(TransportOffer? offer) : ITransportOfferRepository
    {
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id ? offer : null);
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id ? offer : null);
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id ? offer : null);
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id && offer.UserId == userId ? offer : null);
        public Task LockForUpdateAsync(TransportOffer entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id && offer.UserId == userId ? offer : null);
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportOffer>>(offer != null && offer.ScheduleId == scheduleId && offer.UserId == userId ? [offer] : []);
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransportOffer>>(offer != null && offer.UserId == userId && offer.StartAt > utcNow ? [offer] : []);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(offer?.Id == id);
        public TransportOffer Add(TransportOffer transportOffer) => transportOffer;
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) => transportOffer.SoftDelete(DateTime.UtcNow);
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) { foreach (var item in transportOffers) item.SoftDelete(DateTime.UtcNow); }
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public Dictionary<Guid, DateTime> Cooldowns { get; } = [];

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Cooldowns.TryGetValue(userId, out var until) ? until : (DateTime?)null);

        public Task SetNoShowCooldownUntilAsync(Guid userId, DateTime? cooldownUntilUtc, CancellationToken cancellationToken = default)
        {
            if (cooldownUntilUtc.HasValue)
            {
                Cooldowns[userId] = cooldownUntilUtc.Value;
            }
            else
            {
                Cooldowns.Remove(userId);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class StubTransportRepository(
        IReadOnlyList<ActiveMatchCascadeInfo> activeMatches,
        int lateCancellationCountInWindow = 0) : ITransportRepository
    {
        public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(lateCancellationCountInWindow);
        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult<int?>(null);
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult(0);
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
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches.Count);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(activeMatches);
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<Guid>>(transportIds.ToHashSet());
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport transport) => throw new NotSupportedException();
    }

    private sealed class NoOpTripShareRepository : ITripShareRepository
    {
        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<TripShare?>(null);
        public Task<PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<PublicTripShareModel?>(null);
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public TripShare Add(TripShare share) => share;
    }

    private sealed class NoOpUserDeviceRepository : IUserDeviceRepository
    {
        public Task<PagedResult<RideShare.Application.DTOs.Device.UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public UserDevice Add(UserDevice device) => device;
        public void Detach(UserDevice device) { }
    }

    private sealed class NoOpRefreshTokenRepository : IRefreshTokenRepository
    {
        public RefreshToken Add(RefreshToken entity) => entity;
        public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<RefreshToken?> GetByTokenHashReadOnlyAsync(string tokenHash, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<bool> TryMarkRotatedAsync(Guid id, DateTime revokedAtUtc, string replacedByTokenHash, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RefreshToken?> GetActiveSessionByIdOrFamilyAsync(Guid id, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<bool> IsSessionActiveAsync(Guid userId, Guid familyId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<PagedResult<SessionModel>> GetActiveSessionsAsync(Guid userId, Guid? currentSessionId, DateTime utcNow, int page, int pageSize, CancellationToken cancellationToken = default) => Task.FromResult(new PagedResult<SessionModel>());
        public Task<int> RevokeFamilyAsync(Guid familyId, Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeOtherFamiliesAsync(Guid userId, Guid currentFamilyId, DateTime revokedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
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
}