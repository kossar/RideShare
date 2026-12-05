using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class CorridorSearchIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public CorridorSearchIntegrationTests(RideShareWebApplicationFactory factory)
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
            Password = "Password123!",
            PasswordConfirmation = "Password123!",
            Firstname = "Corridor",
            Lastname = "Tester",
            PhoneNumber = "+3725559999"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task CorridorSearch_TallinnToTartu_ReturnsIntermediateTownRides_AndExcludesOffRouteOrReverse()
    {
        var client = CreateClient();
        var jwt = await RegisterAsync(client, $"corridor-{Guid.NewGuid():N}@test.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var futureDate = DateTime.UtcNow.AddDays(10);

        // 1. Intermediate town ride: Paide -> Põltsamaa (along Tallinn -> Tartu)
        var paideNeedResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Paide",
                Address = "Keskväljak 1",
                Latitude = 58.8856,
                Longitude = 25.5572
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Põltsamaa",
                Address = "Kesk 1",
                Latitude = 58.6525,
                Longitude = 25.9706
            },
            PersonCount = 1,
            Price = 5,
            IsAd = true,
            StartAt = futureDate
        });
        paideNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var paideNeed = await paideNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 2. Off-route ride: Pärnu -> Viljandi
        var parnuNeedResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Rüütli 1",
                Latitude = 58.3859,
                Longitude = 24.4971
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Viljandi",
                Address = "Lossi 1",
                Latitude = 58.3639,
                Longitude = 25.5900
            },
            PersonCount = 1,
            Price = 7,
            IsAd = true,
            StartAt = futureDate
        });
        parnuNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var parnuNeed = await parnuNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 3. Reverse-direction ride: Tartu -> Tallinn
        var reverseNeedResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            PersonCount = 1,
            Price = 10,
            IsAd = true,
            StartAt = futureDate
        });
        reverseNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reverseNeed = await reverseNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 4. Offer in intermediate town: Paide -> Tartu
        var paideOfferResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Paide",
                Address = "Keskväljak 2",
                Latitude = 58.8856,
                Longitude = 25.5572
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 2",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "123GEO"
            },
            AvailableSeatCount = 3,
            Price = 8,
            IsAd = true,
            StartAt = futureDate
        });
        paideOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var paideOffer = await paideOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Query Tallinn -> Tartu corridor (25 km detour) on Needs
        var needsResult = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportNeeds?originLat=59.4370&originLng=24.7536&destLat=58.3780&destLng=26.7290&maxDetourKm=25");

        needsResult.Should().NotBeNull();
        needsResult!.Items.Select(i => i.Id).Should().Contain(paideNeed!.Id);
        needsResult.Items.Select(i => i.Id).Should().NotContain(parnuNeed!.Id);
        needsResult.Items.Select(i => i.Id).Should().NotContain(reverseNeed!.Id);

        // Query Tallinn -> Tartu corridor (25 km detour) on Offers
        var offersResult = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=59.4370&originLng=24.7536&destLat=58.3780&destLng=26.7290&maxDetourKm=25");

        offersResult.Should().NotBeNull();
        offersResult!.Items.Select(i => i.Id).Should().Contain(paideOffer!.Id);

        // Partial corridor params rejected with 400
        var partialResp = await client.GetAsync("api/v1/TransportNeeds?originLat=59.4370&originLng=24.7536");
        partialResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}