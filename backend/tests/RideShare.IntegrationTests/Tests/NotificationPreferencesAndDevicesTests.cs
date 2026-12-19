using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.API.Configuration;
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
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public partial class NotificationPreferencesAndDevicesTests : IClassFixture<RideShareWebApplicationFactory>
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
        WebApplicationFactory<Program> factory,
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
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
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

        var tokenA = await RegisterAsync(factory, userA, $"deva-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0001", "Anna", "Aas");
        var tokenB = await RegisterAsync(factory, userB, $"devb-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0002", "Bruno", "Birk");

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

        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "+372 5400 0011", "Kati", "Kask");
        var driverToken = await RegisterAsync(factory, driver, driverEmail, "+372 5400 0012", "Peeter", "Puu");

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

        // Default preferences have all 10 notification types enabled across all 3 channels
        var initialPrefs = await (await passenger.GetAsync("api/v1/Notifications/preferences"))
            .Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        initialPrefs!.Preferences.Should().HaveCount(10);
        initialPrefs.Preferences.Should().Contain(p => p.Type == nameof(ENotificationType.DepartureReminder));
        initialPrefs.DepartureReminderMinutes.Should().Equal([1440, 60]);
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
            AcceptedPaymentMethods = ["Cash"],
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
        var tokenJwt = await RegisterAsync(factory, client, email, "+372 5400 0099", "Mari", "Mets");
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

    [Fact]
    public async Task UpdatePreferences_RecoversWithRealEfCoreChangeTracker_WhenUniqueConstraintViolationOccurs()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"pref-race-{Guid.NewGuid():N}@rideshare.ee";
        var tokenJwt = await RegisterAsync(factory, client, email, "+372 5400 0098", "Tarmo", "Tamm");
        tokenJwt.Should().NotBeNullOrEmpty();

        Guid userId;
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
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        Guid winnerOfferPrefId = Guid.Empty;
        Guid winnerMatchAcceptedPrefId = Guid.Empty;

        var racingUow = new RacingFirstSaveUnitOfWork(
            innerUow,
            () =>
            {
                // Commit concurrent preference rows using a separate DbContext scope to simulate another request winning the race
                using var winnerScope = factory.Services.CreateScope();
                var winnerDb = winnerScope.ServiceProvider.GetRequiredService<AppDbContext>();
                var winnerOfferPref = new UserNotificationPreference
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    NotificationType = ENotificationType.OfferReceived,
                    EmailEnabled = true,
                    PushEnabled = false,
                    InAppEnabled = true
                };
                var winnerMatchPref = new UserNotificationPreference
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    NotificationType = ENotificationType.MatchAccepted,
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                };
                winnerDb.UserNotificationPreferences.AddRange(winnerOfferPref, winnerMatchPref);
                winnerDb.SaveChanges();
                winnerOfferPrefId = winnerOfferPref.Id;
                winnerMatchAcceptedPrefId = winnerMatchPref.Id;
            },
            "IX_UserNotificationPreferences_Active_User_Type");

        var service = new NotificationService(racingUow, emailSender, NullLogger<NotificationService>.Instance);

        var response = await service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                },
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.ChatMessageReceived),
                    EmailEnabled = false,
                    PushEnabled = false,
                    InAppEnabled = true
                }
            ]
        });

        var offerPref = response.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived));
        offerPref.EmailEnabled.Should().BeFalse();
        offerPref.PushEnabled.Should().BeTrue();
        offerPref.InAppEnabled.Should().BeFalse();

        var chatPref = response.Preferences.Single(p => p.Type == nameof(ENotificationType.ChatMessageReceived));
        chatPref.EmailEnabled.Should().BeFalse();
        chatPref.PushEnabled.Should().BeFalse();
        chatPref.InAppEnabled.Should().BeTrue();

        var matchPref = response.Preferences.Single(p => p.Type == nameof(ENotificationType.MatchAccepted));
        matchPref.EmailEnabled.Should().BeFalse();
        matchPref.PushEnabled.Should().BeTrue();
        matchPref.InAppEnabled.Should().BeFalse();

        var trackedEntries = db.ChangeTracker.Entries<UserNotificationPreference>().ToList();
        trackedEntries.Should().HaveCount(3);
        trackedEntries.Should().OnlyContain(e => e.State == EntityState.Unchanged);
        trackedEntries.Select(e => e.Entity.Id).Should().Contain([winnerOfferPrefId, winnerMatchAcceptedPrefId]);

        (await db.UserNotificationPreferences.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.NotificationType == ENotificationType.OfferReceived))
            .Should().Be(1);
        (await db.UserNotificationPreferences.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.NotificationType == ENotificationType.ChatMessageReceived))
            .Should().Be(1);
        (await db.UserNotificationPreferences.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.NotificationType == ENotificationType.MatchAccepted))
            .Should().Be(1);
    }

    [Fact]
    public async Task UpdatePreferences_WhenDepartureReminderUpdateFails_RollsBackPreferenceChangesAtomically()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"pref-tx-rollback-{Guid.NewGuid():N}@rideshare.ee";
        var tokenJwt = await RegisterAsync(factory, client, email, "+372 5400 0096", "Marek", "Meri");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenJwt);

        // Seed initial channel preference and departure reminder lead times via HTTP (verifies both relational and non-relational save paths).
        var seedResp = await client.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [1440, 60]
        });
        seedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var seededPrefs = await (await client.GetAsync("api/v1/Notifications/preferences"))
            .Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        seededPrefs!.DepartureReminderMinutes.Should().Equal([1440, 60]);

        Guid userId;
        bool isRelational;
        using (var setupScope = factory.Services.CreateScope())
        {
            var setupDb = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            isRelational = setupDb.Database.IsRelational();
            userId = await setupDb.Users
                .Where(u => u.Email == email)
                .Select(u => u.Id)
                .SingleAsync();
        }

        // Simulate a failure while updating User.DepartureReminderMinutes after UserNotificationPreference upserts.
        using (var failScope = factory.Services.CreateScope())
        {
            var db = failScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var realUow = new UnitOfWork(db);
            var failingUow = new FailingDepartureReminderUnitOfWork(realUow);
            var emailSender = failScope.ServiceProvider.GetRequiredService<IEmailSender>();
            var service = new NotificationService(failingUow, emailSender, NullLogger<NotificationService>.Instance);

            var act = () => service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
            {
                Preferences =
                [
                    new NotificationPreferenceItemRequest
                    {
                        Type = nameof(ENotificationType.OfferReceived),
                        EmailEnabled = false,
                        PushEnabled = false,
                        InAppEnabled = false
                    },
                    new NotificationPreferenceItemRequest
                    {
                        Type = nameof(ENotificationType.ChatMessageReceived),
                        EmailEnabled = false,
                        PushEnabled = false,
                        InAppEnabled = true
                    }
                ],
                DepartureReminderMinutes = [30]
            });

            await act.Should().ThrowAsync<InvalidOperationException>();
        }

        using (var verifyScope = factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rawReminder = await verifyDb.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.DepartureReminderMinutes)
                .SingleAsync();
            rawReminder.Should().Be("1440,60");

            if (isRelational)
            {
                var persistedPrefs = await verifyDb.UserNotificationPreferences
                    .AsNoTracking()
                    .Where(p => !p.IsDeleted && p.UserId == userId)
                    .ToListAsync();
                persistedPrefs.Should().ContainSingle(p => p.NotificationType == ENotificationType.OfferReceived);
                persistedPrefs.Single().EmailEnabled.Should().BeTrue();
                persistedPrefs.Single().PushEnabled.Should().BeTrue();
                persistedPrefs.Single().InAppEnabled.Should().BeTrue();
                persistedPrefs.Should().NotContain(p => p.NotificationType == ENotificationType.ChatMessageReceived);
            }
        }

        // Subsequent valid update succeeds and persists both channel preferences and departure reminder minutes.
        var updateResp = await client.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [120, 30]
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var finalPrefs = await (await client.GetAsync("api/v1/Notifications/preferences"))
            .Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        finalPrefs!.DepartureReminderMinutes.Should().Equal([120, 30]);
        finalPrefs.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived)).EmailEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task UpdatePreferences_ParallelHttpRequests_SucceedWithout500()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var setupClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"pref-parallel-{Guid.NewGuid():N}@rideshare.ee";
        var tokenJwt = await RegisterAsync(factory, setupClient, email, "+372 5400 0097", "Liis", "Lepp");

        bool isPostgres;
        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            isPostgres = db.Database.IsNpgsql();
            userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        }

        var payloads = new[]
        {
            new UpdateNotificationPreferencesRequest
            {
                Preferences =
                [
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.OfferReceived), EmailEnabled = false, PushEnabled = true, InAppEnabled = true }
                ]
            },
            new UpdateNotificationPreferencesRequest
            {
                Preferences =
                [
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.OfferReceived), EmailEnabled = true, PushEnabled = false, InAppEnabled = true },
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.ChatMessageReceived), EmailEnabled = false, PushEnabled = true, InAppEnabled = true }
                ]
            },
            new UpdateNotificationPreferencesRequest
            {
                Preferences =
                [
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.OfferReceived), EmailEnabled = false, PushEnabled = false, InAppEnabled = true },
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.ChatMessageReceived), EmailEnabled = true, PushEnabled = false, InAppEnabled = false }
                ]
            },
            new UpdateNotificationPreferencesRequest
            {
                Preferences =
                [
                    new NotificationPreferenceItemRequest { Type = nameof(ENotificationType.OfferReceived), EmailEnabled = true, PushEnabled = true, InAppEnabled = false }
                ]
            }
        };

        var clients = payloads.Select(_ =>
        {
            var c = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenJwt);
            return c;
        }).ToArray();

        try
        {
            HttpResponseMessage[] responses;
            if (isPostgres)
            {
                responses = await Task.WhenAll(
                    payloads.Select((payload, i) => clients[i].PutAsJsonAsync("api/v1/Notifications/preferences", payload)));
            }
            else
            {
                var list = new List<HttpResponseMessage>(payloads.Length);
                for (var i = 0; i < payloads.Length; i++)
                {
                    list.Add(await clients[i].PutAsJsonAsync("api/v1/Notifications/preferences", payloads[i]));
                }

                responses = list.ToArray();
            }

            responses.Should().AllSatisfy(r => r.StatusCode.Should().Be(HttpStatusCode.OK));

            var getResp = await clients[0].GetAsync("api/v1/Notifications/preferences");
            getResp.StatusCode.Should().Be(HttpStatusCode.OK);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await verifyDb.UserNotificationPreferences.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.NotificationType == ENotificationType.OfferReceived))
                .Should().Be(1);
            (await verifyDb.UserNotificationPreferences.CountAsync(p => !p.IsDeleted && p.UserId == userId && p.NotificationType == ENotificationType.ChatMessageReceived))
                .Should().Be(1);
        }
        finally
        {
            foreach (var c in clients)
            {
                c.Dispose();
            }
        }
    }

    [GeneratedRegex(@"https?://\S+/identity/reset-password\?\S+")]
    private static partial Regex ResetUrlRegex();

    [Fact]
    public async Task SessionRevocations_PasswordChangesResets_AndLockouts_DeactivateUserDevicesAndStopPushDispatches()
    {
        var (factory, emailRecorder, pushRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var client1 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var client2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var client3 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var userEmail = $"devrev-{Guid.NewGuid():N}@rideshare.ee";
        var adminEmail = $"devrev-admin-{Guid.NewGuid():N}@rideshare.ee";

        var regResp = await client1.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = userEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Kati",
            LastName = "Kask",
            DeviceName = "Phone 1"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1 = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        var login2Resp = await client2.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = userEmail,
            Password = "Password1!",
            DeviceName = "Tablet 2"
        });
        login2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2 = (await login2Resp.Content.ReadFromJsonAsync<JwtResponse>())!;

        var login3Resp = await client3.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = userEmail,
            Password = "Password1!",
            DeviceName = "Phone 3"
        });
        login3Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session3 = (await login3Resp.Content.ReadFromJsonAsync<JwtResponse>())!;

        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1.Token);
        client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2.Token);
        client3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session3.Token);

        var push1 = $"push-1-{Guid.NewGuid():N}";
        var push2 = $"push-2-{Guid.NewGuid():N}";
        var push3 = $"push-3-{Guid.NewGuid():N}";
        var pushLegacy = $"push-legacy-{Guid.NewGuid():N}";

        (await client1.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "iOS", PushToken = push1, DeviceName = "Phone 1" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client2.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "Android", PushToken = push2, DeviceName = "Tablet 2" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client3.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "iOS", PushToken = push3, DeviceName = "Phone 3" })).StatusCode.Should().Be(HttpStatusCode.OK);

        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = await db.Users.Where(u => u.Email == userEmail).Select(u => u.Id).SingleAsync();
            db.UserDevices.Add(new UserDevice
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SessionFamilyId = null,
                Platform = EDevicePlatform.Web,
                PushToken = pushLegacy,
                DeviceName = "Legacy Browser",
                LastSeenAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        async Task<List<string>> DispatchNotificationAndCollectTokensAsync(string title)
        {
            var beforeCount = pushRecorder.Sent.Count;
            using var scope = factory.Services.CreateScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            await notificationService.NotifyAsync(userId, ENotificationType.OfferReceived, title, "Test push body");
            return pushRecorder.Sent.Skip(beforeCount).Where(p => p.UserId == userId).Select(p => p.PushToken).ToList();
        }

        // All 4 devices initially receive pushes
        (await DispatchNotificationAndCollectTokensAsync("Before revocations"))
            .Should().BeEquivalentTo([push1, push2, push3, pushLegacy]);

        // 1. RevokeSessionAsync (Session 3) -> only push3 stops receiving pushes
        var session3Id = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler()
            .ReadJwtToken(session3.Token)
            .Claims.First(c => c.Type == IdentityExtensions.SessionIdClaimType).Value;
        (await client1.DeleteAsync($"api/v1/Account/Sessions/{session3Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await DispatchNotificationAndCollectTokensAsync("After RevokeSession(3)"))
            .Should().BeEquivalentTo([push1, push2, pushLegacy]);

        // 2. RevokeOtherSessionsAsync from Session 1 -> push2 & pushLegacy are soft-deleted, only push1 stays active
        (await client1.DeleteAsync("api/v1/Account/Sessions")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DispatchNotificationAndCollectTokensAsync("After RevokeOtherSessions(1)"))
            .Should().BeEquivalentTo([push1]);

        // 3. LogoutAsync from Session 1 -> push1 stops receiving pushes
        (await client1.PostAsJsonAsync("api/v1/Account/Logout", new LogoutRequest { RefreshToken = session1.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DispatchNotificationAndCollectTokensAsync("After Logout(1)"))
            .Should().BeEmpty();

        // 4. ChangePasswordAsync -> soft-deletes registered devices
        var login4Resp = await client1.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = userEmail, Password = "Password1!" });
        login4Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session4 = (await login4Resp.Content.ReadFromJsonAsync<JwtResponse>())!;
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session4.Token);
        var push4 = $"push-4-{Guid.NewGuid():N}";
        (await client1.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "Android", PushToken = push4 })).StatusCode.Should().Be(HttpStatusCode.OK);

        var chgResp = await client1.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "Password2!",
            ConfirmNewPassword = "Password2!"
        });
        chgResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sessionAfterChg = (await chgResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        (await DispatchNotificationAndCollectTokensAsync("After ChangePassword")).Should().BeEmpty();

        // 5. ResetPasswordAsync -> soft-deletes registered devices
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sessionAfterChg.Token);
        var push5 = $"push-5-{Guid.NewGuid():N}";
        (await client1.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "iOS", PushToken = push5 })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client1.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest { Email = userEmail }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var resetEmail = emailRecorder.Sent.Last(e => e.ToEmail == userEmail && e.Body.Contains("/identity/reset-password?", StringComparison.Ordinal));
        var resetQuery = QueryHelpers.ParseQuery(new Uri(ResetUrlRegex().Match(resetEmail.Body).Value).Query);
        (await client1.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = resetQuery["email"].ToString(),
            Token = resetQuery["token"].ToString(),
            NewPassword = "Password3!",
            ConfirmNewPassword = "Password3!"
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DispatchNotificationAndCollectTokensAsync("After ResetPassword")).Should().BeEmpty();

        // 6. Admin LockUser -> soft-deletes registered devices (and stays inactive even after unlock)
        var adminReg = await adminClient.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = adminEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Admin",
            LastName = "User"
        });
        adminReg.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            await userManager.AddToRoleAsync(adminUser!, "Admin");
        }
        var adminLogin = await (await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = adminEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminLogin!.Token);

        var session6 = await (await client1.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = userEmail, Password = "Password3!" }))
            .Content.ReadFromJsonAsync<JwtResponse>();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session6!.Token);
        var push6 = $"push-6-{Guid.NewGuid():N}";
        (await client1.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "Android", PushToken = push6 })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await adminClient.PostAsync($"api/v1/Admin/users/{userId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DispatchNotificationAndCollectTokensAsync("After Admin Lock")).Should().BeEmpty();

        (await adminClient.PostAsync($"api/v1/Admin/users/{userId}/unlock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DispatchNotificationAndCollectTokensAsync("After Admin Unlock")).Should().BeEmpty();

        // 7. Unauthenticated failed-login lockout (5x wrong password) -> does NOT soft-delete registered devices
        var session7 = await (await client1.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = userEmail, Password = "Password3!" }))
            .Content.ReadFromJsonAsync<JwtResponse>();
        client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session7!.Token);
        var push7 = $"push-7-{Guid.NewGuid():N}";
        (await client1.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest { Platform = "iOS", PushToken = push7 })).StatusCode.Should().Be(HttpStatusCode.OK);

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        HttpStatusCode lastLoginStatus = HttpStatusCode.OK;
        for (var i = 0; i < 5; i++)
        {
            var attempt = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = userEmail, Password = "WrongPassword99!" });
            lastLoginStatus = attempt.StatusCode;
        }
        lastLoginStatus.Should().Be(HttpStatusCode.Locked);
        (await DispatchNotificationAndCollectTokensAsync("After Failed Login Lockout")).Should().BeEmpty();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeDevices = await db.UserDevices
                .Where(d => d.UserId == userId && !d.IsDeleted)
                .ToListAsync();
            activeDevices.Should().ContainSingle(d => d.PushToken == push7);
        }
    }

    private sealed class RacingFirstSaveUnitOfWork(
        IUnitOfWork inner,
        Action onFirstSave,
        string constraintName = "IX_UserDevices_Active_PushToken") : IUnitOfWork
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
        public IDepartureReminderLogRepository DepartureReminderLogs => inner.DepartureReminderLogs;
        public ITripShareRepository TripShares => inner.TripShares;
        public IUserDeviceRepository UserDevices => inner.UserDevices;
        public IReviewRepository Reviews => inner.Reviews;
        public IReportRepository Reports => inner.Reports;
        public IFaqRepository Faqs => inner.Faqs;
        public ISavedAlertRepository SavedAlerts => inner.SavedAlerts;
        public IUserBlockRepository UserBlocks => inner.UserBlocks;
        public IRefreshTokenRepository RefreshTokens => inner.RefreshTokens;
        public IUserRepository Users => inner.Users;
        public Schedule AddSchedule(Schedule schedule) => inner.AddSchedule(schedule);
        public void Detach(object entity) => inner.Detach(entity);
        public void ClearChangeTracker() => inner.ClearChangeTracker();

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (!_simulatedRace)
            {
                _simulatedRace = true;
                onFirstSave();
                throw new UniqueConstraintViolationException(constraintName, new InvalidOperationException("Simulated unique violation."));
            }

            return inner.SaveChangesAsync(cancellationToken);
        }

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
    }

    private sealed class FailingDepartureReminderUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        private readonly FailingDepartureReminderPreferenceRepository _preferenceRepository = new(inner.NotificationPreferences);

        public ILocationRepository Locations => inner.Locations;
        public IVehicleRepository Vehicles => inner.Vehicles;
        public ITransportNeedRepository TransportNeeds => inner.TransportNeeds;
        public ITransportOfferRepository TransportOffers => inner.TransportOffers;
        public ITransportRepository Transports => inner.Transports;
        public IChatMessageRepository ChatMessages => inner.ChatMessages;
        public INotificationRepository Notifications => inner.Notifications;
        public INotificationPreferenceRepository NotificationPreferences => _preferenceRepository;
        public IDepartureReminderLogRepository DepartureReminderLogs => inner.DepartureReminderLogs;
        public ITripShareRepository TripShares => inner.TripShares;
        public IUserDeviceRepository UserDevices => inner.UserDevices;
        public IReviewRepository Reviews => inner.Reviews;
        public IReportRepository Reports => inner.Reports;
        public IFaqRepository Faqs => inner.Faqs;
        public ISavedAlertRepository SavedAlerts => inner.SavedAlerts;
        public IUserBlockRepository UserBlocks => inner.UserBlocks;
        public IRefreshTokenRepository RefreshTokens => inner.RefreshTokens;
        public IUserRepository Users => inner.Users;
        public Schedule AddSchedule(Schedule schedule) => inner.AddSchedule(schedule);
        public void Detach(object entity) => inner.Detach(entity);
        public void ClearChangeTracker() => inner.ClearChangeTracker();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);

        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
    }

    private sealed class FailingDepartureReminderPreferenceRepository(INotificationPreferenceRepository inner)
        : INotificationPreferenceRepository
    {
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.GetAllForUserReadOnlyAsync(userId, cancellationToken);

        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.GetAllForUserForUpdateAsync(userId, cancellationToken);

        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) =>
            inner.GetEffectivePreferenceAsync(userId, type, cancellationToken);

        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, ENotificationType type, CancellationToken cancellationToken = default) =>
            inner.GetEffectivePreferencesAsync(userIds, type, cancellationToken);

        public UserNotificationPreference Add(UserNotificationPreference preference) =>
            inner.Add(preference);

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
            inner.SoftDeleteByUserIdAsync(userId, deletedAtUtc, cancellationToken);

        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.GetDepartureReminderMinutesRawAsync(userId, cancellationToken);

        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serializedMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated failure updating DepartureReminderMinutes.");
    }
}