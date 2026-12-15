using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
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

public class AdDetailAndOfferUpdateTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AdDetailAndOfferUpdateTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string email, string phone, string firstName, string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        await _factory.ConfirmUserEmailAsync(email);
        return jwt!.Token;
    }

    [Fact]
    public async Task DetailEndpoints_AnonymousMissingId_ReturnsNotFound()
    {
        using var client = CreateClient();

        (await client.GetAsync($"api/v1/TransportNeeds/{Guid.NewGuid()}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        (await client.GetAsync($"api/v1/TransportOffers/{Guid.NewGuid()}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DetailEndpoints_Anonymous_ReturnsPublicFieldsWithoutContactPii()
    {
        using var ownerClient = CreateClient();
        using var anonClient = CreateClient();

        var ownerEmail = $"anon-preview-{Guid.NewGuid():N}@rideshare.ee";
        var ownerToken = await RegisterAsync(ownerClient, ownerEmail, "+372 5111 9999", "Kati", "Kask");
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var needResp = await ownerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Description = "Near hotel" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Description = "City center" },
            PersonCount = 2,
            Price = 12.50m,
            IsAd = true,
            Description = "Kahekesi Tartusse",
            LuggageSize = "Medium",
            PetsAllowed = false,
            SmokingAllowed = false,
            FlexiblePickup = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1", Description = "Main entrance" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5", Description = "Bus station" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = "Mugav sõit",
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = false,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var anonNeedResp = await anonClient.GetAsync($"api/v1/TransportNeeds/{need!.Id}");
        anonNeedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var anonNeed = await anonNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        anonNeed!.IsOwner.Should().BeFalse();
        anonNeed.ContactUnlocked.Should().BeFalse();
        anonNeed.ActiveMatchCount.Should().Be(0);
        anonNeed.Description.Should().Be("Kahekesi Tartusse");
        anonNeed.PersonCount.Should().Be(2);
        anonNeed.Price.Should().Be(12.50m);
        anonNeed.LuggageSize.Should().Be("Medium");
        anonNeed.FlexiblePickup.Should().BeTrue();
        anonNeed.StartLocation!.City.Should().Be("Tallinn");
        anonNeed.StartLocation.Description.Should().Be("Near hotel");
        anonNeed.StartLocation.Address.Should().BeNull();
        anonNeed.DestinationLocation!.City.Should().Be("Tartu");
        anonNeed.DestinationLocation.Address.Should().BeNull();
        anonNeed.Poster.Should().NotBeNull();
        anonNeed.Poster!.FirstName.Should().Be("Kati");
        anonNeed.Poster.LastName.Should().BeNull();
        anonNeed.Poster.Email.Should().BeNull();
        anonNeed.Poster.PhoneNumber.Should().BeNull();
        anonNeed.Poster.ContactUnlocked.Should().BeFalse();

        var anonOfferResp = await anonClient.GetAsync($"api/v1/TransportOffers/{offer!.Id}");
        anonOfferResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var anonOffer = await anonOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        anonOffer!.IsOwner.Should().BeFalse();
        anonOffer.ContactUnlocked.Should().BeFalse();
        anonOffer.ActiveMatchCount.Should().Be(0);
        anonOffer.AvailableSeatCount.Should().Be(3);
        anonOffer.RemainingSeatCount.Should().Be(3);
        anonOffer.Price.Should().Be(10m);
        anonOffer.Description.Should().Be("Mugav sõit");
        anonOffer.StartLocation!.City.Should().Be("Tallinn");
        anonOffer.StartLocation.Description.Should().Be("Main entrance");
        anonOffer.StartLocation.Address.Should().BeNull();
        anonOffer.DestinationLocation!.City.Should().Be("Pärnu");
        anonOffer.DestinationLocation.Address.Should().BeNull();
        anonOffer.Vehicle.Should().NotBeNull();
        anonOffer.Vehicle!.Make.Should().Be("Skoda");
        anonOffer.Vehicle.Model.Should().Be("Octavia");
        anonOffer.Vehicle.Number.Should().BeNull();
        anonOffer.Poster.Should().NotBeNull();
        anonOffer.Poster!.FirstName.Should().Be("Kati");
        anonOffer.Poster.LastName.Should().BeNull();
        anonOffer.Poster.Email.Should().BeNull();
        anonOffer.Poster.PhoneNumber.Should().BeNull();
        anonOffer.Poster.ContactUnlocked.Should().BeFalse();
    }

    [Fact]
    public async Task TransportNeedDetail_ReturnsPosterContactAndIsOwnerFlag()
    {
        using var ownerClient = CreateClient();
        using var viewerClient = CreateClient();

        var ownerEmail = $"need-owner-{Guid.NewGuid():N}@rideshare.ee";
        var viewerEmail = $"need-viewer-{Guid.NewGuid():N}@rideshare.ee";

        var ownerToken = await RegisterAsync(ownerClient, ownerEmail, "+372 5111 2222", "Kati", "Kask");
        var viewerToken = await RegisterAsync(viewerClient, viewerEmail, "+372 5333 4444", "Mati", "Mets");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

        var createResp = await ownerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 12.50m,
            IsAd = true,
            Description = "Kahekesi Tartusse",
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var ownerDetail = await (await ownerClient.GetAsync($"api/v1/TransportNeeds/{created!.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        ownerDetail!.IsOwner.Should().BeTrue();
        ownerDetail.ContactUnlocked.Should().BeTrue();
        ownerDetail.Poster.Should().NotBeNull();
        ownerDetail.Poster!.FirstName.Should().Be("Kati");
        ownerDetail.Poster.LastName.Should().Be("Kask");
        ownerDetail.Poster.Email.Should().Be(ownerEmail);
        ownerDetail.Poster.PhoneNumber.Should().Be("+372 5111 2222");
        ownerDetail.Poster.ContactUnlocked.Should().BeTrue();
        ownerDetail.StartLocation!.Address.Should().Be("Viru 1");
        ownerDetail.DestinationLocation!.Address.Should().Be("Raekoja 1");

        var viewerDetail = await (await viewerClient.GetAsync($"api/v1/TransportNeeds/{created.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        viewerDetail!.IsOwner.Should().BeFalse();
        viewerDetail.ContactUnlocked.Should().BeFalse();
        viewerDetail.Poster.Should().NotBeNull();
        viewerDetail.Poster!.FirstName.Should().Be("Kati");
        viewerDetail.Poster.LastName.Should().Be("Kask");
        viewerDetail.Poster.ContactUnlocked.Should().BeFalse();
        viewerDetail.Poster.Email.Should().BeNull();
        viewerDetail.Poster.PhoneNumber.Should().BeNull();
        viewerDetail.StartLocation!.City.Should().Be("Tallinn");
        viewerDetail.StartLocation.Address.Should().BeNull();
        viewerDetail.DestinationLocation!.City.Should().Be("Tartu");
        viewerDetail.DestinationLocation.Address.Should().BeNull();
    }

    [Fact]
    public async Task TransportOffer_DetailAndOwnerUpdate_EnforcesOwnershipAndPersistsChanges()
    {
        using var ownerClient = CreateClient();
        using var otherClient = CreateClient();

        var ownerEmail = $"offer-owner-{Guid.NewGuid():N}@rideshare.ee";
        var otherEmail = $"offer-other-{Guid.NewGuid():N}@rideshare.ee";

        var ownerToken = await RegisterAsync(ownerClient, ownerEmail, "+372 5888 9999", "Jaan", "Tamm");
        var otherToken = await RegisterAsync(otherClient, otherEmail, "+372 5000 1111", "Peeter", "Paju");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var createResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = "Mugav sõit",
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var fetched = await (await ownerClient.GetAsync($"api/v1/TransportOffers/{created!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        fetched!.IsOwner.Should().BeTrue();
        fetched.Poster!.PhoneNumber.Should().Be("+372 5888 9999");

        // Non-owner cannot update
        fetched.Price = 99m;
        var forbiddenPut = await otherClient.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", fetched);
        forbiddenPut.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // ID mismatch returns 400
        var mismatchPut = await ownerClient.PutAsJsonAsync($"api/v1/TransportOffers/{Guid.NewGuid()}", fetched);
        mismatchPut.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Owner update succeeds and preserves CreatedAt (and ignores forged foreign child IDs)
        var originalCreatedAt = fetched.CreatedAt;
        var otherOfferResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "999ZZZ" },
            AvailableSeatCount = 4,
            Price = 25m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        otherOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherOffer = await otherOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        fetched.AvailableSeatCount = 2;
        fetched.Price = 14m;
        fetched.Description = "Uuendatud kirjeldus";
        fetched.StartLocation!.Id = otherOffer!.StartLocation!.Id;
        fetched.Vehicle!.Id = otherOffer.Vehicle!.Id;
        fetched.Vehicle.Number = "123ABC";

        var ownerPut = await ownerClient.PutAsJsonAsync($"api/v1/TransportOffers/{created.Id}", fetched);
        ownerPut.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterUpdate = await (await ownerClient.GetAsync($"api/v1/TransportOffers/{created.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        afterUpdate!.AvailableSeatCount.Should().Be(2);
        afterUpdate.Price.Should().Be(14m);
        afterUpdate.Description.Should().Be("Uuendatud kirjeldus");
        afterUpdate.CreatedAt.Should().BeCloseTo(originalCreatedAt, TimeSpan.FromSeconds(1));

        // Other user's location and vehicle must remain untouched
        var otherAfter = await (await otherClient.GetAsync($"api/v1/TransportOffers/{otherOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        otherAfter!.StartLocation!.City.Should().Be("Narva");
        otherAfter.Vehicle!.Number.Should().Be("999ZZZ");
    }

    [Fact]
    public async Task RidePreferences_CreateReadUpdate_WorksAndRemainsBackwardCompatible()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"prefs-{Guid.NewGuid():N}@rideshare.ee", "+372 5111 0000", "Piret", "Puu");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Offer created without preferences has null preference fields (backward compatibility)
        var legacyOfferResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        legacyOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var legacyOffer = await legacyOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        legacyOffer!.LuggageSize.Should().BeNull();
        legacyOffer.PetsAllowed.Should().BeNull();
        legacyOffer.SmokingAllowed.Should().BeNull();
        legacyOffer.FlexiblePickup.Should().BeNull();

        // Update offer to add preferences
        legacyOffer.LuggageSize = "Large";
        legacyOffer.PetsAllowed = false;
        legacyOffer.SmokingAllowed = false;
        legacyOffer.FlexiblePickup = true;
        var updateOfferResp = await client.PutAsJsonAsync($"api/v1/TransportOffers/{legacyOffer.Id}", legacyOffer);
        updateOfferResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedOffer = await (await client.GetAsync($"api/v1/TransportOffers/{legacyOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        updatedOffer!.LuggageSize.Should().Be("Large");
        updatedOffer.PetsAllowed.Should().BeFalse();
        updatedOffer.SmokingAllowed.Should().BeFalse();
        updatedOffer.FlexiblePickup.Should().BeTrue();

        // Need created with preferences returns them on detail and can be updated
        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4),
            LuggageSize = "Small",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = false
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        createdNeed!.LuggageSize.Should().Be("Small");
        createdNeed.PetsAllowed.Should().BeTrue();
        createdNeed.SmokingAllowed.Should().BeFalse();
        createdNeed.FlexiblePickup.Should().BeFalse();

        createdNeed.LuggageSize = "Medium";
        createdNeed.FlexiblePickup = true;
        var updateNeedResp = await client.PutAsJsonAsync($"api/v1/TransportNeeds/{createdNeed.Id}", createdNeed);
        updateNeedResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedNeed = await (await client.GetAsync($"api/v1/TransportNeeds/{createdNeed.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        updatedNeed!.LuggageSize.Should().Be("Medium");
        updatedNeed.PetsAllowed.Should().BeTrue();
        updatedNeed.SmokingAllowed.Should().BeFalse();
        updatedNeed.FlexiblePickup.Should().BeTrue();
    }

    [Fact]
    public async Task PutEndpoints_AllowOmittingBodyId_AndIgnoreServerOwnedReadOnlyFields()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"put-clean-{Guid.NewGuid():N}@rideshare.ee", "+372 5111 2223", "Kati", "Kask");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var vehicleResp = await client.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Toyota",
            Model = "Corolla",
            Number = "123XYZ"
        });
        vehicleResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var vehicle = await vehicleResp.Content.ReadFromJsonAsync<VehicleModel>();

        // PUT Vehicle without body Id and with forged userId succeeds and keeps original userId
        var putVehicleResp = await client.PutAsJsonAsync($"api/v1/Vehicles/{vehicle!.Id}", new
        {
            userId = Guid.NewGuid(),
            make = "Toyota",
            model = "Camry",
            number = "123XYZ"
        });
        putVehicleResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedVehicle = await (await client.GetAsync($"api/v1/Vehicles/{vehicle.Id}"))
            .Content.ReadFromJsonAsync<VehicleModel>();
        updatedVehicle!.Model.Should().Be("Camry");
        updatedVehicle.UserId.Should().Be(vehicle.UserId);

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // PUT TransportNeed without body Id and with forged server-owned fields ignores them
        var putNeedResp = await client.PutAsJsonAsync($"api/v1/TransportNeeds/{need!.Id}", new
        {
            userId = Guid.NewGuid(),
            scheduleId = Guid.NewGuid(),
            createdAt = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            isOwner = false,
            startLocationId = need.StartLocationId,
            destinationLocationId = need.DestinationLocationId,
            personCount = 2,
            price = 15m,
            startAt = DateTime.UtcNow.AddDays(4)
        });
        putNeedResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedNeed = await (await client.GetAsync($"api/v1/TransportNeeds/{need.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        updatedNeed!.PersonCount.Should().Be(2);
        updatedNeed.UserId.Should().Be(need.UserId);
        updatedNeed.ScheduleId.Should().BeNull();
        updatedNeed.CreatedAt.Should().BeCloseTo(need.CreatedAt, TimeSpan.FromSeconds(1));
        updatedNeed.IsOwner.Should().BeTrue();
    }

    [Fact]
    public async Task PutLocation_AllowsOmittedOrNullBodyId_AndRejectsMismatchedBodyId()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"put-loc-{Guid.NewGuid():N}@rideshare.ee", "+372 5111 2224", "Mati", "Maasikas");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var createResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<LocationModel>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBe(Guid.Empty);

        // 1. Omitted id succeeds with 204 No Content
        var putOmittedResp = await client.PutAsJsonAsync($"api/v1/Locations/{created.Id}", new
        {
            country = "Estonia",
            city = "Tartu",
            address = "Riia 10"
        });
        putOmittedResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterOmitted = await (await client.GetAsync($"api/v1/Locations/{created.Id}"))
            .Content.ReadFromJsonAsync<LocationModel>();
        afterOmitted!.City.Should().Be("Tartu");
        afterOmitted.Address.Should().Be("Riia 10");

        // 2. Explicit id: null succeeds with 204 No Content
        var putNullResp = await client.PutAsJsonAsync($"api/v1/Locations/{created.Id}", new CreateUpdateLocationModel
        {
            Id = null,
            Country = "Estonia",
            City = "Pärnu",
            Address = "Rüütli 5"
        });
        putNullResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterNull = await (await client.GetAsync($"api/v1/Locations/{created.Id}"))
            .Content.ReadFromJsonAsync<LocationModel>();
        afterNull!.City.Should().Be("Pärnu");
        afterNull.Address.Should().Be("Rüütli 5");

        // 3. Mismatched non-null id returns 400 ValidationProblemDetails with route_body_id_mismatch
        var putMismatchResp = await client.PutAsJsonAsync($"api/v1/Locations/{created.Id}", new CreateUpdateLocationModel
        {
            Id = Guid.NewGuid(),
            Country = "Estonia",
            City = "Narva",
            Address = "Pushkin 1"
        });
        putMismatchResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problemJson = await putMismatchResp.Content.ReadFromJsonAsync<JsonElement>();
        problemJson.GetProperty("code").GetString().Should().Be(ApiErrorCodes.RouteBodyIdMismatch);
        problemJson.GetProperty("errors").TryGetProperty("id", out _).Should().BeTrue();
    }
}