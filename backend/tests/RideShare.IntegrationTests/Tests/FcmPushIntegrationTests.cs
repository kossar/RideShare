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
using Microsoft.Extensions.Options;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class FcmPushIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public FcmPushIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _baseFactory = factory;
    }

    [Fact]
    public void DefaultConfiguration_RegistersLoggingPushNotificationSender()
    {
        using var scope = _baseFactory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IPushNotificationSender>();
        sender.Should().BeOfType<QueuedPushNotificationSender>();
        var transport = scope.ServiceProvider.GetRequiredService<IPushNotificationTransport>();
        transport.Should().BeOfType<LoggingPushNotificationSender>();
    }

    [Fact]
    public void InvalidFcmConfiguration_FailsStartupValidation()
    {
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PushNotifications:Provider", "Fcm");
            builder.UseSetting("PushNotifications:Fcm:ProjectId", "");
        });

        var act = () => factory.CreateClient();
        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task FcmEndToEnd_DispatchesPayloads_PrunesUnregisteredDevice_AndSurvivesTransientErrors()
    {
        var handler = new RecordingFcmHandler();
        var serviceAccountJson = CreateTestServiceAccountJson();

        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PushNotifications:Provider", "Fcm");
            builder.UseSetting("PushNotifications:MaxRetryAttempts", "0");
            builder.UseSetting("PushNotifications:Fcm:ProjectId", "rideshare-integration-proj");
            builder.UseSetting("PushNotifications:Fcm:ServiceAccountJson", serviceAccountJson);
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<IPushNotificationTransport, FcmPushNotificationSender>()
                    .ConfigurePrimaryHttpMessageHandler(() => handler);
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"fcm-e2e-{Guid.NewGuid():N}@test.ee";
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Fcm",
            LastName = "Tester",
            PhoneNumber = "+37255500999"
        });
        registerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await registerResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var staleToken = $"fcm-stale-{Guid.NewGuid():N}";
        var activeToken = $"fcm-active-{Guid.NewGuid():N}";
        var transientToken = $"fcm-transient-{Guid.NewGuid():N}";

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
        handler.TokenResponses[activeToken] = () => JsonResponse(HttpStatusCode.OK, new { name = "projects/rideshare-integration-proj/messages/1" });
        handler.TokenResponses[transientToken] = () => JsonResponse(HttpStatusCode.ServiceUnavailable, new
        {
            error = new
            {
                code = 503,
                message = "Backend unavailable",
                status = "UNAVAILABLE"
            }
        });

        (await client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = staleToken,
            DeviceName = "Stale Phone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = activeToken,
            DeviceName = "Active iPhone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = transientToken,
            DeviceName = "Transient Phone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var transportId = Guid.NewGuid();
        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();

            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            await notificationService.NotifyAsync(
                userId,
                ENotificationType.MatchAccepted,
                "Ride request accepted",
                "Driver accepted your seat request.",
                linkUrl: $"/transportoffers/{Guid.NewGuid()}",
                relatedTransportId: transportId);
        }

        // Wait for background push dispatch and stale-token pruning to finish
        await WaitUntilAsync(async () =>
        {
            if (handler.FcmPayloads.Count < 3)
            {
                return false;
            }

            using var pollScope = factory.Services.CreateScope();
            var pollDb = pollScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var stale = await pollDb.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == staleToken);
            return stale.IsDeleted;
        }, TimeSpan.FromSeconds(5));

        // OAuth token fetched once and reused across all 3 device deliveries
        handler.OAuthRequestCount.Should().Be(1);
        handler.FcmPayloads.Should().HaveCount(3);
        handler.FcmPayloads.Select(p => p.Token).Should().BeEquivalentTo([staleToken, activeToken, transientToken]);
        handler.FcmPayloads.Should().OnlyContain(p =>
            p.Title == "Ride request accepted"
            && p.Body == "Driver accepted your seat request."
            && p.Type == nameof(ENotificationType.MatchAccepted)
            && p.RelatedTransportId == transportId.ToString("D")
            && !string.IsNullOrEmpty(p.LinkUrl));

        // Stale device is soft-deleted; active & transient devices remain active
        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var staleDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == staleToken);
            staleDevice.IsDeleted.Should().BeTrue();
            staleDevice.DeletedAt.Should().NotBeNull();

            var activeDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == activeToken);
            activeDevice.IsDeleted.Should().BeFalse();

            var transientDevice = await db.UserDevices.AsNoTracking().SingleAsync(d => d.PushToken == transientToken);
            transientDevice.IsDeleted.Should().BeFalse();

            var notificationCount = await db.Notifications.CountAsync(n => n.UserId == userId);
            notificationCount.Should().Be(1);
        }

        var devicesAfter = await client.GetFromJsonAsync<PagedResult<UserDeviceModel>>("api/v1/Devices");
        devicesAfter!.TotalCount.Should().Be(2);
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

        throw new TimeoutException("Timed out waiting for background FCM push dispatch and pruning.");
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

    private sealed record CapturedFcmPayload(
        string Token,
        string Title,
        string Body,
        string? Type,
        string? LinkUrl,
        string? RelatedTransportId);

    private sealed class RecordingFcmHandler : HttpMessageHandler
    {
        private int _oauthRequestCount;
        public int OAuthRequestCount => Volatile.Read(ref _oauthRequestCount);
        public ConcurrentDictionary<string, Func<HttpResponseMessage>> TokenResponses { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<CapturedFcmPayload> FcmPayloads { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                Interlocked.Increment(ref _oauthRequestCount);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "integration-oauth-token",
                    expires_in = 3600,
                    token_type = "Bearer"
                });
            }

            var body = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;

            using var doc = JsonDocument.Parse(body);
            var msg = doc.RootElement.GetProperty("message");
            var token = msg.GetProperty("token").GetString()!;
            var notif = msg.GetProperty("notification");
            var data = msg.GetProperty("data");

            FcmPayloads.Enqueue(new CapturedFcmPayload(
                Token: token,
                Title: notif.GetProperty("title").GetString()!,
                Body: notif.GetProperty("body").GetString()!,
                Type: data.TryGetProperty("type", out var t) ? t.GetString() : null,
                LinkUrl: data.TryGetProperty("linkUrl", out var l) ? l.GetString() : null,
                RelatedTransportId: data.TryGetProperty("relatedTransportId", out var r) ? r.GetString() : null));

            if (TokenResponses.TryGetValue(token, out var factory))
            {
                return factory();
            }

            return JsonResponse(HttpStatusCode.OK, new { name = "projects/rideshare-integration-proj/messages/default" });
        }
    }
}