using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class PushNotificationBackgroundServiceTests
{
    private static PushNotificationMessage CreateMessage(
        string token = "fcm-token-1",
        Guid? userId = null,
        string platform = "Android",
        string notificationType = "AlertMatched") =>
        new(
            UserId: userId ?? Guid.NewGuid(),
            Platform: platform,
            PushToken: token,
            Title: "Matching ride",
            Body: "Tallinn -> Tartu",
            NotificationType: notificationType);

    private static (PushNotificationBackgroundService Service, QueuedPushNotificationSender Queue, ServiceProvider Provider)
        CreateService(
            IPushNotificationTransport transport,
            PushNotificationsOptions? options = null,
            Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(transport);
        var provider = services.BuildServiceProvider();

        var opts = Options.Create(options ?? new PushNotificationsOptions());
        var queue = new QueuedPushNotificationSender(
            NullLogger<QueuedPushNotificationSender>.Instance,
            opts);
        var service = new PushNotificationBackgroundService(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PushNotificationBackgroundService>.Instance,
            opts,
            delayAsync);

        return (service, queue, provider);
    }

    private static (FcmPushNotificationSender Sender, StubAdFlowUnitOfWork UnitOfWork) CreateFcmSender(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        using var rsa = RSA.Create(2048);
        var serviceAccountJson = JsonSerializer.Serialize(new
        {
            type = "service_account",
            project_id = "rideshare-test-project",
            private_key_id = "retry-test-key",
            private_key = rsa.ExportPkcs8PrivateKeyPem(),
            client_email = "fcm@rideshare-test.iam.gserviceaccount.com",
            token_uri = FcmPushOptions.DefaultTokenEndpoint
        });

        var options = Options.Create(new PushNotificationsOptions
        {
            Provider = PushNotificationsOptions.FcmProvider,
            Fcm = new FcmPushOptions
            {
                ProjectId = "rideshare-test-project",
                ServiceAccountJson = serviceAccountJson
            }
        });

        var clock = new FixedTimeProvider(new DateTime(2027, 6, 1, 10, 0, 0, DateTimeKind.Utc));
        var tokenProvider = new FcmAccessTokenProvider(options, clock);
        var uow = new StubAdFlowUnitOfWork(Guid.NewGuid(), clock.GetUtcNow().UtcDateTime);
        var uowServices = new ServiceCollection();
        uowServices.AddSingleton<IUnitOfWork>(uow);
        var uowProvider = uowServices.BuildServiceProvider();

        var httpClient = new HttpClient(new DelegateHttpMessageHandler(responder));
        var sender = new FcmPushNotificationSender(
            httpClient,
            options,
            tokenProvider,
            uowProvider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<FcmPushNotificationSender>.Instance,
            clock);

        return (sender, uow);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body) =>
        new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task SendAsync_WhenCancelled_ThrowsOperationCanceledExceptionWithoutEnqueuing()
    {
        var queue = new QueuedPushNotificationSender(NullLogger<QueuedPushNotificationSender>.Instance);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => queue.SendAsync(CreateMessage(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        queue.Reader.TryRead(out _).Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_WhenQueueIsFull_DropsExcessWithoutBlockingOrThrowing()
    {
        var queue = new QueuedPushNotificationSender(
            NullLogger<QueuedPushNotificationSender>.Instance,
            Options.Create(new PushNotificationsOptions { MaxQueueCapacity = 2 }));

        await queue.SendAsync(CreateMessage("tok-1"));
        await queue.SendAsync(CreateMessage("tok-2"));
        await queue.SendAsync(CreateMessage("tok-3-dropped"));

        queue.Reader.TryRead(out var first).Should().BeTrue();
        first!.PushToken.Should().Be("tok-1");
        queue.Reader.TryRead(out var second).Should().BeTrue();
        second!.PushToken.Should().Be("tok-2");
        queue.Reader.TryRead(out _).Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_DispatchesConcurrentlyUpToMaxConcurrency_AndContinuesAfterFailuresAndTimeouts()
    {
        var activeCount = 0;
        var maxObservedConcurrency = 0;
        var allThreeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveredTokens = new ConcurrentQueue<string>();

        var transport = new DelegatePushTransport(async (msg, ct) =>
        {
            if (msg.PushToken.StartsWith("concurrent-", StringComparison.Ordinal))
            {
                var current = Interlocked.Increment(ref activeCount);
                UpdateMax(ref maxObservedConcurrency, current);
                if (current == 3)
                {
                    allThreeEntered.TrySetResult();
                }

                try
                {
                    await releaseGate.Task.WaitAsync(ct);
                }
                finally
                {
                    Interlocked.Decrement(ref activeCount);
                }

                deliveredTokens.Enqueue(msg.PushToken);
                return;
            }

            if (msg.PushToken == "throws-invalid")
            {
                throw new InvalidOperationException("Simulated transport failure");
            }

            if (msg.PushToken == "simulates-timeout")
            {
                // Timeout / non-shutdown TaskCanceledException must not crash the worker
                throw new TaskCanceledException("Simulated HttpClient timeout");
            }

            deliveredTokens.Enqueue(msg.PushToken);
            if (msg.PushToken == "final-healthy")
            {
                lastDelivered.TrySetResult();
            }
        });

        var (service, queue, provider) = CreateService(
            transport,
            new PushNotificationsOptions { MaxConcurrency = 3 });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);

            await queue.SendAsync(CreateMessage("concurrent-1"));
            await queue.SendAsync(CreateMessage("concurrent-2"));
            await queue.SendAsync(CreateMessage("concurrent-3"));
            await queue.SendAsync(CreateMessage("concurrent-4"));

            await allThreeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            maxObservedConcurrency.Should().Be(3);

            releaseGate.SetResult();

            await queue.SendAsync(CreateMessage("throws-invalid"));
            await queue.SendAsync(CreateMessage("simulates-timeout"));
            await queue.SendAsync(CreateMessage("final-healthy"));

            await lastDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.StopAsync(CancellationToken.None);
        }

        deliveredTokens.Should().BeEquivalentTo(
            ["concurrent-1", "concurrent-2", "concurrent-3", "concurrent-4", "final-healthy"]);
    }

    [Fact]
    public async Task StopAsync_CompletesQueueAndDrainsInFlightAndBufferedMessages()
    {
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new ConcurrentQueue<string>();

        var transport = new DelegatePushTransport(async (msg, ct) =>
        {
            if (msg.PushToken == "tok-1")
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task.WaitAsync(ct);
            }

            delivered.Enqueue(msg.PushToken);
        });

        var (service, queue, provider) = CreateService(
            transport,
            new PushNotificationsOptions
            {
                MaxConcurrency = 1,
                ShutdownDrainTimeout = TimeSpan.FromSeconds(5)
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("tok-1"));
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await queue.SendAsync(CreateMessage("tok-2"));
            await queue.SendAsync(CreateMessage("tok-3"));

            var stopTask = service.StopAsync(CancellationToken.None);

            // Late enqueue after StopAsync begins must be dropped cleanly without throwing.
            await queue.SendAsync(CreateMessage("tok-after-stop"));

            releaseFirst.SetResult();
            await stopTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        delivered.Should().Equal("tok-1", "tok-2", "tok-3");
    }

    [Fact]
    public async Task StopAsync_RespectsBoundedShutdownDrainTimeout_AndCancelsHungTransport()
    {
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var transport = new DelegatePushTransport(async (_, ct) =>
        {
            sendStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                sendCancelled.TrySetResult();
                throw;
            }
        });

        var (service, queue, provider) = CreateService(
            transport,
            new PushNotificationsOptions
            {
                MaxConcurrency = 2,
                ShutdownDrainTimeout = TimeSpan.FromMilliseconds(80)
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("hung-push"));
            await sendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        await sendCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TransportOfferAndNeedServices_CreateAndClone_DoNotBlockOnSlowOrFailingPushDelivery()
    {
        var now = new DateTime(2027, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        var posterId = Guid.NewGuid();
        var subscriberSlowId = Guid.NewGuid();
        var subscriberFailId = Guid.NewGuid();

        var firstBlockedPushEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSlowPush = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveredTokens = new ConcurrentQueue<string>();

        var transport = new DelegatePushTransport(async (msg, ct) =>
        {
            if (msg.PushToken.StartsWith("slow-", StringComparison.Ordinal))
            {
                firstBlockedPushEntered.TrySetResult();
                await releaseSlowPush.Task.WaitAsync(ct);
                deliveredTokens.Enqueue(msg.PushToken);
                return;
            }

            if (msg.PushToken.StartsWith("fail-", StringComparison.Ordinal))
            {
                throw new HttpRequestException("Simulated FCM outage");
            }

            deliveredTokens.Enqueue(msg.PushToken);
        });

        var (bgService, queue, provider) = CreateService(
            transport,
            new PushNotificationsOptions
            {
                MaxConcurrency = 4,
                ShutdownDrainTimeout = TimeSpan.FromSeconds(5)
            });

        var uow = new StubAdFlowUnitOfWork(posterId, now);
        uow.SavedAlertRepo.Candidates.AddRange(
        [
            new SavedAlertMatchCandidate(
                AlertId: Guid.NewGuid(),
                UserId: subscriberSlowId,
                Email: "slow@rideshare.ee",
                FullName: "Slow Subscriber",
                OriginCity: "Tallinn",
                DestinationCity: "Tartu",
                FromDate: null,
                ToDate: null,
                IsToDateWholeDay: false,
                PreferredLocale: "en"),
            new SavedAlertMatchCandidate(
                AlertId: Guid.NewGuid(),
                UserId: subscriberFailId,
                Email: "fail@rideshare.ee",
                FullName: "Fail Subscriber",
                OriginCity: "Tallinn",
                DestinationCity: "Tartu",
                FromDate: null,
                ToDate: null,
                IsToDateWholeDay: false,
                PreferredLocale: "en")
        ]);
        uow.DeviceRepo.Targets.AddRange(
        [
            new UserPushTarget(subscriberSlowId, "Android", "slow-token-1", "en"),
            new UserPushTarget(subscriberFailId, "iOS", "fail-token-1", "en")
        ]);

        var notificationService = new NotificationService(
            uow,
            new NoOpEmailSender(),
            NullLogger<NotificationService>.Instance,
            pushNotificationSender: queue);

        var savedAlertService = new SavedAlertService(
            uow,
            notificationService,
            NullLogger<SavedAlertService>.Instance,
            new FixedTimeProvider(now));

        var offerService = new TransportOfferService(
            uow,
            savedAlertService,
            new NoOpMatchLifecycleService(),
            NullLogger<TransportOfferService>.Instance,
            new FixedTimeProvider(now));

        var needService = new TransportNeedService(
            uow,
            savedAlertService,
            new NoOpMatchLifecycleService(),
            NullLogger<TransportNeedService>.Instance,
            new FixedTimeProvider(now));

        using (provider)
        {
            await bgService.StartAsync(CancellationToken.None);

            // Create and clone both an offer and a need while slow push delivery is completely blocked.
            var offerCreate = await offerService.CreateResultAsync(new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
                AvailableSeatCount = 3,
                Price = 12m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = now.AddDays(2)
            }, posterId);
            offerCreate.IsSuccess.Should().BeTrue();

            var offerClone = await offerService.CloneAsync(
                offerCreate.Data!.Id,
                new CloneTransportAdRequest { StartAt = now.AddDays(3) },
                posterId);
            offerClone.IsSuccess.Should().BeTrue();

            var needCreate = await needService.CreateResultAsync(new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
                PersonCount = 1,
                Price = 10m,
                IsAd = true,
                StartAt = now.AddDays(2)
            }, posterId);
            needCreate.IsSuccess.Should().BeTrue();

            var needClone = await needService.CloneAsync(
                needCreate.Data!.Id,
                new CloneTransportAdRequest { StartAt = now.AddDays(3) },
                posterId);
            needClone.IsSuccess.Should().BeTrue();

            // Verify slow push actually entered background transport while HTTP/service calls already returned.
            await firstBlockedPushEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            deliveredTokens.Should().BeEmpty();

            releaseSlowPush.SetResult();
            await bgService.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        // 4 ad operations * 1 slow subscriber device = 4 slow deliveries drained cleanly; 4 failing deliveries did not block anything.
        deliveredTokens.Should().HaveCount(4);
        deliveredTokens.Should().OnlyContain(t => t == "slow-token-1");
        uow.NotificationRepo.Persisted.Should().HaveCount(8);
    }

    [Fact]
    public async Task ExecuteAsync_WithFcmSender_RetriesTransientFailuresWithExponentialBackoff_AndSucceeds()
    {
        var oauthCalls = 0;
        var fcmCalls = 0;
        var recordedDelays = new ConcurrentQueue<TimeSpan>();
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (fcmSender, uow) = CreateFcmSender((req, _, _) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                var oauthAttempt = Interlocked.Increment(ref oauthCalls);
                if (oauthAttempt == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    access_token = "oauth-token-ok",
                    expires_in = 3600
                }));
            }

            var fcmAttempt = Interlocked.Increment(ref fcmCalls);
            if (fcmAttempt == 1)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.TooManyRequests, new
                {
                    error = new { code = 429, status = "QUOTA_EXCEEDED", message = "Rate limited" }
                }));
            }

            if (fcmAttempt == 2)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, new
                {
                    error = new { code = 503, status = "UNAVAILABLE", message = "Temporarily unavailable" }
                }));
            }

            delivered.TrySetResult();
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { name = "projects/test/messages/ok" }));
        });

        var options = new PushNotificationsOptions
        {
            MaxConcurrency = 1,
            MaxRetryAttempts = 3,
            InitialRetryDelay = TimeSpan.FromSeconds(2),
            MaxRetryDelay = TimeSpan.FromSeconds(5)
        };

        var (service, queue, provider) = CreateService(
            fcmSender,
            options,
            (delay, _) =>
            {
                recordedDelays.Enqueue(delay);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("transient-recovery-token"));
            await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.StopAsync(CancellationToken.None);
        }

        oauthCalls.Should().Be(2); // 1 failed 503 + 1 succeeded (cached for remaining FCM retries)
        fcmCalls.Should().Be(3);   // 429 + 503 + 200
        recordedDelays.Should().Equal(
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(4),
            TimeSpan.FromSeconds(5));
        uow.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_WithFcmSender_RetriesTransientFailuresUpToConfiguredCap_AndContinues()
    {
        var fcmCallsByToken = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var healthyDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayCount = 0;

        var (fcmSender, uow) = CreateFcmSender(async (req, _, ct) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 });
            }

            var body = await req.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var token = doc.RootElement.GetProperty("message").GetProperty("token").GetString()!;
            fcmCallsByToken.AddOrUpdate(token, 1, (_, count) => count + 1);

            if (token == "always-503")
            {
                return JsonResponse(HttpStatusCode.ServiceUnavailable, new
                {
                    error = new { code = 503, status = "UNAVAILABLE", message = "Backend down" }
                });
            }

            if (token == "always-network-error")
            {
                throw new HttpRequestException("Simulated DNS failure");
            }

            if (token == "always-timeout")
            {
                throw new TaskCanceledException("Simulated HttpClient timeout", new TimeoutException());
            }

            healthyDelivered.TrySetResult();
            return JsonResponse(HttpStatusCode.OK, new { name = "projects/test/messages/ok" });
        });

        var options = new PushNotificationsOptions
        {
            MaxConcurrency = 1,
            MaxRetryAttempts = 2,
            InitialRetryDelay = TimeSpan.FromMilliseconds(10),
            MaxRetryDelay = TimeSpan.FromMilliseconds(50)
        };

        var (service, queue, provider) = CreateService(
            fcmSender,
            options,
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("always-503"));
            await queue.SendAsync(CreateMessage("always-network-error"));
            await queue.SendAsync(CreateMessage("always-timeout"));
            await queue.SendAsync(CreateMessage("healthy-after-failures"));

            await healthyDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.StopAsync(CancellationToken.None);
        }

        fcmCallsByToken["always-503"].Should().Be(3);            // 1 initial + 2 retries
        fcmCallsByToken["always-network-error"].Should().Be(3);  // 1 initial + 2 retries
        fcmCallsByToken["always-timeout"].Should().Be(3);        // 1 initial + 2 retries
        fcmCallsByToken["healthy-after-failures"].Should().Be(1);
        delayCount.Should().Be(6); // 2 retries * 3 failing messages
        uow.DeviceRepo.SoftDeletedTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_WithFcmSender_PermanentInvalidTokenError_PrunesOnceWithoutRetry()
    {
        var fcmCalls = 0;
        var delayCount = 0;
        var healthyDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (fcmSender, uow) = CreateFcmSender(async (req, _, ct) =>
        {
            if (req.RequestUri?.AbsoluteUri == FcmPushOptions.DefaultTokenEndpoint)
            {
                return JsonResponse(HttpStatusCode.OK, new { access_token = "tok", expires_in = 3600 });
            }

            var body = await req.Content!.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var token = doc.RootElement.GetProperty("message").GetProperty("token").GetString()!;

            if (token == "unregistered-token")
            {
                Interlocked.Increment(ref fcmCalls);
                return JsonResponse(HttpStatusCode.NotFound, new
                {
                    error = new
                    {
                        code = 404,
                        status = "NOT_FOUND",
                        message = "Requested entity was not found.",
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
            }

            healthyDelivered.TrySetResult();
            return JsonResponse(HttpStatusCode.OK, new { name = "projects/test/messages/ok" });
        });

        var options = new PushNotificationsOptions
        {
            MaxConcurrency = 1,
            MaxRetryAttempts = 3,
            InitialRetryDelay = TimeSpan.FromMilliseconds(10),
            MaxRetryDelay = TimeSpan.FromMilliseconds(50)
        };

        var (service, queue, provider) = CreateService(
            fcmSender,
            options,
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("unregistered-token"));
            await queue.SendAsync(CreateMessage("healthy-token"));

            await healthyDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.StopAsync(CancellationToken.None);
        }

        fcmCalls.Should().Be(1);
        delayCount.Should().Be(0);
        uow.DeviceRepo.SoftDeletedTokens.Should().ContainSingle(t => t == "unregistered-token");
    }

    [Fact]
    public async Task StopAsync_AbortsRetryBackoffAndSkipsRetriesWhileDrainingRemainingMessages()
    {
        var backoffStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var delivered = new ConcurrentQueue<string>();

        var transport = new DelegatePushTransport((msg, _) =>
        {
            attempts.AddOrUpdate(msg.PushToken, 1, (_, count) => count + 1);
            if (msg.PushToken is "fails-before-shutdown" or "fails-during-shutdown")
            {
                throw new HttpRequestException("Simulated transient outage", null, HttpStatusCode.ServiceUnavailable);
            }

            delivered.Enqueue(msg.PushToken);
            return Task.CompletedTask;
        });

        var (service, queue, provider) = CreateService(
            transport,
            new PushNotificationsOptions
            {
                MaxConcurrency = 1,
                MaxRetryAttempts = 5,
                InitialRetryDelay = TimeSpan.FromSeconds(30),
                ShutdownDrainTimeout = TimeSpan.FromSeconds(5)
            },
            async (_, ct) =>
            {
                backoffStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("fails-before-shutdown"));
            await backoffStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await queue.SendAsync(CreateMessage("fails-during-shutdown"));
            await queue.SendAsync(CreateMessage("drained-success"));

            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        attempts["fails-before-shutdown"].Should().Be(1);
        attempts["fails-during-shutdown"].Should().Be(1);
        attempts["drained-success"].Should().Be(1);
        delivered.Should().ContainSingle().Which.Should().Be("drained-success");
    }

    [Theory]
    [MemberData(nameof(TransientClassificationCases))]
    public void IsTransientFailure_ClassifiesExceptionsCorrectly(Exception exception, bool expectedTransient)
    {
        PushNotificationBackgroundService.IsTransientFailure(exception).Should().Be(expectedTransient);
    }

    public static IEnumerable<object[]> TransientClassificationCases()
    {
        yield return [new HttpRequestException("DNS failure"), true];
        yield return [new HttpRequestException("Rate limited", null, HttpStatusCode.TooManyRequests), true];
        yield return [new HttpRequestException("Timeout", null, HttpStatusCode.RequestTimeout), true];
        yield return [new HttpRequestException("Server error", null, HttpStatusCode.InternalServerError), true];
        yield return [new HttpRequestException("Unavailable", null, HttpStatusCode.ServiceUnavailable), true];
        yield return [new HttpRequestException("Bad request", null, HttpStatusCode.BadRequest), false];
        yield return [new HttpRequestException("Not found", null, HttpStatusCode.NotFound), false];
        yield return [new FcmTokenAcquisitionException("OAuth 503", HttpStatusCode.ServiceUnavailable, isTransient: true), true];
        yield return [new FcmTokenAcquisitionException("OAuth 400", HttpStatusCode.BadRequest, isTransient: false), false];
        yield return [new IOException("Broken pipe"), true];
        yield return [new SocketException((int)SocketError.ConnectionRefused), true];
        yield return [new TimeoutException("Timed out"), true];
        yield return [new TaskCanceledException("Timed out", new TimeoutException()), true];
        yield return [new OperationCanceledException(), false];
        yield return [new InvalidOperationException("Invalid config"), false];
        yield return [new ArgumentException("Invalid argument"), false];
        yield return [new FormatException("Invalid format"), false];
        yield return [new AggregateException(new IOException("Transient inner")), true];
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private sealed class DelegateHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _callCount;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var index = Interlocked.Increment(ref _callCount);
            return responder(request, index, cancellationToken);
        }
    }

    private sealed class DelegatePushTransport(Func<PushNotificationMessage, CancellationToken, Task> handler)
        : IPushNotificationTransport
    {
        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default) =>
            handler(message, cancellationToken);
    }

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    private sealed class NoOpEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpMatchLifecycleService : IMatchLifecycleService
    {
        public Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) =>
            Task.FromResult(MatchCascadeResult.Empty);

        public Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(Guid userId, DateTime utcNow, string cancellationReason, string notificationBodyReason, CancellationToken cancellationToken = default) =>
            Task.FromResult(MatchCascadeResult.Empty);

        public Task DispatchCancellationNotificationsAsync(MatchCascadeResult cascade, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyMaterialRideUpdateAsync(IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches, Guid ownerUserId, string linkUrl, string routeLabel, string changedFieldsSummary, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubAdFlowUnitOfWork(Guid confirmedUserId, DateTime utcNow) : IUnitOfWork
    {
        public StubTransportOfferRepo OfferRepo { get; } = new();
        public StubTransportNeedRepo NeedRepo { get; } = new();
        public StubSavedAlertRepo SavedAlertRepo { get; } = new();
        public StubNotificationRepo NotificationRepo { get; } = new();
        public StubNotificationPreferenceRepo PreferenceRepo { get; } = new();
        public StubDeviceRepo DeviceRepo { get; } = new();
        public StubUserRepo UserRepo { get; } = new(confirmedUserId);

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => NeedRepo;
        public ITransportOfferRepository TransportOffers => OfferRepo;
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => PreferenceRepo;
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => SavedAlertRepo;
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => UserRepo;

        public Schedule AddSchedule(Schedule schedule) => schedule;
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            NotificationRepo.CommitPending(utcNow);
            return Task.FromResult(1);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default)
            where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubUserRepo(Guid confirmedUserId) : IUserRepository
    {
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> IsEmailConfirmedAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(userId == confirmedUserId);

        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<DateTime?>(null);
    }

    private sealed class StubTransportOfferRepo : ITransportOfferRepository
    {
        private readonly Dictionary<Guid, TransportOffer> _offers = [];

        public TransportOffer Add(TransportOffer entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            _offers[entity.Id] = entity;
            return entity;
        }

        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
        {
            if (!_offers.TryGetValue(id, out var e))
            {
                return Task.FromResult<TransportOfferModel?>(null);
            }

            return Task.FromResult<TransportOfferModel?>(new TransportOfferModel
            {
                Id = e.Id,
                UserId = e.UserId,
                StartAt = e.StartAt,
                AvailableSeatCount = e.AvailableSeatCount,
                Price = e.Price,
                IsAd = e.IsAd,
                StartLocation = new MaskedLocationModel { City = e.StartLocation?.City ?? "Tallinn", Country = "Estonia", Address = "Viru 1" },
                DestinationLocation = new MaskedLocationModel { City = e.DestinationLocation?.City ?? "Tartu", Country = "Estonia", Address = "Riia 1" }
            });
        }

        public Task<TransportOffer?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_offers.GetValueOrDefault(id));

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) { }
        public void Remove(TransportOffer transportOffer) { }
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) { }
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) { }
    }

    private sealed class StubTransportNeedRepo : ITransportNeedRepository
    {
        private readonly Dictionary<Guid, TransportNeed> _needs = [];

        public TransportNeed Add(TransportNeed entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            _needs[entity.Id] = entity;
            return entity;
        }

        public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
        {
            if (!_needs.TryGetValue(id, out var e))
            {
                return Task.FromResult<TransportNeedModel?>(null);
            }

            return Task.FromResult<TransportNeedModel?>(new TransportNeedModel
            {
                Id = e.Id,
                UserId = e.UserId,
                StartAt = e.StartAt,
                PersonCount = e.PersonCount,
                Price = e.Price,
                IsAd = e.IsAd,
                StartLocation = new MaskedLocationModel { City = e.StartLocation?.City ?? "Tallinn", Country = "Estonia", Address = "Viru 2" },
                DestinationLocation = new MaskedLocationModel { City = e.DestinationLocation?.City ?? "Tartu", Country = "Estonia", Address = "Riia 2" }
            });
        }

        public Task<TransportNeed?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_needs.GetValueOrDefault(id));

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Update(TransportNeed transportNeed) { }
        public void Remove(TransportNeed transportNeed) { }
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) { }
    }

    private sealed class StubSavedAlertRepo : ISavedAlertRepository
    {
        public List<SavedAlertMatchCandidate> Candidates { get; } = [];

        public Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(
            EAlertAdType targetAdType,
            Guid posterUserId,
            string originCity,
            string destinationCity,
            decimal price,
            int seatOrPersonCount,
            DateTime minStartAtUtc,
            DateTime maxStartAtUtc,
            ELuggageSize? luggageSize = null,
            bool? petsAllowed = null,
            bool? smokingAllowed = null,
            bool? flexiblePickup = null,
            IReadOnlyList<RouteStopInfo>? stopLocations = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SavedAlertMatchCandidate>>(Candidates);

        public Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlert?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public SavedAlert Add(SavedAlert entity) => entity;
        public void Remove(SavedAlert entity) { }
    }

    private sealed class StubNotificationRepo : INotificationRepository
    {
        private readonly List<Notification> _pending = [];
        public List<Notification> Persisted { get; } = [];

        public Notification Add(Notification entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            _pending.Add(entity);
            return entity;
        }

        public void CommitPending(DateTime utcNow)
        {
            foreach (var entity in _pending)
            {
                if (entity.CreatedAt == default)
                {
                    entity.CreatedAt = utcNow;
                }

                Persisted.Add(entity);
            }

            _pending.Clear();
        }

        public Task<PagedResult<NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<NotificationRecipientInfo?>(null);
        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string?>>(new Dictionary<Guid, string?>());
        public Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid passengerUserId, Guid driverUserId, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult(new HashSet<Guid>());
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubNotificationPreferenceRepo : INotificationPreferenceRepository
    {
        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(
            IReadOnlyCollection<Guid> userIds,
            ENotificationType type,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<Guid, NotificationChannelPreference> result = userIds
                .Distinct()
                .ToDictionary(id => id, _ => NotificationChannelPreference.Default);
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serialized, DateTime updatedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserNotificationPreference Add(UserNotificationPreference entity) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubDeviceRepo : IUserDeviceRepository
    {
        public List<UserPushTarget> Targets { get; } = [];
        public ConcurrentQueue<string> SoftDeletedTokens { get; } = new();

        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(
            IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(
                Targets.Where(t => userIds.Contains(t.UserId)).ToList());

        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) { }
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            SoftDeletedTokens.Enqueue(pushToken);
            return Task.FromResult(1);
        }
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}