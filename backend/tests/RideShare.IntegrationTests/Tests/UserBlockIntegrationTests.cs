using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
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
            Firstname = firstName,
            Lastname = lastName,
            PhoneNumber = "+372 5300 0001"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = db.Users.Where(u => u.Email == email).Select(u => u.Id).Single();

        return (client, userId);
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
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Before blocking: Bob submits an offer on need1 (creates an active match for chat testing)
        var matchResp = await bob.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need1!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111BBB" },
            AvailableSeatCount = 3,
            Price = 10m
        });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Bob can send a chat message before being blocked
        (await bob.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest { Content = "Tere!" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Alice blocks Bob
        (await alice.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = bobId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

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
}