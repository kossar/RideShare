using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.API.Configuration;
using RideShare.API.Hubs;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RideCheckInIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public RideCheckInIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _baseFactory = factory;
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTime utcNow) =>
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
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

    private (WebApplicationFactory<Program> Factory, MutableTimeProvider TimeProvider, RecordingPushNotificationSender PushSender)
        CreateConfiguredFactory()
    {
        var timeProvider = new MutableTimeProvider();
        var pushSender = new RecordingPushNotificationSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"ride_checkin_{Guid.NewGuid():N}");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(pushSender);
            });
        });
        return (factory, timeProvider, pushSender);
    }

    private static HubConnection CreateHubConnection(WebApplicationFactory<Program> factory, string token)
    {
        var server = factory.Server;
        return new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/rides"), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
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

    private static async Task<T> WaitForEventAsync<T>(
        ConcurrentQueue<T> queue,
        Func<T, bool> predicate,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (queue.FirstOrDefault(predicate) is { } match)
            {
                return match;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Timed out waiting for event of type {typeof(T).Name}.");
    }

    [Fact]
    public async Task CheckIn_EnforcesAuthWindowIdempotencySignalRPushAndTerminalReadOnlyGuards()
    {
        var (factory, timeProvider, pushSender) = CreateConfiguredFactory();
        using var _ = factory;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bystanderClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ci-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0001", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"ci-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0002", "Kati", "Kask");
        var bystanderToken = await RegisterAsync(factory, bystanderClient, $"ci-bys-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0003", "Peeter", "Puu");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        // Register Estonian push device for passenger so push localization is verified
        var deviceResp = await passengerClient.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = $"apns-checkin-{Guid.NewGuid():N}",
            DeviceName = "Kati iPhone",
            Locale = "et"
        });
        deviceResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Start SignalR connections for driver, passenger, and bystander
        await using var driverHub = CreateHubConnection(factory, driverToken);
        await using var passengerHub = CreateHubConnection(factory, passengerToken);
        await using var bystanderHub = CreateHubConnection(factory, bystanderToken);

        var driverCheckIns = new ConcurrentQueue<RideCheckInUpdatedEvent>();
        var passengerCheckIns = new ConcurrentQueue<RideCheckInUpdatedEvent>();
        var bystanderCheckIns = new ConcurrentQueue<RideCheckInUpdatedEvent>();
        var passengerNotifs = new ConcurrentQueue<NotificationModel>();

        driverHub.On<RideCheckInUpdatedEvent>(RidesHub.Events.RideCheckInUpdated, e => driverCheckIns.Enqueue(e));
        passengerHub.On<RideCheckInUpdatedEvent>(RidesHub.Events.RideCheckInUpdated, e => passengerCheckIns.Enqueue(e));
        bystanderHub.On<RideCheckInUpdatedEvent>(RidesHub.Events.RideCheckInUpdated, e => bystanderCheckIns.Enqueue(e));
        passengerHub.On<NotificationModel>(RidesHub.Events.NotificationCreated, n => passengerNotifs.Enqueue(n));

        await driverHub.StartAsync();
        await passengerHub.StartAsync();
        await bystanderHub.StartAsync();

        // Create ride departing 4 hours from now (initially outside 2-hour check-in window)
        var startAt = DateTime.UtcNow.AddHours(4);
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111CHK" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var reqResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Submitted match -> 409 Conflict
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Accept match
        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Unauthenticated -> 401
        (await anonClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Non-existent transport -> 404
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{Guid.NewGuid()}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Non-participant bystander -> 403
        (await bystanderClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Validation failures -> 400
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "None"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay",
            DelayMinutes = 15
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "RunningLate",
            DelayMinutes = 61
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Before 2-hour window -> 409 Conflict and CanCheckIn == false
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var beforeWindowDto = await (await driverClient.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        beforeWindowDto!.CanCheckIn.Should().BeFalse();

        // Advance clock into ride-day window (1 hour before StartAt)
        timeProvider.SetUtcNow(startAt.AddHours(-1));

        var scheduleInWindow = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=upcoming"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        scheduleInWindow!.Items.Should().ContainSingle(i => i.Id == match.Id && i.CanCheckIn);

        // Driver taps "Running late" (+15 min) with Idempotency-Key
        var idemKey = $"checkin-{Guid.NewGuid():N}";
        using var driverReq1 = new HttpRequestMessage(HttpMethod.Post, $"api/v1/Transports/{match.Id}/check-in")
        {
            Content = JsonContent.Create(new CheckInTransportRequest
            {
                Status = "RunningLate",
                DelayMinutes = 15
            })
        };
        driverReq1.Headers.Add(IdempotencyHeaders.Key, idemKey);
        var driverCheckInResp = await driverClient.SendAsync(driverReq1);
        driverCheckInResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterDriverCheckIn = await driverCheckInResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        afterDriverCheckIn!.CanCheckIn.Should().BeTrue();
        afterDriverCheckIn.DriverCheckIn!.Status.Should().Be("RunningLate");
        afterDriverCheckIn.DriverCheckIn.DelayMinutes.Should().Be(15);
        afterDriverCheckIn.DriverCheckIn.UpdatedAtUtc.Should().NotBeNull();
        afterDriverCheckIn.PassengerCheckIn!.Status.Should().Be("None");

        // Replay same Idempotency-Key -> replays response without duplicate push
        using var driverReplayReq = new HttpRequestMessage(HttpMethod.Post, $"api/v1/Transports/{match.Id}/check-in")
        {
            Content = JsonContent.Create(new CheckInTransportRequest
            {
                Status = "RunningLate",
                DelayMinutes = 15
            })
        };
        driverReplayReq.Headers.Add(IdempotencyHeaders.Key, idemKey);
        var replayResp = await driverClient.SendAsync(driverReplayReq);
        replayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        replayResp.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var replayedVals).Should().BeTrue();
        replayedVals!.Should().ContainSingle("true");

        // Conflicting payload with same Idempotency-Key -> 409
        using var conflictReplayReq = new HttpRequestMessage(HttpMethod.Post, $"api/v1/Transports/{match.Id}/check-in")
        {
            Content = JsonContent.Create(new CheckInTransportRequest
            {
                Status = "ArrivedAtPickup"
            })
        };
        conflictReplayReq.Headers.Add(IdempotencyHeaders.Key, idemKey);
        (await driverClient.SendAsync(conflictReplayReq)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Verify SignalR RideCheckInUpdated received by driver & passenger, NOT bystander
        var passengerEvt = await WaitForEventAsync(
            passengerCheckIns,
            e => e.TransportId == match.Id && e.ParticipantRole == "Driver" && e.Status == "RunningLate");
        passengerEvt.DelayMinutes.Should().Be(15);
        await WaitForEventAsync(
            driverCheckIns,
            e => e.TransportId == match.Id && e.ParticipantRole == "Driver" && e.Status == "RunningLate");
        bystanderCheckIns.Should().BeEmpty();

        // Verify localized Estonian push notification + in-app notification created for passenger
        var notif = await WaitForEventAsync(
            passengerNotifs,
            n => n.Type == "RideUpdated" && n.RelatedTransportId == match.Id);
        notif.TemplateKey.Should().Be("notification.rideCheckInUpdated");

        var pushes = pushSender.Sent
            .Where(p => p.RelatedTransportId == match.Id && p.TemplateKey == "notification.rideCheckInUpdated")
            .ToList();
        pushes.Should().ContainSingle();
        pushes[0].Title.Should().Contain("Juht hilineb ~15 min");

        // Passenger independently checks in as ArrivedAtPickup -> driver check-in remains intact
        var passengerResp = await passengerClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "ArrivedAtPickup"
        });
        passengerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterBoth = await passengerResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        afterBoth!.DriverCheckIn!.Status.Should().Be("RunningLate");
        afterBoth.DriverCheckIn.DelayMinutes.Should().Be(15);
        afterBoth.PassengerCheckIn!.Status.Should().Be("ArrivedAtPickup");

        // Schedule reflects both check-ins
        var scheduleAfter = await (await driverClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=upcoming"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        var schedItem = scheduleAfter!.Items.Should().ContainSingle(i => i.Id == match.Id).Subject;
        schedItem.DriverCheckIn!.Status.Should().Be("RunningLate");
        schedItem.PassengerCheckIn!.Status.Should().Be("ArrivedAtPickup");

        // Complete ride -> check-in becomes read-only (409 Conflict and CanCheckIn == false)
        timeProvider.SetUtcNow(startAt.AddMinutes(5));
        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await passengerClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var completedDto = await (await passengerClient.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        completedDto!.CanConfirmAttendance.Should().BeFalse();
        completedDto.CanCheckIn.Should().BeFalse();
        completedDto.DriverCheckIn!.Status.Should().Be("RunningLate");
        completedDto.PassengerCheckIn!.Status.Should().Be("ArrivedAtPickup");
    }

    [Fact]
    public async Task CheckIn_IsRejectedAfterGraceCutoffAndCancellation()
    {
        var (factory, timeProvider, _) = CreateConfiguredFactory();
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ci2-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0011", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"ci2-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0012", "Kati", "Kask");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var startAt = DateTime.UtcNow.AddHours(3);
        var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222CHK" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match1 = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Cancelled match -> 409 Conflict
        timeProvider.SetUtcNow(startAt.AddMinutes(-90));
        (await passengerClient.PostAsJsonAsync($"api/v1/Transports/{match1.Id}/cancel", new CancelTransportRequest { Reason = "Cancelled" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match1.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Second match past +6h grace cutoff -> 409 Conflict and CanCheckIn == false
        timeProvider.SetUtcNow(DateTime.UtcNow);
        var match2 = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        timeProvider.SetUtcNow(startAt.AddHours(6).AddMinutes(1));
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match2.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var expiredWindowDto = await (await driverClient.GetAsync($"api/v1/Transports/{match2.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        expiredWindowDto!.CanConfirmAttendance.Should().BeFalse();
        expiredWindowDto.CanCheckIn.Should().BeFalse();
    }

    [Fact]
    public async Task AttendanceConfirmation_24HourWindow_BroadcastsAndAllowsTransitionToRideDayCheckIn()
    {
        var (factory, timeProvider, pushSender) = CreateConfiguredFactory();
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"conf-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0021", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"conf-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0022", "Kati", "Kask");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        await passengerClient.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = $"apns-confirm-{Guid.NewGuid():N}",
            DeviceName = "Kati iPhone",
            Locale = "et"
        });

        await using var passengerHub = CreateHubConnection(factory, passengerToken);
        var passengerCheckIns = new ConcurrentQueue<RideCheckInUpdatedEvent>();
        passengerHub.On<RideCheckInUpdatedEvent>(RidesHub.Events.RideCheckInUpdated, e => passengerCheckIns.Enqueue(e));
        await passengerHub.StartAsync();

        // Ride departing 30 hours from now (outside both 24h confirmation and 2h check-in windows)
        var startAt = DateTime.UtcNow.AddHours(30);
        var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "333CNF" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // > 24h before departure -> Confirmed rejected, both flags false
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "Confirmed"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var before24h = await (await driverClient.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        before24h!.CanConfirmAttendance.Should().BeFalse();
        before24h.CanCheckIn.Should().BeFalse();

        // Advance to T-12h: inside 24h confirmation window, outside 2h ride-day check-in window
        timeProvider.SetUtcNow(startAt.AddHours(-12));

        var scheduleAt12h = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=upcoming"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        scheduleAt12h!.Items.Should().ContainSingle(i =>
            i.Id == match.Id && i.CanConfirmAttendance && !i.CanCheckIn);

        // Ride-day status still rejected at T-12h
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Driver confirms attendance at T-12h
        var confirmResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "Confirmed"
        });
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterDriverConfirm = await confirmResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        afterDriverConfirm!.CanConfirmAttendance.Should().BeTrue();
        afterDriverConfirm.CanCheckIn.Should().BeFalse();
        afterDriverConfirm.DriverCheckIn!.Status.Should().Be("Confirmed");
        afterDriverConfirm.PassengerCheckIn!.Status.Should().Be("None");

        // Verify SignalR event & Estonian push notification for Confirmed
        await WaitForEventAsync(
            passengerCheckIns,
            e => e.TransportId == match.Id && e.ParticipantRole == "Driver" && e.Status == "Confirmed");

        var confirmPush = pushSender.Sent
            .Single(p => p.RelatedTransportId == match.Id && p.TemplateKey == "notification.rideCheckInUpdated");
        confirmPush.Title.Should().Contain("Juht kinnitas osalemise");

        // Advance into 2-hour window (T-1h) -> driver transitions from Confirmed to OnTheWay
        timeProvider.SetUtcNow(startAt.AddHours(-1));

        var onTheWayResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "OnTheWay"
        });
        onTheWayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterOnTheWay = await onTheWayResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        afterOnTheWay!.CanConfirmAttendance.Should().BeTrue();
        afterOnTheWay.CanCheckIn.Should().BeTrue();
        afterOnTheWay.DriverCheckIn!.Status.Should().Be("OnTheWay");

        // Past +6h grace cutoff -> Confirmed rejected and flags false
        timeProvider.SetUtcNow(startAt.AddHours(6).AddMinutes(1));
        (await passengerClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/check-in", new CheckInTransportRequest
        {
            Status = "Confirmed"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}