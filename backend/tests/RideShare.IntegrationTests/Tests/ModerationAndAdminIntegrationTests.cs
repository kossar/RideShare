using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ModerationAndAdminIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ModerationAndAdminIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<JwtResponse> RegisterJwtAsync(
        HttpClient client,
        string email,
        string firstName,
        string lastName,
        string? deviceName = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            DeviceName = deviceName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
    }

    private async Task<string> RegisterAsync(
        HttpClient client,
        string email,
        string firstName,
        string lastName) =>
        (await RegisterJwtAsync(client, email, firstName, lastName)).Token;

    private async Task<string> CreateAdminAndLoginAsync(HttpClient client, string email)
    {
        await RegisterAsync(client, email, "Admin", "Moderator");

        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByEmailAsync(email);
            user.Should().NotBeNull();
            await userManager.AddToRoleAsync(user!, "Admin");
        }

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task AdminEndpoints_BlockNonAdminsWith403_AndUnauthenticatedWith401()
    {
        using var anon = CreateClient();
        using var regularUser = CreateClient();

        var userToken = await RegisterAsync(regularUser, $"nonadmin-{Guid.NewGuid():N}@rideshare.ee", "Regular", "User");
        regularUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userToken);

        var randomId = Guid.NewGuid();

        // Unauthenticated -> 401
        (await anon.GetAsync("api/v1/Admin/reports")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.GetAsync("api/v1/Admin/users")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest { TargetUserId = randomId, Category = "SpamScam", Reason = "Spam" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Non-admin -> 403 Forbidden on ALL /api/v1/Admin/* endpoints
        (await regularUser.GetAsync("api/v1/Admin/reports")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regularUser.PostAsJsonAsync($"api/v1/Admin/reports/{randomId}/resolve", new ResolveReportRequest { Status = "Resolved" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regularUser.DeleteAsync($"api/v1/Admin/ads/need/{randomId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regularUser.GetAsync("api/v1/Admin/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regularUser.PostAsync($"api/v1/Admin/users/{randomId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await regularUser.PostAsync($"api/v1/Admin/users/{randomId}/unlock", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ReportingAndModeration_FullLifecycle_HidesListingsAndSuspendsUsers()
    {
        using var adminClient = CreateClient();
        using var reporterClient = CreateClient();
        using var abusiveClient = CreateClient();

        var adminEmail = $"admin-{Guid.NewGuid():N}@rideshare.ee";
        var abusiveEmail = $"abusive-{Guid.NewGuid():N}@rideshare.ee";

        var adminToken = await CreateAdminAndLoginAsync(adminClient, adminEmail);
        var reporterToken = await RegisterAsync(reporterClient, $"rep-{Guid.NewGuid():N}@rideshare.ee", "Kertu", "Kask");
        var abusiveToken = await RegisterAsync(abusiveClient, abusiveEmail, "Kurja", "Kasutaja");

        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        reporterClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reporterToken);
        abusiveClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", abusiveToken);

        // Abusive user creates a ride need listing
        var needResp = await abusiveClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 5m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var abusiveNeed = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Cannot report own listing (400)
        (await abusiveClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetAdId = abusiveNeed!.Id,
            TargetAdType = "Need",
            Category = "Other",
            Reason = "Self report"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Nonexistent user-only report returns 404 (no 500 FK violation)
        (await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetUserId = Guid.NewGuid(),
            Category = "Harassment",
            Reason = "Unknown user"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Missing or invalid Category returns 400
        (await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetUserId = abusiveNeed.UserId,
            Category = "InvalidCat",
            Reason = "Bad category"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Reporter reports the abusive listing (even if a spoofed TargetUserId is passed, server resolves actual owner)
        var reportResp = await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetAdId = abusiveNeed.Id,
            TargetAdType = "Need",
            TargetUserId = Guid.NewGuid(),
            Category = "SpamScam",
            Reason = "Inappropriate listing content"
        });
        reportResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var report = await reportResp.Content.ReadFromJsonAsync<ReportModel>();
        report!.Status.Should().Be("Open");
        report.Category.Should().Be("SpamScam");
        report.TargetUserId.Should().Be(abusiveNeed.UserId);

        // User-only report (without TargetAdId) with Harassment category
        var userReportResp = await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetUserId = abusiveNeed.UserId,
            Category = "Harassment",
            Reason = "Abusive messages in ride chat"
        });
        userReportResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var userReport = await userReportResp.Content.ReadFromJsonAsync<ReportModel>();
        userReport!.Category.Should().Be("Harassment");
        userReport.TargetAdId.Should().BeNull();
        userReport.TargetUserId.Should().Be(abusiveNeed.UserId);

        // Admin lists open reports and can filter by category
        var openReports = await (await adminClient.GetAsync("api/v1/Admin/reports?status=Open"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        openReports!.Items.Should().Contain(r => r.Id == report.Id);
        openReports.Items.Should().Contain(r => r.Id == userReport.Id);

        var harassmentReports = await (await adminClient.GetAsync("api/v1/Admin/reports?status=Open&category=Harassment"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        harassmentReports!.Items.Should().Contain(r => r.Id == userReport.Id);
        harassmentReports.Items.Should().NotContain(r => r.Id == report.Id);

        (await adminClient.GetAsync("api/v1/Admin/reports?category=NotARealCategory"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Admin hides (soft-deletes) the abusive listing -> 204, listing now returns 404
        (await adminClient.DeleteAsync($"api/v1/Admin/ads/need/{abusiveNeed.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        (await reporterClient.GetAsync($"api/v1/TransportNeeds/{abusiveNeed.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        // Admin resolves the report -> 200
        var resolveResp = await adminClient.PostAsJsonAsync($"api/v1/Admin/reports/{report.Id}/resolve", new ResolveReportRequest
        {
            Status = "Resolved",
            ResolutionNote = "Listing removed and user locked."
        });
        resolveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var resolved = await resolveResp.Content.ReadFromJsonAsync<ReportModel>();
        resolved!.Status.Should().Be("Resolved");
        resolved.ResolvedAt.Should().NotBeNull();

        // Re-resolving or dismissing an already resolved report returns 409 Conflict
        (await adminClient.PostAsJsonAsync($"api/v1/Admin/reports/{report.Id}/resolve", new ResolveReportRequest
        {
            Status = "Dismissed",
            ResolutionNote = "Attempt to flip resolved report"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Admin lists users and locks the abusive account
        var users = await (await adminClient.GetAsync($"api/v1/Admin/users?search={Uri.EscapeDataString(abusiveEmail)}"))
            .Content.ReadFromJsonAsync<PagedResult<AdminUserModel>>();
        users!.Items.Should().ContainSingle(u => u.Id == abusiveNeed.UserId && !u.IsLockedOut);

        var lockResp = await adminClient.PostAsync($"api/v1/Admin/users/{abusiveNeed.UserId}/lock", null);
        lockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lockResp.Content.ReadFromJsonAsync<AdminUserModel>())!.IsLockedOut.Should().BeTrue();

        // Locked user CANNOT log in (423 Locked)
        using var loginClient = CreateClient();
        (await loginClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = abusiveEmail,
            Password = "Password1!"
        })).StatusCode.Should().Be(HttpStatusCode.Locked);

        // Locked user CANNOT create a new listing even with their previously issued JWT (401 Unauthorized)
        (await abusiveClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            PersonCount = 1,
            Price = 5m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Admin unlocks user -> user can log in again (200 OK)
        var unlockResp = await adminClient.PostAsync($"api/v1/Admin/users/{abusiveNeed.UserId}/unlock", null);
        unlockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await unlockResp.Content.ReadFromJsonAsync<AdminUserModel>())!.IsLockedOut.Should().BeFalse();

        (await loginClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = abusiveEmail,
            Password = "Password1!"
        })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LockUser_RevokesAllActiveRefreshTokens_AndPreLockTokensStayUnauthorizedAfterUnlock()
    {
        using var adminClient = CreateClient();
        using var targetClient = CreateClient();
        using var otherClient = CreateClient();

        var adminEmail = $"admin-rt-{Guid.NewGuid():N}@rideshare.ee";
        var targetEmail = $"target-rt-{Guid.NewGuid():N}@rideshare.ee";
        var otherEmail = $"other-rt-{Guid.NewGuid():N}@rideshare.ee";

        var adminToken = await CreateAdminAndLoginAsync(adminClient, adminEmail);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var session1 = await RegisterJwtAsync(targetClient, targetEmail, "Mobile", "User", deviceName: "iOS App");
        var session2Resp = await targetClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = targetEmail,
            Password = "Password1!",
            DeviceName = "Android App"
        });
        session2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2 = (await session2Resp.Content.ReadFromJsonAsync<JwtResponse>())!;

        var otherSession = await RegisterJwtAsync(otherClient, otherEmail, "Other", "User", deviceName: "Web Browser");

        Guid targetUserId;
        Guid otherUserId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var targetUser = await userManager.FindByEmailAsync(targetEmail);
            var otherUser = await userManager.FindByEmailAsync(otherEmail);
            targetUser.Should().NotBeNull();
            otherUser.Should().NotBeNull();
            targetUserId = targetUser!.Id;
            otherUserId = otherUser!.Id;
        }

        // Verify session1 refreshes cleanly before lock, leaving rotatedSession1 and untouched session2 active
        var preLockRefreshResp = await targetClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session1.RefreshToken
        });
        preLockRefreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedSession1 = (await preLockRefreshResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Admin locks the user
        var lockResp = await adminClient.PostAsync($"api/v1/Admin/users/{targetUserId}/lock", null);
        lockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lockResp.Content.ReadFromJsonAsync<AdminUserModel>())!.IsLockedOut.Should().BeTrue();

        // All refresh tokens for the locked user must be revoked; other user's token remains active
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var targetTokens = await db.RefreshTokens.AsNoTracking()
                .Where(t => t.UserId == targetUserId)
                .ToListAsync();
            targetTokens.Should().NotBeEmpty();
            targetTokens.Should().OnlyContain(t => t.RevokedAt != null);

            var otherTokens = await db.RefreshTokens.AsNoTracking()
                .Where(t => t.UserId == otherUserId)
                .ToListAsync();
            otherTokens.Should().ContainSingle(t => t.RevokedAt == null);
        }

        // Refreshing with rotatedSession1 while locked returns 401 (leave session2 untouched while locked)
        (await targetClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = rotatedSession1.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Admin unlocks the user
        var unlockResp = await adminClient.PostAsync($"api/v1/Admin/users/{targetUserId}/unlock", null);
        unlockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await unlockResp.Content.ReadFromJsonAsync<AdminUserModel>())!.IsLockedOut.Should().BeFalse();

        // Even after unlock, BOTH pre-lock refresh tokens (including untouched session2) continue returning 401
        (await targetClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await targetClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = rotatedSession1.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Unrelated user's refresh token remains unaffected
        (await otherClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = otherSession.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unlocked user can still sign in fresh and obtain a new working refresh token
        var postUnlockLoginResp = await targetClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = targetEmail,
            Password = "Password1!"
        });
        postUnlockLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var postUnlockJwt = (await postUnlockLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        (await targetClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = postUnlockJwt.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LockUser_WhenIdentityLockFails_DoesNotRevokeRefreshTokens()
    {
        using var actingAdminClient = CreateClient();
        using var targetAdminClient = CreateClient();

        var actingAdminEmail = $"acting-admin-{Guid.NewGuid():N}@rideshare.ee";
        var targetAdminEmail = $"target-admin-{Guid.NewGuid():N}@rideshare.ee";

        var actingAdminToken = await CreateAdminAndLoginAsync(actingAdminClient, actingAdminEmail);
        actingAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", actingAdminToken);

        await CreateAdminAndLoginAsync(targetAdminClient, targetAdminEmail);
        var targetLoginResp = await targetAdminClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = targetAdminEmail,
            Password = "Password1!"
        });
        targetLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var targetAdminJwt = (await targetLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        Guid targetAdminId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var targetAdmin = await userManager.FindByEmailAsync(targetAdminEmail);
            targetAdmin.Should().NotBeNull();
            targetAdminId = targetAdmin!.Id;
        }

        // Locking another Admin fails with 400 BadRequest
        (await actingAdminClient.PostAsync($"api/v1/Admin/users/{targetAdminId}/lock", null))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Self-lock fails with 400 BadRequest
        Guid actingAdminId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            actingAdminId = (await userManager.FindByEmailAsync(actingAdminEmail))!.Id;
        }
        (await actingAdminClient.PostAsync($"api/v1/Admin/users/{actingAdminId}/lock", null))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unlocking unknown user fails with 404 NotFound
        (await actingAdminClient.PostAsync($"api/v1/Admin/users/{Guid.NewGuid()}/unlock", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Target admin's refresh token must remain unrevoked and usable
        (await targetAdminClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = targetAdminJwt.RefreshToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTime utcNow) =>
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }

    private (WebApplicationFactory<Program> Factory, MutableTimeProvider TimeProvider) CreateTimeControlledFactory()
    {
        var timeProvider = new MutableTimeProvider();
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"mod_tripshare_{Guid.NewGuid():N}");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
            });
        });
        return (factory, timeProvider);
    }

    private static async Task<string> RegisterOnFactoryAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task<string> CreateAdminOnFactoryAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email)
    {
        await RegisterOnFactoryAsync(factory, client, email, "Admin", "Moderator");

        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByEmailAsync(email);
            user.Should().NotBeNull();
            await userManager.AddToRoleAsync(user!, "Admin");
        }

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task<(TransportOfferModel Offer, TransportMatchModel Match)> CreateAcceptedOfferMatchAsync(
        HttpClient driverClient,
        HttpClient passengerClient,
        DateTime startAtUtc,
        string vehiclePlate)
    {
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.437, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.378, Longitude = 26.729 },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Color = "Blue", Number = vehiclePlate },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAtUtc
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var reqResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var acceptResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/accept", new { });
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        return (offer, match);
    }

    [Fact]
    public async Task LockUser_ImmediatelyRevokesActiveTripShares_ClearsLiveLocationInGraceWindow_AndReturns404()
    {
        var (factory, timeProvider) = CreateTimeControlledFactory();
        using var _ = factory;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherDriverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherPassengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var adminToken = await CreateAdminOnFactoryAsync(factory, adminClient, $"admin-ts-{Guid.NewGuid():N}@rideshare.ee");
        var driverEmail = $"driver-ts-{Guid.NewGuid():N}@rideshare.ee";
        var driverToken = await RegisterOnFactoryAsync(factory, driverClient, driverEmail, "Jaan", "Tamm");
        var passengerToken = await RegisterOnFactoryAsync(factory, passengerClient, $"pass-ts-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var otherDriverToken = await RegisterOnFactoryAsync(factory, otherDriverClient, $"odrv-ts-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Mets");
        var otherPassengerToken = await RegisterOnFactoryAsync(factory, otherPassengerClient, $"opas-ts-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");

        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        otherDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherDriverToken);
        otherPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherPassengerToken);

        Guid driverId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            driverId = (await userManager.FindByEmailAsync(driverEmail))!.Id;
        }

        var baseNow = timeProvider.GetUtcNow().UtcDateTime;
        var inProgressStartAt = baseNow.AddHours(2);
        var futureStartAt = baseNow.AddDays(2);

        // 1. Accepted ride that will enter the post-departure grace window
        var (inProgressOffer, inProgressMatch) = await CreateAcceptedOfferMatchAsync(driverClient, passengerClient, inProgressStartAt, "111LCK");
        // 2. Future accepted ride
        var (_, futureMatch) = await CreateAcceptedOfferMatchAsync(driverClient, passengerClient, futureStartAt, "222LCK");
        // 3. Unrelated driver's accepted ride (must remain untouched)
        var (otherOffer, otherMatch) = await CreateAcceptedOfferMatchAsync(otherDriverClient, otherPassengerClient, inProgressStartAt, "999OTH");

        // Create TripShare links: driver-created & passenger-created on in-progress match, passenger-created on future match, and unrelated match
        var driverShareResp = await driverClient.PostAsync($"api/v1/Transports/{inProgressMatch.Id}/share-link", null);
        driverShareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var driverShare = (await driverShareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        var passengerShareResp = await passengerClient.PostAsync($"api/v1/Transports/{inProgressMatch.Id}/share-link", null);
        passengerShareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var passengerShare = (await passengerShareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        var futureShareResp = await passengerClient.PostAsync($"api/v1/Transports/{futureMatch.Id}/share-link", null);
        futureShareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var futureShare = (await futureShareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        var otherShareResp = await otherPassengerClient.PostAsync($"api/v1/Transports/{otherMatch.Id}/share-link", null);
        otherShareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var otherShare = (await otherShareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        // Advance clock into the post-departure grace window (StartAt + 30 min -> StartAt < now, so CancelActiveMatchesAndFutureAdsForUserAsync skips it)
        timeProvider.SetUtcNow(inProgressStartAt.AddMinutes(30));

        // Publish live GPS coordinates for both the target driver and unrelated driver
        (await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{inProgressOffer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.10,
            Longitude = 25.10,
            Heading = 120
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await otherDriverClient.PostAsJsonAsync($"api/v1/TransportOffers/{otherOffer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 58.90,
            Longitude = 25.90,
            Heading = 90
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Pre-lock: all public TripShare links return 200 OK with live location on the in-progress rides
        var prePassengerPublic = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{passengerShare.Token}");
        prePassengerPublic.Should().NotBeNull();
        prePassengerPublic!.LiveLocation.Should().NotBeNull();

        (await anonClient.GetAsync($"api/v1/TripShares/{driverShare.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonClient.GetAsync($"api/v1/TripShares/{futureShare.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Admin locks the driver
        var lockResp = await adminClient.PostAsync($"api/v1/Admin/users/{driverId}/lock", null);
        lockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lockResp.Content.ReadFromJsonAsync<AdminUserModel>())!.IsLockedOut.Should().BeTrue();

        // Post-lock: all TripShares tied to the locked driver immediately return 404 NotFound
        (await anonClient.GetAsync($"api/v1/TripShares/{driverShare.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonClient.GetAsync($"api/v1/TripShares/{passengerShare.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anonClient.GetAsync($"api/v1/TripShares/{futureShare.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Database verification: all 3 TripShares are immediately revoked (RevokedAtUtc set) and in-progress offer live location is cleared
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var targetTokens = new[] { driverShare.Token, passengerShare.Token, futureShare.Token };
            var revokedShares = await db.TripShares.AsNoTracking()
                .Where(s => targetTokens.Contains(s.Token))
                .ToListAsync();
            revokedShares.Should().HaveCount(3);
            revokedShares.Should().OnlyContain(s => s.RevokedAtUtc != null);

            var offerEntity = await db.TransportOffer.AsNoTracking()
                .SingleAsync(o => o.Id == inProgressOffer.Id);
            offerEntity.LiveLatitude.Should().BeNull();
            offerEntity.LiveLongitude.Should().BeNull();
            offerEntity.LiveHeading.Should().BeNull();
            offerEntity.LiveLocationUpdatedAtUtc.Should().BeNull();
            offerEntity.LiveLocationExpiresAtUtc.Should().BeNull();

            // Unrelated share & live location remain intact
            var otherShareEntity = await db.TripShares.AsNoTracking()
                .SingleAsync(s => s.Token == otherShare.Token);
            otherShareEntity.RevokedAtUtc.Should().BeNull();

            var otherOfferEntity = await db.TransportOffer.AsNoTracking()
                .SingleAsync(o => o.Id == otherOffer.Id);
            otherOfferEntity.LiveLatitude.Should().BeApproximately(58.90, 0.0001);
        }

        // Unrelated public TripShare continues returning 200 OK with live location
        var otherPublic = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{otherShare.Token}");
        otherPublic.Should().NotBeNull();
        otherPublic!.LiveLocation.Should().NotBeNull();
    }

    [Fact]
    public async Task GetPublicTripShare_ExcludesLockedOrDeletedDriverOrCreator_EvenWhenShareIsUnrevoked()
    {
        var (factory, timeProvider) = CreateTimeControlledFactory();
        using var _ = factory;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"drv-pub-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"pas-pub-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterOnFactoryAsync(factory, driverClient, driverEmail, "Driver", "One");
        var passengerToken = await RegisterOnFactoryAsync(factory, passengerClient, passengerEmail, "Passenger", "One");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var startAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(4);
        var (_, match) = await CreateAcceptedOfferMatchAsync(driverClient, passengerClient, startAt, "333PUB");

        var shareResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
        shareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var share = (await shareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 1. Driver locked directly in Identity while TripShare remains unrevoked -> 404
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var driver = (await userManager.FindByEmailAsync(driverEmail))!;
            await userManager.SetLockoutEnabledAsync(driver, true);
            await userManager.SetLockoutEndDateAsync(driver, timeProvider.GetUtcNow().AddYears(1));
        }

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Expired lockout on driver -> 200 OK again
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var driver = (await userManager.FindByEmailAsync(driverEmail))!;
            await userManager.SetLockoutEndDateAsync(driver, timeProvider.GetUtcNow().AddMinutes(-1));
        }

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Share creator (passenger) locked directly while TripShare remains unrevoked -> 404
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var passenger = (await userManager.FindByEmailAsync(passengerEmail))!;
            await userManager.SetLockoutEnabledAsync(passenger, true);
            await userManager.SetLockoutEndDateAsync(passenger, timeProvider.GetUtcNow().AddYears(1));
        }

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Clear creator lockout -> 200 OK again
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var passenger = (await userManager.FindByEmailAsync(passengerEmail))!;
            await userManager.SetLockoutEndDateAsync(passenger, null);
        }

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Share creator (passenger) soft-deleted while TripShare remains unrevoked -> 404
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var passenger = await db.Users.SingleAsync(u => u.Email == passengerEmail);
            passenger.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        (await anonClient.GetAsync($"api/v1/TripShares/{share.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HideAd_NonAdCounterRecords_ReturnsNotFoundWithoutModifyingRecordsOrMatches()
    {
        var (factory, timeProvider) = CreateTimeControlledFactory();
        using var _ = factory;

        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var adminToken = await CreateAdminOnFactoryAsync(factory, adminClient, $"admin-nonad-{Guid.NewGuid():N}@rideshare.ee");
        var driverToken = await RegisterOnFactoryAsync(factory, driverClient, $"drv-nonad-{Guid.NewGuid():N}@rideshare.ee", "Driver", "NonAd");
        var passengerToken = await RegisterOnFactoryAsync(factory, passengerClient, $"pas-nonad-{Guid.NewGuid():N}@rideshare.ee", "Passenger", "NonAd");

        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var startAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(4);

        // 1. Booking a driver's offer ad creates a non-ad TransportNeed counter-record (IsAd == false).
        var (_, offerBookedMatch) = await CreateAcceptedOfferMatchAsync(driverClient, passengerClient, startAt, "558OFF");

        // 2. Offering a ride for a passenger's need ad creates a non-ad TransportOffer counter-record (IsAd == false).
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2", Latitude = 59.437, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2", Latitude = 58.3859, Longitude = 24.4971 },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = startAt.AddDays(1)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needAd = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var offerForNeedResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needAd.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Color = "Silver", Number = "558NED" },
                AvailableSeatCount = 2,
                Price = 10m
            });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needBookedMatch = (await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passengerClient.PostAsync($"api/v1/Transports/{needBookedMatch.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Advance time past both departures and mark both matches as Completed to represent historical rides.
        timeProvider.SetUtcNow(startAt.AddDays(1).AddHours(6));
        (await driverClient.PostAsync($"api/v1/Transports/{offerBookedMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await driverClient.PostAsync($"api/v1/Transports/{needBookedMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Admin attempts to hide the non-ad TransportNeed counter-record -> 404 NotFound.
        var hideNeedCounterResp = await adminClient.DeleteAsync($"api/v1/Admin/ads/need/{offerBookedMatch.TransportNeedId}");
        hideNeedCounterResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Admin attempts to hide the non-ad TransportOffer counter-record -> 404 NotFound.
        var hideOfferCounterResp = await adminClient.DeleteAsync($"api/v1/Admin/ads/offer/{needBookedMatch.TransportOfferId}");
        hideOfferCounterResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Verify counter-records and related historical matches remain intact and unmodified.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var nonAdNeed = await db.TransportNeed.IgnoreQueryFilters()
                .SingleAsync(tn => tn.Id == offerBookedMatch.TransportNeedId);
            nonAdNeed.IsAd.Should().BeFalse();
            nonAdNeed.IsDeleted.Should().BeFalse();

            var nonAdOffer = await db.TransportOffer.IgnoreQueryFilters()
                .SingleAsync(to => to.Id == needBookedMatch.TransportOfferId);
            nonAdOffer.IsAd.Should().BeFalse();
            nonAdOffer.IsDeleted.Should().BeFalse();

            var match1 = await db.Transports.IgnoreQueryFilters()
                .SingleAsync(t => t.Id == offerBookedMatch.Id);
            match1.IsDeleted.Should().BeFalse();
            match1.Status.Should().Be(ETransportStatus.Completed);

            var match2 = await db.Transports.IgnoreQueryFilters()
                .SingleAsync(t => t.Id == needBookedMatch.Id);
            match2.IsDeleted.Should().BeFalse();
            match2.Status.Should().Be(ETransportStatus.Completed);
        }

        // Historical matches remain retrievable via participant match queries.
        var match1Resp = await passengerClient.GetAsync($"api/v1/Transports/{offerBookedMatch.Id}");
        match1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await match1Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!.Status.Should().Be("Completed");

        var match2Resp = await passengerClient.GetAsync($"api/v1/Transports/{needBookedMatch.Id}");
        match2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await match2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!.Status.Should().Be("Completed");
    }
}