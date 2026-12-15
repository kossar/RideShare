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
    public async Task GetPublicProfile_AllowsAnonymousAccess_AndReturnsNotFoundForMissingDeletedOrLockedUser()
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

        var (lockedTarget, lockedUserId) = await CreateUserClientAsync(
            factory,
            $"locked-{Guid.NewGuid():N}@rideshare.ee",
            "Lukus",
            "Kasutaja",
            "+372 5550 7777");
        using var _l = lockedTarget;

        // 1. Active user is accessible anonymously without PII
        var anonActiveResp = await anon.GetAsync($"api/v1/Users/{deletedUserId}/public-profile");
        anonActiveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var anonActiveJson = await anonActiveResp.Content.ReadAsStringAsync();
        anonActiveJson.Should().Contain("Saladus");
        anonActiveJson.Should().NotContain("Isik");
        anonActiveJson.Should().NotContain("+372 5550 9999");
        anonActiveJson.Should().NotContain("@rideshare.ee");

        // 2. Unknown user -> 404 (both anonymous and authenticated)
        var anonMissingResp = await anon.GetAsync($"api/v1/Users/{Guid.NewGuid()}/public-profile");
        anonMissingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var missingResp = await viewer.GetAsync($"api/v1/Users/{Guid.NewGuid()}/public-profile");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. Soft-deleted user -> 404 (both anonymous and authenticated)
        var deleteResp = await deletedTarget.DeleteAsync("api/v1/Account/Profile");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await anon.GetAsync($"api/v1/Users/{deletedUserId}/public-profile")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await viewer.GetAsync($"api/v1/Users/{deletedUserId}/public-profile")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 4. Locked-out user -> 404 (both anonymous and authenticated)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lockedUser = await db.Users.SingleAsync(u => u.Id == lockedUserId);
            lockedUser.LockoutEnabled = true;
            lockedUser.LockoutEnd = DateTimeOffset.MaxValue;
            await db.SaveChangesAsync();
        }

        (await anon.GetAsync($"api/v1/Users/{lockedUserId}/public-profile")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await viewer.GetAsync($"api/v1/Users/{lockedUserId}/public-profile")).StatusCode.Should().Be(HttpStatusCode.NotFound);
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
            StartAt = DateTime.UtcNow.AddHours(5)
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
            t1.Complete();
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
            AcceptedPaymentMethods = ["Cash"],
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

        // Inspect raw JSON for privacy boundary enforcement (authenticated caller keeps reviewer full names)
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
        profilePage1.RecentReviews.Items[0].ReviewerName.Should().Be("Rasmus Rand");

        // Anonymous caller receives FirstName-only reviewer names and never sees any LastName, Email, or PhoneNumber
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var anonResp = await anon.GetAsync($"api/v1/Users/{driverId}/public-profile?page=1&pageSize=10");
        anonResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var anonRawJson = await anonResp.Content.ReadAsStringAsync();
        anonRawJson.Should().NotContain(targetEmail);
        anonRawJson.Should().NotContain(targetPhone);
        anonRawJson.Should().NotContain(targetLastName);
        anonRawJson.Should().NotContain("Lepp");
        anonRawJson.Should().NotContain("Rand");

        var anonProfile = JsonSerializer.Deserialize<PublicUserProfileModel>(
            anonRawJson,
            CaseInsensitiveJsonOptions);
        anonProfile!.RecentReviews.Items.Select(r => r.ReviewerName)
            .Should().BeEquivalentTo(["Rasmus", "Liis"]);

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

    [Fact]
    public async Task RoleSplitRatings_AreComputedAcrossProfilesListingsAndMatches_AndRoleFilterValidates400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        var (subject, subjectId) = await CreateUserClientAsync(
            factory,
            $"split-subj-{Guid.NewGuid():N}@rideshare.ee",
            "Karl",
            "Karu");
        using var _s = subject;

        var (peer1, _) = await CreateUserClientAsync(
            factory,
            $"split-p1-{Guid.NewGuid():N}@rideshare.ee",
            "Pille",
            "Paju");
        using var _p1 = peer1;

        var (peer2, _) = await CreateUserClientAsync(
            factory,
            $"split-p2-{Guid.NewGuid():N}@rideshare.ee",
            "Oskar",
            "Oja");
        using var _p2 = peer2;

        // 1. Subject as Driver on two past rides (ratings 5 and 4 -> driver avg 4.5, count 2)
        var need1 = await (await peer1.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var driverMatch1 = await (await subject.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need1!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await peer1.PostAsync($"api/v1/Transports/{driverMatch1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var need2 = await (await peer2.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(8)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var driverMatch2 = await (await subject.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await peer2.PostAsync($"api/v1/Transports/{driverMatch2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Subject as Passenger on one past ride (rating 2 -> passenger avg 2.0, count 1)
        var offer3 = await (await peer1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Kesk 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(14)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var passengerMatch = await (await subject.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer3!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await peer1.PostAsync($"api/v1/Transports/{passengerMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Backdate all three listings so reviews can be submitted
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.TransportNeed.SingleAsync(n => n.Id == need1.Id)).StartAt = DateTime.UtcNow.AddHours(-6);
            (await db.TransportNeed.SingleAsync(n => n.Id == need2.Id)).StartAt = DateTime.UtcNow.AddHours(-5);
            (await db.TransportOffer.SingleAsync(o => o.Id == offer3.Id)).StartAt = DateTime.UtcNow.AddHours(-4);
            await db.SaveChangesAsync();
        }

        // Submit double-blind reviews so all 3 reviews for subject are published immediately
        (await peer1.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = driverMatch1.Id, Rating = 5, Comment = "Driver review 1" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subject.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = driverMatch1.Id, Rating = 5 })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await peer2.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = driverMatch2.Id, Rating = 4, Comment = "Driver review 2" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subject.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = driverMatch2.Id, Rating = 5 })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await peer1.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = passengerMatch.Id, Rating = 2, Comment = "Passenger review 1" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subject.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = passengerMatch.Id, Rating = 4 })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Create an upcoming offer & upcoming need by subject, plus a submitted match by subject, to verify PosterContactModel and TransportAdListModel
        var upcomingOffer = await (await subject.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var upcomingNeed = await (await subject.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 6" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 6" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var peerUpcomingOffer = await (await peer2.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 7" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 7" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333CCC" },
            AvailableSeatCount = 2,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var submittedMatch = await (await subject.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{peerUpcomingOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 11m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // Verify PublicUserProfileModel (unfiltered, Driver, Passenger)
        var fullProfile = await peer1.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{subjectId}/public-profile");
        fullProfile!.AverageRating.Should().Be(3.7);
        fullProfile.ReviewCount.Should().Be(3);
        fullProfile.DriverAverageRating.Should().Be(4.5);
        fullProfile.DriverReviewCount.Should().Be(2);
        fullProfile.PassengerAverageRating.Should().Be(2.0);
        fullProfile.PassengerReviewCount.Should().Be(1);
        fullProfile.RecentReviews.TotalCount.Should().Be(3);
        fullProfile.RecentReviews.Items.Should().HaveCount(3);

        var driverProfile = await peer1.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{subjectId}/public-profile?role=Driver");
        driverProfile!.AverageRating.Should().Be(3.7);
        driverProfile.ReviewCount.Should().Be(3);
        driverProfile.DriverAverageRating.Should().Be(4.5);
        driverProfile.DriverReviewCount.Should().Be(2);
        driverProfile.PassengerAverageRating.Should().Be(2.0);
        driverProfile.PassengerReviewCount.Should().Be(1);
        driverProfile.RecentReviews.TotalCount.Should().Be(2);
        driverProfile.RecentReviews.Items.Should().OnlyContain(r => r.RevieweeRole == "Driver");

        var passengerProfile = await peer1.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{subjectId}/public-profile?role=passenger");
        passengerProfile!.RecentReviews.TotalCount.Should().Be(1);
        passengerProfile.RecentReviews.Items.Should().ContainSingle(r => r.RevieweeRole == "Passenger" && r.Comment == "Passenger review 1");

        // Verify UserRatingSummaryModel (unfiltered, Driver, Passenger)
        var driverSummary = await peer1.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{subjectId}?role=Driver");
        driverSummary!.AverageRating.Should().Be(3.7);
        driverSummary.ReviewCount.Should().Be(3);
        driverSummary.DriverAverageRating.Should().Be(4.5);
        driverSummary.DriverReviewCount.Should().Be(2);
        driverSummary.PassengerAverageRating.Should().Be(2.0);
        driverSummary.PassengerReviewCount.Should().Be(1);
        driverSummary.TotalCount.Should().Be(2);
        driverSummary.RecentReviews.Should().HaveCount(2).And.OnlyContain(r => r.RevieweeRole == "Driver");

        var passengerSummary = await peer1.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{subjectId}?role=Passenger");
        passengerSummary!.TotalCount.Should().Be(1);
        passengerSummary.RecentReviews.Should().ContainSingle(r => r.RevieweeRole == "Passenger");

        // Verify invalid role returns 400 ValidationProblemDetails on both endpoints
        var badProfileResp = await peer1.GetAsync($"api/v1/Users/{subjectId}/public-profile?role=InvalidRole");
        badProfileResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var badProfileProblem = await badProfileResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        badProfileProblem!.Errors.Should().ContainKey("role");

        var badReviewsResp = await peer1.GetAsync($"api/v1/Reviews/user/{subjectId}?role=0");
        badReviewsResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var badReviewsProblem = await badReviewsResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        badReviewsProblem!.Errors.Should().ContainKey("role");

        // Verify TransportAdListModel & PosterContactModel on offers, needs, and match submitter
        var offerList = await peer1.GetFromJsonAsync<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>>("api/v1/TransportOffers?pageSize=50");
        var listedOffer = offerList!.Items.Single(o => o.Id == upcomingOffer!.Id);
        listedOffer.PosterAverageRating.Should().Be(3.7);
        listedOffer.PosterReviewCount.Should().Be(3);
        listedOffer.DriverAverageRating.Should().Be(4.5);
        listedOffer.DriverReviewCount.Should().Be(2);
        listedOffer.PassengerAverageRating.Should().Be(2.0);
        listedOffer.PassengerReviewCount.Should().Be(1);

        var needList = await peer1.GetFromJsonAsync<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>>("api/v1/TransportNeeds?pageSize=50");
        var listedNeed = needList!.Items.Single(n => n.Id == upcomingNeed!.Id);
        listedNeed.DriverAverageRating.Should().Be(4.5);
        listedNeed.DriverReviewCount.Should().Be(2);
        listedNeed.PassengerAverageRating.Should().Be(2.0);
        listedNeed.PassengerReviewCount.Should().Be(1);

        var offerDetail = await peer1.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{upcomingOffer!.Id}");
        offerDetail!.Poster!.DriverAverageRating.Should().Be(4.5);
        offerDetail.Poster.DriverReviewCount.Should().Be(2);
        offerDetail.Poster.PassengerAverageRating.Should().Be(2.0);
        offerDetail.Poster.PassengerReviewCount.Should().Be(1);

        var needDetail = await peer1.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{upcomingNeed!.Id}");
        needDetail!.Poster!.DriverAverageRating.Should().Be(4.5);
        needDetail.Poster.DriverReviewCount.Should().Be(2);
        needDetail.Poster.PassengerAverageRating.Should().Be(2.0);
        needDetail.Poster.PassengerReviewCount.Should().Be(1);

        var matchDetail = await peer2.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{submittedMatch!.Id}");
        matchDetail!.Submitter!.DriverAverageRating.Should().Be(4.5);
        matchDetail.Submitter.DriverReviewCount.Should().Be(2);
        matchDetail.Submitter.PassengerAverageRating.Should().Be(2.0);
        matchDetail.Submitter.PassengerReviewCount.Should().Be(1);
    }
}