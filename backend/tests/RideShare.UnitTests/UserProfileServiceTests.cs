using FluentAssertions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class UserProfileServiceTests
{
    [Fact]
    public async Task GetPublicProfileAsync_ReturnsNotFound_WhenIdIsEmptyOrUserMissing()
    {
        var uow = new StubUnitOfWork();
        var service = new UserProfileService(uow);

        var emptyResult = await service.GetPublicProfileAsync(Guid.Empty);
        emptyResult.Outcome.Should().Be(ServiceOutcome.NotFound);

        var missingResult = await service.GetPublicProfileAsync(Guid.NewGuid());
        missingResult.Outcome.Should().Be(ServiceOutcome.NotFound);
    }

    [Fact]
    public async Task GetPublicProfileAsync_NormalizesPagination_AndSkipsPagedReviewQueryWhenReviewCountIsZero()
    {
        var userId = Guid.NewGuid();
        var createdAt = new DateTime(2025, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        var uow = new StubUnitOfWork
        {
            UserInfo = new PublicUserBasicInfo(userId, "Mari", createdAt, true),
            CompletedRides = 4,
            ReliabilityMetrics = new UserReliabilityMetrics(3, 1, 1, 0, 80.0, 14),
            RatingStats = (null, 0)
        };
        var service = new UserProfileService(uow);

        var result = await service.GetPublicProfileAsync(userId, page: -3, pageSize: 500);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.FirstName.Should().Be("Mari");
        result.Data.MemberSince.Should().Be(createdAt);
        result.Data.EmailConfirmed.Should().BeTrue();
        result.Data.CompletedRidesCount.Should().Be(4);
        result.Data.DriverCompletedRidesCount.Should().Be(3);
        result.Data.PassengerCompletedRidesCount.Should().Be(1);
        result.Data.AcceptedCancellationCount.Should().Be(1);
        result.Data.LateCancellationCount.Should().Be(0);
        result.Data.ReliableCompletionRatePercent.Should().Be(80.0);
        result.Data.MedianResponseMinutes.Should().Be(14);
        result.Data.AverageRating.Should().BeNull();
        result.Data.ReviewCount.Should().Be(0);
        result.Data.RecentReviews.Page.Should().Be(1);
        result.Data.RecentReviews.PageSize.Should().Be(PaginationParams.MaxPageSize);
        result.Data.RecentReviews.Items.Should().BeEmpty();
        uow.ReviewRepo.PagedCalls.Should().Be(0);
    }

    [Fact]
    public async Task GetPublicProfileAsync_MasksReviewerLastNameOnlyForAnonymousCallers()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork
        {
            UserInfo = new PublicUserBasicInfo(userId, "Mari", DateTime.UtcNow.AddDays(-10), true),
            RatingStats = (5.0, 1)
        };
        var service = new UserProfileService(uow);

        var anonResult = await service.GetPublicProfileAsync(userId, viewerUserId: null);
        anonResult.Outcome.Should().Be(ServiceOutcome.Success);
        uow.ReviewRepo.LastIncludeReviewerLastName.Should().BeFalse();

        var authResult = await service.GetPublicProfileAsync(userId, viewerUserId: Guid.NewGuid());
        authResult.Outcome.Should().Be(ServiceOutcome.Success);
        uow.ReviewRepo.LastIncludeReviewerLastName.Should().BeTrue();
    }

    [Fact]
    public async Task GetPublicProfileAsync_ExposesRoleSplitRatings_AndForwardsRoleFilterAndSkipsPagedWhenFilteredCountIsZero()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork
        {
            UserInfo = new PublicUserBasicInfo(userId, "Mari", DateTime.UtcNow.AddDays(-10), true),
            RoleSplitRatingStats = new UserRatingStats(4.7, 3, 4.7, 3, null, 0)
        };
        var service = new UserProfileService(uow);

        var driverResult = await service.GetPublicProfileAsync(userId, page: 1, pageSize: 10, role: ReviewRoleFilter.Driver);
        driverResult.Outcome.Should().Be(ServiceOutcome.Success);
        driverResult.Data!.AverageRating.Should().Be(4.7);
        driverResult.Data.ReviewCount.Should().Be(3);
        driverResult.Data.DriverAverageRating.Should().Be(4.7);
        driverResult.Data.DriverReviewCount.Should().Be(3);
        driverResult.Data.PassengerAverageRating.Should().BeNull();
        driverResult.Data.PassengerReviewCount.Should().Be(0);
        uow.ReviewRepo.LastRoleFilter.Should().Be(ReviewRoleFilter.Driver);
        uow.ReviewRepo.PagedCalls.Should().Be(1);

        var passengerResult = await service.GetPublicProfileAsync(userId, page: 1, pageSize: 10, role: ReviewRoleFilter.Passenger);
        passengerResult.Outcome.Should().Be(ServiceOutcome.Success);
        passengerResult.Data!.AverageRating.Should().Be(4.7);
        passengerResult.Data.ReviewCount.Should().Be(3);
        passengerResult.Data.RecentReviews.Items.Should().BeEmpty();
        passengerResult.Data.RecentReviews.TotalCount.Should().Be(0);
        uow.ReviewRepo.PagedCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetPublicProfileAsync_ExposesTravelerAttributes_EvenWithZeroReviews()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork
        {
            UserInfo = new PublicUserBasicInfo(
                userId,
                "Mari",
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                true,
                AvatarUrl: null,
                Bio: "Friendly morning commuter",
                Chattiness: EChattiness.Quiet,
                MusicPreference: EMusicPreference.NoMusic,
                SpokenLanguages: ["et", "en"]),
            RatingStats = (null, 0)
        };
        var service = new UserProfileService(uow);

        var result = await service.GetPublicProfileAsync(userId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.ReviewCount.Should().Be(0);
        result.Data.Bio.Should().Be("Friendly morning commuter");
        result.Data.Chattiness.Should().Be("Quiet");
        result.Data.MusicPreference.Should().Be("NoMusic");
        result.Data.SpokenLanguages.Should().Equal("et", "en");
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public PublicUserBasicInfo? UserInfo { get; set; }
        public int CompletedRides { get; set; }
        public UserReliabilityMetrics ReliabilityMetrics { get; set; } = UserReliabilityMetrics.Empty;
        public (double? AverageRating, int ReviewCount) RatingStats { get; set; }
        public UserRatingStats? RoleSplitRatingStats { get; set; }
        public StubReviewRepository ReviewRepo { get; } = new();

        public IUserRepository Users => new StubUserRepository(UserInfo);
        public ITransportRepository Transports => new StubTransportRepository(CompletedRides, ReliabilityMetrics);
        public IReviewRepository Reviews => RoleSplitRatingStats != null
            ? ReviewRepo.WithRoleSplitStats(RoleSplitRatingStats)
            : ReviewRepo.WithStats(RatingStats);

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
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubUserRepository(PublicUserBasicInfo? info) : IUserRepository
    {
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(info != null && info.Id == userId ? info : null);
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubTransportRepository(int completedRides, UserReliabilityMetrics reliabilityMetrics) : ITransportRepository
    {
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(completedRides);

        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
        public Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(reliabilityMetrics);
        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryReportNoShowAsync(Transport transport, RideShare.Domain.Enums.ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<RideShare.Domain.Enums.ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, RideShare.Domain.Enums.ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, RideShare.Domain.Enums.ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, RideShare.Domain.Enums.ETransportStatus expectedStatus, RideShare.Domain.Enums.ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport transport) => throw new NotSupportedException();

        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubReviewRepository : IReviewRepository
    {
        private (double? AverageRating, int ReviewCount) _stats;
        private UserRatingStats? _roleSplitStats;
        public int PagedCalls { get; private set; }
        public bool? LastIncludeReviewerLastName { get; private set; }
        public ReviewRoleFilter? LastRoleFilter { get; private set; }

        public StubReviewRepository WithStats((double? AverageRating, int ReviewCount) stats)
        {
            _stats = stats;
            return this;
        }

        public StubReviewRepository WithRoleSplitStats(UserRatingStats stats)
        {
            _roleSplitStats = stats;
            _stats = (stats.AverageRating, stats.ReviewCount);
            return this;
        }

        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_stats);

        public Task<UserRatingStats> GetRoleSplitRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_roleSplitStats ?? new UserRatingStats(_stats.AverageRating, _stats.ReviewCount, null, 0, null, 0));

        public Task<PagedResult<ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default)
        {
            PagedCalls++;
            LastIncludeReviewerLastName = includeReviewerLastName;
            LastRoleFilter = role;
            return Task.FromResult(new PagedResult<ReviewModel> { Page = page, PageSize = pageSize });
        }

        public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserRatingSummaryModel> GetSummaryForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Review Add(Review review) => throw new NotSupportedException();
    }
}