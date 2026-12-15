using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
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

public class RepeatRideAndCoTravelerIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RideShareWebApplicationFactory _factory;

    public RepeatRideAndCoTravelerIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<(HttpClient Client, Guid UserId)> CreateUserClientAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string firstName,
        string lastName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = db.Users.Single(u => u.Email == email);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();

        return (client, user.Id);
    }

    [Fact]
    public async Task CloneOfferAndNeed_EnforcesOwnershipAndFutureDate_AndClonesNonDestructively()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (owner, ownerId) = await CreateUserClientAsync(factory, $"owner-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        using var _o = owner;
        var (other, _) = await CreateUserClientAsync(factory, $"other-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        using var _other = other;

        // Create a past TransportOffer + past TransportNeed directly in DB so we verify cloning historical listings
        Guid pastOfferId;
        Guid pastNeedId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var startLoc = new Location { UserId = ownerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.437, Longitude = 24.7536, IsSnapshot = false };
            var destLoc = new Location { UserId = ownerId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.378, Longitude = 26.729, IsSnapshot = false };
            var vehicle = new Vehicle { UserId = ownerId, Make = "Skoda", Model = "Octavia", Color = "Blue", DefaultSeatCount = 4, Number = "111AAA", IsSnapshot = false };
            db.Location.AddRange(startLoc, destLoc);
            db.Vehicle.Add(vehicle);

            var pastOffer = new TransportOffer
            {
                UserId = ownerId,
                StartLocation = startLoc,
                DestinationLocation = destLoc,
                Vehicle = vehicle,
                AvailableSeatCount = 3,
                Price = 14m,
                IsAd = true,
                Description = "Morning ride",
                StartAt = DateTime.UtcNow.AddDays(-2),
                LuggageSize = ELuggageSize.Medium,
                PetsAllowed = false,
                SmokingAllowed = false,
                FlexiblePickup = true,
                InstantBookEnabled = true,
                InstantBookVerifiedOnly = true,
                InstantBookExcludeRecentNoShows = true,
                InstantBookMinRating = 4.2m,
                StopLocations =
                [
                    new TransportOfferStop { OrderIndex = 0, City = "Mäo", Address = "Mäo terminal", Latitude = 58.9, Longitude = 25.6, EstimatedOffsetMinutes = 55, PriceFromStart = 7m },
                    new TransportOfferStop { OrderIndex = 1, City = "Põltsamaa", Address = "Kesk 2", Latitude = 58.65, Longitude = 25.97, EstimatedOffsetMinutes = 80, PriceFromStart = 10m }
                ]
            };
            pastOffer.ConfigurePayment(14m, [EPaymentMethod.Cash, EPaymentMethod.BankTransfer], "EE123");
            db.TransportOffer.Add(pastOffer);

            var pastNeed = new TransportNeed
            {
                UserId = ownerId,
                StartLocation = startLoc,
                DestinationLocation = destLoc,
                PersonCount = 2,
                Price = 12m,
                IsAd = true,
                Description = "Two seats needed",
                StartAt = DateTime.UtcNow.AddDays(-3),
                LuggageSize = ELuggageSize.Small,
                PetsAllowed = true,
                SmokingAllowed = false,
                FlexiblePickup = false
            };
            db.TransportNeed.Add(pastNeed);
            await db.SaveChangesAsync();
            pastOfferId = pastOffer.Id;
            pastNeedId = pastNeed.Id;
        }

        var futureAt = DateTime.UtcNow.AddDays(2);

        // 1. Unauthenticated -> 401
        var anonResp = await anon.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt,
            ReverseRoute = false,
            CopyStopLocations = true
        });
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Non-owner -> 403 Forbidden (both Offer and Need)
        var nonOwnerOfferResp = await other.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt,
            ReverseRoute = false,
            CopyStopLocations = true
        });
        nonOwnerOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var nonOwnerNeedResp = await other.PostAsJsonAsync($"api/v1/TransportNeeds/{pastNeedId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt,
            ReverseRoute = false
        });
        nonOwnerNeedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Past StartAt -> 400 BadRequest
        var pastStartResp = await owner.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = DateTime.UtcNow.AddHours(-1),
            ReverseRoute = false,
            CopyStopLocations = true
        });
        pastStartResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Reverse Offer clone with stops reverses route & stops and clears stop offsets/fares
        var reverseOfferResp = await owner.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt,
            ReverseRoute = true,
            CopyStopLocations = true
        });
        reverseOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reversedOffer = await reverseOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);
        reversedOffer.Should().NotBeNull();
        reversedOffer!.Id.Should().NotBe(pastOfferId);
        reversedOffer.IsAd.Should().BeTrue();
        reversedOffer.ScheduleId.Should().BeNull();
        reversedOffer.StartLocation!.City.Should().Be("Tartu");
        reversedOffer.DestinationLocation!.City.Should().Be("Tallinn");
        reversedOffer.AvailableSeatCount.Should().Be(3);
        reversedOffer.Price.Should().Be(14m);
        reversedOffer.Description.Should().Be("Morning ride");
        reversedOffer.LuggageSize.Should().Be("Medium");
        reversedOffer.FlexiblePickup.Should().BeTrue();
        reversedOffer.InstantBookEnabled.Should().BeTrue();
        reversedOffer.AcceptedPaymentMethods.Should().BeEquivalentTo(["Cash", "BankTransfer"]);
        reversedOffer.StopLocations.Should().HaveCount(2);
        reversedOffer.StopLocations![0].City.Should().Be("Põltsamaa");
        reversedOffer.StopLocations[0].EstimatedOffsetMinutes.Should().BeNull();
        reversedOffer.StopLocations[0].PriceFromStart.Should().BeNull();
        reversedOffer.StopLocations[1].City.Should().Be("Mäo");

        // 5. Offer clone with CopyStopLocations = false omits stops
        var noStopsResp = await owner.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt.AddHours(2),
            ReverseRoute = false,
            CopyStopLocations = false
        });
        noStopsResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var noStopsOffer = await noStopsResp.Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);
        noStopsOffer!.StartLocation!.City.Should().Be("Tallinn");
        noStopsOffer.DestinationLocation!.City.Should().Be("Tartu");
        noStopsOffer.StopLocations.Should().BeEmpty();

        // 6. Reverse Need clone swaps route and keeps preferences
        var reverseNeedResp = await owner.PostAsJsonAsync($"api/v1/TransportNeeds/{pastNeedId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt.AddHours(3),
            ReverseRoute = true
        });
        reverseNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reversedNeed = await reverseNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>(CaseInsensitiveJsonOptions);
        reversedNeed!.Id.Should().NotBe(pastNeedId);
        reversedNeed.IsAd.Should().BeTrue();
        reversedNeed.StartLocation!.City.Should().Be("Tartu");
        reversedNeed.DestinationLocation!.City.Should().Be("Tallinn");
        reversedNeed.PersonCount.Should().Be(2);
        reversedNeed.Price.Should().Be(12m);
        reversedNeed.PetsAllowed.Should().BeTrue();
        reversedNeed.LuggageSize.Should().Be("Small");

        // 6.5. Forward Offer clone with CopyStopLocations = true preserves stop order, offsets, and fares
        var forwardOfferResp = await owner.PostAsJsonAsync($"api/v1/TransportOffers/{pastOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt.AddHours(4),
            ReverseRoute = false,
            CopyStopLocations = true
        });
        forwardOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var forwardOffer = await forwardOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);
        forwardOffer!.StartLocation!.City.Should().Be("Tallinn");
        forwardOffer.DestinationLocation!.City.Should().Be("Tartu");
        forwardOffer.StopLocations.Should().HaveCount(2);
        forwardOffer.StopLocations![0].City.Should().Be("Mäo");
        forwardOffer.StopLocations[0].EstimatedOffsetMinutes.Should().Be(55);
        forwardOffer.StopLocations[0].PriceFromStart.Should().Be(7m);
        forwardOffer.StopLocations[1].City.Should().Be("Põltsamaa");

        // 7. Original past Offer and Need are untouched
        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var origOffer = await db.TransportOffer.AsNoTracking().Include(o => o.StartLocation).FirstAsync(o => o.Id == pastOfferId);
            origOffer.StartLocation!.City.Should().Be("Tallinn");
            origOffer.StartAt.Should().BeBefore(DateTime.UtcNow);
            var origNeed = await db.TransportNeed.AsNoTracking().Include(n => n.StartLocation).FirstAsync(n => n.Id == pastNeedId);
            origNeed.StartLocation!.City.Should().Be("Tallinn");
        }
    }

    [Fact]
    public async Task FrequentRoutes_ReturnsTopThreeCorridorsFromPastAdsAndCompletedRides()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (commuter, commuterId) = await CreateUserClientAsync(factory, $"commuter-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets");
        using var _c = commuter;
        var (_, driverId) = await CreateUserClientAsync(factory, $"driver-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Kask");
        var (_, paxAId) = await CreateUserClientAsync(factory, $"paxa-{Guid.NewGuid():N}@rideshare.ee", "P1", "A");
        var (_, paxBId) = await CreateUserClientAsync(factory, $"paxb-{Guid.NewGuid():N}@rideshare.ee", "P2", "B");

        Guid latestTallinnTartuOfferId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tln = new Location { UserId = commuterId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
            var trt = new Location { UserId = commuterId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
            var prn = new Location { UserId = commuterId, Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" };
            var nrv = new Location { UserId = commuterId, Country = "Estonia", City = "Narva", Address = "Kesk 1" };
            var drvTln = new Location { UserId = driverId, Country = "Estonia", City = "Tallinn", Address = "Balti 1" };
            var drvTrt = new Location { UserId = driverId, Country = "Estonia", City = "Tartu", Address = "Kesk 2" };
            var veh = new Vehicle { UserId = commuterId, Make = "VW", Model = "Golf", Number = "222BBB" };
            var drvVeh = new Vehicle { UserId = driverId, Make = "Audi", Model = "A4", Number = "333CCC" };
            db.Location.AddRange(tln, trt, prn, nrv, drvTln, drvTrt);
            db.Vehicle.AddRange(veh, drvVeh);

            // Corridor 1: Tallinn -> Tartu as Driver (3 past offers; newest has 2 completed passengers -> must count as 3, not 5)
            TransportOffer? newestOffer = null;
            for (var i = 0; i < 3; i++)
            {
                var o = new TransportOffer
                {
                    UserId = commuterId,
                    StartLocation = tln,
                    DestinationLocation = trt,
                    Vehicle = veh,
                    AvailableSeatCount = 3,
                    Price = i == 2 ? 15m : 12m,
                    IsAd = true,
                    StartAt = DateTime.UtcNow.AddDays(-10 + i)
                };
                o.ConfigurePayment(o.Price, [EPaymentMethod.Cash], null);
                db.TransportOffer.Add(o);
                newestOffer = o;
            }

            // Two completed passenger matches on newestOffer (should NOT inflate TripCount beyond 3)
            foreach (var paxId in new[] { paxAId, paxBId })
            {
                var counterNeed = new TransportNeed { UserId = paxId, StartLocation = tln, DestinationLocation = trt, PersonCount = 1, Price = 15m, IsAd = false, StartAt = newestOffer!.StartAt };
                var tr = new Transport { UserId = paxId, TransportNeed = counterNeed, TransportOffer = newestOffer };
                tr.Accept(DateTime.UtcNow.AddDays(-12));
                tr.Complete();
                db.Transports.Add(tr);
            }

            // Corridor 2: Tartu -> Tallinn as Passenger (2 completed counter-needs on driver's offers)
            for (var i = 0; i < 2; i++)
            {
                var drvOffer = new TransportOffer { UserId = driverId, StartLocation = drvTrt, DestinationLocation = drvTln, Vehicle = drvVeh, AvailableSeatCount = 2, Price = 11m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-5 + i) };
                drvOffer.ConfigurePayment(11m, [EPaymentMethod.Cash], null);
                var paxNeed = new TransportNeed { UserId = commuterId, StartLocation = drvTrt, DestinationLocation = drvTln, PersonCount = 1, Price = 11m, IsAd = false, StartAt = drvOffer.StartAt };
                var tr = new Transport { UserId = commuterId, TransportNeed = paxNeed, TransportOffer = drvOffer };
                tr.Accept(DateTime.UtcNow.AddDays(-6));
                tr.Complete();
                db.Transports.Add(tr);
            }

            // Corridor 3: Pärnu -> Tallinn as Driver (2 past offers)
            for (var i = 0; i < 2; i++)
            {
                var o = new TransportOffer { UserId = commuterId, StartLocation = prn, DestinationLocation = tln, Vehicle = veh, AvailableSeatCount = 2, Price = 10m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-15 + i) };
                o.ConfigurePayment(10m, [EPaymentMethod.Cash], null);
                db.TransportOffer.Add(o);
            }

            // Corridor 4: Narva -> Tallinn as Driver (1 past offer -> should be excluded by top 3 cap)
            var single = new TransportOffer { UserId = commuterId, StartLocation = nrv, DestinationLocation = tln, Vehicle = veh, AvailableSeatCount = 2, Price = 18m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-20) };
            single.ConfigurePayment(18m, [EPaymentMethod.Cash], null);
            db.TransportOffer.Add(single);

            await db.SaveChangesAsync();
            latestTallinnTartuOfferId = newestOffer!.Id;
        }

        (await anon.GetAsync("api/v1/Transports/frequent-routes")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var resp = await commuter.GetAsync("api/v1/Transports/frequent-routes");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var routes = await resp.Content.ReadFromJsonAsync<List<FrequentRouteModel>>(CaseInsensitiveJsonOptions);
        routes.Should().NotBeNull();
        routes!.Should().HaveCount(3);

        routes![0].OriginCity.Should().Be("Tallinn");
        routes[0].DestinationCity.Should().Be("Tartu");
        routes[0].Role.Should().Be("Driver");
        routes[0].SourceAdType.Should().Be("Offer");
        routes[0].SourceAdId.Should().Be(latestTallinnTartuOfferId);
        routes[0].TripCount.Should().Be(3);
        routes[0].TypicalPrice.Should().Be(12m);
        routes[0].TypicalSeats.Should().Be(3);

        routes[1].OriginCity.Should().Be("Tartu");
        routes[1].DestinationCity.Should().Be("Tallinn");
        routes[1].Role.Should().Be("Passenger");
        routes[1].SourceAdType.Should().Be("Need");
        routes[1].TripCount.Should().Be(2);

        routes[2].OriginCity.Should().Be("Pärnu");
        routes[2].DestinationCity.Should().Be("Tallinn");
        routes[2].TripCount.Should().Be(2);
    }

    [Fact]
    public async Task PriorCompletedRidesWithViewer_CountsSharedCompletedRidesAcrossProfileAdsAndMatches()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (driver, driverId) = await CreateUserClientAsync(factory, $"drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Juht");
        using var _d = driver;
        var (passenger, passengerId) = await CreateUserClientAsync(factory, $"pax-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Reisija");
        using var _p = passenger;
        var (stranger, _) = await CreateUserClientAsync(factory, $"str-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Võõras");
        using var _s = stranger;

        Guid activeOfferId;
        Guid activeNeedId;
        Guid activeMatchId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tln = new Location { UserId = driverId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
            var trt = new Location { UserId = driverId, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
            var veh = new Vehicle { UserId = driverId, Make = "Volvo", Model = "V60", Number = "444DDD" };
            db.Location.AddRange(tln, trt);
            db.Vehicle.Add(veh);

            // 2 Completed rides between driver & passenger (1 where driver posted Offer, 1 where passenger posted Need)
            var pastOffer = new TransportOffer { UserId = driverId, StartLocation = tln, DestinationLocation = trt, Vehicle = veh, AvailableSeatCount = 3, Price = 15m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-10) };
            pastOffer.ConfigurePayment(15m, [EPaymentMethod.Cash], null);
            var counterNeed = new TransportNeed { UserId = passengerId, StartLocation = tln, DestinationLocation = trt, PersonCount = 1, Price = 15m, IsAd = false, StartAt = pastOffer.StartAt };
            var tr1 = new Transport { UserId = passengerId, TransportOffer = pastOffer, TransportNeed = counterNeed };
            tr1.Accept(DateTime.UtcNow.AddDays(-11));
            tr1.Complete();

            var pastNeed = new TransportNeed { UserId = passengerId, StartLocation = trt, DestinationLocation = tln, PersonCount = 1, Price = 14m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-6) };
            var counterOffer = new TransportOffer { UserId = driverId, StartLocation = trt, DestinationLocation = tln, Vehicle = veh, AvailableSeatCount = 2, Price = 14m, IsAd = false, StartAt = pastNeed.StartAt };
            counterOffer.ConfigurePayment(14m, [EPaymentMethod.Cash], null);
            var tr2 = new Transport { UserId = driverId, TransportNeed = pastNeed, TransportOffer = counterOffer };
            tr2.Accept(DateTime.UtcNow.AddDays(-7));
            tr2.Complete();

            // 1 Cancelled ride between them (must NOT count)
            var cancelledOffer = new TransportOffer { UserId = driverId, StartLocation = tln, DestinationLocation = trt, Vehicle = veh, AvailableSeatCount = 2, Price = 15m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(-4) };
            cancelledOffer.ConfigurePayment(15m, [EPaymentMethod.Cash], null);
            var cancelledNeed = new TransportNeed { UserId = passengerId, StartLocation = tln, DestinationLocation = trt, PersonCount = 1, Price = 15m, IsAd = false, StartAt = cancelledOffer.StartAt };
            var tr3 = new Transport { UserId = passengerId, TransportOffer = cancelledOffer, TransportNeed = cancelledNeed };
            tr3.Accept(DateTime.UtcNow.AddDays(-5));
            tr3.Cancel("Plans changed", passengerId, DateTime.UtcNow.AddDays(-5));

            // Active future offer + submitted match from passenger
            var futureOffer = new TransportOffer { UserId = driverId, StartLocation = tln, DestinationLocation = trt, Vehicle = veh, AvailableSeatCount = 3, Price = 15m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(3) };
            futureOffer.ConfigurePayment(15m, [EPaymentMethod.Cash], null);
            var futureCounterNeed = new TransportNeed { UserId = passengerId, StartLocation = tln, DestinationLocation = trt, PersonCount = 1, Price = 15m, IsAd = false, StartAt = futureOffer.StartAt };
            var activeMatch = new Transport { UserId = passengerId, TransportOffer = futureOffer, TransportNeed = futureCounterNeed };

            // Active future need by passenger
            var futureNeed = new TransportNeed { UserId = passengerId, StartLocation = trt, DestinationLocation = tln, PersonCount = 1, Price = 12m, IsAd = true, StartAt = DateTime.UtcNow.AddDays(4) };

            db.Transports.AddRange(tr1, tr2, tr3, activeMatch);
            db.TransportNeed.Add(futureNeed);
            await db.SaveChangesAsync();

            activeOfferId = futureOffer.Id;
            activeNeedId = futureNeed.Id;
            activeMatchId = activeMatch.Id;
        }

        // 1. Public profile: passenger sees 2, anonymous sees 0, stranger sees 0, self sees 0
        var paxProfileView = await (await passenger.GetAsync($"api/v1/Users/{driverId}/public-profile")).Content.ReadFromJsonAsync<PublicUserProfileModel>(CaseInsensitiveJsonOptions);
        paxProfileView!.PriorCompletedRidesWithViewer.Should().Be(2);

        var anonProfileView = await (await anon.GetAsync($"api/v1/Users/{driverId}/public-profile")).Content.ReadFromJsonAsync<PublicUserProfileModel>(CaseInsensitiveJsonOptions);
        anonProfileView!.PriorCompletedRidesWithViewer.Should().Be(0);

        var strangerProfileView = await (await stranger.GetAsync($"api/v1/Users/{driverId}/public-profile")).Content.ReadFromJsonAsync<PublicUserProfileModel>(CaseInsensitiveJsonOptions);
        strangerProfileView!.PriorCompletedRidesWithViewer.Should().Be(0);

        var selfProfileView = await (await driver.GetAsync($"api/v1/Users/{driverId}/public-profile")).Content.ReadFromJsonAsync<PublicUserProfileModel>(CaseInsensitiveJsonOptions);
        selfProfileView!.PriorCompletedRidesWithViewer.Should().Be(0);

        // 2. TransportOfferModel & TransportNeedModel
        var offerForPax = await (await passenger.GetAsync($"api/v1/TransportOffers/{activeOfferId}")).Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);
        offerForPax!.PriorCompletedRidesWithViewer.Should().Be(2);
        var offerForStranger = await (await stranger.GetAsync($"api/v1/TransportOffers/{activeOfferId}")).Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);
        offerForStranger!.PriorCompletedRidesWithViewer.Should().Be(0);

        var needForDriver = await (await driver.GetAsync($"api/v1/TransportNeeds/{activeNeedId}")).Content.ReadFromJsonAsync<TransportNeedModel>(CaseInsensitiveJsonOptions);
        needForDriver!.PriorCompletedRidesWithViewer.Should().Be(2);

        // 3. TransportMatchModel via GetForOffer and GetById
        var matchesResp = await driver.GetAsync($"api/v1/Transports/for-offer/{activeOfferId}");
        matchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var matchesJson = await matchesResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(matchesJson))
        {
            var items = doc.RootElement.GetProperty("items");
            items.GetArrayLength().Should().Be(1);
            items[0].GetProperty("priorCompletedRidesWithViewer").GetInt32().Should().Be(2);
        }

        var matchByIdForPax = await (await passenger.GetAsync($"api/v1/Transports/{activeMatchId}")).Content.ReadFromJsonAsync<TransportMatchModel>(CaseInsensitiveJsonOptions);
        matchByIdForPax!.PriorCompletedRidesWithViewer.Should().Be(2);
    }

    [Fact]
    public async Task CloneCounterRecords_FromRequestForOfferAndOfferForNeed_ReturnNotFoundWithoutCopyingLocationsOrExposingAddresses()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        var (driver, driverId) = await CreateUserClientAsync(factory, $"drv-clone-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Driver");
        using var _d = driver;
        var (passenger, passengerId) = await CreateUserClientAsync(factory, $"pax-clone-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Passenger");
        using var _p = passenger;

        var futureAt = DateTime.UtcNow.AddDays(3);

        // 1. Driver posts a public TransportOffer with private street addresses; passenger submits RequestForOffer
        var createOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Driver Secret Pickup 42",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Driver Secret Dropoff 99",
                Latitude = 58.378,
                Longitude = 26.729
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Color = "Blue",
                DefaultSeatCount = 4,
                Number = "123XYZ"
            },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureAt
        });
        createOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = await createOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>(CaseInsensitiveJsonOptions);

        var requestResp = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{createdOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1
        });
        requestResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var requestMatch = await requestResp.Content.ReadFromJsonAsync<TransportMatchModel>(CaseInsensitiveJsonOptions);
        var counterNeedId = requestMatch!.TransportNeedId;

        // Passenger attempts to clone their own counter-Need (IsAd = false) before acceptance -> 404 NotFound, no address leak, no Location copy
        var cloneCounterNeedResp = await passenger.PostAsJsonAsync($"api/v1/TransportNeeds/{counterNeedId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt.AddDays(1),
            ReverseRoute = false
        });
        cloneCounterNeedResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var cloneCounterNeedBody = await cloneCounterNeedResp.Content.ReadAsStringAsync();
        cloneCounterNeedBody.Should().NotContain("Driver Secret Pickup 42");
        cloneCounterNeedBody.Should().NotContain("Driver Secret Dropoff 99");

        // 2. Passenger posts a public TransportNeed with private street addresses; driver submits OfferForNeed
        var createNeedResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Passenger Secret Pickup 7",
                Latitude = 58.3859,
                Longitude = 24.4971
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Passenger Secret Dropoff 88",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = futureAt.AddHours(2)
        });
        createNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = await createNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>(CaseInsensitiveJsonOptions);

        var offerForNeedResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{createdNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Volvo",
                Model = "V60",
                Color = "Silver",
                DefaultSeatCount = 4,
                Number = "987ZYX"
            },
            AvailableSeatCount = 2,
            Price = 14m
        });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerMatch = await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>(CaseInsensitiveJsonOptions);
        var counterOfferId = offerMatch!.TransportOfferId;

        // Driver attempts to clone their own counter-Offer (IsAd = false) before acceptance -> 404 NotFound, no address leak, no Location copy
        var cloneCounterOfferResp = await driver.PostAsJsonAsync($"api/v1/TransportOffers/{counterOfferId}/clone", new CloneTransportAdRequest
        {
            StartAt = futureAt.AddDays(2),
            ReverseRoute = false,
            CopyStopLocations = true
        });
        cloneCounterOfferResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var cloneCounterOfferBody = await cloneCounterOfferResp.Content.ReadAsStringAsync();
        cloneCounterOfferBody.Should().NotContain("Passenger Secret Pickup 7");
        cloneCounterOfferBody.Should().NotContain("Passenger Secret Dropoff 88");

        // 3. Verify DB state: no snapshot locations or cloned ads were created from counter-records
        using var verifyScope = factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();

        var counterNeed = await db.TransportNeed.AsNoTracking().SingleAsync(n => n.Id == counterNeedId);
        counterNeed.IsAd.Should().BeFalse();

        var counterOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == counterOfferId);
        counterOffer.IsAd.Should().BeFalse();

        (await db.TransportNeed.AsNoTracking().CountAsync(n => n.UserId == passengerId))
            .Should().Be(2); // 1 counter-Need + 1 legitimate public Need created in step 2
        (await db.TransportOffer.AsNoTracking().CountAsync(o => o.UserId == driverId))
            .Should().Be(2); // 1 legitimate public Offer created in step 1 + 1 counter-Offer

        (await db.Location.AsNoTracking().AnyAsync(l =>
                l.UserId == passengerId
                && (l.Address == "Driver Secret Pickup 42" || l.Address == "Driver Secret Dropoff 99")))
            .Should().BeFalse();
        (await db.Location.AsNoTracking().AnyAsync(l =>
                l.UserId == driverId
                && (l.Address == "Passenger Secret Pickup 7" || l.Address == "Passenger Secret Dropoff 88")))
            .Should().BeFalse();
    }
}