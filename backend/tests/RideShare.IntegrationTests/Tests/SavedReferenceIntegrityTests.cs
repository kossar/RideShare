using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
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
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SavedReferenceIntegrityTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public SavedReferenceIntegrityTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string emailPrefix)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"{emailPrefix}-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Saved",
            LastName = "Ref"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);
        return client;
    }

    private static async Task<LocationModel> CreateLocationAsync(
        HttpClient client,
        string city,
        string address)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = city,
            Address = address
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<LocationModel>())!;
    }

    private static async Task<VehicleModel> CreateVehicleAsync(
        HttpClient client,
        string make,
        string model,
        string number)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = make,
            Model = model,
            Number = number
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<VehicleModel>())!;
    }

    [Fact]
    public async Task TransportNeed_Put_UpdatesSavedLocationIds_AndRejectsForeignOrNonexistentIds()
    {
        using var owner = await CreateAuthenticatedClientAsync("need-put-owner");
        using var other = await CreateAuthenticatedClientAsync("need-put-other");

        var locA = await CreateLocationAsync(owner, "Tallinn", "Viru 1");
        var locB = await CreateLocationAsync(owner, "Tartu", "Raekoja 1");
        var locC = await CreateLocationAsync(owner, "Pärnu", "Rüütli 10");
        var foreignLoc = await CreateLocationAsync(other, "Narva", "Peetri 5");

        var createResp = await owner.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = locA.Id,
            DestinationLocationId = locB.Id,
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Switch both StartLocationId and DestinationLocationId without inline location objects
        var updateByIds = new TransportNeedModel
        {
            Id = created.Id,
            StartLocationId = locC.Id,
            DestinationLocationId = locA.Id,
            StartLocation = null,
            DestinationLocation = null,
            PersonCount = created.PersonCount,
            Price = 15m,
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{created.Id}", updateByIds))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterFirstPut = (await owner.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{created.Id}"))!;
        afterFirstPut.StartLocationId.Should().Be(locC.Id);
        afterFirstPut.StartLocation!.City.Should().Be("Pärnu");
        afterFirstPut.StartLocation.Address.Should().Be("Rüütli 10");
        afterFirstPut.DestinationLocationId.Should().Be(locA.Id);
        afterFirstPut.DestinationLocation!.City.Should().Be("Tallinn");
        afterFirstPut.Price.Should().Be(15m);

        // Changing StartLocationId wins even if stale inline StartLocation object is still attached
        afterFirstPut.StartLocationId = locB.Id;
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{created.Id}", afterFirstPut))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterSecondPut = (await owner.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{created.Id}"))!;
        afterSecondPut.StartLocationId.Should().Be(locB.Id);
        afterSecondPut.StartLocation!.City.Should().Be("Tartu");

        // Cross-user IDOR and nonexistent IDs are rejected with 404 without altering the need
        var foreignStartPut = new TransportNeedModel
        {
            Id = created.Id,
            StartLocationId = foreignLoc.Id,
            DestinationLocationId = locA.Id,
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{created.Id}", foreignStartPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var foreignDestPut = new TransportNeedModel
        {
            Id = created.Id,
            StartLocationId = locB.Id,
            DestinationLocationId = foreignLoc.Id,
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{created.Id}", foreignDestPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var missingStartPut = new TransportNeedModel
        {
            Id = created.Id,
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = locA.Id,
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportNeeds/{created.Id}", missingStartPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var afterRejected = (await owner.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{created.Id}"))!;
        afterRejected.StartLocationId.Should().Be(locB.Id);
        afterRejected.DestinationLocationId.Should().Be(locA.Id);
    }

    [Fact]
    public async Task TransportOffer_Put_UpdatesSavedLocationAndVehicleIds_AndRejectsForeignOrNonexistentIds()
    {
        using var owner = await CreateAuthenticatedClientAsync("offer-put-owner");
        using var other = await CreateAuthenticatedClientAsync("offer-put-other");

        var locA = await CreateLocationAsync(owner, "Tallinn", "Viru 1");
        var locB = await CreateLocationAsync(owner, "Tartu", "Raekoja 1");
        var locC = await CreateLocationAsync(owner, "Viljandi", "Lossi 2");
        var veh1 = await CreateVehicleAsync(owner, "Skoda", "Octavia", "111AAA");
        var veh2 = await CreateVehicleAsync(owner, "Volvo", "XC60", "222BBB");

        var foreignLoc = await CreateLocationAsync(other, "Narva", "Peetri 5");
        var foreignVeh = await CreateVehicleAsync(other, "BMW", "X5", "999ZZZ");

        var createResp = await owner.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = locA.Id,
            DestinationLocationId = locB.Id,
            VehicleId = veh1.Id,
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var updateByIds = new TransportOfferModel
        {
            Id = created.Id,
            StartLocationId = locC.Id,
            DestinationLocationId = locA.Id,
            VehicleId = veh2.Id,
            StartLocation = null,
            DestinationLocation = null,
            Vehicle = null,
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", updateByIds))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterPut = (await owner.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{created.Id}"))!;
        afterPut.StartLocationId.Should().Be(locC.Id);
        afterPut.StartLocation!.City.Should().Be("Viljandi");
        afterPut.DestinationLocationId.Should().Be(locA.Id);
        afterPut.DestinationLocation!.City.Should().Be("Tallinn");
        afterPut.VehicleId.Should().Be(veh2.Id);
        afterPut.Vehicle!.Make.Should().Be("Volvo");
        afterPut.Vehicle.Number.Should().Be("222BBB");
        afterPut.Price.Should().Be(18m);

        // Cross-user IDOR and nonexistent IDs are rejected with 404
        var foreignLocPut = new TransportOfferModel
        {
            Id = created.Id,
            StartLocationId = foreignLoc.Id,
            DestinationLocationId = locA.Id,
            VehicleId = veh2.Id,
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", foreignLocPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var foreignVehPut = new TransportOfferModel
        {
            Id = created.Id,
            StartLocationId = locC.Id,
            DestinationLocationId = locA.Id,
            VehicleId = foreignVeh.Id,
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", foreignVehPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var missingVehPut = new TransportOfferModel
        {
            Id = created.Id,
            StartLocationId = locC.Id,
            DestinationLocationId = locA.Id,
            VehicleId = Guid.NewGuid(),
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = created.StartAt
        };
        (await owner.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", missingVehPut))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var afterRejected = (await owner.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{created.Id}"))!;
        afterRejected.StartLocationId.Should().Be(locC.Id);
        afterRejected.DestinationLocationId.Should().Be(locA.Id);
        afterRejected.VehicleId.Should().Be(veh2.Id);
    }

    [Fact]
    public async Task EditingSavedLocationAndVehicle_DoesNotMutateActiveAdOrAcceptedRide()
    {
        using var driver = await CreateAuthenticatedClientAsync("edit-guard-drv");
        using var passenger = await CreateAuthenticatedClientAsync("edit-guard-pas");

        var startLoc = await CreateLocationAsync(driver, "Tallinn", "Viru 1");
        var destLoc = await CreateLocationAsync(driver, "Tartu", "Raekoja 1");
        var vehicle = await CreateVehicleAsync(driver, "Skoda", "Octavia", "123ABC");

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var reqResp = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Driver edits saved start location and vehicle in Profile
        startLoc.City = "Pärnu";
        startLoc.Address = "Rüütli 99";
        (await driver.PutAsJsonAsync($"api/v1/Locations/{startLoc.Id}", startLoc))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        vehicle.Make = "Audi";
        vehicle.Model = "A6";
        vehicle.Number = "999NEW";
        (await driver.PutAsJsonAsync($"api/v1/Vehicles/{vehicle.Id}", vehicle))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Driver's saved location and vehicle show the updated values without duplicate snapshot rows
        var updatedLoc = (await driver.GetFromJsonAsync<LocationModel>($"api/v1/Locations/{startLoc.Id}"))!;
        updatedLoc.City.Should().Be("Pärnu");
        updatedLoc.Address.Should().Be("Rüütli 99");

        var driverLocs = (await driver.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!;
        driverLocs.TotalCount.Should().Be(2);

        var updatedVeh = (await driver.GetFromJsonAsync<VehicleModel>($"api/v1/Vehicles/{vehicle.Id}"))!;
        updatedVeh.Make.Should().Be("Audi");
        updatedVeh.Model.Should().Be("A6");
        updatedVeh.Number.Should().Be("999NEW");

        var driverVehs = (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!;
        driverVehs.TotalCount.Should().Be(1);

        // Active ad and accepted booking retain their original route and vehicle details
        var offerAfter = (await driver.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        offerAfter.StartLocation!.City.Should().Be("Tallinn");
        offerAfter.StartLocation.Address.Should().Be("Viru 1");
        offerAfter.Vehicle!.Make.Should().Be("Skoda");
        offerAfter.Vehicle.Model.Should().Be("Octavia");
        offerAfter.Vehicle.Number.Should().Be("123ABC");

        var matchesAfter = (await driver.GetFromJsonAsync<PagedResult<TransportMatchModel>>($"api/v1/Transports/for-offer/{offer.Id}"))!;
        matchesAfter.Items.Should().ContainSingle(m =>
            m.Id == match.Id
            && m.Vehicle != null
            && m.Vehicle.Make == "Skoda"
            && m.Vehicle.Model == "Octavia"
            && m.Vehicle.Number == "123ABC");

        var passengerSchedule = (await passenger.GetFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule"))!;
        passengerSchedule.Items.Should().ContainSingle(s =>
            s.TargetAdId == offer.Id
            && s.OriginCity == "Tallinn"
            && s.OriginAddress == "Viru 1"
            && s.DestinationCity == "Tartu");
    }

    [Fact]
    public async Task DeletingSavedLocationAndVehicle_PreservesReferencedAdsAndAcceptedRides_WhileHidingFromProfile()
    {
        using var passenger = await CreateAuthenticatedClientAsync("del-guard-pas");
        using var driver = await CreateAuthenticatedClientAsync("del-guard-drv");

        var startLoc = await CreateLocationAsync(passenger, "Tallinn", "Narva mnt 5");
        var destLoc = await CreateLocationAsync(passenger, "Narva", "Peetri 2");
        var vehicle = await CreateVehicleAsync(driver, "Volvo", "V60", "555VOL");

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 1,
            Price = 16m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var counterOfferResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            VehicleId = vehicle.Id,
            AvailableSeatCount = 2,
            Price = 16m
        });
        counterOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await counterOfferResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger deletes saved start location; driver deletes saved vehicle
        (await passenger.DeleteAsync($"api/v1/Locations/{startLoc.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await driver.DeleteAsync($"api/v1/Vehicles/{vehicle.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Deleted resources are hidden from profile GET and list endpoints
        (await passenger.GetAsync($"api/v1/Locations/{startLoc.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var passengerLocs = (await passenger.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!;
        passengerLocs.Items.Should().NotContain(l => l.Id == startLoc.Id);

        (await driver.GetAsync($"api/v1/Vehicles/{vehicle.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var driverVehs = (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!;
        driverVehs.Items.Should().BeEmpty();

        // Deleted resources cannot be picked on new ads
        var reuseDeletedLoc = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(7)
        });
        reuseDeletedLoc.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var reuseDeletedVeh = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B 1" },
            VehicleId = vehicle.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(7)
        });
        reuseDeletedVeh.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Existing ad and accepted match remain intact and entities are NOT soft-deleted
        var needAfter = (await passenger.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{need.Id}"))!;
        needAfter.StartLocation!.City.Should().Be("Tallinn");
        needAfter.StartLocation.Address.Should().Be("Narva mnt 5");

        var matchesAfter = (await passenger.GetFromJsonAsync<PagedResult<TransportMatchModel>>($"api/v1/Transports/for-need/{need.Id}"))!;
        matchesAfter.Items.Should().ContainSingle(m =>
            m.Id == match.Id
            && m.Vehicle != null
            && m.Vehicle.Make == "Volvo"
            && m.Vehicle.Model == "V60"
            && m.Vehicle.Number == "555VOL");

        var driverSchedule = (await driver.GetFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule"))!;
        driverSchedule.Items.Should().ContainSingle(s =>
            s.TargetAdId == need.Id
            && s.OriginCity == "Tallinn"
            && s.DestinationCity == "Narva");

        // Updating another scalar field on the ad still succeeds when its location is a snapshot
        needAfter.Price = 18m;
        (await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", needAfter))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var locEntity = await db.Location.AsNoTracking().SingleAsync(l => l.Id == startLoc.Id);
        var vehEntity = await db.Vehicle.AsNoTracking().SingleAsync(v => v.Id == vehicle.Id);
        locEntity.IsDeleted.Should().BeFalse();
        locEntity.IsSnapshot.Should().BeTrue();
        vehEntity.IsDeleted.Should().BeFalse();
        vehEntity.IsSnapshot.Should().BeTrue();
    }

    [Fact]
    public async Task InlineAdAndCounterOfferAndEditClones_DefaultToSnapshots_UnlessOptedInToProfile()
    {
        using var driver = await CreateAuthenticatedClientAsync("snap-drv");
        using var passenger = await CreateAuthenticatedClientAsync("snap-pas");

        // 1. Driver posts an offer with inline locations and vehicle (Save*ToProfile omitted -> false)
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Inline Start 1", Latitude = 59.437, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Inline Dest 1", Latitude = 58.378, Longitude = 26.729 },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Color = "Blue", DefaultSeatCount = 4, Number = "111SNP" },
            AvailableSeatCount = 4,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        (await driver.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!.TotalCount.Should().Be(0);
        (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!.TotalCount.Should().Be(0);

        // 2. Driver edits inline address and vehicle -> cloned entities also stay snapshots
        (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Edited Start 2", Latitude = 59.44, Longitude = 24.76 },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Id = offer.DestinationLocation!.Id,
                Country = offer.DestinationLocation.Country,
                Province = offer.DestinationLocation.Province,
                City = offer.DestinationLocation.City,
                Address = offer.DestinationLocation.Address!,
                Description = offer.DestinationLocation.Description,
                Latitude = offer.DestinationLocation.Latitude,
                Longitude = offer.DestinationLocation.Longitude
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Color = "Silver", Number = "111SNP" },
            AvailableSeatCount = 4,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = offer.StartAt
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await driver.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!.TotalCount.Should().Be(0);
        (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!.TotalCount.Should().Be(0);

        // 3. Passenger posts a need opting in ONLY start location to profile
        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Saved Need Start 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Inline Need Dest 1" },
            SaveStartLocationToProfile = true,
            SaveDestinationLocationToProfile = false,
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var passengerLocs = (await passenger.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!;
        passengerLocs.Items.Should().ContainSingle(l => l.City == "Pärnu" && l.Address == "Saved Need Start 1");

        // 4. Driver submits counter-offer with inline vehicle (default snapshot) -> driver's saved vehicles remains empty
        var counterResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Color = "Red", Number = "222CNT" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        counterResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!.TotalCount.Should().Be(0);

        // 5. Driver posts another offer opting in vehicle & destination location to profile
        var optInOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Inline Narva 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Saved Dest 9" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Color = "Black", DefaultSeatCount = 3, Number = "333SAV" },
            SaveStartLocationToProfile = false,
            SaveDestinationLocationToProfile = true,
            SaveVehicleToProfile = true,
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        });
        optInOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var driverLocs = (await driver.GetFromJsonAsync<PagedResult<LocationModel>>("api/v1/Locations"))!;
        driverLocs.Items.Should().ContainSingle(l => l.Address == "Saved Dest 9");

        var driverVehs = (await driver.GetFromJsonAsync<PagedResult<VehicleModel>>("api/v1/Vehicles"))!;
        driverVehs.Items.Should().ContainSingle(v => v.Number == "333SAV" && v.Color == "Black" && v.DefaultSeatCount == 3);
    }

    [Fact]
    public async Task VehicleColorAndDefaultSeatCount_PersistThroughCrudAndExposeColorBeforePlateUnlock()
    {
        using var driver = await CreateAuthenticatedClientAsync("veh-meta-drv");
        using var passenger = await CreateAuthenticatedClientAsync("veh-meta-pas");

        var vehResp = await driver.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Color = "Silver",
            DefaultSeatCount = 3,
            Number = "777MET"
        });
        vehResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var veh = (await vehResp.Content.ReadFromJsonAsync<VehicleModel>())!;
        veh.Color.Should().Be("Silver");
        veh.DefaultSeatCount.Should().Be(3);

        // Invalid bounds rejected
        (await driver.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Color = "Silver",
            DefaultSeatCount = 51,
            Number = "778MET"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var locA = await CreateLocationAsync(driver, "Tallinn", "Viru 1");
        var locB = await CreateLocationAsync(driver, "Tartu", "Raekoja 1");

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = locA.Id,
            DestinationLocationId = locB.Id,
            VehicleId = veh.Id,
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Non-owner before acceptance sees vehicle Color, Make, Model, while Number stays masked (null)
        var publicOffer = (await passenger.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        publicOffer.Vehicle.Should().NotBeNull();
        publicOffer.Vehicle!.Color.Should().Be("Silver");
        publicOffer.Vehicle.Make.Should().Be("Toyota");
        publicOffer.Vehicle.Model.Should().Be("Corolla");
        publicOffer.Vehicle.Number.Should().BeNull();

        // Updating saved vehicle in profile snapshots the old color/seats for existing ad while updating profile vehicle
        (await driver.PutAsJsonAsync($"api/v1/Vehicles/{veh.Id}", new UpdateVehicleRequest
        {
            Id = veh.Id,
            Make = "Toyota",
            Model = "Corolla",
            Color = "White",
            DefaultSeatCount = 4,
            Number = "777MET"
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedSavedVeh = (await driver.GetFromJsonAsync<VehicleModel>($"api/v1/Vehicles/{veh.Id}"))!;
        updatedSavedVeh.Color.Should().Be("White");
        updatedSavedVeh.DefaultSeatCount.Should().Be(4);

        var offerAfterVehicleEdit = (await driver.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        offerAfterVehicleEdit.Vehicle!.Color.Should().Be("Silver");
        offerAfterVehicleEdit.Vehicle.DefaultSeatCount.Should().Be(3);
    }

    [Fact]
    public void AppDbContext_HasNoPendingModelChanges()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=rideshare_model_check")
            .Options;

        using var db = new AppDbContext(options);
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }
}