using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PublicUserProfileTests : IClassFixture<RideShareWebApplicationFactory>
{
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RideShareWebApplicationFactory _factory;

    public PublicUserProfileTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<(HttpClient Client, Guid UserId)> CreateUserClientAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string firstName,
        string lastName,
        string? phoneNumber = null)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phoneNumber
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = db.Users.Single(u => u.Email == email);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();

        return (client, user.Id);
    }

    [Fact]
    public async Task GetPublicProfile_RequiresAuth_AndReturnsNotFoundForMissingOrDeletedUser()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var (viewer, _) = await CreateUserClientAsync(
            factory,
            $"viewer-{Guid.NewGuid():N}@rideshare.ee",
            "Kati",
            "Kask");
        using var _v = viewer;

        var (deletedTarget, deletedUserId) = await CreateUserClientAsync(
            factory,
            $"deleted-{Guid.NewGuid():N}@rideshare.ee",
            "Saladus",
            "Isik",
            "+372 5550 9999");
        using var _d = deletedTarget;

        // 1. Unauthenticated -> 401
        var unauthResp = await anon.GetAsync($"api/v1/Users/{deletedUserId}/public-profile");
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Unknown user -> 404
        var missingResp = await viewer.GetAsync($"api/v1/Users/{Guid.NewGuid()}/public-profile");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. Soft-deleted user -> 404 (never exposed)
        var deleteResp = await deletedTarget.DeleteAsync("api/v1/Account/Profile");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var deletedResp = await viewer.GetAsync($"api/v1/Users/{deletedUserId}/public-profile");
        deletedResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetPublicProfile_ReturnsTrustStatsAndPaginatedReviews_WithoutLeakingPii()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        var targetEmail = $"driver-secret-{Guid.NewGuid():N}@rideshare.ee";
        const string targetFirstName = "Marten";
        const string targetLastName = "Salajane";
        const string targetPhone = "+372 5551 8888";

        var (driver, driverId) = await CreateUserClientAsync(
            factory,
            targetEmail,
            targetFirstName,
            targetLastName,
            targetPhone);
        using var _d = driver;

        var (passenger1, _) = await CreateUserClientAsync(
            factory,
            $"pas1-{Guid.NewGuid():N}@rideshare.ee",
            "Liis",
            "Lepp");
        using var _p1 = passenger1;

        var (passenger2, _) = await CreateUserClientAsync(
            factory,
            $"pas2-{Guid.NewGuid():N}@rideshare.ee",
            "Rasmus",
            "Rand");
        using var _p2 = passenger2;

        // Fresh profile with zero rides & reviews
        var emptyProfile = await (await passenger1.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        emptyProfile.Should().NotBeNull();
        emptyProfile!.FirstName.Should().Be(targetFirstName);
        emptyProfile.CompletedRidesCount.Should().Be(0);
        emptyProfile.AverageRating.Should().BeNull();
        emptyProfile.ReviewCount.Should().Be(0);
        emptyProfile.RecentReviews.Items.Should().BeEmpty();

        // Create two past accepted/completed rides for driver + one future accepted ride + one submitted ride
        var pastNeed1 = await (await passenger1.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match1 = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed1!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passenger1.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var pastNeed2 = await (await passenger2.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match2 = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passenger2.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Backdate both listings in DB and explicitly mark match1 Completed so both Completed and past-Accepted are covered
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var n1 = await db.TransportNeed.SingleAsync(n => n.Id == pastNeed1.Id);
            n1.StartAt = DateTime.UtcNow.AddHours(-8);
            var n2 = await db.TransportNeed.SingleAsync(n => n.Id == pastNeed2.Id);
            n2.StartAt = DateTime.UtcNow.AddHours(-4);
            var t1 = await db.Transports.SingleAsync(t => t.Id == match1.Id);
            t1.Status = ETransportStatus.Completed;
            await db.SaveChangesAsync();
        }

        // Future accepted ride + submitted ride (neither should count toward CompletedRidesCount)
        var futureNeed = await (await passenger1.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Kesk 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var futureMatch = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{futureNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passenger1.PostAsync($"api/v1/Transports/{futureMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var submittedOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 11m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        (await passenger2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{submittedOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 11m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Add two reviews for the driver (counterpart also submits so double-blind reveal publishes immediately)
        (await passenger1.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1.Id,
            Rating = 5,
            Comment = "Väga hea juht"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1.Id,
            Rating = 5,
            Comment = "Täpne reisija"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await passenger2.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match2.Id,
            Rating = 4,
            Comment = "Sõbralik ja täpne"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match2.Id,
            Rating = 5,
            Comment = "Hea reisija"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Inspect raw JSON for privacy boundary enforcement
        var page1Resp = await passenger1.GetAsync($"api/v1/Users/{driverId}/public-profile?page=1&pageSize=1");
        page1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawJson = await page1Resp.Content.ReadAsStringAsync();

        rawJson.Should().NotContain(targetEmail);
        rawJson.Should().NotContain(targetPhone);
        rawJson.Should().NotContain(targetLastName);

        using var doc = JsonDocument.Parse(rawJson);
        var propNames = doc.RootElement.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToList();
        propNames.Should().NotContain("email");
        propNames.Should().NotContain("phonenumber");
        propNames.Should().NotContain("lastname");

        var profilePage1 = JsonSerializer.Deserialize<PublicUserProfileModel>(
            rawJson,
            CaseInsensitiveJsonOptions);
        profilePage1.Should().NotBeNull();
        profilePage1!.Id.Should().Be(driverId);
        profilePage1.FirstName.Should().Be(targetFirstName);
        profilePage1.MemberSince.Should().BeAfter(DateTime.UtcNow.AddMinutes(-10));
        profilePage1.CompletedRidesCount.Should().Be(2);
        profilePage1.AverageRating.Should().Be(4.5);
        profilePage1.ReviewCount.Should().Be(2);
        profilePage1.RecentReviews.Page.Should().Be(1);
        profilePage1.RecentReviews.PageSize.Should().Be(1);
        profilePage1.RecentReviews.TotalCount.Should().Be(2);
        profilePage1.RecentReviews.TotalPages.Should().Be(2);
        profilePage1.RecentReviews.Items.Should().HaveCount(1);
        profilePage1.RecentReviews.Items[0].Comment.Should().Be("Sõbralik ja täpne");

        // Second page returns the older review; oversized pageSize is clamped
        var page2Resp = await passenger1.GetAsync($"api/v1/Users/{driverId}/public-profile?page=2&pageSize=1");
        page2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var profilePage2 = await page2Resp.Content.ReadFromJsonAsync<PublicUserProfileModel>();
        profilePage2!.RecentReviews.Items.Should().ContainSingle(r => r.Comment == "Väga hea juht");

        var clampedResp = await passenger1.GetAsync($"api/v1/Users/{driverId}/public-profile?page=-2&pageSize=500");
        clampedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var clampedProfile = await clampedResp.Content.ReadFromJsonAsync<PublicUserProfileModel>();
        clampedProfile!.RecentReviews.Page.Should().Be(1);
        clampedProfile.RecentReviews.PageSize.Should().Be(PaginationParams.MaxPageSize);
        clampedProfile.RecentReviews.Items.Should().HaveCount(2);
    }
}