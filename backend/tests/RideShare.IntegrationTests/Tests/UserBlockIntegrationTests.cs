using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class UserBlockIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public UserBlockIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(HttpClient Client, Guid UserId)> CreateAuthenticatedUserAsync(
        string emailPrefix,
        string firstName,
        string lastName)
    {
        var client = CreateClient();
        var email = $"{emailPrefix}-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = "+372 5300 0001"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = db.Users.Single(u => u.Email == email);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();

        return (client, user.Id);
    }

    [Fact]
    public async Task BlockEndpoints_RequireAuthentication_AndValidateTargets()
    {
        using var anon = CreateClient();
        (await anon.GetAsync("api/v1/Account/Blocks")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.DeleteAsync($"api/v1/Account/Blocks/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (alice, aliceId) = await CreateAuthenticatedUserAsync("blk-val-a", "Alice", "Tamm");
        using var _a = alice;

        // Empty Guid -> 400
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = Guid.Empty }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Self-block -> 400
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = aliceId }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Non-existent user -> 404
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Unblock non-existent -> 404
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task BlockAndUnblock_Lifecycle_EnforcesIdorAndReblock()
    {
        var (alice, _) = await CreateAuthenticatedUserAsync("blk-life-a", "Alice", "Mets");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-life-b", "Bob", "Kivi");
        var (charlie, _) = await CreateAuthenticatedUserAsync("blk-life-c", "Charlie", "Kask");
        using var _a = alice;
        using var _b = bob;
        using var _c = charlie;

        // Block Bob -> 201 Created
        var blockResp = await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId });
        blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var blocked = await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>();
        blocked.Should().NotBeNull();
        blocked!.BlockedUserId.Should().Be(bobId);
        blocked.FirstName.Should().Be("Bob");
        blocked.LastName.Should().Be("Kivi");

        // Duplicate block -> 409 Conflict
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // List blocks returns Bob for Alice and empty for Charlie
        var aliceList = await (await alice.GetAsync("api/v1/Account/Blocks?page=1&pageSize=10"))
            .Content.ReadFromJsonAsync<PagedResult<BlockedUserModel>>();
        aliceList!.Items.Should().ContainSingle(x => x.BlockedUserId == bobId);
        aliceList.TotalCount.Should().Be(1);

        var charlieList = await (await charlie.GetAsync("api/v1/Account/Blocks"))
            .Content.ReadFromJsonAsync<PagedResult<BlockedUserModel>>();
        charlieList!.Items.Should().BeEmpty();

        // IDOR: Charlie cannot unblock Bob on Alice's behalf
        (await charlie.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Alice unblocks Bob -> 204 NoContent
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterUnblock = await (await alice.GetAsync("api/v1/Account/Blocks"))
            .Content.ReadFromJsonAsync<PagedResult<BlockedUserModel>>();
        afterUnblock!.Items.Should().BeEmpty();

        // Re-blocking Bob succeeds (soft-deleted previous entry does not block new block)
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task BlockingUser_PreventsOffersRequestsAndChatMessages_AndUnblockingRestoresAccess()
    {
        var (alice, aliceId) = await CreateAuthenticatedUserAsync("blk-enf-a", "Alice", "Paju");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-enf-b", "Bob", "Saar");
        using var _a = alice;
        using var _b = bob;

        // Alice posts a ride need (needBeforeBlock) and a ride offer (offer1)
        var need1Resp = await alice.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        need1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need1 = await need1Resp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var need2Resp = await alice.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        need2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need2 = await need2Resp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await alice.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Narva 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "555AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Before blocking: Bob submits an offer on need1 and Alice accepts it (creates an accepted match for chat testing)
        var matchResp = await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need1!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await alice.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Bob can send a chat message before being blocked
        (await bob.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest { Content = "Tere!" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Alice blocks Bob -> returns HasUpcomingAcceptedRide = true because accepted match exists
        var blockResp = await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId });
        blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!.HasUpcomingAcceptedRide.Should().BeTrue();

        // Bob is immediately forbidden from offering on need2
        (await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Bob is immediately forbidden from requesting a seat on offer
        (await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Bob is immediately forbidden from sending chat messages on the existing match
        (await bob.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest { Content = "Kas oled seal?" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Alice is also prevented from messaging Bob while blocking him, though chat history remains readable
        (await alice.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest { Content = "Ping" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await alice.GetAsync($"api/v1/Transports/{match.Id}/messages")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/Transports/{match.Id}/messages")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify schedule exposes CounterpartUserId for chat blocking in UI
        var aliceSchedule = await (await alice.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>();
        aliceSchedule!.Items.Should().ContainSingle(s => s.Id == match.Id && s.CounterpartUserId == bobId);
        var bobSchedule = await (await bob.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>();
        bobSchedule!.Items.Should().ContainSingle(s => s.Id == match.Id && s.CounterpartUserId == aliceId);

        // Alice unblocks Bob -> Bob can immediately offer, request seats, and chat again
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need2.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await bob.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest { Content = "Aitäh!" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task BlockingUser_HidesListingsBilaterallyAcrossBrowseAndLatestFeeds()
    {
        var (alice, _) = await CreateAuthenticatedUserAsync("blk-disc-a", "Alice", "Oja");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-disc-b", "Bob", "Kivi");
        var (carol, _) = await CreateAuthenticatedUserAsync("blk-disc-c", "Carol", "Mets");
        using var _a = alice;
        using var _b = bob;
        using var _c = carol;

        var aliceNeedResp = await alice.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        aliceNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var aliceNeed = (await aliceNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var bobOfferResp = await bob.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Narva 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V70", Number = "777AAA" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        bobOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bobOffer = (await bobOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Alice blocks Bob -> bilateral exclusion in browse & latest feeds
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Alice does not see Bob's offer in paged offers or latest ads
        var aliceOffers = await (await alice.GetAsync("api/v1/TransportOffers?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        aliceOffers!.Items.Should().NotContain(x => x.Id == bobOffer.Id);

        var aliceLatest = await (await alice.GetAsync("api/v1/Transports/Latest?count=50"))
            .Content.ReadFromJsonAsync<List<TransportAdListModel>>();
        aliceLatest!.Should().NotContain(x => x.Id == bobOffer.Id);

        // Bob (the blocked user) does not see Alice's need in paged needs or latest ads
        var bobNeeds = await (await bob.GetAsync("api/v1/TransportNeeds?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        bobNeeds!.Items.Should().NotContain(x => x.Id == aliceNeed.Id);

        var bobLatest = await (await bob.GetAsync("api/v1/Transports/Latest?count=50"))
            .Content.ReadFromJsonAsync<List<TransportAdListModel>>();
        bobLatest!.Should().NotContain(x => x.Id == aliceNeed.Id);

        // Carol (unrelated user) still sees both listings
        var carolOffers = await (await carol.GetAsync("api/v1/TransportOffers?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        carolOffers!.Items.Should().Contain(x => x.Id == bobOffer.Id);

        var carolNeeds = await (await carol.GetAsync("api/v1/TransportNeeds?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        carolNeeds!.Items.Should().Contain(x => x.Id == aliceNeed.Id);

        // Unblocking restores visibility for both
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var aliceOffersAfter = await (await alice.GetAsync("api/v1/TransportOffers?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        aliceOffersAfter!.Items.Should().Contain(x => x.Id == bobOffer.Id);

        var bobNeedsAfter = await (await bob.GetAsync("api/v1/TransportNeeds?page=1&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        bobNeedsAfter!.Items.Should().Contain(x => x.Id == aliceNeed.Id);
    }

    [Fact]
    public async Task BlockingUser_PreventsSavedAlertNotificationsBilaterally()
    {
        var (poster, posterId) = await CreateAuthenticatedUserAsync("blk-alrt-p", "Poster", "Tamm");
        var (subscriberA, subscriberAId) = await CreateAuthenticatedUserAsync("blk-alrt-a", "SubA", "Kask");
        var (subscriberB, _) = await CreateAuthenticatedUserAsync("blk-alrt-b", "SubB", "Mets");
        var (subscriberControl, _) = await CreateAuthenticatedUserAsync("blk-alrt-c", "SubC", "Saar");
        using var _p = poster;
        using var _a = subscriberA;
        using var _b = subscriberB;
        using var _c = subscriberControl;

        var alertPayload = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Viljandi",
            DestinationCity = "Tartu"
        };
        (await subscriberA.PostAsJsonAsync("api/v1/Alerts", alertPayload)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subscriberB.PostAsJsonAsync("api/v1/Alerts", alertPayload)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subscriberControl.PostAsJsonAsync("api/v1/Alerts", alertPayload)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Direction 1: Poster blocks SubscriberA
        (await poster.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = subscriberAId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Direction 2: SubscriberB blocks Poster
        (await subscriberB.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = posterId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Poster creates matching offer
        var offerResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "333CCC" },
            AvailableSeatCount = 3,
            Price = 8m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var subANotifs = await (await subscriberA.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        subANotifs!.Items.Should().BeEmpty();

        var subBNotifs = await (await subscriberB.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        subBNotifs!.Items.Should().BeEmpty();

        var controlNotifs = await (await subscriberControl.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        controlNotifs!.Items.Should().ContainSingle(n => n.Type == "AlertMatched");
    }

    [Fact]
    public async Task BlockUser_AutoCancelsPendingSubmittedMatches_AndAcceptRejectsWhenBlocked()
    {
        var (alice, _) = await CreateAuthenticatedUserAsync("blk-m-a", "Alice", "Puu");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-m-b", "Bob", "Lepp");
        using var _a = alice;
        using var _b = bob;

        var offerResp = await alice.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Puškini 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "888DDD" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var reqResp = await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var submittedMatch = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Blocking Bob auto-cancels the pending Submitted match and sets HasUpcomingAcceptedRide = false
        var blockResp = await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId });
        blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!.HasUpcomingAcceptedRide.Should().BeFalse();

        var matchAfterBlock = await (await alice.GetAsync($"api/v1/Transports/{submittedMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        matchAfterBlock!.Status.Should().Be("Cancelled");

        // Unblock Bob, submit another match, then verify Accept rejects with 403 if a bilateral block exists
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var req2Resp = await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        });
        req2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match2 = (await req2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var aliceId = db.Users.Where(u => u.Id != bobId && u.FirstName == "Alice" && u.LastName == "Puu")
                .Select(u => u.Id).Single();
            db.UserBlocks.Add(new UserBlock { BlockerId = bobId, BlockedUserId = aliceId });
            await db.SaveChangesAsync();
        }

        (await alice.PostAsync($"api/v1/Transports/{match2.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<TransportOfferModel> CreateTestOfferAsync(HttpClient client, string originCity, string destCity, int daysAhead = 4)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "555AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(daysAhead)
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
    }

    private static async Task<TransportNeedModel> CreateTestNeedAsync(HttpClient client, string originCity, string destCity, int daysAhead = 3)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(daysAhead)
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
    }

    [Fact]
    public async Task BlockingUser_ReturnsNotFoundOnListingDetailsBilaterally_AndUnblockingRestoresAccess()
    {
        var (alice, _) = await CreateAuthenticatedUserAsync("blk-det-a", "Alice", "Oja");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-det-b", "Bob", "Kivi");
        var (carol, _) = await CreateAuthenticatedUserAsync("blk-det-c", "Carol", "Mets");
        using var anon = CreateClient();
        using var _a = alice;
        using var _b = bob;
        using var _c = carol;

        var aliceOffer = await CreateTestOfferAsync(alice, "Tallinn", "Tartu");
        var aliceNeed = await CreateTestNeedAsync(alice, "Tallinn", "Pärnu");
        var bobOffer = await CreateTestOfferAsync(bob, "Tartu", "Tallinn");
        var bobNeed = await CreateTestNeedAsync(bob, "Pärnu", "Tallinn");

        // Bob has a pending (Submitted) request on aliceOffer, which does not grant post-block access
        (await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{aliceOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Before blocking: both parties can view each other's listing details
        (await alice.GetAsync($"api/v1/TransportOffers/{bobOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetAsync($"api/v1/TransportNeeds/{bobNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportOffers/{aliceOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{aliceNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Alice blocks Bob -> bilateral 404 on direct detail endpoints
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Blocker (Alice) gets 404 for Bob's listings
        (await alice.GetAsync($"api/v1/TransportOffers/{bobOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetAsync($"api/v1/TransportNeeds/{bobNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Blocked user (Bob) gets 404 for Alice's listings (including aliceOffer whose pending match was cancelled)
        (await bob.GetAsync($"api/v1/TransportOffers/{aliceOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"api/v1/TransportNeeds/{aliceNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Listing owners retain access to their own listings
        (await alice.GetAsync($"api/v1/TransportOffers/{aliceOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetAsync($"api/v1/TransportNeeds/{aliceNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportOffers/{bobOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{bobNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unrelated authenticated user and anonymous caller still see all public listings
        (await carol.GetAsync($"api/v1/TransportOffers/{aliceOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await carol.GetAsync($"api/v1/TransportNeeds/{bobNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anon.GetAsync($"api/v1/TransportOffers/{bobOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anon.GetAsync($"api/v1/TransportNeeds/{aliceNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unblocking restores detail access for both users
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await alice.GetAsync($"api/v1/TransportOffers/{bobOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetAsync($"api/v1/TransportNeeds/{bobNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportOffers/{aliceOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{aliceNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BlockingUser_PreservesListingDetailAccess_WhenAcceptedOrCompletedMatchExists()
    {
        var (alice, aliceId) = await CreateAuthenticatedUserAsync("blk-mat-a", "Alice", "Kask");
        var (bob, bobId) = await CreateAuthenticatedUserAsync("blk-mat-b", "Bob", "Saar");
        using var _a = alice;
        using var _b = bob;

        var acceptedOffer = await CreateTestOfferAsync(alice, "Tallinn", "Tartu", daysAhead: 3);
        var completedOffer = await CreateTestOfferAsync(alice, "Tallinn", "Narva", daysAhead: 4);
        var unmatchedOffer = await CreateTestOfferAsync(alice, "Tallinn", "Pärnu", daysAhead: 5);

        var acceptedNeed = await CreateTestNeedAsync(alice, "Tartu", "Tallinn", daysAhead: 6);
        var completedNeed = await CreateTestNeedAsync(alice, "Narva", "Tallinn", daysAhead: 7);
        var unmatchedNeed = await CreateTestNeedAsync(alice, "Pärnu", "Tallinn", daysAhead: 8);

        // Create and accept matches on acceptedOffer, completedOffer, acceptedNeed, completedNeed
        var reqAcceptedResp = await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{acceptedOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        });
        reqAcceptedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerAcceptedMatch = (await reqAcceptedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await alice.PostAsync($"api/v1/Transports/{offerAcceptedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var reqCompletedResp = await bob.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{completedOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        });
        reqCompletedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerCompletedMatch = (await reqCompletedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await alice.PostAsync($"api/v1/Transports/{offerCompletedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var offAcceptedResp = await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{acceptedNeed.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        });
        offAcceptedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needAcceptedMatch = (await offAcceptedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await alice.PostAsync($"api/v1/Transports/{needAcceptedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var offCompletedResp = await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{completedNeed.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        });
        offCompletedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needCompletedMatch = (await offCompletedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await alice.PostAsync($"api/v1/Transports/{needCompletedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var t1 = db.Transports.Single(t => t.Id == offerCompletedMatch.Id);
            var t2 = db.Transports.Single(t => t.Id == needCompletedMatch.Id);
            t1.Complete();
            t2.Complete();
            await db.SaveChangesAsync();
        }

        // Direction 1: Owner (Alice) blocks matched user (Bob)
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await bob.GetAsync($"api/v1/TransportOffers/{acceptedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportOffers/{completedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{acceptedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{completedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await bob.GetAsync($"api/v1/TransportOffers/{unmatchedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"api/v1/TransportNeeds/{unmatchedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Direction 2: Unblock, then matched user (Bob) blocks owner (Alice)
        (await alice.DeleteAsync($"api/v1/Account/Blocks/{bobId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await bob.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = aliceId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await bob.GetAsync($"api/v1/TransportOffers/{acceptedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportOffers/{completedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{acceptedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetAsync($"api/v1/TransportNeeds/{completedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await bob.GetAsync($"api/v1/TransportOffers/{unmatchedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"api/v1/TransportNeeds/{unmatchedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner (Alice) retains access to all of her listings even when blocked by Bob
        (await alice.GetAsync($"api/v1/TransportOffers/{unmatchedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetAsync($"api/v1/TransportNeeds/{unmatchedNeed.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}