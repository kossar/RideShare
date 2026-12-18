using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class AccountRefactoringTests
{
    [Fact]
    public void JwtOptions_ResolvesExpirationsAndGraceWindow_WithLegacyAndBoundsFallbacks()
    {
        var explicitOptions = new JwtOptions
        {
            AccessTokenExpireMinutes = 25,
            ExpireDays = 7,
            RefreshTokenExpireDays = 45,
            RefreshGraceWindowSeconds = 12
        };
        explicitOptions.ResolveAccessTokenExpireMinutes().Should().Be(25);
        explicitOptions.ResolveRefreshTokenExpireDays().Should().Be(45);
        explicitOptions.ResolveRefreshGraceWindow().Should().Be(TimeSpan.FromSeconds(12));

        var legacyOptions = new JwtOptions
        {
            AccessTokenExpireMinutes = 0,
            ExpireDays = 2,
            RefreshTokenExpireDays = -1,
            RefreshGraceWindowSeconds = -5
        };
        legacyOptions.ResolveAccessTokenExpireMinutes().Should().Be(2 * 24 * 60);
        legacyOptions.ResolveRefreshTokenExpireDays().Should().Be(JwtOptions.DefaultRefreshTokenExpireDays);
        legacyOptions.ResolveRefreshGraceWindow().Should().Be(TimeSpan.Zero);

        var defaultOptions = new JwtOptions();
        defaultOptions.ResolveAccessTokenExpireMinutes().Should().Be(JwtOptions.DefaultAccessTokenExpireMinutes);
        defaultOptions.ResolveRefreshTokenExpireDays().Should().Be(JwtOptions.DefaultRefreshTokenExpireDays);
        defaultOptions.ResolveRefreshGraceWindow().Should().Be(TimeSpan.FromSeconds(JwtOptions.DefaultRefreshGraceWindowSeconds));
    }

    [Fact]
    public async Task JwtTokenService_UsesInjectedTimeProviderAndIncludesSessionClaim()
    {
        var fixedNow = new DateTimeOffset(2026, 5, 10, 14, 30, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "driver@rideshare.ee",
            UserName = "driver@rideshare.ee",
            FirstName = "Kadri",
            LastName = "Kask",
            SecurityStamp = "stamp-1"
        };
        var userManager = new StubUserManager(user, ["Admin"]);
        var signInManager = new StubSignInManager(userManager);
        var options = Options.Create(new JwtOptions
        {
            Key = "TestJwtSigningKeyWithAtLeast32CharactersForHmacSha256!",
            Issuer = "https://rideshare.test",
            AccessTokenExpireMinutes = 20,
            RefreshTokenExpireDays = 14,
            RefreshGraceWindowSeconds = 45
        });

        var tokenService = new JwtTokenService(signInManager, userManager, options, timeProvider);
        var sessionId = Guid.NewGuid();
        var rawRefresh = tokenService.GenerateRefreshToken();

        rawRefresh.Should().NotBeNullOrWhiteSpace();
        tokenService.HashRefreshToken(rawRefresh).Should().HaveLength(64);
        tokenService.GetRefreshTokenExpirationUtc(fixedNow.UtcDateTime).Should().Be(fixedNow.UtcDateTime.AddDays(14));
        tokenService.GetRefreshGraceWindow().Should().Be(TimeSpan.FromSeconds(45));

        var jwtResponse = await tokenService.GenerateJwtResponseAsync(user.Id, sessionId, rawRefresh);

        jwtResponse.ExpiresAt.Should().Be(fixedNow.UtcDateTime.AddMinutes(20));
        jwtResponse.Roles.Should().BeEquivalentTo(["Admin"]);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwtResponse.Token);
        parsed.Claims.Should().Contain(c => c.Type == AuthClaimTypes.SessionId && c.Value == sessionId.ToString());
        parsed.Audiences.Should().Contain("https://rideshare.test");
        parsed.ValidTo.Should().BeCloseTo(fixedNow.UtcDateTime.AddMinutes(20), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void JwtOptions_ResolveAudience_UsesConfiguredAudienceOrFallsBackToIssuer()
    {
        var configured = new JwtOptions
        {
            Issuer = "rideshare.ee",
            Audience = "rideshare.mobile"
        };
        configured.ResolveAudience().Should().Be("rideshare.mobile");

        var blank = new JwtOptions
        {
            Issuer = "rideshare.ee",
            Audience = "   "
        };
        blank.ResolveAudience().Should().Be("rideshare.ee");

        var missing = new JwtOptions
        {
            Issuer = "rideshare.ee",
            Audience = null
        };
        missing.ResolveAudience().Should().Be("rideshare.ee");

        JwtOptions.ResolveAudience("rideshare.ee", "rideshare.api").Should().Be("rideshare.api");
        JwtOptions.ResolveAudience("rideshare.ee", "").Should().Be("rideshare.ee");
    }

    [Fact]
    public async Task JwtTokenService_UsesConfiguredAudience_WhenDistinctFromIssuer()
    {
        var fixedNow = new DateTimeOffset(2026, 5, 10, 14, 30, 0, TimeSpan.Zero);
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "mobile@rideshare.ee",
            UserName = "mobile@rideshare.ee",
            FirstName = "Mari",
            LastName = "Tamm",
            SecurityStamp = "stamp-2"
        };
        var userManager = new StubUserManager(user, ["User"]);
        var signInManager = new StubSignInManager(userManager);
        var options = Options.Create(new JwtOptions
        {
            Key = "TestJwtSigningKeyWithAtLeast32CharactersForHmacSha256!",
            Issuer = "rideshare.ee",
            Audience = "rideshare.mobile"
        });

        var tokenService = new JwtTokenService(signInManager, userManager, options, new FixedTimeProvider(fixedNow));
        var jwtResponse = await tokenService.GenerateJwtResponseAsync(user.Id, Guid.NewGuid(), "refresh-token");

        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwtResponse.Token);
        parsed.Issuer.Should().Be("rideshare.ee");
        parsed.Audiences.Should().ContainSingle().Which.Should().Be("rideshare.mobile");
    }

    [Fact]
    public async Task SessionRevocationService_RevokesTokensDevicesAndRealtimeConnections()
    {
        var fixedNow = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var uow = new RecordingUnitOfWork { TrackTransactionEvents = true };
        var realtime = new RecordingRealtimeRevoker(uow.EventLog);
        var logger = new RecordingLogger<SessionRevocationService>();
        var service = new SessionRevocationService(uow, realtime, timeProvider, logger);
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();

        await service.RevokeSessionFamilyAsync(userId, familyId);
        uow.RefreshTokenRepo.RevokedFamilies.Should().ContainSingle().Which.Should().Be((familyId, userId, fixedNow.UtcDateTime));
        uow.DeviceRepo.SoftDeletedFamilies.Should().ContainSingle().Which.Should().Be((userId, familyId, fixedNow.UtcDateTime));
        realtime.DisconnectedSessions.Should().ContainSingle().Which.Should().Be((userId, familyId));
        uow.CommittedCount.Should().Be(1);
        uow.RolledBackCount.Should().Be(0);
        uow.EventLog.Should().Equal(
            "tx:begin",
            "tokens:revoke-family",
            "devices:soft-delete-family",
            "uow:save-changes",
            "tx:commit",
            "realtime:disconnect-session");

        uow.EventLog.Clear();
        await service.RevokeOtherSessionsAsync(userId, familyId);
        uow.RefreshTokenRepo.RevokedOtherFamilies.Should().ContainSingle().Which.Should().Be((userId, familyId, fixedNow.UtcDateTime));
        uow.DeviceRepo.SoftDeletedOtherFamilies.Should().ContainSingle().Which.Should().Be((userId, familyId, fixedNow.UtcDateTime));
        realtime.DisconnectedOtherSessions.Should().ContainSingle().Which.Should().Be((userId, familyId));
        uow.CommittedCount.Should().Be(2);
        uow.RolledBackCount.Should().Be(0);
        uow.EventLog.Should().Equal(
            "tx:begin",
            "tokens:revoke-other-families",
            "devices:soft-delete-other-families",
            "uow:save-changes",
            "tx:commit",
            "realtime:disconnect-other-sessions");

        uow.EventLog.Clear();
        await service.RevokeAllUserSessionsAsync(userId);
        uow.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be((userId, fixedNow.UtcDateTime));
        uow.DeviceRepo.SoftDeletedAllUsers.Should().ContainSingle().Which.Should().Be((userId, fixedNow.UtcDateTime));
        realtime.DisconnectedUsers.Should().ContainSingle().Which.Should().Be(userId);
        uow.CommittedCount.Should().Be(3);
        uow.RolledBackCount.Should().Be(0);
        uow.EventLog.Should().Equal(
            "tx:begin",
            "tokens:revoke-all",
            "devices:soft-delete-all",
            "uow:save-changes",
            "tx:commit",
            "realtime:disconnect-user");

        realtime.ThrowOnDisconnectUser = true;
        await service.DisconnectUserSafelyAsync(userId);
        logger.WarningMessages.Should().ContainSingle(m => m.Contains(userId.ToString()));
    }

    [Fact]
    public async Task SessionRevocationService_RollsBackTransactionAndSkipsRealtimeDisconnect_WhenDeviceSoftDeleteFails()
    {
        var fixedNow = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var uow = new RecordingUnitOfWork { TrackTransactionEvents = true };
        uow.DeviceRepo.ThrowOnSoftDelete = true;
        var realtime = new RecordingRealtimeRevoker(uow.EventLog);
        var service = new SessionRevocationService(uow, realtime, timeProvider);
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();

        await FluentActions.Invoking(() => service.RevokeSessionFamilyAsync(userId, familyId))
            .Should().ThrowAsync<InvalidOperationException>();
        uow.EventLog.Should().Equal("tx:begin", "tokens:revoke-family", "devices:soft-delete-family", "tx:rollback");

        uow.EventLog.Clear();
        await FluentActions.Invoking(() => service.RevokeOtherSessionsAsync(userId, familyId))
            .Should().ThrowAsync<InvalidOperationException>();
        uow.EventLog.Should().Equal("tx:begin", "tokens:revoke-other-families", "devices:soft-delete-other-families", "tx:rollback");

        uow.EventLog.Clear();
        await FluentActions.Invoking(() => service.RevokeAllUserSessionsAsync(userId))
            .Should().ThrowAsync<InvalidOperationException>();
        uow.EventLog.Should().Equal("tx:begin", "tokens:revoke-all", "devices:soft-delete-all", "tx:rollback");

        uow.CommittedCount.Should().Be(0);
        uow.RolledBackCount.Should().Be(3);
        realtime.DisconnectedSessions.Should().BeEmpty();
        realtime.DisconnectedOtherSessions.Should().BeEmpty();
        realtime.DisconnectedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_UsesResultAwareRollbackOnGatewayFailure_AndSessionRevocationOnSuccess()
    {
        var fixedNow = new DateTimeOffset(2026, 6, 2, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var adminId = Guid.NewGuid();
        var targetId = Guid.NewGuid();

        // Failure case: gateway returns BadRequest -> transaction rolls back without LockUserRollbackException
        var uowFail = new RecordingUnitOfWork();
        var lifecycleFail = new MatchLifecycleService(uowFail, new StubNotificationService(), timeProvider: timeProvider);
        var revokerFail = new RecordingRealtimeRevoker();
        var sessionRevocationFail = new SessionRevocationService(uowFail, revokerFail, timeProvider);
        var gatewayFail = new StubIdentityAdminGateway(
            ServiceResult.BadRequest<AdminUserModel>("Cannot lock an Admin account."));
        var moderationFail = new ModerationService(
            uowFail,
            lifecycleFail,
            sessionRevocationService: sessionRevocationFail,
            timeProvider: timeProvider,
            identityAdminGateway: gatewayFail);

        var failResult = await moderationFail.LockUserAsync(targetId, adminId);

        failResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        failResult.Errors.Should().ContainSingle().Which.Should().Be("Cannot lock an Admin account.");
        uowFail.RolledBackCount.Should().Be(1);
        uowFail.CommittedCount.Should().Be(0);
        uowFail.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        uowFail.DeviceRepo.SoftDeletedAllUsers.Should().BeEmpty();
        uowFail.TripShareRepo.RevokedAllUsers.Should().BeEmpty();
        uowFail.OfferRepo.ClearedLiveLocationUsers.Should().BeEmpty();
        revokerFail.DisconnectedUsers.Should().BeEmpty();

        // Success case: commits and delegates persistence + safe SignalR disconnect to ISessionRevocationService
        var uowOk = new RecordingUnitOfWork();
        var lifecycleOk = new MatchLifecycleService(uowOk, new StubNotificationService(), timeProvider: timeProvider);
        var revokerOk = new RecordingRealtimeRevoker { ThrowOnDisconnectUser = true };
        var revocationLogger = new RecordingLogger<SessionRevocationService>();
        var sessionRevocationOk = new SessionRevocationService(uowOk, revokerOk, timeProvider, revocationLogger);
        var gatewayOk = new StubIdentityAdminGateway(ServiceResult.Ok(new AdminUserModel
        {
            Id = targetId,
            Email = "locked@rideshare.ee",
            FirstName = "Locked",
            LastName = "User",
            IsLockedOut = true
        }));
        var moderationOk = new ModerationService(
            uowOk,
            lifecycleOk,
            sessionRevocationService: sessionRevocationOk,
            timeProvider: timeProvider,
            identityAdminGateway: gatewayOk);

        var okResult = await moderationOk.LockUserAsync(targetId, adminId);

        okResult.Outcome.Should().Be(ServiceOutcome.Success);
        uowOk.CommittedCount.Should().Be(2);
        uowOk.RolledBackCount.Should().Be(0);
        uowOk.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be((targetId, fixedNow.UtcDateTime));
        uowOk.DeviceRepo.SoftDeletedAllUsers.Should().ContainSingle().Which.Should().Be((targetId, fixedNow.UtcDateTime));
        uowOk.TripShareRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be((targetId, fixedNow.UtcDateTime));
        uowOk.OfferRepo.ClearedLiveLocationUsers.Should().ContainSingle().Which.Should().Be((targetId, fixedNow.UtcDateTime));
        revocationLogger.WarningMessages.Should().ContainSingle(m => m.Contains(targetId.ToString()));
    }

    [Fact]
    public async Task MatchLifecycleService_UsesInjectedTimeProvider_ForCancellationTimestamps()
    {
        var fixedNow = new DateTimeOffset(2026, 7, 15, 8, 45, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var uow = new RecordingUnitOfWork();
        var notifier = new RecordingRealtimeNotifier();
        var service = new MatchLifecycleService(
            uow,
            new StubNotificationService(),
            notifier,
            NullLogger<MatchLifecycleService>.Instance,
            timeProvider);

        var ownerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var match = new ActiveMatchCascadeInfo(
            transportId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Pärnu",
            new ActiveMatchParticipantInfo(passengerId, "p@rideshare.ee", "Passenger", false),
            new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false));

        var cascade = await service.CancelMatchesForDeletedAdAsync(
            [match],
            ownerId,
            "Ride listing was deleted by its owner.",
            "the listing was deleted by its owner.");

        uow.TripShareRepo.LastExpiredMaxExpiresAtUtc.Should().Be(fixedNow.UtcDateTime + TripShareService.PostTerminalGracePeriod);
        cascade.RealtimeEvents.Should().ContainSingle()
            .Which.Event.OccurredAtUtc.Should().Be(fixedNow.UtcDateTime);
    }

    [Fact]
    public async Task CancelMatchesForDeletedAdAsync_RecordsOwnerAccountabilityLateFlagsAndCustomReason()
    {
        var fixedNow = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var uow = new RecordingUnitOfWork();
        var service = new MatchLifecycleService(
            uow,
            new StubNotificationService(),
            new RecordingRealtimeNotifier(),
            NullLogger<MatchLifecycleService>.Instance,
            timeProvider);

        var ownerId = Guid.NewGuid();
        var p1Id = Guid.NewGuid();
        var p2Id = Guid.NewGuid();
        var p3Id = Guid.NewGuid();
        var lateAcceptedId = Guid.NewGuid();
        var earlyAcceptedId = Guid.NewGuid();
        var lateSubmittedId = Guid.NewGuid();

        var matches = new[]
        {
            new ActiveMatchCascadeInfo(
                lateAcceptedId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                IsNeedAd: false,
                "Tallinn",
                "Tartu",
                new ActiveMatchParticipantInfo(p1Id, "p1@rideshare.ee", "Passenger One", false),
                new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false),
                ETransportStatus.Accepted,
                fixedNow.UtcDateTime.AddHours(6)),
            new ActiveMatchCascadeInfo(
                earlyAcceptedId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                IsNeedAd: false,
                "Tallinn",
                "Tartu",
                new ActiveMatchParticipantInfo(p2Id, "p2@rideshare.ee", "Passenger Two", false),
                new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false),
                ETransportStatus.Accepted,
                fixedNow.UtcDateTime.AddHours(24)),
            new ActiveMatchCascadeInfo(
                lateSubmittedId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                IsNeedAd: false,
                "Tallinn",
                "Tartu",
                new ActiveMatchParticipantInfo(p3Id, "p3@rideshare.ee", "Passenger Three", false),
                new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false),
                ETransportStatus.Submitted,
                fixedNow.UtcDateTime.AddHours(4))
        };

        var cascade = await service.CancelMatchesForDeletedAdAsync(
            matches,
            ownerId,
            "Ride listing was deleted by its owner.",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            customCancellationReason: "  Car broke down  ",
            attributeToOwner: true);

        uow.TransportRepo.LastCancelCall.Should().NotBeNull();
        uow.TransportRepo.LastCancelCall!.Value.CancellationReason.Should().Be("Car broke down");
        uow.TransportRepo.LastCancelCall.Value.CancelledByUserId.Should().Be(ownerId);
        uow.TransportRepo.LastCancelCall.Value.CancelledAtUtc.Should().Be(fixedNow.UtcDateTime);
        uow.TransportRepo.LastCancelCall.Value.LateIds.Should().BeEquivalentTo([lateAcceptedId]);

        cascade.Notifications.Should().HaveCount(3);
        foreach (var payload in cascade.Notifications)
        {
            payload.Template.Should().NotBeNull();
            var en = NotificationLocalizer.Render(payload.Template!, "en");
            var et = NotificationLocalizer.Render(payload.Template!, "et");
            en.Body.Should().Contain("Reason: Car broke down");
            et.Body.Should().Contain("Põhjus: Car broke down");
        }
    }

    [Fact]
    public async Task CancelMatchesForDeletedAdAsync_ModerationRemovalDoesNotAttributeFaultToOwner()
    {
        var fixedNow = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var uow = new RecordingUnitOfWork();
        var service = new MatchLifecycleService(
            uow,
            new StubNotificationService(),
            new RecordingRealtimeNotifier(),
            NullLogger<MatchLifecycleService>.Instance,
            new FixedTimeProvider(fixedNow));

        var ownerId = Guid.NewGuid();
        var matchId = Guid.NewGuid();
        var match = new ActiveMatchCascadeInfo(
            matchId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(Guid.NewGuid(), "p@rideshare.ee", "Passenger", false),
            new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false),
            ETransportStatus.Accepted,
            fixedNow.UtcDateTime.AddHours(3));

        await service.CancelMatchesForDeletedAdAsync(
            [match],
            ownerId,
            "Ride listing was removed by moderation.",
            "the listing was removed by moderation.",
            cancelledAtUtc: null,
            customCancellationReason: null,
            attributeToOwner: false);

        uow.TransportRepo.LastCancelCall.Should().NotBeNull();
        uow.TransportRepo.LastCancelCall!.Value.CancellationReason.Should().Be("Ride listing was removed by moderation.");
        uow.TransportRepo.LastCancelCall.Value.CancelledByUserId.Should().BeNull();
        uow.TransportRepo.LastCancelCall.Value.CancelledAtUtc.Should().BeNull();
        uow.TransportRepo.LastCancelCall.Value.LateIds.Should().BeEmpty();
        uow.TransportRepo.LastLateCancelQuery.Should().BeNull();
        uow.UserRepo.Cooldowns.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelMatchesForDeletedAdAsync_WhenLateCancellationThresholdReached_SetsCooldownAndDispatchesWarning()
    {
        var fixedNow = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var uow = new RecordingUnitOfWork();
        var notifications = new StubNotificationService();
        var service = new MatchLifecycleService(
            uow,
            notifications,
            new RecordingRealtimeNotifier(),
            NullLogger<MatchLifecycleService>.Instance,
            new FixedTimeProvider(fixedNow));

        var ownerId = Guid.NewGuid();
        var lateMatchId = Guid.NewGuid();
        var match = new ActiveMatchCascadeInfo(
            lateMatchId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(Guid.NewGuid(), "p@rideshare.ee", "Passenger", false),
            new ActiveMatchParticipantInfo(ownerId, "d@rideshare.ee", "Driver", false),
            ETransportStatus.Accepted,
            fixedNow.UtcDateTime.AddHours(6));
        uow.TransportRepo.LateCancellationCountInWindow = NoShowPolicyHelper.LateCancellationCooldownThreshold;

        var cascade = await service.CancelMatchesForDeletedAdAsync(
            [match],
            ownerId,
            "Ride listing was deleted by its owner.",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            customCancellationReason: null,
            attributeToOwner: true);

        uow.TransportRepo.LastLateCancelQuery.Should().Be((
            ownerId,
            fixedNow.UtcDateTime - NoShowPolicyHelper.RollingWindow));
        var expectedCooldown = fixedNow.UtcDateTime + NoShowPolicyHelper.CooldownDuration;
        uow.UserRepo.Cooldowns.Should().ContainKey(ownerId).WhoseValue.Should().Be(expectedCooldown);
        uow.EventLog.Should().Equal("lock-user", "read-late-cancel-count", "set-cooldown");
        cascade.CooldownNotification.Should().NotBeNull();
        cascade.CooldownNotification!.RecipientUserId.Should().Be(ownerId);
        cascade.CooldownNotification.Template.Key.Should().Be(NotificationContentKey.LateCancellationCooldownWarning);
        cascade.CooldownNotification.Template.Params["untilUtc"].Should().Be($"{expectedCooldown:yyyy-MM-dd HH:mm} UTC");
        cascade.CooldownNotification.LinkUrl.Should().Be("/profile");
        cascade.CooldownNotification.RelatedTransportId.Should().Be(lateMatchId);

        await service.DispatchCancellationNotificationsAsync(cascade);

        notifications.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == ownerId
            && c.Type == ENotificationType.RideUpdated
            && c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning
            && c.LinkUrl == "/profile"
            && c.RelatedTransportId == lateMatchId);
    }

    [Fact]
    public async Task CancelMatchesForDeletedAdAsync_BelowThresholdOrNonLateOrConcurrentOrActiveCooldown_BehavesCorrectly()
    {
        var fixedNow = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var ownerId = Guid.NewGuid();

        ActiveMatchCascadeInfo CreateMatch(Guid id, ETransportStatus status, DateTime startAt) => new(
            id,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: true,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(ownerId, "p@rideshare.ee", "Passenger", false),
            new ActiveMatchParticipantInfo(Guid.NewGuid(), "d@rideshare.ee", "Driver", false),
            status,
            startAt);

        // 1. Below threshold (2 < 3) -> queries rolling count, no cooldown or warning
        var belowUow = new RecordingUnitOfWork();
        belowUow.TransportRepo.LateCancellationCountInWindow = NoShowPolicyHelper.LateCancellationCooldownThreshold - 1;
        var belowService = new MatchLifecycleService(belowUow, new StubNotificationService(), timeProvider: new FixedTimeProvider(fixedNow));
        var belowCascade = await belowService.CancelMatchesForDeletedAdAsync(
            [CreateMatch(Guid.NewGuid(), ETransportStatus.Accepted, fixedNow.UtcDateTime.AddHours(4))],
            ownerId,
            "Deleted",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            attributeToOwner: true);
        belowUow.TransportRepo.LastLateCancelQuery.Should().NotBeNull();
        belowUow.UserRepo.Cooldowns.Should().BeEmpty();
        belowCascade.CooldownNotification.Should().BeNull();

        // 2. Non-late (>=24h) or Submitted (<24h) -> never queries rolling count or sets cooldown
        var nonLateUow = new RecordingUnitOfWork();
        nonLateUow.TransportRepo.LateCancellationCountInWindow = NoShowPolicyHelper.LateCancellationCooldownThreshold;
        var nonLateService = new MatchLifecycleService(nonLateUow, new StubNotificationService(), timeProvider: new FixedTimeProvider(fixedNow));
        var nonLateCascade = await nonLateService.CancelMatchesForDeletedAdAsync(
            [
                CreateMatch(Guid.NewGuid(), ETransportStatus.Accepted, fixedNow.UtcDateTime.AddHours(24)),
                CreateMatch(Guid.NewGuid(), ETransportStatus.Submitted, fixedNow.UtcDateTime.AddHours(2))
            ],
            ownerId,
            "Deleted",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            attributeToOwner: true);
        nonLateUow.TransportRepo.LastLateCancelQuery.Should().BeNull();
        nonLateUow.UserRepo.Cooldowns.Should().BeEmpty();
        nonLateCascade.CooldownNotification.Should().BeNull();

        // 3. Late match transitioned concurrently before CancelMatchesAsync -> not in cancelledIds -> no cooldown query
        var concurrentUow = new RecordingUnitOfWork();
        concurrentUow.TransportRepo.LateCancellationCountInWindow = NoShowPolicyHelper.LateCancellationCooldownThreshold;
        var submittedMatchId = Guid.NewGuid();
        var concurrentLateId = Guid.NewGuid();
        concurrentUow.TransportRepo.CancelledIdsOverride = new HashSet<Guid> { submittedMatchId };
        var concurrentService = new MatchLifecycleService(concurrentUow, new StubNotificationService(), timeProvider: new FixedTimeProvider(fixedNow));
        var concurrentCascade = await concurrentService.CancelMatchesForDeletedAdAsync(
            [
                CreateMatch(submittedMatchId, ETransportStatus.Submitted, fixedNow.UtcDateTime.AddHours(2)),
                CreateMatch(concurrentLateId, ETransportStatus.Accepted, fixedNow.UtcDateTime.AddHours(2))
            ],
            ownerId,
            "Deleted",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            attributeToOwner: true);
        concurrentUow.TransportRepo.LastLateCancelQuery.Should().BeNull();
        concurrentUow.UserRepo.Cooldowns.Should().BeEmpty();
        concurrentCascade.CooldownNotification.Should().BeNull();

        // 4. Cooldown already active -> extends cooldown without sending duplicate warning
        var activeUow = new RecordingUnitOfWork();
        activeUow.TransportRepo.LateCancellationCountInWindow = NoShowPolicyHelper.LateCancellationCooldownThreshold;
        activeUow.UserRepo.Cooldowns[ownerId] = fixedNow.UtcDateTime.AddDays(3);
        var activeNotifications = new StubNotificationService();
        var activeService = new MatchLifecycleService(activeUow, activeNotifications, timeProvider: new FixedTimeProvider(fixedNow));
        var activeCascade = await activeService.CancelMatchesForDeletedAdAsync(
            [CreateMatch(Guid.NewGuid(), ETransportStatus.Accepted, fixedNow.UtcDateTime.AddHours(2))],
            ownerId,
            "Deleted",
            "the listing was deleted by its owner.",
            cancelledAtUtc: fixedNow.UtcDateTime,
            attributeToOwner: true);
        activeUow.UserRepo.Cooldowns[ownerId].Should().Be(fixedNow.UtcDateTime + NoShowPolicyHelper.CooldownDuration);
        activeCascade.CooldownNotification.Should().BeNull();
        await activeService.DispatchCancellationNotificationsAsync(activeCascade);
        activeNotifications.TemplatedCalls.Should().BeEmpty();
    }

    [Fact]
    public void ServiceResult_ToFailure_PreservesOutcomeErrorsAndErrorCode()
    {
        var voidFailure = ServiceResult.Forbidden("Verification required.", ApiErrorCode.EmailVerificationRequired);
        var mappedGeneric = voidFailure.ToFailure<string>();

        mappedGeneric.Outcome.Should().Be(ServiceOutcome.Forbidden);
        mappedGeneric.ErrorMessage.Should().Be("Verification required.");
        mappedGeneric.ErrorCode.Should().Be(ApiErrorCode.EmailVerificationRequired.Value);

        var mappedBackToVoid = mappedGeneric.ToFailure();
        mappedBackToVoid.Outcome.Should().Be(ServiceOutcome.Forbidden);
        mappedBackToVoid.ErrorMessage.Should().Be("Verification required.");
        mappedBackToVoid.ErrorCode.Should().Be(ApiErrorCode.EmailVerificationRequired.Value);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubUserManager(User user, IReadOnlyList<string> roles)
        : UserManager<User>(
            new NoopUserStore(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<User>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!,
            NullLogger<UserManager<User>>.Instance)
    {
        public IReadOnlyList<string> Roles { get; } = roles;
        public User SeedUser { get; } = user;

        public override Task<User?> FindByIdAsync(string userId) =>
            Task.FromResult(Guid.TryParse(userId, out var id) && id == SeedUser.Id ? SeedUser : null);
    }

    private sealed class StubSignInManager(StubUserManager userManager)
        : SignInManager<User>(
            userManager,
            new HttpContextAccessor(),
            new NoopClaimsPrincipalFactory(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<User>>.Instance,
            new NoopAuthenticationSchemeProvider(),
            new DefaultUserConfirmation<User>())
    {
        public override Task<ClaimsPrincipal> CreateUserPrincipalAsync(User user)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Email, user.Email ?? string.Empty)
            };
            foreach (var role in userManager.Roles)
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
            return Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme)));
        }
    }

    private sealed class NoopUserStore : IUserStore<User>
    {
        public Task<IdentityResult> CreateAsync(User user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(User user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public void Dispose() { }
        public Task<User?> FindByIdAsync(string userId, CancellationToken cancellationToken) => Task.FromResult<User?>(null);
        public Task<User?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => Task.FromResult<User?>(null);
        public Task<string?> GetNormalizedUserNameAsync(User user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);
        public Task<string> GetUserIdAsync(User user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());
        public Task<string?> GetUserNameAsync(User user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);
        public Task SetNormalizedUserNameAsync(User user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetUserNameAsync(User user, string? userName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IdentityResult> UpdateAsync(User user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
    }

    private sealed class NoopClaimsPrincipalFactory : IUserClaimsPrincipalFactory<User>
    {
        public Task<ClaimsPrincipal> CreateAsync(User user) => Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity()));
    }

    private sealed class NoopAuthenticationSchemeProvider : IAuthenticationSchemeProvider
    {
        public void AddScheme(AuthenticationScheme scheme) { }
        public Task<IEnumerable<AuthenticationScheme>> GetAllSchemesAsync() => Task.FromResult(Enumerable.Empty<AuthenticationScheme>());
        public Task<AuthenticationScheme?> GetDefaultAuthenticateSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultChallengeSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultForbidSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignInSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<AuthenticationScheme?> GetDefaultSignOutSchemeAsync() => Task.FromResult<AuthenticationScheme?>(null);
        public Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync() => Task.FromResult(Enumerable.Empty<AuthenticationScheme>());
        public Task<AuthenticationScheme?> GetSchemeAsync(string name) => Task.FromResult<AuthenticationScheme?>(null);
        public void RemoveScheme(string name) { }
    }

    private sealed class StubIdentityAdminGateway(ServiceResult<AdminUserModel> lockResult) : IIdentityAdminGateway
    {
        public Task<ServiceResult<AdminUserModel>> LockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(lockResult);
        public Task<ServiceResult<AdminUserModel>> UnlockUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(Guid targetUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(new AdminUserModel { Id = targetUserId, IsAdmin = false }));
    }

    private sealed class RecordingRealtimeRevoker(List<string>? eventLog = null) : IRealtimeSessionRevoker
    {
        public bool ThrowOnDisconnectUser { get; set; }
        public List<Guid> DisconnectedUsers { get; } = [];
        public List<(Guid UserId, Guid FamilyId)> DisconnectedSessions { get; } = [];
        public List<(Guid UserId, Guid CurrentFamilyId)> DisconnectedOtherSessions { get; } = [];

        public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("realtime:disconnect-user");
            DisconnectedUsers.Add(userId);
            if (ThrowOnDisconnectUser)
            {
                throw new InvalidOperationException("Simulated SignalR disconnect error.");
            }
            return Task.CompletedTask;
        }

        public Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("realtime:disconnect-session");
            DisconnectedSessions.Add((userId, sessionFamilyId));
            return Task.CompletedTask;
        }

        public Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("realtime:disconnect-other-sessions");
            DisconnectedOtherSessions.Add((userId, currentSessionFamilyId));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> WarningMessages { get; } = [];
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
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

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubNotificationService : INotificationService
    {
        public List<(Guid RecipientUserId, ENotificationType Type, NotificationTemplate Template, string? LinkUrl, Guid? RelatedTransportId)> TemplatedCalls { get; } = [];

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            TemplatedCalls.Add((recipientUserId, type, notificationTemplate, linkUrl, relatedTransportId));
            return Task.CompletedTask;
        }

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingUnitOfWork : IUnitOfWork
    {
        public List<string> EventLog { get; } = [];
        public bool TrackTransactionEvents { get; set; }

        public RecordingUnitOfWork()
        {
            RefreshTokenRepo = new RecordingRefreshTokenRepository(() => TrackTransactionEvents ? EventLog : null);
            DeviceRepo = new RecordingDeviceRepository(() => TrackTransactionEvents ? EventLog : null);
            TransportRepo = new StubTransportRepository(EventLog);
            UserRepo = new StubUserRepository(EventLog);
        }

        public int CommittedCount { get; private set; }
        public int RolledBackCount { get; private set; }
        public RecordingRefreshTokenRepository RefreshTokenRepo { get; }
        public RecordingDeviceRepository DeviceRepo { get; }
        public RecordingTripShareRepository TripShareRepo { get; } = new();
        public StubTransportNeedRepository NeedRepo { get; } = new();
        public StubTransportOfferRepository OfferRepo { get; } = new();
        public StubTransportRepository TransportRepo { get; }
        public StubUserRepository UserRepo { get; }

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => NeedRepo;
        public ITransportOfferRepository TransportOffers => OfferRepo;
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => TripShareRepo;
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => RefreshTokenRepo;
        public IUserRepository Users => UserRepo;
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (TrackTransactionEvents)
            {
                EventLog.Add("uow:save-changes");
            }

            return Task.FromResult(1);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            if (TrackTransactionEvents)
            {
                EventLog.Add("tx:begin");
            }

            try
            {
                var result = await action(cancellationToken);
                CommittedCount++;
                if (TrackTransactionEvents)
                {
                    EventLog.Add("tx:commit");
                }

                return result;
            }
            catch
            {
                RolledBackCount++;
                if (TrackTransactionEvents)
                {
                    EventLog.Add("tx:rollback");
                }

                throw;
            }
        }

        public async Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default)
        {
            var result = await action(cancellationToken);
            if (result.IsSuccess) CommittedCount++;
            else RolledBackCount++;
            return result;
        }

        public async Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull
        {
            var result = await action(cancellationToken);
            if (result.IsSuccess) CommittedCount++;
            else RolledBackCount++;
            return result;
        }
    }

    private sealed class RecordingRefreshTokenRepository(Func<List<string>?>? getEventLog = null) : IRefreshTokenRepository
    {
        public List<(Guid FamilyId, Guid UserId, DateTime UtcNow)> RevokedFamilies { get; } = [];
        public List<(Guid UserId, Guid CurrentFamilyId, DateTime UtcNow)> RevokedOtherFamilies { get; } = [];
        public List<(Guid UserId, DateTime UtcNow)> RevokedAllUsers { get; } = [];

        public RefreshToken Add(RefreshToken entity) => entity;
        public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<RefreshToken?> GetByTokenHashReadOnlyAsync(string tokenHash, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<bool> TryMarkRotatedAsync(Guid id, DateTime revokedAtUtc, string replacedByTokenHash, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RefreshToken?> GetActiveSessionByIdOrFamilyAsync(Guid id, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<RefreshToken?>(null);
        public Task<bool> IsSessionActiveAsync(Guid userId, Guid familyId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<PagedResult<SessionModel>> GetActiveSessionsAsync(Guid userId, Guid? currentSessionId, DateTime utcNow, int page, int pageSize, CancellationToken cancellationToken = default) => Task.FromResult(new PagedResult<SessionModel>());

        public Task<int> RevokeFamilyAsync(Guid familyId, Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("tokens:revoke-family");
            RevokedFamilies.Add((familyId, userId, revokedAtUtc));
            return Task.FromResult(1);
        }

        public Task<int> RevokeOtherFamiliesAsync(Guid userId, Guid currentFamilyId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("tokens:revoke-other-families");
            RevokedOtherFamilies.Add((userId, currentFamilyId, revokedAtUtc));
            return Task.FromResult(1);
        }

        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("tokens:revoke-all");
            RevokedAllUsers.Add((userId, revokedAtUtc));
            return Task.FromResult(1);
        }
    }

    private sealed class RecordingDeviceRepository(Func<List<string>?>? getEventLog = null) : IUserDeviceRepository
    {
        public bool ThrowOnSoftDelete { get; set; }
        public List<(Guid UserId, DateTime UtcNow)> SoftDeletedAllUsers { get; } = [];
        public List<(Guid UserId, Guid FamilyId, DateTime UtcNow)> SoftDeletedFamilies { get; } = [];
        public List<(Guid UserId, Guid CurrentFamilyId, DateTime UtcNow)> SoftDeletedOtherFamilies { get; } = [];

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("devices:soft-delete-all");
            if (ThrowOnSoftDelete)
            {
                throw new InvalidOperationException("Simulated device soft-delete failure.");
            }

            SoftDeletedAllUsers.Add((userId, deletedAtUtc));
            return Task.FromResult(1);
        }

        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("devices:soft-delete-family");
            if (ThrowOnSoftDelete)
            {
                throw new InvalidOperationException("Simulated device soft-delete failure.");
            }

            SoftDeletedFamilies.Add((userId, sessionFamilyId, deletedAtUtc));
            return Task.FromResult(1);
        }

        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            getEventLog?.Invoke()?.Add("devices:soft-delete-other-families");
            if (ThrowOnSoftDelete)
            {
                throw new InvalidOperationException("Simulated device soft-delete failure.");
            }

            SoftDeletedOtherFamilies.Add((userId, currentSessionFamilyId, deletedAtUtc));
            return Task.FromResult(1);
        }

        public Task<PagedResult<RideShare.Application.DTOs.Device.UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) => throw new NotSupportedException();
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingTripShareRepository : ITripShareRepository
    {
        public DateTime? LastExpiredMaxExpiresAtUtc { get; private set; }
        public List<(Guid UserId, DateTime UtcNow)> RevokedAllUsers { get; } = [];
        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default)
        {
            RevokedAllUsers.Add((userId, utcNow));
            return Task.FromResult(1);
        }
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            LastExpiredMaxExpiresAtUtc = maxExpiresAtUtc;
            return Task.FromResult(transportIds.Count);
        }
        public TripShare Add(TripShare share) => throw new NotSupportedException();
    }

    private sealed class StubTransportNeedRepository : ITransportNeedRepository
    {
        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportNeed>>([]);
        public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) { }
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.TransportNeed.TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportNeed Add(TransportNeed transportNeed) => throw new NotSupportedException();
        public void Update(TransportNeed transportNeed) { }
        public void Remove(TransportNeed transportNeed) { }
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public List<(Guid UserId, DateTime UtcNow)> ClearedLiveLocationUsers { get; } = [];
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportOffer>>([]);
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) { }
        public Task<int> ClearLiveLocationForUserAsync(Guid userId, DateTime modifiedAtUtc, CancellationToken cancellationToken = default)
        {
            ClearedLiveLocationUsers.Add((userId, modifiedAtUtc));
            return Task.FromResult(1);
        }
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.TransportOffer.TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportOffer Add(TransportOffer transportOffer) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) { }
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }
    }

    private sealed class StubUserRepository(List<string>? eventLog = null) : IUserRepository
    {
        public Dictionary<Guid, DateTime> Cooldowns { get; } = [];

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Cooldowns.TryGetValue(userId, out var until) ? until : (DateTime?)null);

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("lock-user");
            return Task.CompletedTask;
        }

        public Task SetNoShowCooldownUntilAsync(Guid userId, DateTime? cooldownUntilUtc, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("set-cooldown");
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

    private sealed class StubTransportRepository(List<string>? eventLog = null) : ITransportRepository
    {
        public (string CancellationReason, Guid? CancelledByUserId, DateTime? CancelledAtUtc, Guid[] LateIds)? LastCancelCall { get; private set; }
        public (Guid UserId, DateTime WindowStartUtc)? LastLateCancelQuery { get; private set; }
        public int LateCancellationCountInWindow { get; set; }
        public IReadOnlySet<Guid>? CancelledIdsOverride { get; set; }

        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default)
        {
            LastCancelCall = (cancellationReason, null, null, []);
            return Task.FromResult(CancelledIdsOverride ?? transportIds.ToHashSet());
        }

        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, Guid? cancelledByUserId, DateTime? cancelledAtUtc, IReadOnlyCollection<Guid>? lateCancellationTransportIds = null, CancellationToken cancellationToken = default)
        {
            LastCancelCall = (cancellationReason, cancelledByUserId, cancelledAtUtc, lateCancellationTransportIds?.ToArray() ?? []);
            return Task.FromResult(CancelledIdsOverride ?? transportIds.ToHashSet());
        }

        public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            eventLog?.Add("read-late-cancel-count");
            LastLateCancelQuery = (userId, windowStartUtc);
            return Task.FromResult(LateCancellationCountInWindow);
        }
        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = 1, int pageSize = 20, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = 1, int pageSize = 20, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryRestoreCompletedFromNoShowAsync(Transport transport, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid accusedUserId, DateTime windowStartUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport transport) => throw new NotSupportedException();
    }
}