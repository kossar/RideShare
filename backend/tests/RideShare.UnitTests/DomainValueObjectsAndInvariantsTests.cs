using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using Xunit;

namespace RideShare.UnitTests;

public class DomainValueObjectsAndInvariantsTests
{
    [Theory]
    [InlineData(-90.0, -180.0)]
    [InlineData(90.0, 180.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(59.437, 24.7536)]
    public void GeoPoint_Create_AcceptsValidCoordinates(double lat, double lng)
    {
        var point = GeoPoint.Create(lat, lng);

        point.Latitude.Should().Be(lat);
        point.Longitude.Should().Be(lng);
    }

    [Theory]
    [InlineData(-90.0001, 24.7536)]
    [InlineData(90.0001, 24.7536)]
    [InlineData(double.NaN, 24.7536)]
    [InlineData(double.PositiveInfinity, 24.7536)]
    [InlineData(59.437, -180.0001)]
    [InlineData(59.437, 180.0001)]
    [InlineData(59.437, double.NaN)]
    [InlineData(59.437, double.NegativeInfinity)]
    public void GeoPoint_Create_RejectsOutOfRangeOrNonFiniteCoordinates(double lat, double lng)
    {
        var act = () => GeoPoint.Create(lat, lng);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void GeoPoint_FromNullable_HandlesNullPairsAndRejectsHalfCoordinates()
    {
        GeoPoint.FromNullable(null, null).Should().BeNull();

        var valid = GeoPoint.FromNullable(58.378, 26.729);
        valid.Should().Be(GeoPoint.Create(58.378, 26.729));

        ((Action)(() => GeoPoint.FromNullable(58.378, null))).Should().Throw<ArgumentException>();
        ((Action)(() => GeoPoint.FromNullable(null, 26.729))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Location_CreateSnapshotCopyForUser_ClonesCoordinatesByValue()
    {
        var source = new Location
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1",
            Coordinates = GeoPoint.Create(59.437, 24.7536),
            IsSnapshot = false
        };

        var copy = source.CreateSnapshotCopyForUser(Guid.NewGuid());

        copy.IsSnapshot.Should().BeTrue();
        copy.Coordinates.Should().Be(source.Coordinates);
        copy.Coordinates.Should().NotBeSameAs(source.Coordinates);
    }

    [Fact]
    public void InstantBookPolicy_Create_NormalizesRestrictionsWhenDisabledAndValidatesMinRating()
    {
        var disabled = InstantBookPolicy.Create(
            enabled: false,
            verifiedOnly: true,
            excludeRecentNoShows: true,
            minRating: 4.5m);

        disabled.Should().Be(InstantBookPolicy.Disabled);
        disabled.Enabled.Should().BeFalse();
        disabled.VerifiedOnly.Should().BeFalse();
        disabled.ExcludeRecentNoShows.Should().BeFalse();
        disabled.MinRating.Should().BeNull();

        var enabled = InstantBookPolicy.Create(true, true, true, 4.5m);
        enabled.Enabled.Should().BeTrue();
        enabled.VerifiedOnly.Should().BeTrue();
        enabled.ExcludeRecentNoShows.Should().BeTrue();
        enabled.MinRating.Should().Be(4.5m);

        InstantBookPolicy.Create(true, minRating: 1.0m).MinRating.Should().Be(1.0m);
        InstantBookPolicy.Create(true, minRating: 5.0m).MinRating.Should().Be(5.0m);

        ((Action)(() => InstantBookPolicy.Create(true, minRating: 0.9m))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => InstantBookPolicy.Create(true, minRating: 5.1m))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void TransportOffer_ConfigureInstantBook_ZerosRestrictionFieldsWhenDisabled()
    {
        var offer = new TransportOffer { UserId = Guid.NewGuid() };

        offer.ConfigureInstantBook(enabled: true, verifiedOnly: true, excludeRecentNoShows: true, minRating: 4.2m);
        offer.InstantBookEnabled.Should().BeTrue();
        offer.InstantBookVerifiedOnly.Should().BeTrue();
        offer.InstantBookExcludeRecentNoShows.Should().BeTrue();
        offer.InstantBookMinRating.Should().Be(4.2m);

        offer.ConfigureInstantBook(enabled: false, verifiedOnly: true, excludeRecentNoShows: true, minRating: 4.9m);
        offer.InstantBookEnabled.Should().BeFalse();
        offer.InstantBookVerifiedOnly.Should().BeFalse();
        offer.InstantBookExcludeRecentNoShows.Should().BeFalse();
        offer.InstantBookMinRating.Should().BeNull();
        offer.GetInstantBookPolicy().Should().Be(InstantBookPolicy.Disabled);
    }

    [Fact]
    public void AlertDateWindow_Create_EnforcesOrderingAndTiesWholeDayToPresentToDate()
    {
        var unbounded = AlertDateWindow.Create(null, null, isToDateWholeDay: false);
        unbounded.Should().Be(AlertDateWindow.Unbounded);

        ((Action)(() => AlertDateWindow.Create(null, null, isToDateWholeDay: true))).Should().Throw<ArgumentException>();
        ((Action)(() => AlertDateWindow.Create(new DateTime(2027, 5, 10, 0, 0, 0, DateTimeKind.Utc), null, isToDateWholeDay: true)))
            .Should().Throw<ArgumentException>();

        var day1 = new DateTime(2027, 5, 10, 0, 0, 0, DateTimeKind.Utc);
        var day2 = new DateTime(2027, 5, 11, 0, 0, 0, DateTimeKind.Utc);
        ((Action)(() => AlertDateWindow.Create(day2, day1, isToDateWholeDay: false))).Should().Throw<ArgumentException>();

        var exactEqual = AlertDateWindow.Create(day1, day1, isToDateWholeDay: false);
        exactEqual.FromDate.Should().Be(day1);
        exactEqual.ToDate.Should().Be(day1);
        exactEqual.IsToDateWholeDay.Should().BeFalse();

        // FromDate later on the same day is valid when ToDate is whole-day
        var sameDayAfternoon = new DateTime(2027, 5, 10, 14, 0, 0, DateTimeKind.Utc);
        var sameDayWhole = AlertDateWindow.Create(sameDayAfternoon, day1, isToDateWholeDay: true);
        sameDayWhole.IsToDateWholeDay.Should().BeTrue();

        // FromDate on the following day (at/after exclusive end) is rejected
        ((Action)(() => AlertDateWindow.Create(day2, day1, isToDateWholeDay: true))).Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("Offer", EAlertAdType.Offer)]
    [InlineData(" need ", EAlertAdType.Need)]
    [InlineData("ANY", EAlertAdType.Any)]
    public void SavedAlert_ParseAdType_ParsesAllowedValues(string raw, EAlertAdType expected)
    {
        SavedAlert.ParseAdType(raw).Should().Be(expected);
        SavedAlertService.ParseAdType(raw).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Unknown")]
    [InlineData("0")]
    public void SavedAlert_ParseAdType_RejectsInvalidValuesInsteadOfDefaultingToOffer(string? raw)
    {
        ((Action)(() => SavedAlert.ParseAdType(raw))).Should().Throw<ArgumentException>();
        ((Action)(() => SavedAlertService.ParseAdType(raw))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task SavedAlertService_CreateAndUpdate_RejectInvalidAdTypeWithBadRequest()
    {
        var service = new SavedAlertService(
            new StubSavedAlertUnitOfWork(),
            new NoOpNotificationService(),
            NullLogger<SavedAlertService>.Instance);

        var createResult = await service.CreateAsync(
            new CreateSavedAlertRequest { AdType = "Bogus", OriginCity = "Tallinn" },
            Guid.NewGuid());
        createResult.Outcome.Should().Be(ServiceOutcome.BadRequest);

        var updateResult = await service.UpdateAsync(
            Guid.NewGuid(),
            new UpdateSavedAlertRequest { AdType = "Invalid", OriginCity = "Tallinn" },
            Guid.NewGuid());
        updateResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
    }

    [Fact]
    public void UserBlock_Create_RejectsEmptyIdsAndSelfBlock()
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();

        ((Action)(() => UserBlock.Create(Guid.Empty, userB))).Should().Throw<ArgumentException>();
        ((Action)(() => UserBlock.Create(userA, Guid.Empty))).Should().Throw<ArgumentException>();
        ((Action)(() => UserBlock.Create(userA, userA))).Should().Throw<ArgumentException>();

        var block = UserBlock.Create(userA, userB);
        block.BlockerId.Should().Be(userA);
        block.BlockedUserId.Should().Be(userB);
    }

    [Fact]
    public void Review_Create_RejectsEmptyIdsSelfReviewAndOutOfRangeRating()
    {
        var reviewerId = Guid.NewGuid();
        var revieweeId = Guid.NewGuid();
        var transportId = Guid.NewGuid();

        ((Action)(() => Review.Create(Guid.Empty, revieweeId, transportId, 5))).Should().Throw<ArgumentException>();
        ((Action)(() => Review.Create(reviewerId, Guid.Empty, transportId, 5))).Should().Throw<ArgumentException>();
        ((Action)(() => Review.Create(reviewerId, revieweeId, Guid.Empty, 5))).Should().Throw<ArgumentException>();
        ((Action)(() => Review.Create(reviewerId, reviewerId, transportId, 5))).Should().Throw<ArgumentException>();
        ((Action)(() => Review.Create(reviewerId, revieweeId, transportId, 0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => Review.Create(reviewerId, revieweeId, transportId, 6))).Should().Throw<ArgumentOutOfRangeException>();

        var review = Review.Create(reviewerId, revieweeId, transportId, 5, "  Great ride  ");
        review.Rating.Should().Be(5);
        review.Comment.Should().Be("Great ride");

        var blankCommentReview = Review.Create(reviewerId, revieweeId, transportId, 1, "   ");
        blankCommentReview.Comment.Should().BeNull();
    }

    [Fact]
    public void IdempotencyRecord_EnforcesInProgressAndMarkCompletedInvariants()
    {
        var now = new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
        var recordId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        ((Action)(() => IdempotencyRecord.CreateInProgress(
            Guid.Empty, userId, "POST", "/api/v1/vehicles", "k1", "h1", now, now.AddHours(1))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => IdempotencyRecord.CreateInProgress(
            recordId, Guid.Empty, "POST", "/api/v1/vehicles", "k1", "h1", now, now.AddHours(1))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => IdempotencyRecord.CreateInProgress(
            recordId, userId, "", "/api/v1/vehicles", "k1", "h1", now, now.AddHours(1))))
            .Should().Throw<ArgumentException>();

        var record = IdempotencyRecord.CreateInProgress(
            recordId,
            userId,
            "POST",
            "/api/v1/vehicles",
            "key-1",
            "hash-1",
            now,
            now.AddHours(1));

        record.IsCompleted.Should().BeFalse();
        record.ResponseStatusCode.Should().BeNull();
        record.ResponseContentType.Should().BeNull();

        ((Action)(() => record.MarkCompleted(99, "application/json", "{}", null, now.AddHours(24))))
            .Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => record.MarkCompleted(600, "application/json", "{}", null, now.AddHours(24))))
            .Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => record.MarkCompleted(201, "   ", "{}", null, now.AddHours(24))))
            .Should().Throw<ArgumentException>();

        record.MarkCompleted(201, " application/json; charset=utf-8 ", "{\"id\":\"1\"}", " /api/v1/vehicles/1 ", now.AddHours(24));

        record.IsCompleted.Should().BeTrue();
        record.ResponseStatusCode.Should().Be(201);
        record.ResponseContentType.Should().Be("application/json; charset=utf-8");
        record.ResponseBody.Should().Be("{\"id\":\"1\"}");
        record.LocationHeader.Should().Be("/api/v1/vehicles/1");
        record.ExpiresAtUtc.Should().Be(now.AddHours(24));
    }

    [Fact]
    public void RefreshToken_EnforcesCreationAndRevokeInvariants()
    {
        var now = new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();

        ((Action)(() => RefreshToken.Create(Guid.Empty, userId, familyId, "hash", now.AddDays(30))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => RefreshToken.Create(id, Guid.Empty, familyId, "hash", now.AddDays(30))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => RefreshToken.Create(id, userId, Guid.Empty, "hash", now.AddDays(30))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => RefreshToken.Create(id, userId, familyId, "   ", now.AddDays(30))))
            .Should().Throw<ArgumentException>();

        var token = RefreshToken.Create(id, userId, familyId, "hash-1", now.AddDays(30), "  Chrome  ");
        token.DeviceName.Should().Be("Chrome");
        token.RevokedAt.Should().BeNull();
        token.ReplacedByTokenHash.Should().BeNull();

        ((Action)(() => token.Revoke(now, "   "))).Should().Throw<ArgumentException>();

        token.Revoke(now, "hash-2");
        token.RevokedAt.Should().Be(now);
        token.ReplacedByTokenHash.Should().Be("hash-2");

        ((Action)(() => token.Revoke(now.AddSeconds(1)))).Should().Throw<InvalidOperationException>();
    }

    private sealed class NoOpNotificationService : INotificationService
    {
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubSavedAlertUnitOfWork : IUnitOfWork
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
}