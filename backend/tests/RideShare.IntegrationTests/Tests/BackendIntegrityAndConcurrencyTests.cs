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
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class BackendIntegrityAndConcurrencyTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public BackendIntegrityAndConcurrencyTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private bool IsPostgres()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsNpgsql();
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Test",
            LastName = "User"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);
        return client;
    }

    [Fact]
    public async Task LocationAndVehicle_PutUpdates_PreserveCreatedAtAndSucceedOnPostgres()
    {
        var user = await CreateAuthenticatedClientAsync(email: $"integrity_lv_{Guid.NewGuid():N}@test.com");

        var createLocResp = await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        });
        createLocResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdLoc = await createLocResp.Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var createVehResp = await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "123ABC"
        });
        createVehResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdVeh = await createVehResp.Content.ReadFromJsonAsync<VehicleModel>();

        DateTime locCreatedAtBefore;
        DateTime vehCreatedAtBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            locCreatedAtBefore = (await db.Location.AsNoTracking().SingleAsync(l => l.Id == createdLoc!.Id)).CreatedAt;
            vehCreatedAtBefore = (await db.Vehicle.AsNoTracking().SingleAsync(v => v.Id == createdVeh!.Id)).CreatedAt;
        }

        locCreatedAtBefore.Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
        vehCreatedAtBefore.Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));

        createdLoc!.City = "Tartu";
        createdLoc.Address = "Raekoja plats 1";
        (await user.PutAsJsonAsync($"api/v1/Locations/{createdLoc.Id}", createdLoc))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        createdVeh!.Make = "Toyota";
        createdVeh.Model = "Corolla";
        (await user.PutAsJsonAsync($"api/v1/Vehicles/{createdVeh.Id}", createdVeh))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var locAfter = await db.Location.AsNoTracking().SingleAsync(l => l.Id == createdLoc.Id);
            var vehAfter = await db.Vehicle.AsNoTracking().SingleAsync(v => v.Id == createdVeh.Id);

            locAfter.City.Should().Be("Tartu");
            locAfter.CreatedAt.Should().Be(locCreatedAtBefore);
            locAfter.ModifiedAt.Should().NotBeNull();

            vehAfter.Make.Should().Be("Toyota");
            vehAfter.CreatedAt.Should().Be(vehCreatedAtBefore);
            vehAfter.ModifiedAt.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task TransportNeedAndOffer_PutUpdates_NormalizeStartAtToUtcAndIsolateSharedEntities()
    {
        var user = await CreateAuthenticatedClientAsync(email: $"integrity_ad_{Guid.NewGuid():N}@test.com");

        var startLoc = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        })).Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var destLoc = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Riia 2"
        })).Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var savedVehicle = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Volvo",
            Model = "XC60",
            Number = "777VVV"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var day1 = DateTime.UtcNow.AddDays(3);
        var day2 = DateTime.UtcNow.AddDays(4);

        // Create recurring TransportNeed sharing saved start/dest locations
        var createNeedResp = await user.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = startLoc!.Id,
            DestinationLocationId = destLoc!.Id,
            PersonCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = day1,
            RecurrenceDates = new List<DateTime> { day2 }
        });
        createNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var myNeeds = await (await user.GetAsync("api/v1/TransportNeeds/mine?page=1&pageSize=10"))
            .Content.ReadFromJsonAsync<PagedResult<Application.DTOs.Ad.TransportAdListModel>>();
        myNeeds!.Items.Should().HaveCount(2);

        var need1 = await (await user.GetAsync($"api/v1/TransportNeeds/{myNeeds.Items[0].Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var need2Id = myNeeds.Items[1].Id;

        // Offset-less Unspecified DateTimeKind is rejected with 400 ValidationProblemDetails
        need1!.StartAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(6), DateTimeKind.Unspecified);
        (await user.PutAsJsonAsync($"api/v1/TransportNeeds/{need1.Id}", need1))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Update occurrence #1 with Local DateTimeKind (offset-aware) and changed start city
        need1.StartAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(6), DateTimeKind.Local);
        need1.StartLocation!.City = "Pärnu";
        (await user.PutAsJsonAsync($"api/v1/TransportNeeds/{need1.Id}", need1))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var need1After = await (await user.GetAsync($"api/v1/TransportNeeds/{need1.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var need2After = await (await user.GetAsync($"api/v1/TransportNeeds/{need2Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var savedStartAfter = await (await user.GetAsync($"api/v1/Locations/{startLoc.Id}"))
            .Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        need1After!.StartLocation!.City.Should().Be("Pärnu");
        need1After.StartLocationId.Should().NotBe(startLoc.Id!.Value);
        need2After!.StartLocation!.City.Should().Be("Tallinn");
        savedStartAfter!.City.Should().Be("Tallinn");

        // Create recurring TransportOffer sharing saved locations and vehicle
        var createOfferResp = await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = startLoc.Id,
            DestinationLocationId = destLoc.Id,
            VehicleId = savedVehicle!.Id,
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = day1,
            RecurrenceDates = new List<DateTime> { day2 }
        });
        createOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var myOffers = await (await user.GetAsync("api/v1/TransportOffers/mine?page=1&pageSize=10"))
            .Content.ReadFromJsonAsync<PagedResult<Application.DTOs.Ad.TransportAdListModel>>();
        myOffers!.Items.Should().HaveCount(2);

        var offer1 = await (await user.GetAsync($"api/v1/TransportOffers/{myOffers.Items[0].Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var offer2Id = myOffers.Items[1].Id;

        offer1!.StartAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(7), DateTimeKind.Unspecified);
        (await user.PutAsJsonAsync($"api/v1/TransportOffers/{offer1.Id}", offer1))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        offer1.StartAt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(7), DateTimeKind.Local);
        offer1.DestinationLocation!.City = "Narva";
        offer1.Vehicle!.Make = "Audi";
        (await user.PutAsJsonAsync($"api/v1/TransportOffers/{offer1.Id}", offer1))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var offer1After = await (await user.GetAsync($"api/v1/TransportOffers/{offer1.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var offer2After = await (await user.GetAsync($"api/v1/TransportOffers/{offer2Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var savedDestAfter = await (await user.GetAsync($"api/v1/Locations/{destLoc.Id}"))
            .Content.ReadFromJsonAsync<CreateUpdateLocationModel>();
        var savedVehicleAfter = await (await user.GetAsync($"api/v1/Vehicles/{savedVehicle.Id}"))
            .Content.ReadFromJsonAsync<VehicleModel>();

        offer1After!.DestinationLocation!.City.Should().Be("Narva");
        offer1After.Vehicle!.Make.Should().Be("Audi");
        offer1After.VehicleId.Should().NotBe(savedVehicle.Id);

        offer2After!.DestinationLocation!.City.Should().Be("Tartu");
        offer2After.Vehicle!.Make.Should().Be("Volvo");
        savedDestAfter!.City.Should().Be("Tartu");
        savedVehicleAfter!.Make.Should().Be("Volvo");
    }

    [Fact]
    public async Task TransportMatching_PastListings_AreRejectedWithConflict()
    {
        var owner = await CreateAuthenticatedClientAsync(email: $"past_owner_{Guid.NewGuid():N}@test.com");
        var responder = await CreateAuthenticatedClientAsync(email: $"past_resp_{Guid.NewGuid():N}@test.com");

        var pastNeed = await (await owner.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(-2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await responder.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "321XYZ" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var pastOffer = await (await owner.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Number = "654XYZ" },
            AvailableSeatCount = 3,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(-2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var reqResp = await responder.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{pastOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task OfferForNeed_WithSavedVehicleId_ReusesVehicleAndRejectsForeignVehicle()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"veh_pass_{Guid.NewGuid():N}@test.com");
        var driver = await CreateAuthenticatedClientAsync(email: $"veh_drv_{Guid.NewGuid():N}@test.com");

        var passengerVehicle = await (await passenger.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Ford",
            Model = "Focus",
            Number = "999PAS"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var driverVehicle = await (await driver.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Honda",
            Model = "Civic",
            Number = "888DRV"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        // Foreign VehicleId -> 400 BadRequest
        var foreignResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            VehicleId = passengerVehicle!.Id,
            AvailableSeatCount = 2,
            Price = 15m
        });
        foreignResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Own VehicleId -> 201 Created without creating a duplicate Vehicle row
        var ownResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            VehicleId = driverVehicle!.Id,
            AvailableSeatCount = 2,
            Price = 15m
        });
        ownResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await ownResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        match!.Vehicle!.Id.Should().Be(driverVehicle.Id);

        var driverVehicles = await (await driver.GetAsync("api/v1/Vehicles?page=1&pageSize=20"))
            .Content.ReadFromJsonAsync<PagedResult<VehicleModel>>();
        driverVehicles!.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentAcceptsOnSingleSeatOffer_PreventsOverbooking()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_drv_{Guid.NewGuid():N}@test.com");
        var p1 = await CreateAuthenticatedClientAsync(email: $"conc_p1_{Guid.NewGuid():N}@test.com");
        var p2 = await CreateAuthenticatedClientAsync(email: $"conc_p2_{Guid.NewGuid():N}@test.com");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Mazda", Model = "3", Number = "111CON" },
            AvailableSeatCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var req1 = await (await p1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        var req2 = await (await p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null),
                driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null));
        }
        else
        {
            var r1 = await driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null);
            var r2 = await driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null);
            responses = [r1, r2];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentAcceptsOnNeed_AllowsOnlyOneAcceptedOffer()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_pass_{Guid.NewGuid():N}@test.com");
        var d1 = await CreateAuthenticatedClientAsync(email: $"conc_d1_{Guid.NewGuid():N}@test.com");
        var d2 = await CreateAuthenticatedClientAsync(email: $"conc_d2_{Guid.NewGuid():N}@test.com");

        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var offer1 = await (await d1.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "222CON" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        var offer2 = await (await d2.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A3", Number = "333CON" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                passenger.PostAsync($"api/v1/Transports/{offer1!.Id}/accept", null),
                passenger.PostAsync($"api/v1/Transports/{offer2!.Id}/accept", null));
        }
        else
        {
            var r1 = await passenger.PostAsync($"api/v1/Transports/{offer1!.Id}/accept", null);
            var r2 = await passenger.PostAsync($"api/v1/Transports/{offer2!.Id}/accept", null);
            responses = [r1, r2];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
    }

    [Fact]
    public async Task DuplicateSubmission_ConcurrentOffersBySameDriver_ReturnsConflictInsteadOf500()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"dup_pass_{Guid.NewGuid():N}@test.com");
        var driver = await CreateAuthenticatedClientAsync(email: $"dup_drv_{Guid.NewGuid():N}@test.com");

        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var payload = new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Kia", Model = "Ceed", Number = "444DUP" },
            AvailableSeatCount = 2,
            Price = 15m
        };

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", payload),
                driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", payload));
        }
        else
        {
            var r1 = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", payload);
            var r2 = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", payload);
            responses = [r1, r2];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
    }

    [Fact]
    public async Task DuplicateSubmission_ConcurrentRequestsBySamePassenger_ReturnsConflictInsteadOf500()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"dup_drv_offer_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"dup_pass_offer_{Guid.NewGuid():N}@test.com");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Hyundai", Model = "i30", Number = "555DUP" },
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var payload = new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        };

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", payload),
                passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", payload));
        }
        else
        {
            var r1 = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", payload);
            var r2 = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", payload);
            responses = [r1, r2];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentMultiPassengerAccepts_AllowsUpToCapacityAndRejectsExcess()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_mp_drv_{Guid.NewGuid():N}@test.com");
        var p1 = await CreateAuthenticatedClientAsync(email: $"conc_mp_p1_{Guid.NewGuid():N}@test.com");
        var p2 = await CreateAuthenticatedClientAsync(email: $"conc_mp_p2_{Guid.NewGuid():N}@test.com");
        var p3 = await CreateAuthenticatedClientAsync(email: $"conc_mp_p3_{Guid.NewGuid():N}@test.com");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "RAV4", Number = "777CMP" },
            AvailableSeatCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var req1 = await (await p1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var req2 = await (await p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var req3 = await (await p3.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null),
                driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null),
                driver.PostAsync($"api/v1/Transports/{req3!.Id}/accept", null));
        }
        else
        {
            var r1 = await driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null);
            var r2 = await driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null);
            var r3 = await driver.PostAsync($"api/v1/Transports/{req3!.Id}/accept", null);
            responses = [r1, r2, r3];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(2);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var offerAfter = await (await driver.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        offerAfter!.RemainingSeatCount.Should().Be(0);
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentMultiSeatAcceptsAfterPartialBooking_PreventsOverbooking()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_part_drv_{Guid.NewGuid():N}@test.com");
        var p1 = await CreateAuthenticatedClientAsync(email: $"conc_part_p1_{Guid.NewGuid():N}@test.com");
        var p2 = await CreateAuthenticatedClientAsync(email: $"conc_part_p2_{Guid.NewGuid():N}@test.com");
        var p3 = await CreateAuthenticatedClientAsync(email: $"conc_part_p3_{Guid.NewGuid():N}@test.com");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V90", Number = "888CMP" },
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var req1 = await (await p1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var req2 = await (await p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var req3 = await (await p3.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null),
                driver.PostAsync($"api/v1/Transports/{req3!.Id}/accept", null));
        }
        else
        {
            var r2 = await driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null);
            var r3 = await driver.PostAsync($"api/v1/Transports/{req3!.Id}/accept", null);
            responses = [r2, r3];
        }

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        var offerAfter = await (await driver.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        offerAfter!.RemainingSeatCount.Should().Be(0);
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentAcceptAndCancelOnOfferMatch_NeverResurrectsCancelledMatch()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_ac_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_ac_pas_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Viru {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Riia {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = $"10{i}ACC" },
                AvailableSeatCount = 1,
                Price = 14m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 14m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            HttpResponseMessage acceptResponse;
            HttpResponseMessage cancelResponse;
            if (IsPostgres())
            {
                var acceptTask = driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                var cancelTask = passenger.PostAsJsonAsync(
                    $"api/v1/Transports/{match.Id}/cancel",
                    new CancelTransportRequest { Reason = "Plans changed" });
                var responses = await Task.WhenAll(acceptTask, cancelTask);
                acceptResponse = responses[0];
                cancelResponse = responses[1];
            }
            else
            {
                cancelResponse = await passenger.PostAsJsonAsync(
                    $"api/v1/Transports/{match!.Id}/cancel",
                    new CancelTransportRequest { Reason = "Plans changed" });
                acceptResponse = await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
                acceptResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            cancelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            acceptResponse.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

            var matchesAfter = await (await driver.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
                .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
            matchesAfter.Should().ContainSingle(m =>
                m.Id == match.Id
                && m.Status == "Cancelled"
                && m.CancellationReason == "Plans changed");

            var offerAfter = await (await driver.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
                .Content.ReadFromJsonAsync<TransportOfferModel>();
            offerAfter!.RemainingSeatCount.Should().Be(1);
        }
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentAcceptAndCancelOnNeedMatch_NeverResurrectsCancelledMatch()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_ac_need_pas_{Guid.NewGuid():N}@test.com");
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_ac_need_drv_{Guid.NewGuid():N}@test.com");

        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 10" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 10" },
            PersonCount = 1,
            Price = 16m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "200ACN" },
            AvailableSeatCount = 2,
            Price = 16m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        HttpResponseMessage acceptResponse;
        HttpResponseMessage cancelResponse;
        if (IsPostgres())
        {
            var acceptTask = passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
            var cancelTask = driver.PostAsJsonAsync(
                $"api/v1/Transports/{match.Id}/cancel",
                new CancelTransportRequest { Reason = "Vehicle unavailable" });
            var responses = await Task.WhenAll(acceptTask, cancelTask);
            acceptResponse = responses[0];
            cancelResponse = responses[1];
        }
        else
        {
            cancelResponse = await driver.PostAsJsonAsync(
                $"api/v1/Transports/{match!.Id}/cancel",
                new CancelTransportRequest { Reason = "Vehicle unavailable" });
            acceptResponse = await passenger.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
            acceptResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        cancelResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        acceptResponse.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

        var matchesAfter = await (await passenger.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        matchesAfter.Should().ContainSingle(m =>
            m.Id == match.Id
            && m.Status == "Cancelled"
            && m.CancellationReason == "Vehicle unavailable");
    }

    [Fact]
    public async Task AcceptAsync_ConcurrentAcceptAndDeclineOnSameMatch_AllowsOnlyOneOutcome()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_ad_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_ad_pas_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Narva {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Turu {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Number = $"30{i}ACD" },
                AvailableSeatCount = 1,
                Price = 11m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 11m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            HttpResponseMessage acceptResponse;
            HttpResponseMessage declineResponse;
            if (IsPostgres())
            {
                var acceptTask = driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                var declineTask = driver.PostAsync($"api/v1/Transports/{match.Id}/decline", null);
                var responses = await Task.WhenAll(acceptTask, declineTask);
                acceptResponse = responses[0];
                declineResponse = responses[1];
            }
            else
            {
                acceptResponse = await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                declineResponse = await driver.PostAsync($"api/v1/Transports/{match.Id}/decline", null);
            }

            new[] { acceptResponse.StatusCode, declineResponse.StatusCode }
                .Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);

            var expectedStatus = acceptResponse.StatusCode == HttpStatusCode.OK ? "Accepted" : "Denied";
            var expectedRemainingSeats = acceptResponse.StatusCode == HttpStatusCode.OK ? 0 : 1;

            var matchesAfter = await (await driver.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
                .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
            matchesAfter.Should().ContainSingle(m => m.Id == match.Id && m.Status == expectedStatus);

            var offerAfter = await (await driver.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
                .Content.ReadFromJsonAsync<TransportOfferModel>();
            offerAfter!.RemainingSeatCount.Should().Be(expectedRemainingSeats);
        }
    }

    [Fact]
    public async Task DeclineAsync_ConcurrentDeclineAndCancelOnSameMatch_AllowsOnlyOneOutcome()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_dc_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_dc_pas_{Guid.NewGuid():N}@test.com");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Pärnu mnt 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Võru 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Honda", Model = "Civic", Number = "400DCC" },
            AvailableSeatCount = 1,
            Price = 13m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 13m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        HttpResponseMessage declineResponse;
        HttpResponseMessage cancelResponse;
        if (IsPostgres())
        {
            var declineTask = driver.PostAsync($"api/v1/Transports/{match!.Id}/decline", null);
            var cancelTask = passenger.PostAsync($"api/v1/Transports/{match.Id}/cancel", null);
            var responses = await Task.WhenAll(declineTask, cancelTask);
            declineResponse = responses[0];
            cancelResponse = responses[1];
        }
        else
        {
            declineResponse = await driver.PostAsync($"api/v1/Transports/{match!.Id}/decline", null);
            cancelResponse = await passenger.PostAsync($"api/v1/Transports/{match.Id}/cancel", null);
        }

        new[] { declineResponse.StatusCode, cancelResponse.StatusCode }
            .Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);

        var expectedStatus = declineResponse.StatusCode == HttpStatusCode.OK ? "Denied" : "Cancelled";
        var matchesAfter = await (await driver.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        matchesAfter.Should().ContainSingle(m => m.Id == match.Id && m.Status == expectedStatus);
    }
}