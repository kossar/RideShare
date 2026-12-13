using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.TransportNeed;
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
}