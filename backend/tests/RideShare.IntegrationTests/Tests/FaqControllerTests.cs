using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.DTOs.Identity;
using RideShare.Domain.Identity;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class FaqControllerTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public FaqControllerTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Faq",
            Lastname = "Tester"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task GetFaqs_PublicAndSearchable_ReturnsSeededEntriesSafelyUnderConcurrency()
    {
        using var isolatedFactory = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("test_database_name", $"faq-seed-{Guid.NewGuid():N}");
            b.UseSetting("test_seed_data", "false");
        });
        using var client1 = isolatedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var client2 = isolatedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Concurrent requests on an empty DB must seed cleanly without 500s or duplicate rows
        var responses = await Task.WhenAll(client1.GetAsync("api/v1/Faq"), client2.GetAsync("api/v1/Faq"));
        responses[0].StatusCode.Should().Be(HttpStatusCode.OK);
        responses[1].StatusCode.Should().Be(HttpStatusCode.OK);

        var all = await responses[0].Content.ReadFromJsonAsync<List<FaqItemModel>>();
        all.Should().NotBeNull();
        all!.Should().HaveCount(6);

        var searchResp = await client1.GetAsync("api/v1/Faq?search=profiili");
        searchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var filtered = await searchResp.Content.ReadFromJsonAsync<List<FaqItemModel>>();
        filtered.Should().NotBeEmpty();
        filtered!.Count.Should().BeLessThan(all!.Count);

        // Wildcard characters are escaped, not treated as SQL wildcards
        var wildcardResp = await client1.GetAsync("api/v1/Faq?search=%25");
        wildcardResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var wildcardItems = await wildcardResp.Content.ReadFromJsonAsync<List<FaqItemModel>>();
        wildcardItems.Should().BeEmpty();
    }

    [Fact]
    public async Task FaqWriteEndpoints_RequireAdminRole_AndSupportCrud()
    {
        using var anonClient = CreateClient();
        using var userClient = CreateClient();
        using var adminClient = CreateClient();

        var payload = new CreateUpdateFaqRequest
        {
            Question = "Kas lemmikloomad on lubatud?",
            Answer = "See sõltub juhist — täpsusta enne broneerimist."
        };

        // Anonymous receives 401
        (await anonClient.PostAsJsonAsync("api/v1/Faq", payload)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        // Regular non-admin user receives 403 Forbidden
        var userToken = await RegisterAsync(userClient, $"faq-user-{Guid.NewGuid():N}@rideshare.ee");
        userClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userToken);

        (await userClient.PostAsJsonAsync("api/v1/Faq", payload)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await userClient.PutAsJsonAsync($"api/v1/Faq/{Guid.NewGuid()}", payload)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await userClient.DeleteAsync($"api/v1/Faq/{Guid.NewGuid()}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        // Promote a registered user to Admin role and log in for a fresh JWT with Admin claim
        var adminEmail = $"faq-admin-{Guid.NewGuid():N}@rideshare.ee";
        _ = await RegisterAsync(adminClient, adminEmail);

        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();

            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Administrator" });
            }

            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            adminUser.Should().NotBeNull();
            (await userManager.AddToRoleAsync(adminUser!, "Admin")).Succeeded.Should().BeTrue();
        }

        var loginResp = await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = adminEmail,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminToken = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Validation rejects empty question/answer with 400
        (await adminClient.PostAsJsonAsync("api/v1/Faq", new CreateUpdateFaqRequest { Question = "", Answer = "" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Admin creates, updates, and soft-deletes FAQ
        var createResp = await adminClient.PostAsJsonAsync("api/v1/Faq", payload);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<FaqItemModel>();
        created!.Question.Should().Be(payload.Question);

        var updateResp = await adminClient.PutAsJsonAsync($"api/v1/Faq/{created.Id}", new CreateUpdateFaqRequest
        {
            Question = "Kas lemmikloomad on autos lubatud?",
            Answer = "Küsi juhilt üle enne sõitu."
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<FaqItemModel>();
        updated!.Question.Should().Be("Kas lemmikloomad on autos lubatud?");

        var deleteResp = await adminClient.DeleteAsync($"api/v1/Faq/{created.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Unknown IDs return 404 NotFound
        (await adminClient.PutAsJsonAsync($"api/v1/Faq/{Guid.NewGuid()}", payload)).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await adminClient.DeleteAsync($"api/v1/Faq/{Guid.NewGuid()}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        var afterDelete = await (await anonClient.GetAsync("api/v1/Faq?search=lemmikloomad"))
            .Content.ReadFromJsonAsync<List<FaqItemModel>>();
        afterDelete.Should().BeEmpty();
    }
}