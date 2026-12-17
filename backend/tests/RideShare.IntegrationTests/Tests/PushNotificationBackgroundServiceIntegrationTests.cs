using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PushNotificationBackgroundServiceIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public PushNotificationBackgroundServiceIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateAndCloneOfferAndNeed_WithSlowAndFailingFcm_ReturnsWithoutBlocking_AndDeliversAndPrunesInBackground()
    {
        var handler = new GatedFcmHandler();
        var serviceAccountJson = CreateTestServiceAccountJson();

        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"pushbg_ads_{Guid.NewGuid():N}");
            builder.UseSetting("PushNotifications:Provider", "Fcm");
            builder.UseSetting("PushNotifications:MaxConcurrency", "4");
            builder.UseSetting("PushNotifications:MaxRetryAttempts", "0");
            builder.UseSetting("PushNotifications:ShutdownDrainTimeout", "00:00:05");
            builder.UseSetting("PushNotifications:Fcm:ProjectId", "rideshare-integration-proj");
            builder.UseSetting("PushNotifications:Fcm:ServiceAccountJson", serviceAccountJson);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<IPushNotificationTransport, FcmPushNotificationSender>()
                    .ConfigurePrimaryHttpMessageHandler(() => handler);
            });
        });

        using var posterClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var staleSubClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var failingSubClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var posterEmail = $"push-poster-{Guid.NewGuid():N}@rideshare.ee";
        var staleSubEmail = $"push-stale-sub-{Guid.NewGuid():N}@rideshare.ee";
        var failingSubEmail = $"push-fail-sub-{Guid.NewGuid():N}@rideshare.ee";

        posterClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterConfirmedAsync(factory, posterClient, posterEmail, "Poster", "Driver"));
        staleSubClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterConfirmedAsync(factory, staleSubClient, staleSubEmail, "Stale", "Sub"));
        failingSubClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterConfirmedAsync(factory, failingSubClient, failingSubEmail, "Fail", "Sub"));

        var tag = Guid.NewGuid().ToString("N")[..6];
        var origin = $"Tallinn-{tag}";
        var destination = $"Tartu-{tag}";

        var staleToken = $"fcm-ad-stale-{tag}";
        var failingToken = $"fcm-ad-fail-{tag}";

        handler.TokenResponses[staleToken] = () => JsonResponse(HttpStatusCode.NotFound, new
        {
            error = new
            {
                code = 404,
                message = "Requested entity was not found.",
                status = "NOT_FOUND",
                details = new[]
                {
                    new
                    {
                        type = "type.googleapis.com/google.firebase.fcm.v1.FcmError",
                        errorCode = "UNREGISTERED"
                    }
                }
            }
        });
        handler.TokenResponses[failingToken] = () => JsonResponse(HttpStatusCode.ServiceUnavailable, new
        {
            error = new
            {
                code = 503,
                message = "Upstream FCM unavailable",
                status = "UNAVAILABLE"
            }
        });

        foreach (var (subClient, token) in new[] { (staleSubClient, staleToken), (failingSubClient, failingToken) })
        {
            (await subClient.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = origin,
                DestinationCity = destination
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            (await subClient.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
            {
                Platform = "Android",
                PushToken = token
            })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Gate all FCM message sends so any inline/request-scoped await would deadlock here.
        handler.HoldFcmSends();

        var departure = DateTime.UtcNow.Date.AddDays(3).AddHours(10);
        var createOfferResp = await posterClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destination, Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "463PSH" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        createOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = (await createOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var cloneOfferResp = await posterClient.PostAsJsonAsync(
            $"api/v1/TransportOffers/{createdOffer.Id}/clone",
            new CloneTransportAdRequest { StartAt = departure.AddDays(1) });
        cloneOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var createNeedResp = await posterClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destination, Address = "Riia 2" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = departure.AddHours(2)
        });
        createNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = (await createNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var cloneNeedResp = await posterClient.PostAsJsonAsync(
            $"api/v1/TransportNeeds/{createdNeed.Id}/clone",
            new CloneTransportAdRequest { StartAt = departure.AddDays(1).AddHours(2) });
        cloneNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Background workers are actively holding at the FCM HTTP gate while all 4 HTTP calls already completed.
        await handler.WaitForFirstFcmAttemptAsync(TimeSpan.FromSeconds(5));
        handler.CompletedTokens.Should().BeEmpty();

        handler.ReleaseFcmSends();

        // 4 ad events * 2 subscribers = 8 background FCM calls, plus stale device soft-delete via IServiceScopeFactory.
        await WaitUntilAsync(async () =>
        {
            if (handler.CompletedTokens.Count < 8)
            {
                return false;
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var staleDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == staleToken);
            return staleDevice.IsDeleted;
        }, TimeSpan.FromSeconds(5));

        handler.CompletedTokens.Count(t => t == staleToken).Should().BeGreaterOrEqualTo(1);
        handler.CompletedTokens.Count(t => t == failingToken).Should().Be(4);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var staleDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == staleToken);
            staleDevice.IsDeleted.Should().BeTrue();
            staleDevice.DeletedAt.Should().NotBeNull();

            var failingDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == failingToken);
            failingDevice.IsDeleted.Should().BeFalse();
        }
    }

    [Fact]
    public async Task HostShutdown_DrainsBufferedPushNotificationsAndPrunesStaleTokens()
    {
        var handler = new GatedFcmHandler();
        var serviceAccountJson = CreateTestServiceAccountJson();

        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"pushbg_drain_{Guid.NewGuid():N}");
            builder.UseSetting("PushNotifications:Provider", "Fcm");
            builder.UseSetting("PushNotifications:MaxConcurrency", "1");
            builder.UseSetting("PushNotifications:ShutdownDrainTimeout", "00:00:05");
            builder.UseSetting("PushNotifications:Fcm:ProjectId", "rideshare-integration-proj");
            builder.UseSetting("PushNotifications:Fcm:ServiceAccountJson", serviceAccountJson);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<IPushNotificationTransport, FcmPushNotificationSender>()
                    .ConfigurePrimaryHttpMessageHandler(() => handler);
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"push-drain-{Guid.NewGuid():N}@rideshare.ee";
        var token = await RegisterConfirmedAsync(factory, client, email, "Drain", "User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var inFlightToken = $"fcm-inflight-{Guid.NewGuid():N}";
        var bufferedStaleToken = $"fcm-buffered-stale-{Guid.NewGuid():N}";
        var bufferedActiveToken = $"fcm-buffered-active-{Guid.NewGuid():N}";

        handler.TokenResponses[bufferedStaleToken] = () => JsonResponse(HttpStatusCode.NotFound, new
        {
            error = new
            {
                code = 404,
                message = "Requested entity was not found.",
                status = "NOT_FOUND",
                details = new[]
                {
                    new
                    {
                        type = "type.googleapis.com/google.firebase.fcm.v1.FcmError",
                        errorCode = "UNREGISTERED"
                    }
                }
            }
        });

        foreach (var pushToken in new[] { inFlightToken, bufferedStaleToken, bufferedActiveToken })
        {
            (await client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
            {
                Platform = "Android",
                PushToken = pushToken
            })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        handler.HoldFcmSends();

        var pushSender = factory.Services.GetRequiredService<IPushNotificationSender>();
        await pushSender.SendAsync(new PushNotificationMessage(Guid.NewGuid(), "Android", inFlightToken, "1", "Body", NotificationType: nameof(ENotificationType.AlertMatched)));
        await handler.WaitForFirstFcmAttemptAsync(TimeSpan.FromSeconds(5));

        await pushSender.SendAsync(new PushNotificationMessage(Guid.NewGuid(), "Android", bufferedStaleToken, "2", "Body", NotificationType: nameof(ENotificationType.AlertMatched)));
        await pushSender.SendAsync(new PushNotificationMessage(Guid.NewGuid(), "Android", bufferedActiveToken, "3", "Body", NotificationType: nameof(ENotificationType.AlertMatched)));

        var host = factory.Services.GetRequiredService<IHost>();
        var bgService = factory.Services.GetServices<IHostedService>()
            .OfType<PushNotificationBackgroundService>()
            .Single();

        var stopTask = bgService.StopAsync(CancellationToken.None);
        handler.ReleaseFcmSends();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));

        handler.CompletedTokens.Should().Equal(inFlightToken, bufferedStaleToken, bufferedActiveToken);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == bufferedStaleToken)).IsDeleted.Should().BeTrue();
            (await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == bufferedActiveToken)).IsDeleted.Should().BeFalse();
        }

        await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task<string> RegisterConfirmedAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = "+37255500463"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Timed out waiting for background FCM push notifications.");
    }

    private static string CreateTestServiceAccountJson()
    {
        using var rsa = RSA.Create(2048);
        return JsonSerializer.Serialize(new
        {
            type = "service_account",
            project_id = "rideshare-integration-proj",
            private_key_id = "integration-key-1",
            private_key = rsa.ExportPkcs8PrivateKeyPem(),
            client_email = "fcm@rideshare-integration-proj.iam.gserviceaccount.com",
            token_uri = FcmPushOptions.DefaultTokenEndpoint
        });
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object payload) =>
        new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private sealed class GatedFcmHandler : HttpMessageHandler
    {
        private readonly object _gateLock = new();
        private TaskCompletionSource? _gate;
        private readonly TaskCompletionSource _firstAttemptEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentDictionary<string, Func<HttpResponseMessage>> TokenResponses { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<string> CompletedTokens { get; } = new();

        public void HoldFcmSends()
        {
            lock (_gateLock)
            {
                _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        public void ReleaseFcmSends()
        {
            TaskCompletionSource? gate;
            lock (_gateLock)
            {
                gate = _gate;
                _gate = null;
            }

            gate?.TrySetResult();
        }

        public Task WaitForFirstFcmAttemptAsync(TimeSpan timeout) =>
            _firstAttemptEntered.Task.WaitAsync(timeout);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "integration-oauth-token",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }

            _firstAttemptEntered.TrySetResult();

            Task? gateTask;
            lock (_gateLock)
            {
                gateTask = _gate?.Task;
            }

            if (gateTask != null)
            {
                await gateTask.WaitAsync(cancellationToken);
            }

            var body = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;

            using var doc = JsonDocument.Parse(body);
            var token = doc.RootElement.GetProperty("message").GetProperty("token").GetString()!;
            CompletedTokens.Enqueue(token);

            if (TokenResponses.TryGetValue(token, out var factory))
            {
                return factory();
            }

            return JsonResponse(HttpStatusCode.OK, new { name = "projects/rideshare-integration-proj/messages/ok" });
        }
    }
}