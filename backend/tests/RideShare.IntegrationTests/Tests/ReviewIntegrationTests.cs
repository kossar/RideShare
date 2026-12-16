using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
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

    private bool IsPostgres()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsNpgsql();
    }

    private async Task<Guid> CreatePastAcceptedMatchAsync(HttpClient passenger, HttpClient driver)
    {
        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var matchResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateNeedAsync(need.Id, DateTime.UtcNow.AddHours(-3));
        return match.Id;
    }

    private async Task BackdateNeedAsync(Guid needId, DateTime startAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportNeed.SingleAsync(n => n.Id == needId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    private async Task<string> RegisterAsync(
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
        await _factory.ConfirmUserEmailAsync(email);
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

        // 2. Past ride: check Submitted -> 409, accept before departure, then move StartAt into the past so it is reviewable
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

        // Submitted (not accepted) -> 409
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch!.Id,
            Rating = 5
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Accept before departure, then backdate departure beyond the 6h active-ride grace period
        // so the ride is no longer "in progress" and is eligible for review in history.
        (await passenger.PostAsync($"api/v1/Transports/{pastMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateNeedAsync(pastNeed.Id, DateTime.UtcNow.AddHours(-7));

        // Default schedule (includePast=false) excludes the past ride; includePast=true shows upcoming first then past with CanReview=true
        var defaultSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        defaultSchedule!.Items.Should().NotContain(s => s.Id == pastMatch.Id);

        var scheduleBefore = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        scheduleBefore!.Items.Should().HaveCount(2);
        scheduleBefore.Items[0].Id.Should().Be(futureMatch.Id);
        scheduleBefore.Items[1].Id.Should().Be(pastMatch.Id);
        scheduleBefore.Items[1].CanReview.Should().BeTrue();
        scheduleBefore.Items[1].HasReviewed.Should().BeFalse();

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
        passengerReview.IsPublished.Should().BeFalse();
        passengerReview.PublishedAt.Should().BeNull();

        // While only one participant has reviewed, the rating stays hidden from public summaries & profiles
        var hiddenSummary = await (await anon.GetAsync($"api/v1/Reviews/user/{passengerReview.RevieweeId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        hiddenSummary!.ReviewCount.Should().Be(0);
        hiddenSummary.AverageRating.Should().BeNull();
        hiddenSummary.RecentReviews.Should().BeEmpty();

        // Duplicate review by same participant rejected -> 409
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch.Id,
            Rating = 4
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Schedule now shows HasReviewed=true, CanReview=false for passenger
        var scheduleAfter = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        scheduleAfter!.Items.Should().ContainSingle(s => s.Id == pastMatch.Id && !s.CanReview && s.HasReviewed);

        // Driver can also review passenger -> 201 Created and atomically publishes both reviews
        var driverReviewResp = await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pastMatch.Id,
            Rating = 4,
            Comment = "Täpne ja sõbralik reisija"
        });
        driverReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var driverReview = await driverReviewResp.Content.ReadFromJsonAsync<ReviewModel>();
        driverReview!.IsPublished.Should().BeTrue();
        driverReview.PublishedAt.Should().NotBeNull();

        // Public user rating summary endpoint reflects driver's rating and masks reviewer LastName anonymously
        var anonSummaryResp = await anon.GetAsync($"api/v1/Reviews/user/{passengerReview.RevieweeId}");
        anonSummaryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var anonSummaryRaw = await anonSummaryResp.Content.ReadAsStringAsync();
        anonSummaryRaw.Should().NotContain("Lepp");
        anonSummaryRaw.Should().NotContain("Tamm");
        anonSummaryRaw.Should().NotContain("@rideshare.ee");
        anonSummaryRaw.Should().NotContain("phoneNumber", "anonymous reviews endpoint must never expose phone numbers");

        var driverSummary = await (await anon.GetAsync($"api/v1/Reviews/user/{passengerReview.RevieweeId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        driverSummary!.AverageRating.Should().Be(5.0);
        driverSummary.ReviewCount.Should().Be(1);
        driverSummary.RecentReviews.Should().ContainSingle(r =>
            r.Comment == "Suurepärane juht!" && r.ReviewerName == "Liis");

        // Authenticated caller retains full reviewer name
        var authDriverSummary = await (await driver.GetAsync($"api/v1/Reviews/user/{passengerReview.RevieweeId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        authDriverSummary!.RecentReviews.Should().ContainSingle(r =>
            r.Comment == "Suurepärane juht!" && r.ReviewerName == "Liis Lepp");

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
            AcceptedPaymentMethods = ["Cash"],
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

    [Fact]
    public async Task Reviews_GetForUser_PaginatesAcrossPagesAndClampsOverflow()
    {
        using var driver = CreateClient();
        using var anon = CreateClient();

        var driverToken = await RegisterAsync(driver, $"rev-drv-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rand");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        Guid? driverUserId = null;
        var ratings = new[] { 5, 4, 3 };

        for (var i = 0; i < ratings.Length; i++)
        {
            using var passenger = CreateClient();
            var pToken = await RegisterAsync(passenger, $"rev-pas-{i}-{Guid.NewGuid():N}@rideshare.ee", $"P{i}", "Test");
            passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pToken);

            var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
                PersonCount = 1,
                Price = 10m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddHours(2 + i)
            });
            needResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

            var match = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" },
                AvailableSeatCount = 2,
                Price = 10m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            (await passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            await BackdateNeedAsync(need.Id, DateTime.UtcNow.AddHours(-(i + 2)));

            await Task.Delay(15);
            var revResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
            {
                TransportId = match.Id,
                Rating = ratings[i],
                Comment = $"Review {i + 1}"
            });
            revResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = await revResp.Content.ReadFromJsonAsync<ReviewModel>();
            driverUserId ??= created!.RevieweeId;

            // Counterpart also reviews so the review is revealed under double-blind rules
            (await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
            {
                TransportId = match.Id,
                Rating = 5,
                Comment = $"Driver review {i + 1}"
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Page 1 (pageSize=2) of 3 reviews
        var page1 = await (await anon.GetAsync($"api/v1/Reviews/user/{driverUserId}?page=1&pageSize=2"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        page1.Should().NotBeNull();
        page1!.AverageRating.Should().Be(4.0);
        page1.ReviewCount.Should().Be(3);
        page1.Page.Should().Be(1);
        page1.PageSize.Should().Be(2);
        page1.TotalCount.Should().Be(3);
        page1.TotalPages.Should().Be(2);
        page1.HasMore.Should().BeTrue();
        page1.RecentReviews.Should().HaveCount(2);

        // Page 2 (pageSize=2) returns the oldest 1 review with HasMore=false
        var page2 = await (await anon.GetAsync($"api/v1/Reviews/user/{driverUserId}?page=2&pageSize=2"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        page2!.AverageRating.Should().Be(4.0);
        page2.ReviewCount.Should().Be(3);
        page2.Page.Should().Be(2);
        page2.TotalCount.Should().Be(3);
        page2.HasMore.Should().BeFalse();
        page2.RecentReviews.Should().ContainSingle();

        var allIds = page1.RecentReviews.Concat(page2.RecentReviews).Select(r => r.Id).ToList();
        allIds.Should().HaveCount(3).And.OnlyHaveUniqueItems();

        // Overflow page & oversized pageSize clamp cleanly
        var overflow = await (await anon.GetAsync($"api/v1/Reviews/user/{driverUserId}?page=2147483647&pageSize=500"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        overflow!.PageSize.Should().Be(100);
        overflow.TotalCount.Should().Be(3);
        overflow.HasMore.Should().BeFalse();
        overflow.RecentReviews.Should().BeEmpty();
        overflow.AverageRating.Should().Be(4.0);
        overflow.ReviewCount.Should().Be(3);
    }

    [Fact]
    public async Task Reviews_ConcurrentDuplicateSubmission_ReturnsOneCreatedAndOneConflict()
    {
        using var passengerA = CreateClient();
        using var passengerB = CreateClient();
        using var driver = CreateClient();

        var passengerToken = await RegisterAsync(passengerA, $"rev-conc-p-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        var driverToken = await RegisterAsync(driver, $"rev-conc-d-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rand");

        passengerA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        passengerB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var matchId = await CreatePastAcceptedMatchAsync(passengerA, driver);

        var request = new CreateReviewRequest
        {
            TransportId = matchId,
            Rating = 5,
            Comment = "Concurrent review"
        };

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                passengerA.PostAsJsonAsync("api/v1/Reviews", request),
                passengerB.PostAsJsonAsync("api/v1/Reviews", request));
        }
        else
        {
            var r1 = await passengerA.PostAsJsonAsync("api/v1/Reviews", request);
            var r2 = await passengerB.PostAsJsonAsync("api/v1/Reviews", request);
            responses = [r1, r2];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var conflictResponse = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        var problem = await conflictResponse.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Title.Should().Be("You have already reviewed this ride.");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var persistedCount = await db.Reviews.CountAsync(r => r.TransportId == matchId && !r.IsDeleted);
        persistedCount.Should().Be(1);
    }

    [Fact]
    public async Task Reviews_SoftDeletedReview_AllowsCreatingReplacementReview()
    {
        using var passenger = CreateClient();
        using var driver = CreateClient();

        var passengerToken = await RegisterAsync(passenger, $"rev-sd-p-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        var driverToken = await RegisterAsync(driver, $"rev-sd-d-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rand");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var matchId = await CreatePastAcceptedMatchAsync(passenger, driver);

        var firstResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = matchId,
            Rating = 3,
            Comment = "First attempt"
        });
        firstResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstReview = await firstResp.Content.ReadFromJsonAsync<ReviewModel>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Reviews.SingleAsync(r => r.Id == firstReview!.Id);
            entity.SoftDelete(DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        var replacementResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = matchId,
            Rating = 5,
            Comment = "Updated review"
        });
        replacementResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Reviews_DoubleBlindReveal_HidesUnpublishedAcrossEndpoints_NotifiesCounterpart_AndRevealsOnSecondSubmissionOr14DaySweep()
    {
        using var passenger = CreateClient();
        using var driver = CreateClient();
        using var anon = CreateClient();

        var passengerToken = await RegisterAsync(passenger, $"dbl-p-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        var driverToken = await RegisterAsync(driver, $"dbl-d-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rand");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var driverProfile = await (await driver.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        var passengerProfile = await (await passenger.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        var driverId = driverProfile!.Id;
        var passengerId = passengerProfile!.Id;

        // Ride 1: passenger submits first -> unpublished, hidden across all public endpoints + reviewee export, notifies driver
        var match1Id = await CreatePastAcceptedMatchAsync(passenger, driver);
        var firstReviewResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1Id,
            Rating = 5,
            Comment = "Honest hidden review"
        });
        firstReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstReview = await firstReviewResp.Content.ReadFromJsonAsync<ReviewModel>();
        firstReview!.IsPublished.Should().BeFalse();
        firstReview.PublishedAt.Should().BeNull();

        // Driver creates an upcoming offer & passenger creates an upcoming need so listing projections can be checked
        var driverUpcomingOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "333CCC" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var passengerUpcomingNeed = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        // Verify hidden on: Reviews/user, public-profile, Account/Profile, TransportOffers list/detail/minRating, Transports/{id} Submitter, Driver ExportData
        var summaryBefore = await anon.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{driverId}");
        summaryBefore!.ReviewCount.Should().Be(0);
        summaryBefore.AverageRating.Should().BeNull();
        summaryBefore.RecentReviews.Should().BeEmpty();

        var publicBefore = await passenger.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{driverId}/public-profile");
        publicBefore!.ReviewCount.Should().Be(0);
        publicBefore.AverageRating.Should().BeNull();
        publicBefore.RecentReviews.Items.Should().BeEmpty();

        var ownProfileBefore = await driver.GetFromJsonAsync<UserProfile>("api/v1/Account/Profile");
        ownProfileBefore!.ReviewCount.Should().Be(0);
        ownProfileBefore.AverageRating.Should().BeNull();

        var offerListBefore = await anon.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?pageSize=50");
        offerListBefore!.Items.Should().ContainSingle(o => o.Id == driverUpcomingOffer!.Id && o.PosterReviewCount == 0 && o.PosterAverageRating == null);

        var minRatingOffers = await anon.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?minRating=4&pageSize=50");
        minRatingOffers!.Items.Should().NotContain(o => o.Id == driverUpcomingOffer!.Id);

        var offerDetailBefore = await anon.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{driverUpcomingOffer!.Id}");
        offerDetailBefore!.Poster!.ReviewCount.Should().Be(0);
        offerDetailBefore.Poster.AverageRating.Should().BeNull();

        var match1DetailBefore = await passenger.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{match1Id}");
        match1DetailBefore!.Submitter!.ReviewCount.Should().Be(0);
        match1DetailBefore.Submitter.AverageRating.Should().BeNull();

        var driverExportBefore = await driver.GetFromJsonAsync<AccountDataExportModel>("api/v1/Account/ExportData");
        driverExportBefore!.Reviews.Should().NotContain(r => r.Id == firstReview.Id);

        var passengerExportBefore = await passenger.GetFromJsonAsync<AccountDataExportModel>("api/v1/Account/ExportData");
        passengerExportBefore!.Reviews.Should().ContainSingle(r => r.Id == firstReview.Id && r.Direction == "Given");

        // Driver received notification inviting them to submit their review within 14 days
        var driverNotifs = await driver.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications");
        driverNotifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.counterpartReviewSubmitted"
            && n.RelatedTransportId == match1Id
            && n.LinkUrl == $"/my-schedule?reviewTransportId={match1Id}");

        // Counterpart (driver) submits second review -> atomically publishes BOTH reviews without notifying passenger
        var secondReviewResp = await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1Id,
            Rating = 4,
            Comment = "Great passenger too!"
        });
        secondReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondReview = await secondReviewResp.Content.ReadFromJsonAsync<ReviewModel>();
        secondReview!.IsPublished.Should().BeTrue();
        secondReview.PublishedAt.Should().NotBeNull();

        var passengerNotifsAfter = await passenger.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications");
        passengerNotifsAfter!.Items.Should().NotContain(n =>
            n.TemplateKey == "notification.counterpartReviewSubmitted"
            && n.RelatedTransportId == match1Id);

        // Both reviews are now public across all endpoints
        var driverSummaryAfter = await anon.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{driverId}");
        driverSummaryAfter!.ReviewCount.Should().Be(1);
        driverSummaryAfter.AverageRating.Should().Be(5.0);
        driverSummaryAfter.RecentReviews.Should().ContainSingle(r => r.Id == firstReview.Id && r.IsPublished);

        var passengerSummaryAfter = await anon.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{passengerId}");
        passengerSummaryAfter!.ReviewCount.Should().Be(1);
        passengerSummaryAfter.AverageRating.Should().Be(4.0);

        var offerListAfter = await anon.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?pageSize=50");
        offerListAfter!.Items.Should().ContainSingle(o => o.Id == driverUpcomingOffer.Id && o.PosterReviewCount == 1 && o.PosterAverageRating == 5.0);

        var needListAfter = await anon.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds?pageSize=50");
        needListAfter!.Items.Should().ContainSingle(n => n.Id == passengerUpcomingNeed!.Id && n.PosterReviewCount == 1 && n.PosterAverageRating == 4.0);

        var needDetailAfter = await anon.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{passengerUpcomingNeed!.Id}");
        needDetailAfter!.Poster!.ReviewCount.Should().Be(1);
        needDetailAfter.Poster.AverageRating.Should().Be(4.0);

        var match1DetailAfter = await passenger.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{match1Id}");
        match1DetailAfter!.Submitter!.ReviewCount.Should().Be(1);
        match1DetailAfter.Submitter.AverageRating.Should().Be(5.0);

        // Ride 2: passenger submits within window, then ride ages past 14 days -> RideCompletion sweep auto-publishes
        var match2Id = await CreatePastAcceptedMatchAsync(passenger, driver);
        var soloReviewResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match2Id,
            Rating = 3,
            Comment = "Revealed after 14 days"
        });
        soloReviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var soloReview = await soloReviewResp.Content.ReadFromJsonAsync<ReviewModel>();
        soloReview!.IsPublished.Should().BeFalse();

        // Running sweep while ride is < 14 days old does NOT publish soloReview
        var backgroundService = _factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();
        await backgroundService.RunSweepOnceAsync();

        var beforeExpirySummary = await anon.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{driverId}");
        beforeExpirySummary!.ReviewCount.Should().Be(1);

        // Age ride 2 StartAt beyond 14 days -> sweep publishes soloReview (average becomes (5+3)/2 = 4.0)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var match2 = await db.Transports.Include(t => t.TransportNeed).SingleAsync(t => t.Id == match2Id);
            match2.TransportNeed!.StartAt = DateTime.UtcNow.AddDays(-14).AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        await backgroundService.RunSweepOnceAsync();

        var afterExpirySummary = await anon.GetFromJsonAsync<UserRatingSummaryModel>($"api/v1/Reviews/user/{driverId}");
        afterExpirySummary!.ReviewCount.Should().Be(2);
        afterExpirySummary.AverageRating.Should().Be(4.0);
        afterExpirySummary.RecentReviews.Should().Contain(r => r.Id == soloReview.Id && r.IsPublished && r.PublishedAt != null);
    }

    [Fact]
    public async Task Reviews_GetForUser_ReturnsNotFoundForMissingDeletedOrLockedUser()
    {
        using var anon = CreateClient();
        using var targetClient = CreateClient();
        var targetToken = await RegisterAsync(
            targetClient,
            $"rev-deleted-{Guid.NewGuid():N}@rideshare.ee",
            "Peeter",
            "Puu");
        targetClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", targetToken);

        Guid targetUserId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            targetUserId = db.Users.Single(u => u.FirstName == "Peeter" && u.LastName == "Puu").Id;
        }

        // Missing user -> 404
        (await anon.GetAsync($"api/v1/Reviews/user/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Locked user -> 404
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == targetUserId);
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.MaxValue;
            await db.SaveChangesAsync();
        }
        (await anon.GetAsync($"api/v1/Reviews/user/{targetUserId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Unlock then soft-delete -> 404
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == targetUserId);
            user.LockoutEnd = null;
            await db.SaveChangesAsync();
        }
        (await anon.GetAsync($"api/v1/Reviews/user/{targetUserId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await targetClient.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anon.GetAsync($"api/v1/Reviews/user/{targetUserId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}