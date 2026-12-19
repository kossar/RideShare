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
using RideShare.IntegrationTests.Helpers;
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

    private async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password123!",
            PasswordConfirmation = "Password123!",
            FirstName = "Corridor",
            LastName = "Tester",
            PhoneNumber = "+3725559999"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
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
            AcceptedPaymentMethods = ["Cash"],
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

        // Query Tallinn -> Tartu corridor (25 km detour) on Offers:
        // A short Paide -> Tartu offer does NOT cover Tallinn -> Tartu
        var offersTallinnToTartu = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=59.4370&originLng=24.7536&destLat=58.3780&destLng=26.7290&maxDetourKm=25");

        offersTallinnToTartu.Should().NotBeNull();
        offersTallinnToTartu!.Items.Select(i => i.Id).Should().NotContain(paideOffer!.Id);

        // Query Põltsamaa -> Tartu sub-segment on Offers: Paide -> Tartu offer passes through Põltsamaa -> Tartu
        var offersPoltsamaaToTartu = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.6525&originLng=25.9706&destLat=58.3780&destLng=26.7290&maxDetourKm=25");

        offersPoltsamaaToTartu.Should().NotBeNull();
        offersPoltsamaaToTartu!.Items.Select(i => i.Id).Should().Contain(paideOffer.Id);

        // Single-sided origin-only corridor search is supported on Needs & Offers
        var originOnlyResp = await client.GetAsync("api/v1/TransportNeeds?originLat=58.8856&originLng=25.5572&maxDetourKm=25");
        originOnlyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var originOnlyResult = await originOnlyResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        originOnlyResult!.Items.Select(i => i.Id).Should().Contain(paideNeed!.Id);
        originOnlyResult.Items.Select(i => i.Id).Should().NotContain(parnuNeed!.Id);

        // Incomplete single coordinate pair rejected with 400
        var partialResp = await client.GetAsync("api/v1/TransportNeeds?originLat=59.4370");
        partialResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task OfferCorridorSearch_MatchesLongHaulSubSegmentsAndWaypoints_AndMasksStopAddressBeforeUnlock()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, $"driver-corridor-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passengerClient = CreateClient();
        var passengerJwt = await RegisterAsync(passengerClient, $"passenger-corridor-{Guid.NewGuid():N}@test.ee");
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerJwt);

        var futureDate = DateTime.UtcNow.AddDays(12);

        // 1. Long-haul offer: Tallinn -> Tartu (direct)
        var tallinnTartuResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 14,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        tallinnTartuResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var tallinnTartuOffer = await tallinnTartuResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // 2. Short sub-segment offer: Paide -> Põltsamaa (must NOT match Tallinn -> Tartu search)
        var shortOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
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
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 5,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        shortOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var shortOffer = await shortOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // 3. Reverse offer: Tartu -> Tallinn (must NOT match Paide -> Tartu search)
        var reverseOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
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
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "333CCC" },
            AvailableSeatCount = 3,
            Price = 14,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        reverseOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reverseOffer = await reverseOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // 4. Waypoint offer: Tallinn -> Viljandi (stop) -> Tartu
        var waypointOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 2",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 2",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations = new List<StopLocationModel>
            {
                new()
                {
                    OrderIndex = 0,
                    City = "Viljandi",
                    Address = "Lossi 1",
                    Latitude = 58.3639,
                    Longitude = 25.5900,
                    EstimatedOffsetMinutes = 110
                }
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "444DDD" },
            AvailableSeatCount = 3,
            Price = 16,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        waypointOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var waypointOffer = await waypointOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        waypointOffer!.StopLocations.Should().ContainSingle();
        waypointOffer.StopLocations![0].City.Should().Be("Viljandi");
        waypointOffer.StopLocations[0].Address.Should().Be("Lossi 1");

        // Passenger searches Paide -> Tartu: Tallinn -> Tartu matches, Tartu -> Tallinn excluded
        var paideToTartu = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.8856&originLng=25.5572&destLat=58.3780&destLng=26.7290&maxDetourKm=25");
        paideToTartu!.Items.Select(i => i.Id).Should().Contain(tallinnTartuOffer!.Id);
        paideToTartu.Items.Select(i => i.Id).Should().NotContain(reverseOffer!.Id);

        // Passenger searches Mäo -> Põltsamaa: Tallinn -> Tartu matches
        var maoToPoltsamaa = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.9114&originLng=25.6186&destLat=58.6525&destLng=25.9706&maxDetourKm=25");
        maoToPoltsamaa!.Items.Select(i => i.Id).Should().Contain(tallinnTartuOffer.Id);

        // Passenger searches Tallinn -> Tartu: short Paide -> Põltsamaa does NOT falsely match
        var tallinnToTartu = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=59.4370&originLng=24.7536&destLat=58.3780&destLng=26.7290&maxDetourKm=25");
        tallinnToTartu!.Items.Select(i => i.Id).Should().Contain(tallinnTartuOffer.Id);
        tallinnToTartu.Items.Select(i => i.Id).Should().NotContain(shortOffer!.Id);

        // Passenger searches Viljandi -> Tartu: waypoint offer matches, direct Tallinn -> Tartu does NOT
        var viljandiToTartu = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.3639&originLng=25.5900&destLat=58.3780&destLng=26.7290&maxDetourKm=25");
        viljandiToTartu!.Items.Select(i => i.Id).Should().Contain(waypointOffer.Id);
        viljandiToTartu.Items.Select(i => i.Id).Should().NotContain(tallinnTartuOffer.Id);

        // Unmatched passenger view masks stop exact address
        var passengerView = await passengerClient.GetFromJsonAsync<TransportOfferModel>(
            $"api/v1/TransportOffers/{waypointOffer.Id}");
        passengerView!.StopLocations.Should().ContainSingle();
        passengerView.StopLocations![0].City.Should().Be("Viljandi");
        passengerView.StopLocations[0].Address.Should().BeNull();
        passengerView.StopLocations[0].EstimatedOffsetMinutes.Should().Be(110);

        // Owner updates stop locations
        waypointOffer.StopLocations = new List<StopLocationModel>
        {
            new()
            {
                OrderIndex = 0,
                City = "Paide",
                Address = "Keskväljak 5",
                Latitude = 58.8856,
                Longitude = 25.5572,
                EstimatedOffsetMinutes = 60
            },
            new()
            {
                OrderIndex = 1,
                City = "Põltsamaa",
                Address = "Kesk 3",
                Latitude = 58.6525,
                Longitude = 25.9706,
                EstimatedOffsetMinutes = 95
            }
        };
        var updateResp = await driverClient.PutAsJsonAsync(
            $"api/v1/TransportOffers/{waypointOffer.Id}",
            waypointOffer);
        updateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedView = await driverClient.GetFromJsonAsync<TransportOfferModel>(
            $"api/v1/TransportOffers/{waypointOffer.Id}");
        updatedView!.StopLocations.Should().HaveCount(2);
        updatedView.StopLocations![0].City.Should().Be("Paide");
        updatedView.StopLocations[0].Address.Should().Be("Keskväljak 5");
        updatedView.StopLocations[1].City.Should().Be("Põltsamaa");
    }

    [Fact]
    public async Task CorridorSearch_WithCityNamesAndCorridorCoordinates_IncludesAlongTheWayRidesOnOffersAndNeeds()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, $"corridor-city-d-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var anonClient = CreateClient();
        var futureDate = DateTime.UtcNow.AddDays(14);

        // Direct along-the-way offer: Tallinn -> Tartu (no Paide stop)
        var tallinnTartuOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "101COR" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        tallinnTartuOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var tallinnTartuOffer = await tallinnTartuOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Off-route offer: Tallinn -> Pärnu
        var tallinnParnuOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 2",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Rüütli 1",
                Latitude = 58.3859,
                Longitude = 24.4971
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "102COR" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        tallinnParnuOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var tallinnParnuOffer = await tallinnParnuOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Multi-stop offer: Tallinn -> Paide (stop) -> Tartu
        var stopOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 3",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 3",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 1",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 55,
                    PriceFromStart = 7m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "103COR" },
            AvailableSeatCount = 3,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        stopOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stopOffer = await stopOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Intermediate need: Paide -> Põltsamaa
        var paideNeedResp = await driverClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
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
            Price = 6m,
            IsAd = true,
            StartAt = futureDate
        });
        paideNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var paideNeed = await paideNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 1. Unified search sends BOTH city names (Tallinn -> Paide) and corridor coordinates.
        //    Direct Tallinn -> Tartu offer must NOT be dropped by DestinationCity ILike "Paide".
        var offersTallinnToPaide = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Tallinn&destinationCity=Paide&originLat=59.4370&originLng=24.7536&destLat=58.8856&destLng=25.5572&maxDetourKm=25");
        offersTallinnToPaide!.Items.Select(i => i.Id).Should().Contain(tallinnTartuOffer!.Id);
        offersTallinnToPaide.Items.Select(i => i.Id).Should().Contain(stopOffer!.Id);
        offersTallinnToPaide.Items.Select(i => i.Id).Should().NotContain(tallinnParnuOffer!.Id);

        // 2. Searching near a stop with a different place name (Mäo -> Tartu) still resolves Paide stop metadata.
        var offersMaoToTartu = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=M%C3%A4o&destinationCity=Tartu&originLat=58.9114&originLng=25.6186&destLat=58.3780&destLng=26.7290&maxDetourKm=25");
        var matchedStopOffer = offersMaoToTartu!.Items.Should().ContainSingle(i => i.Id == stopOffer.Id).Subject;
        matchedStopOffer.MatchedPickupStop!.City.Should().Be("Paide");
        matchedStopOffer.MatchedDropoffStop!.City.Should().Be("Tartu");

        // 3. Single-sided origin corridor + plain-text destinationCity filters origin by corridor and destination by city.
        var singleSidedPlusText = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Paide&originLat=58.8856&originLng=25.5572&destinationCity=Tartu&maxDetourKm=25");
        singleSidedPlusText!.Items.Select(i => i.Id).Should().Contain(tallinnTartuOffer.Id);
        singleSidedPlusText.Items.Select(i => i.Id).Should().Contain(stopOffer.Id);
        singleSidedPlusText.Items.Select(i => i.Id).Should().NotContain(tallinnParnuOffer.Id);

        // 4. Needs search with BOTH city names (Tallinn -> Tartu) and corridor coordinates includes Paide -> Põltsamaa.
        var needsTallinnToTartu = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportNeeds?originCity=Tallinn&destinationCity=Tartu&originLat=59.4370&originLng=24.7536&destLat=58.3780&destLng=26.7290&maxDetourKm=25");
        needsTallinnToTartu!.Items.Select(i => i.Id).Should().Contain(paideNeed!.Id);
    }

    [Fact]
    public async Task OneSidedCorridorWithCityText_EnforcesForwardStopOrder_OnMultiStopOffers()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, $"driver-mixed-order-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var anonClient = CreateClient();
        var futureDate = DateTime.UtcNow.AddDays(16);

        // Multi-stop offer A -> B -> C -> D: Tallinn -> Paide -> Põltsamaa -> Tartu
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 10",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 10",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 10",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 55,
                    PriceFromStart = 7m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 10",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 85,
                    PriceFromStart = 11m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "555ORD" },
            AvailableSeatCount = 3,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureDate
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        offer.Should().NotBeNull();

        // 1. Reverse: Origin = C (coords, Põltsamaa), DestinationCity = B (text, Paide) -> must NOT match
        var reverseOriginCoordsDestText = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.6525&originLng=25.9706&destinationCity=Paide&maxDetourKm=25");
        reverseOriginCoordsDestText!.Items.Select(i => i.Id).Should().NotContain(offer!.Id);

        var reverseOriginCoordsWithOriginCity = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=P%C3%B5ltsamaa&originLat=58.6525&originLng=25.9706&destinationCity=Paide&maxDetourKm=25");
        reverseOriginCoordsWithOriginCity!.Items.Select(i => i.Id).Should().NotContain(offer.Id);

        // 2. Reverse: Dest = B (coords, Paide), OriginCity = C (text, Põltsamaa) -> must NOT match
        var reverseOriginTextDestCoords = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=P%C3%B5ltsamaa&destLat=58.8856&destLng=25.5572&maxDetourKm=25");
        reverseOriginTextDestCoords!.Items.Select(i => i.Id).Should().NotContain(offer.Id);

        var reverseDestCoordsWithDestCity = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=P%C3%B5ltsamaa&destinationCity=Paide&destLat=58.8856&destLng=25.5572&maxDetourKm=25");
        reverseDestCoordsWithDestCity!.Items.Select(i => i.Id).Should().NotContain(offer.Id);

        // 3. Forward: Origin = B (coords, Paide), DestinationCity = C (text, Põltsamaa) -> MUST match with Paide -> Põltsamaa
        var forwardOriginCoordsDestText = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.8856&originLng=25.5572&destinationCity=P%C3%B5ltsamaa&maxDetourKm=25");
        var matchedForward1 = forwardOriginCoordsDestText!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        matchedForward1.MatchedPickupStop!.City.Should().Be("Paide");
        matchedForward1.MatchedDropoffStop!.City.Should().Be("Põltsamaa");

        // 4. Forward: OriginCity = B (text, Paide), Dest = C (coords, Põltsamaa) -> MUST match with Paide -> Põltsamaa
        var forwardOriginTextDestCoords = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Paide&destLat=58.6525&destLng=25.9706&maxDetourKm=25");
        var matchedForward2 = forwardOriginTextDestCoords!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        matchedForward2.MatchedPickupStop!.City.Should().Be("Paide");
        matchedForward2.MatchedDropoffStop!.City.Should().Be("Põltsamaa");
    }
}