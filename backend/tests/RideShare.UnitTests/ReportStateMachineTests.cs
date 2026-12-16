using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class ReportStateMachineTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CreateForUser_SetsExpectedTargetFieldsAndOpenStatus()
    {
        var reporterId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();

        var report = Report.CreateForUser(reporterId, targetUserId, EReportCategory.Harassment, "  Abusive chat  ");

        report.ReporterId.Should().Be(reporterId);
        report.TargetUserId.Should().Be(targetUserId);
        report.TargetAdId.Should().BeNull();
        report.TargetAdType.Should().BeNull();
        report.TransportId.Should().BeNull();
        report.TargetReviewId.Should().BeNull();
        report.Category.Should().Be(EReportCategory.Harassment);
        report.Reason.Should().Be("Abusive chat");
        report.Status.Should().Be(EReportStatus.Open);
    }

    [Theory]
    [InlineData(EReportTargetAdType.Need)]
    [InlineData(EReportTargetAdType.Offer)]
    public void CreateForAd_SetsExpectedTypedAdTargetFields(EReportTargetAdType adType)
    {
        var reporterId = Guid.NewGuid();
        var adId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var report = Report.CreateForAd(reporterId, adId, adType, ownerId, EReportCategory.SpamScam, "Fake listing");

        report.ReporterId.Should().Be(reporterId);
        report.TargetAdId.Should().Be(adId);
        report.TargetAdType.Should().Be(adType);
        report.TargetUserId.Should().Be(ownerId);
        report.TargetReviewId.Should().BeNull();
        report.TransportId.Should().BeNull();
        report.Category.Should().Be(EReportCategory.SpamScam);
        report.Status.Should().Be(EReportStatus.Open);
    }

    [Fact]
    public void CreateForReview_SetsExpectedReviewTargetFields()
    {
        var reporterId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();

        var report = Report.CreateForReview(reporterId, reviewId, reviewerId, EReportCategory.UnsafeBehavior, "Retaliatory");

        report.ReporterId.Should().Be(reporterId);
        report.TargetReviewId.Should().Be(reviewId);
        report.TargetUserId.Should().Be(reviewerId);
        report.TargetAdId.Should().BeNull();
        report.TargetAdType.Should().BeNull();
        report.TransportId.Should().BeNull();
        report.Status.Should().Be(EReportStatus.Open);
    }

    [Fact]
    public void CreateForNoShow_SetsNoShowCategoryAndTransportTarget_AndAllowsNullTargetUserForSelfMatch()
    {
        var reporterId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var adId = Guid.NewGuid();

        var report = Report.CreateForNoShow(reporterId, transportId, null, adId, EReportTargetAdType.Offer, "No show");

        report.ReporterId.Should().Be(reporterId);
        report.TransportId.Should().Be(transportId);
        report.TargetUserId.Should().BeNull();
        report.TargetAdId.Should().Be(adId);
        report.TargetAdType.Should().Be(EReportTargetAdType.Offer);
        report.Category.Should().Be(EReportCategory.NoShow);
        report.Status.Should().Be(EReportStatus.Open);
    }

    [Fact]
    public void FactoryMethods_RejectInvalidTargetsAndInputs()
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var adId = Guid.NewGuid();
        var reviewId = Guid.NewGuid();
        var transportId = Guid.NewGuid();

        ((Action)(() => Report.CreateForUser(Guid.Empty, userB, EReportCategory.Other, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForUser(userA, Guid.Empty, EReportCategory.Other, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForUser(userA, userA, EReportCategory.Other, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForUser(userA, userB, (EReportCategory)999, "reason"))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => Report.CreateForUser(userA, userB, EReportCategory.Other, "   "))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForUser(userA, userB, EReportCategory.Other, new string('x', Report.MaxReasonLength + 1)))).Should().Throw<ArgumentException>();

        ((Action)(() => Report.CreateForAd(userA, Guid.Empty, EReportTargetAdType.Need, userB, EReportCategory.SpamScam, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForAd(userA, adId, (EReportTargetAdType)99, userB, EReportCategory.SpamScam, "reason"))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => Report.CreateForAd(userA, adId, EReportTargetAdType.Offer, userA, EReportCategory.SpamScam, "reason"))).Should().Throw<ArgumentException>();

        ((Action)(() => Report.CreateForReview(userA, Guid.Empty, userB, EReportCategory.Other, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForReview(userA, reviewId, userA, EReportCategory.Other, "reason"))).Should().Throw<ArgumentException>();

        ((Action)(() => Report.CreateForNoShow(userA, Guid.Empty, userB, adId, EReportTargetAdType.Need, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForNoShow(userA, transportId, userB, adId, null, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForNoShow(userA, transportId, userB, null, EReportTargetAdType.Offer, "reason"))).Should().Throw<ArgumentException>();
        ((Action)(() => Report.CreateForNoShow(userA, transportId, userA, adId, EReportTargetAdType.Offer, "reason"))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FileNoShowDispute_FromOpenNoShowReport_RecordsDisputeDetails()
    {
        var reporterId = Guid.NewGuid();
        var accusedId = Guid.NewGuid();
        var report = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, Guid.NewGuid(), EReportTargetAdType.Need, "No show");

        report.FileNoShowDispute(accusedId, "  Ride happened on time  ", BaseUtc);

        report.DisputedByUserId.Should().Be(accusedId);
        report.DisputeReason.Should().Be("Ride happened on time");
        report.DisputedAt.Should().Be(BaseUtc);
        report.Status.Should().Be(EReportStatus.Open);
    }

    [Fact]
    public void FileNoShowDispute_RejectsInvalidStatesAndActors()
    {
        var reporterId = Guid.NewGuid();
        var accusedId = Guid.NewGuid();
        var nonNoShow = Report.CreateForUser(reporterId, accusedId, EReportCategory.Harassment, "Abuse");
        ((Action)(() => nonNoShow.FileNoShowDispute(accusedId, "Dispute", BaseUtc))).Should().Throw<InvalidOperationException>();

        var selfDisputeReport = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, null, null, "No show");
        ((Action)(() => selfDisputeReport.FileNoShowDispute(reporterId, "Self dispute", BaseUtc))).Should().Throw<InvalidOperationException>();

        var resolvedReport = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, null, null, "No show");
        resolvedReport.Resolve(Guid.NewGuid(), "Upheld", BaseUtc);
        ((Action)(() => resolvedReport.FileNoShowDispute(accusedId, "Too late", BaseUtc))).Should().Throw<InvalidOperationException>();

        var dismissedReport = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, null, null, "No show");
        dismissedReport.Dismiss(Guid.NewGuid(), "Dismissed", BaseUtc);
        ((Action)(() => dismissedReport.FileNoShowDispute(accusedId, "Too late", BaseUtc))).Should().Throw<InvalidOperationException>();

        var alreadyDisputed = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, null, null, "No show");
        alreadyDisputed.FileNoShowDispute(accusedId, "First dispute", BaseUtc);
        ((Action)(() => alreadyDisputed.FileNoShowDispute(accusedId, "Second dispute", BaseUtc))).Should().Throw<InvalidOperationException>();

        var deletedReport = Report.CreateForNoShow(reporterId, Guid.NewGuid(), accusedId, null, null, "No show");
        deletedReport.SoftDelete(BaseUtc);
        ((Action)(() => deletedReport.FileNoShowDispute(accusedId, "Dispute", BaseUtc))).Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveAndDismiss_FromOpen_TransitionAndRecordActorAndNote(bool resolve)
    {
        var report = Report.CreateForUser(Guid.NewGuid(), Guid.NewGuid(), EReportCategory.SpamScam, "Spam");
        var adminId = Guid.NewGuid();

        if (resolve)
        {
            report.Resolve(adminId, "  Confirmed spam  ", BaseUtc);
            report.Status.Should().Be(EReportStatus.Resolved);
            report.ResolutionNote.Should().Be("Confirmed spam");
        }
        else
        {
            report.Dismiss(adminId, "   ", BaseUtc);
            report.Status.Should().Be(EReportStatus.Dismissed);
            report.ResolutionNote.Should().BeNull();
        }

        report.ResolvedByUserId.Should().Be(adminId);
        report.ResolvedAt.Should().Be(BaseUtc);
    }

    [Theory]
    [InlineData(EReportStatus.Resolved, true)]
    [InlineData(EReportStatus.Resolved, false)]
    [InlineData(EReportStatus.Dismissed, true)]
    [InlineData(EReportStatus.Dismissed, false)]
    public void ResolveAndDismiss_FromNonOpenStates_ThrowInvalidOperationException(
        EReportStatus initialTerminalStatus,
        bool attemptResolve)
    {
        var report = Report.CreateForUser(Guid.NewGuid(), Guid.NewGuid(), EReportCategory.Other, "Issue");
        var initialAdminId = Guid.NewGuid();
        var initialTime = BaseUtc;

        if (initialTerminalStatus == EReportStatus.Resolved)
        {
            report.Resolve(initialAdminId, "Initial resolve", initialTime);
        }
        else
        {
            report.Dismiss(initialAdminId, "Initial dismiss", initialTime);
        }

        var secondAdminId = Guid.NewGuid();
        Action act = attemptResolve
            ? () => report.Resolve(secondAdminId, "Second try", initialTime.AddMinutes(5))
            : () => report.Dismiss(secondAdminId, "Second try", initialTime.AddMinutes(5));

        act.Should().Throw<InvalidOperationException>();
        report.Status.Should().Be(initialTerminalStatus);
        report.ResolvedByUserId.Should().Be(initialAdminId);
        report.ResolvedAt.Should().Be(initialTime);
    }

    [Theory]
    [InlineData(EReportStatus.Resolved, "Dismissed")]
    [InlineData(EReportStatus.Resolved, "Resolved")]
    [InlineData(EReportStatus.Dismissed, "Resolved")]
    [InlineData(EReportStatus.Dismissed, "Dismissed")]
    public async Task ModerationService_ResolveReportAsync_RejectsAlreadyClosedReport_Regression(
        EReportStatus initialStatus,
        string requestedStatus)
    {
        var report = Report.CreateForUser(Guid.NewGuid(), Guid.NewGuid(), EReportCategory.Harassment, "Abuse");
        var initialAdminId = Guid.NewGuid();
        var initialTime = BaseUtc;
        if (initialStatus == EReportStatus.Resolved)
        {
            report.Resolve(initialAdminId, "Original resolution", initialTime);
        }
        else
        {
            report.Dismiss(initialAdminId, "Original dismissal", initialTime);
        }

        var uow = new StubModerationUnitOfWork(report);
        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            timeProvider: new FixedTimeProvider(BaseUtc.AddHours(1)));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = requestedStatus, ResolutionNote = "Flip attempt" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        report.Status.Should().Be(initialStatus);
        report.ResolvedByUserId.Should().Be(initialAdminId);
        report.ResolvedAt.Should().Be(initialTime);
        uow.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task ModerationService_ResolveReportAsync_WhenOpen_ResolvesAndSaves()
    {
        var report = Report.CreateForUser(Guid.NewGuid(), Guid.NewGuid(), EReportCategory.Harassment, "Abuse");
        var adminId = Guid.NewGuid();
        var now = new DateTimeOffset(BaseUtc.AddMinutes(10));
        var uow = new StubModerationUnitOfWork(report);
        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            timeProvider: new FixedTimeProvider(now));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "  Action taken  " },
            adminId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Resolved");
        result.Data.ResolutionNote.Should().Be("Action taken");
        report.Status.Should().Be(EReportStatus.Resolved);
        report.ResolvedByUserId.Should().Be(adminId);
        report.ResolvedAt.Should().Be(now.UtcDateTime);
        uow.SaveChangesCount.Should().Be(1);
        uow.ReportRepo.LockCalls.Should().Be(1);
    }

    [Fact]
    public async Task ModerationService_ResolveReportAsync_WhenClosedDuringLockWait_ReturnsConflictWithoutSavingOrNotifying()
    {
        var reporterId = Guid.NewGuid();
        var accusedId = Guid.NewGuid();
        var firstAdminId = Guid.NewGuid();
        var report = Report.CreateForUser(reporterId, accusedId, EReportCategory.Harassment, "Abuse");
        var notifications = new SpyNotificationService();
        var uow = new StubModerationUnitOfWork(report);
        uow.ReportRepo.OnLock = locked => locked.Resolve(firstAdminId, "Resolved by another admin", BaseUtc);

        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            notificationService: notifications,
            timeProvider: new FixedTimeProvider(new DateTimeOffset(BaseUtc.AddMinutes(5))));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Duplicate resolution" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        uow.ReportRepo.LockCalls.Should().Be(1);
        uow.SaveChangesCount.Should().Be(0);
        notifications.TemplatedCalls.Should().BeEmpty();
        report.Status.Should().Be(EReportStatus.Resolved);
        report.ResolvedByUserId.Should().Be(firstAdminId);
    }

    [Fact]
    public async Task ModerationService_ResolveReportAsync_NoShow_LocksTransportBeforeReport_AndSeesDisputeFiledDuringLockWait()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var (transport, report) = CreateNoShowScenario(passengerId, driverId, BaseUtc.AddHours(-2));
        var lockOrder = new List<string>();
        var notifications = new SpyNotificationService();

        var uow = new StubModerationUnitOfWork(report, transport, lockOrder)
        {
            TransportRepo =
            {
                ConfirmedNoShowCount = 2,
                OnLock = _ => report.FileNoShowDispute(driverId, "Concurrent dispute", BaseUtc.AddMinutes(-1))
            }
        };

        var resolveAt = new DateTimeOffset(BaseUtc.AddMinutes(10));
        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            notificationService: notifications,
            timeProvider: new FixedTimeProvider(resolveAt));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Upheld" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Success);
        lockOrder.Should().Equal("transport", "report", "user", "count-noshow", "set-cooldown");
        uow.UserRepo.SetCooldownCalls.Should().Be(1);
        uow.UserRepo.CooldownUntilUtc.Should().Be(resolveAt.UtcDateTime.AddDays(7));
        notifications.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == driverId
            && c.Template.Key == NotificationContentKey.NoShowCooldownWarning);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModerationService_ResolveReportAsync_UndisputedNoShowResolved_DoesNotReimposeCooldown(bool hadExpiredCooldown)
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var (transport, report) = CreateNoShowScenario(passengerId, driverId, BaseUtc.AddDays(-8));
        var expiredCooldown = hadExpiredCooldown ? BaseUtc.AddDays(-1) : (DateTime?)null;
        var notifications = new SpyNotificationService();

        var uow = new StubModerationUnitOfWork(report, transport)
        {
            TransportRepo = { ConfirmedNoShowCount = 2 },
            UserRepo = { CooldownUntilUtc = expiredCooldown }
        };

        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            notificationService: notifications,
            timeProvider: new FixedTimeProvider(new DateTimeOffset(BaseUtc)));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Closing undisputed no-show" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Success);
        uow.UserRepo.SetCooldownCalls.Should().Be(0);
        uow.UserRepo.CooldownUntilUtc.Should().Be(expiredCooldown);
        notifications.TemplatedCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task ModerationService_ResolveReportAsync_DismissingNoShow_LocksTransportAndRestoresCompleted()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var (transport, report) = CreateNoShowScenario(passengerId, driverId, BaseUtc.AddHours(-2));
        var lockOrder = new List<string>();
        var notifications = new SpyNotificationService();

        var uow = new StubModerationUnitOfWork(report, transport, lockOrder)
        {
            TransportRepo = { ConfirmedNoShowCount = 1 },
            UserRepo = { CooldownUntilUtc = BaseUtc.AddDays(5) }
        };

        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            notificationService: notifications,
            timeProvider: new FixedTimeProvider(new DateTimeOffset(BaseUtc)));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Driver arrived on time" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Success);
        lockOrder.Should().Equal("transport", "report", "user", "count-noshow", "count-late-cancel", "set-cooldown");
        transport.Status.Should().Be(ETransportStatus.Completed);
        uow.UserRepo.CooldownUntilUtc.Should().BeNull();
        notifications.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == driverId
            && c.Template.Key == NotificationContentKey.NoShowDismissed);
    }

    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(1, 3, false)]
    [InlineData(0, 4, false)]
    [InlineData(2, 0, false)]
    public async Task ModerationService_ResolveReportAsync_DismissingNoShow_ClearsCooldownOnlyWhenBothThresholdsBelowLimit(
        int remainingConfirmedNoShows,
        int rollingLateCancellations,
        bool expectCooldownCleared)
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var (transport, report) = CreateNoShowScenario(passengerId, driverId, BaseUtc.AddHours(-2));
        var activeCooldown = BaseUtc.AddDays(5);
        var notifications = new SpyNotificationService();

        var uow = new StubModerationUnitOfWork(report, transport)
        {
            TransportRepo =
            {
                ConfirmedNoShowCount = remainingConfirmedNoShows,
                LateCancellationCount = rollingLateCancellations
            },
            UserRepo = { CooldownUntilUtc = activeCooldown }
        };

        var service = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            notificationService: notifications,
            timeProvider: new FixedTimeProvider(new DateTimeOffset(BaseUtc)));

        var result = await service.ResolveReportAsync(
            report.Id,
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Dismissed on review" },
            Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Success);
        transport.Status.Should().Be(ETransportStatus.Completed);
        if (expectCooldownCleared)
        {
            uow.UserRepo.SetCooldownCalls.Should().Be(1);
            uow.UserRepo.CooldownUntilUtc.Should().BeNull();
        }
        else
        {
            uow.UserRepo.SetCooldownCalls.Should().Be(0);
            uow.UserRepo.CooldownUntilUtc.Should().Be(activeCooldown);
        }

        if (remainingConfirmedNoShows < NoShowPolicyHelper.CooldownThreshold)
        {
            uow.TransportRepo.LastLateCancelWindowStartUtc.Should().Be(BaseUtc - NoShowPolicyHelper.RollingWindow);
        }
    }

    private static (Transport Transport, Report Report) CreateNoShowScenario(
        Guid reporterPassengerId,
        Guid accusedDriverId,
        DateTime reportedAtUtc)
    {
        var need = new TransportNeed
        {
            Id = Guid.NewGuid(),
            UserId = reporterPassengerId,
            PersonCount = 1,
            IsAd = false,
            StartAt = reportedAtUtc.AddHours(-1)
        };
        var offer = new TransportOffer
        {
            Id = Guid.NewGuid(),
            UserId = accusedDriverId,
            AvailableSeatCount = 2,
            IsAd = true,
            StartAt = reportedAtUtc.AddHours(-1)
        };
        var transport = new Transport
        {
            Id = Guid.NewGuid(),
            UserId = reporterPassengerId,
            TransportNeedId = need.Id,
            TransportNeed = need,
            TransportOfferId = offer.Id,
            TransportOffer = offer
        };
        transport.Accept(reportedAtUtc.AddHours(-2));
        transport.ReportNoShow(reporterPassengerId, reportedAtUtc, "Driver did not arrive");

        var report = Report.CreateForNoShow(
            reporterPassengerId,
            transport.Id,
            accusedDriverId,
            offer.Id,
            EReportTargetAdType.Offer,
            "No-show reported: Driver did not arrive");

        return (transport, report);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class SpyNotificationService : INotificationService
    {
        public List<(Guid RecipientUserId, NotificationTemplate Template)> TemplatedCalls { get; } = [];

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyTemplatedAsync(
            Guid recipientUserId,
            ENotificationType type,
            NotificationTemplate notificationTemplate,
            string? linkUrl = null,
            Guid? relatedTransportId = null,
            CancellationToken cancellationToken = default)
        {
            TemplatedCalls.Add((recipientUserId, notificationTemplate));
            return Task.CompletedTask;
        }
    }

    private sealed class StubModerationUnitOfWork : IUnitOfWork
    {
        public StubModerationUnitOfWork(Report report, Transport? transport = null, List<string>? lockOrder = null)
        {
            ReportRepo = new StubReportRepository(report, lockOrder);
            TransportRepo = new StubTransportRepository(transport, lockOrder);
            UserRepo = new StubUserRepository(lockOrder);
        }

        public int SaveChangesCount { get; private set; }
        public StubReportRepository ReportRepo { get; }
        public StubTransportRepository TransportRepo { get; }
        public StubUserRepository UserRepo { get; }
        public IReportRepository Reports => ReportRepo;
        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => UserRepo;

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCount++;
            return Task.FromResult(1);
        }

        public void ClearChangeTracker() { }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubReportRepository(Report report, List<string>? lockOrder = null) : IReportRepository
    {
        public int LockCalls { get; private set; }
        public Action<Report>? OnLock { get; set; }

        public Task<PagedResult<ReportModel>> GetAllAsync(EReportStatus? status, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, EReportCategory? category = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<Report?>(id == report.Id ? report : null);

        public Task LockForUpdateAsync(Report target, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            lockOrder?.Add("report");
            OnLock?.Invoke(target);
            return Task.CompletedTask;
        }

        public Task<Report?> GetLatestNoShowReportByTransportIdAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReportModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<ReportModel?>(id == report.Id
                ? new ReportModel
                {
                    Id = report.Id,
                    ReporterId = report.ReporterId,
                    TargetUserId = report.TargetUserId,
                    TargetAdId = report.TargetAdId,
                    TargetAdType = report.TargetAdType?.ToString(),
                    TransportId = report.TransportId,
                    TargetReviewId = report.TargetReviewId,
                    Category = report.Category.ToString(),
                    Reason = report.Reason,
                    IsDisputed = report.DisputedAt.HasValue,
                    DisputeReason = report.DisputeReason,
                    DisputedAt = report.DisputedAt,
                    Status = report.Status.ToString(),
                    ResolutionNote = report.ResolutionNote,
                    ResolvedAt = report.ResolvedAt,
                    CreatedAt = report.CreatedAt
                }
                : null);
        public Task<PagedResult<AdminUserModel>> GetUsersAsync(string? search, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Report Add(Report added) => added;
    }

    private sealed class StubTransportRepository(Transport? transport, List<string>? lockOrder = null) : ITransportRepository
    {
        public int ConfirmedNoShowCount { get; set; }
        public int LateCancellationCount { get; set; }
        public DateTime? LastNoShowWindowStartUtc { get; private set; }
        public DateTime? LastLateCancelWindowStartUtc { get; private set; }
        public Action<Transport>? OnLock { get; set; }

        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transport?>(transport != null && transport.Id == id ? transport : null);

        public Task LockParentListingForDecisionAsync(Transport target, CancellationToken cancellationToken = default)
        {
            lockOrder?.Add("transport");
            OnLock?.Invoke(target);
            return Task.CompletedTask;
        }

        public Task<bool> TryRestoreCompletedFromNoShowAsync(Transport target, DateTime restoredAtUtc, CancellationToken cancellationToken = default)
        {
            if (target.IsDeleted || target.Status != ETransportStatus.NoShow)
            {
                return Task.FromResult(false);
            }

            target.RestoreCompletedFromNoShow();
            return Task.FromResult(true);
        }

        public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            lockOrder?.Add("count-noshow");
            LastNoShowWindowStartUtc = windowStartUtc;
            return Task.FromResult(ConfirmedNoShowCount);
        }

        public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            lockOrder?.Add("count-late-cancel");
            LastLateCancelWindowStartUtc = windowStartUtc;
            return Task.FromResult(LateCancellationCount);
        }

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport target, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<bool> TryReportNoShowAsync(Transport target, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport added) => added;
    }

    private sealed class StubUserRepository(List<string>? lockOrder = null) : IUserRepository
    {
        public DateTime? CooldownUntilUtc { get; set; }
        public int SetCooldownCalls { get; private set; }
        public int LockUsersCalls { get; private set; }
        public IReadOnlyCollection<Guid>? LastLockedUserIds { get; private set; }

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(CooldownUntilUtc);

        public Task SetNoShowCooldownUntilAsync(Guid userId, DateTime? cooldownUntilUtc, CancellationToken cancellationToken = default)
        {
            lockOrder?.Add("set-cooldown");
            SetCooldownCalls++;
            CooldownUntilUtc = cooldownUntilUtc;
            return Task.CompletedTask;
        }

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            LockUsersCalls++;
            LastLockedUserIds = userIds;
            lockOrder?.Add("user");
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpMatchLifecycleService : IMatchLifecycleService
    {
        public Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(Guid userId, DateTime utcNow, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DispatchCancellationNotificationsAsync(MatchCascadeResult cascade, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyMaterialRideUpdateAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string linkUrl, string routeLabel, string changedFieldsSummary, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}