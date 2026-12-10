using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class NotificationPreferencesAndDevicesTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public NotificationPreferencesAndDevicesTests(RideShareWebApplicationFactory factory)
    {
        _baseFactory = factory;
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPushNotificationSender : IPushNotificationSender
    {
        public ConcurrentQueue<PushNotificationMessage> Sent { get; } = new();

        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender EmailSender, RecordingPushNotificationSender PushSender)
        CreateFactoryWithRecorders()
    {
        var emailRecorder = new RecordingEmailSender();
        var pushRecorder = new RecordingPushNotificationSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailRecorder);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(pushRecorder);
            });
        });
        return (factory, emailRecorder, pushRecorder);
    }

    private static async Task<string> RegisterAsync(
        HttpClient client,
        string email,
        string phone,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = firstName,
            Lastname = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task DevicesEndpoints_RequireAuth_RegisterIdempotently_AndEnforceOwnership()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var userA = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var userB = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var tokenA = await RegisterAsync(userA, $"deva-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0001", "Anna", "Aas");
        var tokenB = await RegisterAsync(userB, $"devb-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0002", "Bruno", "Birk");

        userA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        userB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        // Unauthenticated requests are rejected with 401
        (await anon.GetAsync("api/v1/Devices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = "anon-token"
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.DeleteAsync("api/v1/Devices?pushToken=anon-token")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.DeleteAsync($"api/v1/Devices/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Validation errors return 400 ProblemDetails
        (await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "BlackBerry",
            PushToken = "bad-platform-token"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = "   "
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await userA.DeleteAsync("api/v1/Devices")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // User A registers two devices
        var iosToken = $"ios-token-{Guid.NewGuid():N}";
        var androidToken = $"fcm-token-{Guid.NewGuid():N}";

        var regIos = await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = iosToken,
            DeviceName = "Anna's iPhone"
        });
        regIos.StatusCode.Should().Be(HttpStatusCode.OK);
        var iosDevice = await regIos.Content.ReadFromJsonAsync<UserDeviceModel>();
        iosDevice!.Platform.Should().Be("iOS");
        iosDevice.DeviceName.Should().Be("Anna's iPhone");

        // Idempotent re-registration updates same device instead of duplicating
        var reRegIos = await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "ios",
            PushToken = iosToken,
            DeviceName = "Anna's iPhone 16"
        });
        reRegIos.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedIos = await reRegIos.Content.ReadFromJsonAsync<UserDeviceModel>();
        updatedIos!.Id.Should().Be(iosDevice.Id);
        updatedIos.DeviceName.Should().Be("Anna's iPhone 16");

        var regAndroid = await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = androidToken,
            DeviceName = "Anna's Pixel"
        });
        regAndroid.StatusCode.Should().Be(HttpStatusCode.OK);
        var androidDevice = await regAndroid.Content.ReadFromJsonAsync<UserDeviceModel>();

        var listA = await (await userA.GetAsync("api/v1/Devices")).Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        listA!.TotalCount.Should().Be(2);
        listA.Items.Select(d => d.Id).Should().Contain([iosDevice.Id, androidDevice!.Id]);

        // Ownership / IDOR checks: User B cannot unregister User A's devices
        (await userB.DeleteAsync($"api/v1/Devices/{iosDevice.Id}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await userB.DeleteAsync($"api/v1/Devices?pushToken={Uri.EscapeDataString(iosToken)}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        // User A still has both devices
        var listAAfter = await (await userA.GetAsync("api/v1/Devices")).Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        listAAfter!.TotalCount.Should().Be(2);

        // User A unregisters iOS device by push token and Android device by ID
        (await userA.DeleteAsync($"api/v1/Devices?pushToken={Uri.EscapeDataString(iosToken)}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        (await userA.DeleteAsync($"api/v1/Devices/{androidDevice.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        // Deleting again returns 404
        (await userA.DeleteAsync($"api/v1/Devices?pushToken={Uri.EscapeDataString(iosToken)}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await userA.DeleteAsync($"api/v1/Devices/{androidDevice.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        var listAEmpty = await (await userA.GetAsync("api/v1/Devices")).Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        listAEmpty!.TotalCount.Should().Be(0);

        // Shared physical device: when User B registers a token previously registered by User A,
        // ownership transfers cleanly to User B (preventing cross-user push leakage).
        var sharedToken = $"shared-token-{Guid.NewGuid():N}";
        (await userA.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = sharedToken,
            DeviceName = "Shared iPad"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await userB.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = sharedToken,
            DeviceName = "Bruno iPad"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var sharedListA = await (await userA.GetAsync("api/v1/Devices")).Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        sharedListA!.TotalCount.Should().Be(0);
        var sharedListB = await (await userB.GetAsync("api/v1/Devices")).Content.ReadFromJsonAsync<PagedResult<UserDeviceModel>>();
        sharedListB!.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task NotificationPreferences_ControlEmailPushAndInAppDelivery_InNotifyAndNotifyMany()
    {
        var (factory, emailRecorder, pushRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerEmail = $"prefp-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"prefd-{Guid.NewGuid():N}@rideshare.ee";

        var passengerToken = await RegisterAsync(passenger, passengerEmail, "+372 5400 0011", "Kati", "Kask");
        var driverToken = await RegisterAsync(driver, driverEmail, "+372 5400 0012", "Peeter", "Puu");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        // Unauthenticated preference endpoints return 401
        (await anon.GetAsync("api/v1/Notifications/preferences")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences = [new NotificationPreferenceItemRequest { Type = "OfferReceived", EmailEnabled = false, PushEnabled = true, InAppEnabled = true }]
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Invalid preferences update returns 400
        (await passenger.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences = [new NotificationPreferenceItemRequest { Type = "NotARealType", EmailEnabled = false, PushEnabled = true, InAppEnabled = true }]
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Default preferences have all 8 notification types enabled across all 3 channels
        var initialPrefs = await (await passenger.GetAsync("api/v1/Notifications/preferences"))
            .Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        initialPrefs!.Preferences.Should().HaveCount(8);
        initialPrefs.Preferences.Should().AllSatisfy(p =>
        {
            p.EmailEnabled.Should().BeTrue();
            p.PushEnabled.Should().BeTrue();
            p.InAppEnabled.Should().BeTrue();
        });

        // Register a push device for passenger
        var passengerPushToken = $"fcm-passenger-{Guid.NewGuid():N}";
        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = passengerPushToken,
            DeviceName = "Kati Phone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Configure passenger preferences:
        // - OfferReceived: Email=false, Push=true, InApp=true
        // - ChatMessageReceived: Email=true, Push=false, InApp=false
        // - AlertMatched: Email=false, Push=true, InApp=false
        var putResp = await passenger.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest { Type = "OfferReceived", EmailEnabled = false, PushEnabled = true, InAppEnabled = true },
                new NotificationPreferenceItemRequest { Type = "ChatMessageReceived", EmailEnabled = true, PushEnabled = false, InAppEnabled = false },
                new NotificationPreferenceItemRequest { Type = "AlertMatched", EmailEnabled = false, PushEnabled = true, InAppEnabled = false }
            ]
        });
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedPrefs = await putResp.Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        updatedPrefs!.Preferences.First(p => p.Type == "OfferReceived").EmailEnabled.Should().BeFalse();
        updatedPrefs.Preferences.First(p => p.Type == "ChatMessageReceived").InAppEnabled.Should().BeFalse();
        updatedPrefs.Preferences.First(p => p.Type == "MatchAccepted").EmailEnabled.Should().BeTrue();

        // Verify persistence via GET
        var reloadedPrefs = await (await passenger.GetAsync("api/v1/Notifications/preferences"))
            .Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        reloadedPrefs!.Preferences.First(p => p.Type == "OfferReceived").EmailEnabled.Should().BeFalse();

        // Passenger creates a ride need and a saved route alert
        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        (await passenger.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 1. Driver submits offer -> OfferReceived: Email=false, Push=true, InApp=true
        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 2. Driver sends chat message -> ChatMessageReceived: Email=true, Push=false, InApp=false
        (await driver.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest
        {
            Content = "Tere, olen kell 12 kohal."
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Driver posts matching ride offer -> AlertMatched (via NotifyManyAsync): Email=false, Push=true, InApp=false
        (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Solaris" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Kesklinn" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Verify in-app notifications: ONLY OfferReceived was persisted (ChatMessageReceived & AlertMatched had InApp=false)
        var passengerNotifs = await (await passenger.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        passengerNotifs!.Items.Should().HaveCount(1);
        passengerNotifs.Items[0].Type.Should().Be("OfferReceived");

        // Verify emails: ONLY ChatMessageReceived triggered an email (OfferReceived & AlertMatched had Email=false)
        var passengerRideEmails = emailRecorder.Sent
            .Where(e => e.ToEmail == passengerEmail && !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            .ToList();
        passengerRideEmails.Should().HaveCount(1);
        passengerRideEmails[0].Body.Should().Contain("Tere, olen kell 12 kohal.");

        // Verify pushes: OfferReceived and AlertMatched sent pushes, ChatMessageReceived did NOT
        var passengerPushes = pushRecorder.Sent
            .Where(p => p.PushToken == passengerPushToken)
            .ToList();
        passengerPushes.Select(p => p.NotificationType).Should().BeEquivalentTo(["OfferReceived", "AlertMatched"]);
    }

    [Fact]
    public async Task RegisterDevice_RecoversWithRealEfCoreChangeTracker_WhenUniqueConstraintViolationOccurs()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"race-{Guid.NewGuid():N}@rideshare.ee";
        var tokenJwt = await RegisterAsync(client, email, "+372 5400 0099", "Mari", "Mets");
        tokenJwt.Should().NotBeNullOrEmpty();

        var pushToken = $"fcm-race-{Guid.NewGuid():N}";
        Guid userId;
        Guid existingDeviceId;

        using (var setupScope = factory.Services.CreateScope())
        {
            var setupDb = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = await setupDb.Users
                .Where(u => u.Email == email)
                .Select(u => u.Id)
                .SingleAsync();
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var innerUow = new UnitOfWork(db);
        var racingUow = new RacingFirstSaveUnitOfWork(innerUow, () =>
        {
            // Commit a concurrent device using a separate DbContext scope to simulate another request winning the race
            using var winnerScope = factory.Services.CreateScope();
            var winnerDb = winnerScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var winner = new UserDevice
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Platform = EDevicePlatform.iOS,
                PushToken = pushToken,
                DeviceName = "Winner Device",
                LastSeenAt = DateTime.UtcNow.AddSeconds(-5)
            };
            winnerDb.UserDevices.Add(winner);
            winnerDb.SaveChanges();
            existingDeviceId = winner.Id;
        });

        existingDeviceId = Guid.Empty;
        var service = new DeviceService(racingUow, NullLogger<DeviceService>.Instance);

        var registered = await service.RegisterAsync(userId, new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = pushToken,
            DeviceName = "Retried Device"
        });

        registered.Id.Should().Be(existingDeviceId);
        registered.DeviceName.Should().Be("Retried Device");
        db.ChangeTracker.Entries<UserDevice>().Should().ContainSingle(e => e.Entity.Id == existingDeviceId);
        (await db.UserDevices.CountAsync(d => !d.IsDeleted && d.PushToken == pushToken)).Should().Be(1);
    }

    private sealed class RacingFirstSaveUnitOfWork(IUnitOfWork inner, Action onFirstSave) : IUnitOfWork
    {
        private bool _simulatedRace;

        public ILocationRepository Locations => inner.Locations;
        public IVehicleRepository Vehicles => inner.Vehicles;
        public ITransportNeedRepository TransportNeeds => inner.TransportNeeds;
        public ITransportOfferRepository TransportOffers => inner.TransportOffers;
        public ITransportRepository Transports => inner.Transports;
        public IChatMessageRepository ChatMessages => inner.ChatMessages;
        public INotificationRepository Notifications => inner.Notifications;
        public INotificationPreferenceRepository NotificationPreferences => inner.NotificationPreferences;
        public IUserDeviceRepository UserDevices => inner.UserDevices;
        public IReviewRepository Reviews => inner.Reviews;
        public IReportRepository Reports => inner.Reports;
        public IFaqRepository Faqs => inner.Faqs;
        public ISavedAlertRepository SavedAlerts => inner.SavedAlerts;
        public IUserBlockRepository UserBlocks => inner.UserBlocks;
        public IRefreshTokenRepository RefreshTokens => inner.RefreshTokens;
        public IUserRepository Users => inner.Users;
        public Schedule AddSchedule(Schedule schedule) => inner.AddSchedule(schedule);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (!_simulatedRace)
            {
                _simulatedRace = true;
                onFirstSave();
                throw new UniqueConstraintViolationException("IX_UserDevices_Active_PushToken", new InvalidOperationException("Simulated unique violation."));
            }

            return inner.SaveChangesAsync(cancellationToken);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
    }
}