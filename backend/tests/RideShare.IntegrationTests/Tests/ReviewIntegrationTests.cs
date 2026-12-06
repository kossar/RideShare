using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ReviewIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ReviewIntegrationTests(RideShareWebApplicationFactory factory)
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

    [Fact]
    public async Task Reviews_FullLifecycle_EnforcesRulesAndSurfacesRatingsOnListingsAndProfiles()
    {
        using var passenger = CreateClient();
        using var driver = CreateClient();
        using var bystander = CreateClient();
        using var anon = CreateClient();

        var passengerToken = await RegisterAsync(passenger, $"rp-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        var driverToken = await RegisterAsync(driver, $"rd-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rand");
        var bystanderToken = await RegisterAsync(bystander, $"rb-{Guid.NewGuid():N}@rideshare.ee", "Tanel", "Tamm");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        // 1. Future accepted ride cannot be reviewed yet (409)
        var futureNeedResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        futureNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var futureNeed = await futureNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var futureMatch = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{futureNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passenger.PostAsync($"api/v1/Transports/{futureMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = futureMatch.Id,
            Rating = 5,
            Comment = "Too early"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2. Past ride: create future need, match it, move StartAt into the past, then check Submitted -> 409 and Accepted -> reviewable
        var pastNeedResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(4)
        });
        pastNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pastNeed = await pastNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var pastMatchResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        pastMatchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pastMatch = await pastMatchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Move departure into the past via PUT so the ride is now eligible for review once accepted
        pastNeed.StartAt = DateTime.UtcNow.AddHours(-4);
        (await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{pastNeed.Id}", pastNeed))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Submitted (not accepted) -> 409
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch!.Id,
            Rating = 5
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Accept past ride
        (await passenger.PostAsync($"api/v1/Transports/{pastMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Default schedule (includePast=false) excludes the past ride; includePast=true shows upcoming first then past with CanReview=true
        var defaultSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        defaultSchedule.Should().NotContain(s => s.Id == pastMatch.Id);

        var scheduleBefore = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        scheduleBefore.Should().HaveCount(2);
        scheduleBefore![0].Id.Should().Be(futureMatch.Id);
        scheduleBefore[1].Id.Should().Be(pastMatch.Id);
        scheduleBefore[1].CanReview.Should().BeTrue();
        scheduleBefore[1].HasReviewed.Should().BeFalse();

        // Auth, IDOR, 404, and validation checks
        (await anon.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = pastMatch.Id, Rating = 5 }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await bystander.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = pastMatch.Id, Rating = 5 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = Guid.NewGuid(), Rating = 5 }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = pastMatch.Id, Rating = 6 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Passenger reviews driver -> 201 Created
        var passengerReviewResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch.Id,
            Rating = 5,
            Comment = "  Suurepärane juht!  "
        });
        passengerReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var passengerReview = await passengerReviewResp.Content.ReadFromJsonAsync<ReviewModel>();
        passengerReview!.Rating.Should().Be(5);
        passengerReview.Comment.Should().Be("Suurepärane juht!");
        passengerReview.ReviewerName.Should().Be("Liis Lepp");

        // Duplicate review by same participant rejected -> 409
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch.Id,
            Rating = 4
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Schedule now shows HasReviewed=true, CanReview=false for passenger
        var scheduleAfter = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        scheduleAfter.Should().ContainSingle(s => s.Id == pastMatch.Id && !s.CanReview && s.HasReviewed);

        // Driver can also review passenger -> 201 Created
        var driverReviewResp = await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch.Id,
            Rating = 4,
            Comment = "Täpne ja sõbralik reisija"
        });
        driverReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Public user rating summary endpoint reflects driver's rating
        var driverSummary = await (await anon.GetAsync($"api/v1/Reviews/user/{passengerReview.RevieweeId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        driverSummary!.AverageRating.Should().Be(5.0);
        driverSummary.ReviewCount.Should().Be(1);
        driverSummary.RecentReviews.Should().ContainSingle(r => r.Comment == "Suurepärane juht!");

        // Driver profile reflects AverageRating=5.0 and ReviewCount=1
        var driverProfile = await (await driver.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        driverProfile!.AverageRating.Should().Be(5.0);
        driverProfile.ReviewCount.Should().Be(1);

        // Driver posts a new upcoming offer -> card list & detail endpoints surface PosterAverageRating & PosterReviewCount
        var newOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 3,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        newOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var newOffer = await newOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var offersPage = await (await anon.GetAsync("api/v1/TransportOffers?pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        offersPage!.Items.Should().ContainSingle(o =>
            o.Id == newOffer!.Id && o.PosterAverageRating == 5.0 && o.PosterReviewCount == 1);

        var offerDetail = await (await passenger.GetAsync($"api/v1/TransportOffers/{newOffer!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        offerDetail!.Poster.Should().NotBeNull();
        offerDetail.Poster!.AverageRating.Should().Be(5.0);
        offerDetail.Poster.ReviewCount.Should().Be(1);
    }
}