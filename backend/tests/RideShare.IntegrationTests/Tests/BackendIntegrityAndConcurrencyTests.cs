using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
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
        await _factory.ConfirmUserEmailAsync(email);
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
        var createdLoc = await createLocResp.Content.ReadFromJsonAsync<LocationModel>();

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
        })).Content.ReadFromJsonAsync<LocationModel>();

        var destLoc = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Riia 2"
        })).Content.ReadFromJsonAsync<LocationModel>();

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
            .Content.ReadFromJsonAsync<LocationModel>();

        need1After!.StartLocation!.City.Should().Be("Pärnu");
        need1After.StartLocationId.Should().NotBe(startLoc.Id);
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
            AcceptedPaymentMethods = ["Cash"],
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
            .Content.ReadFromJsonAsync<LocationModel>();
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
            AcceptedPaymentMethods = ["Cash"],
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
                AcceptedPaymentMethods = ["Cash"],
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
                .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
            matchesAfter!.Items.Should().ContainSingle(m =>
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
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        matchesAfter!.Items.Should().ContainSingle(m =>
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
                AcceptedPaymentMethods = ["Cash"],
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
                .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
            matchesAfter!.Items.Should().ContainSingle(m => m.Id == match.Id && m.Status == expectedStatus);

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
            AcceptedPaymentMethods = ["Cash"],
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
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        matchesAfter!.Items.Should().ContainSingle(m => m.Id == match.Id && m.Status == expectedStatus);
    }

    private async Task<(HttpClient Client, Guid UserId)> CreateAdminClientAsync(string email)
    {
        var client = await CreateAuthenticatedClientAsync(email);
        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByEmailAsync(email);
            user.Should().NotBeNull();
            await userManager.AddToRoleAsync(user!, "Admin");
        }

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await loginResp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var idScope = _factory.Services.CreateScope();
        var idUserManager = idScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var adminUser = await idUserManager.FindByEmailAsync(email);
        return (client, adminUser!.Id);
    }

    private async Task<Guid> GetUserIdByEmailAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByEmailAsync(email);
        user.Should().NotBeNull();
        return user!.Id;
    }

    [Fact]
    public async Task OfferForNeed_ConcurrentWithNeedDelete_NeverLeavesOrphanedActiveMatch()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_nd_pas_{Guid.NewGuid():N}@test.com");
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_nd_drv_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Viru {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Riia {i + 1}" },
                PersonCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3 + i)
            })).Content.ReadFromJsonAsync<TransportNeedModel>();

            var offerPayload = new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = $"10{i}OND" },
                AvailableSeatCount = 2,
                Price = 15m
            };

            HttpResponseMessage offerResponse;
            HttpResponseMessage deleteResponse;
            if (IsPostgres())
            {
                var offerTask = driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", offerPayload);
                var deleteTask = passenger.DeleteAsync($"api/v1/TransportNeeds/{need.Id}");
                var responses = await Task.WhenAll(offerTask, deleteTask);
                offerResponse = responses[0];
                deleteResponse = responses[1];
            }
            else
            {
                deleteResponse = await passenger.DeleteAsync($"api/v1/TransportNeeds/{need!.Id}");
                offerResponse = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", offerPayload);
                offerResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            offerResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var needRow = await db.TransportNeed.AsNoTracking().SingleAsync(n => n.Id == need.Id);
            needRow.IsDeleted.Should().BeTrue();

            var activeOrAcceptedMatches = await db.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && t.TransportNeedId == need.Id
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))
                .ToListAsync();
            activeOrAcceptedMatches.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task RequestForOffer_ConcurrentWithOfferHideAd_NeverLeavesOrphanedActiveMatch()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_oh_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_oh_pas_{Guid.NewGuid():N}@test.com");
        var (admin, _) = await CreateAdminClientAsync($"conc_oh_adm_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Narva {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = $"Rüütli {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = $"20{i}OHA" },
                AvailableSeatCount = 3,
                Price = 14m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var reqPayload = new RequestForOfferRequest { PersonCount = 1, Price = 14m };

            HttpResponseMessage requestResponse;
            HttpResponseMessage hideResponse;
            if (IsPostgres())
            {
                var requestTask = passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", reqPayload);
                var hideTask = admin.DeleteAsync($"api/v1/Admin/ads/Offer/{offer.Id}");
                var responses = await Task.WhenAll(requestTask, hideTask);
                requestResponse = responses[0];
                hideResponse = responses[1];
            }
            else
            {
                hideResponse = await admin.DeleteAsync($"api/v1/Admin/ads/Offer/{offer!.Id}");
                requestResponse = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", reqPayload);
                requestResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            hideResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            requestResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerRow = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            offerRow.IsDeleted.Should().BeTrue();

            var activeOrAcceptedMatches = await db.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && t.TransportOfferId == offer.Id
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))
                .ToListAsync();
            activeOrAcceptedMatches.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task RequestForOffer_ConcurrentWithScheduleDelete_NeverLeavesOrphanedActiveMatch()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_sd_drv_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_sd_pas_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var day1 = DateTime.UtcNow.AddDays(4);
            var day2 = DateTime.UtcNow.AddDays(5);
            var createdOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Kesk {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Turu {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Honda", Model = "Civic", Number = $"30{i}SDC" },
                AvailableSeatCount = 3,
                Price = 12m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = day1,
                RecurrenceDates = [day2]
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            Guid scheduleId;
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                scheduleId = (await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == createdOffer!.Id)).ScheduleId!.Value;
            }

            var reqPayload = new RequestForOfferRequest { PersonCount = 1, Price = 12m };

            HttpResponseMessage requestResponse;
            HttpResponseMessage deleteScheduleResponse;
            if (IsPostgres())
            {
                var requestTask = passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{createdOffer!.Id}", reqPayload);
                var deleteTask = driver.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}");
                var responses = await Task.WhenAll(requestTask, deleteTask);
                requestResponse = responses[0];
                deleteScheduleResponse = responses[1];
            }
            else
            {
                deleteScheduleResponse = await driver.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}");
                requestResponse = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{createdOffer!.Id}", reqPayload);
                requestResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            deleteScheduleResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            requestResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var scheduleOffers = await verifyDb.TransportOffer.AsNoTracking()
                .Where(o => o.ScheduleId == scheduleId)
                .ToListAsync();
            scheduleOffers.Should().HaveCount(2);
            scheduleOffers.Should().OnlyContain(o => o.IsDeleted);

            var offerIds = scheduleOffers.Select(o => o.Id).ToList();
            var activeOrAcceptedMatches = await verifyDb.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && offerIds.Contains(t.TransportOfferId)
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))
                .ToListAsync();
            activeOrAcceptedMatches.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task RequestForOffer_ConcurrentWithOwnerAccountLock_NeverLeavesOrphanedActiveMatch()
    {
        var (admin, _) = await CreateAdminClientAsync($"conc_lk_adm_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_lk_pas_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var driverEmail = $"conc_lk_drv_{i}_{Guid.NewGuid():N}@test.com";
            var driver = await CreateAuthenticatedClientAsync(email: driverEmail);
            var driverId = await GetUserIdByEmailAsync(driverEmail);

            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Liivalaia {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Võru {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = $"40{i}LCK" },
                AvailableSeatCount = 2,
                Price = 16m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var reqPayload = new RequestForOfferRequest { PersonCount = 1, Price = 16m };

            HttpResponseMessage requestResponse;
            HttpResponseMessage lockResponse;
            if (IsPostgres())
            {
                var requestTask = passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", reqPayload);
                var lockTask = admin.PostAsync($"api/v1/Admin/users/{driverId}/lock", null);
                var responses = await Task.WhenAll(requestTask, lockTask);
                requestResponse = responses[0];
                lockResponse = responses[1];
            }
            else
            {
                lockResponse = await admin.PostAsync($"api/v1/Admin/users/{driverId}/lock", null);
                requestResponse = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", reqPayload);
                requestResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            lockResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            requestResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerRow = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            offerRow.IsDeleted.Should().BeTrue();

            var activeOrAcceptedMatches = await db.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && t.TransportOfferId == offer.Id
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))
                .ToListAsync();
            activeOrAcceptedMatches.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task OfferForNeed_ConcurrentWithAccept_MaintainsSingleAcceptedMatchInvariant()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_oa_pas_{Guid.NewGuid():N}@test.com");
        var d1 = await CreateAuthenticatedClientAsync(email: $"conc_oa_d1_{Guid.NewGuid():N}@test.com");
        var d2 = await CreateAuthenticatedClientAsync(email: $"conc_oa_d2_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Pikk {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Lai {i + 1}" },
                PersonCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3 + i)
            })).Content.ReadFromJsonAsync<TransportNeedModel>();

            var match1 = await (await d1.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = $"50{i}OA1" },
                AvailableSeatCount = 2,
                Price = 15m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            var offer2Payload = new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = $"50{i}OA2" },
                AvailableSeatCount = 2,
                Price = 15m
            };

            HttpResponseMessage acceptResponse;
            HttpResponseMessage offer2Response;
            if (IsPostgres())
            {
                var acceptTask = passenger.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null);
                var offer2Task = d2.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", offer2Payload);
                var responses = await Task.WhenAll(acceptTask, offer2Task);
                acceptResponse = responses[0];
                offer2Response = responses[1];
            }
            else
            {
                acceptResponse = await passenger.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null);
                offer2Response = await d2.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", offer2Payload);
                offer2Response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            acceptResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            offer2Response.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var acceptedMatches = await db.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted && t.TransportNeedId == need.Id && t.Status == ETransportStatus.Accepted)
                .ToListAsync();
            acceptedMatches.Should().ContainSingle(t => t.Id == match1.Id);
        }
    }

    [Fact]
    public async Task RequestForOffer_ConcurrentWithSeatReduction_NeverExceedsReducedSeatCount()
    {
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_sr_drv_{Guid.NewGuid():N}@test.com");
        var p1 = await CreateAuthenticatedClientAsync(email: $"conc_sr_p1_{Guid.NewGuid():N}@test.com");
        var p2 = await CreateAuthenticatedClientAsync(email: $"conc_sr_p2_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var startAt = DateTime.UtcNow.AddDays(3 + i);
            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Gonsiori {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Ülikooli {i + 1}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Mazda", Model = "6", Number = $"60{i}SRS" },
                AvailableSeatCount = 2,
                Price = 14m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = startAt
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var req1 = await (await p1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 14m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();
            (await driver.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            var updateRequest = new UpdateTransportOfferRequest
            {
                Id = offer.Id,
                StartLocationId = offer.StartLocationId,
                DestinationLocationId = offer.DestinationLocationId,
                VehicleId = offer.VehicleId,
                AvailableSeatCount = 1,
                Price = 14m,
                AcceptedPaymentMethods = ["Cash"],
                StartAt = startAt
            };
            var req2Payload = new RequestForOfferRequest { PersonCount = 1, Price = 14m };

            HttpResponseMessage updateResponse;
            HttpResponseMessage req2Response;
            if (IsPostgres())
            {
                var updateTask = driver.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", updateRequest);
                var req2Task = p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", req2Payload);
                var responses = await Task.WhenAll(updateTask, req2Task);
                updateResponse = responses[0];
                req2Response = responses[1];
            }
            else
            {
                updateResponse = await driver.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", updateRequest);
                req2Response = await p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", req2Payload);
                req2Response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            req2Response.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);

            var offerAfter = await (await driver.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
                .Content.ReadFromJsonAsync<TransportOfferModel>();
            offerAfter!.AvailableSeatCount.Should().Be(1);
            offerAfter.RemainingSeatCount.Should().Be(0);

            if (req2Response.StatusCode == HttpStatusCode.Created)
            {
                var req2 = await req2Response.Content.ReadFromJsonAsync<TransportMatchModel>();
                (await driver.PostAsync($"api/v1/Transports/{req2!.Id}/accept", null))
                    .StatusCode.Should().Be(HttpStatusCode.Conflict);
            }
        }
    }

    [Fact]
    public async Task UpdateNeedPersonCount_ConcurrentWithAcceptOffer_NeverLeavesAcceptedMatchExceedingOfferedSeats()
    {
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_np_pas_{Guid.NewGuid():N}@test.com");
        var driver = await CreateAuthenticatedClientAsync(email: $"conc_np_drv_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 2;
        for (var i = 0; i < iterations; i++)
        {
            var startAt = DateTime.UtcNow.AddDays(3);
            var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Pikk {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Lai {i + 1}" },
                PersonCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = startAt
            })).Content.ReadFromJsonAsync<TransportNeedModel>();

            var match = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = $"90{i}NPC" },
                AvailableSeatCount = 2,
                Price = 15m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            var updateRequest = new UpdateTransportNeedRequest
            {
                Id = need.Id,
                StartLocationId = need.StartLocationId,
                DestinationLocationId = need.DestinationLocationId,
                PersonCount = 3,
                Price = 15m,
                StartAt = startAt
            };

            HttpResponseMessage updateResponse;
            HttpResponseMessage acceptResponse;
            if (IsPostgres())
            {
                var updateTask = passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", updateRequest);
                var acceptTask = passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                var responses = await Task.WhenAll(updateTask, acceptTask);
                updateResponse = responses[0];
                acceptResponse = responses[1];
            }
            else if (i % 2 == 0)
            {
                acceptResponse = await passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                updateResponse = await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", updateRequest);
                acceptResponse.StatusCode.Should().Be(HttpStatusCode.OK);
                updateResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }
            else
            {
                updateResponse = await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", updateRequest);
                acceptResponse = await passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
                updateResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
                acceptResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            // Never allow both Update (PersonCount=3) and Accept (AvailableSeatCount=2) to succeed
            (updateResponse.StatusCode == HttpStatusCode.NoContent && acceptResponse.StatusCode == HttpStatusCode.OK)
                .Should().BeFalse();
            updateResponse.StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.Conflict);
            acceptResponse.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var needEntity = await db.TransportNeed.AsNoTracking().SingleAsync(n => n.Id == need.Id);
            var matchEntity = await db.Transports.AsNoTracking()
                .Include(t => t.TransportOffer)
                .SingleAsync(t => t.Id == match!.Id);

            if (matchEntity.Status == ETransportStatus.Accepted)
            {
                needEntity.PersonCount.Should().BeLessThanOrEqualTo(matchEntity.TransportOffer!.AvailableSeatCount);
            }
            else
            {
                needEntity.PersonCount.Should().Be(3);
            }
        }
    }

    [Fact]
    public async Task CreateAdAndOfferForNeed_ConcurrentWithSavedLocationAndVehicleDelete_NeverLeavesBrokenReferences()
    {
        var user = await CreateAuthenticatedClientAsync(email: $"conc_ref_usr_{Guid.NewGuid():N}@test.com");
        var passenger = await CreateAuthenticatedClientAsync(email: $"conc_ref_pas_{Guid.NewGuid():N}@test.com");

        var iterations = IsPostgres() ? 5 : 1;
        for (var i = 0; i < iterations; i++)
        {
            var startLoc = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = $"LocStart {i + 1}"
            })).Content.ReadFromJsonAsync<LocationModel>();
            var destLoc = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = $"LocDest {i + 1}"
            })).Content.ReadFromJsonAsync<LocationModel>();
            var offerVehicle = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
            {
                Make = "Opel",
                Model = "Astra",
                Number = $"70{i}REF"
            })).Content.ReadFromJsonAsync<VehicleModel>();

            var offerPayload = new CreateUpdateTransportOfferModel
            {
                StartLocationId = startLoc!.Id,
                DestinationLocationId = destLoc!.Id,
                VehicleId = offerVehicle!.Id,
                AvailableSeatCount = 2,
                Price = 11m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3)
            };

            HttpResponseMessage createOfferResponse;
            HttpResponseMessage deleteStartLocResponse;
            HttpResponseMessage deleteVehicleResponse;
            if (IsPostgres())
            {
                var createTask = user.PostAsJsonAsync("api/v1/TransportOffers", offerPayload);
                var delLocTask = user.DeleteAsync($"api/v1/Locations/{startLoc.Id}");
                var delVehTask = user.DeleteAsync($"api/v1/Vehicles/{offerVehicle.Id}");
                var responses = await Task.WhenAll(createTask, delLocTask, delVehTask);
                createOfferResponse = responses[0];
                deleteStartLocResponse = responses[1];
                deleteVehicleResponse = responses[2];
            }
            else
            {
                deleteStartLocResponse = await user.DeleteAsync($"api/v1/Locations/{startLoc.Id}");
                deleteVehicleResponse = await user.DeleteAsync($"api/v1/Vehicles/{offerVehicle.Id}");
                createOfferResponse = await user.PostAsJsonAsync("api/v1/TransportOffers", offerPayload);
                createOfferResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            deleteStartLocResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            deleteVehicleResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            createOfferResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var locRow = await db.Location.AsNoTracking().SingleAsync(l => l.Id == startLoc.Id);
                var vehRow = await db.Vehicle.AsNoTracking().SingleAsync(v => v.Id == offerVehicle.Id);

                if (createOfferResponse.StatusCode == HttpStatusCode.Created)
                {
                    var createdOffer = await createOfferResponse.Content.ReadFromJsonAsync<TransportOfferModel>();
                    locRow.IsDeleted.Should().BeFalse();
                    locRow.IsSnapshot.Should().BeTrue();
                    vehRow.IsDeleted.Should().BeFalse();
                    vehRow.IsSnapshot.Should().BeTrue();

                    var offerEntity = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == createdOffer!.Id);
                    offerEntity.StartLocationId.Should().Be(startLoc.Id);
                    offerEntity.VehicleId.Should().Be(offerVehicle.Id);
                }
                else
                {
                    var referencingOffers = await db.TransportOffer.AsNoTracking()
                        .Where(o => !o.IsDeleted && (o.StartLocationId == startLoc.Id || o.VehicleId == offerVehicle.Id))
                        .ToListAsync();
                    referencingOffers.Should().BeEmpty();
                }
            }

            // Also verify TransportNeed creation vs saved Location delete, and OfferForNeed vs saved Vehicle delete.
            var needLoc = await (await passenger.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = $"NeedLoc {i + 1}"
            })).Content.ReadFromJsonAsync<LocationModel>();
            var needDestLoc = await (await passenger.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Narva",
                Address = $"NeedDest {i + 1}"
            })).Content.ReadFromJsonAsync<LocationModel>();

            var needPayload = new CreateUpdateTransportNeedModel
            {
                StartLocationId = needLoc!.Id,
                DestinationLocationId = needDestLoc!.Id,
                PersonCount = 1,
                Price = 13m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(4)
            };

            HttpResponseMessage createNeedResponse;
            HttpResponseMessage deleteNeedLocResponse;
            if (IsPostgres())
            {
                var createNeedTask = passenger.PostAsJsonAsync("api/v1/TransportNeeds", needPayload);
                var delNeedLocTask = passenger.DeleteAsync($"api/v1/Locations/{needLoc.Id}");
                var responses = await Task.WhenAll(createNeedTask, delNeedLocTask);
                createNeedResponse = responses[0];
                deleteNeedLocResponse = responses[1];
            }
            else
            {
                deleteNeedLocResponse = await passenger.DeleteAsync($"api/v1/Locations/{needLoc.Id}");
                createNeedResponse = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", needPayload);
                createNeedResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            deleteNeedLocResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
            createNeedResponse.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.NotFound);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var needLocRow = await db.Location.AsNoTracking().SingleAsync(l => l.Id == needLoc.Id);
                if (createNeedResponse.StatusCode == HttpStatusCode.Created)
                {
                    needLocRow.IsDeleted.Should().BeFalse();
                    needLocRow.IsSnapshot.Should().BeTrue();
                }
                else
                {
                    needLocRow.IsDeleted.Should().BeTrue();
                }
            }

            var targetNeed = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"MatchStart {i + 1}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"MatchDest {i + 1}" },
                PersonCount = 1,
                Price = 15m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(4)
            })).Content.ReadFromJsonAsync<TransportNeedModel>();

            var matchVehicle = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
            {
                Make = "Seat",
                Model = "Leon",
                Number = $"80{i}MVR"
            })).Content.ReadFromJsonAsync<VehicleModel>();

            var offerForNeedPayload = new OfferForNeedRequest
            {
                VehicleId = matchVehicle!.Id,
                AvailableSeatCount = 2,
                Price = 15m
            };

            HttpResponseMessage matchOfferResp;
            HttpResponseMessage delMatchVehResp;
            if (IsPostgres())
            {
                var offerTask = user.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{targetNeed!.Id}", offerForNeedPayload);
                var delTask = user.DeleteAsync($"api/v1/Vehicles/{matchVehicle.Id}");
                var responses = await Task.WhenAll(offerTask, delTask);
                matchOfferResp = responses[0];
                delMatchVehResp = responses[1];
            }
            else
            {
                delMatchVehResp = await user.DeleteAsync($"api/v1/Vehicles/{matchVehicle.Id}");
                matchOfferResp = await user.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{targetNeed!.Id}", offerForNeedPayload);
                matchOfferResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            delMatchVehResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
            matchOfferResp.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.BadRequest);

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var matchVehRow = await db.Vehicle.AsNoTracking().SingleAsync(v => v.Id == matchVehicle.Id);
                if (matchOfferResp.StatusCode == HttpStatusCode.Created)
                {
                    matchVehRow.IsDeleted.Should().BeFalse();
                    matchVehRow.IsSnapshot.Should().BeTrue();
                }
                else
                {
                    matchVehRow.IsDeleted.Should().BeTrue();
                }
            }
        }
    }

    private static async Task WaitForPostgresLockWaiterAsync(AppDbContext lockerDb, Task? blockedTask = null, CancellationToken cancellationToken = default)
    {
        var connection = lockerDb.Database.GetDbConnection();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (blockedTask != null && blockedTask.IsCompleted)
            {
                await blockedTask;
                throw new InvalidOperationException("Concurrent task completed instead of blocking on PostgreSQL row lock.");
            }

            await using (var clearCmd = connection.CreateCommand())
            {
                clearCmd.Transaction = lockerDb.Database.CurrentTransaction?.GetDbTransaction();
                clearCmd.CommandText = "SELECT pg_stat_clear_snapshot()";
                await clearCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var cmd = connection.CreateCommand();
            cmd.Transaction = lockerDb.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = """
                SELECT COUNT(*)
                FROM pg_stat_activity
                WHERE datname = current_database()
                  AND pid <> pg_backend_pid()
                  AND state = 'active'
                  AND wait_event_type = 'Lock'
                """;
            var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            if (count > 0)
            {
                return;
            }

            await Task.Delay(25, cancellationToken);
        }

        await using var diagCmd = connection.CreateCommand();
        diagCmd.Transaction = lockerDb.Database.CurrentTransaction?.GetDbTransaction();
        diagCmd.CommandText = """
            SELECT string_agg(pid || ':' || COALESCE(state, '') || ':' || COALESCE(wait_event_type, '') || ':' || COALESCE(wait_event, '') || ':' || LEFT(COALESCE(query, ''), 80), ' | ')
            FROM pg_stat_activity
            WHERE datname = current_database()
            """;
        var diag = await diagCmd.ExecuteScalarAsync(cancellationToken);
        throw new TimeoutException($"Timed out waiting for concurrent session to block on PostgreSQL row lock. pg_stat_activity=[{diag}]");
    }

    [Fact]
    public async Task UpdateTransportOffer_ConcurrentStopAndLocationModifications_RefreshesNavigationsAfterLock()
    {
        var driverEmail = $"conc_uo_drv_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var driverId = await GetUserIdByEmailAsync(driverEmail);
        var startAt = DateTime.UtcNow.AddDays(5);

        var createdOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111UOT" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Paide", Address = "Keskväljak 1" }
            ],
            AvailableSeatCount = 3,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        createdOffer.Should().NotBeNull();

        if (IsPostgres())
        {
            // Scenario 1: Concurrent double-submit after another writer updated StartLocation, DestinationLocation, Vehicle, and StopLocations.
            Guid committedStartId;
            Guid committedDestId;
            Guid committedVehicleId;
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {createdOffer!.Id} FOR UPDATE");

                var duplicateUpdateRequest = new UpdateTransportOfferRequest
                {
                    Id = createdOffer.Id,
                    StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn Port", Address = "Sadama 25" },
                    DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu Station", Address = "Vaksali 6" },
                    Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222UOT" },
                    StopLocations =
                    [
                        new StopLocationModel { OrderIndex = 0, City = "Paide Updated", Address = "Keskväljak 2" },
                        new StopLocationModel { OrderIndex = 1, City = "Põltsamaa", Address = "Kesk 5" }
                    ],
                    AvailableSeatCount = 3,
                    Price = 20m,
                    AcceptedPaymentMethods = ["Cash"],
                    StartAt = startAt
                };

                // Scope 2 loads pre-lock navigations first, then blocks on FOR UPDATE.
                var update2Task = Task.Run(() => offerService2.UpdateAsync(createdOffer.Id, duplicateUpdateRequest, driverId));
                await WaitForPostgresLockWaiterAsync(db1, update2Task);

                var offer1 = await db1.TransportOffer
                    .Include(o => o.StopLocations!.Where(s => !s.IsDeleted))
                    .SingleAsync(o => o.Id == createdOffer.Id);

                var newStart = new Location { UserId = driverId, Country = "Estonia", City = "Tallinn Port", Address = "Sadama 25", IsSnapshot = true };
                var newDest = new Location { UserId = driverId, Country = "Estonia", City = "Tartu Station", Address = "Vaksali 6", IsSnapshot = true };
                var newVehicle = new Vehicle { UserId = driverId, Make = "Volvo", Model = "V60", Number = "222UOT", IsSnapshot = true };
                db1.Location.AddRange(newStart, newDest);
                db1.Vehicle.Add(newVehicle);

                offer1.StartLocation = newStart;
                offer1.DestinationLocation = newDest;
                offer1.Vehicle = newVehicle;
                offer1.Price = 20m;

                var existingStop = offer1.StopLocations!.Single();
                existingStop.City = "Paide Updated";
                existingStop.Address = "Keskväljak 2";
                existingStop.OrderIndex = 0;

                offer1.StopLocations!.Add(new TransportOfferStop
                {
                    TransportOfferId = offer1.Id,
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 5"
                });

                await db1.SaveChangesAsync();
                committedStartId = newStart.Id;
                committedDestId = newDest.Id;
                committedVehicleId = newVehicle.Id;
                await tx1.CommitAsync();

                var update2Result = await update2Task;
                update2Result.Outcome.Should().Be(ServiceOutcome.Success);
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerAfter = await verifyDb.TransportOffer.AsNoTracking()
                    .Include(o => o.StartLocation)
                    .Include(o => o.DestinationLocation)
                    .Include(o => o.Vehicle)
                    .SingleAsync(o => o.Id == createdOffer!.Id);

                offerAfter.StartLocationId.Should().Be(committedStartId);
                offerAfter.DestinationLocationId.Should().Be(committedDestId);
                offerAfter.VehicleId.Should().Be(committedVehicleId);
                offerAfter.StartLocation!.City.Should().Be("Tallinn Port");
                offerAfter.DestinationLocation!.City.Should().Be("Tartu Station");
                offerAfter.Vehicle!.Make.Should().Be("Volvo");

                var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                    .Where(s => s.TransportOfferId == createdOffer.Id && !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .ToListAsync();
                activeStops.Select(s => s.City).Should().Equal("Paide Updated", "Põltsamaa");
                (await verifyDb.TransportOfferStops.AsNoTracking()
                    .CountAsync(s => s.TransportOfferId == createdOffer.Id))
                    .Should().Be(2);
            }

            // Scenario 2: Concurrent revert back to pre-lock location/vehicle values + stop replacement must NOT be dropped as unchanged.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {createdOffer!.Id} FOR UPDATE");

                var revertRequest = new UpdateTransportOfferRequest
                {
                    Id = createdOffer.Id,
                    StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn Port", Address = "Sadama 25" },
                    DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu Station", Address = "Vaksali 6" },
                    Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222UOT" },
                    StopLocations =
                    [
                        new StopLocationModel { OrderIndex = 0, City = "Türi", Address = "Viljandi 1" }
                    ],
                    AvailableSeatCount = 3,
                    Price = 20m,
                    AcceptedPaymentMethods = ["Cash"],
                    StartAt = startAt
                };

                var update2Task = Task.Run(() => offerService2.UpdateAsync(createdOffer.Id, revertRequest, driverId));
                await WaitForPostgresLockWaiterAsync(db1, update2Task);

                var offer1 = await db1.TransportOffer
                    .Include(o => o.StopLocations!.Where(s => !s.IsDeleted))
                    .SingleAsync(o => o.Id == createdOffer.Id);

                var interimStart = new Location { UserId = driverId, Country = "Estonia", City = "Pärnu", Address = "Rüütli 10", IsSnapshot = true };
                var interimDest = new Location { UserId = driverId, Country = "Estonia", City = "Narva", Address = "Peetri 5", IsSnapshot = true };
                var interimVehicle = new Vehicle { UserId = driverId, Make = "Audi", Model = "A4", Number = "333UOT", IsSnapshot = true };
                db1.Location.AddRange(interimStart, interimDest);
                db1.Vehicle.Add(interimVehicle);

                offer1.StartLocation = interimStart;
                offer1.DestinationLocation = interimDest;
                offer1.Vehicle = interimVehicle;
                db1.TransportOfferStops.RemoveRange(offer1.StopLocations!);
                offer1.StopLocations!.Add(new TransportOfferStop
                {
                    TransportOfferId = offer1.Id,
                    OrderIndex = 0,
                    City = "Mäo",
                    Address = "Mäo 1"
                });

                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var update2Result = await update2Task;
                update2Result.Outcome.Should().Be(ServiceOutcome.Success);
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerAfter = await verifyDb.TransportOffer.AsNoTracking()
                    .Include(o => o.StartLocation)
                    .Include(o => o.DestinationLocation)
                    .Include(o => o.Vehicle)
                    .SingleAsync(o => o.Id == createdOffer!.Id);

                offerAfter.StartLocation!.City.Should().Be("Tallinn Port");
                offerAfter.DestinationLocation!.City.Should().Be("Tartu Station");
                offerAfter.Vehicle!.Make.Should().Be("Volvo");

                var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                    .Where(s => s.TransportOfferId == createdOffer.Id && !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .ToListAsync();
                activeStops.Select(s => s.City).Should().Equal("Türi");
            }

            // Scenario 3: Parallel HTTP PUT double-submit with stops never creates duplicate active stops.
            var httpPutPayload = new UpdateTransportOfferRequest
            {
                Id = createdOffer!.Id,
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Lõunakeskus 1" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "444UOT" },
                StopLocations =
                [
                    new StopLocationModel { OrderIndex = 0, City = "Rapla", Address = "Tallinna mnt 1" },
                    new StopLocationModel { OrderIndex = 1, City = "Jõgeva", Address = "Suur 1" }
                ],
                AvailableSeatCount = 3,
                Price = 21m,
                AcceptedPaymentMethods = ["Cash"],
                StartAt = startAt
            };

            var putResponses = await Task.WhenAll(
                driver.PutAsJsonAsync($"api/v1/TransportOffers/{createdOffer.Id}", httpPutPayload),
                driver.PutAsJsonAsync($"api/v1/TransportOffers/{createdOffer.Id}", httpPutPayload));
            putResponses[0].StatusCode.Should().Be(HttpStatusCode.NoContent);
            putResponses[1].StatusCode.Should().Be(HttpStatusCode.NoContent);

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                    .Where(s => s.TransportOfferId == createdOffer.Id && !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .ToListAsync();
                activeStops.Select(s => s.City).Should().Equal("Rapla", "Jõgeva");
            }
        }
        else
        {
            var putPayload = new UpdateTransportOfferRequest
            {
                Id = createdOffer!.Id,
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn Port", Address = "Sadama 25" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu Station", Address = "Vaksali 6" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222UOT" },
                StopLocations =
                [
                    new StopLocationModel { OrderIndex = 0, City = "Rapla", Address = "Tallinna mnt 1" },
                    new StopLocationModel { OrderIndex = 1, City = "Jõgeva", Address = "Suur 1" }
                ],
                AvailableSeatCount = 3,
                Price = 21m,
                AcceptedPaymentMethods = ["Cash"],
                StartAt = startAt
            };

            (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{createdOffer.Id}", putPayload))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{createdOffer.Id}", putPayload))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                .Where(s => s.TransportOfferId == createdOffer.Id && !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .ToListAsync();
            activeStops.Select(s => s.City).Should().Equal("Rapla", "Jõgeva");
        }
    }

    [Fact]
    public async Task DeleteTransportOffer_AndDeleteSchedule_ConcurrentWithStopAdditions_SoftDeletesAllCommittedStops()
    {
        var driverEmail = $"conc_del_drv_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var driverId = await GetUserIdByEmailAsync(driverEmail);

        // 1. Single offer DELETE concurrent with stop additions
        var singleOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "500DEL" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Paide", Address = "Keskväljak 1" }
            ],
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        if (IsPostgres())
        {
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {singleOffer!.Id} FOR UPDATE");

                var deleteTask = Task.Run(() => offerService2.DeleteAsync(singleOffer.Id, driverId));
                await WaitForPostgresLockWaiterAsync(db1, deleteTask);

                var offer1 = await db1.TransportOffer
                    .Include(o => o.StopLocations!.Where(s => !s.IsDeleted))
                    .SingleAsync(o => o.Id == singleOffer.Id);
                db1.TransportOfferStops.RemoveRange(offer1.StopLocations!);
                offer1.StopLocations!.Add(new TransportOfferStop
                {
                    TransportOfferId = offer1.Id,
                    OrderIndex = 0,
                    City = "Mäo",
                    Address = "Mäo 1"
                });
                offer1.StopLocations!.Add(new TransportOfferStop
                {
                    TransportOfferId = offer1.Id,
                    OrderIndex = 1,
                    City = "Türi",
                    Address = "Türi 1"
                });

                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var deleteResult = await deleteTask;
                deleteResult.Outcome.Should().Be(ServiceOutcome.Success);
            }
        }
        else
        {
            (await driver.DeleteAsync($"api/v1/TransportOffers/{singleOffer!.Id}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerRow = await verifyDb.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == singleOffer!.Id);
            offerRow.IsDeleted.Should().BeTrue();

            var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                .Where(s => s.TransportOfferId == singleOffer.Id && !s.IsDeleted)
                .ToListAsync();
            activeStops.Should().BeEmpty();
        }

        // 2. Schedule DELETE concurrent with stop additions
        var day1 = DateTime.UtcNow.AddDays(6);
        var day2 = DateTime.UtcNow.AddDays(7);
        var recurringOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "501DEL" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Paide", Address = "Keskväljak 2" }
            ],
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day1,
            RecurrenceDates = [day2]
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        Guid scheduleId;
        List<Guid> scheduleOfferIds;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            scheduleId = (await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == recurringOffer!.Id)).ScheduleId!.Value;
            scheduleOfferIds = await db.TransportOffer.AsNoTracking()
                .Where(o => o.ScheduleId == scheduleId)
                .OrderBy(o => o.Id)
                .Select(o => o.Id)
                .ToListAsync();
            scheduleOfferIds.Should().HaveCount(2);
        }

        if (IsPostgres())
        {
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {scheduleOfferIds[0]} FOR UPDATE");

                var deleteScheduleTask = Task.Run(() => offerService2.DeleteScheduleAsync(scheduleId, driverId));
                await WaitForPostgresLockWaiterAsync(db1, deleteScheduleTask);

                db1.TransportOfferStops.Add(new TransportOfferStop
                {
                    TransportOfferId = scheduleOfferIds[0],
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Kesk 1"
                });
                db1.TransportOfferStops.Add(new TransportOfferStop
                {
                    TransportOfferId = scheduleOfferIds[1],
                    OrderIndex = 1,
                    City = "Jõgeva",
                    Address = "Suur 2"
                });

                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                (await deleteScheduleTask).IsSuccess.Should().BeTrue();
            }
        }
        else
        {
            (await driver.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var scheduleOffers = await verifyDb.TransportOffer.AsNoTracking()
                .Where(o => o.ScheduleId == scheduleId)
                .ToListAsync();
            scheduleOffers.Should().HaveCount(2);
            scheduleOffers.Should().OnlyContain(o => o.IsDeleted);

            var activeStops = await verifyDb.TransportOfferStops.AsNoTracking()
                .Where(s => scheduleOfferIds.Contains(s.TransportOfferId) && !s.IsDeleted)
                .ToListAsync();
            activeStops.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task UpdateTransportNeed_ConcurrentWithLocationModifications_RefreshesNavigationsAfterLock()
    {
        var passengerEmail = $"conc_un_pas_{Guid.NewGuid():N}@test.com";
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);
        var startAt = DateTime.UtcNow.AddDays(5);

        var createdNeed = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = startAt
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        createdNeed.Should().NotBeNull();

        if (IsPostgres())
        {
            // Scenario 1: Double-submit with identical locations must reuse the committed snapshot locations rather than duplicating them.
            Guid committedStartId;
            Guid committedDestId;
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var needService2 = scope2.ServiceProvider.GetRequiredService<ITransportNeedService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportNeed\" WHERE \"Id\" = {createdNeed!.Id} FOR UPDATE");

                var duplicateRequest = new UpdateTransportNeedRequest
                {
                    Id = createdNeed.Id,
                    StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
                    DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 5" },
                    PersonCount = 1,
                    Price = 14m,
                    StartAt = startAt
                };

                var update2Task = Task.Run(() => needService2.UpdateAsync(createdNeed.Id, duplicateRequest, passengerId));
                await WaitForPostgresLockWaiterAsync(db1, update2Task);

                var need1 = await db1.TransportNeed.SingleAsync(n => n.Id == createdNeed.Id);
                var interimStart = new Location { UserId = passengerId, Country = "Estonia", City = "Pärnu", Address = "Rüütli 5", IsSnapshot = true };
                var interimDest = new Location { UserId = passengerId, Country = "Estonia", City = "Narva", Address = "Peetri 5", IsSnapshot = true };
                db1.Location.AddRange(interimStart, interimDest);
                need1.StartLocation = interimStart;
                need1.DestinationLocation = interimDest;

                await db1.SaveChangesAsync();
                committedStartId = interimStart.Id;
                committedDestId = interimDest.Id;
                await tx1.CommitAsync();

                var update2Result = await update2Task;
                update2Result.Outcome.Should().Be(ServiceOutcome.Success);
            }

            using (var checkScope = _factory.Services.CreateScope())
            {
                var checkDb = checkScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var needAfterDoubleSubmit = await checkDb.TransportNeed.AsNoTracking()
                    .SingleAsync(n => n.Id == createdNeed!.Id);
                needAfterDoubleSubmit.StartLocationId.Should().Be(committedStartId);
                needAfterDoubleSubmit.DestinationLocationId.Should().Be(committedDestId);
            }

            // Scenario 2: Concurrent revert back to pre-lock values must not be silently dropped.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var needService2 = scope2.ServiceProvider.GetRequiredService<ITransportNeedService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportNeed\" WHERE \"Id\" = {createdNeed!.Id} FOR UPDATE");

                var revertRequest = new UpdateTransportNeedRequest
                {
                    Id = createdNeed.Id,
                    StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
                    DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
                    PersonCount = 1,
                    Price = 14m,
                    StartAt = startAt
                };

                var update2Task = Task.Run(() => needService2.UpdateAsync(createdNeed.Id, revertRequest, passengerId));
                await WaitForPostgresLockWaiterAsync(db1, update2Task);

                var need1 = await db1.TransportNeed.SingleAsync(n => n.Id == createdNeed.Id);
                var interimStart = new Location { UserId = passengerId, Country = "Estonia", City = "Viljandi", Address = "Lossi 1", IsSnapshot = true };
                var interimDest = new Location { UserId = passengerId, Country = "Estonia", City = "Rakvere", Address = "Kesk 1", IsSnapshot = true };
                db1.Location.AddRange(interimStart, interimDest);
                need1.StartLocation = interimStart;
                need1.DestinationLocation = interimDest;

                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var update2Result = await update2Task;
                update2Result.Outcome.Should().Be(ServiceOutcome.Success);
            }
        }
        else
        {
            var updateRequest = new UpdateTransportNeedRequest
            {
                Id = createdNeed!.Id,
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
                PersonCount = 1,
                Price = 14m,
                StartAt = startAt
            };
            (await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{createdNeed.Id}", updateRequest))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var needAfter = await verifyDb.TransportNeed.AsNoTracking()
            .Include(n => n.StartLocation)
            .Include(n => n.DestinationLocation)
            .SingleAsync(n => n.Id == createdNeed!.Id);
        needAfter.StartLocation!.City.Should().Be("Tallinn");
        needAfter.DestinationLocation!.City.Should().Be("Tartu");
    }

    [Fact]
    public async Task BlockUserAsync_ConcurrentWithAcceptAsync_NeverOverwritesAcceptedMatch()
    {
        var driverEmail = $"conc_blk_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_blk_pas_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var driverId = await GetUserIdByEmailAsync(driverEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V70", Number = "100BLK" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        match.Should().NotBeNull();

        if (IsPostgres())
        {
            // Scope 1 holds FOR UPDATE on the Transports row (simulating in-flight AcceptAsync).
            // Scope 2 runs BlockUserAsync, reads Submitted before lock, then blocks inside CancelMatchesAsync.
            // Scope 1 commits Accepted; Scope 2 must NOT overwrite Accepted -> Cancelled.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var blockService2 = scope2.ServiceProvider.GetRequiredService<IUserBlockService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {match!.Id} FOR UPDATE");

                var blockTask = Task.Run(() => blockService2.BlockUserAsync(
                    driverId,
                    new CreateUserBlockRequest { BlockedUserId = passengerId }));
                await WaitForPostgresLockWaiterAsync(db1, blockTask);

                var tr1 = await db1.Transports.SingleAsync(t => t.Id == match.Id);
                tr1.Accept(DateTime.UtcNow);
                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var blockResult = await blockTask;
                blockResult.Outcome.Should().Be(ServiceOutcome.Success);
                blockResult.Data!.HasUpcomingAcceptedRide.Should().BeTrue();
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var trAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == match!.Id);
                trAfter.Status.Should().Be(ETransportStatus.Accepted);
                trAfter.CancellationReason.Should().BeNull();
            }
        }
        else
        {
            (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            var blockResp = await driver.PostAsJsonAsync(
                "api/v1/Account/Blocks",
                new CreateUserBlockRequest { BlockedUserId = passengerId });
            blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
            (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!.HasUpcomingAcceptedRide.Should().BeTrue();

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            trAfter.Status.Should().Be(ETransportStatus.Accepted);
        }
    }

    [Fact]
    public async Task CascadeCancellation_ConcurrentWithReportNoShowAsync_NeverOverwritesNoShow()
    {
        var driverEmail = $"conc_cas_ns_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_cas_ns_pas_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var driverId = await GetUserIdByEmailAsync(driverEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "200NOS" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Move StartAt into the recent past so ReportNoShowAsync is eligible, and capture a cascade cutoff just before StartAt.
        var departedAt = DateTime.UtcNow.AddMinutes(-10);
        using (var prepScope = _factory.Services.CreateScope())
        {
            var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            offerEntity.StartAt = departedAt;
            await prepDb.SaveChangesAsync();
        }

        if (IsPostgres())
        {
            // Scope 1 holds FOR UPDATE on the Accepted Transports row (simulating in-flight ReportNoShowAsync).
            // Scope 2 runs CancelActiveMatchesAndFutureAdsForUserAsync, reads Accepted, then blocks on CancelMatchesAsync.
            // Scope 1 commits NoShow; Scope 2 must NOT overwrite NoShow -> Cancelled.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var uow2 = scope2.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var lifecycle2 = scope2.ServiceProvider.GetRequiredService<IMatchLifecycleService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {match.Id} FOR UPDATE");

                var cascadeTask = Task.Run(() => uow2.ExecuteInTransactionAsync(async ct =>
                {
                    var res = await lifecycle2.CancelActiveMatchesAndFutureAdsForUserAsync(
                        driverId,
                        departedAt.AddMinutes(-5),
                        "Participant account was deleted.",
                        "the other participant deleted their account.",
                        ct);
                    await uow2.SaveChangesAsync(ct);
                    return res;
                }));
                await WaitForPostgresLockWaiterAsync(db1, cascadeTask);

                var tr1 = await db1.Transports.SingleAsync(t => t.Id == match.Id);
                tr1.ReportNoShow(passengerId, DateTime.UtcNow);
                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var cascadeResult = await cascadeTask;
                cascadeResult.Notifications.Should().NotContain(n => n.RelatedTransportId == match.Id);
                cascadeResult.RealtimeEvents.Should().NotContain(e => e.Event.TransportId == match.Id);
            }
        }
        else
        {
            (await passenger.PostAsJsonAsync(
                $"api/v1/Transports/{match.Id}/no-show",
                new ReportNoShowRequest { Reason = "Driver did not arrive" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            using var scope2 = _factory.Services.CreateScope();
            var uow2 = scope2.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var lifecycle2 = scope2.ServiceProvider.GetRequiredService<IMatchLifecycleService>();
            var cascadeResult = await uow2.ExecuteInTransactionAsync(async ct =>
            {
                var res = await lifecycle2.CancelActiveMatchesAndFutureAdsForUserAsync(
                    driverId,
                    departedAt.AddMinutes(-5),
                    "Participant account was deleted.",
                    "the other participant deleted their account.",
                    ct);
                await uow2.SaveChangesAsync(ct);
                return res;
            });
            cascadeResult.Notifications.Should().NotContain(n => n.RelatedTransportId == match.Id);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            trAfter.Status.Should().Be(ETransportStatus.NoShow);
            trAfter.NoShowReportedByUserId.Should().Be(passengerId);
        }
    }

    [Fact]
    public async Task CascadeCancellation_ConcurrentWithAcceptAsync_NeverResurrectsCancelledMatch()
    {
        var driverEmail = $"conc_cas_acc_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_cas_acc_pas_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var driverId = await GetUserIdByEmailAsync(driverEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Honda", Model = "Civic", Number = "300CAS" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 14m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        match.Should().NotBeNull();

        if (IsPostgres())
        {
            // Scope 1 locks the Transports row; Scope 2 runs AcceptAsync and blocks on the row lock.
            // Scope 1 runs cascade cancellation (cancelling match to Cancelled), commits.
            // Scope 2 wakes up and must reject AcceptAsync without resurrecting the match or sending MatchAccepted.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var lifecycle1 = scope1.ServiceProvider.GetRequiredService<IMatchLifecycleService>();
                var transportService2 = scope2.ServiceProvider.GetRequiredService<IRideLifecycleService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {match!.Id} FOR UPDATE");

                var acceptTask = Task.Run(() => transportService2.AcceptAsync(match.Id, driverId));
                await WaitForPostgresLockWaiterAsync(db1, acceptTask);

                await lifecycle1.CancelActiveMatchesAndFutureAdsForUserAsync(
                    passengerId,
                    DateTime.UtcNow,
                    "Participant account was deleted.",
                    "the other participant deleted their account.");
                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var acceptResult = await acceptTask;
                acceptResult.Outcome.Should().Be(ServiceOutcome.Conflict);
            }
        }
        else
        {
            (await passenger.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var trAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == match!.Id);
            trAfter.Status.Should().Be(ETransportStatus.Cancelled);

            var acceptedNotifExists = await verifyDb.Notifications.AsNoTracking()
                .AnyAsync(n => n.RelatedTransportId == match.Id && n.Type == ENotificationType.MatchAccepted);
            acceptedNotifExists.Should().BeFalse();
        }
    }

    [Fact]
    public async Task AcceptAsync_WhenSubmitterIsDeletedOrLocked_ReturnsConflictWithoutAccepting()
    {
        var driverEmail = $"acc_inact_drv_{Guid.NewGuid():N}@test.com";
        var lockedSubmitterEmail = $"acc_inact_lock_{Guid.NewGuid():N}@test.com";
        var deletedSubmitterEmail = $"acc_inact_del_{Guid.NewGuid():N}@test.com";

        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var lockedSubmitter = await CreateAuthenticatedClientAsync(lockedSubmitterEmail);
        var deletedSubmitter = await CreateAuthenticatedClientAsync(deletedSubmitterEmail);
        var lockedSubmitterId = await GetUserIdByEmailAsync(lockedSubmitterEmail);
        var deletedSubmitterId = await GetUserIdByEmailAsync(deletedSubmitterEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "400INA" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var lockedMatch = await (await lockedSubmitter.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var deletedMatch = await (await deletedSubmitter.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lockedUser = await db.Users.SingleAsync(u => u.Id == lockedSubmitterId);
            lockedUser.LockoutEnabled = true;
            lockedUser.LockoutEnd = DateTimeOffset.UtcNow.AddDays(7);

            var deletedUser = await db.Users.SingleAsync(u => u.Id == deletedSubmitterId);
            deletedUser.IsDeleted = true;
            deletedUser.DeletedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();
        }

        (await driver.PostAsync($"api/v1/Transports/{lockedMatch!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await driver.PostAsync($"api/v1/Transports/{deletedMatch!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lockedTr = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == lockedMatch.Id);
            var deletedTr = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == deletedMatch.Id);
            lockedTr.Status.Should().Be(ETransportStatus.Submitted);
            deletedTr.Status.Should().Be(ETransportStatus.Submitted);

            var acceptedNotifs = await verifyDb.Notifications.AsNoTracking()
                .AnyAsync(n => (n.RelatedTransportId == lockedMatch.Id || n.RelatedTransportId == deletedMatch.Id)
                               && n.Type == ENotificationType.MatchAccepted);
            acceptedNotifs.Should().BeFalse();
        }
    }

    [Fact]
    public async Task UnitOfWork_ExecuteInTransactionAsync_RollsBackAndClearsTracker_OnFailedServiceResult()
    {
        var email = $"uow_rollback_{Guid.NewGuid():N}@test.com";
        await CreateAuthenticatedClientAsync(email);
        var userId = await GetUserIdByEmailAsync(email);

        using var scope = _factory.Services.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var abortedLocationId = Guid.NewGuid();
        var abortedGenericLocationId = Guid.NewGuid();

        var voidFailure = await uow.ExecuteInTransactionAsync(async ct =>
        {
            uow.Locations.Add(new Location
            {
                Id = abortedLocationId,
                UserId = userId,
                Country = "Estonia",
                City = "Tallinn",
                Address = "Rollback St 1"
            });

            if (db.Database.IsRelational())
            {
                await uow.SaveChangesAsync(ct);
            }

            return ServiceResult.BadRequest("Simulated failure.");
        });

        voidFailure.Outcome.Should().Be(ServiceOutcome.BadRequest);
        db.ChangeTracker.Entries().Should().BeEmpty();

        var genericFailure = await uow.ExecuteInTransactionAsync(async ct =>
        {
            uow.Locations.Add(new Location
            {
                Id = abortedGenericLocationId,
                UserId = userId,
                Country = "Estonia",
                City = "Tartu",
                Address = "Rollback St 2"
            });

            if (db.Database.IsRelational())
            {
                await uow.SaveChangesAsync(ct);
            }

            return ServiceResult.Conflict<string>("Simulated generic failure.");
        });

        genericFailure.Outcome.Should().Be(ServiceOutcome.Conflict);
        db.ChangeTracker.Entries().Should().BeEmpty();

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await verifyDb.Location.AsNoTracking().AnyAsync(l => l.Id == abortedLocationId || l.Id == abortedGenericLocationId))
            .Should().BeFalse();
    }

    [Fact]
    public async Task ResolveReportAsync_ConcurrentCalls_OnlyOneSucceedsAndSecondReturnsConflict()
    {
        var driverEmail = $"conc_res_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_res_pax_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var (admin, adminId) = await CreateAdminClientAsync($"conc_res_adm_{Guid.NewGuid():N}@test.com");
        var driverId = await GetUserIdByEmailAsync(driverEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V70", Number = "500RES" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var prepScope = _factory.Services.CreateScope())
        {
            var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
            await prepDb.SaveChangesAsync();
        }

        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver absent" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report = reports!.Items.Single(r => r.TransportId == match.Id);

        if (IsPostgres())
        {
            // Scope 1 holds FOR UPDATE on the Reports row; Scope 2 calls ResolveReportAsync and blocks on the row lock.
            // Scope 1 dismisses the report and commits; Scope 2 wakes up, sees Status != Open, and returns 409 Conflict.
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Reports\" WHERE \"Id\" = {report.Id} FOR UPDATE");

            var resolveTask = Task.Run(() => moderation2.ResolveReportAsync(
                report.Id,
                new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Second admin resolve" },
                adminId));
            await WaitForPostgresLockWaiterAsync(db1, resolveTask);

            var r1 = await db1.Reports.SingleAsync(r => r.Id == report.Id);
            r1.Dismiss(adminId, "First admin dismiss", DateTime.UtcNow);
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var secondResult = await resolveTask;
            secondResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        }
        else
        {
            (await admin.PostAsJsonAsync(
                $"api/v1/Admin/reports/{report.Id}/resolve",
                new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "First admin dismiss" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await admin.PostAsJsonAsync(
                $"api/v1/Admin/reports/{report.Id}/resolve",
                new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Second admin resolve" }))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reportAfter = await verifyDb.Reports.AsNoTracking().SingleAsync(r => r.Id == report.Id);
        reportAfter.Status.Should().Be(EReportStatus.Dismissed);
        reportAfter.ResolutionNote.Should().Be("First admin dismiss");

        var cooldownWarningCount = await verifyDb.Notifications.AsNoTracking()
            .CountAsync(n => n.UserId == driverId && n.RelatedTransportId == match.Id);
        cooldownWarningCount.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task ResolveReportAsync_ConcurrentWithDisputeNoShowAsync_SerializesOnTransportAndReportLocks()
    {
        var offenderEmail = $"conc_disp_off_{Guid.NewGuid():N}@test.com";
        var victim1Email = $"conc_disp_v1_{Guid.NewGuid():N}@test.com";
        var victim2Email = $"conc_disp_v2_{Guid.NewGuid():N}@test.com";
        var victim3Email = $"conc_disp_v3_{Guid.NewGuid():N}@test.com";

        var offender = await CreateAuthenticatedClientAsync(offenderEmail);
        var victim1 = await CreateAuthenticatedClientAsync(victim1Email);
        var victim2 = await CreateAuthenticatedClientAsync(victim2Email);
        var victim3 = await CreateAuthenticatedClientAsync(victim3Email);
        var (admin, adminId) = await CreateAdminClientAsync($"conc_disp_adm_{Guid.NewGuid():N}@test.com");
        var offenderId = await GetUserIdByEmailAsync(offenderEmail);

        async Task<(Guid MatchId, Guid ReportId)> CreateNoShowAsync(HttpClient victimClient, string tag)
        {
            var offer = await (await offender.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Viru {tag}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Riia {tag}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A6", Number = $"9{tag}" },
                AvailableSeatCount = 2,
                Price = 15m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await victimClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 15m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();
            (await offender.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == offer.Id);
                offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
                await prepDb.SaveChangesAsync();
            }

            (await victimClient.PostAsJsonAsync(
                $"api/v1/Transports/{match.Id}/no-show",
                new ReportNoShowRequest { Reason = $"No show {tag}" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
                .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
            var createdReport = reports!.Items.Single(r => r.TransportId == match.Id);
            return (match.Id, createdReport.Id);
        }

        // 1st and 2nd no-shows set initial 7-day cooldown on offender
        await CreateNoShowAsync(victim1, "01");
        var (match2Id, report2Id) = await CreateNoShowAsync(victim2, "02");

        // Sub-case A: DisputeNoShowAsync holds Transport lock, ResolveReportAsync blocks until Dispute commits, then sees DisputedAt = true and re-applies cooldown
        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {match2Id} FOR UPDATE");

            var resolveTask = Task.Run(() => moderation2.ResolveReportAsync(
                report2Id,
                new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Upheld after dispute" },
                adminId));
            await WaitForPostgresLockWaiterAsync(db1, resolveTask);

            var r2 = await db1.Reports.SingleAsync(r => r.Id == report2Id);
            r2.FileNoShowDispute(offenderId, "Concurrent dispute", DateTime.UtcNow);
            var u1 = await db1.Users.SingleAsync(u => u.Id == offenderId);
            u1.NoShowCooldownUntilUtc = null;
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var resolveResult = await resolveTask;
            resolveResult.Outcome.Should().Be(ServiceOutcome.Success);
            resolveResult.Data!.IsDisputed.Should().BeTrue();
        }
        else
        {
            (await offender.PostAsJsonAsync(
                $"api/v1/Transports/{match2Id}/dispute-no-show",
                new DisputeNoShowRequest { Reason = "Concurrent dispute" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await admin.PostAsJsonAsync(
                $"api/v1/Admin/reports/{report2Id}/resolve",
                new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Upheld after dispute" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offenderAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderId);
            offenderAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            offenderAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

            var report2After = await verifyDb.Reports.AsNoTracking().SingleAsync(r => r.Id == report2Id);
            report2After.Status.Should().Be(EReportStatus.Resolved);
            report2After.DisputedAt.Should().NotBeNull();
        }

        // Clear cooldown so offender can create 3rd ride for Sub-case B
        (await admin.PostAsync($"api/v1/Admin/users/{offenderId}/clear-cooldown", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var (match3Id, report3Id) = await CreateNoShowAsync(victim3, "03");

        // Sub-case B: ResolveReportAsync holds Transport lock (dismissing report3), DisputeNoShowAsync blocks and returns 409 Conflict
        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var transport2 = scope2.ServiceProvider.GetRequiredService<IRideLifecycleService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {match3Id} FOR UPDATE");

            var disputeTask = Task.Run(() => transport2.DisputeNoShowAsync(
                match3Id,
                new DisputeNoShowRequest { Reason = "Late dispute vs dismiss" },
                offenderId));
            await WaitForPostgresLockWaiterAsync(db1, disputeTask);

            var t3 = await db1.Transports.SingleAsync(t => t.Id == match3Id);
            t3.RestoreCompletedFromNoShow();
            var r3 = await db1.Reports.SingleAsync(r => r.Id == report3Id);
            r3.Dismiss(adminId, "Dismissed concurrently", DateTime.UtcNow);
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var disputeResult = await disputeTask;
            disputeResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        }
        else
        {
            (await admin.PostAsJsonAsync(
                $"api/v1/Admin/reports/{report3Id}/resolve",
                new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Dismissed concurrently" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await offender.PostAsJsonAsync(
                $"api/v1/Transports/{match3Id}/dispute-no-show",
                new DisputeNoShowRequest { Reason = "Late dispute vs dismiss" }))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var match3After = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == match3Id);
            match3After.Status.Should().Be(ETransportStatus.Completed);

            var report3After = await verifyDb.Reports.AsNoTracking().SingleAsync(r => r.Id == report3Id);
            report3After.Status.Should().Be(EReportStatus.Dismissed);
            report3After.DisputedAt.Should().BeNull();
        }
    }

    [Fact]
    public async Task CreateOrGetShareLinkAsync_ConcurrentDuplicateRequests_ReturnSingleActiveToken()
    {
        var driverEmail = $"conc_shr_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_shr_pas_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111SHR" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 14m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage[] responses;
        if (IsPostgres())
        {
            responses = await Task.WhenAll(
                Enumerable.Range(0, 5)
                    .Select(_ => passenger.PostAsync($"api/v1/Transports/{match.Id}/share-link", null)));
        }
        else
        {
            var r1 = await passenger.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
            var r2 = await passenger.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
            responses = [r1, r2];
        }

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        var links = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<TripShareLinkModel>()));
        links.Select(l => l!.Token).Distinct().Should().HaveCount(1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeShares = await db.TripShares
                .AsNoTracking()
                .Where(s => s.TransportId == match.Id && s.CreatedByUserId == passengerId && !s.IsDeleted && s.RevokedAtUtc == null)
                .ToListAsync();
            activeShares.Should().ContainSingle();

            if (IsPostgres())
            {
                // Partial unique index IX_TripShares_Transport_User_Active enforces at most one active share per (TransportId, CreatedByUserId).
                db.TripShares.Add(new TripShare
                {
                    Id = Guid.NewGuid(),
                    TransportId = match.Id,
                    CreatedByUserId = passengerId,
                    Token = $"dup-index-probe-{Guid.NewGuid():N}",
                    ExpiresAtUtc = DateTime.UtcNow.AddDays(4)
                });
                var insertDuplicate = () => db.SaveChangesAsync();
                await insertDuplicate.Should().ThrowAsync<DbUpdateException>();
            }
        }
    }

    [Fact]
    public async Task CreateOrGetShareLinkAsync_ConcurrentWithCancelAndComplete_PreventsActive24HourShareOnTerminalRide()
    {
        var driverEmail = $"conc_shrt_drv_{Guid.NewGuid():N}@test.com";
        var passengerEmail = $"conc_shrt_pas_{Guid.NewGuid():N}@test.com";
        var driver = await CreateAuthenticatedClientAsync(driverEmail);
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        async Task<(Guid OfferId, Guid MatchId)> CreateAcceptedRideAsync(string tag)
        {
            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Viru {tag}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Riia {tag}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = $"2{tag}" },
                AvailableSeatCount = 2,
                Price = 15m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(3)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 15m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();
            (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            return (offer.Id, match.Id);
        }

        if (IsPostgres())
        {
            // Sub-case A: Cancel holds Transport FOR UPDATE -> CreateOrGetShareLinkAsync blocks, re-reads Cancelled status, returns 409 Conflict
            var (_, cancelLockMatchId) = await CreateAcceptedRideAsync("01S");
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var shareService2 = scope2.ServiceProvider.GetRequiredService<ITripShareService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {cancelLockMatchId} FOR UPDATE");

                var shareTask = Task.Run(() => shareService2.CreateOrGetShareLinkAsync(cancelLockMatchId, passengerId));
                await WaitForPostgresLockWaiterAsync(db1, shareTask);

                var t1 = await db1.Transports.SingleAsync(t => t.Id == cancelLockMatchId);
                t1.Cancel("Cancelled concurrently", passengerId, DateTime.UtcNow, isLateCancellation: false);
                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var shareResult = await shareTask;
                shareResult.Outcome.Should().Be(ServiceOutcome.Conflict);
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                (await verifyDb.TripShares.CountAsync(s => s.TransportId == cancelLockMatchId)).Should().Be(0);
            }

            // Sub-case B: Complete holds Transport FOR UPDATE -> CreateOrGetShareLinkAsync blocks, re-reads Completed status, returns 409 Conflict
            var (completeLockOfferId, completeLockMatchId) = await CreateAcceptedRideAsync("02S");
            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == completeLockOfferId);
                offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
                await prepDb.SaveChangesAsync();
            }

            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var shareService2 = scope2.ServiceProvider.GetRequiredService<ITripShareService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {completeLockMatchId} FOR UPDATE");

                var shareTask = Task.Run(() => shareService2.CreateOrGetShareLinkAsync(completeLockMatchId, passengerId));
                await WaitForPostgresLockWaiterAsync(db1, shareTask);

                var t1 = await db1.Transports.SingleAsync(t => t.Id == completeLockMatchId);
                t1.Complete();
                await db1.SaveChangesAsync();
                await tx1.CommitAsync();

                var shareResult = await shareTask;
                shareResult.Outcome.Should().Be(ServiceOutcome.Conflict);
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                (await verifyDb.TripShares.CountAsync(s => s.TransportId == completeLockMatchId)).Should().Be(0);
            }

            // Sub-case C: HTTP race between POST /share-link and POST /cancel never leaves a 24h share on a Cancelled ride
            var (_, httpCancelMatchId) = await CreateAcceptedRideAsync("03S");
            var cancelRaceResponses = await Task.WhenAll(
                passenger.PostAsync($"api/v1/Transports/{httpCancelMatchId}/share-link", null),
                passenger.PostAsJsonAsync($"api/v1/Transports/{httpCancelMatchId}/cancel", new CancelTransportRequest { Reason = "Concurrent cancel" }));
            var shareVsCancelResp = cancelRaceResponses[0];
            var cancelResp = cancelRaceResponses[1];

            cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
            shareVsCancelResp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var shares = await verifyDb.TripShares.AsNoTracking().Where(s => s.TransportId == httpCancelMatchId).ToListAsync();
                if (shareVsCancelResp.StatusCode == HttpStatusCode.Conflict)
                {
                    shares.Should().BeEmpty();
                }
                else
                {
                    shares.Should().ContainSingle();
                    shares[0].ExpiresAtUtc.Should().BeOnOrBefore(DateTime.UtcNow.Add(TripShareService.PostTerminalGracePeriod).AddMinutes(1));
                }
            }

            // Sub-case D: HTTP race between POST /share-link and POST /complete never leaves a 24h share on a Completed ride
            var (httpCompleteOfferId, httpCompleteMatchId) = await CreateAcceptedRideAsync("04S");
            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == httpCompleteOfferId);
                offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
                await prepDb.SaveChangesAsync();
            }

            var completeRaceResponses = await Task.WhenAll(
                passenger.PostAsync($"api/v1/Transports/{httpCompleteMatchId}/share-link", null),
                driver.PostAsync($"api/v1/Transports/{httpCompleteMatchId}/complete", null));
            var shareVsCompleteResp = completeRaceResponses[0];
            var completeResp = completeRaceResponses[1];

            completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
            shareVsCompleteResp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var shares = await verifyDb.TripShares.AsNoTracking().Where(s => s.TransportId == httpCompleteMatchId).ToListAsync();
                if (shareVsCompleteResp.StatusCode == HttpStatusCode.Conflict)
                {
                    shares.Should().BeEmpty();
                }
                else
                {
                    shares.Should().ContainSingle();
                    shares[0].ExpiresAtUtc.Should().BeOnOrBefore(DateTime.UtcNow.Add(TripShareService.PostTerminalGracePeriod).AddMinutes(1));
                }
            }
        }
        else
        {
            var (_, cancelMatchId) = await CreateAcceptedRideAsync("01M");
            (await passenger.PostAsJsonAsync($"api/v1/Transports/{cancelMatchId}/cancel", new CancelTransportRequest { Reason = "Cancelled" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await passenger.PostAsync($"api/v1/Transports/{cancelMatchId}/share-link", null))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);

            var (completeOfferId, completeMatchId) = await CreateAcceptedRideAsync("02M");
            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == completeOfferId);
                offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
                await prepDb.SaveChangesAsync();
            }
            (await driver.PostAsync($"api/v1/Transports/{completeMatchId}/complete", null))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await passenger.PostAsync($"api/v1/Transports/{completeMatchId}/share-link", null))
                .StatusCode.Should().Be(HttpStatusCode.Conflict);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await verifyDb.TripShares.CountAsync(s => s.TransportId == cancelMatchId || s.TransportId == completeMatchId)).Should().Be(0);
        }
    }

    [Fact]
    public async Task CreateOrGetShareLinkAsync_WhenPreviouslyExpiredShareExists_RevokesExpiredAndCreatesNewActiveShare()
    {
        var driver = await CreateAuthenticatedClientAsync($"exp_shr_drv_{Guid.NewGuid():N}@test.com");
        var passengerEmail = $"exp_shr_pas_{Guid.NewGuid():N}@test.com";
        var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
        var passengerId = await GetUserIdByEmailAsync(passengerEmail);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "333EXP" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var firstResp = await passenger.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
        firstResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstLink = await firstResp.Content.ReadFromJsonAsync<TripShareLinkModel>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var existing = await db.TripShares.SingleAsync(s => s.Token == firstLink!.Token);
            existing.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        var secondResp = await passenger.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
        secondResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondLink = await secondResp.Content.ReadFromJsonAsync<TripShareLinkModel>();
        secondLink!.Token.Should().NotBe(firstLink!.Token);

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var shares = await verifyDb.TripShares
                .AsNoTracking()
                .Where(s => s.TransportId == match.Id && s.CreatedByUserId == passengerId)
                .ToListAsync();
            shares.Should().HaveCount(2);
            shares.Single(s => s.Token == firstLink.Token).RevokedAtUtc.Should().NotBeNull();
            shares.Single(s => s.Token == secondLink.Token).RevokedAtUtc.Should().BeNull();
        }
    }

    [Fact]
    public async Task CooldownUpdates_ConcurrentOperationsOnDistinctTransports_SerializeOnUserLockAndPreserveActiveCooldown()
    {
        // Sub-case A: DisputeNoShowAsync blocks on User FOR UPDATE while concurrent 3rd late cancellation commits cooldown -> cooldown preserved.
        var offenderAEmail = $"cool_race_a_off_{Guid.NewGuid():N}@test.com";
        var victimAEmail = $"cool_race_a_vic_{Guid.NewGuid():N}@test.com";
        var counterAEmail = $"cool_race_a_cp_{Guid.NewGuid():N}@test.com";
        var offenderA = await CreateAuthenticatedClientAsync(offenderAEmail);
        var victimA = await CreateAuthenticatedClientAsync(victimAEmail);
        var counterA = await CreateAuthenticatedClientAsync(counterAEmail);
        var offenderAId = await GetUserIdByEmailAsync(offenderAEmail);

        async Task<(Guid OfferId, Guid MatchId)> CreateAcceptedOfferMatchAsync(
            HttpClient driverClient,
            HttpClient passengerClient,
            DateTime startAtUtc,
            string tag)
        {
            var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = $"Viru {tag}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = $"Riia {tag}" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = $"1{tag}" },
                AvailableSeatCount = 2,
                Price = 15m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = startAtUtc
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 15m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();
            (await driverClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            return (offer.Id, match.Id);
        }

        // 1 reported no-show (Match 1) + 2 committed late cancellations (L1, L2) + 1 accepted ride within 24h (L3)
        var (noShowOfferId, noShowMatchId) = await CreateAcceptedOfferMatchAsync(offenderA, victimA, DateTime.UtcNow.AddDays(2), "NS1");
        using (var prepScope = _factory.Services.CreateScope())
        {
            var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == noShowOfferId);
            offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
            await prepDb.SaveChangesAsync();
        }
        (await victimA.PostAsJsonAsync($"api/v1/Transports/{noShowMatchId}/no-show", new ReportNoShowRequest { Reason = "Absent" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        for (var i = 1; i <= 2; i++)
        {
            var (_, lateMatchId) = await CreateAcceptedOfferMatchAsync(offenderA, counterA, DateTime.UtcNow.AddHours(6 + i), $"LC{i}");
            (await offenderA.PostAsJsonAsync($"api/v1/Transports/{lateMatchId}/cancel", new CancelTransportRequest { Reason = $"Late {i}" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var (_, thirdLateMatchId) = await CreateAcceptedOfferMatchAsync(offenderA, counterA, DateTime.UtcNow.AddHours(8), "LC3");

        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var transport2 = scope2.ServiceProvider.GetRequiredService<IRideLifecycleService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"User\" WHERE \"Id\" = {offenderAId} FOR UPDATE");

            var disputeTask = Task.Run(() => transport2.DisputeNoShowAsync(
                noShowMatchId,
                new DisputeNoShowRequest { Reason = "Concurrent dispute vs 3rd late cancel" },
                offenderAId));
            await WaitForPostgresLockWaiterAsync(db1, disputeTask);

            var lateTransport = await db1.Transports.SingleAsync(t => t.Id == thirdLateMatchId);
            lateTransport.Cancel("Concurrent 3rd late cancel", offenderAId, DateTime.UtcNow, isLateCancellation: true);
            var offenderEntity = await db1.Users.SingleAsync(u => u.Id == offenderAId);
            var expectedCooldown = DateTime.UtcNow.AddDays(7);
            offenderEntity.NoShowCooldownUntilUtc = expectedCooldown;
            offenderEntity.ConcurrencyStamp = Guid.NewGuid().ToString();
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var disputeResult = await disputeTask;
            disputeResult.Outcome.Should().Be(ServiceOutcome.Success);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offenderAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderAId);
            offenderAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            offenderAfter.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(expectedCooldown, TimeSpan.FromSeconds(5));
        }
        else
        {
            (await offenderA.PostAsJsonAsync($"api/v1/Transports/{thirdLateMatchId}/cancel", new CancelTransportRequest { Reason = "3rd late cancel" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await offenderA.PostAsJsonAsync($"api/v1/Transports/{noShowMatchId}/dispute-no-show", new DisputeNoShowRequest { Reason = "Dispute after 3rd late cancel" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offenderAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderAId);
            offenderAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            offenderAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));
        }

        // Sub-case B: Concurrent ResolveReportAsync (upholding disputed Match 2) + DisputeNoShowAsync (Match 3) preserves active cooldown.
        var offenderBEmail = $"cool_race_b_off_{Guid.NewGuid():N}@test.com";
        var offenderB = await CreateAuthenticatedClientAsync(offenderBEmail);
        var victimB1 = await CreateAuthenticatedClientAsync($"cool_race_b_v1_{Guid.NewGuid():N}@test.com");
        var victimB2 = await CreateAuthenticatedClientAsync($"cool_race_b_v2_{Guid.NewGuid():N}@test.com");
        var victimB3 = await CreateAuthenticatedClientAsync($"cool_race_b_v3_{Guid.NewGuid():N}@test.com");
        var (adminB, _) = await CreateAdminClientAsync($"cool_race_b_adm_{Guid.NewGuid():N}@test.com");
        var offenderBId = await GetUserIdByEmailAsync(offenderBEmail);

        async Task<(Guid MatchId, Guid ReportId)> CreateNoShowWithReportAsync(HttpClient offenderClient, HttpClient victimClient, string tag)
        {
            var (offerId, matchId) = await CreateAcceptedOfferMatchAsync(offenderClient, victimClient, DateTime.UtcNow.AddDays(2), tag);
            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == offerId);
                offerEntity.StartAt = DateTime.UtcNow.AddHours(-2);
                await prepDb.SaveChangesAsync();
            }

            (await victimClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/no-show", new ReportNoShowRequest { Reason = $"No show {tag}" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            var reports = await (await adminB.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
                .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
            return (matchId, reports!.Items.Single(r => r.TransportId == matchId).Id);
        }

        await CreateNoShowWithReportAsync(offenderB, victimB1, "B1");
        var (matchB2Id, reportB2Id) = await CreateNoShowWithReportAsync(offenderB, victimB2, "B2");
        (await offenderB.PostAsJsonAsync($"api/v1/Transports/{matchB2Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "Dispute B2" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var (matchB3Id, _) = await CreateNoShowWithReportAsync(offenderB, victimB3, "B3");

        if (IsPostgres())
        {
            var raceResponses = await Task.WhenAll(
                adminB.PostAsJsonAsync($"api/v1/Admin/reports/{reportB2Id}/resolve", new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Confirmed B2" }),
                offenderB.PostAsJsonAsync($"api/v1/Transports/{matchB3Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "Dispute B3" }));
            raceResponses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            raceResponses[1].StatusCode.Should().Be(HttpStatusCode.OK);
        }
        else
        {
            (await offenderB.PostAsJsonAsync($"api/v1/Transports/{matchB3Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "Dispute B3" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await adminB.PostAsJsonAsync($"api/v1/Admin/reports/{reportB2Id}/resolve", new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Confirmed B2" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offenderBAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderBId);
            offenderBAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            offenderBAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));
        }

        // Sub-case C: Concurrent ReportNoShowAsync on distinct Transports (2nd, 3rd, and 4th no-shows) sets cooldown once without 40P01 deadlock and emits single warning.
        var offenderCEmail = $"cool_race_c_off_{Guid.NewGuid():N}@test.com";
        var offenderC = await CreateAuthenticatedClientAsync(offenderCEmail);
        var victimC1 = await CreateAuthenticatedClientAsync($"cool_race_c_v1_{Guid.NewGuid():N}@test.com");
        var victimC2 = await CreateAuthenticatedClientAsync($"cool_race_c_v2_{Guid.NewGuid():N}@test.com");
        var victimC3 = await CreateAuthenticatedClientAsync($"cool_race_c_v3_{Guid.NewGuid():N}@test.com");
        var victimC4 = await CreateAuthenticatedClientAsync($"cool_race_c_v4_{Guid.NewGuid():N}@test.com");
        var offenderCId = await GetUserIdByEmailAsync(offenderCEmail);

        var (offerC1Id, matchC1Id) = await CreateAcceptedOfferMatchAsync(offenderC, victimC1, DateTime.UtcNow.AddDays(2), "C1");
        var (offerC2Id, matchC2Id) = await CreateAcceptedOfferMatchAsync(offenderC, victimC2, DateTime.UtcNow.AddDays(3), "C2");
        var (offerC3Id, matchC3Id) = await CreateAcceptedOfferMatchAsync(offenderC, victimC3, DateTime.UtcNow.AddDays(4), "C3");
        var (offerC4Id, matchC4Id) = await CreateAcceptedOfferMatchAsync(offenderC, victimC4, DateTime.UtcNow.AddDays(5), "C4");
        using (var prepScope = _factory.Services.CreateScope())
        {
            var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offers = await prepDb.TransportOffer
                .Where(o => o.Id == offerC1Id || o.Id == offerC2Id || o.Id == offerC3Id || o.Id == offerC4Id)
                .ToListAsync();
            foreach (var o in offers)
            {
                o.StartAt = DateTime.UtcNow.AddHours(-2);
            }
            await prepDb.SaveChangesAsync();
        }

        (await victimC1.PostAsJsonAsync($"api/v1/Transports/{matchC1Id}/no-show", new ReportNoShowRequest { Reason = "No show C1" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        if (IsPostgres())
        {
            var reportRaceResponses = await Task.WhenAll(
                victimC2.PostAsJsonAsync($"api/v1/Transports/{matchC2Id}/no-show", new ReportNoShowRequest { Reason = "No show C2" }),
                victimC3.PostAsJsonAsync($"api/v1/Transports/{matchC3Id}/no-show", new ReportNoShowRequest { Reason = "No show C3" }),
                victimC4.PostAsJsonAsync($"api/v1/Transports/{matchC4Id}/no-show", new ReportNoShowRequest { Reason = "No show C4" }));
            reportRaceResponses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            reportRaceResponses[1].StatusCode.Should().Be(HttpStatusCode.OK);
            reportRaceResponses[2].StatusCode.Should().Be(HttpStatusCode.OK);
        }
        else
        {
            (await victimC2.PostAsJsonAsync($"api/v1/Transports/{matchC2Id}/no-show", new ReportNoShowRequest { Reason = "No show C2" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await victimC3.PostAsJsonAsync($"api/v1/Transports/{matchC3Id}/no-show", new ReportNoShowRequest { Reason = "No show C3" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await victimC4.PostAsJsonAsync($"api/v1/Transports/{matchC4Id}/no-show", new ReportNoShowRequest { Reason = "No show C4" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offenderCAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderCId);
            offenderCAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            offenderCAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

            var warningCount = await verifyDb.Notifications.AsNoTracking()
                .CountAsync(n => n.UserId == offenderCId && n.TemplateKey == "notification.noShowCooldownWarning");
            warningCount.Should().Be(1);
        }
    }

    [Fact]
    public async Task ClearNoShowCooldownAsync_ExecutesInTransactionWithUserLock_AndRotatesConcurrencyStamp()
    {
        var offenderEmail = $"clear_lock_off_{Guid.NewGuid():N}@test.com";
        await CreateAuthenticatedClientAsync(offenderEmail);
        var (_, adminId) = await CreateAdminClientAsync($"clear_lock_adm_{Guid.NewGuid():N}@test.com");
        var offenderId = await GetUserIdByEmailAsync(offenderEmail);

        string? initialStamp;
        using (var prepScope = _factory.Services.CreateScope())
        {
            var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await prepDb.Users.SingleAsync(u => u.Id == offenderId);
            user.NoShowCooldownUntilUtc = DateTime.UtcNow.AddDays(5);
            await prepDb.SaveChangesAsync();
            initialStamp = user.ConcurrencyStamp;
        }

        string? stampBeforeClear = initialStamp;
        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"User\" WHERE \"Id\" = {offenderId} FOR UPDATE");

            var clearTask = Task.Run(() => moderation2.ClearNoShowCooldownAsync(offenderId, adminId));
            await WaitForPostgresLockWaiterAsync(db1, clearTask);

            var user1 = await db1.Users.SingleAsync(u => u.Id == offenderId);
            user1.NoShowCooldownUntilUtc = DateTime.UtcNow.AddDays(10);
            user1.ConcurrencyStamp = Guid.NewGuid().ToString();
            stampBeforeClear = user1.ConcurrencyStamp;
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var clearResult = await clearTask;
            clearResult.Outcome.Should().Be(ServiceOutcome.Success);
            clearResult.Data!.NoShowCooldownUntilUtc.Should().BeNull();
        }
        else
        {
            using var scope = _factory.Services.CreateScope();
            var moderation = scope.ServiceProvider.GetRequiredService<IModerationService>();
            var clearResult = await moderation.ClearNoShowCooldownAsync(offenderId, adminId);
            clearResult.Outcome.Should().Be(ServiceOutcome.Success);
            clearResult.Data!.NoShowCooldownUntilUtc.Should().BeNull();
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderId);
            userAfter.NoShowCooldownUntilUtc.Should().BeNull();
            userAfter.ConcurrencyStamp.Should().NotBeNullOrWhiteSpace();
            userAfter.ConcurrencyStamp.Should().NotBe(stampBeforeClear);
        }
    }

    [Fact]
    public async Task LockUserAsync_SerializesWithConcurrentSetNoShowCooldownUntilAsync_WithoutConcurrencyException()
    {
        var targetEmail = $"lock_cool_usr_{Guid.NewGuid():N}@test.com";
        await CreateAuthenticatedClientAsync(targetEmail);
        var (_, adminId) = await CreateAdminClientAsync($"lock_cool_adm_{Guid.NewGuid():N}@test.com");
        var targetId = await GetUserIdByEmailAsync(targetEmail);

        var expectedCooldown = DateTime.UtcNow.AddDays(7);

        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var uow1 = scope1.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await uow1.Users.SetNoShowCooldownUntilAsync(targetId, expectedCooldown);

            var lockTask = Task.Run(() => moderation2.LockUserAsync(targetId, adminId));
            await WaitForPostgresLockWaiterAsync(db1, lockTask);

            await tx1.CommitAsync();

            var lockResult = await lockTask;
            lockResult.Outcome.Should().Be(ServiceOutcome.Success);
            lockResult.Data!.IsLockedOut.Should().BeTrue();
            lockResult.Data.NoShowCooldownUntilUtc.Should().NotBeNull();
            lockResult.Data.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(expectedCooldown, TimeSpan.FromSeconds(5));
        }
        else
        {
            using var scope1 = _factory.Services.CreateScope();
            var uow1 = scope1.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await uow1.Users.SetNoShowCooldownUntilAsync(targetId, expectedCooldown);

            using var scope2 = _factory.Services.CreateScope();
            var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();
            var lockResult = await moderation2.LockUserAsync(targetId, adminId);
            lockResult.Outcome.Should().Be(ServiceOutcome.Success);
            lockResult.Data!.IsLockedOut.Should().BeTrue();
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == targetId);
            userAfter.LockoutEnabled.Should().BeTrue();
            userAfter.LockoutEnd.Should().Be(DateTimeOffset.MaxValue);
            userAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            userAfter.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(expectedCooldown, TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task LockUserAsync_ConcurrentWithInstantBookDeleteProfileAndAccept_CompletesWithoutDeadlock()
    {
        var (adminClient, adminId) = await CreateAdminClientAsync($"lock_deadlock_adm_{Guid.NewGuid():N}@test.com");

        // Sub-case A: Deterministic lock-order proof (TransportOffer -> User) + live concurrent Instant Book race.
        var driverAEmail = $"lock_ib_drv_{Guid.NewGuid():N}@test.com";
        var driverA = await CreateAuthenticatedClientAsync(driverAEmail);
        var passengerA = await CreateAuthenticatedClientAsync($"lock_ib_pas_{Guid.NewGuid():N}@test.com");
        var driverAId = await GetUserIdByEmailAsync(driverAEmail);

        var offerA = await (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111IB1" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        if (IsPostgres())
        {
            // Deterministic check: hold TransportOffer FOR UPDATE, start LockUserAsync (waits on TransportOffer, NOT User),
            // then acquire User FOR UPDATE in tx1 — would 40P01 deadlock if LockUserAsync locked User before TransportOffer.
            var offerA2 = await (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Parnu", Address = "Ranna 2" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111IB2" },
                AvailableSeatCount = 2,
                Price = 12m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                InstantBookEnabled = true,
                StartAt = DateTime.UtcNow.AddDays(4)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var moderation2 = scope2.ServiceProvider.GetRequiredService<IModerationService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {offerA2!.Id} FOR UPDATE");

                var lockTask = Task.Run(() => moderation2.LockUserAsync(driverAId, adminId));
                await WaitForPostgresLockWaiterAsync(db1, lockTask);

                // Acquiring User FOR UPDATE while holding TransportOffer must not deadlock against LockUserAsync.
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {driverAId} FOR UPDATE");
                await tx1.CommitAsync();

                var lockRes = await lockTask;
                lockRes.Outcome.Should().Be(ServiceOutcome.Success);
            }

            // Live concurrent Instant Book vs LockUserAsync on a fresh driver/offer
            var driverA2Email = $"lock_ib_drv2_{Guid.NewGuid():N}@test.com";
            var driverA2 = await CreateAuthenticatedClientAsync(driverA2Email);
            var driverA2Id = await GetUserIdByEmailAsync(driverA2Email);
            var offerLive = await (await driverA2.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 3" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "222IB3" },
                AvailableSeatCount = 3,
                Price = 15m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                InstantBookEnabled = true,
                StartAt = DateTime.UtcNow.AddDays(3)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var ibResponses = await Task.WhenAll(
                adminClient.PostAsync($"api/v1/Admin/users/{driverA2Id}/lock", null),
                passengerA.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerLive!.Id}", new RequestForOfferRequest
                {
                    PersonCount = 1,
                    Price = 15m
                }));

            ibResponses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            ibResponses[1].StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.NotFound);

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == driverA2Id)).LockoutEnd.Should().Be(DateTimeOffset.MaxValue);
            (await verifyDb.TransportOffer.IgnoreQueryFilters().AsNoTracking().SingleAsync(o => o.Id == offerLive.Id)).IsDeleted.Should().BeTrue();
            var activeMatches = await verifyDb.Transports.AsNoTracking()
                .CountAsync(t => t.TransportOfferId == offerLive.Id && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted));
            activeMatches.Should().Be(0);
        }
        else
        {
            (await passengerA.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerA!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 15m
            })).StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);
            (await adminClient.PostAsync($"api/v1/Admin/users/{driverAId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Sub-case B: Concurrent DeleteProfileAsync vs LockUserAsync.
        var userBEmail = $"lock_del_usr_{Guid.NewGuid():N}@test.com";
        var userB = await CreateAuthenticatedClientAsync(userBEmail);
        var userBId = await GetUserIdByEmailAsync(userBEmail);
        var offerB = await (await userB.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333DL1" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        if (IsPostgres())
        {
            var deleteRaceResponses = await Task.WhenAll(
                adminClient.PostAsync($"api/v1/Admin/users/{userBId}/lock", null),
                userB.DeleteAsync("api/v1/Account/profile"));

            deleteRaceResponses[0].StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.NotFound);
            deleteRaceResponses[1].StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.NotFound);
        }
        else
        {
            (await userB.DeleteAsync("api/v1/Account/profile")).StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.OK);
            (await adminClient.PostAsync($"api/v1/Admin/users/{userBId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await verifyDb.TransportOffer.IgnoreQueryFilters().AsNoTracking().SingleAsync(o => o.Id == offerB!.Id)).IsDeleted.Should().BeTrue();
            var userBAfter = await verifyDb.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == userBId);
            (userBAfter.IsDeleted || userBAfter.LockoutEnd == DateTimeOffset.MaxValue).Should().BeTrue();
        }

        // Sub-case C: Concurrent AcceptAsync vs LockUserAsync.
        var driverCEmail = $"lock_acc_drv_{Guid.NewGuid():N}@test.com";
        var driverC = await CreateAuthenticatedClientAsync(driverCEmail);
        var passengerC = await CreateAuthenticatedClientAsync($"lock_acc_pas_{Guid.NewGuid():N}@test.com");
        var driverCId = await GetUserIdByEmailAsync(driverCEmail);

        var offerC = await (await driverC.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "RAV4", Number = "444AC1" },
            AvailableSeatCount = 2,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var matchC = await (await passengerC.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerC!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 16m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        if (IsPostgres())
        {
            var acceptRaceResponses = await Task.WhenAll(
                adminClient.PostAsync($"api/v1/Admin/users/{driverCId}/lock", null),
                driverC.PostAsync($"api/v1/Transports/{matchC!.Id}/accept", null));

            acceptRaceResponses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            acceptRaceResponses[1].StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.Conflict, HttpStatusCode.Unauthorized);
        }
        else
        {
            (await driverC.PostAsync($"api/v1/Transports/{matchC!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await adminClient.PostAsync($"api/v1/Admin/users/{driverCId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == driverCId)).LockoutEnd.Should().Be(DateTimeOffset.MaxValue);
            (await verifyDb.TransportOffer.IgnoreQueryFilters().AsNoTracking().SingleAsync(o => o.Id == offerC.Id)).IsDeleted.Should().BeTrue();
            var matchCAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == matchC!.Id);
            matchCAfter.Status.Should().Be(ETransportStatus.Cancelled);
        }
    }

    [Fact]
    public async Task UserBlockService_BlockUserAsync_SerializesAgainstConcurrentAcceptAndMatchRequestsWithoutDeadlock()
    {
        // Sub-case A: Deterministic lock-order check on PostgreSQL + AcceptAsync vs BlockUserAsync race
        var driverAEmail = $"blk_race_drvA_{Guid.NewGuid():N}@test.com";
        var passengerAEmail = $"blk_race_pasA_{Guid.NewGuid():N}@test.com";
        var driverA = await CreateAuthenticatedClientAsync(driverAEmail);
        var passengerA = await CreateAuthenticatedClientAsync(passengerAEmail);
        var driverAId = await GetUserIdByEmailAsync(driverAEmail);
        var passengerAId = await GetUserIdByEmailAsync(passengerAEmail);

        var offerA = await (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 10" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 10" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "577AA1" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var matchA = await (await passengerA.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerA!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        if (IsPostgres())
        {
            // Deterministic deadlock check: hold TransportOffer + Transports FOR UPDATE in tx1 (like AcceptAsync),
            // start BlockUserAsync in tx2 (commits UserBlock in tx1 while holding User, then waits on Transports in tx2),
            // then acquire User FOR UPDATE in tx1 — would 40P01 deadlock if BlockUserAsync held User while locking Transports.
            using (var scope1 = _factory.Services.CreateScope())
            using (var scope2 = _factory.Services.CreateScope())
            {
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var blockService2 = scope2.ServiceProvider.GetRequiredService<IUserBlockService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {offerA.Id} FOR UPDATE");
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {matchA!.Id} FOR UPDATE");

                var blockTask = Task.Run(() => blockService2.BlockUserAsync(
                    passengerAId,
                    new CreateUserBlockRequest { BlockedUserId = driverAId }));
                await WaitForPostgresLockWaiterAsync(db1, blockTask);

                // Acquiring User FOR UPDATE while holding Transports must not deadlock against BlockUserAsync.
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {driverAId} FOR UPDATE");
                var blockVisibleToTx1 = await db1.UserBlocks.AsNoTracking()
                    .AnyAsync(b => !b.IsDeleted && b.BlockerId == passengerAId && b.BlockedUserId == driverAId);
                blockVisibleToTx1.Should().BeTrue();
                await tx1.RollbackAsync();

                var blockResult = await blockTask;
                blockResult.Outcome.Should().Be(ServiceOutcome.Success);
                blockResult.Data!.HasUpcomingAcceptedRide.Should().BeFalse();
            }

            using (var verifyScope = _factory.Services.CreateScope())
            {
                var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var matchAAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == matchA!.Id);
                matchAAfter.Status.Should().Be(ETransportStatus.Cancelled);
            }
        }
        else
        {
            var blockResp = await passengerA.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = driverAId });
            blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
            (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!.HasUpcomingAcceptedRide.Should().BeFalse();
            (await driverA.PostAsync($"api/v1/Transports/{matchA!.Id}/accept", null)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Conflict);
        }

        // Sub-case B: Live concurrent BlockUserAsync vs AcceptAsync
        var driverBEmail = $"blk_race_drvB_{Guid.NewGuid():N}@test.com";
        var passengerBEmail = $"blk_race_pasB_{Guid.NewGuid():N}@test.com";
        var driverB = await CreateAuthenticatedClientAsync(driverBEmail);
        var passengerB = await CreateAuthenticatedClientAsync(passengerBEmail);
        var driverBId = await GetUserIdByEmailAsync(driverBEmail);

        var offerB = await (await driverB.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 11" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 11" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "577BB1" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var matchB = await (await passengerB.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerB!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        BlockedUserModel blockedB;
        if (IsPostgres())
        {
            var responses = await Task.WhenAll(
                passengerB.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = driverBId }),
                driverB.PostAsync($"api/v1/Transports/{matchB!.Id}/accept", null));

            responses[0].StatusCode.Should().Be(HttpStatusCode.Created);
            responses[1].StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Conflict);
            blockedB = (await responses[0].Content.ReadFromJsonAsync<BlockedUserModel>())!;
        }
        else
        {
            (await driverB.PostAsync($"api/v1/Transports/{matchB!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            var blockResp = await passengerB.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = driverBId });
            blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
            blockedB = (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!;
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var matchBAfter = await verifyDb.Transports.AsNoTracking().SingleAsync(t => t.Id == matchB!.Id);
            matchBAfter.Status.Should().NotBe(ETransportStatus.Submitted);
            if (matchBAfter.Status == ETransportStatus.Accepted)
            {
                blockedB.HasUpcomingAcceptedRide.Should().BeTrue();
            }
            else
            {
                matchBAfter.Status.Should().Be(ETransportStatus.Cancelled);
                blockedB.HasUpcomingAcceptedRide.Should().BeFalse();
            }
        }

        // Sub-case C: Live concurrent BlockUserAsync vs RequestForOfferAsync (standard + Instant-Book)
        var driverCEmail = $"blk_race_drvC_{Guid.NewGuid():N}@test.com";
        var passengerCEmail = $"blk_race_pasC_{Guid.NewGuid():N}@test.com";
        var driverC = await CreateAuthenticatedClientAsync(driverCEmail);
        var passengerC = await CreateAuthenticatedClientAsync(passengerCEmail);
        var driverCId = await GetUserIdByEmailAsync(driverCEmail);

        var offerC = await (await driverC.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 12" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 12" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "577CC1" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        BlockedUserModel blockedC;
        if (IsPostgres())
        {
            var responses = await Task.WhenAll(
                passengerC.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = driverCId }),
                passengerC.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerC!.Id}", new RequestForOfferRequest
                {
                    PersonCount = 1,
                    Price = 15m
                }));

            responses[0].StatusCode.Should().Be(HttpStatusCode.Created);
            responses[1].StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Forbidden);
            blockedC = (await responses[0].Content.ReadFromJsonAsync<BlockedUserModel>())!;
        }
        else
        {
            var blockResp = await passengerC.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = driverCId });
            blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
            blockedC = (await blockResp.Content.ReadFromJsonAsync<BlockedUserModel>())!;
            (await passengerC.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerC!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 15m
            })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var submittedCount = await verifyDb.Transports.AsNoTracking()
                .CountAsync(t => t.TransportOfferId == offerC!.Id && t.Status == ETransportStatus.Submitted);
            submittedCount.Should().Be(0);
            var acceptedCount = await verifyDb.Transports.AsNoTracking()
                .CountAsync(t => t.TransportOfferId == offerC!.Id && t.Status == ETransportStatus.Accepted);
            blockedC.HasUpcomingAcceptedRide.Should().Be(acceptedCount > 0);
        }

        // Sub-case D: Live concurrent BlockUserAsync vs OfferForNeedAsync and JoinWaitlistAsync
        var ownerDEmail = $"blk_race_ownD_{Guid.NewGuid():N}@test.com";
        var otherDEmail = $"blk_race_othD_{Guid.NewGuid():N}@test.com";
        var fillerDEmail = $"blk_race_filD_{Guid.NewGuid():N}@test.com";
        var ownerD = await CreateAuthenticatedClientAsync(ownerDEmail);
        var otherD = await CreateAuthenticatedClientAsync(otherDEmail);
        var fillerD = await CreateAuthenticatedClientAsync(fillerDEmail);
        var ownerDId = await GetUserIdByEmailAsync(ownerDEmail);

        var needD = await (await ownerD.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 13" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Parnu", Address = "Ranna 13" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var fullOfferD = await (await ownerD.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 14" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 14" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "577DD1" },
            AvailableSeatCount = 1,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            InstantBookEnabled = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        // Fill the single seat so waitlist is open
        (await fillerD.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{fullOfferD!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 14m
        })).StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK);

        if (IsPostgres())
        {
            var responses = await Task.WhenAll(
                otherD.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = ownerDId }),
                otherD.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{needD!.Id}", new OfferForNeedRequest
                {
                    AvailableSeatCount = 3,
                    Price = 12m,
                    Vehicle = new CreateUpdateVehicleModel { Make = "Ford", Model = "Focus", Number = "577DD2" }
                }),
                otherD.PostAsJsonAsync($"api/v1/TransportOffers/{fullOfferD.Id}/waitlist", new JoinOfferWaitlistRequest
                {
                    RequestedSeats = 1
                }));

            responses[0].StatusCode.Should().Be(HttpStatusCode.Created);
            responses[1].StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Forbidden);
            responses[2].StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Forbidden);
        }
        else
        {
            (await otherD.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = ownerDId }))
                .StatusCode.Should().Be(HttpStatusCode.Created);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var submittedForNeed = await verifyDb.Transports.AsNoTracking()
                .CountAsync(t => t.TransportNeedId == needD!.Id && t.Status == ETransportStatus.Submitted);
            submittedForNeed.Should().Be(0);

            var activeWaitlistCount = await verifyDb.OfferWaitlistEntries.AsNoTracking()
                .CountAsync(w => w.TransportOfferId == fullOfferD.Id && !w.IsDeleted && w.NotifiedAt == null);
            activeWaitlistCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task ReviewCreate_ConcurrentWithReportNoShowOrSoftDelete_NeverPersistsReviewOnNoShowOrDeletedMatch()
    {
        async Task<(HttpClient Driver, HttpClient Passenger, Guid DriverId, Guid PassengerId, Guid MatchId)> CreateDepartedAcceptedMatchAsync(string tag)
        {
            var driverEmail = $"conc_rev_ns_{tag}_drv_{Guid.NewGuid():N}@test.com";
            var passengerEmail = $"conc_rev_ns_{tag}_pas_{Guid.NewGuid():N}@test.com";
            var driver = await CreateAuthenticatedClientAsync(driverEmail);
            var passenger = await CreateAuthenticatedClientAsync(passengerEmail);
            var driverId = await GetUserIdByEmailAsync(driverEmail);
            var passengerId = await GetUserIdByEmailAsync(passengerEmail);

            var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 5" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "526REV" },
                AvailableSeatCount = 2,
                Price = 12m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            var match = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 12m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            using (var prepScope = _factory.Services.CreateScope())
            {
                var prepDb = prepScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerEntity = await prepDb.TransportOffer.SingleAsync(o => o.Id == offer.Id);
                offerEntity.StartAt = DateTime.UtcNow.AddMinutes(-15);
                await prepDb.SaveChangesAsync();
            }

            return (driver, passenger, driverId, passengerId, match.Id);
        }

        // Sub-case A: Deterministic TOCTOU race — ReportNoShow commits while ReviewService.CreateAsync waits on FOR UPDATE.
        var (driverA, passengerA, driverAId, passengerAId, matchAId) = await CreateDepartedAcceptedMatchAsync("a");
        if (IsPostgres())
        {
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var reviewService2 = scope2.ServiceProvider.GetRequiredService<IReviewService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {matchAId} FOR UPDATE");

            // Scope 2 passes the pre-lock GetReviewAccessInfoAsync check (reads Accepted),
            // then blocks on LockForReviewSubmissionAsync (FOR UPDATE).
            var reviewTask = Task.Run(() => reviewService2.CreateAsync(
                new CreateReviewRequest { TransportId = matchAId, Rating = 5, Comment = "Should be rejected" },
                driverAId));
            await WaitForPostgresLockWaiterAsync(db1, reviewTask);

            var tr1 = await db1.Transports.SingleAsync(t => t.Id == matchAId);
            tr1.ReportNoShow(passengerAId, DateTime.UtcNow);
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var reviewResult = await reviewTask;
            reviewResult.Outcome.Should().Be(ServiceOutcome.Conflict);
            reviewResult.ErrorMessage.Should().Be("You cannot review a ride marked as no-show.");
        }
        else
        {
            (await passengerA.PostAsJsonAsync(
                $"api/v1/Transports/{matchAId}/no-show",
                new ReportNoShowRequest { Reason = "Driver did not arrive" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            var reviewResp = await driverA.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
            {
                TransportId = matchAId,
                Rating = 5,
                Comment = "Should be rejected"
            });
            reviewResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using (var verifyScopeA = _factory.Services.CreateScope())
        {
            var verifyDbA = verifyScopeA.ServiceProvider.GetRequiredService<AppDbContext>();
            var trA = await verifyDbA.Transports.AsNoTracking().SingleAsync(t => t.Id == matchAId);
            trA.Status.Should().Be(ETransportStatus.NoShow);

            var reviewCountA = await verifyDbA.Reviews.AsNoTracking()
                .CountAsync(r => r.TransportId == matchAId && !r.IsDeleted);
            reviewCountA.Should().Be(0);
        }

        // Sub-case B: Deterministic TOCTOU race — Transport is soft-deleted while ReviewService.CreateAsync waits on FOR UPDATE.
        if (IsPostgres())
        {
            var (_, _, driverBId, _, matchBId) = await CreateDepartedAcceptedMatchAsync("b");
            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var reviewService2 = scope2.ServiceProvider.GetRequiredService<IReviewService>();

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {matchBId} FOR UPDATE");

            var reviewTask = Task.Run(() => reviewService2.CreateAsync(
                new CreateReviewRequest { TransportId = matchBId, Rating = 4, Comment = "Should be 404" },
                driverBId));
            await WaitForPostgresLockWaiterAsync(db1, reviewTask);

            var tr1 = await db1.Transports.SingleAsync(t => t.Id == matchBId);
            tr1.SoftDelete(DateTime.UtcNow);
            await db1.SaveChangesAsync();
            await tx1.CommitAsync();

            var reviewResult = await reviewTask;
            reviewResult.Outcome.Should().Be(ServiceOutcome.NotFound);
            reviewResult.ErrorMessage.Should().Be("Ride match not found.");

            using var verifyScopeB = _factory.Services.CreateScope();
            var verifyDbB = verifyScopeB.ServiceProvider.GetRequiredService<AppDbContext>();
            var reviewCountB = await verifyDbB.Reviews.AsNoTracking()
                .CountAsync(r => r.TransportId == matchBId && !r.IsDeleted);
            reviewCountB.Should().Be(0);
        }

        // Sub-case C: Live concurrent HTTP race between ReportNoShowAsync and ReviewService.CreateAsync.
        if (IsPostgres())
        {
            var (driverC, passengerC, _, _, matchCId) = await CreateDepartedAcceptedMatchAsync("c");

            var noShowTask = passengerC.PostAsJsonAsync(
                $"api/v1/Transports/{matchCId}/no-show",
                new ReportNoShowRequest { Reason = "Driver absent" });
            var reviewTask = driverC.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
            {
                TransportId = matchCId,
                Rating = 5,
                Comment = "Concurrent race review"
            });

            var responses = await Task.WhenAll(noShowTask, reviewTask);
            responses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            responses[1].StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);

            using var verifyScopeC = _factory.Services.CreateScope();
            var verifyDbC = verifyScopeC.ServiceProvider.GetRequiredService<AppDbContext>();
            var reviewCountC = await verifyDbC.Reviews.AsNoTracking()
                .CountAsync(r => r.TransportId == matchCId && !r.IsDeleted);
            if (responses[1].StatusCode == HttpStatusCode.Conflict)
            {
                reviewCountC.Should().Be(0);
            }
            else
            {
                reviewCountC.Should().Be(1);
            }
        }
    }

    [Fact]
    public async Task ConcurrentAdUpdateAndCopyOnWriteLocationVehicleUpdate_CompletesWithoutDeadlockOrLostReassignment()
    {
        var user = await CreateAuthenticatedClientAsync($"cow_deadlock_{Guid.NewGuid():N}@test.com");

        var locA = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var locB = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Riia 2"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var locC = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Parnu",
            Address = "Ranna 3"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var vehA = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "528AAA"
        })).Content.ReadFromJsonAsync<VehicleModel>();
        var vehB = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Number = "528BBB"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var futureStart = DateTime.UtcNow.AddDays(5);

        var createOfferResp = await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = locA!.Id,
            DestinationLocationId = locB!.Id,
            VehicleId = vehA!.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureStart
        });
        createOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await createOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var createNeedResp = await user.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = locA.Id,
            DestinationLocationId = locB.Id,
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = futureStart
        });
        createNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await createNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Run concurrent rounds of:
        //  - Offer update referencing locA/locB/locC and vehA/vehB (alternating endpoint order)
        //  - Need update referencing locA/locB/locC (alternating endpoint order)
        //  - Copy-on-write Location update on locA and locB (which locks Location -> updates Need & Offer)
        //  - Copy-on-write Vehicle update on vehA (which locks Vehicle -> updates Offer)
        var rounds = IsPostgres() ? 10 : 3;
        for (var i = 0; i < rounds; i++)
        {
            var swapEndpoints = i % 2 == 1;
            var offerStartId = swapEndpoints ? locC!.Id : locA.Id;
            var offerDestId = swapEndpoints ? locA.Id : locB.Id;
            var needStartId = swapEndpoints ? locB.Id : locA.Id;
            var needDestId = swapEndpoints ? locA.Id : locC!.Id;
            var offerVehId = swapEndpoints ? vehB!.Id : vehA.Id;

            var offerUpdateTask = user.PutAsJsonAsync($"api/v1/TransportOffers/{offer!.Id}", new UpdateTransportOfferRequest
            {
                StartLocationId = offerStartId,
                DestinationLocationId = offerDestId,
                VehicleId = offerVehId,
                AvailableSeatCount = 3,
                Price = 15m + i,
                AcceptedPaymentMethods = ["Cash"],
                StartAt = futureStart.AddHours(i)
            });

            var needUpdateTask = user.PutAsJsonAsync($"api/v1/TransportNeeds/{need!.Id}", new UpdateTransportNeedRequest
            {
                StartLocationId = needStartId,
                DestinationLocationId = needDestId,
                PersonCount = 1,
                Price = 12m + i,
                StartAt = futureStart.AddHours(i)
            });

            var locAUpdateTask = user.PutAsJsonAsync($"api/v1/Locations/{locA.Id}", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = $"Viru {10 + i}"
            });

            var locBUpdateTask = user.PutAsJsonAsync($"api/v1/Locations/{locB.Id}", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = $"Riia {20 + i}"
            });

            var vehAUpdateTask = user.PutAsJsonAsync($"api/v1/Vehicles/{vehA.Id}", new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = $"Octavia R{i}",
                Number = "528AAA"
            });

            var responses = await Task.WhenAll(
                offerUpdateTask,
                needUpdateTask,
                locAUpdateTask,
                locBUpdateTask,
                vehAUpdateTask);

            foreach (var resp in responses)
            {
                resp.StatusCode.Should().Be(HttpStatusCode.NoContent,
                    $"round {i} should never fail with 500/40P01 deadlock");
            }
        }

        // Verify saved entities reflect the final round and ads retain valid non-deleted references.
        var finalLocA = await (await user.GetAsync($"api/v1/Locations/{locA.Id}"))
            .Content.ReadFromJsonAsync<LocationModel>();
        var finalLocB = await (await user.GetAsync($"api/v1/Locations/{locB.Id}"))
            .Content.ReadFromJsonAsync<LocationModel>();
        var finalVehA = await (await user.GetAsync($"api/v1/Vehicles/{vehA.Id}"))
            .Content.ReadFromJsonAsync<VehicleModel>();
        var finalOffer = await (await user.GetAsync($"api/v1/TransportOffers/{offer!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var finalNeed = await (await user.GetAsync($"api/v1/TransportNeeds/{need!.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();

        finalLocA!.Address.Should().Be($"Viru {10 + rounds - 1}");
        finalLocB!.Address.Should().Be($"Riia {20 + rounds - 1}");
        finalVehA!.Model.Should().Be($"Octavia R{rounds - 1}");
        finalOffer.Should().NotBeNull();
        finalOffer!.StartLocation.Should().NotBeNull();
        finalOffer.DestinationLocation.Should().NotBeNull();
        finalOffer.Vehicle.Should().NotBeNull();
        finalNeed.Should().NotBeNull();
        finalNeed!.StartLocation.Should().NotBeNull();
        finalNeed.DestinationLocation.Should().NotBeNull();

        // Deterministic Postgres check: concurrent CoW snapshot reassignment while an ad update without
        // location override waits on TransportOffer FOR UPDATE must NOT be overwritten.
        if (IsPostgres())
        {
            var freshLocResp = await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Viljandi",
                Address = "Original Street 1"
            });
            freshLocResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var freshLoc = await freshLocResp.Content.ReadFromJsonAsync<LocationModel>();

            var freshOfferResp = await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocationId = freshLoc!.Id,
                DestinationLocationId = locC!.Id,
                VehicleId = vehB!.Id,
                AvailableSeatCount = 2,
                Price = 25m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = futureStart.AddDays(2)
            });
            freshOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var freshOffer = await freshOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();
            var ownerId = (await db1.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == freshOffer!.Id)).UserId;

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Location\" WHERE \"Id\" = {freshLoc.Id} FOR UPDATE");

            // Hold both Location and TransportOffer locks in Location -> TransportOffer order while the
            // concurrent ad update (with no location override) waits on TransportOffer FOR UPDATE.
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {freshOffer!.Id} FOR UPDATE");

            var updateTask = Task.Run(() => offerService2.UpdateAsync(
                freshOffer.Id,
                new UpdateTransportOfferRequest
                {
                    AvailableSeatCount = 2,
                    Price = 30m,
                    AcceptedPaymentMethods = ["Cash"],
                    StartAt = futureStart.AddDays(2)
                },
                ownerId));
            await WaitForPostgresLockWaiterAsync(db1, updateTask);

            // Simulate CopyOnWriteSnapshotHelper.UpdateAsync: create snapshot, update saved location, reassign offer FK.
            var trackedLoc = await db1.Location.SingleAsync(l => l.Id == freshLoc.Id);
            var snapshot = trackedLoc.CreateSnapshotCopyForUser(ownerId);
            db1.Location.Add(snapshot);
            trackedLoc.Address = "Updated Street 99";
            await db1.SaveChangesAsync();

            await db1.TransportOffer
                .Where(o => !o.IsDeleted && o.StartLocationId == freshLoc.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.StartLocationId, snapshot.Id));
            await tx1.CommitAsync();

            var updateResult = await updateTask;
            updateResult.IsSuccess.Should().BeTrue();

            using var verifyScope = _factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persistedOffer = await verifyDb.TransportOffer
                .AsNoTracking()
                .Include(o => o.StartLocation)
                .SingleAsync(o => o.Id == freshOffer.Id);
            persistedOffer.Price.Should().Be(30m);
            persistedOffer.StartLocationId.Should().Be(snapshot.Id);
            persistedOffer.StartLocation!.IsSnapshot.Should().BeTrue();
            persistedOffer.StartLocation.Address.Should().Be("Original Street 1");
        }
    }

    [Fact]
    public async Task AuthSessionIssuance_SerializedWithCredentialChangesAndLockout_LeavesNoStaleActiveRefreshTokens()
    {
        const string initialPassword = "Password1!";
        const string changedPassword = "Password2!";
        const string resetPassword = "Password3!";

        async Task<(Guid UserId, string Email, JwtResponse Session)> RegisterUserAsync(string prefix)
        {
            var email = $"{prefix}_{Guid.NewGuid():N}@test.com";
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
            {
                Email = email,
                Password = initialPassword,
                PasswordConfirmation = initialPassword,
                FirstName = "Auth",
                LastName = "Race"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var jwt = (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
            return (jwt.UserId, email, jwt);
        }

        async Task<List<RefreshToken>> GetActiveTokensAsync(Guid userId)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.RefreshTokens
                .AsNoTracking()
                .Where(t => t.UserId == userId && !t.IsDeleted && t.RevokedAt == null)
                .ToListAsync();
        }

        string HashToken(string rawToken)
        {
            using var scope = _factory.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IJwtTokenService>().HashRefreshToken(rawToken);
        }

        var useConcurrentExecution = IsPostgres();

        // 1. Concurrent RefreshAsync + LoginAsync vs ChangePasswordAsync
        {
            var (userId, email, initialSession) = await RegisterUserAsync("race_chgpwd");
            Task<ServiceResult<JwtResponse>> RunRefreshAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.RefreshAsync(new RefreshTokenRequest { RefreshToken = initialSession.RefreshToken! });
            });
            Task<ServiceResult<JwtResponse>> RunLoginAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.LoginAsync(new Login { Email = email, Password = initialPassword });
            });
            Task<ServiceResult<JwtResponse>> RunChangePwdAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var profile = scope.ServiceProvider.GetRequiredService<IAccountProfileService>();
                return await profile.ChangePasswordAsync(userId, new ChangePasswordRequest
                {
                    CurrentPassword = initialPassword,
                    NewPassword = changedPassword,
                    ConfirmNewPassword = changedPassword
                });
            });

            ServiceResult<JwtResponse> changePwdResult;
            if (useConcurrentExecution)
            {
                var refreshTask = RunRefreshAsync();
                var loginTask = RunLoginAsync();
                var changePwdTask = RunChangePwdAsync();
                await Task.WhenAll(refreshTask, loginTask, changePwdTask);
                changePwdResult = await changePwdTask;
            }
            else
            {
                changePwdResult = await RunChangePwdAsync();
                (await RunRefreshAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunLoginAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
            }

            changePwdResult.IsSuccess.Should().BeTrue();
            var expectedHash = HashToken(changePwdResult.Data!.RefreshToken!);
            var activeTokens = await GetActiveTokensAsync(userId);
            activeTokens.Should().ContainSingle("only the replacement token from ChangePasswordAsync may remain active");
            activeTokens[0].TokenHash.Should().Be(expectedHash);
        }

        // 2. Concurrent RefreshAsync + LoginAsync vs ResetPasswordAsync
        {
            var (userId, email, initialSession) = await RegisterUserAsync("race_resetpwd");
            string resetToken;
            using (var scope = _factory.Services.CreateScope())
            {
                var gateway = scope.ServiceProvider.GetRequiredService<IIdentityAccountGateway>();
                resetToken = (await gateway.GeneratePasswordResetTokenAsync(userId))!;
            }

            Task<ServiceResult<JwtResponse>> RunRefreshAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.RefreshAsync(new RefreshTokenRequest { RefreshToken = initialSession.RefreshToken! });
            });
            Task<ServiceResult<JwtResponse>> RunLoginAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.LoginAsync(new Login { Email = email, Password = initialPassword });
            });
            Task<ServiceResult<Message>> RunResetPwdAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.ResetPasswordAsync(new ResetPasswordRequest
                {
                    Email = email,
                    Token = resetToken,
                    NewPassword = resetPassword,
                    ConfirmNewPassword = resetPassword
                });
            });

            ServiceResult<Message> resetPwdResult;
            if (useConcurrentExecution)
            {
                var refreshTask = RunRefreshAsync();
                var loginTask = RunLoginAsync();
                var resetPwdTask = RunResetPwdAsync();
                await Task.WhenAll(refreshTask, loginTask, resetPwdTask);
                resetPwdResult = await resetPwdTask;
            }
            else
            {
                resetPwdResult = await RunResetPwdAsync();
                (await RunRefreshAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunLoginAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
            }

            resetPwdResult.IsSuccess.Should().BeTrue();
            var activeTokens = await GetActiveTokensAsync(userId);
            activeTokens.Should().BeEmpty("ResetPasswordAsync must leave zero active refresh tokens");
        }

        // 3. Concurrent RefreshAsync + LoginAsync vs email-changing UpdateProfileAsync
        {
            var (userId, email, initialSession) = await RegisterUserAsync("race_email");
            var newEmail = $"race_email_new_{Guid.NewGuid():N}@test.com";

            Task<ServiceResult<JwtResponse>> RunRefreshAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.RefreshAsync(new RefreshTokenRequest { RefreshToken = initialSession.RefreshToken! });
            });
            Task<ServiceResult<JwtResponse>> RunLoginAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.LoginAsync(new Login { Email = email, Password = initialPassword });
            });
            Task<ServiceResult<UserProfile>> RunUpdateEmailAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var profile = scope.ServiceProvider.GetRequiredService<IAccountProfileService>();
                return await profile.UpdateProfileAsync(userId, new UpdateProfileRequest
                {
                    FirstName = "Auth",
                    LastName = "Race",
                    Email = newEmail,
                    CurrentPassword = initialPassword
                });
            });

            ServiceResult<UserProfile> updateResult;
            if (useConcurrentExecution)
            {
                var refreshTask = RunRefreshAsync();
                var loginTask = RunLoginAsync();
                var updateEmailTask = RunUpdateEmailAsync();
                await Task.WhenAll(refreshTask, loginTask, updateEmailTask);
                updateResult = await updateEmailTask;
            }
            else
            {
                updateResult = await RunUpdateEmailAsync();
                (await RunRefreshAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunLoginAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
            }

            updateResult.IsSuccess.Should().BeTrue();
            updateResult.Data!.JwtResponse.Should().NotBeNull();

            var expectedHash = HashToken(updateResult.Data.JwtResponse!.RefreshToken!);
            var activeTokens = await GetActiveTokensAsync(userId);
            activeTokens.Should().ContainSingle("only the replacement token from email-changing UpdateProfileAsync may remain active");
            activeTokens[0].TokenHash.Should().Be(expectedHash);
        }

        // 4. Concurrent RefreshAsync + LoginAsync vs ModerationService.LockUserAsync
        {
            var (userId, email, initialSession) = await RegisterUserAsync("race_lock");
            var (adminId, _, _) = await RegisterUserAsync("race_admin");

            Task<ServiceResult<JwtResponse>> RunRefreshAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.RefreshAsync(new RefreshTokenRequest { RefreshToken = initialSession.RefreshToken! });
            });
            Task<ServiceResult<JwtResponse>> RunLoginAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
                return await auth.LoginAsync(new Login { Email = email, Password = initialPassword });
            });
            Task<ServiceResult<AdminUserModel>> RunLockUserAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var moderation = scope.ServiceProvider.GetRequiredService<IModerationService>();
                return await moderation.LockUserAsync(userId, adminId);
            });

            ServiceResult<AdminUserModel> lockResult;
            if (useConcurrentExecution)
            {
                var refreshTask = RunRefreshAsync();
                var loginTask = RunLoginAsync();
                var lockTask = RunLockUserAsync();
                await Task.WhenAll(refreshTask, loginTask, lockTask);
                lockResult = await lockTask;
            }
            else
            {
                lockResult = await RunLockUserAsync();
                (await RunRefreshAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunLoginAsync()).Outcome.Should().Be(ServiceOutcome.LockedOut);
            }

            lockResult.IsSuccess.Should().BeTrue();
            var activeTokens = await GetActiveTokensAsync(userId);
            activeTokens.Should().BeEmpty("LockUserAsync must leave zero active refresh tokens");
        }

        // 5. Deterministic PostgreSQL FOR UPDATE serialization check:
        //    Prove RefreshAsync and LoginAsync each block on the User row lock and fail cleanly once revocation + lockout commits.
        if (IsPostgres())
        {
            // 5a. RefreshAsync blocks on User FOR UPDATE
            {
                var (userId, _, initialSession) = await RegisterUserAsync("pg_lock_refresh");
                using var scope1 = _factory.Services.CreateScope();
                using var scope2 = _factory.Services.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var auth2 = scope2.ServiceProvider.GetRequiredService<IAuthService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {userId} FOR UPDATE");

                var blockedRefreshTask = Task.Run(() => auth2.RefreshAsync(
                    new RefreshTokenRequest { RefreshToken = initialSession.RefreshToken! }));
                await WaitForPostgresLockWaiterAsync(db1, blockedRefreshTask);

                var now = DateTime.UtcNow;
                await db1.RefreshTokens
                    .Where(t => t.UserId == userId && !t.IsDeleted && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.RevokedAt, now)
                        .SetProperty(t => t.ModifiedAt, now));
                await tx1.CommitAsync();

                var refreshResult = await blockedRefreshTask;
                refreshResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await GetActiveTokensAsync(userId)).Should().BeEmpty("blocked RefreshAsync must not leave an unrevoked RefreshToken");
            }

            // 5b. LoginAsync blocks on User FOR UPDATE
            {
                var (userId, email, _) = await RegisterUserAsync("pg_lock_login");
                using var scope1 = _factory.Services.CreateScope();
                using var scope2 = _factory.Services.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var auth2 = scope2.ServiceProvider.GetRequiredService<IAuthService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {userId} FOR UPDATE");

                var blockedLoginTask = Task.Run(() => auth2.LoginAsync(
                    new Login { Email = email, Password = initialPassword }));
                await WaitForPostgresLockWaiterAsync(db1, blockedLoginTask);

                var now = DateTime.UtcNow;
                await db1.RefreshTokens
                    .Where(t => t.UserId == userId && !t.IsDeleted && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.RevokedAt, now)
                        .SetProperty(t => t.ModifiedAt, now));
                await db1.Users
                    .Where(u => u.Id == userId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.LockoutEnabled, true)
                        .SetProperty(u => u.LockoutEnd, DateTimeOffset.MaxValue));
                await tx1.CommitAsync();

                var loginResult = await blockedLoginTask;
                loginResult.Outcome.Should().Be(ServiceOutcome.LockedOut);
                (await GetActiveTokensAsync(userId)).Should().BeEmpty("blocked LoginAsync must not leave an unrevoked RefreshToken");
            }
        }
    }

    [Fact]
    public async Task ModerationService_LockUserAsync_SerializesAgainstConcurrentInstantBookAndAdCreation()
    {
        async Task<(Guid UserId, HttpClient Client)> RegisterConfirmedUserAsync(string prefix)
        {
            var email = $"{prefix}_{Guid.NewGuid():N}@test.com";
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
            {
                Email = email,
                Password = "Password1!",
                PasswordConfirmation = "Password1!",
                FirstName = "Race",
                LastName = "User"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            await _factory.ConfirmUserEmailAsync(email);
            var jwt = (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
            return (jwt.UserId, client);
        }

        async Task<TransportOfferModel> CreateInstantBookOfferAsync(HttpClient driverClient)
        {
            var resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "111AAA" },
                AvailableSeatCount = 3,
                Price = 15m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                InstantBookEnabled = true,
                StartAt = DateTime.UtcNow.AddDays(5)
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        }

        async Task<(int ActiveMatches, int ActiveFutureOffers, int ActiveFutureNeeds)> CountRemainingActiveAsync(Guid userId)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;

            var activeMatches = await db.Transports
                .AsNoTracking()
                .CountAsync(t =>
                    !t.IsDeleted
                    && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                    && (t.UserId == userId
                        || (t.TransportNeed != null && t.TransportNeed.UserId == userId)
                        || (t.TransportOffer != null && t.TransportOffer.UserId == userId)));

            var activeFutureOffers = await db.TransportOffer
                .AsNoTracking()
                .CountAsync(o => !o.IsDeleted && o.IsAd && o.UserId == userId && o.StartAt > now);

            var activeFutureNeeds = await db.TransportNeed
                .AsNoTracking()
                .CountAsync(n => !n.IsDeleted && n.IsAd && n.UserId == userId && n.StartAt > now);

            return (activeMatches, activeFutureOffers, activeFutureNeeds);
        }

        var (adminId, _) = await RegisterConfirmedUserAsync("lock_race_admin");
        var (_, driverClient) = await RegisterConfirmedUserAsync("lock_race_driver");
        var instantBookOffer = await CreateInstantBookOfferAsync(driverClient);

        // 1. Concurrent Instant-Book RequestForOfferAsync + offer/need creation vs LockUserAsync
        {
            var (targetUserId, _) = await RegisterConfirmedUserAsync("lock_race_target");

            Task<ServiceResult<TransportMatchModel>> RunInstantBookAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var matching = scope.ServiceProvider.GetRequiredService<IRideMatchingService>();
                return await matching.RequestForOfferAsync(
                    instantBookOffer.Id,
                    new RequestForOfferRequest { PersonCount = 1, Price = 15m },
                    targetUserId);
            });

            Task<ServiceResult<TransportOfferModel>> RunCreateOfferAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var offers = scope.ServiceProvider.GetRequiredService<ITransportOfferService>();
                return await offers.CreateResultAsync(
                    new CreateUpdateTransportOfferModel
                    {
                        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
                        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
                        Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "222BBB" },
                        AvailableSeatCount = 2,
                        Price = 12m,
                        AcceptedPaymentMethods = ["Cash"],
                        IsAd = true,
                        StartAt = DateTime.UtcNow.AddDays(6)
                    },
                    targetUserId);
            });

            Task<ServiceResult<TransportNeedModel>> RunCreateNeedAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var needs = scope.ServiceProvider.GetRequiredService<ITransportNeedService>();
                return await needs.CreateResultAsync(
                    new CreateUpdateTransportNeedModel
                    {
                        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 3" },
                        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Pushkini 3" },
                        PersonCount = 1,
                        Price = 10m,
                        IsAd = true,
                        StartAt = DateTime.UtcNow.AddDays(7)
                    },
                    targetUserId);
            });

            Task<ServiceResult<AdminUserModel>> RunLockAsync() => Task.Run(async () =>
            {
                using var scope = _factory.Services.CreateScope();
                var moderation = scope.ServiceProvider.GetRequiredService<IModerationService>();
                return await moderation.LockUserAsync(targetUserId, adminId);
            });

            ServiceResult<AdminUserModel> lockResult;
            if (IsPostgres())
            {
                var instantBookTask = RunInstantBookAsync();
                var createOfferTask = RunCreateOfferAsync();
                var createNeedTask = RunCreateNeedAsync();
                var lockTask = RunLockAsync();
                await Task.WhenAll(instantBookTask, createOfferTask, createNeedTask, lockTask);
                lockResult = await lockTask;
            }
            else
            {
                lockResult = await RunLockAsync();
                (await RunInstantBookAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunCreateOfferAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await RunCreateNeedAsync()).Outcome.Should().Be(ServiceOutcome.Unauthorized);
            }

            lockResult.IsSuccess.Should().BeTrue();
            var remaining = await CountRemainingActiveAsync(targetUserId);
            remaining.ActiveMatches.Should().Be(0, "LockUserAsync must not leave any uncancelled Submitted or Accepted match");
            remaining.ActiveFutureOffers.Should().Be(0, "LockUserAsync must not leave any active future ride offer");
            remaining.ActiveFutureNeeds.Should().Be(0, "LockUserAsync must not leave any active future ride need");
        }

        // 2. Deterministic PostgreSQL FOR UPDATE serialization checks:
        //    Prove in-flight RequestForOfferAsync (Instant-Book), CreateResultAsync (offer & need)
        //    each block on User FOR UPDATE and fail with Unauthorized once lockout commits.
        if (IsPostgres())
        {
            // 2a. Instant-Book RequestForOfferAsync blocks on User FOR UPDATE
            {
                var (targetUserId, _) = await RegisterConfirmedUserAsync("pg_lock_ib");
                using var scope1 = _factory.Services.CreateScope();
                using var scope2 = _factory.Services.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var matching2 = scope2.ServiceProvider.GetRequiredService<IRideMatchingService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {targetUserId} FOR UPDATE");

                var blockedRequestTask = Task.Run(() => matching2.RequestForOfferAsync(
                    instantBookOffer.Id,
                    new RequestForOfferRequest { PersonCount = 1, Price = 15m },
                    targetUserId));
                await WaitForPostgresLockWaiterAsync(db1, blockedRequestTask);

                await db1.Users
                    .Where(u => u.Id == targetUserId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.LockoutEnabled, true)
                        .SetProperty(u => u.LockoutEnd, DateTimeOffset.MaxValue));
                await tx1.CommitAsync();

                var reqResult = await blockedRequestTask;
                reqResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await CountRemainingActiveAsync(targetUserId)).ActiveMatches.Should().Be(0);
            }

            // 2b. TransportOfferService.CreateResultAsync blocks on User FOR UPDATE
            {
                var (targetUserId, _) = await RegisterConfirmedUserAsync("pg_lock_offer");
                using var scope1 = _factory.Services.CreateScope();
                using var scope2 = _factory.Services.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {targetUserId} FOR UPDATE");

                var blockedCreateTask = Task.Run(() => offerService2.CreateResultAsync(
                    new CreateUpdateTransportOfferModel
                    {
                        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 5" },
                        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 5" },
                        Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "333CCC" },
                        AvailableSeatCount = 2,
                        Price = 14m,
                        AcceptedPaymentMethods = ["Cash"],
                        IsAd = true,
                        StartAt = DateTime.UtcNow.AddDays(6)
                    },
                    targetUserId));
                await WaitForPostgresLockWaiterAsync(db1, blockedCreateTask);

                await db1.Users
                    .Where(u => u.Id == targetUserId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.LockoutEnabled, true)
                        .SetProperty(u => u.LockoutEnd, DateTimeOffset.MaxValue));
                await tx1.CommitAsync();

                var createResult = await blockedCreateTask;
                createResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await CountRemainingActiveAsync(targetUserId)).ActiveFutureOffers.Should().Be(0);
            }

            // 2c. TransportNeedService.CreateResultAsync blocks on User FOR UPDATE
            {
                var (targetUserId, _) = await RegisterConfirmedUserAsync("pg_lock_need");
                using var scope1 = _factory.Services.CreateScope();
                using var scope2 = _factory.Services.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
                var needService2 = scope2.ServiceProvider.GetRequiredService<ITransportNeedService>();

                await using var tx1 = await db1.Database.BeginTransactionAsync();
                await db1.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"User\" WHERE \"Id\" = {targetUserId} FOR UPDATE");

                var blockedCreateTask = Task.Run(() => needService2.CreateResultAsync(
                    new CreateUpdateTransportNeedModel
                    {
                        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 6" },
                        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 6" },
                        PersonCount = 1,
                        Price = 10m,
                        IsAd = true,
                        StartAt = DateTime.UtcNow.AddDays(6)
                    },
                    targetUserId));
                await WaitForPostgresLockWaiterAsync(db1, blockedCreateTask);

                await db1.Users
                    .Where(u => u.Id == targetUserId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.LockoutEnabled, true)
                        .SetProperty(u => u.LockoutEnd, DateTimeOffset.MaxValue));
                await tx1.CommitAsync();

                var createResult = await blockedCreateTask;
                createResult.Outcome.Should().Be(ServiceOutcome.Unauthorized);
                (await CountRemainingActiveAsync(targetUserId)).ActiveFutureNeeds.Should().Be(0);
            }
        }
    }

    [Fact]
    public async Task SessionRevocationService_CommitsAndRollsBackRefreshTokensAndDevicesAtomically()
    {
        var email = $"session_revoke_tx_{Guid.NewGuid():N}@test.com";
        await CreateAuthenticatedClientAsync(email);
        Guid userId;
        var family1 = Guid.NewGuid();
        var family2 = Guid.NewGuid();
        var token1Id = Guid.NewGuid();
        var token2Id = Guid.NewGuid();
        var device1Id = Guid.NewGuid();
        var device2Id = Guid.NewGuid();
        var now = DateTime.UtcNow;

        using (var seedScope = _factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
            db.RefreshTokens.AddRange(
                RefreshToken.Create(token1Id, userId, family1, $"hash-{token1Id:N}", now.AddDays(7), "Device 1"),
                RefreshToken.Create(token2Id, userId, family2, $"hash-{token2Id:N}", now.AddDays(7), "Device 2"));
            db.UserDevices.AddRange(
                new UserDevice
                {
                    Id = device1Id,
                    UserId = userId,
                    SessionFamilyId = family1,
                    Platform = EDevicePlatform.Android,
                    PushToken = $"push-{device1Id:N}",
                    DeviceName = "Device 1",
                    LastSeenAt = now
                },
                new UserDevice
                {
                    Id = device2Id,
                    UserId = userId,
                    SessionFamilyId = family2,
                    Platform = EDevicePlatform.iOS,
                    PushToken = $"push-{device2Id:N}",
                    DeviceName = "Device 2",
                    LastSeenAt = now
                });
            await db.SaveChangesAsync();
        }

        async Task AssertTokensAndDevicesActiveAsync()
        {
            using var verifyScope = _factory.Services.CreateScope();
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(t => t.Id == token1Id || t.Id == token2Id)
                .ToListAsync();
            var devices = await db.UserDevices
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.Id == device1Id || d.Id == device2Id)
                .ToListAsync();

            tokens.Should().HaveCount(2);
            tokens.Should().OnlyContain(t => t.RevokedAt == null);
            devices.Should().HaveCount(2);
            devices.Should().OnlyContain(d => !d.IsDeleted);
        }

        // Failure in UserDevices soft-delete must roll back RefreshTokens revocation atomically
        // (especially on PostgreSQL where ExecuteUpdateAsync runs immediately inside the transaction).
        using (var failScope = _factory.Services.CreateScope())
        {
            var realUow = failScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var failingUow = new FailingDeviceSoftDeleteUnitOfWork(realUow);
            var revocationService = new SessionRevocationService(failingUow);

            await FluentActions.Invoking(() => revocationService.RevokeSessionFamilyAsync(userId, family1))
                .Should().ThrowAsync<InvalidOperationException>();
        }
        await AssertTokensAndDevicesActiveAsync();

        using (var failScope = _factory.Services.CreateScope())
        {
            var realUow = failScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var failingUow = new FailingDeviceSoftDeleteUnitOfWork(realUow);
            var revocationService = new SessionRevocationService(failingUow);

            await FluentActions.Invoking(() => revocationService.RevokeOtherSessionsAsync(userId, family1))
                .Should().ThrowAsync<InvalidOperationException>();
        }
        await AssertTokensAndDevicesActiveAsync();

        using (var failScope = _factory.Services.CreateScope())
        {
            var realUow = failScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var failingUow = new FailingDeviceSoftDeleteUnitOfWork(realUow);
            var revocationService = new SessionRevocationService(failingUow);

            await FluentActions.Invoking(() => revocationService.RevokeAllUserSessionsAsync(userId))
                .Should().ThrowAsync<InvalidOperationException>();
        }
        await AssertTokensAndDevicesActiveAsync();

        // Success path commits both tables together.
        using (var okScope = _factory.Services.CreateScope())
        {
            var revocationService = okScope.ServiceProvider.GetRequiredService<ISessionRevocationService>();
            await revocationService.RevokeOtherSessionsAsync(userId, family1);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var t1 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token1Id);
            var t2 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token2Id);
            var d1 = await db.UserDevices.IgnoreQueryFilters().AsNoTracking().SingleAsync(d => d.Id == device1Id);
            var d2 = await db.UserDevices.IgnoreQueryFilters().AsNoTracking().SingleAsync(d => d.Id == device2Id);

            t1.RevokedAt.Should().BeNull();
            d1.IsDeleted.Should().BeFalse();
            t2.RevokedAt.Should().NotBeNull();
            d2.IsDeleted.Should().BeTrue();
        }

        using (var okScope = _factory.Services.CreateScope())
        {
            var revocationService = okScope.ServiceProvider.GetRequiredService<ISessionRevocationService>();
            await revocationService.RevokeAllUserSessionsAsync(userId);
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var t1 = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Id == token1Id);
            var d1 = await db.UserDevices.IgnoreQueryFilters().AsNoTracking().SingleAsync(d => d.Id == device1Id);

            t1.RevokedAt.Should().NotBeNull();
            d1.IsDeleted.Should().BeTrue();
        }
    }

    [Fact]
    public async Task CloneOfferAndNeed_ConcurrentWithCopyOnWriteLocationVehicleUpdateAndDelete_CompletesWithoutDeadlockOrMutatedReferences()
    {
        var user = await CreateAuthenticatedClientAsync($"clone_cow_{Guid.NewGuid():N}@test.com");

        var locA = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var locB = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Riia 2"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var vehA = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "559AAA"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var futureStart = DateTime.UtcNow.AddDays(5);

        var sourceOfferResp = await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = locA!.Id,
            DestinationLocationId = locB!.Id,
            VehicleId = vehA!.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureStart
        });
        sourceOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sourceOffer = await sourceOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var sourceNeedResp = await user.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = locA.Id,
            DestinationLocationId = locB.Id,
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = futureStart
        });
        sourceNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sourceNeed = await sourceNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 1. Concurrent Clone (offer + need, alternating ReverseRoute) vs Copy-on-Write Update on saved Location/Vehicle.
        var rounds = IsPostgres() ? 6 : 3;
        var clonedOfferIds = new List<Guid>();
        var clonedNeedIds = new List<Guid>();
        for (var i = 0; i < rounds; i++)
        {
            var reverse = i % 2 == 1;
            var cloneOfferTask = user.PostAsJsonAsync(
                $"api/v1/TransportOffers/{sourceOffer!.Id}/clone",
                new CloneTransportAdRequest
                {
                    StartAt = futureStart.AddDays(1 + i),
                    ReverseRoute = reverse,
                    CopyStopLocations = false
                });
            var cloneNeedTask = user.PostAsJsonAsync(
                $"api/v1/TransportNeeds/{sourceNeed!.Id}/clone",
                new CloneTransportAdRequest
                {
                    StartAt = futureStart.AddDays(1 + i),
                    ReverseRoute = reverse
                });
            var locAUpdateTask = user.PutAsJsonAsync($"api/v1/Locations/{locA.Id}", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = $"Viru Mutated {i}"
            });
            var locBUpdateTask = user.PutAsJsonAsync($"api/v1/Locations/{locB.Id}", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = $"Riia Mutated {i}"
            });
            var vehAUpdateTask = user.PutAsJsonAsync($"api/v1/Vehicles/{vehA.Id}", new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = $"Octavia Mutated {i}",
                Number = "559AAA"
            });

            await Task.WhenAll(cloneOfferTask, cloneNeedTask, locAUpdateTask, locBUpdateTask, vehAUpdateTask);

            var cloneOfferResp = await cloneOfferTask;
            var cloneNeedResp = await cloneNeedTask;
            (await locAUpdateTask).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await locBUpdateTask).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await vehAUpdateTask).StatusCode.Should().Be(HttpStatusCode.NoContent);
            cloneOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
            cloneNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);

            var clonedOffer = await cloneOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
            var clonedNeed = await cloneNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
            clonedOfferIds.Add(clonedOffer!.Id);
            clonedNeedIds.Add(clonedNeed!.Id);
        }

        // Every cloned offer/need must still have original source route/vehicle details (never mutated saved row!).
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offers = await verifyDb.TransportOffer
                .AsNoTracking()
                .Include(o => o.StartLocation)
                .Include(o => o.DestinationLocation)
                .Include(o => o.Vehicle)
                .Where(o => clonedOfferIds.Contains(o.Id))
                .ToListAsync();
            offers.Should().HaveCount(rounds);
            foreach (var offer in offers)
            {
                offer.StartLocation.Should().NotBeNull();
                offer.StartLocation!.IsDeleted.Should().BeFalse();
                offer.StartLocation.Address.Should().BeOneOf("Viru 1", "Riia 2");
                offer.DestinationLocation.Should().NotBeNull();
                offer.DestinationLocation!.IsDeleted.Should().BeFalse();
                offer.DestinationLocation.Address.Should().BeOneOf("Viru 1", "Riia 2");
                offer.Vehicle.Should().NotBeNull();
                offer.Vehicle!.IsDeleted.Should().BeFalse();
                offer.Vehicle.Model.Should().Be("Octavia");
            }

            var needs = await verifyDb.TransportNeed
                .AsNoTracking()
                .Include(n => n.StartLocation)
                .Include(n => n.DestinationLocation)
                .Where(n => clonedNeedIds.Contains(n.Id))
                .ToListAsync();
            needs.Should().HaveCount(rounds);
            foreach (var need in needs)
            {
                need.StartLocation.Should().NotBeNull();
                need.StartLocation!.IsDeleted.Should().BeFalse();
                need.StartLocation.Address.Should().BeOneOf("Viru 1", "Riia 2");
                need.DestinationLocation.Should().NotBeNull();
                need.DestinationLocation!.IsDeleted.Should().BeFalse();
                need.DestinationLocation.Address.Should().BeOneOf("Viru 1", "Riia 2");
            }
        }

        // 2. Concurrent Clone vs Copy-on-Write Delete on saved Location and Vehicle.
        var delLocStart = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Parnu",
            Address = "Delete Start 1"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var delLocDest = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Narva",
            Address = "Delete Dest 2"
        })).Content.ReadFromJsonAsync<LocationModel>();
        var delVeh = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Number = "559DEL"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        var delOffer = await (await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = delLocStart!.Id,
            DestinationLocationId = delLocDest!.Id,
            VehicleId = delVeh!.Id,
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureStart.AddDays(10)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        var delNeed = await (await user.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = delLocStart.Id,
            DestinationLocationId = delLocDest.Id,
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = futureStart.AddDays(10)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var cloneDelOfferTask = user.PostAsJsonAsync(
            $"api/v1/TransportOffers/{delOffer!.Id}/clone",
            new CloneTransportAdRequest { StartAt = futureStart.AddDays(12), ReverseRoute = false, CopyStopLocations = false });
        var cloneDelNeedTask = user.PostAsJsonAsync(
            $"api/v1/TransportNeeds/{delNeed!.Id}/clone",
            new CloneTransportAdRequest { StartAt = futureStart.AddDays(12), ReverseRoute = false });
        var deleteLocTask = user.DeleteAsync($"api/v1/Locations/{delLocStart.Id}");
        var deleteVehTask = user.DeleteAsync($"api/v1/Vehicles/{delVeh.Id}");

        await Task.WhenAll(cloneDelOfferTask, cloneDelNeedTask, deleteLocTask, deleteVehTask);
        var cloneDelOfferResp = await cloneDelOfferTask;
        var cloneDelNeedResp = await cloneDelNeedTask;
        cloneDelOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        cloneDelNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await deleteLocTask).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await deleteVehTask).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var clonedDelOffer = await cloneDelOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var clonedDelNeed = await cloneDelNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        using (var verifyDelScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyDelScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persistedDelOffer = await verifyDb.TransportOffer
                .AsNoTracking()
                .Include(o => o.StartLocation)
                .Include(o => o.DestinationLocation)
                .Include(o => o.Vehicle)
                .SingleAsync(o => o.Id == clonedDelOffer!.Id);
            persistedDelOffer.StartLocation!.IsDeleted.Should().BeFalse();
            persistedDelOffer.StartLocation.Address.Should().Be("Delete Start 1");
            persistedDelOffer.Vehicle!.IsDeleted.Should().BeFalse();
            persistedDelOffer.Vehicle.Model.Should().Be("Corolla");

            var persistedDelNeed = await verifyDb.TransportNeed
                .AsNoTracking()
                .Include(n => n.StartLocation)
                .Include(n => n.DestinationLocation)
                .SingleAsync(n => n.Id == clonedDelNeed!.Id);
            persistedDelNeed.StartLocation!.IsDeleted.Should().BeFalse();
            persistedDelNeed.StartLocation.Address.Should().Be("Delete Start 1");
        }

        // 3. Deterministic Postgres lock-contention check: CloneAsync waits on Location FOR UPDATE while
        // CopyOnWriteSnapshotHelper.UpdateAsync mutates the saved Location in place and reassigns the source ad.
        // CloneAsync MUST detect the concurrent mutation and fall back to a snapshot copy preserving the original address.
        if (IsPostgres())
        {
            var detLocStart = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Viljandi",
                Address = "Clone Original 1"
            })).Content.ReadFromJsonAsync<LocationModel>();
            var detLocDest = await (await user.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Haapsalu",
                Address = "Clone Original 2"
            })).Content.ReadFromJsonAsync<LocationModel>();
            var detVeh = await (await user.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
            {
                Make = "Volkswagen",
                Model = "Golf",
                Number = "559DET"
            })).Content.ReadFromJsonAsync<VehicleModel>();

            var detOffer = await (await user.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocationId = detLocStart!.Id,
                DestinationLocationId = detLocDest!.Id,
                VehicleId = detVeh!.Id,
                AvailableSeatCount = 2,
                Price = 20m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = futureStart.AddDays(15)
            })).Content.ReadFromJsonAsync<TransportOfferModel>();

            using var scope1 = _factory.Services.CreateScope();
            using var scope2 = _factory.Services.CreateScope();
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerService2 = scope2.ServiceProvider.GetRequiredService<ITransportOfferService>();
            var ownerId = (await db1.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == detOffer!.Id)).UserId;

            await using var tx1 = await db1.Database.BeginTransactionAsync();
            await db1.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Location\" WHERE \"Id\" = {detLocStart.Id} FOR UPDATE");

            var cloneTask = Task.Run(() => offerService2.CloneAsync(
                detOffer!.Id,
                new CloneTransportAdRequest
                {
                    StartAt = futureStart.AddDays(20),
                    ReverseRoute = false,
                    CopyStopLocations = false
                },
                ownerId));
            await WaitForPostgresLockWaiterAsync(db1, cloneTask);

            // Simulate CopyOnWriteSnapshotHelper.UpdateAsync: snapshot + mutate saved location + reassign source offer.
            var trackedLoc = await db1.Location.SingleAsync(l => l.Id == detLocStart.Id);
            var snapshot = trackedLoc.CreateSnapshotCopyForUser(ownerId);
            db1.Location.Add(snapshot);
            trackedLoc.Address = "Clone Mutated 99";
            await db1.SaveChangesAsync();
            await db1.TransportOffer
                .Where(o => !o.IsDeleted && o.StartLocationId == detLocStart.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.StartLocationId, snapshot.Id));
            await tx1.CommitAsync();

            var cloneResult = await cloneTask;
            cloneResult.IsSuccess.Should().BeTrue();

            using var verifyDetScope = _factory.Services.CreateScope();
            var verifyDb = verifyDetScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persistedClone = await verifyDb.TransportOffer
                .AsNoTracking()
                .Include(o => o.StartLocation)
                .SingleAsync(o => o.Id == cloneResult.Data!.Id);
            persistedClone.StartLocationId.Should().NotBe(detLocStart.Id);
            persistedClone.StartLocation!.IsSnapshot.Should().BeTrue();
            persistedClone.StartLocation.Address.Should().Be("Clone Original 1");
        }
    }

    private sealed class FailingDeviceSoftDeleteUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        public ILocationRepository Locations => inner.Locations;
        public IVehicleRepository Vehicles => inner.Vehicles;
        public ITransportNeedRepository TransportNeeds => inner.TransportNeeds;
        public ITransportOfferRepository TransportOffers => inner.TransportOffers;
        public IOfferWaitlistRepository OfferWaitlists => inner.OfferWaitlists;
        public ITransportRepository Transports => inner.Transports;
        public IChatMessageRepository ChatMessages => inner.ChatMessages;
        public INotificationRepository Notifications => inner.Notifications;
        public INotificationPreferenceRepository NotificationPreferences => inner.NotificationPreferences;
        public IDepartureReminderLogRepository DepartureReminderLogs => inner.DepartureReminderLogs;
        public ITripShareRepository TripShares => inner.TripShares;
        public IUserDeviceRepository UserDevices { get; } = new ThrowingSoftDeleteUserDeviceRepository(inner.UserDevices);
        public IReviewRepository Reviews => inner.Reviews;
        public IReportRepository Reports => inner.Reports;
        public IFaqRepository Faqs => inner.Faqs;
        public ISavedAlertRepository SavedAlerts => inner.SavedAlerts;
        public IUserBlockRepository UserBlocks => inner.UserBlocks;
        public IRefreshTokenRepository RefreshTokens => inner.RefreshTokens;
        public IUserRepository Users => inner.Users;

        public Schedule AddSchedule(Schedule schedule) => inner.AddSchedule(schedule);
        public void Detach(object entity) => inner.Detach(entity);
        public void ClearChangeTracker() => inner.ClearChangeTracker();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
    }

    private sealed class ThrowingSoftDeleteUserDeviceRepository(IUserDeviceRepository inner) : IUserDeviceRepository
    {
        public Task<PagedResult<RideShare.Application.DTOs.Device.UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) =>
            inner.GetPagedForUserAsync(userId, page, pageSize, cancellationToken);
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => inner.GetByIdAsync(id, cancellationToken);
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => inner.GetActiveByPushTokenAsync(pushToken, cancellationToken);
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => inner.GetActiveByUserAndPushTokenAsync(userId, pushToken, cancellationToken);
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => inner.GetPushTargetsForUserAsync(userId, cancellationToken);
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => inner.GetPushTargetsForUsersAsync(userIds, cancellationToken);
        public UserDevice Add(UserDevice device) => inner.Add(device);
        public void Detach(UserDevice device) => inner.Detach(device);
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated UserDevice soft-delete failure.");
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated UserDevice soft-delete failure.");
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated UserDevice soft-delete failure.");
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            inner.SoftDeleteByPushTokenAsync(pushToken, deletedAtUtc, cancellationToken);
    }
}