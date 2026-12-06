using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AccountProfileTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AccountProfileTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterUserAsync(
        HttpClient client,
        string email,
        string? phoneNumber = "+372 5551 2345",
        string firstName = "Mari",
        string lastName = "Tamm")
    {
        var registerDto = new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = firstName,
            Lastname = lastName,
            PhoneNumber = phoneNumber
        };

        var response = await client.PostAsJsonAsync("api/v1/Account/Register", registerDto);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await response.Content.ReadFromJsonAsync<JwtResponse>();
        jwt.Should().NotBeNull();
        jwt!.Token.Should().NotBeNullOrWhiteSpace();
        return jwt.Token;
    }

    [Fact]
    public async Task ProfileEndpoints_RequireAuthentication()
    {
        using var client = CreateClient();

        var getResponse = await client.GetAsync("api/v1/Account/Profile");
        getResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var putResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Anon",
            LastName = "User",
            Email = "anon@rideshare.ee"
        });
        putResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var deleteResponse = await client.DeleteAsync("api/v1/Account/Profile");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Register_PersistsPhoneNumber_AndGetProfileReturnsIt()
    {
        using var client = CreateClient();
        var email = $"profile-get-{Guid.NewGuid():N}@rideshare.ee";
        var token = await RegisterUserAsync(client, email, "+372 5123 4567", "Kati", "Kask");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var profileResponse = await client.GetAsync("api/v1/Account/Profile");

        profileResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await profileResponse.Content.ReadFromJsonAsync<UserProfile>();
        profile.Should().NotBeNull();
        profile!.FirstName.Should().Be("Kati");
        profile.LastName.Should().Be("Kask");
        profile.Email.Should().Be(email);
        profile.PhoneNumber.Should().Be("+372 5123 4567");
        profile.CreatedAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task UpdateProfile_UpdatesFields_AndRejectsDuplicateEmail()
    {
        using var client = CreateClient();
        var emailA = $"profile-a-{Guid.NewGuid():N}@rideshare.ee";
        var emailB = $"profile-b-{Guid.NewGuid():N}@rideshare.ee";
        var newEmailA = $"profile-a-updated-{Guid.NewGuid():N}@rideshare.ee";

        var tokenA = await RegisterUserAsync(client, emailA, "+372 5000 0001");
        _ = await RegisterUserAsync(client, emailB, "+372 5000 0002");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        var duplicateResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = emailB,
            PhoneNumber = "+372 5999 8888"
        });
        duplicateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updateResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Mets",
            Email = newEmailA,
            PhoneNumber = "+372 5999 8888"
        });
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var updated = await updateResponse.Content.ReadFromJsonAsync<UserProfile>();
        updated.Should().NotBeNull();
        updated!.FirstName.Should().Be("Mari-Liis");
        updated.LastName.Should().Be("Mets");
        updated.Email.Should().Be(newEmailA);
        updated.PhoneNumber.Should().Be("+372 5999 8888");
    }

    [Fact]
    public async Task DeleteProfile_SoftDeletesAnonymizesAndBlocksLogin()
    {
        using var client = CreateClient();
        var email = $"profile-delete-{Guid.NewGuid():N}@rideshare.ee";
        var token = await RegisterUserAsync(client, email, "+372 5777 6666", "Toomas", "Kivi");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var deleteResponse = await client.DeleteAsync("api/v1/Account/Profile");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var getAfterDelete = await client.GetAsync("api/v1/Account/Profile");
        getAfterDelete.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = null;
        var loginAfterDelete = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginAfterDelete.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var remainingWithEmail = db.Users.SingleOrDefault(u => u.Email == email);
        remainingWithEmail.Should().BeNull();
    }
}