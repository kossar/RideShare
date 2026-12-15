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
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class MultiStopBookingIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public MultiStopBookingIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string firstName, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password123!",
            PasswordConfirmation = "Password123!",
            FirstName = firstName,
            LastName = "Tester",
            PhoneNumber = "+3725558888"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task PlainTextAndSingleSidedCorridorSearch_MatchesOrderedStopsAndSurfacesSegmentMetadata()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-search-driver-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passengerClient = CreateClient();
        var passengerJwt = await RegisterAsync(passengerClient, "Passenger", $"ms-search-pass-{Guid.NewGuid():N}@test.ee");
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerJwt);

        var departure = DateTime.UtcNow.AddDays(15);

        // Offer: Tallinn -> Paide (+60m, 7€) -> Põltsamaa (+90m, prorated) -> Tartu (20€)
        var createResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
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
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 5",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 60,
                    PriceFromStart = 7m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 3",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 90
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "555MLS" },
            AvailableSeatCount = 2,
            Price = 20m,
            IsAd = true,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideStopId = offer!.StopLocations![0].Id;

        // 1. Plain-text stop search: Paide -> Põltsamaa matches in forward order
        var forwardSearch = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Paide&destinationCity=P%C3%B5ltsamaa");
        var matched = forwardSearch!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        matched.MatchedPickupStop.Should().NotBeNull();
        matched.MatchedPickupStop!.City.Should().Be("Paide");
        matched.MatchedPickupStop.StopId.Should().Be(paideStopId);
        matched.MatchedPickupStop.Address.Should().BeNull();
        matched.MatchedDropoffStop.Should().NotBeNull();
        matched.MatchedDropoffStop!.City.Should().Be("Põltsamaa");
        matched.MatchedDropoffStop.Address.Should().BeNull();
        matched.EstimatedPickupAt.Should().BeCloseTo(departure.AddMinutes(60), TimeSpan.FromSeconds(2));
        matched.SegmentPrice.Should().BeGreaterThan(0m).And.BeLessThan(20m);
        matched.LegRemainingSeatCount.Should().Be(2);

        // 2. Plain-text reverse stop order: Põltsamaa -> Paide must NOT match
        var reverseSearch = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=P%C3%B5ltsamaa&destinationCity=Paide");
        reverseSearch!.Items.Select(i => i.Id).Should().NotContain(offer.Id);

        // 3. Single-sided origin-only corridor search at Paide matches
        var originOnlySearch = await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.8856&originLng=25.5572&maxDetourKm=25");
        var originOnlyItem = originOnlySearch!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        originOnlyItem.MatchedPickupStop!.City.Should().Be("Paide");
        originOnlyItem.MatchedDropoffStop!.City.Should().Be("Tartu");
        originOnlyItem.SegmentPrice.Should().Be(13m); // 20 - 7 explicit PriceFromStart
    }

    [Fact]
    public async Task StopBooking_EnforcesForwardOrder_FreesMidRouteSeatsPerLeg_AndExposesEtaAndManifestData()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-book-driver-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        var passAJwt = await RegisterAsync(passAClient, "Alice", $"ms-book-a-{Guid.NewGuid():N}@test.ee");
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passAJwt);

        var passBClient = CreateClient();
        var passBJwt = await RegisterAsync(passBClient, "Bob", $"ms-book-b-{Guid.NewGuid():N}@test.ee");
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passBJwt);

        var passCClient = CreateClient();
        var passCJwt = await RegisterAsync(passCClient, "Charlie", $"ms-book-c-{Guid.NewGuid():N}@test.ee");
        passCClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passCJwt);

        var departure = DateTime.UtcNow.AddDays(20);

        // 1-seat Instant Book offer: Tallinn -> Paide (+50m, 6€) -> Tartu (16€)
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
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "777LEG" },
            AvailableSeatCount = 1,
            Price = 16m,
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideId = offer!.StopLocations![0].Id!.Value;

        // Invalid: same stop for pickup & dropoff (400)
        var sameStopResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = paideId,
            DropoffStopId = paideId
        });
        sameStopResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Invalid: unknown stop id (400)
        var unknownStopResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = Guid.NewGuid()
        });
        unknownStopResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Alice books Tallinn -> Paide (1 seat, Instant Book -> Accepted, price defaults to 6€)
        var aliceResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = null,
            DropoffStopId = paideId
        });
        aliceResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var aliceMatch = await aliceResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        aliceMatch!.Status.Should().Be("Accepted");
        aliceMatch.Price.Should().Be(6m);
        aliceMatch.SegmentPrice.Should().Be(6m);
        aliceMatch.EstimatedPickupAt.Should().BeCloseTo(departure, TimeSpan.FromSeconds(2));
        aliceMatch.MatchedPickupStop!.City.Should().Be("Tallinn");
        aliceMatch.MatchedPickupStop.IsRouteOrigin.Should().BeTrue();
        aliceMatch.MatchedDropoffStop!.City.Should().Be("Paide");
        aliceMatch.MatchedDropoffStop.Address.Should().Be("Keskväljak 12");

        // Search Paide -> Tartu still shows the offer with LegRemainingSeatCount == 1!
        var paideToTartuSearch = await passBClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Paide&destinationCity=Tartu");
        var bobSearchCard = paideToTartuSearch!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        bobSearchCard.LegRemainingSeatCount.Should().Be(1);
        bobSearchCard.SegmentPrice.Should().Be(10m);
        bobSearchCard.EstimatedPickupAt.Should().BeCloseTo(departure.AddMinutes(50), TimeSpan.FromSeconds(2));

        // Search Tallinn -> Tartu (default excludes full) does NOT return it because leg 0 is full
        var fullRouteSearch = await passCClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Tallinn&destinationCity=Tartu");
        fullRouteSearch!.Items.Select(i => i.Id).Should().NotContain(offer.Id);

        // Charlie tries Tallinn -> Tartu -> 409 Conflict (leg 0 has 0 seats)
        var charlieResp = await passCClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1
        });
        charlieResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Bob books Paide -> Tartu -> Accepted! Price defaults to 10€, EstimatedPickupAt = departure + 50m
        var bobResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = paideId,
            DropoffStopId = null
        });
        bobResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bobMatch = await bobResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        bobMatch!.Status.Should().Be("Accepted");
        bobMatch.Price.Should().Be(10m);
        bobMatch.SegmentPrice.Should().Be(10m);
        bobMatch.EstimatedPickupAt.Should().BeCloseTo(departure.AddMinutes(50), TimeSpan.FromSeconds(2));
        bobMatch.MatchedPickupStop!.City.Should().Be("Paide");
        bobMatch.MatchedDropoffStop!.City.Should().Be("Tartu");
        bobMatch.MatchedDropoffStop.IsRouteDestination.Should().BeTrue();

        // Bob's schedule exposes pickup stop + EstimatedPickupAt
        var bobSchedule = await passBClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule");
        var bobSchedItem = bobSchedule!.Items.Should().ContainSingle(i => i.Id == bobMatch.Id).Subject;
        bobSchedItem.MatchedPickupStop!.City.Should().Be("Paide");
        bobSchedItem.MatchedDropoffStop!.City.Should().Be("Tartu");
        bobSchedItem.EstimatedPickupAt.Should().BeCloseTo(departure.AddMinutes(50), TimeSpan.FromSeconds(2));
        bobSchedItem.SegmentPrice.Should().Be(10m);

        // Offer detail shows LegRemainingSeatCounts = [0, 0]
        var detail = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        detail!.LegRemainingSeatCounts.Should().Equal([0, 0]);
        detail.RemainingSeatCount.Should().Be(0);
    }

    [Fact]
    public async Task UpdatingOfferStops_PreservesStopIds_UpdatesEstimatedPickupAt_AndRejectsDeletingBookedStop()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-edit-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        var passAJwt = await RegisterAsync(passAClient, "Alice", $"ms-edit-a-{Guid.NewGuid():N}@test.ee");
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passAJwt);

        var passBClient = CreateClient();
        var passBJwt = await RegisterAsync(passBClient, "Bob", $"ms-edit-b-{Guid.NewGuid():N}@test.ee");
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passBJwt);

        var departure = DateTime.UtcNow.AddDays(22);

        // 1-seat Instant Book offer: Tallinn -> Paide (+50m, 6€) -> Põltsamaa (+80m, 10€) -> Tartu (16€)
        var createResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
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
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 2",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 10m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "321XYZ" },
            AvailableSeatCount = 1,
            Price = 16m,
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideId = offer!.StopLocations![0].Id!.Value;

        // Alice books Tallinn -> Paide, Bob books Paide -> Tartu (Põltsamaa is unbooked)
        var aliceResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = paideId
        });
        aliceResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var bobResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = paideId
        });
        bobResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Driver updates Paide offset (50 -> 75) & fare (6 -> 8) while removing unbooked Põltsamaa
        var updateResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            StopLocations =
            [
                new StopLocationModel
                {
                    Id = paideId,
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 75,
                    PriceFromStart = 8m
                }
            ],
            AvailableSeatCount = 1,
            Price = 16m,
            StartAt = departure,
            InstantBookEnabled = true
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Stop ID is preserved and LegRemainingSeatCounts still evaluates [0, 0] properly
        var updatedOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        updatedOffer!.StopLocations.Should().ContainSingle(s => s.Id == paideId && s.EstimatedOffsetMinutes == 75);
        updatedOffer.LegRemainingSeatCounts.Should().Equal([0, 0]);

        // Bob's EstimatedPickupAt is updated to departure + 75m even though StartAt did not change
        var bobSchedule = await passBClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule");
        var bobItem = bobSchedule!.Items.Should().ContainSingle().Subject;
        bobItem.EstimatedPickupAt.Should().BeCloseTo(departure.AddMinutes(75), TimeSpan.FromSeconds(2));
        bobItem.MatchedPickupStop!.StopId.Should().Be(paideId);
        bobItem.MatchedPickupStop.City.Should().Be("Paide");

        // Deleting a stop referenced by active bookings must be rejected with 409 Conflict
        var removeBookedResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            StopLocations = [],
            AvailableSeatCount = 1,
            Price = 16m,
            StartAt = departure,
            InstantBookEnabled = true
        });
        removeBookedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task NonCorridorSearch_WithMultiStopAcceptedBookings_PagesAccuratelyWithSqlAndLegRescue()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-page-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passClient = CreateClient();
        var passJwt = await RegisterAsync(passClient, "Passenger", $"ms-page-p-{Guid.NewGuid():N}@test.ee");
        passClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passJwt);

        var departure = DateTime.UtcNow.AddDays(25);
        var uniqueOriginCity = $"PaidePage{Guid.NewGuid():N}"[..16];
        var uniqueDestCity = $"TartuPage{Guid.NewGuid():N}"[..16];

        // Multi-stop offer: Origin -> uniqueOriginCity -> uniqueDestCity with 1 seat booked on first leg only
        var msResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = uniqueDestCity, Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = uniqueOriginCity,
                    Address = "Keskväljak 1",
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "111PAG" },
            AvailableSeatCount = 1,
            Price = 15m,
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure
        });
        msResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var msOffer = await msResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var stopId = msOffer!.StopLocations![0].Id!.Value;

        var bookFirstLegResp = await passClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{msOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = stopId
        });
        bookFirstLegResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 3 standard direct offers: uniqueOriginCity -> uniqueDestCity
        var expectedIds = new List<Guid> { msOffer.Id };
        for (var i = 0; i < 3; i++)
        {
            var directResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = uniqueOriginCity, Address = $"Start {i}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = uniqueDestCity, Address = $"Dest {i}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = $"20{i}PAG" },
                AvailableSeatCount = 2,
                Price = 12m,
                IsAd = true,
                StartAt = departure.AddHours(i + 1)
            });
            directResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var directOffer = await directResp.Content.ReadFromJsonAsync<TransportOfferModel>();
            expectedIds.Add(directOffer!.Id);
        }

        // Page 1 & Page 2 of non-corridor search should paginate across all 4 matching offers without gaps
        var page1 = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={uniqueOriginCity}&destinationCity={uniqueDestCity}&page=1&pageSize=2&sortBy=StartAtAsc");
        var page2 = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={uniqueOriginCity}&destinationCity={uniqueDestCity}&page=2&pageSize=2&sortBy=StartAtAsc");

        page1!.TotalCount.Should().Be(4);
        page1.Items.Should().HaveCount(2);
        page2!.TotalCount.Should().Be(4);
        page2.Items.Should().HaveCount(2);

        var combinedIds = page1.Items.Concat(page2.Items).Select(i => i.Id).ToList();
        combinedIds.Should().BeEquivalentTo(expectedIds);
    }

    [Fact]
    public async Task ReorderingStops_WithDisjointAcceptedBookings_Rejects409WhenAggregateLegCapacityExceeded()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-reorder-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        var passAJwt = await RegisterAsync(passAClient, "Alice", $"ms-reorder-a-{Guid.NewGuid():N}@test.ee");
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passAJwt);

        var passBClient = CreateClient();
        var passBJwt = await RegisterAsync(passBClient, "Bob", $"ms-reorder-b-{Guid.NewGuid():N}@test.ee");
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passBJwt);

        var departure = DateTime.UtcNow.AddDays(24);

        // 1-seat Instant Book offer: Tallinn -> Paide -> Põltsamaa -> Tartu
        var createResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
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
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 2",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 10m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "999ORD" },
            AvailableSeatCount = 1,
            Price = 16m,
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideId = offer!.StopLocations![0].Id!.Value;
        var poltsamaaId = offer.StopLocations[1].Id!.Value;

        // Disjoint accepted bookings: Alice books [Tallinn -> Paide] (1 seat), Bob books [Põltsamaa -> Tartu] (1 seat)
        var aliceResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = paideId
        });
        aliceResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var bobResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = poltsamaaId
        });
        bobResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Swapping Paide and Põltsamaa makes leg Põltsamaa -> Paide occupy 2/1 seats -> 409 Conflict
        var swapAtOneSeatResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            StopLocations =
            [
                new StopLocationModel
                {
                    Id = poltsamaaId,
                    OrderIndex = 0,
                    City = "Põltsamaa",
                    Address = "Kesk 2",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    Id = paideId,
                    OrderIndex = 1,
                    City = "Paide",
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 10m
                }
            ],
            AvailableSeatCount = 1,
            Price = 16m,
            StartAt = departure,
            InstantBookEnabled = true
        });
        swapAtOneSeatResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Offer stops and leg remaining seats must remain unchanged
        var unchangedOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        unchangedOffer!.StopLocations!.OrderBy(s => s.OrderIndex).Select(s => s.Id).Should().Equal(paideId, poltsamaaId);
        unchangedOffer.LegRemainingSeatCounts.Should().Equal([0, 1, 0]);

        // Reordering with AvailableSeatCount increased to 2 satisfies aggregate leg capacity and succeeds
        var swapAtTwoSeatsResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            StopLocations =
            [
                new StopLocationModel
                {
                    Id = poltsamaaId,
                    OrderIndex = 0,
                    City = "Põltsamaa",
                    Address = "Kesk 2",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    Id = paideId,
                    OrderIndex = 1,
                    City = "Paide",
                    Address = "Keskväljak 12",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 10m
                }
            ],
            AvailableSeatCount = 2,
            Price = 16m,
            StartAt = departure,
            InstantBookEnabled = true
        });
        swapAtTwoSeatsResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        updatedOffer!.StopLocations!.OrderBy(s => s.OrderIndex).Select(s => s.Id).Should().Equal(poltsamaaId, paideId);
        updatedOffer.LegRemainingSeatCounts.Should().Equal([1, 0, 1]);
    }
}