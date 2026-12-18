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
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
                AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
            StartAt = departure,
            InstantBookEnabled = true
        });
        swapAtTwoSeatsResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        updatedOffer!.StopLocations!.OrderBy(s => s.OrderIndex).Select(s => s.Id).Should().Equal(poltsamaaId, paideId);
        updatedOffer.LegRemainingSeatCounts.Should().Equal([1, 0, 1]);
    }

    [Fact]
    public async Task SearchWithMaxPrice_EvaluatesMatchedSegmentPriceForPlainTextAndCorridorSubSegments()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-price-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passClient = CreateClient();
        var passJwt = await RegisterAsync(passClient, "Passenger", $"ms-price-p-{Guid.NewGuid():N}@test.ee");
        passClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passJwt);

        var departure = DateTime.UtcNow.AddDays(26);
        var uniqueOrigin = $"Orig{Guid.NewGuid():N}"[..12];
        var uniqueStopA = $"StopA{Guid.NewGuid():N}"[..12];
        var uniqueStopB = $"StopB{Guid.NewGuid():N}"[..12];
        var uniqueDest = $"Dest{Guid.NewGuid():N}"[..12];

        // Multi-stop offer A: Origin -> StopA (6€) -> StopB (14€) -> Dest (25€), 2 seats
        var offerAResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueOrigin,
                Address = "Start 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueDest,
                Address = "Dest 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = uniqueStopA,
                    Address = "Stop A 1",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = uniqueStopB,
                    Address = "Stop B 1",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 14m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "101PRC" },
            AvailableSeatCount = 2,
            Price = 25m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerA = (await offerAResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Direct offer B (no intermediate stops): StopA -> StopB (18€)
        var offerBResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueStopA,
                Address = "Direct Start",
                Latitude = 58.8856,
                Longitude = 25.5572
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueStopB,
                Address = "Direct Dest",
                Latitude = 58.6525,
                Longitude = 25.9706
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Yaris", Number = "202PRC" },
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure.AddHours(1)
        });
        offerBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerB = (await offerBResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Multi-stop offer C: Origin -> StopA (15€) -> Dest (25€), 1 seat, with first leg booked (global seats = 0, leg StopA->Dest = 1, SegmentPrice = 10€)
        var offerCResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueOrigin,
                Address = "Start 2",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = uniqueDest,
                Address = "Dest 2",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = uniqueStopA,
                    Address = "Stop A 2",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 15m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A3", Number = "303PRC" },
            AvailableSeatCount = 1,
            Price = 25m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure.AddHours(2)
        });
        offerCResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerC = (await offerCResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var offerCStopAId = offerC.StopLocations![0].Id!.Value;

        var bookFirstLegResp = await passClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerC.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = offerCStopAId
        });
        bookFirstLegResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 1. Plain-text StopA -> StopB with maxPrice=10: includes Offer A (SegmentPrice=8€ <= 10€ despite full Price=25€), excludes Offer B (18€ > 10€)
        var plainStopAToB = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={uniqueStopA}&destinationCity={uniqueStopB}&maxPrice=10");
        var matchedA = plainStopAToB!.Items.Should().ContainSingle(i => i.Id == offerA.Id).Subject;
        matchedA.SegmentPrice.Should().Be(8m);
        plainStopAToB.Items.Select(i => i.Id).Should().NotContain(offerB.Id);

        // 2. Plain-text StopA -> Dest with maxPrice=10: excludes Offer A (SegmentPrice=19€ > 10€), includes Offer C (SegmentPrice=10€ <= 10€ and legRemaining=1 despite global seats=0 and full Price=25€)
        var plainStopAToDest = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={uniqueStopA}&destinationCity={uniqueDest}&maxPrice=10");
        var matchedC = plainStopAToDest!.Items.Should().ContainSingle(i => i.Id == offerC.Id).Subject;
        matchedC.SegmentPrice.Should().Be(10m);
        matchedC.LegRemainingSeatCount.Should().Be(1);
        plainStopAToDest.Items.Select(i => i.Id).Should().NotContain(offerA.Id);

        // 3. Corridor search StopA (58.8856, 25.5572) -> StopB (58.6525, 25.9706) with maxPrice=10: includes Offer A (8€), excludes Offer B (18€) and Offer C (doesn't go to StopB / full-route price > 10)
        var corridorSearch = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originLat=58.8856&originLng=25.5572&destLat=58.6525&destLng=25.9706&maxDetourKm=5&maxPrice=10&fromDate={Uri.EscapeDataString(departure.AddMinutes(-5).ToString("O"))}&toDate={Uri.EscapeDataString(departure.AddHours(3).ToString("O"))}");
        corridorSearch!.Items.Select(i => i.Id).Should().Contain(offerA.Id);
        corridorSearch.Items.Select(i => i.Id).Should().NotContain(offerB.Id);
        corridorSearch.Items.First(i => i.Id == offerA.Id).SegmentPrice.Should().Be(8m);

        // 4. MaxPrice=10 without any origin/destination/corridor filter must still filter by full-route Price (excludes Offer A & Offer C)
        var globalSearch = await passClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?maxPrice=10&fromDate={Uri.EscapeDataString(departure.AddMinutes(-5).ToString("O"))}&toDate={Uri.EscapeDataString(departure.AddHours(3).ToString("O"))}");
        globalSearch!.Items.Select(i => i.Id).Should().NotContain(offerA.Id);
        globalSearch.Items.Select(i => i.Id).Should().NotContain(offerC.Id);
    }

    [Fact]
    public async Task OfferDetail_ExposesOwnerOnlyBookedStopIds_ForSubmittedAndAcceptedMatchesOnly()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-bookedids-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        var passAJwt = await RegisterAsync(passAClient, "Alice", $"ms-bookedids-a-{Guid.NewGuid():N}@test.ee");
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passAJwt);

        var passBClient = CreateClient();
        var passBJwt = await RegisterAsync(passBClient, "Bob", $"ms-bookedids-b-{Guid.NewGuid():N}@test.ee");
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passBJwt);

        var anonClient = CreateClient();
        var departure = DateTime.UtcNow.AddDays(27);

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
                Address = "Raekoja 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Kose", Address = "Kesk 1" },
                new StopLocationModel { OrderIndex = 1, City = "Paide", Address = "Keskväljak 2" },
                new StopLocationModel { OrderIndex = 2, City = "Põltsamaa", Address = "Jõe 3" }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "404BKD" },
            AvailableSeatCount = 2,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = false,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var koseId = offer.StopLocations![0].Id!.Value;
        var paideId = offer.StopLocations[1].Id!.Value;

        // Before any matches: owner sees empty BookedStopIds, non-owners/anonymous see null
        var initialOwner = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        initialOwner!.IsOwner.Should().BeTrue();
        initialOwner.BookedStopIds.Should().NotBeNull().And.BeEmpty();

        var initialAnon = await anonClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        initialAnon!.IsOwner.Should().BeFalse();
        initialAnon.BookedStopIds.Should().BeNull();

        // Alice submits a request Tallinn -> Kose (Submitted)
        var aliceReqResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = koseId
        });
        aliceReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var aliceMatch = (await aliceReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        aliceMatch.Status.Should().Be("Submitted");

        var afterSubmitOwner = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        afterSubmitOwner!.BookedStopIds.Should().Equal([koseId]);

        // Even the submitting passenger and other users must not see BookedStopIds
        var afterSubmitAlice = await passAClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        afterSubmitAlice!.BookedStopIds.Should().BeNull();
        var afterSubmitBob = await passBClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        afterSubmitBob!.BookedStopIds.Should().BeNull();

        // Driver accepts Alice's match (Accepted) and Bob submits Paide -> Tartu (Submitted)
        (await driverClient.PostAsync($"api/v1/Transports/{aliceMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var bobReqResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = paideId
        });
        bobReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bobMatch = (await bobReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var mixedOwner = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        mixedOwner!.BookedStopIds.Should().Equal([koseId, paideId]);

        // Accepted passenger and anonymous still do not receive BookedStopIds
        var mixedAlice = await passAClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        mixedAlice!.BookedStopIds.Should().BeNull();
        var mixedAnon = await anonClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        mixedAnon!.BookedStopIds.Should().BeNull();

        // Declining Bob's match removes Paide from BookedStopIds while keeping Kose
        (await driverClient.PostAsync($"api/v1/Transports/{bobMatch.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var afterDeclineOwner = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        afterDeclineOwner!.BookedStopIds.Should().Equal([koseId]);
    }

    [Fact]
    public async Task DeleteOffer_WithStopLevelMatchesInActiveAndTerminalStatuses_SucceedsAndSoftDeletesStops()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-del-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passSubmittedClient = CreateClient();
        passSubmittedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passSubmittedClient, "Sub", $"ms-del-sub-{Guid.NewGuid():N}@test.ee"));

        var passAcceptedClient = CreateClient();
        passAcceptedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passAcceptedClient, "Acc", $"ms-del-acc-{Guid.NewGuid():N}@test.ee"));

        var passCancelledClient = CreateClient();
        passCancelledClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passCancelledClient, "Can", $"ms-del-can-{Guid.NewGuid():N}@test.ee"));

        var passDeniedClient = CreateClient();
        passDeniedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passDeniedClient, "Den", $"ms-del-den-{Guid.NewGuid():N}@test.ee"));

        var passExpiredClient = CreateClient();
        passExpiredClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passExpiredClient, "Exp", $"ms-del-exp-{Guid.NewGuid():N}@test.ee"));

        var departure = DateTime.UtcNow.AddDays(30);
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
                Address = "Raekoja 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Kose", Address = "Kesk 1", Latitude = 59.1886, Longitude = 25.1689, EstimatedOffsetMinutes = 35 },
                new StopLocationModel { OrderIndex = 1, City = "Paide", Address = "Keskväljak 2", Latitude = 58.8856, Longitude = 25.5572, EstimatedOffsetMinutes = 65 },
                new StopLocationModel { OrderIndex = 2, City = "Põltsamaa", Address = "Jõe 3", Latitude = 58.6525, Longitude = 25.9706, EstimatedOffsetMinutes = 90 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "500DEL" },
            AvailableSeatCount = 4,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = false,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var koseId = offer.StopLocations![0].Id!.Value;
        var paideId = offer.StopLocations[1].Id!.Value;
        var poltsamaaId = offer.StopLocations[2].Id!.Value;

        // 1. Submitted match referencing DropoffStopId = Kose
        var submittedResp = await passSubmittedClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = koseId
        });
        submittedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var submittedMatch = (await submittedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // 2. Accepted match referencing PickupStopId = Paide
        var acceptedResp = await passAcceptedClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = paideId
        });
        acceptedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var acceptedMatch = (await acceptedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{acceptedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Cancelled match referencing DropoffStopId = Paide
        var cancelledResp = await passCancelledClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = paideId
        });
        cancelledResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cancelledMatch = (await cancelledResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passCancelledClient.PostAsJsonAsync($"api/v1/Transports/{cancelledMatch.Id}/cancel", new CancelTransportRequest { Reason = "Changed plans" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Denied match referencing PickupStopId = Põltsamaa
        var deniedResp = await passDeniedClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = poltsamaaId
        });
        deniedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var deniedMatch = (await deniedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{deniedMatch.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Expired match referencing PickupStopId = Kose & DropoffStopId = Põltsamaa
        var expiredResp = await passExpiredClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = koseId,
            DropoffStopId = poltsamaaId
        });
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var expiredMatch = (await expiredResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        using (var expireScope = _factory.Services.CreateScope())
        {
            var db = expireScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expiredEntity = await db.Transports.FirstAsync(t => t.Id == expiredMatch.Id);
            expiredEntity.Expire();
            await db.SaveChangesAsync();
        }

        // Delete offer must succeed with 204 NoContent without FK violations
        var deleteResp = await driverClient.DeleteAsync($"api/v1/TransportOffers/{offer.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();

        var persistedOffer = await verifyDb.TransportOffer.AsNoTracking().FirstAsync(o => o.Id == offer.Id);
        persistedOffer.IsDeleted.Should().BeTrue();
        persistedOffer.DeletedAt.Should().NotBeNull();

        var persistedStops = await verifyDb.TransportOfferStops.AsNoTracking()
            .Where(s => s.TransportOfferId == offer.Id)
            .OrderBy(s => s.OrderIndex)
            .ToListAsync();
        persistedStops.Should().HaveCount(3);
        persistedStops.Should().OnlyContain(s => s.IsDeleted && s.DeletedAt != null);
        persistedStops.Should().OnlyContain(s => s.Coordinates != null);

        var persistedMatches = await verifyDb.Transports.AsNoTracking()
            .Where(t => t.TransportOfferId == offer.Id)
            .ToDictionaryAsync(t => t.Id);
        persistedMatches[submittedMatch.Id].Status.Should().Be(ETransportStatus.Cancelled);
        persistedMatches[submittedMatch.Id].DropoffStopId.Should().Be(koseId);
        persistedMatches[acceptedMatch.Id].Status.Should().Be(ETransportStatus.Cancelled);
        persistedMatches[acceptedMatch.Id].PickupStopId.Should().Be(paideId);
        persistedMatches[cancelledMatch.Id].Status.Should().Be(ETransportStatus.Cancelled);
        persistedMatches[cancelledMatch.Id].DropoffStopId.Should().Be(paideId);
        persistedMatches[deniedMatch.Id].Status.Should().Be(ETransportStatus.Denied);
        persistedMatches[deniedMatch.Id].PickupStopId.Should().Be(poltsamaaId);
        persistedMatches[expiredMatch.Id].Status.Should().Be(ETransportStatus.Expired);
        persistedMatches[expiredMatch.Id].PickupStopId.Should().Be(koseId);
        persistedMatches[expiredMatch.Id].DropoffStopId.Should().Be(poltsamaaId);
    }

    [Fact]
    public async Task DeleteSchedule_WithStopLevelMatchesOnRecurringOccurrences_SucceedsAndSoftDeletesStops()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-delsched-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passAClient, "Alice", $"ms-delsched-a-{Guid.NewGuid():N}@test.ee"));

        var passBClient = CreateClient();
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passBClient, "Bob", $"ms-delsched-b-{Guid.NewGuid():N}@test.ee"));

        var firstDeparture = DateTime.UtcNow.AddDays(32);
        var secondDeparture = firstDeparture.AddDays(2);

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
                Address = "Raekoja 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Paide", Address = "Keskväljak 2", Latitude = 58.8856, Longitude = 25.5572, EstimatedOffsetMinutes = 60 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Number = "500SCH" },
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = false,
            StartAt = firstDeparture,
            RecurrenceDates = [secondDeparture],
            ScheduleName = "Weekly Tallinn-Tartu"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var primaryOffer = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        primaryOffer.ScheduleId.Should().NotBeNull();
        var scheduleId = primaryOffer.ScheduleId!.Value;

        List<(Guid OfferId, Guid StopId)> occurrences;
        using (var lookupScope = _factory.Services.CreateScope())
        {
            var db = lookupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offers = await db.TransportOffer.AsNoTracking()
                .Include(o => o.StopLocations)
                .Where(o => o.ScheduleId == scheduleId && !o.IsDeleted)
                .OrderBy(o => o.StartAt)
                .ToListAsync();
            offers.Should().HaveCount(2);
            occurrences = offers.Select(o => (o.Id, o.StopLocations!.Single(s => !s.IsDeleted).Id)).ToList();
        }

        // Occurrence 1: Accepted match referencing PickupStopId + Denied match referencing DropoffStopId
        var occ1AcceptedResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{occurrences[0].OfferId}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = occurrences[0].StopId
        });
        occ1AcceptedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var occ1AcceptedMatch = (await occ1AcceptedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{occ1AcceptedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var occ1DeniedResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{occurrences[0].OfferId}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = occurrences[0].StopId
        });
        occ1DeniedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var occ1DeniedMatch = (await occ1DeniedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{occ1DeniedMatch.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Occurrence 2: Submitted match referencing DropoffStopId
        var occ2SubmittedResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{occurrences[1].OfferId}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = occurrences[1].StopId
        });
        occ2SubmittedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var occ2SubmittedMatch = (await occ2SubmittedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Delete entire schedule must succeed with 204 NoContent without FK violations
        var deleteResp = await driverClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var offerIds = occurrences.Select(o => o.OfferId).ToArray();

        var persistedOffers = await verifyDb.TransportOffer.AsNoTracking()
            .Where(o => offerIds.Contains(o.Id))
            .ToListAsync();
        persistedOffers.Should().HaveCount(2);
        persistedOffers.Should().OnlyContain(o => o.IsDeleted && o.DeletedAt != null);

        var persistedStops = await verifyDb.TransportOfferStops.AsNoTracking()
            .Where(s => offerIds.Contains(s.TransportOfferId))
            .ToListAsync();
        persistedStops.Should().HaveCount(2);
        persistedStops.Should().OnlyContain(s => s.IsDeleted && s.DeletedAt != null && s.Coordinates != null);

        var persistedMatches = await verifyDb.Transports.AsNoTracking()
            .Where(t => offerIds.Contains(t.TransportOfferId))
            .ToDictionaryAsync(t => t.Id);
        persistedMatches[occ1AcceptedMatch.Id].Status.Should().Be(ETransportStatus.Cancelled);
        persistedMatches[occ1AcceptedMatch.Id].PickupStopId.Should().Be(occurrences[0].StopId);
        persistedMatches[occ1DeniedMatch.Id].Status.Should().Be(ETransportStatus.Denied);
        persistedMatches[occ1DeniedMatch.Id].DropoffStopId.Should().Be(occurrences[0].StopId);
        persistedMatches[occ2SubmittedMatch.Id].Status.Should().Be(ETransportStatus.Cancelled);
        persistedMatches[occ2SubmittedMatch.Id].DropoffStopId.Should().Be(occurrences[1].StopId);
    }

    [Fact]
    public async Task UpdateOffer_RemovingUnbookedStopsReferencedByTerminalMatches_SucceedsAndSoftDeletesRemovedStops()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-updstop-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passCancelledClient = CreateClient();
        passCancelledClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passCancelledClient, "Can", $"ms-updstop-can-{Guid.NewGuid():N}@test.ee"));

        var passDeniedClient = CreateClient();
        passDeniedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passDeniedClient, "Den", $"ms-updstop-den-{Guid.NewGuid():N}@test.ee"));

        var passExpiredClient = CreateClient();
        passExpiredClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(passExpiredClient, "Exp", $"ms-updstop-exp-{Guid.NewGuid():N}@test.ee"));

        var departure = DateTime.UtcNow.AddDays(35);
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
                Address = "Raekoja 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Kose", Address = "Kesk 1", Latitude = 59.1886, Longitude = 25.1689, EstimatedOffsetMinutes = 35 },
                new StopLocationModel { OrderIndex = 1, City = "Paide", Address = "Keskväljak 2", Latitude = 58.8856, Longitude = 25.5572, EstimatedOffsetMinutes = 65 },
                new StopLocationModel { OrderIndex = 2, City = "Põltsamaa", Address = "Jõe 3", Latitude = 58.6525, Longitude = 25.9706, EstimatedOffsetMinutes = 90 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "500UPD" },
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = false,
            StartAt = departure
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var koseId = offer.StopLocations![0].Id!.Value;
        var paideStop = offer.StopLocations[1];
        var paideId = paideStop.Id!.Value;
        var poltsamaaId = offer.StopLocations[2].Id!.Value;

        // Terminal match 1: Cancelled referencing DropoffStopId = Kose
        var cancelledResp = await passCancelledClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = koseId
        });
        cancelledResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cancelledMatch = (await cancelledResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passCancelledClient.PostAsJsonAsync($"api/v1/Transports/{cancelledMatch.Id}/cancel", new CancelTransportRequest { Reason = "No longer needed" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Terminal match 2: Denied referencing PickupStopId = Põltsamaa
        var deniedResp = await passDeniedClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = poltsamaaId
        });
        deniedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var deniedMatch = (await deniedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{deniedMatch.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Terminal match 3: Expired referencing PickupStopId = Kose & DropoffStopId = Põltsamaa
        var expiredResp = await passExpiredClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            PickupStopId = koseId,
            DropoffStopId = poltsamaaId
        });
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var expiredMatch = (await expiredResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        using (var expireScope = _factory.Services.CreateScope())
        {
            var db = expireScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expiredEntity = await db.Transports.FirstAsync(t => t.Id == expiredMatch.Id);
            expiredEntity.Expire();
            await db.SaveChangesAsync();
        }

        // Update offer removing Kose and Põltsamaa while keeping Paide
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
                    City = paideStop.City,
                    Address = paideStop.Address,
                    Latitude = paideStop.Latitude,
                    Longitude = paideStop.Longitude,
                    EstimatedOffsetMinutes = paideStop.EstimatedOffsetMinutes
                }
            ],
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = departure
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        updatedOffer!.StopLocations.Should().ContainSingle(s => s.Id == paideId && s.City == "Paide");

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stopsById = await verifyDb.TransportOfferStops.AsNoTracking()
            .Where(s => s.TransportOfferId == offer.Id)
            .ToDictionaryAsync(s => s.Id);

        stopsById.Should().HaveCount(3);
        stopsById[paideId].IsDeleted.Should().BeFalse();
        stopsById[koseId].IsDeleted.Should().BeTrue();
        stopsById[koseId].DeletedAt.Should().NotBeNull();
        stopsById[koseId].Coordinates.Should().NotBeNull();
        stopsById[poltsamaaId].IsDeleted.Should().BeTrue();
        stopsById[poltsamaaId].DeletedAt.Should().NotBeNull();
        stopsById[poltsamaaId].Coordinates.Should().NotBeNull();
    }

    [Fact]
    public async Task LinkedOfferStopMatch_PopulatesSegmentMetadataAcrossEndpoints_AndRefreshesEstimatedPickupOnOfferUpdate()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-linked-drv-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passengerClient = CreateClient();
        var passengerJwt = await RegisterAsync(passengerClient, "Passenger", $"ms-linked-pass-{Guid.NewGuid():N}@test.ee");
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerJwt);

        var adHocDriverClient = CreateClient();
        var adHocDriverJwt = await RegisterAsync(adHocDriverClient, "AdHoc", $"ms-linked-adhoc-{Guid.NewGuid():N}@test.ee");
        adHocDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adHocDriverJwt);

        var departure = DateTime.UtcNow.AddDays(36);

        // Offer: Tallinn -> Paide (+50m, 6€) -> Põltsamaa (+80m, 11€) -> Tartu (16€)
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
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 2",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 80,
                    PriceFromStart = 11m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "522LNK" },
            AvailableSeatCount = 3,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = false,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStop = offer.StopLocations![0];
        var poltsamaaStop = offer.StopLocations[1];
        var paideId = paideStop.Id!.Value;
        var poltsamaaId = poltsamaaStop.Id!.Value;

        // Passenger creates a ride need: Paide -> Põltsamaa
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Paide",
                Address = "Bussijaam 1",
                Latitude = 58.8856,
                Longitude = 25.5572
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Põltsamaa",
                Address = "Lossi 1",
                Latitude = 58.6525,
                Longitude = 25.9706
            },
            PersonCount = 1,
            Price = 5m,
            IsAd = true,
            StartAt = departure.AddMinutes(50)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Driver links existing offer on segment Paide -> Põltsamaa
        var linkResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            ExistingOfferId = offer.Id,
            PickupStopId = paideId,
            DropoffStopId = poltsamaaId
        });
        linkResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var linkedMatch = (await linkResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Control: second driver submits an ad-hoc offer (TransportOffer.IsAd == false) on the same need
        var adHocResp = await adHocDriverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Honda", Model = "Civic", Number = "522ADH" },
            AvailableSeatCount = 2,
            Price = 5m
        });
        adHocResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var adHocMatch = (await adHocResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var initialExpectedPickup = departure.AddMinutes(50);

        // 1. Creation response & GET /api/v1/Transports/{id} (driver sees addresses; passenger sees redacted addresses while Submitted)
        linkedMatch.MatchedPickupStop.Should().NotBeNull();
        linkedMatch.MatchedPickupStop!.StopId.Should().Be(paideId);
        linkedMatch.MatchedPickupStop.City.Should().Be("Paide");
        linkedMatch.MatchedPickupStop.Address.Should().Be("Keskväljak 12");
        linkedMatch.MatchedDropoffStop.Should().NotBeNull();
        linkedMatch.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        linkedMatch.MatchedDropoffStop.City.Should().Be("Põltsamaa");
        linkedMatch.MatchedDropoffStop.Address.Should().Be("Kesk 2");
        linkedMatch.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        linkedMatch.SegmentPrice.Should().Be(5m);
        linkedMatch.LegRemainingSeatCount.Should().Be(3);

        var passengerById = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{linkedMatch.Id}");
        passengerById!.MatchedPickupStop!.StopId.Should().Be(paideId);
        passengerById.MatchedPickupStop.City.Should().Be("Paide");
        passengerById.MatchedPickupStop.Address.Should().BeNull();
        passengerById.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        passengerById.MatchedDropoffStop.City.Should().Be("Põltsamaa");
        passengerById.MatchedDropoffStop.Address.Should().BeNull();
        passengerById.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        passengerById.SegmentPrice.Should().Be(5m);
        passengerById.LegRemainingSeatCount.Should().Be(3);

        // 2. GET /api/v1/Transports/for-need/{needId}
        var forNeed = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        var linkedInForNeed = forNeed!.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id).Subject;
        linkedInForNeed.MatchedPickupStop!.StopId.Should().Be(paideId);
        linkedInForNeed.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        linkedInForNeed.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        linkedInForNeed.SegmentPrice.Should().Be(5m);
        linkedInForNeed.LegRemainingSeatCount.Should().Be(3);

        var adHocInForNeed = forNeed.Items.Should().ContainSingle(m => m.Id == adHocMatch.Id).Subject;
        adHocInForNeed.MatchedPickupStop.Should().BeNull();
        adHocInForNeed.MatchedDropoffStop.Should().BeNull();
        adHocInForNeed.EstimatedPickupAt.Should().BeNull();
        adHocInForNeed.SegmentPrice.Should().BeNull();
        adHocInForNeed.LegRemainingSeatCount.Should().BeNull();

        // 3. GET /api/v1/Transports/for-offer/{offerId}
        var forOffer = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        var linkedInForOffer = forOffer!.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id).Subject;
        linkedInForOffer.MatchedPickupStop!.StopId.Should().Be(paideId);
        linkedInForOffer.MatchedPickupStop.Address.Should().Be("Keskväljak 12");
        linkedInForOffer.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        linkedInForOffer.MatchedDropoffStop.Address.Should().Be("Kesk 2");
        linkedInForOffer.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        linkedInForOffer.SegmentPrice.Should().Be(5m);
        linkedInForOffer.LegRemainingSeatCount.Should().Be(3);

        // 4. GET /api/v1/Transports/schedule (both driver and passenger)
        var driverSchedule = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule");
        var driverSchedItem = driverSchedule!.Items.Should().ContainSingle(i => i.Id == linkedMatch.Id).Subject;
        driverSchedItem.TargetAdType.Should().Be("Need");
        driverSchedItem.MatchedPickupStop!.StopId.Should().Be(paideId);
        driverSchedItem.MatchedPickupStop.Address.Should().Be("Keskväljak 12");
        driverSchedItem.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        driverSchedItem.MatchedDropoffStop.Address.Should().Be("Kesk 2");
        driverSchedItem.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        driverSchedItem.SegmentPrice.Should().Be(5m);
        driverSchedItem.LegRemainingSeatCount.Should().Be(3);

        var passengerSchedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule");
        var passengerSchedItem = passengerSchedule!.Items.Should().ContainSingle(i => i.Id == linkedMatch.Id).Subject;
        passengerSchedItem.TargetAdType.Should().Be("Need");
        passengerSchedItem.MatchedPickupStop!.StopId.Should().Be(paideId);
        passengerSchedItem.MatchedPickupStop.Address.Should().BeNull();
        passengerSchedItem.MatchedDropoffStop!.StopId.Should().Be(poltsamaaId);
        passengerSchedItem.MatchedDropoffStop.Address.Should().BeNull();
        passengerSchedItem.EstimatedPickupAt.Should().BeCloseTo(initialExpectedPickup, TimeSpan.FromSeconds(2));
        passengerSchedItem.SegmentPrice.Should().Be(5m);
        passengerSchedItem.LegRemainingSeatCount.Should().Be(3);

        var adHocSchedItem = passengerSchedule.Items.Should().ContainSingle(i => i.Id == adHocMatch.Id).Subject;
        adHocSchedItem.MatchedPickupStop.Should().BeNull();
        adHocSchedItem.MatchedDropoffStop.Should().BeNull();
        adHocSchedItem.EstimatedPickupAt.Should().BeNull();
        adHocSchedItem.SegmentPrice.Should().BeNull();
        adHocSchedItem.LegRemainingSeatCount.Should().BeNull();

        // 5. Passenger accepts linked-offer match -> LegRemainingSeatCount decrements to 2 & addresses unlock
        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{linkedMatch.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var acceptedById = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{linkedMatch.Id}");
        acceptedById!.LegRemainingSeatCount.Should().Be(2);
        acceptedById.MatchedPickupStop!.Address.Should().Be("Keskväljak 12");
        acceptedById.MatchedDropoffStop!.Address.Should().Be("Kesk 2");

        // 6. Driver reschedules offer StartAt (+60m) and updates Paide stop offset (50m -> 65m)
        var rescheduledDeparture = departure.AddHours(1);
        var updatedExpectedPickup = rescheduledDeparture.AddMinutes(65);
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
                    City = paideStop.City,
                    Address = paideStop.Address,
                    Latitude = paideStop.Latitude,
                    Longitude = paideStop.Longitude,
                    EstimatedOffsetMinutes = 65,
                    PriceFromStart = 6m
                },
                new StopLocationModel
                {
                    Id = poltsamaaId,
                    OrderIndex = 1,
                    City = poltsamaaStop.City,
                    Address = poltsamaaStop.Address,
                    Latitude = poltsamaaStop.Latitude,
                    Longitude = poltsamaaStop.Longitude,
                    EstimatedOffsetMinutes = 95,
                    PriceFromStart = 11m
                }
            ],
            AvailableSeatCount = 3,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = rescheduledDeparture
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 7. Verify refreshed EstimatedPickupAt across GET {id}, for-need, for-offer, and schedule
        var refreshedById = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{linkedMatch.Id}");
        refreshedById!.EstimatedPickupAt.Should().BeCloseTo(updatedExpectedPickup, TimeSpan.FromSeconds(2));
        refreshedById.LegRemainingSeatCount.Should().Be(2);

        var refreshedForNeed = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        refreshedForNeed!.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id).Subject
            .EstimatedPickupAt.Should().BeCloseTo(updatedExpectedPickup, TimeSpan.FromSeconds(2));

        var refreshedForOffer = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        refreshedForOffer!.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id).Subject
            .EstimatedPickupAt.Should().BeCloseTo(updatedExpectedPickup, TimeSpan.FromSeconds(2));

        var refreshedPassengerSchedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule");
        var refreshedPassengerSchedItem = refreshedPassengerSchedule!.Items.Should().ContainSingle(i => i.Id == linkedMatch.Id).Subject;
        refreshedPassengerSchedItem.EstimatedPickupAt.Should().BeCloseTo(updatedExpectedPickup, TimeSpan.FromSeconds(2));
        refreshedPassengerSchedItem.MatchedPickupStop!.Address.Should().Be("Keskväljak 12");
        refreshedPassengerSchedItem.MatchedDropoffStop!.Address.Should().Be("Kesk 2");
        refreshedPassengerSchedItem.LegRemainingSeatCount.Should().Be(2);

        var refreshedDriverSchedule = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule");
        refreshedDriverSchedule!.Items.Should().ContainSingle(i => i.Id == linkedMatch.Id).Subject
            .EstimatedPickupAt.Should().BeCloseTo(updatedExpectedPickup, TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task LatestAndMyAds_ReportLegAwareMinimumRemainingSeatCount_WhenNonOverlappingStopBookingsExist()
    {
        var driverClient = CreateClient();
        var driverJwt = await RegisterAsync(driverClient, "Driver", $"ms-latest-driver-{Guid.NewGuid():N}@test.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        var passAClient = CreateClient();
        var passAJwt = await RegisterAsync(passAClient, "Alice", $"ms-latest-a-{Guid.NewGuid():N}@test.ee");
        passAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passAJwt);

        var passBClient = CreateClient();
        var passBJwt = await RegisterAsync(passBClient, "Bob", $"ms-latest-b-{Guid.NewGuid():N}@test.ee");
        passBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passBJwt);

        var departure = DateTime.UtcNow.AddDays(25);

        // 4-seat Instant Book offer: Tallinn -> Paide -> Tartu
        // Non-overlapping bookings: 2 seats Tallinn -> Paide (2 free on leg 0) and 3 seats Paide -> Tartu (1 free on leg 1).
        // Naive global sum: max(0, 4 - (2 + 3)) = 0; leg-aware min remaining: min(2, 1) = 1.
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 20",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 20",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 20",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 50,
                    PriceFromStart = 6m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "552LEG" },
            AvailableSeatCount = 4,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideId = offer!.StopLocations![0].Id!.Value;

        var aliceResp = await passAClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 2,
            PickupStopId = null,
            DropoffStopId = paideId
        });
        aliceResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var aliceMatch = await aliceResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        aliceMatch!.Status.Should().Be("Accepted");

        var bobResp = await passBClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 3,
            PickupStopId = paideId,
            DropoffStopId = null
        });
        bobResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bobMatch = await bobResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        bobMatch!.Status.Should().Be("Accepted");

        // Detail endpoint baseline: legs [2, 1] -> RemainingSeatCount = 1
        var detail = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        detail!.LegRemainingSeatCounts.Should().Equal([2, 1]);
        detail.RemainingSeatCount.Should().Be(1);

        // Search endpoint baseline
        var search = await passAClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=Tallinn&destinationCity=Tartu");
        var searchCard = search!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        searchCard.RemainingSeatCount.Should().Be(1);

        // Latest feed must report leg-aware RemainingSeatCount = 1 (not 0)
        var latest = await passAClient.GetFromJsonAsync<List<TransportAdListModel>>("api/v1/Transports/Latest?count=50");
        var latestCard = latest!.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        latestCard.RemainingSeatCount.Should().Be(1);

        // My Ads must report leg-aware RemainingSeatCount = 1 (not 0)
        var mine = await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine");
        var mineCard = mine!.Items.Should().ContainSingle(i => i.Id == offer.Id).Subject;
        mineCard.RemainingSeatCount.Should().Be(1);
    }
}