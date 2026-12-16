using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.API.Configuration;
using RideShare.API.Middleware;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ProblemDetailsContractTests : IClassFixture<RideShareWebApplicationFactory>
{
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RideShareWebApplicationFactory _factory;

    public ProblemDetailsContractTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task StatusCodePages_ReturnsProblemDetails_ForUnmatchedRoutes_GuidConstraintFailures_405_And415()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await RegisterUserAsync(factory, client, "status-pages");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Unmatched route -> 404 ProblemDetails
        var unmatchedResp = await client.GetAsync("api/v1/does-not-exist");
        await AssertProblemDetailsAsync(unmatchedResp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);

        // Even with browser-style Accept: text/html, API still returns application/problem+json
        using var htmlAcceptReq = new HttpRequestMessage(HttpMethod.Get, "api/v1/does-not-exist");
        htmlAcceptReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        var htmlAcceptResp = await client.SendAsync(htmlAcceptReq);
        await AssertProblemDetailsAsync(htmlAcceptResp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);

        // :guid route constraint failures on standardized CRUD endpoints -> 404 ProblemDetails
        var guidConstrainedPaths = new[]
        {
            "api/v1/Locations/not-a-guid",
            "api/v1/TransportNeeds/not-a-guid",
            "api/v1/TransportOffers/not-a-guid",
            "api/v1/Vehicles/not-a-guid",
            "api/v1/Alerts/not-a-guid"
        };

        foreach (var path in guidConstrainedPaths)
        {
            var getResp = await client.GetAsync(path);
            await AssertProblemDetailsAsync(getResp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);

            var deleteResp = await client.DeleteAsync(path);
            await AssertProblemDetailsAsync(deleteResp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
        }

        // 405 Method Not Allowed -> ProblemDetails
        using var patchReq = new HttpRequestMessage(HttpMethod.Patch, "api/v1/Locations");
        var methodNotAllowedResp = await client.SendAsync(patchReq);
        await AssertProblemDetailsAsync(methodNotAllowedResp, HttpStatusCode.MethodNotAllowed, ApiErrorCodes.MethodNotAllowed);

        // 415 Unsupported Media Type -> ProblemDetails
        using var textContent = new StringContent("plain text payload", Encoding.UTF8, "text/plain");
        var unsupportedMediaResp = await client.PostAsync("api/v1/Account/Login", textContent);
        await AssertProblemDetailsAsync(unsupportedMediaResp, HttpStatusCode.UnsupportedMediaType, ApiErrorCodes.UnsupportedMediaType);
    }

    [Fact]
    public async Task BadRequestResponses_ReturnValidationProblemDetailsWithErrorsAndExtensions()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, email) = await RegisterUserAsync(factory, client, "bad-request-parity");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. FluentValidationActionFilter -> 400 ValidationProblemDetails
        var fluentResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "",
            City = "Tallinn",
            Address = "Viru 1"
        });
        var fluentProblem = await AssertValidationProblemDetailsAsync(fluentResp, ApiErrorCodes.ValidationFailed);
        fluentProblem.Errors.Should().ContainKey("Country");

        // 2. Malformed JSON (ModelStateInvalidFilter / ProblemDetailsFactory) -> 400 ValidationProblemDetails
        using var malformedContent = new StringContent("{bad-json", Encoding.UTF8, "application/json");
        var malformedResp = await client.PostAsync("api/v1/Account/Login", malformedContent);
        var malformedProblem = await AssertValidationProblemDetailsAsync(malformedResp, ApiErrorCodes.ValidationFailed);
        malformedProblem.Errors.Should().NotBeEmpty();

        // 3. Route/body ID mismatch on PUT endpoints -> 400 ValidationProblemDetails
        var routeId = Guid.NewGuid();
        var bodyId = Guid.NewGuid();

        var putLocationResp = await client.PutAsJsonAsync($"api/v1/Locations/{routeId}", new CreateUpdateLocationModel
        {
            Id = bodyId,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        });
        var putLocationProblem = await AssertValidationProblemDetailsAsync(putLocationResp, ApiErrorCodes.RouteBodyIdMismatch);
        putLocationProblem.Errors.Should().ContainKey("id");

        var putVehicleResp = await client.PutAsJsonAsync($"api/v1/Vehicles/{routeId}", new UpdateVehicleRequest
        {
            Id = bodyId,
            Make = "Toyota",
            Model = "Corolla",
            Number = "123ABC"
        });
        var putVehicleProblem = await AssertValidationProblemDetailsAsync(putVehicleResp, ApiErrorCodes.RouteBodyIdMismatch);
        putVehicleProblem.Errors.Should().ContainKey("id");

        var putNeedResp = await client.PutAsJsonAsync($"api/v1/TransportNeeds/{routeId}", new UpdateTransportNeedRequest
        {
            Id = bodyId,
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = Guid.NewGuid(),
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 1,
            Price = 10,
            StartAt = DateTime.UtcNow.AddDays(1)
        });
        var putNeedProblem = await AssertValidationProblemDetailsAsync(putNeedResp, ApiErrorCodes.RouteBodyIdMismatch);
        putNeedProblem.Errors.Should().ContainKey("id");

        var putOfferResp = await client.PutAsJsonAsync($"api/v1/TransportOffers/{routeId}", new UpdateTransportOfferRequest
        {
            Id = bodyId,
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = Guid.NewGuid(),
            VehicleId = Guid.NewGuid(),
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = DateTime.UtcNow.AddDays(1)
        });
        var putOfferProblem = await AssertValidationProblemDetailsAsync(putOfferResp, ApiErrorCodes.RouteBodyIdMismatch);
        putOfferProblem.Errors.Should().ContainKey("id");

        // 4. FluentValidationActionFilter (Alerts) and ServiceOutcome.BadRequest (Transports, Reports, Devices) -> 400 ValidationProblemDetails
        var badAlertResp = await client.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Any"
        });
        var badAlertProblem = await AssertValidationProblemDetailsAsync(badAlertResp, ApiErrorCodes.ValidationFailed);
        badAlertProblem.Errors.Should().NotBeEmpty();

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Start" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "End" },
            PersonCount = 1,
            Price = 10,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        });
        needResp.EnsureSuccessStatusCode();
        var createdNeed = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var selfOfferResp = await client.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{createdNeed!.Id}", new
        {
            vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "456DEF" },
            availableSeatCount = 2,
            price = 10
        });
        var selfOfferProblem = await AssertValidationProblemDetailsAsync(selfOfferResp, ApiErrorCodes.BadRequest);
        selfOfferProblem.Errors.Should().NotBeEmpty();

        var selfReportResp = await client.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetAdType = "Need",
            TargetAdId = createdNeed.Id,
            Category = "Other",
            Reason = "Test self report"
        });
        var selfReportProblem = await AssertValidationProblemDetailsAsync(selfReportResp, ApiErrorCodes.BadRequest);
        selfReportProblem.Errors.Should().NotBeEmpty();

        // DevicesController missing pushToken -> 400 ValidationProblemDetails
        var missingPushTokenResp = await client.DeleteAsync("api/v1/Devices?pushToken=");
        var missingPushTokenProblem = await AssertValidationProblemDetailsAsync(missingPushTokenResp, ApiErrorCodes.ValidationFailed);
        missingPushTokenProblem.Errors.Should().ContainKey("pushToken");

        // 5. ServiceOutcome.BadRequest (duplicate Register + invalid ConfirmEmail) -> 400 ValidationProblemDetails
        var dupRegResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Dup",
            LastName = "User"
        });
        var dupRegProblem = await AssertValidationProblemDetailsAsync(dupRegResp, ApiErrorCodes.BadRequest);
        dupRegProblem.Errors.Should().NotBeEmpty();

        var badConfirmResp = await client.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = email,
            Token = "invalid-token"
        });
        var badConfirmProblem = await AssertValidationProblemDetailsAsync(badConfirmResp, ApiErrorCodes.BadRequest);
        badConfirmProblem.Errors.Should().NotBeEmpty();

        // 6. IdempotencyFilter invalid header -> 400 ValidationProblemDetails
        using var badIdemReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Locations")
        {
            Content = JsonContent.Create(new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1"
            })
        };
        badIdemReq.Headers.Add(IdempotencyHeaders.Key, "   ");
        var badIdemResp = await client.SendAsync(badIdemReq);
        var badIdemProblem = await AssertValidationProblemDetailsAsync(badIdemResp, ApiErrorCodes.InvalidIdempotencyKey);
        badIdemProblem.Errors.Should().ContainKey(IdempotencyHeaders.Key);

        // 7. Account/Refresh invalid Idempotency-Key header -> 400 ValidationProblemDetails
        using var refreshOverlongReq = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Refresh")
        {
            Content = JsonContent.Create(new RefreshTokenRequest { RefreshToken = "dummy-refresh-token" })
        };
        refreshOverlongReq.Headers.Add(IdempotencyHeaders.Key, new string('k', IdempotencyHeaders.MaxKeyLength + 1));
        var refreshOverlongResp = await client.SendAsync(refreshOverlongReq);
        var refreshOverlongProblem = await AssertValidationProblemDetailsAsync(refreshOverlongResp, ApiErrorCodes.InvalidIdempotencyKey);
        refreshOverlongProblem.Errors.Should().ContainKey(IdempotencyHeaders.Key);
    }

    [Fact]
    public async Task Auth_RateLimiter_CorrelationId_AndExceptionHandler_IncludeConsistentMetadata()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("test_database_name", Guid.NewGuid().ToString());
            b.UseSetting("RateLimiting:Enabled", "true");
            b.UseSetting("RateLimiting:AuthPermitLimit", "2");
            b.UseSetting("RateLimiting:AuthWindowSeconds", "60");
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. JwtBearerEvents.OnChallenge (401) + CorrelationId propagation
        using var unauthReq = new HttpRequestMessage(HttpMethod.Get, "api/v1/Devices");
        unauthReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "mobile-corr-123");
        var unauthResp = await client.SendAsync(unauthReq);
        var unauthJson = await AssertProblemDetailsAsync(unauthResp, HttpStatusCode.Unauthorized, ApiErrorCodes.Unauthorized);
        unauthJson.GetProperty("correlationId").GetString().Should().Be("mobile-corr-123");

        // 2. JwtBearerEvents.OnForbidden (403)
        var (token, _) = await RegisterUserAsync(factory, client, "nonadmin");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var forbiddenResp = await client.GetAsync("api/v1/Admin/users");
        await AssertProblemDetailsAsync(forbiddenResp, HttpStatusCode.Forbidden, ApiErrorCodes.Forbidden);

        // 3. Invalid credentials (401) + RateLimiter.OnRejected (429)
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var loginPayload = new Login { Email = "missing@rideshare.ee", Password = "WrongPassword1!" };
        var login1 = await anonClient.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
        await AssertProblemDetailsAsync(login1, HttpStatusCode.Unauthorized, ApiErrorCodes.InvalidCredentials);

        var login2 = await anonClient.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
        await AssertProblemDetailsAsync(login2, HttpStatusCode.Unauthorized, ApiErrorCodes.InvalidCredentials);

        var rateLimited = await anonClient.PostAsJsonAsync("api/v1/Account/Login", loginPayload);
        await AssertProblemDetailsAsync(rateLimited, HttpStatusCode.TooManyRequests, ApiErrorCodes.RateLimitExceeded);

        // 4. UseExceptionHandler (500) without leaking internal details
        using var throwingFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IFaqService>();
                services.AddScoped<IFaqService, ThrowingFaqService>();
            });
        });
        using var throwingClient = throwingFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var errorResp = await throwingClient.GetAsync("api/v1/Faq");
        var errorJson = await AssertProblemDetailsAsync(errorResp, HttpStatusCode.InternalServerError, ApiErrorCodes.InternalError);
        errorJson.GetProperty("title").GetString().Should().Be("An unexpected error occurred.");
        errorJson.ToString().Should().NotContain("Sensitive internal failure");
    }

    [Fact]
    public async Task UseExceptionHandler_MapsBadHttpRequestAndMultipartInvalidData_ToClientProblemDetails()
    {
        Exception exceptionToThrow = new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IFaqService>();
                services.AddScoped<IFaqService>(_ => new ConfigurableThrowingFaqService(() => exceptionToThrow));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var badHttp413 = await client.GetAsync("api/v1/Faq");
        await AssertProblemDetailsAsync(badHttp413, HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.PayloadTooLarge);

        exceptionToThrow = new BadHttpRequestException("Unexpected end of request content.", StatusCodes.Status400BadRequest);
        var badHttp400 = await client.GetAsync("api/v1/Faq");
        await AssertProblemDetailsAsync(badHttp400, HttpStatusCode.BadRequest, ApiErrorCodes.BadRequest);

        exceptionToThrow = new InvalidDataException("Multipart body length limit 10485760 exceeded.")
        {
            Source = "Microsoft.AspNetCore.WebUtilities"
        };
        var multipartLimit413 = await client.GetAsync("api/v1/Faq");
        await AssertProblemDetailsAsync(multipartLimit413, HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.PayloadTooLarge);

        exceptionToThrow = new InvalidDataException("Missing content-type boundary.")
        {
            Source = "Microsoft.AspNetCore.Http"
        };
        var multipartMalformed400 = await client.GetAsync("api/v1/Faq");
        await AssertProblemDetailsAsync(multipartMalformed400, HttpStatusCode.BadRequest, ApiErrorCodes.BadRequest);
    }

    [Fact]
    public async Task MigratedEndpoints_ReturnProblemDetailsNotFound_ForMissingResourceIds()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (token, _) = await RegisterUserAsync(factory, client, "migrated-404");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var missingId = Guid.NewGuid();
        var notFoundGetPaths = new[]
        {
            $"api/v1/Alerts/{missingId}",
            $"api/v1/Locations/{missingId}",
            $"api/v1/Vehicles/{missingId}",
            $"api/v1/TransportNeeds/{missingId}",
            $"api/v1/TransportOffers/{missingId}"
        };

        foreach (var path in notFoundGetPaths)
        {
            var resp = await client.GetAsync(path);
            await AssertProblemDetailsAsync(resp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
        }

        var notFoundDeletePaths = new[]
        {
            $"api/v1/Alerts/{missingId}",
            $"api/v1/Locations/{missingId}",
            $"api/v1/Vehicles/{missingId}",
            $"api/v1/TransportNeeds/{missingId}",
            $"api/v1/TransportOffers/{missingId}",
            $"api/v1/TransportNeeds/schedule/{missingId}",
            $"api/v1/TransportOffers/schedule/{missingId}"
        };

        foreach (var path in notFoundDeletePaths)
        {
            var resp = await client.DeleteAsync(path);
            await AssertProblemDetailsAsync(resp, HttpStatusCode.NotFound, ApiErrorCodes.NotFound);
        }
    }

    private static async Task<(string Token, string Email)> RegisterUserAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string prefix)
    {
        var email = $"{prefix}_{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Test",
            LastName = "User"
        });
        resp.EnsureSuccessStatusCode();
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return (jwt!.Token, email);
    }

    private static async Task<JsonElement> AssertProblemDetailsAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        response.StatusCode.Should().Be(expectedStatus);
        response.Content.Headers.ContentType?.MediaType.Should().Be(ApiProblemDetails.MediaType);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.ValueKind.Should().Be(JsonValueKind.Object);
        json.GetProperty("status").GetInt32().Should().Be((int)expectedStatus);
        json.GetProperty("type").GetString().Should().StartWith("https://");
        json.GetProperty("title").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("instance").GetString().Should().StartWith("/");
        json.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("correlationId").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("code").GetString().Should().Be(expectedCode);

        return json;
    }

    private static async Task<ValidationProblemDetails> AssertValidationProblemDetailsAsync(
        HttpResponseMessage response,
        string expectedCode)
    {
        var json = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest, expectedCode);
        json.TryGetProperty("errors", out var errorsElement).Should().BeTrue("400 responses must include ValidationProblemDetails errors object");
        errorsElement.ValueKind.Should().Be(JsonValueKind.Object);

        var problem = JsonSerializer.Deserialize<ValidationProblemDetails>(json.GetRawText(), CaseInsensitiveJsonOptions);
        problem.Should().NotBeNull();
        problem!.Errors.Should().NotBeNull();
        return problem;
    }

    private sealed class ThrowingFaqService : IFaqService
    {
        public Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Sensitive internal failure");

        public Task<ServiceResult<FaqItemModel>> CreateAsync(CreateUpdateFaqRequest request, Guid adminUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<FaqItemModel>> UpdateAsync(Guid id, CreateUpdateFaqRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ConfigurableThrowingFaqService(Func<Exception> exceptionFactory) : IFaqService
    {
        public Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search = null, CancellationToken cancellationToken = default) =>
            throw exceptionFactory();

        public Task<ServiceResult<FaqItemModel>> CreateAsync(CreateUpdateFaqRequest request, Guid adminUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<FaqItemModel>> UpdateAsync(Guid id, CreateUpdateFaqRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}