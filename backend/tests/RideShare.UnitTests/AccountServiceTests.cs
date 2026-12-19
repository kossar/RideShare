using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RideShare.API.Configuration;
using RideShare.API.Services;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class AccountServiceTests
{
    private const string JwtSigningKey = "TestJwtSigningKeyWithAtLeast32CharactersForHmacSha256!";
    private const string JwtIssuer = "https://rideshare.test";

    [Fact]
    public async Task LoginAsync_ReturnsUnauthorized_WhenUserMissingOrDeleted()
    {
        var deletedUser = CreateUser("deleted@rideshare.ee", isDeleted: true);
        var harness = CreateHarness(deletedUser);

        var missingResult = await harness.AuthService.LoginAsync(new Login { Email = "missing@rideshare.ee", Password = "Password1!" });
        var deletedResult = await harness.AuthService.LoginAsync(new Login { Email = deletedUser.Email!, Password = "Password1!" });

        missingResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        missingResult.Errors.Should().ContainSingle().Which.Should().Be("Invalid email or password.");
        deletedResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        deletedResult.Errors.Should().ContainSingle().Which.Should().Be("Invalid email or password.");
    }

    [Fact]
    public async Task LoginAsync_ReturnsLockedOut_WhenAccountIsLocked_WithoutRevokingExistingSessionsOrDevices()
    {
        var user = CreateUser("locked@rideshare.ee");
        var harness = CreateHarness(user);
        var existingToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            Guid.NewGuid(),
            HashToken("existing-rt"),
            DateTime.UtcNow.AddDays(30));
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(existingToken);
        harness.SignInManager.SignInResultOverride = SignInResult.LockedOut;

        var result = await harness.AuthService.LoginAsync(new Login { Email = user.Email!, Password = "Password1!" });

        result.Outcome.Should().Be(ServiceOutcome.LockedOut);
        result.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        result.Errors.Should().ContainSingle().Which.Should().Contain("locked");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle().Which.RevokedAt.Should().BeNull();
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().BeEmpty();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task LoginAsync_ReturnsUnauthorized_WhenPasswordIsInvalid()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        harness.SignInManager.SignInResultOverride = SignInResult.Failed;

        var result = await harness.AuthService.LoginAsync(new Login { Email = user.Email!, Password = "WrongPassword" });

        result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        result.Errors.Should().ContainSingle().Which.Should().Be("Invalid email or password.");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_CreatesSessionWithResolvedDeviceNameAndJwt()
    {
        var user = CreateUser("user@rideshare.ee", firstName: "Mari", lastName: "Tamm");
        var harness = CreateHarness(user);
        harness.UserManager.RolesByUserId[user.Id] = ["Admin"];

        var result = await harness.AuthService.LoginAsync(
            new Login { Email = user.Email!, Password = "Password1!" },
            userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130.0.0.0 Safari/537.36");

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data.Should().NotBeNull();
        result.Data!.UserId.Should().Be(user.Id);
        result.Data.FirstName.Should().Be("Mari");
        result.Data.LastName.Should().Be("Tamm");
        result.Data.Roles.Should().BeEquivalentTo(["Admin"]);
        result.Data.RefreshToken.Should().NotBeNullOrWhiteSpace();

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result.Data.Token);
        jwt.Claims.Should().Contain(c => c.Type == ClaimTypes.NameIdentifier && c.Value == user.Id.ToString());
        jwt.Claims.Should().Contain(c => c.Type == IdentityExtensions.SessionIdClaimType);

        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle();
        var session = harness.UnitOfWork.RefreshTokenRepo.Tokens[0];
        session.UserId.Should().Be(user.Id);
        session.DeviceName.Should().Be("Chrome on Windows");
        session.TokenHash.Should().Be(HashToken(result.Data.RefreshToken!));
    }

    [Fact]
    public async Task LoginAsync_TruncatesExplicitDeviceNameOver256Chars()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var longDeviceName = new string('x', 300);

        var result = await harness.AuthService.LoginAsync(
            new Login { Email = user.Email!, Password = "Password1!", DeviceName = $"  {longDeviceName}  " });

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle()
            .Which.DeviceName.Should().HaveLength(256);
    }

    [Fact]
    public async Task RegisterAsync_ReturnsUniformBadRequest_WhenEmailAlreadyExists()
    {
        var existing = CreateUser("existing@rideshare.ee");
        var harness = CreateHarness(existing);

        var result = await harness.AuthService.RegisterAsync(new Register
        {
            Email = "  existing@rideshare.ee  ",
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Ott",
            LastName = "Kask"
        });

        result.Outcome.Should().Be(ServiceOutcome.BadRequest);
        result.Errors.Should().ContainSingle().Which.Should().Be("Registration failed. Please check your details and try again.");
        harness.EmailSender.SentMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task RegisterAsync_ReturnsBadRequest_WhenIdentityCreateFails()
    {
        var harness = CreateHarness();
        harness.UserManager.CreateResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "PasswordTooShort", Description = "Password too short." });

        var result = await harness.AuthService.RegisterAsync(new Register
        {
            Email = "new@rideshare.ee",
            Password = "short",
            PasswordConfirmation = "short",
            FirstName = "Ott",
            LastName = "Kask"
        });

        result.Outcome.Should().Be(ServiceOutcome.BadRequest);
        result.Errors.Should().ContainSingle().Which.Should().Be("Password too short.");
        harness.EmailSender.SentMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task RegisterAsync_ValidRequest_CreatesUserQueuesVerificationEmailAndReturnsJwt()
    {
        var harness = CreateHarness();
        harness.UserManager.EmailConfirmationToken = "confirm+token/1";

        var result = await harness.AuthService.RegisterAsync(
            new Register
            {
                Email = "  newuser@rideshare.ee ",
                Password = "Password1!",
                PasswordConfirmation = "Password1!",
                FirstName = " Liis ",
                LastName = " Lepp ",
                PhoneNumber = "   "
            },
            userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X) Firefox/132.0");

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data.Should().NotBeNull();
        result.Data!.UserId.Should().NotBe(Guid.Empty);
        result.Data.FirstName.Should().Be("Liis");
        result.Data.LastName.Should().Be("Lepp");
        result.Data.Roles.Should().BeEmpty();

        var createdUser = harness.UserManager.UsersById.Values.Should().ContainSingle().Subject;
        result.Data.UserId.Should().Be(createdUser.Id);
        createdUser.Email.Should().Be("newuser@rideshare.ee");
        createdUser.PhoneNumber.Should().BeNull();

        harness.EmailSender.SentMessages.Should().ContainSingle();
        var email = harness.EmailSender.SentMessages[0];
        email.ToEmail.Should().Be("newuser@rideshare.ee");
        email.ToName.Should().Be("Liis Lepp");
        email.Body.Should().Contain("https://app.rideshare.test/identity/confirm-email?email=newuser%40rideshare.ee&token=confirm%2Btoken%2F1");

        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle()
            .Which.DeviceName.Should().Be("Firefox on macOS");
    }

    [Fact]
    public async Task RefreshAsync_ReturnsUnauthorized_WhenTokenBlankUnknownOrExpired()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var expiredRaw = "expired-refresh-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            Guid.NewGuid(),
            HashToken(expiredRaw),
            DateTime.UtcNow.AddMinutes(-1),
            "Chrome on Linux"));

        var blankResult = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = "   " });
        var unknownResult = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = "unknown-token" });
        var expiredResult = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = expiredRaw });

        blankResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        unknownResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        expiredResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
    }

    [Fact]
    public async Task RefreshAsync_RevokesFamily_WhenTokenReuseOrConcurrentRotationDetected()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var reusedRaw = "reused-token";
        var raceRaw = "race-token";

        var reusedToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(reusedRaw),
            DateTime.UtcNow.AddDays(10));
        reusedToken.Revoke(DateTime.UtcNow.AddMinutes(-1), "newer-hash");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(reusedToken);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(raceRaw),
            DateTime.UtcNow.AddDays(10)));
        harness.UnitOfWork.RefreshTokenRepo.FailTryMarkRotated = true;

        var reuseResult = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = reusedRaw });
        var raceResult = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = raceRaw });

        reuseResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        raceResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().Contain(familyId);
    }

    [Fact]
    public async Task RefreshAsync_RevokesFamily_WhenUserIsDeletedOrLockedOut()
    {
        var deletedUser = CreateUser("deleted@rideshare.ee", isDeleted: true);
        var harness = CreateHarness(deletedUser);
        var familyId = Guid.NewGuid();
        var rawToken = "valid-raw-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            deletedUser.Id,
            familyId,
            HashToken(rawToken),
            DateTime.UtcNow.AddDays(10)));

        var result = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        result.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().ContainSingle().Which.Should().Be(familyId);
    }

    [Fact]
    public async Task RefreshAsync_ValidToken_RotatesAndPreservesDeviceName()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "active-refresh-token";
        var existingToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            DateTime.UtcNow.AddDays(10),
            "Saved Device");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(existingToken);

        var result = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data.Should().NotBeNull();
        result.Data!.RefreshToken.Should().NotBe(rawToken);
        existingToken.RevokedAt.Should().NotBeNull();
        existingToken.ReplacedByTokenHash.Should().Be(HashToken(result.Data.RefreshToken!));
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().HaveCount(2);
        harness.UnitOfWork.RefreshTokenRepo.Tokens[1].DeviceName.Should().Be("Saved Device");
        harness.UnitOfWork.RefreshTokenRepo.Tokens[1].FamilyId.Should().Be(familyId);
    }

    [Fact]
    public async Task RefreshAsync_RetriesWithinGraceWindow_ReturnsSuccessorWithoutRevokingFamily()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "active-refresh-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(10),
            "iPhone 15"));

        var first = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });
        first.Outcome.Should().Be(ServiceOutcome.Success);

        // Simulate dropped mobile response and retry 10s later (inside 30s grace window)
        harness.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        var retry = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        retry.Outcome.Should().Be(ServiceOutcome.Success);
        retry.Data!.RefreshToken.Should().Be(first.Data!.RefreshToken);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().BeEmpty();
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().HaveCount(2);

        // Using the successor token rotates cleanly
        var next = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = first.Data.RefreshToken! });
        next.Outcome.Should().Be(ServiceOutcome.Success);
        next.Data!.RefreshToken.Should().NotBe(first.Data.RefreshToken);
    }

    [Fact]
    public async Task RefreshAsync_RetryAfterGraceWindowExpires_RevokesFamily()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "active-refresh-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(10),
            "iPhone 15"));

        var first = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });
        first.Outcome.Should().Be(ServiceOutcome.Success);

        // Advance past default 30s grace window
        harness.TimeProvider.Advance(TimeSpan.FromSeconds(31));
        var delayedReplay = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        delayedReplay.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().ContainSingle().Which.Should().Be(familyId);
    }

    [Fact]
    public async Task RefreshAsync_ReplayWithinGraceWindowAfterSuccessorConsumed_RevokesFamily()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "active-refresh-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(10),
            "iPhone 15"));

        var first = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });
        first.Outcome.Should().Be(ServiceOutcome.Success);

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        var second = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = first.Data!.RefreshToken! });
        second.Outcome.Should().Be(ServiceOutcome.Success);

        // Still inside 30s from first rotation, but successor has already been rotated
        harness.TimeProvider.Advance(TimeSpan.FromSeconds(2));
        var replay = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        replay.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().ContainSingle().Which.Should().Be(familyId);
    }

    [Fact]
    public async Task RefreshAsync_WithIdempotencyKey_RequiresMatchingKeyWithinGraceWindow()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "active-refresh-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(10),
            "Android App"));

        var first = await harness.AuthService.RefreshAsync(
            new RefreshTokenRequest { RefreshToken = rawToken },
            idempotencyKey: "key-1");
        first.Outcome.Should().Be(ServiceOutcome.Success);

        var matchingRetry = await harness.AuthService.RefreshAsync(
            new RefreshTokenRequest { RefreshToken = rawToken },
            idempotencyKey: "key-1");
        matchingRetry.Outcome.Should().Be(ServiceOutcome.Success);
        matchingRetry.Data!.RefreshToken.Should().Be(first.Data!.RefreshToken);

        var mismatchedRetry = await harness.AuthService.RefreshAsync(
            new RefreshTokenRequest { RefreshToken = rawToken },
            idempotencyKey: "key-2");
        mismatchedRetry.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().ContainSingle().Which.Should().Be(familyId);
    }

    [Fact]
    public async Task RefreshAsync_ConcurrentRotationRace_ResolvesGraceReplayWhenAlreadyRotatedInWindow()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var rawToken = "race-token";
        var successorRaw = "successor-token";
        var successorHash = HashToken(successorRaw);
        var now = harness.TimeProvider.GetUtcNow().UtcDateTime;

        var existingToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken(rawToken),
            now.AddDays(10),
            "Mobile");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(existingToken);
        harness.UnitOfWork.RefreshTokenRepo.OnBeforeTryMarkRotated = () =>
        {
            // Advance clock so the winner's RevokedAt is strictly later than the loser's initial entry timestamp
            harness.TimeProvider.Advance(TimeSpan.FromMilliseconds(50));
            var winnerNow = harness.TimeProvider.GetUtcNow().UtcDateTime;

            // Simulate concurrent winner finishing rotation before this request's TryMarkRotatedAsync runs
            existingToken.Revoke(winnerNow, successorHash);
            harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
                Guid.NewGuid(),
                user.Id,
                familyId,
                successorHash,
                winnerNow.AddDays(30),
                "Mobile"));
            harness.GraceCache.Store(
                HashToken(rawToken),
                new RefreshTokenGraceEntry(user.Id, familyId, successorHash, successorRaw, null, winnerNow.AddSeconds(30)),
                TimeSpan.FromSeconds(30));
        };

        var result = await harness.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken });

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.RefreshToken.Should().Be(successorRaw);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().BeEmpty();
    }

    [Fact]
    public async Task LogoutAsync_HandlesTokenOwnershipAndSessionScopeAndMissingAuth()
    {
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var familyId = Guid.NewGuid();
        var harness = CreateHarness();
        var rawToken = "session-token";
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            ownerId,
            familyId,
            HashToken(rawToken),
            DateTime.UtcNow.AddDays(5)));

        // Different authenticated user cannot revoke owner's token family
        var mismatch = await harness.SessionService.LogoutAsync(new LogoutRequest { RefreshToken = rawToken }, otherUserId, null);
        mismatch.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().BeEmpty();

        // Owner revokes via refresh token
        var ownerLogout = await harness.SessionService.LogoutAsync(new LogoutRequest { RefreshToken = rawToken }, ownerId, null);
        ownerLogout.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().ContainSingle().Which.Should().Be(familyId);

        // No refresh token, authenticated with sessionId -> revokes specific family
        var sessionId = Guid.NewGuid();
        var sessionLogout = await harness.SessionService.LogoutAsync(null, ownerId, sessionId);
        sessionLogout.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().Contain(sessionId);

        // No refresh token, authenticated without sessionId -> revokes all for user
        var allLogout = await harness.SessionService.LogoutAsync(null, ownerId, null);
        allLogout.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(ownerId);

        // Neither token nor authenticated user -> Unauthorized
        var unauth = await harness.SessionService.LogoutAsync(null, null, null);
        unauth.Outcome.Should().Be(ServiceOutcome.Unauthorized);
    }

    [Fact]
    public async Task SessionManagement_RevokesSingleOrOtherSessionsCorrectly()
    {
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();
        var currentSessionId = Guid.NewGuid();
        var harness = CreateHarness();

        var notFound = await harness.SessionService.RevokeSessionAsync(userId, Guid.NewGuid());
        notFound.Outcome.Should().Be(ServiceOutcome.NotFound);

        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            userId,
            familyId,
            "hash",
            DateTime.UtcNow.AddDays(3)));

        var revoked = await harness.SessionService.RevokeSessionAsync(userId, familyId);
        revoked.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().Contain(familyId);

        await harness.SessionService.RevokeOtherSessionsAsync(userId, currentSessionId);
        harness.UnitOfWork.RefreshTokenRepo.RevokedOtherFamiliesCalls.Should().ContainSingle()
            .Which.Should().Be((userId, currentSessionId));

        await harness.SessionService.RevokeOtherSessionsAsync(userId, null);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(userId);
    }

    [Fact]
    public async Task GetProfileAsync_ReturnsProfileWithRatingsOrNotFound()
    {
        var user = CreateUser("mari@rideshare.ee", firstName: "Mari", lastName: "Maasikas");
        user.EmailConfirmed = true;
        var harness = CreateHarness(user);
        harness.UserManager.RolesByUserId[user.Id] = ["Admin"];
        harness.ReviewService.StatsByUser[user.Id] = (4.8, 12);

        var found = await harness.ProfileService.GetProfileAsync(user.Id);
        var missing = await harness.ProfileService.GetProfileAsync(Guid.NewGuid());

        missing.Outcome.Should().Be(ServiceOutcome.NotFound);
        found.Outcome.Should().Be(ServiceOutcome.Success);
        found.Data!.Id.Should().Be(user.Id);
        found.Data.Email.Should().Be("mari@rideshare.ee");
        found.Data.EmailConfirmed.Should().BeTrue();
        found.Data.AverageRating.Should().Be(4.8);
        found.Data.ReviewCount.Should().Be(12);
        found.Data.Roles.Should().BeEquivalentTo(["Admin"]);
    }

    [Fact]
    public async Task UpdateProfileAsync_RejectsDuplicateEmailAndUpdatesValidChanges()
    {
        var user = CreateUser("user@rideshare.ee", firstName: "Old", lastName: "Name");
        user.EmailConfirmed = true;
        var other = CreateUser("taken@rideshare.ee");
        var harness = CreateHarness(user, other);
        harness.ReviewService.StatsByUser[user.Id] = (5.0, 2);

        var duplicateResult = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "New",
            LastName = "Name",
            Email = "taken@rideshare.ee",
            CurrentPassword = "Password1!"
        });
        duplicateResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        duplicateResult.Errors.Should().ContainSingle().Which.Should().Be("Email address is already in use.");

        var sameEmailResult = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "  Updated ",
            LastName = " User ",
            Email = "user@rideshare.ee",
            PhoneNumber = " +372 5551 2345 "
        });
        sameEmailResult.Outcome.Should().Be(ServiceOutcome.Success);
        sameEmailResult.Data!.Id.Should().Be(user.Id);
        sameEmailResult.Data.FirstName.Should().Be("Updated");
        sameEmailResult.Data.LastName.Should().Be("User");
        sameEmailResult.Data.Email.Should().Be("user@rideshare.ee");
        sameEmailResult.Data.PhoneNumber.Should().Be("+372 5551 2345");
        sameEmailResult.Data.ReviewCount.Should().Be(2);
        sameEmailResult.Data.Roles.Should().BeEmpty();
        sameEmailResult.Data.JwtResponse.Should().BeNull();
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.EmailSender.SentMessages.Should().BeEmpty();

        var emailChangedResult = await harness.ProfileService.UpdateProfileAsync(
            user.Id,
            new UpdateProfileRequest
            {
                FirstName = "Updated",
                LastName = "User",
                Email = " updated@rideshare.ee ",
                CurrentPassword = "Password1!",
                PhoneNumber = "+372 5551 2345"
            },
            userAgent: "Mozilla/5.0 (Windows NT 10.0) Chrome/130.0.0.0");
        emailChangedResult.Outcome.Should().Be(ServiceOutcome.Success);
        emailChangedResult.Data!.Id.Should().Be(user.Id);
        emailChangedResult.Data.Email.Should().Be("updated@rideshare.ee");
        emailChangedResult.Data.EmailConfirmed.Should().BeFalse();
        emailChangedResult.Data.JwtResponse.Should().NotBeNull();
        emailChangedResult.Data.JwtResponse!.UserId.Should().Be(user.Id);
        emailChangedResult.Data.JwtResponse.Token.Should().NotBeNullOrWhiteSpace();
        emailChangedResult.Data.JwtResponse.RefreshToken.Should().NotBeNullOrWhiteSpace();
        emailChangedResult.Data.JwtResponse.FirstName.Should().Be("Updated");
        emailChangedResult.Data.JwtResponse.LastName.Should().Be("User");
        emailChangedResult.Data.JwtResponse.Roles.Should().BeEmpty();
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle()
            .Which.DeviceName.Should().Be("Chrome on Windows");
        var refreshedJwt = new JwtSecurityTokenHandler().ReadJwtToken(emailChangedResult.Data.JwtResponse.Token);
        refreshedJwt.Claims.Should().Contain(c =>
            c.Type == "AspNet.Identity.SecurityStamp" && c.Value == user.SecurityStamp);
        harness.EmailSender.SentMessages.Should().ContainSingle(m =>
            m.ToEmail == "updated@rideshare.ee" && m.Body.Contains("/identity/confirm-email?"));
    }

    [Fact]
    public async Task UpdateProfileAsync_PreservesExplicitOrExistingSessionDeviceNameOnEmailChange()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        harness.UserManager.RolesByUserId[user.Id] = ["Admin"];
        var familyId = Guid.NewGuid();
        var now = harness.TimeProvider.GetUtcNow().UtcDateTime;

        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken("existing-token"),
            now.AddDays(30),
            "Ott's iPhone 15 Pro"));

        var preservedResult = await harness.ProfileService.UpdateProfileAsync(
            user.Id,
            new UpdateProfileRequest
            {
                FirstName = "Test",
                LastName = "User",
                Email = "updated1@rideshare.ee",
                CurrentPassword = "Password1!"
            },
            userAgent: "Dart/3.5 (dart:io)",
            currentSessionId: familyId);

        preservedResult.Outcome.Should().Be(ServiceOutcome.Success);
        preservedResult.Data!.Id.Should().Be(user.Id);
        preservedResult.Data.Roles.Should().BeEquivalentTo(["Admin"]);
        preservedResult.Data.JwtResponse!.UserId.Should().Be(user.Id);
        preservedResult.Data.JwtResponse.Roles.Should().BeEquivalentTo(["Admin"]);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Last().DeviceName.Should().Be("Ott's iPhone 15 Pro");

        var nextFamilyId = harness.UnitOfWork.RefreshTokenRepo.Tokens.Last().FamilyId;
        var explicitResult = await harness.ProfileService.UpdateProfileAsync(
            user.Id,
            new UpdateProfileRequest
            {
                FirstName = "Test",
                LastName = "User",
                Email = "updated2@rideshare.ee",
                CurrentPassword = "Password1!",
                DeviceName = "  Ott's Pixel 9  "
            },
            userAgent: "Dart/3.5 (dart:io)",
            currentSessionId: nextFamilyId);

        explicitResult.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Last().DeviceName.Should().Be("Ott's Pixel 9");
    }

    [Fact]
    public async Task UpdateProfileAsync_RejectsEmailChange_WhenCurrentPasswordMissingInvalidOrLockedOut()
    {
        var user = CreateUser("owner@rideshare.ee", firstName: "Owner", lastName: "User");
        user.EmailConfirmed = true;
        var initialStamp = "stamp-owner";
        user.SecurityStamp = initialStamp;
        var harness = CreateHarness(user);

        // 1. Missing CurrentPassword -> 400 BadRequest (validation_failed), no side effects
        var missingResult = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "User",
            Email = "attacker@rideshare.ee"
        });
        missingResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        missingResult.ErrorCode.Should().Be(ApiErrorCodes.ValidationFailed);
        user.Email.Should().Be("owner@rideshare.ee");
        user.SecurityStamp.Should().Be(initialStamp);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().BeEmpty();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
        harness.EmailSender.SentMessages.Should().BeEmpty();

        // 2. Invalid CurrentPassword -> 400 BadRequest (invalid_credentials), verified with lockoutOnFailure: true outside transaction
        harness.SignInManager.SignInResultOverride = SignInResult.Failed;
        var invalidResult = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "User",
            Email = "attacker@rideshare.ee",
            CurrentPassword = "WrongPassword1!"
        });
        invalidResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        invalidResult.ErrorCode.Should().Be(ApiErrorCodes.InvalidCredentials);
        harness.SignInManager.LastLockoutOnFailure.Should().BeTrue();
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(0);
        user.Email.Should().Be("owner@rideshare.ee");
        user.SecurityStamp.Should().Be(initialStamp);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().BeEmpty();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
        harness.EmailSender.SentMessages.Should().BeEmpty();

        // 3. LockedOut -> 423 Locked (account_locked), revokes sessions + push devices + SignalR connections
        harness.SignInManager.SignInResultOverride = SignInResult.LockedOut;
        var lockedOutResult = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "User",
            Email = "attacker@rideshare.ee",
            CurrentPassword = "WrongPassword1!"
        });
        lockedOutResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        lockedOutResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        harness.SignInManager.LastLockoutOnFailure.Should().BeTrue();
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(0);
        user.Email.Should().Be("owner@rideshare.ee");
        user.SecurityStamp.Should().Be(initialStamp);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.RealtimeRevoker.DisconnectedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.EmailSender.SentMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangePasswordAsync_RevokesExistingSessionsAndIssuesFreshJwt_OnSuccess()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);

        var notFound = await harness.ProfileService.ChangePasswordAsync(Guid.NewGuid(), new ChangePasswordRequest
        {
            CurrentPassword = "Old",
            NewPassword = "NewPassword1!",
            ConfirmNewPassword = "NewPassword1!"
        });
        notFound.Outcome.Should().Be(ServiceOutcome.NotFound);

        harness.UserManager.ChangePasswordResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "PasswordMismatch", Description = "Incorrect password." });
        var wrongOld = await harness.ProfileService.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = "Wrong",
            NewPassword = "NewPassword1!",
            ConfirmNewPassword = "NewPassword1!"
        });
        wrongOld.Outcome.Should().Be(ServiceOutcome.BadRequest);
        wrongOld.Errors.Should().ContainSingle().Which.Should().Be("Incorrect password.");

        harness.UserManager.ChangePasswordResultOverride = IdentityResult.Success;
        var ok = await harness.ProfileService.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest
            {
                CurrentPassword = "OldPassword1!",
                NewPassword = "NewPassword1!",
                ConfirmNewPassword = "NewPassword1!"
            },
            userAgent: "Mozilla/5.0 (iPhone) Safari/605.1.15");

        ok.Outcome.Should().Be(ServiceOutcome.Success);
        ok.Data.Should().NotBeNull();
        user.ModifiedAt.Should().NotBeNull();
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle()
            .Which.DeviceName.Should().Be("Safari on iPhone");
    }

    [Fact]
    public async Task ChangePasswordAsync_RejectsInvalidOrLockedOutCurrentPassword_WithLockoutTrackingAndSessionRevocation()
    {
        var user = CreateUser("chgpwd-lockout@rideshare.ee");
        const string initialHash = "initial-password-hash";
        const string initialStamp = "stamp-owner";
        user.PasswordHash = initialHash;
        user.SecurityStamp = initialStamp;
        var harness = CreateHarness(user);

        // 1. Invalid CurrentPassword -> 400 BadRequest (invalid_credentials), verified with lockoutOnFailure: true outside transaction
        harness.SignInManager.SignInResultOverride = SignInResult.Failed;
        var invalidResult = await harness.ProfileService.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = "WrongPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        invalidResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        invalidResult.ErrorCode.Should().Be(ApiErrorCodes.InvalidCredentials);
        harness.SignInManager.LastLockoutOnFailure.Should().BeTrue();
        harness.UnitOfWork.TransactionCount.Should().Be(0);
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(0);
        user.PasswordHash.Should().Be(initialHash);
        user.SecurityStamp.Should().Be(initialStamp);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().BeEmpty();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();

        // 2. LockedOut -> 423 Locked (account_locked), revokes sessions + push devices in a dedicated revocation transaction + SignalR disconnect
        harness.SignInManager.SignInResultOverride = SignInResult.LockedOut;
        var lockedOutResult = await harness.ProfileService.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = "WrongPassword5!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        lockedOutResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        lockedOutResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        harness.SignInManager.LastLockoutOnFailure.Should().BeTrue();
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(1);
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(0);
        user.PasswordHash.Should().Be(initialHash);
        user.SecurityStamp.Should().Be(initialStamp);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.RealtimeRevoker.DisconnectedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
    }

    [Fact]
    public async Task ChangePasswordAsync_PreservesExplicitOrExistingSessionDeviceName()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);
        var familyId = Guid.NewGuid();
        var now = harness.TimeProvider.GetUtcNow().UtcDateTime;

        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            familyId,
            HashToken("existing-token"),
            now.AddDays(30),
            "Ott's iPhone 15 Pro"));

        var preservedResult = await harness.ProfileService.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest
            {
                CurrentPassword = "OldPassword1!",
                NewPassword = "NewPassword1!",
                ConfirmNewPassword = "NewPassword1!"
            },
            userAgent: "Dart/3.5 (dart:io)",
            currentSessionId: familyId);

        preservedResult.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Last().DeviceName.Should().Be("Ott's iPhone 15 Pro");

        var explicitResult = await harness.ProfileService.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest
            {
                CurrentPassword = "NewPassword1!",
                NewPassword = "NewerPassword2!",
                ConfirmNewPassword = "NewerPassword2!",
                DeviceName = "  Ott's Pixel 9  "
            },
            userAgent: "Dart/3.5 (dart:io)",
            currentSessionId: familyId);

        explicitResult.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Last().DeviceName.Should().Be("Ott's Pixel 9");
    }

    [Fact]
    public async Task ForgotAndResetPasswordAsync_RespectUniformResponsesAndRevokeSessions()
    {
        var user = CreateUser("user@rideshare.ee", firstName: "Kati", lastName: "Karu");
        var harness = CreateHarness(user);
        harness.UserManager.PasswordResetToken = "reset-token/abc";

        // Unknown email returns uniform success without sending email
        var unknownForgot = await harness.AuthService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "nobody@rideshare.ee" });
        unknownForgot.Outcome.Should().Be(ServiceOutcome.Success);
        harness.EmailSender.SentMessages.Should().BeEmpty();

        // Known email queues email with reset URL
        var knownForgot = await harness.AuthService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = " user@rideshare.ee " });
        knownForgot.Outcome.Should().Be(ServiceOutcome.Success);
        harness.EmailSender.SentMessages.Should().ContainSingle()
            .Which.Body.Should().Contain("/identity/reset-password?email=user%40rideshare.ee&token=reset-token%2Fabc");

        // Invalid token maps to uniform message
        harness.UserManager.ResetPasswordResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "InvalidToken", Description = "Invalid token." });
        var invalidReset = await harness.AuthService.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = user.Email!,
            Token = "bad",
            NewPassword = "NewPassword1!",
            ConfirmNewPassword = "NewPassword1!"
        });
        invalidReset.Outcome.Should().Be(ServiceOutcome.BadRequest);
        invalidReset.Errors.Should().ContainSingle().Which.Should().Be("Invalid or expired password reset token.");

        // Successful reset updates ModifiedAt and revokes all sessions
        harness.UserManager.ResetPasswordResultOverride = IdentityResult.Success;
        var validReset = await harness.AuthService.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = user.Email!,
            Token = "reset-token/abc",
            NewPassword = "NewPassword1!",
            ConfirmNewPassword = "NewPassword1!"
        });
        validReset.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);
    }

    [Fact]
    public async Task ChangePasswordAsync_RevokesPriorRefreshTokensAtomically_AndRollsBackOnRevocationFailure()
    {
        var user = CreateUser("atomic-chg@rideshare.ee");
        user.PasswordHash = "initial-password-hash";
        user.SecurityStamp = "initial-security-stamp";
        var harness = CreateHarness(user);
        var existingToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            Guid.NewGuid(),
            HashToken("prior-refresh-token"),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(30),
            "Phone");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(existingToken);
        harness.UnitOfWork.RefreshTokenRepo.RevokeAllException = new InvalidOperationException("Simulated revocation failure");

        var act = () => harness.ProfileService.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Simulated revocation failure");

        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(1);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(0);
        user.PasswordHash.Should().Be("initial-password-hash");
        user.SecurityStamp.Should().Be("initial-security-stamp");
        user.ModifiedAt.Should().BeNull();
        existingToken.RevokedAt.Should().BeNull();
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle().Which.Should().BeSameAs(existingToken);
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task ResetPasswordAsync_RevokesPriorRefreshTokensAtomically_AndRollsBackOnRevocationFailure()
    {
        var user = CreateUser("atomic-reset@rideshare.ee");
        user.PasswordHash = "initial-password-hash";
        user.SecurityStamp = "initial-security-stamp";
        var harness = CreateHarness(user);
        var existingToken = RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            Guid.NewGuid(),
            HashToken("prior-refresh-token"),
            harness.TimeProvider.GetUtcNow().UtcDateTime.AddDays(30),
            "Phone");
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(existingToken);
        harness.UnitOfWork.RefreshTokenRepo.RevokeAllException = new InvalidOperationException("Simulated revocation failure");

        var act = () => harness.AuthService.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = user.Email!,
            Token = "reset-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Simulated revocation failure");

        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(1);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(0);
        user.PasswordHash.Should().Be("initial-password-hash");
        user.SecurityStamp.Should().Be("initial-security-stamp");
        user.ModifiedAt.Should().BeNull();
        existingToken.RevokedAt.Should().BeNull();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task ChangePasswordAsync_CompletesRevocationAndSessionPersistence_WhenClientDisconnectsAfterValidation()
    {
        var user = CreateUser("disconnect-chg@rideshare.ee");
        var harness = CreateHarness(user);
        var now = harness.TimeProvider.GetUtcNow().UtcDateTime;
        var token1 = RefreshToken.Create(Guid.NewGuid(), user.Id, Guid.NewGuid(), HashToken("rt-1"), now.AddDays(30));
        var token2 = RefreshToken.Create(Guid.NewGuid(), user.Id, Guid.NewGuid(), HashToken("rt-2"), now.AddDays(30));
        harness.UnitOfWork.RefreshTokenRepo.Tokens.AddRange([token1, token2]);

        using var cts = new CancellationTokenSource();
        harness.UserManager.OnAfterPasswordMutated = _ => cts.Cancel();

        var result = await harness.ProfileService.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest
            {
                CurrentPassword = "OldPassword1!",
                NewPassword = "NewPassword2!",
                ConfirmNewPassword = "NewPassword2!"
            },
            cancellationToken: cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(1);
        harness.UnitOfWork.TransactionCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.UnitOfWork.RefreshTokenRepo.RevokeAllCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        token1.RevokedAt.Should().NotBeNull();
        token2.RevokedAt.Should().NotBeNull();
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Count(t => t.RevokedAt == null).Should().Be(1);
    }

    [Fact]
    public async Task ResetPasswordAsync_CompletesRevocation_WhenClientDisconnectsAfterValidation()
    {
        var user = CreateUser("disconnect-reset@rideshare.ee");
        var harness = CreateHarness(user);
        var now = harness.TimeProvider.GetUtcNow().UtcDateTime;
        var token1 = RefreshToken.Create(Guid.NewGuid(), user.Id, Guid.NewGuid(), HashToken("rt-1"), now.AddDays(30));
        var token2 = RefreshToken.Create(Guid.NewGuid(), user.Id, Guid.NewGuid(), HashToken("rt-2"), now.AddDays(30));
        harness.UnitOfWork.RefreshTokenRepo.Tokens.AddRange([token1, token2]);

        using var cts = new CancellationTokenSource();
        harness.UserManager.OnAfterPasswordMutated = _ => cts.Cancel();

        var result = await harness.AuthService.ResetPasswordAsync(
            new ResetPasswordRequest
            {
                Email = user.Email!,
                Token = "reset-token",
                NewPassword = "NewPassword2!",
                ConfirmNewPassword = "NewPassword2!"
            },
            cancellationToken: cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(1);
        harness.UnitOfWork.TransactionCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.UnitOfWork.RefreshTokenRepo.RevokeAllCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        token1.RevokedAt.Should().NotBeNull();
        token2.RevokedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ChangeAndResetPasswordAsync_AbortBeforeTransaction_WhenAlreadyCancelled()
    {
        var user = CreateUser("precancel@rideshare.ee");
        user.PasswordHash = "initial-hash";
        var harness = CreateHarness(user);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var changeAct = () => harness.ProfileService.ChangePasswordAsync(
            user.Id,
            new ChangePasswordRequest
            {
                CurrentPassword = "OldPassword1!",
                NewPassword = "NewPassword2!",
                ConfirmNewPassword = "NewPassword2!"
            },
            cancellationToken: cts.Token);
        var resetAct = () => harness.AuthService.ResetPasswordAsync(
            new ResetPasswordRequest
            {
                Email = user.Email!,
                Token = "reset-token",
                NewPassword = "NewPassword2!",
                ConfirmNewPassword = "NewPassword2!"
            },
            cancellationToken: cts.Token);

        await changeAct.Should().ThrowAsync<OperationCanceledException>();
        await resetAct.Should().ThrowAsync<OperationCanceledException>();
        harness.UnitOfWork.TransactionCount.Should().Be(0);
        user.PasswordHash.Should().Be("initial-hash");
    }

    [Fact]
    public async Task LoginAsync_AcquiresUserLockAndAborts_WhenStateChangesBeforeLock()
    {
        // 1. Deleted before lock acquired -> Unauthorized, no session created
        var deletedRaceUser = CreateUser("login-del@rideshare.ee");
        var deletedHarness = CreateHarness(deletedRaceUser);
        deletedHarness.UnitOfWork.UserRepo.OnLockUsers = _ => deletedRaceUser.IsDeleted = true;
        var deletedResult = await deletedHarness.AuthService.LoginAsync(new Login
        {
            Email = deletedRaceUser.Email!,
            Password = "Password1!"
        });
        deletedResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        deletedHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(deletedRaceUser.Id);
        deletedHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();

        // 2. Locked out before lock acquired -> LockedOut, no session created
        var lockedRaceUser = CreateUser("login-lock@rideshare.ee");
        var lockedHarness = CreateHarness(lockedRaceUser);
        lockedHarness.UnitOfWork.UserRepo.OnLockUsers = _ => lockedRaceUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
        var lockedResult = await lockedHarness.AuthService.LoginAsync(new Login
        {
            Email = lockedRaceUser.Email!,
            Password = "Password1!"
        });
        lockedResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        lockedResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        lockedHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(lockedRaceUser.Id);
        lockedHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();

        // 3. Email changed before lock acquired -> Unauthorized, no session created
        var emailRaceUser = CreateUser("login-old@rideshare.ee");
        var emailHarness = CreateHarness(emailRaceUser);
        emailHarness.UnitOfWork.UserRepo.OnLockUsers = _ => emailRaceUser.Email = "login-new@rideshare.ee";
        var emailResult = await emailHarness.AuthService.LoginAsync(new Login
        {
            Email = "login-old@rideshare.ee",
            Password = "Password1!"
        });
        emailResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        emailHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(emailRaceUser.Id);
        emailHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();

        // 4. Password changed before lock acquired (recheck fails) -> Unauthorized, no session created
        var pwdRaceUser = CreateUser("login-pwd@rideshare.ee");
        var pwdHarness = CreateHarness(pwdRaceUser);
        pwdHarness.UnitOfWork.UserRepo.OnLockUsers = _ => pwdHarness.SignInManager.SignInResultOverride = SignInResult.Failed;
        var pwdResult = await pwdHarness.AuthService.LoginAsync(new Login
        {
            Email = pwdRaceUser.Email!,
            Password = "OldPassword1!"
        });
        pwdResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        pwdHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(pwdRaceUser.Id);
        pwdHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshAsync_AcquiresUserLockAndRejects_WhenTokenRevokedOrUserLockedWhileWaitingForLock()
    {
        // 1. Token revoked concurrently while waiting on User row lock -> Unauthorized, no successor created
        var user1 = CreateUser("refresh-revoked@rideshare.ee");
        var harness1 = CreateHarness(user1);
        const string rawToken1 = "refresh-race-token-1";
        var token1 = RefreshToken.Create(
            Guid.NewGuid(),
            user1.Id,
            Guid.NewGuid(),
            HashToken(rawToken1),
            DateTime.UtcNow.AddDays(10));
        harness1.UnitOfWork.RefreshTokenRepo.Tokens.Add(token1);
        harness1.UnitOfWork.UserRepo.OnLockUsers = _ => token1.Revoke(DateTime.UtcNow);

        var result1 = await harness1.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken1 });
        result1.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness1.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(user1.Id);
        harness1.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle();
        harness1.UnitOfWork.RefreshTokenRepo.Tokens[0].RevokedAt.Should().NotBeNull();

        // 2. User locked out concurrently while waiting on User row lock -> Unauthorized, family revoked, no successor created
        var user2 = CreateUser("refresh-locked@rideshare.ee");
        var harness2 = CreateHarness(user2);
        const string rawToken2 = "refresh-race-token-2";
        var token2 = RefreshToken.Create(
            Guid.NewGuid(),
            user2.Id,
            Guid.NewGuid(),
            HashToken(rawToken2),
            DateTime.UtcNow.AddDays(10));
        harness2.UnitOfWork.RefreshTokenRepo.Tokens.Add(token2);
        harness2.UnitOfWork.UserRepo.OnLockUsers = _ => user2.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);

        var result2 = await harness2.AuthService.RefreshAsync(new RefreshTokenRequest { RefreshToken = rawToken2 });
        result2.Outcome.Should().Be(ServiceOutcome.Unauthorized);
        harness2.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(user2.Id);
        harness2.UnitOfWork.RefreshTokenRepo.Tokens.Should().ContainSingle();
        harness2.UnitOfWork.RefreshTokenRepo.RevokedFamilyIds.Should().Contain(token2.FamilyId);
    }

    [Fact]
    public async Task CredentialChangeOperations_AcquireUserLockAndAbort_WhenUserBecomesLockedOrDeletedBeforeLock()
    {
        // 1. ChangePasswordAsync -> acquires User lock and rejects if locked out before lock acquired
        var pwdUser = CreateUser("chgpwd-lockrace@rideshare.ee");
        var pwdHarness = CreateHarness(pwdUser);
        pwdHarness.UnitOfWork.UserRepo.OnLockUsers = _ => pwdUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
        var pwdResult = await pwdHarness.ProfileService.ChangePasswordAsync(pwdUser.Id, new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        pwdResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        pwdResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        pwdHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(pwdUser.Id);
        pwdHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();

        // 2. UpdateProfileAsync (email change) -> acquires User lock and rejects if locked out before lock acquired
        var emailUser = CreateUser("email-lockrace@rideshare.ee");
        var emailHarness = CreateHarness(emailUser);
        emailHarness.UnitOfWork.UserRepo.OnLockUsers = _ => emailUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
        var emailResult = await emailHarness.ProfileService.UpdateProfileAsync(emailUser.Id, new UpdateProfileRequest
        {
            FirstName = emailUser.FirstName,
            LastName = emailUser.LastName,
            Email = "email-changed@rideshare.ee",
            CurrentPassword = "Password1!"
        });
        emailResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        emailResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        emailHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(emailUser.Id);
        emailHarness.UnitOfWork.RefreshTokenRepo.Tokens.Should().BeEmpty();

        // 3. ResetPasswordAsync -> acquires User lock and rejects if user deleted before lock acquired
        var resetUser = CreateUser("reset-delrace@rideshare.ee");
        var resetHarness = CreateHarness(resetUser);
        resetHarness.UnitOfWork.UserRepo.OnLockUsers = _ => resetUser.IsDeleted = true;
        var resetResult = await resetHarness.AuthService.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = resetUser.Email!,
            Token = "reset-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        resetResult.Outcome.Should().Be(ServiceOutcome.BadRequest);
        resetHarness.UnitOfWork.UserRepo.LockCalls.Should().ContainSingle().Which.Should().Equal(resetUser.Id);
    }

    [Fact]
    public async Task ConfirmAndResendEmailAsync_HandleEdgeCasesCleanly()
    {
        var user = CreateUser("user@rideshare.ee");
        var harness = CreateHarness(user);

        // Invalid token produces uniform message
        harness.UserManager.ConfirmEmailResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "InvalidToken", Description = "Bad token" });
        var badConfirm = await harness.AuthService.ConfirmEmailAsync(new ConfirmEmailRequest { Email = user.Email!, Token = "bad" });
        badConfirm.Outcome.Should().Be(ServiceOutcome.BadRequest);
        badConfirm.Errors.Should().ContainSingle().Which.Should().Be("Invalid or expired email confirmation token.");

        // Non-InvalidToken error surfaces description
        harness.UserManager.ConfirmEmailResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "ConcurrencyFailure", Description = "Concurrency error." });
        var otherError = await harness.AuthService.ConfirmEmailAsync(new ConfirmEmailRequest { Email = user.Email!, Token = "bad" });
        otherError.Outcome.Should().Be(ServiceOutcome.BadRequest);
        otherError.Errors.Should().ContainSingle().Which.Should().Be("Concurrency error.");

        // Resend when unconfirmed sends email; when confirmed returns BadRequest
        var resendOk = await harness.AuthService.ResendConfirmationEmailAsync(user.Id);
        resendOk.Outcome.Should().Be(ServiceOutcome.Success);
        harness.EmailSender.SentMessages.Should().ContainSingle();

        harness.UserManager.ConfirmEmailResultOverride = IdentityResult.Success;
        var confirmOk = await harness.AuthService.ConfirmEmailAsync(new ConfirmEmailRequest { Email = user.Email!, Token = "good" });
        confirmOk.Outcome.Should().Be(ServiceOutcome.Success);
        user.EmailConfirmed.Should().BeTrue();

        var resendAlreadyConfirmed = await harness.AuthService.ResendConfirmationEmailAsync(user.Id);
        resendAlreadyConfirmed.Outcome.Should().Be(ServiceOutcome.BadRequest);
        resendAlreadyConfirmed.Errors.Should().ContainSingle().Which.Should().Be("Your email address is already confirmed.");
    }

    [Fact]
    public async Task ExportDataAndDeleteProfileAsync_HandleMissingAndAnonymization()
    {
        var user = CreateUser("delete-me@rideshare.ee", firstName: "Anna", lastName: "Kivi");
        user.PhoneNumber = "+372 5000 0000";
        user.EmailConfirmed = true;
        var harness = CreateHarness(user);

        var missingExport = await harness.PrivacyService.ExportDataAsync(Guid.NewGuid());
        missingExport.Outcome.Should().Be(ServiceOutcome.NotFound);

        var expectedExport = new AccountDataExportModel();
        harness.ExportRepo.ExportsByUser[user.Id] = expectedExport;
        var okExport = await harness.PrivacyService.ExportDataAsync(user.Id);
        okExport.Outcome.Should().Be(ServiceOutcome.Success);
        okExport.Data.Should().BeSameAs(expectedExport);

        var deleteOk = await harness.PrivacyService.DeleteProfileAsync(user.Id);
        deleteOk.Outcome.Should().Be(ServiceOutcome.Success);
        user.IsDeleted.Should().BeTrue();
        user.FirstName.Should().Be("Deleted");
        user.LastName.Should().Be("User");
        user.Email.Should().Be($"deleted-{user.Id:N}@deleted.invalid");
        user.PhoneNumber.Should().BeNull();
        user.EmailConfirmed.Should().BeFalse();
        user.LockoutEnd.Should().Be(DateTimeOffset.MaxValue);

        harness.UnitOfWork.SavedAlertRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.UserBlockRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.NotificationPreferenceRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.TransportOfferRepo.ClearedLiveLocationUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().ContainSingle().Which.Should().Be(user.Id);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().ContainSingle().Which.Should().Be(user.Id);

        // Deleting an already-deleted user returns NotFound
        var deleteAgain = await harness.PrivacyService.DeleteProfileAsync(user.Id);
        deleteAgain.Outcome.Should().Be(ServiceOutcome.NotFound);
    }

    [Fact]
    public async Task UpdateProfileAndDeleteProfile_RollBackTransaction_WhenIdentityFailsMidTransaction()
    {
        var user = CreateUser("rollback@rideshare.ee", firstName: "Orig", lastName: "Name");
        user.EmailConfirmed = true;
        var initialStamp = "stamp-orig";
        user.SecurityStamp = initialStamp;
        var harness = CreateHarness(user);

        // 1. UpdateProfileAsync: SetEmailAsync succeeds, SetUserNameAsync fails -> full rollback
        harness.UserManager.SetUserNameResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "UserNameFailed", Description = "Username update rejected." });
        var updateFail = await harness.ProfileService.UpdateProfileAsync(user.Id, new UpdateProfileRequest
        {
            FirstName = "Changed",
            LastName = "User",
            Email = "changed@rideshare.ee",
            CurrentPassword = "Password1!"
        });

        updateFail.Outcome.Should().Be(ServiceOutcome.BadRequest);
        updateFail.Errors.Should().ContainSingle().Which.Should().Be("Username update rejected.");
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(1);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(0);
        user.Email.Should().Be("rollback@rideshare.ee");
        user.SecurityStamp.Should().Be(initialStamp);
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
        harness.EmailSender.SentMessages.Should().BeEmpty();

        // 2. DeleteProfileAsync: SetEmailAndUserNameAsync succeeds, UpdateSecurityStampAsync fails -> full rollback
        harness.UserManager.SetUserNameResultOverride = IdentityResult.Success;
        harness.UserManager.UpdateSecurityStampResultOverride = IdentityResult.Failed(
            new IdentityError { Code = "StampFailed", Description = "Security stamp update rejected." });
        var deleteFail = await harness.PrivacyService.DeleteProfileAsync(user.Id);

        deleteFail.Outcome.Should().Be(ServiceOutcome.BadRequest);
        deleteFail.Errors.Should().ContainSingle().Which.Should().Be("Security stamp update rejected.");
        harness.UnitOfWork.RolledBackTransactionCount.Should().Be(2);
        harness.UnitOfWork.CommittedTransactionCount.Should().Be(0);
        user.IsDeleted.Should().BeFalse();
        user.Email.Should().Be("rollback@rideshare.ee");
        user.SecurityStamp.Should().Be(initialStamp);
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteProfileAsync_CompletesSessionRevocationNotificationsAndBroadcasts_WhenCallerCancelsAfterCommit()
    {
        var user = CreateUser("delete-disconnect@rideshare.ee");
        var counterpartId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var activeMatch = new ActiveMatchCascadeInfo(
            transportId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(counterpartId, "counterpart@rideshare.ee", "Counterpart User", false),
            new ActiveMatchParticipantInfo(user.Id, user.Email, "Delete User", false));

        var harness = CreateDeleteLifecycleHarness(user, [activeMatch]);
        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.PrivacyService.DeleteProfileAsync(user.Id, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.RealtimeRevoker.DisconnectedUsersWithTokens.Should().ContainSingle(c =>
            c.UserId == user.Id && c.CancellationToken == CancellationToken.None);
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

    [Fact]
    public async Task DeleteProfileAsync_LogsPostCommitErrorsWithoutFailingMutation_WhenCallerCancelsAfterCommit()
    {
        var user = CreateUser("delete-error@rideshare.ee");
        var counterpartId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var activeMatch = new ActiveMatchCascadeInfo(
            transportId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            IsNeedAd: false,
            "Tallinn",
            "Tartu",
            new ActiveMatchParticipantInfo(counterpartId, "counterpart@rideshare.ee", "Counterpart User", false),
            new ActiveMatchParticipantInfo(user.Id, user.Email, "Delete User", false));

        var harness = CreateDeleteLifecycleHarness(user, [activeMatch]);
        harness.RealtimeRevoker.ThrowOnDisconnectUser = true;
        harness.NotificationService.ThrowOnNotifyMany = true;
        harness.RealtimeNotifier.ThrowOnMatchStatusChanged = true;

        using var cts = new CancellationTokenSource();
        harness.UnitOfWork.OnAfterTransactionCommitted = cts.Cancel;

        var result = await harness.PrivacyService.DeleteProfileAsync(user.Id, cts.Token);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        user.IsDeleted.Should().BeTrue();
        harness.RealtimeRevoker.DisconnectedUsersWithTokens.Should().ContainSingle(c => c.CancellationToken == CancellationToken.None);
        harness.NotificationService.AttemptedCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.RealtimeNotifier.AttemptedCancellationTokens.Should().ContainSingle().Which.Should().Be(CancellationToken.None);
        harness.SessionRevocationLogger.WarningMessages.Should().ContainSingle(m => m.Contains(user.Id.ToString()));
        harness.LifecycleLogger.WarningMessages.Should().HaveCount(2);
    }

    [Fact]
    public async Task SessionRevocationsPasswordChangesAndLockout_SoftDeleteDevicesAndDisconnectRealtimeSessions()
    {
        var user = CreateUser("revoker@rideshare.ee");
        var harness = CreateHarness(user);
        var family1 = Guid.NewGuid();
        var family2 = Guid.NewGuid();
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            family1,
            HashToken("rt-1"),
            DateTime.UtcNow.AddDays(30)));
        harness.UnitOfWork.RefreshTokenRepo.Tokens.Add(RefreshToken.Create(
            Guid.NewGuid(),
            user.Id,
            family2,
            HashToken("rt-2"),
            DateTime.UtcNow.AddDays(30)));

        // 1. RevokeSessionAsync
        (await harness.SessionService.RevokeSessionAsync(user.Id, family1)).Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedSessionFamilies.Should().Contain((user.Id, family1));
        harness.RealtimeRevoker.DisconnectedSessions.Should().Contain((user.Id, family1));

        // 2. RevokeOtherSessionsAsync
        (await harness.SessionService.RevokeOtherSessionsAsync(user.Id, family2)).Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedOtherSessionFamilies.Should().Contain((user.Id, family2));
        harness.RealtimeRevoker.DisconnectedOtherSessions.Should().Contain((user.Id, family2));

        // 3. LogoutAsync by refreshToken
        (await harness.SessionService.LogoutAsync(new LogoutRequest { RefreshToken = "rt-2" }, null, null)).Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedSessionFamilies.Should().Contain((user.Id, family2));
        harness.RealtimeRevoker.DisconnectedSessions.Should().Contain((user.Id, family2));

        // 4. ChangePasswordAsync
        (await harness.ProfileService.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        })).Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().Contain(user.Id);
        harness.RealtimeRevoker.DisconnectedUsers.Should().Contain(user.Id);

        // 5. ResetPasswordAsync
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Clear();
        harness.RealtimeRevoker.DisconnectedUsers.Clear();
        (await harness.AuthService.ResetPasswordAsync(new ResetPasswordRequest
        {
            Email = user.Email!,
            Token = "reset-token",
            NewPassword = "AnotherPassword3!",
            ConfirmNewPassword = "AnotherPassword3!"
        })).Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().Contain(user.Id);
        harness.RealtimeRevoker.DisconnectedUsers.Should().Contain(user.Id);

        // 6. Unauthenticated LoginAsync lockout must NOT revoke sessions, push devices, or SignalR connections
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Clear();
        harness.RealtimeRevoker.DisconnectedUsers.Clear();
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Clear();
        harness.SignInManager.SignInResultOverride = SignInResult.LockedOut;
        var loginLockoutResult = await harness.AuthService.LoginAsync(new Login { Email = user.Email!, Password = "Wrong" });
        loginLockoutResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
        loginLockoutResult.ErrorCode.Should().Be(ApiErrorCodes.AccountLocked);
        harness.UnitOfWork.RefreshTokenRepo.RevokedAllUsers.Should().BeEmpty();
        harness.UnitOfWork.UserDeviceRepo.SoftDeletedUsers.Should().BeEmpty();
        harness.RealtimeRevoker.DisconnectedUsers.Should().BeEmpty();
    }

    private static User CreateUser(
        string email,
        string firstName = "Test",
        string lastName = "User",
        bool isDeleted = false) => new()
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            FirstName = firstName,
            LastName = lastName,
            IsDeleted = isDeleted,
            CreatedAt = DateTime.UtcNow.AddDays(-10)
        };

    private static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static TestHarness CreateHarness(params User[] seedUsers)
    {
        var userManager = new FakeUserManager(seedUsers);
        var signInManager = new FakeSignInManager(userManager);
        var uow = new StubUnitOfWork(userManager);
        var reviewService = new StubReviewService();
        var emailSender = new RecordingEmailSender();
        var exportRepo = new StubAccountDataExportRepository();
        var graceCache = new RefreshTokenGraceCache();
        var timeProvider = new MutableTimeProvider();
        var realtimeRevoker = new RecordingRealtimeSessionRevoker();
        var frontendUrlProvider = new FrontendUrlProvider(Options.Create(new FrontendOptions
        {
            BaseUrl = "https://app.rideshare.test/"
        }));
        var jwtOptions = Options.Create(new JwtOptions
        {
            Key = JwtSigningKey,
            Issuer = JwtIssuer,
            AccessTokenExpireMinutes = 15,
            RefreshTokenExpireDays = 30,
            RefreshGraceWindowSeconds = 30
        });
        var identityGateway = new IdentityAccountGateway(userManager, signInManager);
        var jwtTokenService = new JwtTokenService(signInManager, userManager, jwtOptions, timeProvider);
        var sessionRevocationService = new SessionRevocationService(
            uow,
            realtimeRevoker,
            timeProvider,
            NullLogger<SessionRevocationService>.Instance);
        var sessionService = new SessionService(uow, jwtTokenService, sessionRevocationService, timeProvider);
        var authService = new AuthService(
            identityGateway,
            jwtTokenService,
            sessionService,
            sessionRevocationService,
            uow,
            graceCache,
            emailSender,
            frontendUrlProvider,
            timeProvider,
            NullLogger<AuthService>.Instance);
        var profileService = new AccountProfileService(
            identityGateway,
            sessionService,
            sessionRevocationService,
            reviewService,
            uow,
            emailSender,
            frontendUrlProvider,
            timeProvider,
            NullLogger<AccountProfileService>.Instance);
        var privacyService = new AccountPrivacyService(
            identityGateway,
            exportRepo,
            uow,
            sessionRevocationService,
            timeProvider,
            NullLogger<AccountPrivacyService>.Instance);

        return new TestHarness(
            authService,
            sessionService,
            profileService,
            privacyService,
            userManager,
            signInManager,
            uow,
            reviewService,
            emailSender,
            exportRepo,
            graceCache,
            timeProvider,
            realtimeRevoker);
    }

    private static DeleteLifecycleHarness CreateDeleteLifecycleHarness(
        User seedUser,
        IReadOnlyList<ActiveMatchCascadeInfo> activeMatches)
    {
        var userManager = new FakeUserManager([seedUser]);
        var signInManager = new FakeSignInManager(userManager);
        var uow = new StubUnitOfWork(userManager);
        uow.TransportRepo.ActiveMatches.AddRange(activeMatches);
        var timeProvider = new MutableTimeProvider();
        var realtimeRevoker = new RecordingRealtimeSessionRevoker();
        var notificationService = new RecordingNotificationService();
        var realtimeNotifier = new RecordingRealtimeNotifier();
        var lifecycleLogger = new RecordingLogger<MatchLifecycleService>();
        var sessionRevocationLogger = new RecordingLogger<SessionRevocationService>();
        var privacyLogger = new RecordingLogger<AccountPrivacyService>();
        var matchLifecycleService = new MatchLifecycleService(
            uow,
            notificationService,
            realtimeNotifier,
            lifecycleLogger,
            timeProvider);
        var identityGateway = new IdentityAccountGateway(userManager, signInManager);
        var sessionRevocationService = new SessionRevocationService(
            uow,
            realtimeRevoker,
            timeProvider,
            sessionRevocationLogger);
        var exportRepo = new StubAccountDataExportRepository();

        var service = new AccountPrivacyService(
            identityGateway,
            exportRepo,
            uow,
            sessionRevocationService,
            timeProvider,
            privacyLogger,
            matchLifecycleService);

        return new DeleteLifecycleHarness(
            service,
            uow,
            realtimeRevoker,
            notificationService,
            realtimeNotifier,
            sessionRevocationLogger,
            lifecycleLogger);
    }

    private sealed record DeleteLifecycleHarness(
        AccountPrivacyService PrivacyService,
        StubUnitOfWork UnitOfWork,
        RecordingRealtimeSessionRevoker RealtimeRevoker,
        RecordingNotificationService NotificationService,
        RecordingRealtimeNotifier RealtimeNotifier,
        RecordingLogger<SessionRevocationService> SessionRevocationLogger,
        RecordingLogger<MatchLifecycleService> LifecycleLogger);

    private sealed record TestHarness(
        AuthService AuthService,
        SessionService SessionService,
        AccountProfileService ProfileService,
        AccountPrivacyService PrivacyService,
        FakeUserManager UserManager,
        FakeSignInManager SignInManager,
        StubUnitOfWork UnitOfWork,
        StubReviewService ReviewService,
        RecordingEmailSender EmailSender,
        StubAccountDataExportRepository ExportRepo,
        RefreshTokenGraceCache GraceCache,
        MutableTimeProvider TimeProvider,
        RecordingRealtimeSessionRevoker RealtimeRevoker);

    private sealed class RecordingRealtimeSessionRevoker : IRealtimeSessionRevoker
    {
        public bool ThrowOnDisconnectUser { get; set; }
        public List<Guid> DisconnectedUsers { get; } = [];
        public List<(Guid UserId, CancellationToken CancellationToken)> DisconnectedUsersWithTokens { get; } = [];
        public List<(Guid UserId, Guid SessionFamilyId)> DisconnectedSessions { get; } = [];
        public List<(Guid UserId, Guid CurrentSessionFamilyId)> DisconnectedOtherSessions { get; } = [];

        public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            DisconnectedUsers.Add(userId);
            DisconnectedUsersWithTokens.Add((userId, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
            if (ThrowOnDisconnectUser)
            {
                throw new InvalidOperationException("Simulated SignalR session disconnect failure.");
            }

            return Task.CompletedTask;
        }

        public Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default)
        {
            DisconnectedSessions.Add((userId, sessionFamilyId));
            return Task.CompletedTask;
        }

        public Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default)
        {
            DisconnectedOtherSessions.Add((userId, currentSessionFamilyId));
            return Task.CompletedTask;
        }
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

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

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

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class FakeUserManager : UserManager<User>
    {
        public Dictionary<Guid, User> UsersById { get; } = [];
        public Dictionary<Guid, List<string>> RolesByUserId { get; } = [];
        public IdentityResult CreateResultOverride { get; set; } = IdentityResult.Success;
        public IdentityResult SetUserNameResultOverride { get; set; } = IdentityResult.Success;
        public IdentityResult UpdateSecurityStampResultOverride { get; set; } = IdentityResult.Success;
        public IdentityResult ChangePasswordResultOverride { get; set; } = IdentityResult.Success;
        public IdentityResult ConfirmEmailResultOverride { get; set; } = IdentityResult.Success;
        public IdentityResult ResetPasswordResultOverride { get; set; } = IdentityResult.Success;
        public string EmailConfirmationToken { get; set; } = "email-token";
        public string PasswordResetToken { get; set; } = "reset-token";
        public Action<User>? OnAfterPasswordMutated { get; set; }

        public FakeUserManager(IEnumerable<User> seedUsers)
            : base(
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
            foreach (var user in seedUsers)
            {
                UsersById[user.Id] = user;
            }
        }

        public override Task<User?> FindByEmailAsync(string email)
        {
            var match = UsersById.Values.FirstOrDefault(u =>
                string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(match);
        }

        public override Task<User?> FindByIdAsync(string userId)
        {
            if (Guid.TryParse(userId, out var id) && UsersById.TryGetValue(id, out var user))
            {
                return Task.FromResult<User?>(user);
            }

            return Task.FromResult<User?>(null);
        }

        public override Task<IdentityResult> CreateAsync(User user, string password)
        {
            if (!CreateResultOverride.Succeeded)
            {
                return Task.FromResult(CreateResultOverride);
            }

            if (user.Id == Guid.Empty)
            {
                user.Id = Guid.NewGuid();
            }

            UsersById[user.Id] = user;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<bool> IsLockedOutAsync(User user) =>
            Task.FromResult(user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow);

        public override Task<IdentityResult> SetEmailAsync(User user, string? email)
        {
            user.Email = email;
            user.EmailConfirmed = false;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> SetUserNameAsync(User user, string? userName)
        {
            if (!SetUserNameResultOverride.Succeeded)
            {
                return Task.FromResult(SetUserNameResultOverride);
            }

            user.UserName = userName;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> UpdateAsync(User user)
        {
            UsersById[user.Id] = user;
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> UpdateSecurityStampAsync(User user)
        {
            if (!UpdateSecurityStampResultOverride.Succeeded)
            {
                return Task.FromResult(UpdateSecurityStampResultOverride);
            }

            user.SecurityStamp = Guid.NewGuid().ToString("N");
            return Task.FromResult(IdentityResult.Success);
        }

        public override Task<IdentityResult> ChangePasswordAsync(User user, string currentPassword, string newPassword)
        {
            if (ChangePasswordResultOverride.Succeeded)
            {
                user.PasswordHash = PasswordHasher.HashPassword(user, newPassword);
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                OnAfterPasswordMutated?.Invoke(user);
            }

            return Task.FromResult(ChangePasswordResultOverride);
        }

        public override Task<string> GenerateEmailConfirmationTokenAsync(User user) =>
            Task.FromResult(EmailConfirmationToken);

        public override Task<string> GeneratePasswordResetTokenAsync(User user) =>
            Task.FromResult(PasswordResetToken);

        public override Task<IdentityResult> ConfirmEmailAsync(User user, string token)
        {
            if (ConfirmEmailResultOverride.Succeeded)
            {
                user.EmailConfirmed = true;
            }

            return Task.FromResult(ConfirmEmailResultOverride);
        }

        public override Task<IdentityResult> ResetPasswordAsync(User user, string token, string newPassword)
        {
            if (ResetPasswordResultOverride.Succeeded)
            {
                user.PasswordHash = PasswordHasher.HashPassword(user, newPassword);
                user.SecurityStamp = Guid.NewGuid().ToString("N");
                OnAfterPasswordMutated?.Invoke(user);
            }

            return Task.FromResult(ResetPasswordResultOverride);
        }

        public override Task<IList<string>> GetRolesAsync(User user) =>
            Task.FromResult<IList<string>>(
                RolesByUserId.TryGetValue(user.Id, out var roles)
                    ? [.. roles]
                    : []);
    }

    private sealed class FakeSignInManager : SignInManager<User>
    {
        private readonly FakeUserManager _fakeUserManager;
        public SignInResult SignInResultOverride { get; set; } = SignInResult.Success;
        public bool? LastLockoutOnFailure { get; private set; }

        public FakeSignInManager(FakeUserManager userManager)
            : base(
                userManager,
                new HttpContextAccessor(),
                new StubClaimsPrincipalFactory(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                NullLogger<SignInManager<User>>.Instance,
                new StubAuthenticationSchemeProvider(),
                new DefaultUserConfirmation<User>())
        {
            _fakeUserManager = userManager;
        }

        public override Task<SignInResult> CheckPasswordSignInAsync(User user, string password, bool lockoutOnFailure)
        {
            LastLockoutOnFailure = lockoutOnFailure;
            return Task.FromResult(SignInResultOverride);
        }

        public override Task<ClaimsPrincipal> CreateUserPrincipalAsync(User user)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Email, user.Email ?? string.Empty)
            };
            if (_fakeUserManager.RolesByUserId.TryGetValue(user.Id, out var roles))
            {
                foreach (var role in roles)
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
            }
            if (!string.IsNullOrEmpty(user.SecurityStamp))
            {
                claims.Add(new Claim("AspNet.Identity.SecurityStamp", user.SecurityStamp));
            }

            var identity = new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme);
            return Task.FromResult(new ClaimsPrincipal(identity));
        }
    }

    private sealed class StubClaimsPrincipalFactory : IUserClaimsPrincipalFactory<User>
    {
        public Task<ClaimsPrincipal> CreateAsync(User user) =>
            Task.FromResult(new ClaimsPrincipal(new ClaimsIdentity()));
    }

    private sealed class StubAuthenticationSchemeProvider : IAuthenticationSchemeProvider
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

    private sealed class StubReviewService : IReviewService
    {
        public Dictionary<Guid, (double? AverageRating, int ReviewCount)> StatsByUser { get; } = [];

        public Task<ServiceResult<ReviewModel>> CreateAsync(CreateReviewRequest request, Guid reviewerUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<UserRatingSummaryModel>> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, Guid? viewerUserId = null, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(StatsByUser.TryGetValue(userId, out var stats) ? stats : (null, 0));
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<EmailMessage> SentMessages { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            SentMessages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class StubAccountDataExportRepository : IAccountDataExportRepository
    {
        public Dictionary<Guid, AccountDataExportModel> ExportsByUser { get; } = [];

        public Task<AccountDataExportModel?> GetUserDataExportAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ExportsByUser.TryGetValue(userId, out var export) ? export : null);
    }

    private sealed class StubUnitOfWork(FakeUserManager userManager) : IUnitOfWork
    {
        public Action? OnAfterTransactionCommitted { get; set; }
        public int TransactionCount { get; private set; }
        public int CommittedTransactionCount { get; private set; }
        public int RolledBackTransactionCount { get; private set; }
        public List<CancellationToken> TransactionCancellationTokens { get; } = [];
        public StubRefreshTokenRepository RefreshTokenRepo { get; } = new();
        public StubSavedAlertRepository SavedAlertRepo { get; } = new();
        public StubUserBlockRepository UserBlockRepo { get; } = new();
        public StubNotificationPreferenceRepository NotificationPreferenceRepo { get; } = new();
        public StubUserDeviceRepository UserDeviceRepo { get; } = new();
        public StubTransportNeedRepository TransportNeedRepo { get; } = new();
        public StubTransportOfferRepository TransportOfferRepo { get; } = new();
        public StubTransportRepository TransportRepo { get; } = new();
        public StubUserRepository UserRepo { get; } = new();

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => TransportNeedRepo;
        public ITransportOfferRepository TransportOffers => TransportOfferRepo;
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => NotificationPreferenceRepo;
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => new StubTripShareRepository();
        public IUserDeviceRepository UserDevices => UserDeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => SavedAlertRepo;
        public IUserBlockRepository UserBlocks => UserBlockRepo;
        public IRefreshTokenRepository RefreshTokens => RefreshTokenRepo;
        public IUserRepository Users => UserRepo;
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(1);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            ExecuteInTransactionCoreAsync(action, static _ => true, cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            ExecuteInTransactionCoreAsync(action, static result => result.IsSuccess, cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            ExecuteInTransactionCoreAsync(action, static result => result.IsSuccess, cancellationToken);

        private async Task<TResult> ExecuteInTransactionCoreAsync<TResult>(
            Func<CancellationToken, Task<TResult>> action,
            Func<TResult, bool> shouldCommit,
            CancellationToken cancellationToken)
        {
            TransactionCount++;
            TransactionCancellationTokens.Add(cancellationToken);

            var userSnapshots = userManager.UsersById.ToDictionary(
                kvp => kvp.Key,
                kvp => (
                    kvp.Value.PasswordHash,
                    kvp.Value.SecurityStamp,
                    kvp.Value.ModifiedAt,
                    kvp.Value.Email,
                    kvp.Value.UserName,
                    kvp.Value.IsDeleted,
                    kvp.Value.DeletedAt,
                    kvp.Value.LockoutEnabled,
                    kvp.Value.LockoutEnd));
            var tokenSnapshots = RefreshTokenRepo.Tokens
                .Select(t => (Token: t, t.RevokedAt, t.ReplacedByTokenHash))
                .ToList();
            var revokedAllSnapshot = RefreshTokenRepo.RevokedAllUsers.ToList();
            var softDeletedDevicesSnapshot = UserDeviceRepo.SoftDeletedUsers.ToList();

            void RestoreSnapshots()
            {
                foreach (var (id, snapshot) in userSnapshots)
                {
                    if (userManager.UsersById.TryGetValue(id, out var user))
                    {
                        user.PasswordHash = snapshot.PasswordHash;
                        user.SecurityStamp = snapshot.SecurityStamp;
                        user.ModifiedAt = snapshot.ModifiedAt;
                        user.Email = snapshot.Email;
                        user.UserName = snapshot.UserName;
                        user.IsDeleted = snapshot.IsDeleted;
                        user.DeletedAt = snapshot.DeletedAt;
                        user.LockoutEnabled = snapshot.LockoutEnabled;
                        user.LockoutEnd = snapshot.LockoutEnd;
                    }
                }

                RefreshTokenRepo.Tokens.Clear();
                foreach (var snapshot in tokenSnapshots)
                {
                    if (snapshot.Token.RevokedAt == snapshot.RevokedAt
                        && snapshot.Token.ReplacedByTokenHash == snapshot.ReplacedByTokenHash)
                    {
                        RefreshTokenRepo.Tokens.Add(snapshot.Token);
                        continue;
                    }

                    var restored = RefreshToken.Create(
                        snapshot.Token.Id,
                        snapshot.Token.UserId,
                        snapshot.Token.FamilyId,
                        snapshot.Token.TokenHash,
                        snapshot.Token.ExpiresAt,
                        snapshot.Token.DeviceName);
                    if (snapshot.RevokedAt.HasValue)
                    {
                        restored.Revoke(snapshot.RevokedAt.Value, snapshot.ReplacedByTokenHash);
                    }
                    RefreshTokenRepo.Tokens.Add(restored);
                }

                RefreshTokenRepo.RevokedAllUsers.Clear();
                RefreshTokenRepo.RevokedAllUsers.AddRange(revokedAllSnapshot);

                UserDeviceRepo.SoftDeletedUsers.Clear();
                UserDeviceRepo.SoftDeletedUsers.AddRange(softDeletedDevicesSnapshot);

                RolledBackTransactionCount++;
            }

            try
            {
                var result = await action(cancellationToken);
                if (shouldCommit(result))
                {
                    CommittedTransactionCount++;
                    OnAfterTransactionCommitted?.Invoke();
                }
                else
                {
                    RestoreSnapshots();
                }

                return result;
            }
            catch
            {
                RestoreSnapshots();
                throw;
            }
        }
    }

    private sealed class StubRefreshTokenRepository : IRefreshTokenRepository
    {
        public List<RefreshToken> Tokens { get; } = [];
        public List<Guid> RevokedFamilyIds { get; } = [];
        public List<Guid> RevokedAllUsers { get; } = [];
        public List<CancellationToken> RevokeAllCancellationTokens { get; } = [];
        public List<(Guid UserId, Guid CurrentFamilyId)> RevokedOtherFamiliesCalls { get; } = [];
        public bool FailTryMarkRotated { get; set; }
        public Action? OnBeforeTryMarkRotated { get; set; }
        public Exception? RevokeAllException { get; set; }

        public RefreshToken Add(RefreshToken entity)
        {
            Tokens.Add(entity);
            return entity;
        }

        public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Tokens.FirstOrDefault(t => t.TokenHash == tokenHash));

        public Task<RefreshToken?> GetByTokenHashReadOnlyAsync(string tokenHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Tokens.FirstOrDefault(t => t.TokenHash == tokenHash));

        public Task<bool> TryMarkRotatedAsync(Guid id, DateTime revokedAtUtc, string replacedByTokenHash, CancellationToken cancellationToken = default)
        {
            OnBeforeTryMarkRotated?.Invoke();
            OnBeforeTryMarkRotated = null;

            if (FailTryMarkRotated)
            {
                return Task.FromResult(false);
            }

            var token = Tokens.FirstOrDefault(t => t.Id == id && t.RevokedAt == null && string.IsNullOrEmpty(t.ReplacedByTokenHash));
            if (token == null)
            {
                return Task.FromResult(false);
            }

            token.Revoke(revokedAtUtc, replacedByTokenHash);
            return Task.FromResult(true);
        }

        public Task<RefreshToken?> GetActiveSessionByIdOrFamilyAsync(Guid id, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult(Tokens.FirstOrDefault(t =>
                t.UserId == userId &&
                (t.Id == id || t.FamilyId == id) &&
                t.RevokedAt == null &&
                t.ExpiresAt > utcNow));

        public Task<bool> IsSessionActiveAsync(Guid userId, Guid familyId, DateTime utcNow, CancellationToken cancellationToken = default) =>
            Task.FromResult(Tokens.Any(t =>
                t.UserId == userId &&
                t.FamilyId == familyId &&
                t.RevokedAt == null &&
                t.ExpiresAt > utcNow));

        public Task<PagedResult<SessionModel>> GetActiveSessionsAsync(Guid userId, Guid? currentSessionId, DateTime utcNow, int page, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<SessionModel>());

        public Task<int> RevokeFamilyAsync(Guid familyId, Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            RevokedFamilyIds.Add(familyId);
            return Task.FromResult(1);
        }

        public Task<int> RevokeOtherFamiliesAsync(Guid userId, Guid currentFamilyId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            RevokedOtherFamiliesCalls.Add((userId, currentFamilyId));
            return Task.FromResult(1);
        }

        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime revokedAtUtc, CancellationToken cancellationToken = default)
        {
            RevokeAllCancellationTokens.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (RevokeAllException != null)
            {
                throw RevokeAllException;
            }

            RevokedAllUsers.Add(userId);
            foreach (var token in Tokens.Where(t => t.UserId == userId && t.RevokedAt == null))
            {
                token.Revoke(revokedAtUtc);
            }

            return Task.FromResult(1);
        }
    }

    private sealed class StubSavedAlertRepository : ISavedAlertRepository
    {
        public List<Guid> SoftDeletedUsers { get; } = [];
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SoftDeletedUsers.Add(userId);
            return Task.FromResult(1);
        }
        public Task<PagedResult<RideShare.Application.DTOs.Alert.SavedAlertModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Alert.SavedAlertModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(EAlertAdType targetAdType, Guid posterUserId, string originCity, string destinationCity, decimal price, int seatOrPersonCount, DateTime minStartAtUtc, DateTime maxStartAtUtc, ELuggageSize? luggageSize = null, bool? petsAllowed = null, bool? smokingAllowed = null, bool? flexiblePickup = null, IReadOnlyList<RideShare.Application.Helpers.RouteStopInfo>? stopLocations = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public SavedAlert Add(SavedAlert entity) => throw new NotSupportedException();
        public void Remove(SavedAlert entity) => throw new NotSupportedException();
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        public List<Guid> SoftDeletedUsers { get; } = [];
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SoftDeletedUsers.Add(userId);
            return Task.FromResult(1);
        }
        public Task<PagedResult<BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(Guid actingUserId, IReadOnlyCollection<Guid> candidateUserIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserBlock Add(UserBlock userBlock) => throw new NotSupportedException();
        public void Remove(UserBlock userBlock) => throw new NotSupportedException();
    }

    private sealed class StubNotificationPreferenceRepository : INotificationPreferenceRepository
    {
        public List<Guid> SoftDeletedUsers { get; } = [];
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SoftDeletedUsers.Add(userId);
            return Task.FromResult(1);
        }
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserNotificationPreference Add(UserNotificationPreference preference) => throw new NotSupportedException();
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serializedMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubTripShareRepository : ITripShareRepository
    {
        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<TripShare?>(null);
        public Task<RideShare.Application.DTOs.Transport.PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<RideShare.Application.DTOs.Transport.PublicTripShareModel?>(null);
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public TripShare Add(TripShare share) => share;
    }

    private sealed class StubUserDeviceRepository : IUserDeviceRepository
    {
        public List<Guid> SoftDeletedUsers { get; } = [];
        public List<(Guid UserId, Guid SessionFamilyId)> SoftDeletedSessionFamilies { get; } = [];
        public List<(Guid UserId, Guid CurrentSessionFamilyId)> SoftDeletedOtherSessionFamilies { get; } = [];
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SoftDeletedUsers.Add(userId);
            return Task.FromResult(1);
        }
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            SoftDeletedSessionFamilies.Add((userId, sessionFamilyId));
            return Task.FromResult(1);
        }
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            SoftDeletedOtherSessionFamilies.Add((userId, currentSessionFamilyId));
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

    private sealed class StubTransportNeedRepository : ITransportNeedRepository
    {
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportNeed>>([]);
        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportNeed>>([]);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public TransportNeed Add(TransportNeed transportNeed) => throw new NotSupportedException();
        public void Update(TransportNeed transportNeed) { }
        public void Remove(TransportNeed transportNeed) { }
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) { }
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public List<Guid> ClearedLiveLocationUsers { get; } = [];
        public Task<int> ClearLiveLocationForUserAsync(Guid userId, DateTime modifiedAtUtc, CancellationToken cancellationToken = default)
        {
            ClearedLiveLocationUsers.Add(userId);
            return Task.FromResult(1);
        }
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportOffer>>([]);
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<TransportOffer>>([]);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public TransportOffer Add(TransportOffer transportOffer) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) { }
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) { }
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }
    }

    private sealed class StubTransportRepository : ITransportRepository
    {
        public List<ActiveMatchCascadeInfo> ActiveMatches { get; } = [];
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
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(ActiveMatches.Count);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>(ActiveMatches);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlySet<Guid>>(transportIds.ToHashSet());
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ActiveMatchCascadeInfo>>([]);
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport transport) => throw new NotSupportedException();
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public List<Guid[]> LockCalls { get; } = [];
        public Action<IReadOnlyCollection<Guid>>? OnLockUsers { get; set; }

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PublicUserBasicInfo?>(null);

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LockCalls.Add(userIds.ToArray());
            OnLockUsers?.Invoke(userIds);
            return Task.CompletedTask;
        }
    }
}