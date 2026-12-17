using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class FcmPushNotificationSenderTests
{
    private static string CreateTestServiceAccountJson(
        string clientEmail = "fcm-sender@rideshare-test.iam.gserviceaccount.com",
        string privateKeyId = "test-key-id-1",
        string? tokenUri = null)
    {
        using var rsa = RSA.Create(2048);
        var privateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
        return JsonSerializer.Serialize(new
        {
            type = "service_account",
            project_id = "rideshare-test-project",
            private_key_id = privateKeyId,
            private_key = privateKeyPem,
            client_email = clientEmail,
            token_uri = tokenUri ?? FcmPushOptions.DefaultTokenEndpoint
        });
    }

    private static PushNotificationsOptions CreateValidFcmOptions(
        string projectId = "rideshare-test-project",
        string? serviceAccountJson = null,
        string? credentialsPath = null) => new()
        {
            Provider = PushNotificationsOptions.FcmProvider,
            Fcm = new FcmPushOptions
            {
                ProjectId = projectId,
                ServiceAccountJson = credentialsPath == null ? (serviceAccountJson ?? CreateTestServiceAccountJson()) : null,
                CredentialsPath = credentialsPath
            }
        };

    private static (FcmPushNotificationSender Sender, RecordingScopeFactory ScopeFactory, StubHttpMessageHandler Handler, MutableTimeProvider Clock)
        CreateSender(
            PushNotificationsOptions? options = null,
            Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>>? responder = null)
    {
        var opts = Options.Create(options ?? CreateValidFcmOptions());
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var tokenProvider = new FcmAccessTokenProvider(opts, clock);
        var scopeFactory = new RecordingScopeFactory();
        var handler = new StubHttpMessageHandler(responder ?? DefaultSuccessResponder);
        var httpClient = new HttpClient(handler);
        var sender = new FcmPushNotificationSender(
            httpClient,
            opts,
            tokenProvider,
            scopeFactory,
            NullLogger<FcmPushNotificationSender>.Instance,
            clock);
        return (sender, scopeFactory, handler, clock);
    }

    private static Task<HttpResponseMessage> DefaultSuccessResponder(
        HttpRequestMessage request,
        int callIndex,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
        {
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
            {
                access_token = "oauth-access-token-1",
                expires_in = 3600,
                token_type = "Bearer"
            }));
        }

        return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
        {
            name = "projects/rideshare-test-project/messages/0:123456"
        }));
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body) =>
        new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task SendAsync_AndroidPayload_IncludesNotificationDataAndAndroidConfig()
    {
        var transportId = Guid.Parse("3f9a1b2c-1111-2222-3333-444455556666");
        var (sender, _, handler, _) = CreateSender();

        await sender.SendAsync(new PushNotificationMessage(
            UserId: Guid.NewGuid(),
            Platform: "Android",
            PushToken: "  fcm-android-token-123  ",
            Title: "Ride request accepted",
            Body: "Driver accepted your seat request.",
            LinkUrl: "/transportoffers/22222222-2222-2222-2222-222222222222",
            RelatedTransportId: transportId,
            NotificationType: "MatchAccepted"));

        handler.Requests.Should().HaveCount(2);

        var oauthRequest = handler.Requests[0];
        oauthRequest.Method.Should().Be(HttpMethod.Post);
        oauthRequest.Uri.Should().Be(FcmPushOptions.DefaultTokenEndpoint);
        oauthRequest.Body.Should().Contain("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Ajwt-bearer");
        oauthRequest.Body.Should().Contain("assertion=");

        var fcmRequest = handler.Requests[1];
        fcmRequest.Method.Should().Be(HttpMethod.Post);
        fcmRequest.Uri.Should().Be("https://fcm.googleapis.com/v1/projects/rideshare-test-project/messages:send");
        fcmRequest.AuthorizationScheme.Should().Be("Bearer");
        fcmRequest.AuthorizationParameter.Should().Be("oauth-access-token-1");

        using var doc = JsonDocument.Parse(fcmRequest.Body);
        var msg = doc.RootElement.GetProperty("message");
        msg.GetProperty("token").GetString().Should().Be("fcm-android-token-123");
        msg.GetProperty("notification").GetProperty("title").GetString().Should().Be("Ride request accepted");
        msg.GetProperty("notification").GetProperty("body").GetString().Should().Be("Driver accepted your seat request.");
        var data = msg.GetProperty("data");
        data.GetProperty("type").GetString().Should().Be("MatchAccepted");
        data.GetProperty("linkUrl").GetString().Should().Be("/transportoffers/22222222-2222-2222-2222-222222222222");
        data.GetProperty("relatedTransportId").GetString().Should().Be(transportId.ToString("D"));
        msg.GetProperty("android").GetProperty("priority").GetString().Should().Be("HIGH");
        msg.GetProperty("android").GetProperty("notification").GetProperty("channel_id").GetString().Should().Be("rideshare_notifications");
        msg.TryGetProperty("apns", out _).Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_IosPayload_IncludesApnsConfigAndOmitsNullDataFields()
    {
        var (sender, _, handler, _) = CreateSender();

        await sender.SendAsync(new PushNotificationMessage(
            UserId: Guid.NewGuid(),
            Platform: "iOS",
            PushToken: "apns-via-fcm-token",
            Title: "New alert match",
            Body: "A ride matches your saved alert.",
            LinkUrl: null,
            RelatedTransportId: null,
            NotificationType: "AlertMatched"));

        handler.Requests.Should().HaveCount(2);
        using var doc = JsonDocument.Parse(handler.Requests[1].Body);
        var msg = doc.RootElement.GetProperty("message");
        msg.GetProperty("token").GetString().Should().Be("apns-via-fcm-token");
        var data = msg.GetProperty("data");
        data.GetProperty("type").GetString().Should().Be("AlertMatched");
        data.TryGetProperty("linkUrl", out _).Should().BeFalse();
        data.TryGetProperty("relatedTransportId", out _).Should().BeFalse();
        msg.TryGetProperty("android", out _).Should().BeFalse();
        msg.GetProperty("apns").GetProperty("headers").GetProperty("apns-priority").GetString().Should().Be("10");
        msg.GetProperty("apns").GetProperty("payload").GetProperty("aps").GetProperty("sound").GetString().Should().Be("default");
    }

    [Fact]
    public async Task SendAsync_CachesOAuthTokenUntilRefreshMargin_AndRefreshesOn401()
    {
        var oauthCalls = 0;
        var fcmCalls = 0;

        var (sender, _, _, clock) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                oauthCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = $"token-{oauthCalls}",
                    expires_in = 3600
                }));
            }

            fcmCalls++;
            // Simulate a revoked/expired token on the 4th FCM call even though cache thinks it's valid
            if (fcmCalls == 4 && req.Headers.Authorization?.Parameter == "token-2")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, new
                {
                    error = new { code = 401, status = "UNAUTHENTICATED", message = "Invalid credentials" }
                }));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { name = "ok" }));
        });

        var msg = new PushNotificationMessage(Guid.NewGuid(), "Android", "tok-1", "T", "B", NotificationType: "OfferReceived");

        // Call 1: acquires token-1
        await sender.SendAsync(msg);
        // Call 2 within 10 minutes: reuses cached token-1
        clock.Advance(TimeSpan.FromMinutes(10));
        await sender.SendAsync(msg);
        oauthCalls.Should().Be(1);
        fcmCalls.Should().Be(2);

        // Call 3 after 56 minutes (past 5-minute refresh margin): acquires token-2
        clock.Advance(TimeSpan.FromMinutes(46));
        await sender.SendAsync(msg);
        oauthCalls.Should().Be(2);
        fcmCalls.Should().Be(3);

        // Call 4 gets 401 with token-2 -> force refreshes to token-3 and retries -> succeeds
        await sender.SendAsync(msg);
        oauthCalls.Should().Be(3);
        fcmCalls.Should().Be(5);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "NOT_FOUND", "UNREGISTERED", "Requested entity was not found.")]
    [InlineData(HttpStatusCode.BadRequest, "INVALID_ARGUMENT", "INVALID_ARGUMENT", "The registration token is not a valid FCM registration token")]
    [InlineData(HttpStatusCode.NotFound, "NOT_FOUND", null, "Requested entity was not found.")]
    [InlineData(HttpStatusCode.BadRequest, "INVALID_ARGUMENT", null, "Invalid registration token provided.")]
    public async Task SendAsync_PermanentTokenErrors_PruneStaleUserDeviceWithoutThrowing(
        HttpStatusCode statusCode,
        string fcmStatus,
        string? detailErrorCode,
        string errorMessage)
    {
        var (sender, scopeFactory, _, clock) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }));
            }

            object errorPayload = detailErrorCode != null
                ? new
                {
                    error = new
                    {
                        code = (int)statusCode,
                        message = errorMessage,
                        status = fcmStatus,
                        details = new[]
                        {
                            new
                            {
                                type = "type.googleapis.com/google.firebase.fcm.v1.FcmError",
                                errorCode = detailErrorCode
                            }
                        }
                    }
                }
                : new
                {
                    error = new
                    {
                        code = (int)statusCode,
                        message = errorMessage,
                        status = fcmStatus
                    }
                };

            return Task.FromResult(JsonResponse(statusCode, errorPayload));
        });

        var act = () => sender.SendAsync(new PushNotificationMessage(
            Guid.NewGuid(),
            "Android",
            "stale-device-token",
            "Title",
            "Body",
            NotificationType: "ChatMessageReceived"));

        await act.Should().NotThrowAsync();
        scopeFactory.DeviceRepo.SoftDeletedTokens.Should().ContainSingle(x =>
            x.PushToken == "stale-device-token" && x.DeletedAtUtc == clock.GetUtcNow().UtcDateTime);
        scopeFactory.UnitOfWork.SaveChangesCount.Should().Be(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "QUOTA_EXCEEDED")]
    [InlineData(HttpStatusCode.InternalServerError, "INTERNAL")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "UNAVAILABLE")]
    public async Task SendAsync_TransientHttpErrors_DoNotThrowAndDoNotPruneDevice(
        HttpStatusCode statusCode,
        string fcmStatus)
    {
        var (sender, scopeFactory, _, _) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }));
            }

            return Task.FromResult(JsonResponse(statusCode, new
            {
                error = new
                {
                    code = (int)statusCode,
                    message = "Temporary error",
                    status = fcmStatus
                }
            }));
        });

        var act = () => sender.SendAsync(new PushNotificationMessage(
            Guid.NewGuid(),
            "iOS",
            "healthy-device-token",
            "Title",
            "Body",
            NotificationType: "RideUpdated"));

        await act.Should().NotThrowAsync();
        scopeFactory.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
        scopeFactory.UnitOfWork.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task SendAsync_NetworkExceptionAndOAuthFailure_DoNotThrowAndDoNotPruneDevice()
    {
        var (networkSender, networkScopes, _, _) = CreateSender(responder: (_, _, _) =>
            throw new HttpRequestException("Simulated DNS failure"));

        var msg = new PushNotificationMessage(Guid.NewGuid(), "Android", "tok-1", "T", "B", NotificationType: "OfferReceived");
        await networkSender.Invoking(s => s.SendAsync(msg)).Should().NotThrowAsync();
        networkScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();

        var (oauthFailSender, oauthScopes, _, _) = CreateSender(responder: (req, _, _) =>
            req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));

        await oauthFailSender.Invoking(s => s.SendAsync(msg)).Should().NotThrowAsync();
        oauthScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WhenProjectNotFoundWithoutFcmErrorDetail_DoesNotPruneDevice()
    {
        var (sender, scopeFactory, _, _) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, new
            {
                error = new
                {
                    code = 404,
                    message = "Project rideshare-misconfigured was not found.",
                    status = "NOT_FOUND"
                }
            }));
        });

        await sender.SendAsync(new PushNotificationMessage(
            Guid.NewGuid(),
            "Android",
            "valid-token",
            "T",
            "B",
            NotificationType: "OfferReceived"));

        scopeFactory.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WhenCredentialsPathUsed_LoadsFromFileAndDispatches()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"fcm-test-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(tempFile, CreateTestServiceAccountJson());

        try
        {
            var opts = CreateValidFcmOptions(credentialsPath: tempFile);
            var (sender, _, handler, _) = CreateSender(opts);

            await sender.SendAsync(new PushNotificationMessage(
                Guid.NewGuid(),
                "Android",
                "file-cred-token",
                "Title",
                "Body",
                NotificationType: "OfferReceived"));

            handler.Requests.Should().HaveCount(2);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void PushNotificationsOptionsValidator_ValidatesProviderAndFcmSettings()
    {
        var validator = new PushNotificationsOptionsValidator();

        validator.Validate(null, new PushNotificationsOptions()).Succeeded.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { Provider = "" }).Succeeded.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { Provider = "Logging" }).Succeeded.Should().BeTrue();

        validator.Validate(null, new PushNotificationsOptions { Provider = "Invalid" }).Failed.Should().BeTrue();

        var missingProjectId = CreateValidFcmOptions(projectId: "  ");
        validator.Validate(null, missingProjectId).Failed.Should().BeTrue();

        var missingCreds = new PushNotificationsOptions
        {
            Provider = "Fcm",
            Fcm = new FcmPushOptions { ProjectId = "proj-1" }
        };
        validator.Validate(null, missingCreds).Failed.Should().BeTrue();

        var badJson = CreateValidFcmOptions(serviceAccountJson: "{not-json");
        validator.Validate(null, badJson).Failed.Should().BeTrue();

        var badPem = CreateValidFcmOptions(serviceAccountJson: JsonSerializer.Serialize(new
        {
            type = "service_account",
            client_email = "test@test.iam.gserviceaccount.com",
            private_key = "not-a-valid-pem"
        }));
        validator.Validate(null, badPem).Failed.Should().BeTrue();

        validator.Validate(null, CreateValidFcmOptions()).Succeeded.Should().BeTrue();

        validator.Validate(null, new PushNotificationsOptions { MaxQueueCapacity = 0 }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { MaxConcurrency = 0 }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { MaxRetryAttempts = -1 }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { MaxRetryAttempts = 0 }).Succeeded.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { InitialRetryDelay = TimeSpan.FromMilliseconds(-1) }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { MaxRetryDelay = TimeSpan.FromMilliseconds(-1) }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions
        {
            InitialRetryDelay = TimeSpan.FromSeconds(5),
            MaxRetryDelay = TimeSpan.FromSeconds(2)
        }).Failed.Should().BeTrue();
        validator.Validate(null, new PushNotificationsOptions { ShutdownDrainTimeout = TimeSpan.Zero }).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, "DEADLINE_EXCEEDED")]
    [InlineData(HttpStatusCode.TooManyRequests, "QUOTA_EXCEEDED")]
    [InlineData(HttpStatusCode.InternalServerError, "INTERNAL")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "UNAVAILABLE")]
    public async Task SendWithResultAsync_TransientHttpErrors_ReturnTransientFailureWithoutPruning(
        HttpStatusCode statusCode,
        string fcmStatus)
    {
        var (sender, scopeFactory, _, _) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }));
            }

            return Task.FromResult(JsonResponse(statusCode, new
            {
                error = new
                {
                    code = (int)statusCode,
                    message = "Temporary error",
                    status = fcmStatus
                }
            }));
        });

        var result = await sender.SendWithResultAsync(new PushNotificationMessage(
            Guid.NewGuid(),
            "iOS",
            "healthy-device-token",
            "Title",
            "Body",
            NotificationType: "RideUpdated"));

        result.Outcome.Should().Be(PushDeliveryOutcome.TransientFailure);
        scopeFactory.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
        scopeFactory.UnitOfWork.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task SendWithResultAsync_NetworkTimeoutAndTransientOAuthErrors_ReturnTransientFailureWithoutPruning()
    {
        var msg = new PushNotificationMessage(Guid.NewGuid(), "Android", "tok-1", "T", "B", NotificationType: "OfferReceived");

        var (networkSender, networkScopes, _, _) = CreateSender(responder: (_, _, _) =>
            throw new HttpRequestException("Simulated DNS failure"));
        var networkResult = await networkSender.SendWithResultAsync(msg);
        networkResult.Outcome.Should().Be(PushDeliveryOutcome.TransientFailure);
        networkScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();

        var (timeoutSender, timeoutScopes, _, _) = CreateSender(responder: (_, _, _) =>
            throw new TaskCanceledException("Simulated HttpClient timeout", new TimeoutException()));
        var timeoutResult = await timeoutSender.SendWithResultAsync(msg);
        timeoutResult.Outcome.Should().Be(PushDeliveryOutcome.TransientFailure);
        timeoutScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();

        var (oauthTransientSender, oauthTransientScopes, _, _) = CreateSender(responder: (req, _, _) =>
            req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var oauthTransientResult = await oauthTransientSender.SendWithResultAsync(msg);
        oauthTransientResult.Outcome.Should().Be(PushDeliveryOutcome.TransientFailure);
        oauthTransientScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task SendWithResultAsync_PermanentFailures_ReturnPermanentFailureAndOnlyPruneInvalidTokens()
    {
        var msg = new PushNotificationMessage(Guid.NewGuid(), "Android", "stale-tok", "T", "B", NotificationType: "OfferReceived");

        var (unregisteredSender, unregisteredScopes, _, _) = CreateSender(responder: (req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.NotFound, new
            {
                error = new
                {
                    code = 404,
                    message = "Requested entity was not found.",
                    status = "NOT_FOUND",
                    details = new[]
                    {
                        new { type = "type.googleapis.com/google.firebase.fcm.v1.FcmError", errorCode = "UNREGISTERED" }
                    }
                }
            }));
        });
        var unregisteredResult = await unregisteredSender.SendWithResultAsync(msg);
        unregisteredResult.Outcome.Should().Be(PushDeliveryOutcome.PermanentFailure);
        unregisteredScopes.DeviceRepo.SoftDeletedTokens.Should().ContainSingle();

        var (oauthPermanentSender, oauthPermanentScopes, _, _) = CreateSender(responder: (req, _, _) =>
            req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest))
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var oauthPermanentResult = await oauthPermanentSender.SendWithResultAsync(msg);
        oauthPermanentResult.Outcome.Should().Be(PushDeliveryOutcome.PermanentFailure);
        oauthPermanentScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();

        var (forbiddenSender, forbiddenScopes, _, _) = CreateSender(responder: (req, _, _) =>
            req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint
                ? Task.FromResult(JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 }))
                : Task.FromResult(JsonResponse(HttpStatusCode.Forbidden, new
                {
                    error = new { code = 403, message = "SenderId mismatch", status = "PERMISSION_DENIED" }
                })));
        var forbiddenResult = await forbiddenSender.SendWithResultAsync(msg);
        forbiddenResult.Outcome.Should().Be(PushDeliveryOutcome.PermanentFailure);
        forbiddenScopes.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public void AddInfrastructure_FallsBackToLoggingSenderByDefault_AndWiresFcmWhenConfigured()
    {
        var defaultConfig = new ConfigurationBuilder().Build();
        var defaultServices = new ServiceCollection();
        defaultServices.AddLogging();
        defaultServices.AddInfrastructure(defaultConfig);
        using var defaultProvider = defaultServices.BuildServiceProvider();

        defaultProvider.GetRequiredService<IPushNotificationSender>().Should().BeOfType<QueuedPushNotificationSender>();
        defaultProvider.GetRequiredService<IPushNotificationTransport>().Should().BeOfType<LoggingPushNotificationSender>();

        var fcmConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PushNotifications:Provider"] = "Fcm",
                ["PushNotifications:Fcm:ProjectId"] = "rideshare-test-project",
                ["PushNotifications:Fcm:ServiceAccountJson"] = CreateTestServiceAccountJson()
            })
            .Build();
        var fcmServices = new ServiceCollection();
        fcmServices.AddLogging();
        fcmServices.AddInfrastructure(fcmConfig);
        using var fcmProvider = fcmServices.BuildServiceProvider();

        fcmProvider.GetRequiredService<IPushNotificationSender>().Should().BeOfType<QueuedPushNotificationSender>();
        fcmProvider.GetRequiredService<IPushNotificationTransport>().Should().BeOfType<FcmPushNotificationSender>();
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed record RecordedRequest(
        HttpMethod Method,
        string Uri,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string Body);

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _callCount;
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;

            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri?.AbsoluteUri ?? string.Empty,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                body));

            var index = Interlocked.Increment(ref _callCount);
            return await responder(request, index, cancellationToken);
        }
    }

    private sealed class RecordingScopeFactory : IServiceScopeFactory, IServiceScope, IServiceProvider
    {
        public RecordingDeviceRepo DeviceRepo { get; } = new();
        public RecordingUnitOfWork UnitOfWork { get; }

        public RecordingScopeFactory()
        {
            UnitOfWork = new RecordingUnitOfWork(DeviceRepo);
        }

        public IServiceScope CreateScope() => this;
        public IServiceProvider ServiceProvider => this;
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IUnitOfWork) ? UnitOfWork : null;
        public void Dispose() { }
    }

    private sealed class RecordingUnitOfWork(RecordingDeviceRepo deviceRepo) : IUnitOfWork
    {
        public int SaveChangesCount { get; private set; }
        public IUserDeviceRepository UserDevices => deviceRepo;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCount++;
            return Task.FromResult(deviceRepo.LastDeletedCount);
        }

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => throw new NotSupportedException();
    }

    private sealed class RecordingDeviceRepo : IUserDeviceRepository
    {
        public int LastDeletedCount { get; private set; }
        public List<(string PushToken, DateTime DeletedAtUtc)> SoftDeletedTokens { get; } = [];

        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            SoftDeletedTokens.Add((pushToken, deletedAtUtc));
            LastDeletedCount = 1;
            return Task.FromResult(1);
        }

        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) { }
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}