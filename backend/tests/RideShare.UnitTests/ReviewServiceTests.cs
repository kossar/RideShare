using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class ReviewServiceTests
{
    [Fact]
    public async Task CreateAsync_UniqueConstraintViolation_DetachesEntityAndReturnsConflict()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Accepted,
            passengerId,
            driverId,
            DateTime.UtcNow.AddHours(-2));

        var uow = new StubUnitOfWork(access);
        var service = new ReviewService(uow);

        var result = await service.CreateAsync(
            new CreateReviewRequest
            {
                TransportId = transportId,
                Rating = 5,
                Comment = "Great ride!"
            },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("You have already reviewed this ride.");
        uow.ReviewRepo.AddedReviews.Should().ContainSingle();
        uow.DetachedEntities.Should().ContainSingle()
            .Which.Should().BeSameAs(uow.ReviewRepo.AddedReviews[0]);
    }

    [Fact]
    public async Task CreateAsync_NoShowMatch_ReturnsConflict()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.NoShow,
            passengerId,
            driverId,
            DateTime.UtcNow.AddHours(-2));

        var uow = new StubUnitOfWork(access);
        var service = new ReviewService(uow);

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 1, Comment = "No show" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Contain("no-show");
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_OlderThan14Days_ReturnsConflict()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Completed,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddDays(-14).AddMinutes(-1));

        var uow = new StubUnitOfWork(access);
        var service = new ReviewService(uow, timeProvider: new FixedTimeProvider(fixedNow));

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Late review" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Contain("14-day");
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task GetForUserAsync_ReturnsNotFoundForEmptyOrInactiveUser_AndMasksReviewerLastNameForAnonymousCallers()
    {
        var activeUserId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            Guid.NewGuid(),
            ETransportStatus.Completed,
            Guid.NewGuid(),
            activeUserId,
            DateTime.UtcNow.AddHours(-2));
        var uow = new StubUnitOfWork(access)
        {
            ActiveUserIds = [activeUserId]
        };
        var service = new ReviewService(uow);

        var emptyResult = await service.GetForUserAsync(Guid.Empty);
        emptyResult.Outcome.Should().Be(ServiceOutcome.NotFound);

        var inactiveResult = await service.GetForUserAsync(Guid.NewGuid());
        inactiveResult.Outcome.Should().Be(ServiceOutcome.NotFound);

        var anonResult = await service.GetForUserAsync(activeUserId, viewerUserId: null);
        anonResult.Outcome.Should().Be(ServiceOutcome.Success);
        uow.ReviewRepo.LastIncludeReviewerLastName.Should().BeFalse();

        var authResult = await service.GetForUserAsync(activeUserId, viewerUserId: Guid.NewGuid());
        authResult.Outcome.Should().Be(ServiceOutcome.Success);
        uow.ReviewRepo.LastIncludeReviewerLastName.Should().BeTrue();
        uow.ReviewRepo.LastRoleFilter.Should().BeNull();

        var driverResult = await service.GetForUserAsync(activeUserId, role: ReviewRoleFilter.Driver);
        driverResult.Outcome.Should().Be(ServiceOutcome.Success);
        uow.ReviewRepo.LastRoleFilter.Should().Be(ReviewRoleFilter.Driver);
    }

    [Fact]
    public async Task CreateAsync_FirstReview_SavesUnpublishedAndNotifiesCounterpart()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Completed,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-3),
            NeedUserFullName: "Liis Lepp",
            OfferUserFullName: "Rasmus Rand",
            OriginCity: "Tallinn",
            DestinationCity: "Tartu");

        var uow = new StubUnitOfWork(access, throwUniqueOnSave: false);
        var notifier = new RecordingNotificationService();
        var service = new ReviewService(uow, new FixedTimeProvider(fixedNow), notifier);

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Great ride!" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.IsPublished.Should().BeFalse();
        result.Data.PublishedAt.Should().BeNull();
        uow.ReviewRepo.AddedReviews.Should().ContainSingle(r => !r.IsPublished && r.PublishedAt == null);

        notifier.TemplatedNotifications.Should().ContainSingle();
        var sent = notifier.TemplatedNotifications[0];
        sent.RecipientUserId.Should().Be(driverId);
        sent.Type.Should().Be(ENotificationType.RideUpdated);
        sent.Template.Key.Should().Be(NotificationContentKey.CounterpartReviewSubmitted);
        sent.Template.Params["counterpartName"].Should().Be("Liis Lepp");
        sent.Template.Params["originCity"].Should().Be("Tallinn");
        sent.Template.Params["destinationCity"].Should().Be("Tartu");
        sent.LinkUrl.Should().Be($"/my-schedule?reviewTransportId={transportId}");
        sent.RelatedTransportId.Should().Be(transportId);
    }

    [Fact]
    public async Task CreateAsync_SecondReview_AtomicallyPublishesBothAndDoesNotNotifyCounterpart()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Completed,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-3));

        var existingFirstReview = new Review(passengerId, driverId, transportId, 5, "First")
        {
            Id = Guid.NewGuid()
        };

        var uow = new StubUnitOfWork(access, throwUniqueOnSave: false);
        uow.ReviewRepo.PersistedReviews.Add(existingFirstReview);
        var notifier = new RecordingNotificationService();
        var service = new ReviewService(uow, new FixedTimeProvider(fixedNow), notifier);

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 4, Comment = "Second" },
            driverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.IsPublished.Should().BeTrue();
        result.Data.PublishedAt.Should().Be(fixedNow.UtcDateTime);
        existingFirstReview.IsPublished.Should().BeTrue();
        existingFirstReview.PublishedAt.Should().Be(fixedNow.UtcDateTime);
        uow.ReviewRepo.AddedReviews.Should().ContainSingle(r => r.IsPublished && r.PublishedAt == fixedNow.UtcDateTime);
        notifier.TemplatedNotifications.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenNotificationFails_StillReturnsCreatedReview()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Completed,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-3));

        var uow = new StubUnitOfWork(access, throwUniqueOnSave: false);
        var notifier = new RecordingNotificationService { ThrowOnNotify = true };
        var service = new ReviewService(uow, new FixedTimeProvider(fixedNow), notifier);

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Great ride!" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.IsPublished.Should().BeFalse();
        uow.ClearChangeTrackerCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateAsync_WhenPriorReviewWasModerated_ReturnsConflict()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var access = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Completed,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-3));

        var moderatedReview = new Review(passengerId, driverId, transportId, 1, "Abusive review")
        {
            Id = Guid.NewGuid()
        };
        moderatedReview.ModerateRemoval(fixedNow.UtcDateTime.AddHours(-1), adminId);

        var uow = new StubUnitOfWork(access, throwUniqueOnSave: false);
        uow.ReviewRepo.PersistedReviews.Add(moderatedReview);
        var service = new ReviewService(uow, new FixedTimeProvider(fixedNow));

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 1, Comment = "Retaliatory retry" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("Your review for this ride was removed by moderation and cannot be resubmitted.");
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenMatchTransitionsToNoShowBeforeLockAcquired_ReturnsConflictAndPersistsNoReview()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var initialAccess = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Accepted,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-2));

        var uow = new StubUnitOfWork(initialAccess, throwUniqueOnSave: false);
        uow.TransportRepo.OnLockForReviewSubmission = () =>
            uow.TransportRepo.CurrentAccess = initialAccess with { Status = ETransportStatus.NoShow };

        var service = new ReviewService(uow, timeProvider: new FixedTimeProvider(fixedNow));

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Concurrent review" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("You cannot review a ride marked as no-show.");
        uow.TransportRepo.LockForReviewSubmissionCalls.Should().Be(1);
        uow.TransportRepo.GetReviewAccessInfoCalls.Should().Be(2);
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenMatchTransitionsToCancelledBeforeLockAcquired_ReturnsConflictAndPersistsNoReview()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var initialAccess = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Accepted,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-2));

        var uow = new StubUnitOfWork(initialAccess, throwUniqueOnSave: false);
        uow.TransportRepo.OnLockForReviewSubmission = () =>
            uow.TransportRepo.CurrentAccess = initialAccess with { Status = ETransportStatus.Cancelled };

        var service = new ReviewService(uow, timeProvider: new FixedTimeProvider(fixedNow));

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Concurrent review" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("You can only review accepted or completed rides.");
        uow.TransportRepo.LockForReviewSubmissionCalls.Should().Be(1);
        uow.TransportRepo.GetReviewAccessInfoCalls.Should().Be(2);
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WhenMatchSoftDeletedBeforeLockAcquired_ReturnsNotFoundAndPersistsNoReview()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var initialAccess = new TransportReviewAccessInfo(
            transportId,
            ETransportStatus.Accepted,
            passengerId,
            driverId,
            fixedNow.UtcDateTime.AddHours(-2));

        var uow = new StubUnitOfWork(initialAccess, throwUniqueOnSave: false);
        uow.TransportRepo.OnLockForReviewSubmission = () =>
            uow.TransportRepo.CurrentAccess = null;

        var service = new ReviewService(uow, timeProvider: new FixedTimeProvider(fixedNow));

        var result = await service.CreateAsync(
            new CreateReviewRequest { TransportId = transportId, Rating = 5, Comment = "Concurrent review" },
            passengerId);

        result.Outcome.Should().Be(ServiceOutcome.NotFound);
        result.ErrorMessage.Should().Be("Ride match not found.");
        uow.TransportRepo.LockForReviewSubmissionCalls.Should().Be(1);
        uow.TransportRepo.GetReviewAccessInfoCalls.Should().Be(2);
        uow.ReviewRepo.AddedReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task ModerationService_DeleteReviewAsync_RecordsModerationMetadataAndSoftDeletes()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 15, 30, 0, TimeSpan.Zero);
        var adminId = Guid.NewGuid();
        var review = new Review(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "Abusive")
        {
            Id = Guid.NewGuid()
        };

        var uow = new StubUnitOfWork(
            new TransportReviewAccessInfo(review.TransportId, ETransportStatus.Completed, review.ReviewerId, review.RevieweeId, fixedNow.UtcDateTime.AddDays(-1)),
            throwUniqueOnSave: false);
        uow.ReviewRepo.PersistedReviews.Add(review);

        var moderationService = new ModerationService(
            uow,
            new NoOpMatchLifecycleService(),
            timeProvider: new FixedTimeProvider(fixedNow));

        var result = await moderationService.DeleteReviewAsync(review.Id, adminId);

        result.IsSuccess.Should().BeTrue();
        review.IsDeleted.Should().BeTrue();
        review.DeletedAt.Should().Be(fixedNow.UtcDateTime);
        review.IsModerated.Should().BeTrue();
        review.ModeratedAt.Should().Be(fixedNow.UtcDateTime);
        review.ModeratedByUserId.Should().Be(adminId);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public bool ThrowOnNotify { get; set; }
        public List<(Guid RecipientUserId, ENotificationType Type, NotificationTemplate Template, string? LinkUrl, Guid? RelatedTransportId)> TemplatedNotifications { get; } = [];

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            if (ThrowOnNotify)
            {
                throw new InvalidOperationException("Simulated notification failure.");
            }

            TemplatedNotifications.Add((recipientUserId, type, notificationTemplate, linkUrl, relatedTransportId));
            return Task.CompletedTask;
        }
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        private readonly bool _throwUniqueOnSave;

        public StubUnitOfWork(TransportReviewAccessInfo access, bool throwUniqueOnSave = true)
        {
            _throwUniqueOnSave = throwUniqueOnSave;
            TransportRepo = new StubTransportRepository(access);
        }

        public StubTransportRepository TransportRepo { get; }
        public StubReviewRepository ReviewRepo { get; } = new();
        public HashSet<Guid> ActiveUserIds { get; set; } = [];
        public List<object> DetachedEntities { get; } = [];
        public int ClearChangeTrackerCalls { get; private set; }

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
        public IReviewRepository Reviews => ReviewRepo;
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => new StubUserRepository(ActiveUserIds);

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) => DetachedEntities.Add(entity);
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (_throwUniqueOnSave)
            {
                throw new UniqueConstraintViolationException(
                    "IX_Reviews_ReviewerId_TransportId",
                    new InvalidOperationException("Simulated concurrent duplicate review."));
            }

            foreach (var added in ReviewRepo.AddedReviews)
            {
                if (added.Id == Guid.Empty)
                {
                    added.Id = Guid.NewGuid();
                }

                if (!ReviewRepo.PersistedReviews.Contains(added))
                {
                    ReviewRepo.PersistedReviews.Add(added);
                }
            }

            return Task.FromResult(ReviewRepo.AddedReviews.Count);
        }

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(
            Func<CancellationToken, Task<ServiceResult>> action,
            CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<ServiceResult<T>>> action,
            CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubReviewRepository : IReviewRepository
    {
        public List<Review> AddedReviews { get; } = [];
        public List<Review> PersistedReviews { get; } = [];
        public bool? LastIncludeReviewerLastName { get; private set; }
        public ReviewRoleFilter? LastRoleFilter { get; private set; }

        public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult(PersistedReviews.Any(r => !r.IsDeleted && r.ReviewerId == reviewerId && r.TransportId == transportId));

        public Task<(bool HasActiveReview, bool HasModeratedReview)> GetSubmissionBlockStateAsync(
            Guid reviewerId,
            Guid transportId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult((
                HasActiveReview: PersistedReviews.Any(r => !r.IsDeleted && r.ReviewerId == reviewerId && r.TransportId == transportId),
                HasModeratedReview: PersistedReviews.Any(r => r.IsModerated && r.ReviewerId == reviewerId && r.TransportId == transportId)));

        public Task<Review?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(PersistedReviews.FirstOrDefault(r => !r.IsDeleted && r.Id == id));

        public Task<Review?> GetCounterpartReviewForTransportAsync(Guid transportId, Guid actingReviewerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(PersistedReviews.FirstOrDefault(r => !r.IsDeleted && r.TransportId == transportId && r.ReviewerId != actingReviewerId));

        public Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            var r = PersistedReviews.FirstOrDefault(x => x.Id == id);
            return Task.FromResult(r == null
                ? null
                : new ReviewModel
                {
                    Id = r.Id,
                    TransportId = r.TransportId,
                    ReviewerId = r.ReviewerId,
                    ReviewerName = string.Empty,
                    RevieweeId = r.RevieweeId,
                    Rating = r.Rating,
                    Comment = r.Comment,
                    IsPublished = r.IsPublished,
                    PublishedAt = r.PublishedAt,
                    CreatedAt = r.CreatedAt
                });
        }

        public Task<UserRatingSummaryModel> GetSummaryForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default)
        {
            LastIncludeReviewerLastName = includeReviewerLastName;
            LastRoleFilter = role;
            return Task.FromResult(new UserRatingSummaryModel
            {
                Page = page,
                PageSize = pageSize
            });
        }

        public Task<PagedResult<ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Review Add(Review review)
        {
            AddedReviews.Add(review);
            return review;
        }
    }

    private sealed class StubUserRepository(HashSet<Guid> activeUserIds) : IUserRepository
    {
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(activeUserIds.Contains(userId));
    }

    private sealed class StubTransportRepository : ITransportRepository
    {
        public StubTransportRepository(TransportReviewAccessInfo access)
        {
            CurrentAccess = access;
        }

        public TransportReviewAccessInfo? CurrentAccess { get; set; }
        public Action? OnLockForReviewSubmission { get; set; }
        public int LockForReviewSubmissionCalls { get; private set; }
        public int GetReviewAccessInfoCalls { get; private set; }

        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
        {
            GetReviewAccessInfoCalls++;
            return Task.FromResult<TransportReviewAccessInfo?>(CurrentAccess?.Id == id ? CurrentAccess : null);
        }

        public Task LockForReviewSubmissionAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            LockForReviewSubmissionCalls++;
            OnLockForReviewSubmission?.Invoke();
            return Task.CompletedTask;
        }

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport transport) => throw new NotSupportedException();

        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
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