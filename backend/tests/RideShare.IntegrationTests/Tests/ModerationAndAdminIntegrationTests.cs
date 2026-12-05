using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Domain.Identity;
using RideShare.IntegrationTests.Factories;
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

    private static async Task<string> RegisterAsync(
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
            Firstname = firstName,
            Lastname = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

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
        (await anon.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest { TargetUserId = randomId, Reason = "Spam" }))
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
            Reason = "Self report"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Nonexistent user-only report returns 404 (no 500 FK violation)
        (await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetUserId = Guid.NewGuid(),
            Reason = "Unknown user"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Reporter reports the abusive listing (even if a spoofed TargetUserId is passed, server resolves actual owner)
        var reportResp = await reporterClient.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetAdId = abusiveNeed.Id,
            TargetAdType = "Need",
            TargetUserId = Guid.NewGuid(),
            Reason = "Inappropriate listing content"
        });
        reportResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var report = await reportResp.Content.ReadFromJsonAsync<ReportModel>();
        report!.Status.Should().Be("Open");
        report.TargetUserId.Should().Be(abusiveNeed.UserId);

        // Admin lists open reports and sees it
        var openReports = await (await adminClient.GetAsync("api/v1/Admin/reports?status=Open"))
            .Content.ReadFromJsonAsync<List<ReportModel>>();
        openReports.Should().ContainSingle(r => r.Id == report.Id);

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

        // Admin lists users and locks the abusive account
        var users = await (await adminClient.GetAsync($"api/v1/Admin/users?search={Uri.EscapeDataString(abusiveEmail)}"))
            .Content.ReadFromJsonAsync<List<AdminUserModel>>();
        users.Should().ContainSingle(u => u.Id == abusiveNeed.UserId && !u.IsLockedOut);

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
}