using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SecurityHardeningTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public SecurityHardeningTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<(HttpClient Client, string Token)> CreateAuthenticatedClientAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Sec",
            Lastname = "Tester"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);
        return (client, jwt.Token);
    }

    [Fact]
    public async Task NonAdCounterRecords_AreNotReadableByOtherUsers_Returns404()
    {
        var (passenger, _) = await CreateAuthenticatedClientAsync($"sec_pass_{Guid.NewGuid():N}@test.com");
        var (driver, _) = await CreateAuthenticatedClientAsync($"sec_drv_{Guid.NewGuid():N}@test.com");
        var (bystander, _) = await CreateAuthenticatedClientAsync($"sec_by_{Guid.NewGuid():N}@test.com");
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;

        // 1. Driver submits offer on passenger's need -> creates private TransportOffer (IsAd = false)
        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var matchOnNeed = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "111SEC" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // Bystander must NOT be able to read the private counter-offer (IDOR/PII leak)
        var bystanderReadCounterOffer = await bystander.GetAsync($"api/v1/TransportOffers/{matchOnNeed!.TransportOfferId}");
        bystanderReadCounterOffer.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Creator of the counter-offer can still read their own record
        var ownerReadCounterOffer = await driver.GetAsync($"api/v1/TransportOffers/{matchOnNeed.TransportOfferId}");
        ownerReadCounterOffer.StatusCode.Should().Be(HttpStatusCode.OK);

        // Public ad remains readable
        var bystanderReadPublicNeed = await bystander.GetAsync($"api/v1/TransportNeeds/{need.Id}");
        bystanderReadPublicNeed.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Passenger requests seat on driver's offer -> creates private TransportNeed (IsAd = false)
        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Polo", Number = "222SEC" },
            AvailableSeatCount = 3,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var matchOnOffer = await (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // Bystander must NOT be able to read the private counter-need (IDOR/PII leak)
        var bystanderReadCounterNeed = await bystander.GetAsync($"api/v1/TransportNeeds/{matchOnOffer!.TransportNeedId}");
        bystanderReadCounterNeed.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Creator of the counter-need can still read their own record
        var ownerReadCounterNeed = await passenger.GetAsync($"api/v1/TransportNeeds/{matchOnOffer.TransportNeedId}");
        ownerReadCounterNeed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeletedUserJwt_IsRejectedWith401_AcrossAllProtectedEndpoints()
    {
        var (client, _) = await CreateAuthenticatedClientAsync($"sec_del_{Guid.NewGuid():N}@test.com");
        using var _c = client;

        // Verify token works before deletion
        (await client.GetAsync("api/v1/Locations")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Soft-delete account
        (await client.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Previously issued JWT must be rejected across ALL [Authorize] endpoints
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("api/v1/Locations")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("api/v1/Vehicles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("api/v1/Transports/schedule")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("api/v1/Notifications")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AuthRateLimiting_BuiltInRateLimiter_Returns429WithRetryAfterAndProblemDetails()
    {
        using var rateLimitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Enabled", "true");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "3");
            builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
        });

        using var client = rateLimitedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var loginPayload = new Login
        {
            Email = "nobody@rideshare.ee",
            Password = "WrongPassword1!"
        };

        for (var i = 0; i < 3; i++)
        {
            var resp = await client.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var rateLimitedResponse = await client.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
        rateLimitedResponse.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rateLimitedResponse.Headers.Contains("Retry-After").Should().BeTrue();
        rateLimitedResponse.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        // Behind a trusted loopback proxy, X-Forwarded-For partitions rate-limit buckets per client IP
        for (var i = 0; i < 3; i++)
        {
            using var proxiedReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Login")
            {
                Content = JsonContent.Create(loginPayload)
            };
            proxiedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
            var proxiedResp = await client.SendAsync(proxiedReq);
            proxiedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var proxiedLimitedReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Login")
        {
            Content = JsonContent.Create(loginPayload)
        };
        proxiedLimitedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.99");
        var proxiedLimitedResp = await client.SendAsync(proxiedLimitedReq);
        proxiedLimitedResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // Arbitrary path prefixes must not match or pollute auth rate limiting
        var fakePathResp = await client.PostAsJsonAsync("arbitrary/prefix/account/login", loginPayload);
        fakePathResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void IdentityExtensions_GetUserId_HandlesMalformedClaimSafely()
    {
        var malformedPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "not-a-valid-guid")
        }));

        malformedPrincipal.GetUserId().Should().BeNull();
    }
}