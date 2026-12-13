using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ValidationIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ValidationIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostLocation_WithOverlongFields_ReturnsValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var resp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "",
            City = "Tallinn",
            Address = "Viru 1",
            Description = new string('x', 600)
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);

        var problem = await resp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("Country"));
        Assert.True(problem.Errors.ContainsKey("Description"));
    }

    [Fact]
    public async Task PostTransportNeed_WithNegativePriceAndZeroPersons_ReturnsValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 0,
            Price = -5m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var problem = await resp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(problem.Errors.ContainsKey("PersonCount"));
        Assert.True(problem.Errors.ContainsKey("Price"));
    }

    [Fact]
    public async Task AuthEndpoints_WithOverlongPasswords_ReturnValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var overlongPassword = "P1" + new string('x', 127);

        // Login with >128 character password
        var loginOverlongResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = overlongPassword
        });
        Assert.Equal(HttpStatusCode.BadRequest, loginOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", loginOverlongResp.Content.Headers.ContentType?.MediaType);
        var loginProblem = await loginOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, loginProblem.Status);
        Assert.True(loginProblem.Errors.ContainsKey("Password"));

        // Register with >128 character password and confirmation
        var registerOverlongResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = $"overlong-{Guid.NewGuid():N}@test.ee",
            FirstName = "Mari",
            LastName = "Tamm",
            Password = overlongPassword,
            PasswordConfirmation = overlongPassword
        });
        Assert.Equal(HttpStatusCode.BadRequest, registerOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", registerOverlongResp.Content.Headers.ContentType?.MediaType);
        var registerProblem = await registerOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, registerProblem.Status);
        Assert.True(registerProblem.Errors.ContainsKey("Password"));
        Assert.True(registerProblem.Errors.ContainsKey("PasswordConfirmation"));

        // ChangePassword with >128 character passwords
        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var changeOverlongResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = overlongPassword,
            NewPassword = overlongPassword + "2",
            ConfirmNewPassword = overlongPassword + "2"
        });
        Assert.Equal(HttpStatusCode.BadRequest, changeOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", changeOverlongResp.Content.Headers.ContentType?.MediaType);
        var changeProblem = await changeOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, changeProblem.Status);
        Assert.True(changeProblem.Errors.ContainsKey("CurrentPassword"));
        Assert.True(changeProblem.Errors.ContainsKey("NewPassword"));
        Assert.True(changeProblem.Errors.ContainsKey("ConfirmNewPassword"));
    }

    [Fact]
    public async Task WriteEndpoints_WithMissingLocationAddressOrVehicleNumber_ReturnValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var locResp = await client.PostAsJsonAsync("api/v1/Locations", new
        {
            country = "Estonia",
            city = "Tallinn"
        });
        Assert.Equal(HttpStatusCode.BadRequest, locResp.StatusCode);
        var locProblem = await locResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(locProblem.Errors.ContainsKey("Address"));

        var vehResp = await client.PostAsJsonAsync("api/v1/Vehicles", new
        {
            make = "Skoda",
            model = "Octavia"
        });
        Assert.Equal(HttpStatusCode.BadRequest, vehResp.StatusCode);
        var vehProblem = await vehResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(vehProblem.Errors.ContainsKey("Number"));

        var offerResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new
        {
            startLocation = new { country = "Estonia", city = "Tallinn" },
            destinationLocation = new { country = "Estonia", city = "Tartu", address = "Raekoja 1" },
            vehicle = new { make = "Skoda", model = "Octavia" },
            availableSeatCount = 2,
            price = 10m,
            isAd = true,
            startAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, offerResp.StatusCode);
        var offerProblem = await offerResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(offerProblem.Errors.ContainsKey("StartLocation.Address"));
        Assert.True(offerProblem.Errors.ContainsKey("Vehicle.Number"));
    }
}