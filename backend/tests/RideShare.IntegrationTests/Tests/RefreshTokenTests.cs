using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Domain.Identity;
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

    private WebApplicationFactory<Program> CreateIsolatedFactory(
        bool enableRateLimit = false,
        int permitLimit = 10,
        TimeProvider? timeProvider = null)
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

            if (timeProvider != null)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(timeProvider);
                });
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
    public async Task Refresh_DroppedResponseRetryWithinGraceWindow_ReturnsSuccessorAndPreservesSession()
    {
        var clock = new MutableTimeProvider();
        using var factory = CreateIsolatedFactory(timeProvider: clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_grace_ok_{Guid.NewGuid():N}@test.ee";

        var initial = await RegisterUserAsync(client, email, deviceName: "iPhone 15 Pro");

        // Attempt 1 succeeds on server, response assumed dropped on cellular network
        var firstResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = initial.RefreshToken
        });
        firstResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstRotated = (await firstResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Client retries with the same refresh token 10 seconds later (inside 30s grace window)
        clock.Advance(TimeSpan.FromSeconds(10));
        var retryResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = initial.RefreshToken
        });
        retryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var retryRotated = (await retryResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        retryRotated.RefreshToken.Should().Be(firstRotated.RefreshToken);

        // Authenticated requests and session listing remain intact
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", retryRotated.Token);
        var sessionsResp = await client.GetAsync("api/v1/Account/Sessions");
        sessionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sessions = (await sessionsResp.Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessions.Items.Should().ContainSingle(s => s.DeviceName == "iPhone 15 Pro" && s.IsCurrent);

        // Next scheduled refresh using the recovered successor token works normally
        client.DefaultRequestHeaders.Authorization = null;
        var nextResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = retryRotated.RefreshToken
        });
        nextResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var nextRotated = (await nextResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        nextRotated.RefreshToken.Should().NotBe(retryRotated.RefreshToken);
    }

    [Fact]
    public async Task Refresh_DelayedTokenReuseAfterGraceWindow_RevokesEntireFamilyWithoutAffectingOtherDevices()
    {
        var clock = new MutableTimeProvider();
        using var factory = CreateIsolatedFactory(timeProvider: clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_grace_expired_{Guid.NewGuid():N}@test.ee";

        var mobileSession = await RegisterUserAsync(client, email, deviceName: "Mobile App");
        var laptopSession = await LoginUserAsync(client, email, deviceName: "Laptop");

        // Mobile rotates t1 -> t2
        var r1 = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = mobileSession.RefreshToken
        });
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        var t2 = (await r1.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Delayed replay attack arrives 35 seconds later (outside 30s grace window)
        clock.Advance(TimeSpan.FromSeconds(35));
        var delayedReplay = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = mobileSession.RefreshToken
        });
        delayedReplay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Entire Mobile family (including unused successor t2) must now be revoked
        var t2AfterReuse = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = t2.RefreshToken
        });
        t2AfterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Laptop session remains unaffected
        var laptopRefresh = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = laptopSession.RefreshToken
        });
        laptopRefresh.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_ReplayWithinGraceWindowAfterSuccessorConsumed_RevokesEntireFamily()
    {
        var clock = new MutableTimeProvider();
        using var factory = CreateIsolatedFactory(timeProvider: clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_grace_consumed_{Guid.NewGuid():N}@test.ee";

        var t1 = await RegisterUserAsync(client, email, deviceName: "Mobile");

        // Rotate t1 -> t2
        var r1 = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest { RefreshToken = t1.RefreshToken });
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        var t2 = (await r1.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Legitimate client consumes t2 -> t3 two seconds later
        clock.Advance(TimeSpan.FromSeconds(2));
        var r2 = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest { RefreshToken = t2.RefreshToken });
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        var t3 = (await r2.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Attacker replays t1 4 seconds after initial rotation (inside 30s window, but t2 is already consumed)
        clock.Advance(TimeSpan.FromSeconds(2));
        var replay = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest { RefreshToken = t1.RefreshToken });
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Current head t3 is now revoked
        var headAfterReplay = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest { RefreshToken = t3.RefreshToken });
        headAfterReplay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_WithIdempotencyKey_ReplaysMatchingRetryAndRevokesOnMismatch()
    {
        var clock = new MutableTimeProvider();
        using var factory = CreateIsolatedFactory(timeProvider: clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_idem_key_{Guid.NewGuid():N}@test.ee";

        var initial = await RegisterUserAsync(client, email, deviceName: "Mobile");

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Refresh")
        {
            Content = JsonContent.Create(new RefreshTokenRequest { RefreshToken = initial.RefreshToken })
        };
        req1.Headers.Add(IdempotencyHeaders.Key, "mobile-refresh-1");
        var resp1 = await client.SendAsync(req1);
        resp1.StatusCode.Should().Be(HttpStatusCode.OK);
        var t2 = (await resp1.Content.ReadFromJsonAsync<JwtResponse>())!;

        clock.Advance(TimeSpan.FromSeconds(5));
        using var req2 = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Refresh")
        {
            Content = JsonContent.Create(new RefreshTokenRequest { RefreshToken = initial.RefreshToken })
        };
        req2.Headers.Add(IdempotencyHeaders.Key, "mobile-refresh-1");
        var resp2 = await client.SendAsync(req2);
        resp2.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resp2.Content.ReadFromJsonAsync<JwtResponse>())!.RefreshToken.Should().Be(t2.RefreshToken);

        // Replay with a different Idempotency-Key fails and revokes family
        using var req3 = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Refresh")
        {
            Content = JsonContent.Create(new RefreshTokenRequest { RefreshToken = initial.RefreshToken })
        };
        req3.Headers.Add(IdempotencyHeaders.Key, "attacker-key");
        var resp3 = await client.SendAsync(req3);
        resp3.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var t2AfterMismatch = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest { RefreshToken = t2.RefreshToken });
        t2AfterMismatch.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_ExplicitlyRevokedByLogout_IsRejectedImmediatelyInsideGraceWindow()
    {
        var clock = new MutableTimeProvider();
        using var factory = CreateIsolatedFactory(timeProvider: clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_logout_grace_{Guid.NewGuid():N}@test.ee";

        var initial = await RegisterUserAsync(client, email, deviceName: "Mobile");

        var logoutResp = await client.PostAsJsonAsync("api/v1/Account/Logout", new LogoutRequest
        {
            RefreshToken = initial.RefreshToken
        });
        logoutResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var refreshAfterLogout = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = initial.RefreshToken
        });
        refreshAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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
            db.Entry(stored).Property(t => t.ExpiresAt).CurrentValue = DateTime.UtcNow.AddMinutes(-5);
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
    public async Task Logout_WithBearerAndEmptyBody_WithOrWithoutContentType_RevokesCurrentSessionOnly()
    {
        using var factory = CreateIsolatedFactory();
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_logout_empty_{Guid.NewGuid():N}@test.ee";

        var session1 = await RegisterUserAsync(anonClient, email, deviceName: "Mobile 1");
        var session2 = await LoginUserAsync(anonClient, email, deviceName: "Mobile 2");
        var session3 = await LoginUserAsync(anonClient, email, deviceName: "Mobile 3");

        // Unauthenticated empty-body logout without Content-Type -> 401 ProblemDetails
        var unauthResp = await anonClient.PostAsync("api/v1/Account/Logout", content: null);
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unauthResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        // 1. Bearer logout with null content (no request body, no Content-Type)
        using var client1 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1.Token);
        using var noContentTypeReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Logout");
        var noBodyResp = await client1.SendAsync(noContentTypeReq);
        noBodyResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Session 1 is revoked, Session 2 and 3 remain active
        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session1.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Bearer logout with Content-Type: application/json and empty body
        using var client2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2.Token);
        using var emptyJsonContent = new StringContent(string.Empty, Encoding.UTF8, "application/json");
        var emptyJsonResp = await client2.PostAsync("api/v1/Account/Logout", emptyJsonContent);
        emptyJsonResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Session 2 is revoked
        (await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Session 3 remains active
        using var client3 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session3.Token);
        var sessionsResp = await client3.GetAsync("api/v1/Account/Sessions");
        sessionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var paged = await sessionsResp.Content.ReadFromJsonAsync<PagedResult<SessionModel>>();
        paged.Should().NotBeNull();
        paged!.Items.Should().ContainSingle(s => s.DeviceName == "Mobile 3" && s.IsCurrent);

        // 3. Invalid LogoutRequest body still returns 400 ValidationProblemDetails
        var invalidBodyResp = await client3.PostAsJsonAsync("api/v1/Account/Logout", new LogoutRequest
        {
            RefreshToken = new string('x', 513)
        });
        invalidBodyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidBodyResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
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

    [Fact]
    public async Task FailedLoginLockout_Returns423WithoutRevokingExistingSessionsOrDevices()
    {
        using var factory = CreateIsolatedFactory();
        using var authClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var attackerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"rt_lockout_{Guid.NewGuid():N}@test.ee";

        var firstSession = await RegisterUserAsync(authClient, email, deviceName: "Phone");
        var secondSession = await LoginUserAsync(authClient, email, deviceName: "Laptop");

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstSession.Token);
        var pushToken = $"fcm-token-{Guid.NewGuid():N}";
        var registerDeviceResp = await authClient.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = pushToken,
            DeviceName = "Phone"
        });
        registerDeviceResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var registeredDevice = await registerDeviceResp.Content.ReadFromJsonAsync<UserDeviceModel>();
        registeredDevice.Should().NotBeNull();

        // 4 failed login attempts -> 401 Unauthorized; 5th triggers Identity lockout -> 423 Locked (account_locked)
        for (var i = 0; i < 4; i++)
        {
            var failedResp = await attackerClient.PostAsJsonAsync("api/v1/Account/Login", new Login
            {
                Email = email,
                Password = "WrongPassword1!"
            });
            failedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var lockoutResp = await attackerClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "WrongPassword1!"
        });
        lockoutResp.StatusCode.Should().Be(HttpStatusCode.Locked);
        using (var lockoutDoc = JsonDocument.Parse(await lockoutResp.Content.ReadAsStringAsync()))
        {
            lockoutDoc.RootElement.GetProperty("code").GetString().Should().Be(ApiErrorCodes.AccountLocked);
        }

        // Subsequent attempt while locked also returns 423 Locked
        var lockedRetryResp = await attackerClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        lockedRetryResp.StatusCode.Should().Be(HttpStatusCode.Locked);

        // Active JWT access is still blocked during the lockout window via TokenSessionValidator
        (await authClient.GetAsync("api/v1/Devices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Pre-existing RefreshToken and UserDevice records must NOT have been revoked or soft-deleted
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = (await userManager.FindByEmailAsync(email))!;
            (await userManager.IsLockedOutAsync(user)).Should().BeTrue();

            var activeTokens = await db.RefreshTokens
                .Where(t => t.UserId == user.Id && !t.IsDeleted && t.RevokedAt == null)
                .ToListAsync();
            activeTokens.Should().HaveCount(2);

            var activeDevices = await db.UserDevices
                .Where(d => d.UserId == user.Id && !d.IsDeleted)
                .ToListAsync();
            activeDevices.Should().ContainSingle(d => d.PushToken == pushToken);

            // Simulate lockout window expiring
            (await userManager.SetLockoutEndDateAsync(user, null)).Succeeded.Should().BeTrue();
        }

        // After lockout expires, existing refresh tokens and registered push devices still work
        var refreshResp = await attackerClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = secondSession.RefreshToken
        });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedJwt = (await refreshResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshedJwt.Token);
        var devicesAfterResp = await authClient.GetAsync("api/v1/Devices");
        devicesAfterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var devicesAfter = await devicesAfterResp.Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        devicesAfter!.Items.Should().ContainSingle(d => d.Id == registeredDevice!.Id);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}