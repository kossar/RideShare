using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class IdorAuthorizationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public IdorAuthorizationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(
        WebApplicationFactory<Program> factory,
        string emailPrefix)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"{emailPrefix}-{Guid.NewGuid()}@test.ee";
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = emailPrefix,
            LastName = "User"
        });
        registerResp.EnsureSuccessStatusCode();
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await registerResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        return client;
    }

    [Fact]
    public async Task Locations_CrossUserAccess_ShouldBeDenied()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var userA = await CreateAuthenticatedClientAsync(factory, "usera");
        using var userB = await CreateAuthenticatedClientAsync(factory, "userb");

        var createResp = await userA.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            Province = "Harjumaa",
            City = "Tallinn",
            Address = "Private St 1"
        });
        createResp.EnsureSuccessStatusCode();
        var locationA = await createResp.GetResultAsync<CreateUpdateLocationModel>();

        // User B must not see User A's location in GET list or GET {id}
        var listResp = await userB.GetAsync("api/v1/Locations");
        listResp.EnsureSuccessStatusCode();
        var listB = await listResp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();
        Assert.DoesNotContain(listB.Items, l => l.Id == locationA.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await userB.GetAsync($"api/v1/Locations/{locationA.Id}")).StatusCode);

        // User B must not be able to PUT or DELETE User A's location
        var putResp = await userB.PutAsJsonAsync($"api/v1/Locations/{locationA.Id}", new CreateUpdateLocationModel
        {
            Id = locationA.Id,
            Country = "Hacked",
            City = "Hacked",
            Address = "Hacked"
        });
        Assert.Equal(HttpStatusCode.NotFound, putResp.StatusCode);

        var deleteResp = await userB.DeleteAsync($"api/v1/Locations/{locationA.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteResp.StatusCode);
    }

    [Fact]
    public async Task Vehicles_CrossUserAccess_ShouldBeDenied()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var userA = await CreateAuthenticatedClientAsync(factory, "usera");
        using var userB = await CreateAuthenticatedClientAsync(factory, "userb");

        var createResp = await userA.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Volvo",
            Model = "XC60",
            Number = "777XYZ"
        });
        createResp.EnsureSuccessStatusCode();
        var vehicleA = await createResp.GetResultAsync<VehicleModel>();

        Assert.Equal(HttpStatusCode.NotFound, (await userB.GetAsync($"api/v1/Vehicles/{vehicleA.Id}")).StatusCode);

        var putResp = await userB.PutAsJsonAsync($"api/v1/Vehicles/{vehicleA.Id}", new VehicleModel
        {
            Id = vehicleA.Id,
            Make = "Hacked",
            Model = "Hacked",
            Number = "000AAA"
        });
        Assert.Equal(HttpStatusCode.NotFound, putResp.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await userB.DeleteAsync($"api/v1/Vehicles/{vehicleA.Id}")).StatusCode);
    }

    [Fact]
    public async Task TransportNeeds_PublicBrowseVsMine_AndCrossUserMutationDenied()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var userA = await CreateAuthenticatedClientAsync(factory, "usera");
        using var userB = await CreateAuthenticatedClientAsync(factory, "userb");

        var createResp = await userA.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 2,
            Price = 10,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Start 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Dest 1" }
        });
        createResp.EnsureSuccessStatusCode();
        var needA = await createResp.GetResultAsync<TransportNeedModel>();

        // User B CAN see User A's public ad in GET /TransportNeeds
        var publicList = await (await userB.GetAsync("api/v1/TransportNeeds")).GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Contains(publicList.Items, n => n.Id == needA.Id);

        // User B's /mine must NOT contain User A's ad, while User A's /mine DOES
        var userBMine = await (await userB.GetAsync("api/v1/TransportNeeds/mine")).GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(userBMine.Items);
        var userAMine = await (await userA.GetAsync("api/v1/TransportNeeds/mine")).GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Contains(userAMine.Items, n => n.Id == needA.Id);

        // User B must NOT be able to PUT or DELETE User A's TransportNeed
        var putResp = await userB.PutAsJsonAsync($"api/v1/TransportNeeds/{needA.Id}", needA);
        Assert.Equal(HttpStatusCode.NotFound, putResp.StatusCode);

        var deleteResp = await userB.DeleteAsync($"api/v1/TransportNeeds/{needA.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteResp.StatusCode);
    }

    [Fact]
    public async Task TransportOffers_PublicBrowseVsMine_AndCrossUserDeleteDenied()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var userA = await CreateAuthenticatedClientAsync(factory, "usera");
        using var userB = await CreateAuthenticatedClientAsync(factory, "userb");

        var createResp = await userA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 3,
            Price = 12,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Start 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Parnu", Address = "Dest 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" }
        });
        createResp.EnsureSuccessStatusCode();
        var offerA = await createResp.GetResultAsync<TransportOfferModel>();

        // User B CAN browse User A's public offer, but /mine is empty for User B
        var publicList = await (await userB.GetAsync("api/v1/TransportOffers")).GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Contains(publicList.Items, o => o.Id == offerA.Id);

        var userBMine = await (await userB.GetAsync("api/v1/TransportOffers/mine")).GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(userBMine.Items);

        // User B must NOT be able to DELETE User A's TransportOffer
        Assert.Equal(HttpStatusCode.NotFound, (await userB.DeleteAsync($"api/v1/TransportOffers/{offerA.Id}")).StatusCode);
    }
}