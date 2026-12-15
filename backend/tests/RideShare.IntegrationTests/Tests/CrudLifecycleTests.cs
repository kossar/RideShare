using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class CrudLifecycleTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public CrudLifecycleTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<HttpClient> CreateAuthenticatedClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"crud-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1",
            PasswordConfirmation = "Password1",
            FirstName = "Crud",
            LastName = "Tester"
        });
        resp.EnsureSuccessStatusCode();
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        return client;
    }

    [Fact]
    public async Task Locations_FullCrudLifecycle_AndSoftDelete()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = await CreateAuthenticatedClientAsync(factory);

        // POST
        var createResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Narva mnt 1",
            Description = "Initial"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.GetResultAsync<CreateUpdateLocationModel>();
        created.Id.Should().NotBeNull();

        // PUT
        created.City = "Tartu";
        created.Description = "Updated";
        var putResp = await client.PutAsJsonAsync($"api/v1/Locations/{created.Id}", created);
        putResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // GET updated
        var getResp = await client.GetAsync($"api/v1/Locations/{created.Id}");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await getResp.GetResultAsync<CreateUpdateLocationModel>();
        fetched.City.Should().Be("Tartu");
        fetched.Description.Should().Be("Updated");

        // DELETE (soft-delete)
        var delResp = await client.DeleteAsync($"api/v1/Locations/{created.Id}");
        delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // GET after soft-delete -> 404
        (await client.GetAsync($"api/v1/Locations/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Vehicles_FullCrudLifecycle_AndSoftDelete()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = await CreateAuthenticatedClientAsync(factory);

        // POST
        var createResp = await client.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "123XYZ"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.GetResultAsync<VehicleModel>();
        created.Id.Should().NotBe(Guid.Empty);

        // PUT
        created.Model = "Superb";
        var putResp = await client.PutAsJsonAsync($"api/v1/Vehicles/{created.Id}", created);
        putResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // GET updated
        var fetched = await (await client.GetAsync($"api/v1/Vehicles/{created.Id}")).GetResultAsync<VehicleModel>();
        fetched.Model.Should().Be("Superb");

        // DELETE
        var delResp = await client.DeleteAsync($"api/v1/Vehicles/{created.Id}");
        delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // GET after soft-delete -> 404
        (await client.GetAsync($"api/v1/Vehicles/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Transports_Latest_ReturnsNewlyCreatedPublicNeedsAndOffers()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = await CreateAuthenticatedClientAsync(factory);

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B1" },
            PersonCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.GetResultAsync<TransportNeedModel>();

        var offerResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Parnu", Address = "C1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "D1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "999ZZZ" },
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.GetResultAsync<TransportOfferModel>();

        var latestResp = await client.GetAsync("api/v1/Transports/Latest?count=10");
        latestResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var latest = await latestResp.GetResultAsync<List<TransportAdListModel>>();

        latest.Should().Contain(a => a.Id == need.Id && a.IsTransportNeed);
        latest.Should().Contain(a => a.Id == offer.Id && !a.IsTransportNeed);
    }
}