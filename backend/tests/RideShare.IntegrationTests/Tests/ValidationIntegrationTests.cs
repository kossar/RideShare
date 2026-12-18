using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ValidationIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ValidationIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostLocation_WithOverlongFields_ReturnsValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var resp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "",
            City = "Tallinn",
            Address = "Viru 1",
            Description = new string('x', 600)
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);

        var problem = await resp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, problem.Status);
        Assert.True(problem.Errors.ContainsKey("country"));
        Assert.True(problem.Errors.ContainsKey("description"));
    }

    [Fact]
    public async Task PostTransportNeed_WithNegativePriceAndZeroPersons_ReturnsValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 0,
            Price = -5m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var problem = await resp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(problem.Errors.ContainsKey("personCount"));
        Assert.True(problem.Errors.ContainsKey("price"));
    }

    [Fact]
    public async Task AuthEndpoints_WithOverlongPasswords_ReturnValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var overlongPassword = "P1" + new string('x', 127);

        // Login with >128 character password
        var loginOverlongResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = overlongPassword
        });
        Assert.Equal(HttpStatusCode.BadRequest, loginOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", loginOverlongResp.Content.Headers.ContentType?.MediaType);
        var loginProblem = await loginOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, loginProblem.Status);
        Assert.True(loginProblem.Errors.ContainsKey("password"));

        // Register with >128 character password and confirmation
        var registerOverlongResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = $"overlong-{Guid.NewGuid():N}@test.ee",
            FirstName = "Mari",
            LastName = "Tamm",
            Password = overlongPassword,
            PasswordConfirmation = overlongPassword
        });
        Assert.Equal(HttpStatusCode.BadRequest, registerOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", registerOverlongResp.Content.Headers.ContentType?.MediaType);
        var registerProblem = await registerOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, registerProblem.Status);
        Assert.True(registerProblem.Errors.ContainsKey("password"));
        Assert.True(registerProblem.Errors.ContainsKey("passwordConfirmation"));

        // ChangePassword with >128 character passwords
        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var changeOverlongResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = overlongPassword,
            NewPassword = overlongPassword + "2",
            ConfirmNewPassword = overlongPassword + "2"
        });
        Assert.Equal(HttpStatusCode.BadRequest, changeOverlongResp.StatusCode);
        Assert.Equal("application/problem+json", changeOverlongResp.Content.Headers.ContentType?.MediaType);
        var changeProblem = await changeOverlongResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, changeProblem.Status);
        Assert.True(changeProblem.Errors.ContainsKey("currentPassword"));
        Assert.True(changeProblem.Errors.ContainsKey("newPassword"));
        Assert.True(changeProblem.Errors.ContainsKey("confirmNewPassword"));
    }

    [Fact]
    public async Task WriteEndpoints_WithMissingLocationAddressOrVehicleNumber_ReturnValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var locResp = await client.PostAsJsonAsync("api/v1/Locations", new
        {
            country = "Estonia",
            city = "Tallinn"
        });
        Assert.Equal(HttpStatusCode.BadRequest, locResp.StatusCode);
        var locProblem = await locResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(locProblem.Errors.ContainsKey("Address"));

        var vehResp = await client.PostAsJsonAsync("api/v1/Vehicles", new
        {
            make = "Skoda",
            model = "Octavia"
        });
        Assert.Equal(HttpStatusCode.BadRequest, vehResp.StatusCode);
        var vehProblem = await vehResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(vehProblem.Errors.ContainsKey("Number"));

        var offerResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new
        {
            startLocation = new { country = "Estonia", city = "Tallinn" },
            destinationLocation = new { country = "Estonia", city = "Tartu", address = "Raekoja 1" },
            vehicle = new { make = "Skoda", model = "Octavia" },
            availableSeatCount = 2,
            price = 10m,
            isAd = true,
            startAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, offerResp.StatusCode);
        var offerProblem = await offerResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(offerProblem.Errors.ContainsKey("StartLocation.Address"));
        Assert.True(offerProblem.Errors.ContainsKey("Vehicle.Number"));
    }

    [Fact]
    public async Task RideCreateUpdateAndSearchEndpoints_WithIdenticalLocations_ReturnValidationProblemDetails400()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // Create saved location & vehicle for ID-based and mixed tests
        var savedLocResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1",
            Latitude = 59.4370,
            Longitude = 24.7536
        });
        savedLocResp.EnsureSuccessStatusCode();
        var savedLoc = await savedLocResp.GetResultAsync<LocationModel>();

        var savedDestLocResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Raekoja 1",
            Latitude = 58.3780,
            Longitude = 26.7290
        });
        savedDestLocResp.EnsureSuccessStatusCode();
        var savedDestLoc = await savedDestLocResp.GetResultAsync<LocationModel>();

        var savedVehResp = await client.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "322VAL"
        });
        savedVehResp.EnsureSuccessStatusCode();
        var savedVeh = await savedVehResp.GetResultAsync<VehicleModel>();

        // 1. POST TransportOffer with identical inline locations
        var identicalInlineOfferResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "estonia", City = " tallinn ", Address = "viru 1" },
            VehicleId = savedVeh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, identicalInlineOfferResp.StatusCode);
        Assert.Equal("application/problem+json", identicalInlineOfferResp.Content.Headers.ContentType?.MediaType);
        var offerProblem = await identicalInlineOfferResp.GetResultAsync<ValidationProblemDetails>();
        Assert.Equal(400, offerProblem.Status);

        // 2. POST TransportNeed with identical StartLocationId == DestinationLocationId
        var identicalIdNeedResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = savedLoc.Id,
            DestinationLocationId = savedLoc.Id,
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, identicalIdNeedResp.StatusCode);
        Assert.Equal("application/problem+json", identicalIdNeedResp.Content.Headers.ContentType?.MediaType);

        // 3. POST TransportOffer with StartLocationId matching inline DestinationLocation
        var mixedIdenticalOfferResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = savedLoc.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            VehicleId = savedVeh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, mixedIdenticalOfferResp.StatusCode);
        Assert.Equal("application/problem+json", mixedIdenticalOfferResp.Content.Headers.ContentType?.MediaType);

        // 4. Create valid offer and need, then reject PUT updating destination to match start
        var validOfferResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = savedLoc.Id,
            DestinationLocationId = savedDestLoc.Id,
            VehicleId = savedVeh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        validOfferResp.EnsureSuccessStatusCode();
        var createdOffer = await validOfferResp.GetResultAsync<TransportOfferModel>();

        var badOfferPutResp = await client.PutAsJsonAsync($"api/v1/TransportOffers/{createdOffer.Id}", new UpdateTransportOfferRequest
        {
            Id = createdOffer.Id,
            StartLocationId = savedLoc.Id,
            DestinationLocationId = savedLoc.Id,
            VehicleId = savedVeh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = createdOffer.StartAt
        });
        Assert.Equal(HttpStatusCode.BadRequest, badOfferPutResp.StatusCode);
        Assert.Equal("application/problem+json", badOfferPutResp.Content.Headers.ContentType?.MediaType);

        var validNeedResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = savedLoc.Id,
            DestinationLocationId = savedDestLoc.Id,
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        validNeedResp.EnsureSuccessStatusCode();
        var createdNeed = await validNeedResp.GetResultAsync<TransportNeedModel>();

        var badNeedPutResp = await client.PutAsJsonAsync($"api/v1/TransportNeeds/{createdNeed.Id}", new UpdateTransportNeedRequest
        {
            Id = createdNeed.Id,
            StartLocationId = savedLoc.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 10m,
            StartAt = createdNeed.StartAt
        });
        Assert.Equal(HttpStatusCode.BadRequest, badNeedPutResp.StatusCode);
        Assert.Equal("application/problem+json", badNeedPutResp.Content.Headers.ContentType?.MediaType);

        // 5. GET search endpoints with identical origin & destination city or coordinates
        var badCitySearchResp = await client.GetAsync("api/v1/TransportOffers?originCity=Tallinn&destinationCity=tallinn");
        Assert.Equal(HttpStatusCode.BadRequest, badCitySearchResp.StatusCode);
        Assert.Equal("application/problem+json", badCitySearchResp.Content.Headers.ContentType?.MediaType);

        var badCoordsSearchResp = await client.GetAsync("api/v1/TransportNeeds?originLat=59.437&originLng=24.7536&destLat=59.437&destLng=24.7536");
        Assert.Equal(HttpStatusCode.BadRequest, badCoordsSearchResp.StatusCode);
        Assert.Equal("application/problem+json", badCoordsSearchResp.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task BodyValidationErrors_UseCamelCaseKeysForTopLevelNestedArrayAndObjectLevelRules()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. Register: top-level body fields use camelCase keys
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = "not-an-email",
            FirstName = "",
            LastName = "Tamm",
            Password = "short",
            PasswordConfirmation = "mismatch"
        });
        Assert.Equal(HttpStatusCode.BadRequest, registerResp.StatusCode);
        Assert.Equal("application/problem+json", registerResp.Content.Headers.ContentType?.MediaType);
        var registerProblem = await registerResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(registerProblem.Errors.ContainsKey("email"));
        Assert.True(registerProblem.Errors.ContainsKey("firstName"));
        Assert.True(registerProblem.Errors.ContainsKey("passwordConfirmation"));
        Assert.False(registerProblem.Errors.ContainsKey("Email"));
        Assert.False(registerProblem.Errors.ContainsKey("FirstName"));
        Assert.False(registerProblem.Errors.ContainsKey("PasswordConfirmation"));

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // 2. CreateUpdateTransportOfferModel: nested, array-indexed, and object-level rules
        var offerResp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "", Address = "" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = -1, City = "", EstimatedOffsetMinutes = -5 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "" },
            AvailableSeatCount = 0,
            Price = 10m,
            AcceptedPaymentMethods = [],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.BadRequest, offerResp.StatusCode);
        Assert.Equal("application/problem+json", offerResp.Content.Headers.ContentType?.MediaType);
        var offerProblem = await offerResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(offerProblem.Errors.ContainsKey("availableSeatCount"));
        Assert.True(offerProblem.Errors.ContainsKey("acceptedPaymentMethods"));
        Assert.True(offerProblem.Errors.ContainsKey("startLocation.city"));
        Assert.True(offerProblem.Errors.ContainsKey("startLocation.address"));
        Assert.True(offerProblem.Errors.ContainsKey("stopLocations[0].city"));
        Assert.True(offerProblem.Errors.ContainsKey("stopLocations[0].orderIndex"));
        Assert.True(offerProblem.Errors.ContainsKey("stopLocations[0].estimatedOffsetMinutes"));
        Assert.True(offerProblem.Errors.ContainsKey("vehicle.number"));
        Assert.False(offerProblem.Errors.ContainsKey("AvailableSeatCount"));
        Assert.False(offerProblem.Errors.ContainsKey("StartLocation.City"));
        Assert.False(offerProblem.Errors.ContainsKey("StopLocations[0].City"));
        Assert.False(offerProblem.Errors.ContainsKey("Vehicle.Number"));

        // 3. OfferForNeedRequest: top-level, nested vehicle, and object-level ("") rules
        var needId = Guid.NewGuid();
        var offerForNeedNestedResp = await client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needId}",
            new
            {
                vehicle = new { make = "Skoda", model = "Octavia", number = "" },
                availableSeatCount = 0,
                price = -1m
            });
        Assert.Equal(HttpStatusCode.BadRequest, offerForNeedNestedResp.StatusCode);
        var offerForNeedNestedProblem = await offerForNeedNestedResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(offerForNeedNestedProblem.Errors.ContainsKey("vehicle.number"));
        Assert.True(offerForNeedNestedProblem.Errors.ContainsKey("availableSeatCount"));
        Assert.True(offerForNeedNestedProblem.Errors.ContainsKey("price"));
        Assert.False(offerForNeedNestedProblem.Errors.ContainsKey("Vehicle.Number"));
        Assert.False(offerForNeedNestedProblem.Errors.ContainsKey("AvailableSeatCount"));

        var sameStopId = Guid.NewGuid();
        var offerForNeedObjectRuleResp = await client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needId}",
            new
            {
                existingOfferId = Guid.NewGuid(),
                pickupStopId = sameStopId,
                dropoffStopId = sameStopId
            });
        Assert.Equal(HttpStatusCode.BadRequest, offerForNeedObjectRuleResp.StatusCode);
        var offerForNeedObjectRuleProblem = await offerForNeedObjectRuleResp.GetResultAsync<ValidationProblemDetails>();
        Assert.True(offerForNeedObjectRuleProblem.Errors.ContainsKey(""));
    }
}