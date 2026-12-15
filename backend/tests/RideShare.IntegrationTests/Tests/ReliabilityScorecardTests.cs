using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ReliabilityScorecardTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ReliabilityScorecardTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<(HttpClient Client, Guid UserId)> CreateUserClientAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string firstName,
        string lastName,
        bool emailConfirmed = false)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        if (emailConfirmed)
        {
            user.EmailConfirmed = true;
            await db.SaveChangesAsync();
        }

        return (client, user.Id);
    }

    [Fact]
    public async Task ReliabilityScorecard_ComputesRoleSplitCancellationsResponseSpeedAndReviewContext_WithoutPenalizingCascades()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        var (subject, subjectId) = await CreateUserClientAsync(
            factory,
            $"subject-{Guid.NewGuid():N}@rideshare.ee",
            "Kertu",
            "Karu",
            emailConfirmed: true);
        using var _s = subject;

        var (other1, other1Id) = await CreateUserClientAsync(
            factory,
            $"other1-{Guid.NewGuid():N}@rideshare.ee",
            "Peeter",
            "Paju",
            emailConfirmed: true);
        using var _o1 = other1;

        var (other2, other2Id) = await CreateUserClientAsync(
            factory,
            $"other2-{Guid.NewGuid():N}@rideshare.ee",
            "Anu",
            "Aas",
            emailConfirmed: true);
        using var _o2 = other2;

        // 1. Subject completes 2 rides as Driver (via offers responded to at 10 min and 30 min -> median 20 min)
        var offer1 = await (await subject.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Salajane 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Salajane 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var req1 = await (await other1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await subject.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var req2 = await (await other2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await subject.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Before reaching 3 resolved accepted matches, completion rate must remain null
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var o = await db.TransportOffer.SingleAsync(x => x.Id == offer1.Id);
            o.StartAt = DateTime.UtcNow.AddHours(-4);
            var t1 = await db.Transports.SingleAsync(t => t.Id == req1.Id);
            var t2 = await db.Transports.SingleAsync(t => t.Id == req2.Id);
            t1.Complete();
            db.Entry(t1).Property(x => x.RespondedAt).CurrentValue = t1.CreatedAt.AddMinutes(10);
            t2.Complete();
            db.Entry(t2).Property(x => x.RespondedAt).CurrentValue = t2.CreatedAt.AddMinutes(30);
            await db.SaveChangesAsync();
        }

        var belowThresholdProfile = await (await other1.GetAsync($"api/v1/Users/{subjectId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        belowThresholdProfile!.DriverCompletedRidesCount.Should().Be(2);
        belowThresholdProfile.PassengerCompletedRidesCount.Should().Be(0);
        belowThresholdProfile.ReliableCompletionRatePercent.Should().BeNull();
        belowThresholdProfile.MedianResponseMinutes.Should().Be(20);

        // 2. Subject completes 1 ride as Passenger (offer posted by other1) -> total 3 completed
        var otherOffer = await (await other1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Salajane 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Salajane 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var pasReq = await (await subject.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{otherOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await other1.PostAsync($"api/v1/Transports/{pasReq!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var o = await db.TransportOffer.SingleAsync(x => x.Id == otherOffer.Id);
            o.StartAt = DateTime.UtcNow.AddHours(-2);
            var t = await db.Transports.SingleAsync(x => x.Id == pasReq.Id);
            t.Complete();
            await db.SaveChangesAsync();
        }

        // 3. Reviews for subject (1 as Driver, 1 as Passenger) -> verify ReviewModel includes RevieweeRole & city pair without street address
        (await other1.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = req1.Id,
            Rating = 5,
            Comment = "Suurepärane juht"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subject.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = req1.Id,
            Rating = 5,
            Comment = "Hea reisija"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await other1.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pasReq.Id,
            Rating = 4,
            Comment = "Meeldiv reisija"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subject.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = pasReq.Id,
            Rating = 5,
            Comment = "Hea juht"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 4. Subject does:
        //    a) 1 late cancellation on an Accepted match (<24h before StartAt)
        //    b) 1 withdrawal of a Submitted (never accepted) match (<24h) -> must NOT count as AcceptedCancellationCount or LateCancellationCount
        //    c) 1 historical accepted cancellation >90 days ago -> counts toward ReliableCompletionRatePercent, NOT rolling 90d counts
        //    d) 1 ad deletion cascade on other1's deleted offer where subject was passenger -> victim must NOT be penalized
        var lateOffer = await (await subject.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 10" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Kesk 10" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(6)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var lateMatch = await (await other1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{lateOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await subject.PostAsync($"api/v1/Transports/{lateMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await subject.PostAsJsonAsync($"api/v1/Transports/{lateMatch.Id}/cancel", new CancelTransportRequest { Reason = "Auto rike" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Submitted withdrawal <24h
        var submittedOffer = await (await other1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 11" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 11" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(4)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var submittedMatch = await (await subject.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{submittedOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 11m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await subject.PostAsJsonAsync($"api/v1/Transports/{submittedMatch!.Id}/cancel", new CancelTransportRequest { Reason = "Muutus" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Old (>90d) accepted cancellation by subject (seeded via creating and backdating CancelledAt)
        var oldMatch = await (await other2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{lateOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await subject.PostAsync($"api/v1/Transports/{oldMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await subject.PostAsJsonAsync($"api/v1/Transports/{oldMatch.Id}/cancel", new CancelTransportRequest { Reason = "Vana tühistamine" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Victim cascade: other1 deletes an offer where subject had an accepted match -> must NOT penalize subject
        var cascadeOffer = await (await other1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(8)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var cascadeMatch = await (await subject.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{cascadeOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await other1.PostAsync($"api/v1/Transports/{cascadeMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other1.DeleteAsync($"api/v1/TransportOffers/{cascadeOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var oldTransport = await db.Transports.SingleAsync(t => t.Id == oldMatch.Id);
            db.Entry(oldTransport).Property(x => x.CancelledAt).CurrentValue = DateTime.UtcNow.AddDays(-95);
            db.Entry(oldTransport).Property(x => x.IsLateCancellation).CurrentValue = false;

            // Normalize RespondedAt on lateMatch & oldMatch so median response latency remains deterministic (10, 30, 0, 0 -> median 5)
            // Let's set all 4 RespondedAt explicitly: 10, 20, 30, 40 -> median = 25
            var lateTr = await db.Transports.SingleAsync(t => t.Id == lateMatch.Id);
            db.Entry(lateTr).Property(x => x.RespondedAt).CurrentValue = lateTr.CreatedAt.AddMinutes(20);
            db.Entry(oldTransport).Property(x => x.RespondedAt).CurrentValue = oldTransport.CreatedAt.AddMinutes(40);

            var cascadedTr = await db.Transports.SingleAsync(t => t.Id == cascadeMatch.Id);
            cascadedTr.Status.Should().Be(ETransportStatus.Cancelled);
            cascadedTr.CancelledByUserId.Should().Be(other1Id, "ad-deletion cascade must attribute cancellation to listing owner, not victim");
            cascadedTr.CancelledAt.Should().NotBeNull();
            cascadedTr.IsLateCancellation.Should().BeTrue("deleting an offer <24h before departure with an accepted match is a late cancellation");

            await db.SaveChangesAsync();
        }

        var other1Profile = await (await subject.GetAsync($"api/v1/Users/{other1Id}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        other1Profile!.AcceptedCancellationCount.Should().Be(1);
        other1Profile.LateCancellationCount.Should().Be(1);

        // Verify PublicUserProfileModel
        // Completed = 3 (2 driver + 1 passenger), Accepted cancellations all-time = 2 (1 recent late + 1 >90d old), NoShow = 0
        // ReliableCompletionRatePercent = 3 / (3 + 2) * 100 = 60.0
        // Rolling 90d AcceptedCancellationCount = 1, LateCancellationCount = 1
        // MedianResponseMinutes = median(10, 20, 30, 40) = 25
        var profile = await (await other1.GetAsync($"api/v1/Users/{subjectId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        profile.Should().NotBeNull();
        profile!.CompletedRidesCount.Should().Be(3);
        profile.DriverCompletedRidesCount.Should().Be(2);
        profile.PassengerCompletedRidesCount.Should().Be(1);
        profile.AcceptedCancellationCount.Should().Be(1);
        profile.LateCancellationCount.Should().Be(1);
        profile.ReliableCompletionRatePercent.Should().Be(60.0);
        profile.MedianResponseMinutes.Should().Be(25);

        // Verify ReviewModel context on both public-profile and /Reviews/user/{userId}
        profile.RecentReviews.Items.Should().HaveCount(2);
        profile.RecentReviews.Items.Should().ContainSingle(r =>
            r.RevieweeRole == "Driver" && r.OriginCity == "Tallinn" && r.DestinationCity == "Tartu");
        profile.RecentReviews.Items.Should().ContainSingle(r =>
            r.RevieweeRole == "Passenger" && r.OriginCity == "Pärnu" && r.DestinationCity == "Tallinn");

        var rawProfileJson = await (await other1.GetAsync($"api/v1/Users/{subjectId}/public-profile")).Content.ReadAsStringAsync();
        rawProfileJson.Should().NotContain("Salajane 1");
        rawProfileJson.Should().NotContain("Salajane 3");

        var reviewsSummary = await (await other1.GetAsync($"api/v1/Reviews/user/{subjectId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        reviewsSummary!.RecentReviews.Should().ContainSingle(r =>
            r.RevieweeRole == "Driver" && r.OriginCity == "Tallinn" && r.DestinationCity == "Tartu");

        // Verify PosterContactModel on ad detail, TransportAdListModel on list/latest, and Submitter on TransportMatchModel
        var activeOffer = await (await subject.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 20" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 20" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        activeOffer!.Poster.Should().NotBeNull();
        activeOffer.Poster!.DriverCompletedRidesCount.Should().Be(2);
        activeOffer.Poster.PassengerCompletedRidesCount.Should().Be(1);
        activeOffer.Poster.AcceptedCancellationCount.Should().Be(1);
        activeOffer.Poster.LateCancellationCount.Should().Be(1);
        activeOffer.Poster.ReliableCompletionRatePercent.Should().Be(60.0);
        activeOffer.Poster.MedianResponseMinutes.Should().Be(25);

        var offersList = await (await other1.GetAsync("api/v1/TransportOffers?pageSize=20"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        var listedOffer = offersList!.Items.Single(x => x.Id == activeOffer.Id);
        listedOffer.DriverCompletedRidesCount.Should().Be(2);
        listedOffer.PassengerCompletedRidesCount.Should().Be(1);
        listedOffer.AcceptedCancellationCount.Should().Be(1);
        listedOffer.LateCancellationCount.Should().Be(1);
        listedOffer.ReliableCompletionRatePercent.Should().Be(60.0);
        listedOffer.MedianResponseMinutes.Should().Be(25);

        // Also check match submitter reliability metrics (subject submits on other1's active need)
        var activeNeed = await (await other1.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 30" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 30" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var matchOnNeed = await (await subject.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{activeNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 14m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        matchOnNeed!.Submitter.Should().NotBeNull();
        matchOnNeed.Submitter!.DriverCompletedRidesCount.Should().Be(2);
        matchOnNeed.Submitter.LateCancellationCount.Should().Be(1);
        matchOnNeed.Submitter.MedianResponseMinutes.Should().Be(25);

        // Verify minRating and verifiedEmailOnly filters on TransportOffers & TransportNeeds
        var unverifiedOffer = await (await other2.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 40" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 40" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Opel", Model = "Astra", Number = "333CCC" },
            AvailableSeatCount = 2,
            Price = 9m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(7)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var unverifiedNeed = await (await other2.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 50" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 50" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(7)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var subjectNeed = await (await subject.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 51" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 51" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(7)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        // Unconfirm other2 (simulating an email change after posting) to verify trust filter excludes unverified posters
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var other2User = await db.Users.SingleAsync(u => u.Id == other2Id);
            other2User.EmailConfirmed = false;
            await db.SaveChangesAsync();
        }

        var verifiedOffers = await (await other1.GetAsync("api/v1/TransportOffers?verifiedEmailOnly=true&pageSize=20"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        verifiedOffers!.Items.Should().Contain(x => x.Id == activeOffer.Id);
        verifiedOffers.Items.Should().NotContain(x => x.Id == unverifiedOffer!.Id);

        // Subject has average rating 4.5 (5 + 4), other1 has 0 reviews
        var highRatedOffers = await (await other1.GetAsync("api/v1/TransportOffers?minRating=4.5&pageSize=20"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        highRatedOffers!.Items.Should().Contain(x => x.Id == activeOffer.Id);
        highRatedOffers.Items.Should().NotContain(x => x.Id == unverifiedOffer!.Id);

        var filteredNeeds = await (await other1.GetAsync("api/v1/TransportNeeds?verifiedEmailOnly=true&minRating=4.0&pageSize=20"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        filteredNeeds!.Items.Should().Contain(x => x.Id == subjectNeed!.Id);
        filteredNeeds.Items.Should().NotContain(x => x.Id == unverifiedNeed!.Id);

        var invalidMinRatingResp = await other1.GetAsync("api/v1/TransportOffers?minRating=5.5");
        invalidMinRatingResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DeletingOfferOrRecurringSeries_RecordsLateCancellationAccountabilityReasonAndNotifications()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        var (driverClient, driverId) = await CreateUserClientAsync(
            factory,
            $"del-drv-{Guid.NewGuid():N}@rideshare.ee",
            "Jaan",
            "Juhataja",
            emailConfirmed: true);
        using var _d = driverClient;

        var (p1Client, p1Id) = await CreateUserClientAsync(
            factory,
            $"del-p1-{Guid.NewGuid():N}@rideshare.ee",
            "Mari",
            "Maasikas",
            emailConfirmed: true);
        using var _p1 = p1Client;

        var (p2Client, p2Id) = await CreateUserClientAsync(
            factory,
            $"del-p2-{Guid.NewGuid():N}@rideshare.ee",
            "Kalle",
            "Kask",
            emailConfirmed: true);
        using var _p2 = p2Client;

        // Seed 2 completed rides for driver so completion rate reaches threshold once cancellations occur
        var completedOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111VVV" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var comp1 = await (await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{completedOffer!.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{comp1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var comp2 = await (await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{completedOffer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{comp2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var o = await db.TransportOffer.SingleAsync(x => x.Id == completedOffer.Id);
            o.StartAt = DateTime.UtcNow.AddHours(-3);
            (await db.Transports.SingleAsync(t => t.Id == comp1.Id)).Complete();
            (await db.Transports.SingleAsync(t => t.Id == comp2.Id)).Complete();
            await db.SaveChangesAsync();
        }

        // 1. Single offer <24h away: P1 Accepted, P2 Submitted -> delete with custom reason
        var lateOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111VVV" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(6)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var lateAccepted = await (await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{lateOffer!.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 10m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{lateAccepted!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var lateSubmitted = await (await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{lateOffer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 10m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        // Verify /mine exposes ActiveMatchCount on TransportAdListModel
        var myOffersPage = await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine");
        myOffersPage!.Items.Single(x => x.Id == lateOffer.Id).ActiveMatchCount.Should().Be(2);

        // Over-long reason (>300 chars) is rejected with 400 ValidationProblemDetails
        var invalidDeleteReq = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/TransportOffers/{lateOffer.Id}")
        {
            Content = JsonContent.Create(new CancelTransportRequest { Reason = new string('x', 301) })
        };
        (await driverClient.SendAsync(invalidDeleteReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid delete with custom reason
        var deleteOfferReq = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/TransportOffers/{lateOffer.Id}")
        {
            Content = JsonContent.Create(new CancelTransportRequest { Reason = "Vehicle breakdown" })
        };
        (await driverClient.SendAsync(deleteOfferReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var acc = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == lateAccepted.Id);
            acc.Status.Should().Be(ETransportStatus.Cancelled);
            acc.CancelledByUserId.Should().Be(driverId);
            acc.CancelledAt.Should().NotBeNull();
            acc.IsLateCancellation.Should().BeTrue();
            acc.WasAccepted.Should().BeTrue();
            acc.CancellationReason.Should().Be("Vehicle breakdown");

            var sub = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == lateSubmitted!.Id);
            sub.Status.Should().Be(ETransportStatus.Cancelled);
            sub.CancelledByUserId.Should().Be(driverId);
            sub.CancelledAt.Should().NotBeNull();
            sub.IsLateCancellation.Should().BeFalse("Submitted matches cannot be late cancellations");
            sub.WasAccepted.Should().BeFalse();
            sub.CancellationReason.Should().Be("Vehicle breakdown");
        }

        // Verify passengers received cancellation notification containing the driver's reason
        var p1Notifs = await p1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications");
        p1Notifs!.Items.Should().Contain(n =>
            n.RelatedTransportId == lateAccepted.Id
            && n.Type == "MatchCancelled"
            && n.Body.Contains("Vehicle breakdown", StringComparison.Ordinal));

        // 2. Recurring offer series with mixed <24h and >24h occurrences -> delete schedule with reason
        var occ1Start = DateTime.UtcNow.AddHours(8);
        var occ2Start = DateTime.UtcNow.AddDays(5);
        var seriesPrimary = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111VVV" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = occ1Start,
            RecurrenceDates = [occ2Start],
            ScheduleName = "Weekly commute"
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var scheduleId = seriesPrimary!.ScheduleId!.Value;

        var driverOffers = await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?pageSize=20");
        var seriesItems = driverOffers!.Items.Where(i => i.ScheduleId == scheduleId).ToList();
        seriesItems.Should().HaveCount(2);
        var occ1Id = seriesItems.Single(i => i.Id == seriesPrimary.Id).Id;
        var occ2Id = seriesItems.Single(i => i.Id != seriesPrimary.Id).Id;

        var occ1Match = await (await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{occ1Id}", new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{occ1Match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var occ2Match = await (await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{occ2Id}", new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{occ2Match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var deleteScheduleReq = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/TransportOffers/schedule/{scheduleId}")
        {
            Content = JsonContent.Create(new CancelTransportRequest { Reason = "Trip series cancelled" })
        };
        (await driverClient.SendAsync(deleteScheduleReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m1 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == occ1Match.Id);
            m1.Status.Should().Be(ETransportStatus.Cancelled);
            m1.CancelledByUserId.Should().Be(driverId);
            m1.CancelledAt.Should().NotBeNull();
            m1.IsLateCancellation.Should().BeTrue();
            m1.CancellationReason.Should().Be("Trip series cancelled");

            var m2 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == occ2Match.Id);
            m2.Status.Should().Be(ETransportStatus.Cancelled);
            m2.CancelledByUserId.Should().Be(driverId);
            m2.CancelledAt.Should().NotBeNull();
            m2.IsLateCancellation.Should().BeFalse();
            m2.CancellationReason.Should().Be("Trip series cancelled");
        }

        // Driver scorecard: 2 completed + 3 accepted cancellations (lateAccepted + occ1Match + occ2Match), 2 late (lateAccepted + occ1Match)
        // ReliableCompletionRatePercent = 2 / (2 + 3) * 100 = 40.0
        var driverProfile = await p1Client.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{driverId}/public-profile");
        driverProfile!.CompletedRidesCount.Should().Be(2);
        driverProfile.AcceptedCancellationCount.Should().Be(3);
        driverProfile.LateCancellationCount.Should().Be(2);
        driverProfile.ReliableCompletionRatePercent.Should().Be(40.0);

        // Victims (P1 and P2) must not be penalized
        var p1Profile = await driverClient.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{p1Id}/public-profile");
        p1Profile!.AcceptedCancellationCount.Should().Be(0);
        p1Profile.LateCancellationCount.Should().Be(0);
        var p2Profile = await driverClient.GetFromJsonAsync<PublicUserProfileModel>($"api/v1/Users/{p2Id}/public-profile");
        p2Profile!.AcceptedCancellationCount.Should().Be(0);
        p2Profile.LateCancellationCount.Should().Be(0);

        // 3. TransportNeed delete with optional reason + <24h accepted match accountability
        var need = await (await p1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 10" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 10" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(5)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var needOffer = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111VVV" },
            AvailableSeatCount = 2,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await p1Client.PostAsync($"api/v1/Transports/{needOffer!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var myNeedsPage = await p1Client.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine");
        myNeedsPage!.Items.Single(x => x.Id == need.Id).ActiveMatchCount.Should().Be(1);

        var deleteNeedReq = new HttpRequestMessage(HttpMethod.Delete, $"api/v1/TransportNeeds/{need.Id}")
        {
            Content = JsonContent.Create(new CancelTransportRequest { Reason = "Plans changed" })
        };
        (await p1Client.SendAsync(deleteNeedReq)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == needOffer.Id);
            m.Status.Should().Be(ETransportStatus.Cancelled);
            m.CancelledByUserId.Should().Be(p1Id);
            m.CancelledAt.Should().NotBeNull();
            m.IsLateCancellation.Should().BeTrue();
            m.CancellationReason.Should().Be("Plans changed");
        }

        var driverNotifs = await driverClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications");
        driverNotifs!.Items.Should().Contain(n =>
            n.RelatedTransportId == needOffer.Id
            && n.Type == "MatchCancelled"
            && n.Body.Contains("Plans changed", StringComparison.Ordinal));
    }
}