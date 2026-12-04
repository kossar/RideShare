using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SavedPickersAndRecurrenceTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public SavedPickersAndRecurrenceTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Recur",
            Lastname = "User"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task CreateOffer_ReusesOwnedLocationAndVehicle_AndBlocksForeignIds()
    {
        using var ownerClient = CreateClient();
        using var otherClient = CreateClient();

        var ownerToken = await RegisterAsync(ownerClient, $"reuse-a-{Guid.NewGuid():N}@rideshare.ee");
        var otherToken = await RegisterAsync(otherClient, $"reuse-b-{Guid.NewGuid():N}@rideshare.ee");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var loc1 = await (await ownerClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        })).Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var loc2 = await (await ownerClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Raekoja 1"
        })).Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var veh = await (await ownerClient.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "123ABC"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        // Owner reuses saved IDs without duplicating records
        var createResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = loc1!.Id,
            DestinationLocationId = loc2!.Id,
            VehicleId = veh!.Id,
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        created!.StartLocationId.Should().Be(loc1.Id);
        created.DestinationLocationId.Should().Be(loc2.Id);
        created.VehicleId.Should().Be(veh.Id);

        var ownerLocations = await (await ownerClient.GetAsync("api/v1/Locations"))
            .Content.ReadFromJsonAsync<PagedResult<CreateUpdateLocationModel>>();
        ownerLocations!.TotalCount.Should().Be(2);

        var ownerVehicles = await (await ownerClient.GetAsync("api/v1/Vehicles"))
            .Content.ReadFromJsonAsync<PagedResult<VehicleModel>>();
        ownerVehicles!.TotalCount.Should().Be(1);

        // Other user cannot reference owner's location or vehicle IDs (IDOR -> 404)
        var foreignLocResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = loc1.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "A 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "999ZZZ" },
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignLocResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var foreignVehResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "B 2" },
            VehicleId = veh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignVehResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Other user cannot reference owner's location ID on TransportNeeds either (IDOR -> 404)
        var foreignNeedResp = await otherClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = loc1.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "A 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignNeedResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateRecurringRide_CreatesLinkedScheduleAndEnforcesOccurrenceCap()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"recur-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var d1 = DateTime.UtcNow.AddDays(2);
        var d2 = DateTime.UtcNow.AddDays(9);
        var d3 = DateTime.UtcNow.AddDays(16);

        var createResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tallinn-{tag}", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tartu-{tag}", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = d1,
            RecurrenceDates = new List<DateTime> { d2, d3 },
            ScheduleName = "Weekly commute"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var primary = await createResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        primary!.ScheduleId.Should().NotBeNull();

        // All 3 occurrences appear in search & Minu plaan
        var searchRes = await (await client.GetAsync($"api/v1/TransportNeeds?originCity=Tallinn-{tag}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        searchRes!.TotalCount.Should().Be(3);

        var scheduleRes = await (await client.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        scheduleRes.Should().HaveCount(3);

        // Locations were shared, not duplicated across the 3 occurrences
        var locRes = await (await client.GetAsync("api/v1/Locations"))
            .Content.ReadFromJsonAsync<PagedResult<CreateUpdateLocationModel>>();
        locRes!.TotalCount.Should().Be(2);

        // Exceeding 12 total occurrences returns 400
        var tooManyResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            RecurrenceDates = Enumerable.Range(2, 12).Select(d => DateTime.UtcNow.AddDays(d)).ToList()
        });
        tooManyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}