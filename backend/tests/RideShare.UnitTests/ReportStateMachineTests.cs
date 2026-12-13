using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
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
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubModerationUnitOfWork(Report report) : IUnitOfWork
    {
        public int SaveChangesCount { get; private set; }
        public IReportRepository Reports { get; } = new StubReportRepository(report);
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
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();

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

    private sealed class StubReportRepository(Report report) : IReportRepository
    {
        public Task<PagedResult<ReportModel>> GetAllAsync(EReportStatus? status, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, EReportCategory? category = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<Report?>(id == report.Id ? report : null);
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

    private sealed class NoOpMatchLifecycleService : IMatchLifecycleService
    {
        public Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(Guid userId, DateTime utcNow, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DispatchCancellationNotificationsAsync(MatchCascadeResult cascade, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyMaterialRideUpdateAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string linkUrl, string routeLabel, string changedFieldsSummary, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}