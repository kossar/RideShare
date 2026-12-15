using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RateLimitingIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public RateLimitingIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> CreateRateLimitedFactory(
        Action<IServiceCollection>? configureServices = null,
        params (string Key, string Value)[] settings)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Enabled", "true");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "100");
            builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");

            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            if (configureServices != null)
            {
                builder.ConfigureServices(configureServices);
            }
        });
    }

    private static async Task<(HttpClient Client, string Email)> CreateAuthenticatedClientAsync(
        WebApplicationFactory<Program> factory,
        string prefix)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Rate",
            LastName = "Tester"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);
        return (client, email);
    }

    private static async Task AssertRateLimitedResponseAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.TryGetValues("Retry-After", out var retryValues).Should().BeTrue();
        var retryValue = retryValues!.Single();
        int.TryParse(retryValue, out var retryAfterSeconds).Should().BeTrue();
        retryAfterSeconds.Should().BeGreaterThan(0);

        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be(StatusCodes.Status429TooManyRequests);
        problem.Title.Should().NotBeNullOrWhiteSpace();
        problem.Instance.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Geocode_ExceedingRateLimit_Returns429WithRetryAfterAndProblemDetails()
    {
        using var factory = CreateRateLimitedFactory(
            services =>
            {
                services.RemoveAll<IGeocodingService>();
                services.AddSingleton<IGeocodingService>(new StubGeocodingService());
            },
            ("RateLimiting:GeocodePermitLimit", "2"),
            ("RateLimiting:GeocodeWindowSeconds", "60"));

        var (userA, _) = await CreateAuthenticatedClientAsync(factory, "geo-rl-a");
        var (userB, _) = await CreateAuthenticatedClientAsync(factory, "geo-rl-b");
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var _a = userA;
        using var _b = userB;

        // Unauthenticated requests succeed up to the IP-partitioned quota
        for (var i = 0; i < 2; i++)
        {
            var okResp = await anon.GetAsync("api/v1/Locations/geocode?q=Tallinn");
            okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Same IP with a Bearer token still shares the IP bucket and is rate-limited
        var limitedResp = await userA.GetAsync("api/v1/Locations/geocode?q=Tallinn");
        await AssertRateLimitedResponseAsync(limitedResp);

        // A different client IP retains its own independent geocode bucket
        using var otherIpReq = new HttpRequestMessage(HttpMethod.Get, "api/v1/Locations/geocode?q=Tallinn");
        otherIpReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.77");
        var otherIpResp = await anon.SendAsync(otherIpReq);
        otherIpResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChatSendMessage_ExceedingRateLimit_Returns429WithRetryAfterAndProblemDetails()
    {
        using var factory = CreateRateLimitedFactory(
            configureServices: null,
            ("RateLimiting:ChatPermitLimit", "2"),
            ("RateLimiting:ChatWindowSeconds", "60"),
            ("RateLimiting:WritePermitLimit", "50"));

        var (passenger, _) = await CreateAuthenticatedClientAsync(factory, "chat-rl-p");
        var (driver, _) = await CreateAuthenticatedClientAsync(factory, "chat-rl-d");
        using var _p = passenger;
        using var _d = driver;

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "123RLT" },
            AvailableSeatCount = 2,
            Price = 12m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        for (var i = 0; i < 2; i++)
        {
            var msgResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest
            {
                Content = $"Hello {i}"
            });
            msgResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var limitedResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest
        {
            Content = "Too fast"
        });
        await AssertRateLimitedResponseAsync(limitedResp);

        // Other participant retains independent chat quota
        var driverMsgResp = await driver.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest
        {
            Content = "Driver reply"
        });
        driverMsgResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateReport_ExceedingRateLimit_Returns429WithRetryAfterAndProblemDetails()
    {
        using var factory = CreateRateLimitedFactory(
            configureServices: null,
            ("RateLimiting:WritePermitLimit", "2"),
            ("RateLimiting:WriteWindowSeconds", "60"));

        var (reporter, _) = await CreateAuthenticatedClientAsync(factory, "rep-rl-u1");
        var (_, targetEmail) = await CreateAuthenticatedClientAsync(factory, "rep-rl-u2");
        using var _r = reporter;

        Guid targetUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var targetUser = await userManager.FindByEmailAsync(targetEmail);
            targetUser.Should().NotBeNull();
            targetUserId = targetUser!.Id;
        }

        for (var i = 0; i < 2; i++)
        {
            var okResp = await reporter.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
            {
                TargetUserId = targetUserId,
                Category = "SpamScam",
                Reason = $"Spam report {i}"
            });
            okResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var limitedResp = await reporter.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetUserId = targetUserId,
            Category = "SpamScam",
            Reason = "Rate limited report"
        });
        await AssertRateLimitedResponseAsync(limitedResp);
    }

    [Fact]
    public async Task AdCreationEndpoints_ExceedingRateLimit_Returns429WithRetryAfterAndProblemDetails()
    {
        using var factory = CreateRateLimitedFactory(
            configureServices: null,
            ("RateLimiting:WritePermitLimit", "2"),
            ("RateLimiting:WriteWindowSeconds", "60"));

        var (client, _) = await CreateAuthenticatedClientAsync(factory, "ad-rl-u1");
        using var _c = client;

        var needPayload = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        };

        for (var i = 0; i < 2; i++)
        {
            var okNeed = await client.PostAsJsonAsync("api/v1/TransportNeeds", needPayload);
            okNeed.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var limitedNeed = await client.PostAsJsonAsync("api/v1/TransportNeeds", needPayload);
        await AssertRateLimitedResponseAsync(limitedNeed);

        var offerPayload = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "999RLT" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        };

        for (var i = 0; i < 2; i++)
        {
            var okOffer = await client.PostAsJsonAsync("api/v1/TransportOffers", offerPayload);
            okOffer.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var limitedOffer = await client.PostAsJsonAsync("api/v1/TransportOffers", offerPayload);
        await AssertRateLimitedResponseAsync(limitedOffer);
    }

    [Fact]
    public async Task AuthEndpoints_WithBearerTokensFromSameIp_ShareIpPartitionAndReturn429()
    {
        using var factory = CreateRateLimitedFactory(
            configureServices: null,
            ("RateLimiting:AuthPermitLimit", "2"),
            ("RateLimiting:AuthWindowSeconds", "60"));

        var (userA, _) = await CreateAuthenticatedClientAsync(factory, "auth-rl-a");
        var (userB, _) = await CreateAuthenticatedClientAsync(factory, "auth-rl-b");
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var _a = userA;
        using var _b = userB;

        var loginPayload = new Login
        {
            Email = "nobody@rideshare.ee",
            Password = "WrongPassword1!"
        };

        // Anonymous request + Bearer-authenticated request from the same IP must share the Login IP bucket
        (await anon.PostAsJsonAsync("api/v1/Account/Login", loginPayload)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await userA.PostAsJsonAsync("api/v1/Account/Login", loginPayload)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        var limitedLogin = await userB.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
        await AssertRateLimitedResponseAsync(limitedLogin);

        // Explicit [AllowAnonymous] auth endpoint must also ignore rotating Bearer tokens for partitioning
        var forgotPayload = new ForgotPasswordRequest { Email = "nobody@rideshare.ee" };
        (await userA.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload)).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await userB.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        var limitedForgot = await anon.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload);
        await AssertRateLimitedResponseAsync(limitedForgot);

        // A different client IP keeps its own independent auth bucket even with the same Bearer token
        using var otherIpReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/ForgotPassword")
        {
            Content = JsonContent.Create(forgotPayload)
        };
        otherIpReq.Headers.Authorization = userA.DefaultRequestHeaders.Authorization;
        otherIpReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
        (await anon.SendAsync(otherIpReq)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class StubGeocodingService : IGeocodingService
    {
        public Task<IReadOnlyList<GeocodeSuggestionModel>> SearchAsync(
            string query,
            int limit = 5,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<GeocodeSuggestionModel> results =
            [
                new GeocodeSuggestionModel
                {
                    DisplayName = "Tallinn, Estonia",
                    Country = "Estonia",
                    City = "Tallinn",
                    Address = "Tallinn",
                    Latitude = 59.437,
                    Longitude = 24.7536
                }
            ];
            return Task.FromResult(results);
        }
    }
}