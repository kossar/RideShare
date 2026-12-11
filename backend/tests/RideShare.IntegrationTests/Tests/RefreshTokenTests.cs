using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RefreshTokenTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public RefreshTokenTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> CreateIsolatedFactory(bool enableRateLimit = false, int permitLimit = 10)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"rt_{Guid.NewGuid():N}");
            if (enableRateLimit)
            {
                builder.UseSetting("RateLimiting:Enabled", "true");
                builder.UseSetting("RateLimiting:AuthPermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
            }
        });
    }

    private static async Task<JwtResponse> RegisterUserAsync(
        HttpClient client,
        string email,
        string password = "Password1!",
        string? deviceName = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = password,
            PasswordConfirmation = password,
            FirstName = "Test",
            LastName = "User",
            DeviceName = deviceName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        jwt.Should().NotBeNull();
        return jwt!;
    }

    private static async Task<JwtResponse> LoginUserAsync(
        HttpClient client,
        string email,
        string password = "Password1!",
        string? deviceName = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = password,
            DeviceName = deviceName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        jwt.Should().NotBeNull();
        return jwt!;
    }

    private static string Sha256Hex(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    [Fact]
    public async Task RegisterAndLogin_IssueShortLivedJwtAndHashedRefreshToken()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_issue_{Guid.NewGuid():N}@test.ee";

        var reg = await RegisterUserAsync(client, email, deviceName: "Pixel 9");
        reg.Token.Should().NotBeNullOrWhiteSpace();
        reg.RefreshToken.Should().NotBeNullOrWhiteSpace();

        var parsedJwt = new JwtSecurityTokenHandler().ReadJwtToken(reg.Token);
        parsedJwt.ValidTo.Should().BeCloseTo(DateTime.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(2));
        parsedJwt.Claims.Should().Contain(c => c.Type == "session_id");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var expectedHash = Sha256Hex(reg.RefreshToken);
        var stored = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == expectedHash);
        stored.Should().NotBeNull();
        stored!.DeviceName.Should().Be("Pixel 9");
        stored.TokenHash.Should().NotBe(reg.RefreshToken);
        stored.RevokedAt.Should().BeNull();
        stored.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(90), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Refresh_ValidToken_RotatesTokenAndReplacesPreviousHash()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_rotate_{Guid.NewGuid():N}@test.ee";

        var initial = await RegisterUserAsync(client, email, deviceName: "Web Chrome");

        var refreshResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = initial.RefreshToken
        });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = await refreshResp.Content.ReadFromJsonAsync<JwtResponse>();
        rotated.Should().NotBeNull();
        rotated!.RefreshToken.Should().NotBeNullOrWhiteSpace();
        rotated.RefreshToken.Should().NotBe(initial.RefreshToken);
        rotated.Token.Should().NotBeNullOrWhiteSpace();

        // New access token works on authenticated endpoints
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.Token);
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Previous token is marked revoked with ReplacedByTokenHash pointing to new token hash
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var oldEntity = await db.RefreshTokens.AsNoTracking()
            .SingleAsync(t => t.TokenHash == Sha256Hex(initial.RefreshToken));
        var newEntity = await db.RefreshTokens.AsNoTracking()
            .SingleAsync(t => t.TokenHash == Sha256Hex(rotated.RefreshToken));

        oldEntity.RevokedAt.Should().NotBeNull();
        oldEntity.ReplacedByTokenHash.Should().Be(newEntity.TokenHash);
        oldEntity.FamilyId.Should().Be(newEntity.FamilyId);
        newEntity.RevokedAt.Should().BeNull();
        newEntity.DeviceName.Should().Be("Web Chrome");
    }

    [Fact]
    public async Task Refresh_ReusingRevokedToken_RevokesEntireFamilyWithoutAffectingOtherDevices()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_reuse_{Guid.NewGuid():N}@test.ee";

        var device1Initial = await RegisterUserAsync(client, email, deviceName: "Laptop");
        var device2Session = await LoginUserAsync(client, email, deviceName: "Phone");

        // Rotate Device 1 twice: t1 -> t2 -> t3
        var r1 = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = device1Initial.RefreshToken
        });
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        var device1Second = (await r1.Content.ReadFromJsonAsync<JwtResponse>())!;

        var r2 = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = device1Second.RefreshToken
        });
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        var device1Third = (await r2.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Attacker (or stale client) replays revoked t1 -> 401 and entire Device 1 family is revoked
        var replayResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = device1Initial.RefreshToken
        });
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Current head of Device 1 family (t3) must now also be rejected!
        var headAfterReuseResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = device1Third.RefreshToken
        });
        headAfterReuseResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Device 2's separate session family remains completely unaffected
        var device2RefreshResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = device2Session.RefreshToken
        });
        device2RefreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_InvalidEmptyOrExpiredToken_ReturnsExpectedErrors()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_invalid_{Guid.NewGuid():N}@test.ee";

        var reg = await RegisterUserAsync(client, email);

        // Empty token -> 400 validation error
        var emptyResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = ""
        });
        emptyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unknown token -> 401
        var unknownResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = "nonexistent-opaque-refresh-token"
        });
        unknownResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Force-expire stored token -> 401
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stored = await db.RefreshTokens.SingleAsync(t => t.TokenHash == Sha256Hex(reg.RefreshToken));
            stored.ExpiresAt = DateTime.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        var expiredResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = reg.RefreshToken
        });
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_RevokesSessionFamilyAndRejectsFutureRefresh()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_logout_{Guid.NewGuid():N}@test.ee";

        var session1 = await RegisterUserAsync(client, email, deviceName: "Browser 1");
        var session2 = await LoginUserAsync(client, email, deviceName: "Browser 2");

        var logoutResp = await client.PostAsJsonAsync("api/v1/Account/Logout", new LogoutRequest
        {
            RefreshToken = session1.RefreshToken
        });
        logoutResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Session 1 refresh token is revoked
        var refresh1Resp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session1.RefreshToken
        });
        refresh1Resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Session 2 remains active and visible in Sessions
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2.Token);
        var sessionsResp = await client.GetAsync("api/v1/Account/Sessions");
        sessionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var paged = await sessionsResp.Content.ReadFromJsonAsync<PagedResult<SessionModel>>();
        paged.Should().NotBeNull();
        paged!.Items.Should().ContainSingle(s => s.DeviceName == "Browser 2" && s.IsCurrent);
    }

    [Fact]
    public async Task Sessions_ListRevokeSingleRevokeOthersAndEnforceOwnership()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var userAEmail = $"rt_usera_{Guid.NewGuid():N}@test.ee";
        var userBEmail = $"rt_userb_{Guid.NewGuid():N}@test.ee";

        var laptop = await RegisterUserAsync(client, userAEmail, deviceName: "Laptop");
        var phone = await LoginUserAsync(client, userAEmail, deviceName: "Phone");
        var tablet = await LoginUserAsync(client, userAEmail, deviceName: "Tablet");
        var userB = await RegisterUserAsync(client, userBEmail, deviceName: "UserB Phone");

        // User A lists sessions from Laptop
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", laptop.Token);
        var listResp = await client.GetAsync("api/v1/Account/Sessions");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sessions = (await listResp.Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!.Items;
        sessions.Should().HaveCount(3);
        sessions.Should().ContainSingle(s => s.DeviceName == "Laptop" && s.IsCurrent);
        var phoneSession = sessions.Single(s => s.DeviceName == "Phone");
        var tabletSession = sessions.Single(s => s.DeviceName == "Tablet");
        phoneSession.IsCurrent.Should().BeFalse();
        tabletSession.IsCurrent.Should().BeFalse();

        // User B cannot revoke User A's session (IDOR protection -> 404)
        using var userBClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        userBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userB.Token);
        var idorResp = await userBClient.DeleteAsync($"api/v1/Account/Sessions/{phoneSession.Id}");
        idorResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // User A revokes Phone session
        var revokePhoneResp = await client.DeleteAsync($"api/v1/Account/Sessions/{phoneSession.Id}");
        revokePhoneResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Phone refresh token is rejected
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = phone.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // User A logs out other devices (Tablet revoked, Laptop kept)
        var logoutOthersResp = await client.DeleteAsync("api/v1/Account/Sessions");
        logoutOthersResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = tablet.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = laptop.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePasswordAndDeleteProfile_RevokePriorRefreshTokens()
    {
        using var factory = CreateIsolatedFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_chgpwd_{Guid.NewGuid():N}@test.ee";

        var firstSession = await RegisterUserAsync(client, email, deviceName: "Device 1");
        var secondSession = await LoginUserAsync(client, email, deviceName: "Device 2");

        // Change password from Device 1 -> revokes old refresh tokens, returns new working refresh token
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstSession.Token);
        var changeResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        changeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedAuth = (await changeResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        updatedAuth.RefreshToken.Should().NotBeNullOrWhiteSpace();

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = firstSession.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = secondSession.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // New refresh token works
        var refreshNewResp = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = updatedAuth.RefreshToken
        });
        refreshNewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedAfterPwd = (await refreshNewResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Delete profile -> revokes all refresh tokens
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotatedAfterPwd.Token);
        (await client.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = rotatedAfterPwd.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ExceedingRateLimit_Returns429()
    {
        using var factory = CreateIsolatedFactory(enableRateLimit: true, permitLimit: 2);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var payload = new RefreshTokenRequest { RefreshToken = "invalid-token" };
        (await client.PostAsJsonAsync("api/v1/Account/Refresh", payload)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("api/v1/Account/Refresh", payload)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("api/v1/Account/Refresh", payload)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }
}