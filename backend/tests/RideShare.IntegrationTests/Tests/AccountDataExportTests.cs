using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AccountDataExportTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AccountDataExportTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private Task<string> RegisterUserAsync(
        HttpClient client,
        string email,
        string firstName,
        string lastName,
        string phoneNumber) =>
        RegisterUserAsync(_factory, client, email, firstName, lastName, phoneNumber);

    private static async Task<string> RegisterUserAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName,
        string lastName,
        string phoneNumber)
    {
        var response = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phoneNumber
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await response.Content.ReadFromJsonAsync<JwtResponse>();
        jwt.Should().NotBeNull();
        await factory.ConfirmUserEmailAsync(email);
        return jwt!.Token;
    }

    [Fact]
    public async Task ExportData_RequiresAuthentication()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("api/v1/Account/ExportData");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ExportData_ReturnsOwnDataOnly_AndNeverIncludesPasswordHashesOrOtherUsersData()
    {
        using var userAClient = CreateClient();
        using var userBClient = CreateClient();
        using var userCClient = CreateClient();

        var emailA = $"export-a-{Guid.NewGuid():N}@rideshare.ee";
        var emailB = $"export-b-{Guid.NewGuid():N}@rideshare.ee";
        var emailC = $"export-c-{Guid.NewGuid():N}@rideshare.ee";

        var tokenA = await RegisterUserAsync(userAClient, emailA, "Mari", "Tamm", "+372 5111 1111");
        var tokenB = await RegisterUserAsync(userBClient, emailB, "Kati", "Kask", "+372 5222 2222");
        var tokenC = await RegisterUserAsync(userCClient, emailC, "Jaan", "Jõgi", "+372 5333 3333");

        userAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        userBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        userCClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenC);

        // User A creates a vehicle, a saved location, and an offer ad
        var vehicleAResp = await userAClient.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Number = "123AAA"
        });
        vehicleAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var vehicleA = await vehicleAResp.Content.ReadFromJsonAsync<VehicleModel>();

        var locAResp = await userAClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Narva mnt 1",
            Description = "User A saved spot"
        });
        locAResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var offerAResp = await userAClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            VehicleId = vehicleA!.Id,
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = "User A offer note",
            StartAt = DateTime.UtcNow.AddHours(4)
        });
        offerAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerA = await offerAResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // User B creates a need ad and also requests a seat on User A's offer (booking + notification for A)
        var needBResp = await userBClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 3" },
            PersonCount = 1,
            Price = 9m,
            IsAd = true,
            Description = "User B secret need",
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        needBResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var requestResp = await userBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerA!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        });
        requestResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchAB = await requestResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Accept before departure, then backdate offerA departure in DB so User A can review the ride
        (await userAClient.PostAsync($"api/v1/Transports/{matchAB!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportOffer.SingleAsync(o => o.Id == offerA.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-3);
            await db.SaveChangesAsync();
        }

        var reviewResp = await userAClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = matchAB.Id,
            Rating = 5,
            Comment = "Punctual passenger"
        });
        reviewResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // User C creates completely separate data that must never appear in User A's export
        var vehicleCResp = await userCClient.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "999ZZZ"
        });
        vehicleCResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var vehicleC = await vehicleCResp.Content.ReadFromJsonAsync<VehicleModel>();

        (await userCClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Narva",
            Address = "Peetri plats 1",
            Description = "User C private location"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await userCClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri plats 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Rakvere", Address = "Keskväljak 1" },
            VehicleId = vehicleC!.Id,
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = "User C secret offer",
            StartAt = DateTime.UtcNow.AddDays(4)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Export User A's data
        var exportResp = await userAClient.GetAsync("api/v1/Account/ExportData");
        exportResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var rawJson = await exportResp.Content.ReadAsStringAsync();
        rawJson.Should().NotContainEquivalentOf("passwordHash");
        rawJson.Should().NotContainEquivalentOf("securityStamp");
        rawJson.Should().NotContainEquivalentOf("concurrencyStamp");
        rawJson.Should().NotContain("Password1!");
        rawJson.Should().NotContain(emailB);
        rawJson.Should().NotContain("+372 5222 2222");
        rawJson.Should().NotContain("User B secret need");
        rawJson.Should().NotContain(emailC);
        rawJson.Should().NotContain("+372 5333 3333");
        rawJson.Should().NotContain("999ZZZ");
        rawJson.Should().NotContain("User C private location");
        rawJson.Should().NotContain("User C secret offer");

        var export = await exportResp.Content.ReadFromJsonAsync<AccountDataExportModel>();
        export.Should().NotBeNull();
        export!.ExportedAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));

        export.Profile.Email.Should().Be(emailA);
        export.Profile.FirstName.Should().Be("Mari");
        export.Profile.LastName.Should().Be("Tamm");
        export.Profile.PhoneNumber.Should().Be("+372 5111 1111");

        export.Vehicles.Should().ContainSingle(v => v.Number == "123AAA");
        export.Locations.Should().Contain(l => l.Description == "User A saved spot");
        export.Ads.Offers.Should().ContainSingle(o => o.Id == offerA.Id && o.Description == "User A offer note");
        export.Ads.Needs.Should().BeEmpty();

        export.Bookings.Should().ContainSingle(b =>
            b.Id == matchAB.Id
            && b.Role == "Driver"
            && b.OriginCity == "Tallinn"
            && b.DestinationCity == "Tartu");

        export.Reviews.Should().ContainSingle(r =>
            r.TransportId == matchAB.Id
            && r.Direction == "Given"
            && r.Rating == 5
            && r.Comment == "Punctual passenger");

        export.Notifications.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ExportData_IsRateLimited_Returns429()
    {
        using var rateLimitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Enabled", "true");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "2");
            builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
        });

        using var client = rateLimitedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var token = await RegisterUserAsync(
            rateLimitedFactory,
            client,
            $"export-rl-{Guid.NewGuid():N}@rideshare.ee",
            "Rate",
            "Limit",
            "+372 5444 4444");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        for (var i = 0; i < 2; i++)
        {
            var okResp = await client.GetAsync("api/v1/Account/ExportData");
            okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var limitedResp = await client.GetAsync("api/v1/Account/ExportData");
        limitedResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limitedResp.Headers.Contains("Retry-After").Should().BeTrue();
        limitedResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }
}