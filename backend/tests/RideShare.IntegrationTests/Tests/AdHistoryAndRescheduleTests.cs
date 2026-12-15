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
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AdHistoryAndRescheduleTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AdHistoryAndRescheduleTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "History",
            LastName = "Tester"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);
        return client;
    }

    private static CreateUpdateLocationModel MakeLocation(string city, string address) => new()
    {
        Country = "Estonia",
        City = city,
        Address = address
    };

    [Fact]
    public async Task MyTransportNeeds_StatusFilter_ReturnsActivePastAndAllWithoutLeakingOtherUsersOrPublic()
    {
        var owner = await CreateAuthenticatedClientAsync($"hist_need_owner_{Guid.NewGuid():N}@test.com");
        var other = await CreateAuthenticatedClientAsync($"hist_need_other_{Guid.NewGuid():N}@test.com");

        // Owner creates two needs, then we backdate one directly in DB so it is expired
        var activeResp = await owner.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 1,
            Price = 10,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3),
            StartLocation = MakeLocation("Tallinn", "Viru 1"),
            DestinationLocation = MakeLocation("Tartu", "Raekoja 1")
        });
        activeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var activeNeed = await activeResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var expiredResp = await owner.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 2,
            Price = 15,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4),
            StartLocation = MakeLocation("Pärnu", "Rüütli 1"),
            DestinationLocation = MakeLocation("Tallinn", "Narva mnt 5")
        });
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var expiredNeed = await expiredResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Other user also has an expired need
        var otherResp = await other.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 1,
            Price = 8,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5),
            StartLocation = MakeLocation("Narva", "Peetri 1"),
            DestinationLocation = MakeLocation("Tallinn", "Estonia 1")
        });
        otherResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherExpiredNeed = await otherResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ownerEntity = await db.TransportNeed.SingleAsync(x => x.Id == expiredNeed!.Id);
            ownerEntity.StartAt = DateTime.UtcNow.AddDays(-2);
            var otherEntity = await db.TransportNeed.SingleAsync(x => x.Id == otherExpiredNeed!.Id);
            otherEntity.StartAt = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }

        // Default /mine -> active only
        var defaultMine = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine");
        defaultMine!.Items.Select(x => x.Id).Should().Contain(activeNeed!.Id);
        defaultMine.Items.Select(x => x.Id).Should().NotContain(expiredNeed!.Id);
        defaultMine.Items.Select(x => x.Id).Should().NotContain(otherExpiredNeed!.Id);

        // /mine?status=past -> owner's expired ad only
        var pastMine = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=past");
        pastMine!.Items.Select(x => x.Id).Should().Contain(expiredNeed.Id);
        pastMine.Items.Select(x => x.Id).Should().NotContain(activeNeed.Id);
        pastMine.Items.Select(x => x.Id).Should().NotContain(otherExpiredNeed.Id);

        // /mine?status=all -> both owner ads, never other user's ad
        var allMine = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=all");
        allMine!.Items.Select(x => x.Id).Should().Contain(activeNeed.Id);
        allMine.Items.Select(x => x.Id).Should().Contain(expiredNeed.Id);
        allMine.Items.Select(x => x.Id).Should().NotContain(otherExpiredNeed.Id);

        // Public listing must never contain expired ads
        var publicList = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds?page=1&pageSize=100");
        publicList!.Items.Select(x => x.Id).Should().NotContain(expiredNeed.Id);
        publicList.Items.Select(x => x.Id).Should().NotContain(otherExpiredNeed.Id);

        // Editing an already-departed need is rejected with 409 Conflict; rescheduling an active need succeeds
        expiredNeed.StartAt = DateTime.UtcNow.AddDays(6);
        var departedPutResp = await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{expiredNeed.Id}", expiredNeed);
        departedPutResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var pastAfter = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=past");
        pastAfter!.Items.Select(x => x.Id).Should().Contain(expiredNeed.Id);

        var activeDetail = await owner.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{activeNeed.Id}");
        activeDetail!.StartAt = DateTime.UtcNow.AddDays(6);
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{activeNeed.Id}", activeDetail))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var activeAfter = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=active");
        activeAfter!.Items.Select(x => x.Id).Should().Contain(activeNeed.Id);
    }

    [Fact]
    public async Task MyTransportOffers_StatusFilterAndReschedule_ReactivatesExpiredOffer()
    {
        var owner = await CreateAuthenticatedClientAsync($"hist_offer_owner_{Guid.NewGuid():N}@test.com");

        var createResp = await owner.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 3,
            Price = 12,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2),
            StartLocation = MakeLocation("Tallinn", "Viru 2"),
            DestinationLocation = MakeLocation("Viljandi", "Lossi 1"),
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Toyota",
                Model = "Corolla",
                Number = "999TST"
            }
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Expire the offer in DB and capture original CreatedAt
        DateTime createdAtBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportOffer.SingleAsync(x => x.Id == offer!.Id);
            createdAtBefore = entity.CreatedAt;
            entity.StartAt = DateTime.UtcNow.AddHours(-3);
            await db.SaveChangesAsync();
        }

        var pastOffers = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=past");
        pastOffers!.Items.Select(x => x.Id).Should().Contain(offer!.Id);

        var activeOffersBefore = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=active");
        activeOffersBefore!.Items.Select(x => x.Id).Should().NotContain(offer.Id);

        // Updating an already-departed offer is rejected with 409 Conflict
        offer.StartAt = DateTime.UtcNow.AddDays(7);
        var putResp = await owner.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", offer);
        putResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entityAfter = await db.TransportOffer.AsNoTracking().SingleAsync(x => x.Id == offer.Id);
            entityAfter.CreatedAt.Should().BeCloseTo(createdAtBefore, TimeSpan.FromSeconds(1));
        }

        var pastAfter = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=past");
        pastAfter!.Items.Select(x => x.Id).Should().Contain(offer.Id);

        var activeAfter = await owner.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=active");
        activeAfter!.Items.Select(x => x.Id).Should().NotContain(offer.Id);

        // Invalid status query parameter on /mine returns 400 ValidationProblemDetails
        var invalidNeedStatusResp = await owner.GetAsync("api/v1/TransportNeeds/mine?status=invalid");
        invalidNeedStatusResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidNeedStatusResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var invalidNeedStatusProblem = await invalidNeedStatusResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        invalidNeedStatusProblem!.Errors.Should().ContainKey("status");

        var invalidOfferStatusResp = await owner.GetAsync("api/v1/TransportOffers/mine?status=bogus");
        invalidOfferStatusResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidOfferStatusResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var invalidOfferStatusProblem = await invalidOfferStatusResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        invalidOfferStatusProblem!.Errors.Should().ContainKey("status");
    }

    [Fact]
    public async Task MyAds_PopulatesPendingRequestCountAndUnreadMessageCount_WithoutLeakingToPublicAds()
    {
        var driver = await CreateAuthenticatedClientAsync($"myads_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync($"myads_pas_{Guid.NewGuid():N}@test.com");

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3),
            StartLocation = MakeLocation("Tallinn", "Viru 1"),
            DestinationLocation = MakeLocation("Tartu", "Raekoja 1"),
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111MYA" }
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 1,
            Price = 12,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4),
            StartLocation = MakeLocation("Pärnu", "Rüütli 1"),
            DestinationLocation = MakeLocation("Tallinn", "Viru 2")
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Passenger requests driver's offer and sends 2 unread messages
        var reqMatch = (await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{reqMatch.Id}/messages", new SendChatMessageRequest { Content = "Tere 1" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{reqMatch.Id}/messages", new SendChatMessageRequest { Content = "Tere 2" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Driver offers on passenger's need and sends 1 unread message
        var offerMatch = (await (await driver.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                AvailableSeatCount = 2,
                Price = 12,
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111MYA" }
            })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driver.PostAsJsonAsync($"api/v1/Transports/{offerMatch.Id}/messages", new SendChatMessageRequest { Content = "Saabun" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Owner /mine endpoints include accurate counts
        var myOffers = await driver.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine");
        var myOfferItem = myOffers!.Items.Single(i => i.Id == offer.Id);
        myOfferItem.PendingRequestCount.Should().Be(1);
        myOfferItem.UnreadMessageCount.Should().Be(2);

        var myNeeds = await passenger.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine");
        var myNeedItem = myNeeds!.Items.Single(i => i.Id == need.Id);
        myNeedItem.PendingRequestCount.Should().Be(1);
        myNeedItem.UnreadMessageCount.Should().Be(1);

        // Public endpoints never expose pending/unread counts
        var publicOffers = await passenger.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?page=1&pageSize=50");
        var pubOffer = publicOffers!.Items.Single(i => i.Id == offer.Id);
        pubOffer.PendingRequestCount.Should().Be(0);
        pubOffer.UnreadMessageCount.Should().Be(0);

        var publicNeeds = await driver.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds?page=1&pageSize=50");
        var pubNeed = publicNeeds!.Items.Single(i => i.Id == need.Id);
        pubNeed.PendingRequestCount.Should().Be(0);
        pubNeed.UnreadMessageCount.Should().Be(0);
    }
}