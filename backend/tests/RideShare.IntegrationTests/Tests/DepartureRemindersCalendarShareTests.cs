using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class DepartureRemindersCalendarShareTests : IClassFixture<RideShareWebApplicationFactory>
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly RideShareWebApplicationFactory _baseFactory;

    public DepartureRemindersCalendarShareTests(RideShareWebApplicationFactory factory)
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

    private sealed class RecordingPushSender : IPushNotificationSender
    {
        public ConcurrentQueue<PushNotificationMessage> Sent { get; } = new();

        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender EmailSender, RecordingPushSender PushSender)
        CreateFactoryWithRecorders()
    {
        var emailSender = new RecordingEmailSender();
        var pushSender = new RecordingPushSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailSender);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(pushSender);
            });
        });
        return (factory, emailSender, pushSender);
    }

    private static async Task<JwtResponse> RegisterAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName,
        string lastName,
        string phone)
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
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
    }

    private static async Task<(Guid OfferId, Guid MatchId)> CreateAcceptedRideAsync(
        HttpClient driverClient,
        HttpClient passengerClient,
        DateTime startAtUtc)
    {
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru väljak 1",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 1",
                Latitude = 58.378,
                Longitude = 26.729
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "777XYZ"
            },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAtUtc
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var reqResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        var acceptResp = await driverClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        return (offer.Id, match.Id);
    }

    [Fact]
    public async Task DepartureReminders_SendIdempotent24h1hAndCustomReminders_RespectingChannelsAndUserStatus()
    {
        var (factory, emailSender, pushSender) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var deletedPassenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var deletedEmail = $"rem-del-{Guid.NewGuid():N}@rideshare.ee";
        var driverAuth = await RegisterAsync(factory, driver, $"rem-drv-{Guid.NewGuid():N}@rideshare.ee", "Marten", "Mägi", "+372 5111 0001");
        var passengerAuth = await RegisterAsync(factory, passenger, $"rem-pas-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp", "+372 5111 0002");
        var deletedAuth = await RegisterAsync(factory, deletedPassenger, deletedEmail, "Kalle", "Kivi", "+372 5111 0003");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerAuth.Token);
        deletedPassenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", deletedAuth.Token);

        // Register push device for passenger
        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = $"fcm-rem-{Guid.NewGuid():N}",
            DeviceName = "Liis Phone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger configures custom lead time 180m (3h) + 60m (1h), and keeps DepartureReminder channels enabled
        var prefsResp = await passenger.PutAsJsonAsync("api/v1/Notifications/preferences", new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [180, 60]
        });
        prefsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedPrefs = await prefsResp.Content.ReadFromJsonAsync<NotificationPreferencesResponse>();
        updatedPrefs!.DepartureReminderMinutes.Should().Equal([180, 60]);

        // Ride A: ~23h 50m away -> driver (default [1440, 60]) gets 24h reminder; passenger ([180, 60]) does NOT yet
        var (_, match24hId) = await CreateAcceptedRideAsync(driver, passenger, DateTime.UtcNow.AddHours(23).AddMinutes(50));

        // Ride B: ~2h 50m away -> passenger ([180, 60]) gets 3h reminder; driver ([1440, 60]) skipped because 24h is stale and 1h not due
        var (_, match3hId) = await CreateAcceptedRideAsync(driver, passenger, DateTime.UtcNow.AddHours(2).AddMinutes(50));

        // Ride C: ~45m away -> both driver and passenger get 1h reminder
        var (offerCId, match1hId) = await CreateAcceptedRideAsync(driver, passenger, DateTime.UtcNow.AddMinutes(45));

        // Ride D: Submitted (unaccepted) 45m away -> NO reminder
        var unacceptedOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "333AAA" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddMinutes(45)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();
        (await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{unacceptedOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 10m })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Ride E: Accepted sibling match on offerC with locked/deleted user -> locked user skipped, driver still notified
        var delReqResp = await deletedPassenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerCId}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m });
        delReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchLockedId = (await delReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!.Id;
        (await driver.PostAsync($"api/v1/Transports/{matchLockedId}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var lockScope = factory.Services.CreateScope())
        {
            var db = lockScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var delUser = await db.Users.SingleAsync(u => u.Email == deletedEmail);
            delUser.LockoutEnd = DateTimeOffset.UtcNow.AddDays(5);
            await db.SaveChangesAsync();
        }

        // Clear setup emails/pushes (registration verification, match accepted) before running reminder sweep
        while (emailSender.Sent.TryDequeue(out _)) { }
        while (pushSender.Sent.TryDequeue(out _)) { }

        // Run background sweep via DepartureReminderBackgroundService
        var worker = factory.Services.GetServices<IHostedService>().OfType<DepartureReminderBackgroundService>().Single();
        var dispatched = await worker.RunSweepOnceAsync();
        dispatched.Should().Be(5); // match24h(driver) + match3h(passenger) + match1h(driver+passenger) + matchLocked(driver only)

        // Running a second sweep immediately must be completely idempotent (0 new sends)
        var secondSweep = await worker.RunSweepOnceAsync();
        secondSweep.Should().Be(0);

        // Verify notifications in passenger's inbox
        var passengerNotifs = await (await passenger.GetAsync("api/v1/Notifications?page=1&pageSize=20"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        var passengerReminders = passengerNotifs!.Items
            .Where(n => n.Type == nameof(ENotificationType.DepartureReminder))
            .ToList();
        passengerReminders.Should().HaveCount(2);
        passengerReminders.Select(n => n.RelatedTransportId).Should().BeEquivalentTo([match3hId, match1hId]);

        // Verify email and push were delivered for passenger's DepartureReminder
        emailSender.Sent.Count(m => m.ToEmail.StartsWith("rem-pas-", StringComparison.Ordinal)).Should().Be(2);
        pushSender.Sent.Count(p => p.NotificationType == nameof(ENotificationType.DepartureReminder)).Should().Be(2);

        // Verify driver notifications
        var driverNotifs = await (await driver.GetAsync("api/v1/Notifications?page=1&pageSize=20"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        var driverReminders = driverNotifs!.Items
            .Where(n => n.Type == nameof(ENotificationType.DepartureReminder))
            .ToList();
        driverReminders.Should().HaveCount(3);
        driverReminders.Select(n => n.RelatedTransportId).Should().BeEquivalentTo([match24hId, match1hId, matchLockedId]);

        // 24-hour reminder links to /my-schedule and prompts attendance confirmation
        var driver24hReminder = driverReminders.Single(n => n.RelatedTransportId == match24hId);
        driver24hReminder.LinkUrl.Should().Be("/my-schedule");
        driver24hReminder.Body.Should().Contain("confirm your attendance");

        // 1-hour reminder keeps ad detail link
        var driver1hReminder = driverReminders.Single(n => n.RelatedTransportId == match1hId);
        driver1hReminder.LinkUrl.Should().StartWith("/transportoffers/");
    }

    [Fact]
    public async Task DepartureReminders_CursorPagination_EvaluatesRidesPastFirstBatch_AcrossSameStartAtBoundary()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver3 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger3 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver4 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger4 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverAuth = await RegisterAsync(factory, driver, $"rem-page-drv-{Guid.NewGuid():N}@rideshare.ee", "Marten", "Mägi", "+372 5112 0001");
        var passengerAuth = await RegisterAsync(factory, passenger, $"rem-page-pas-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp", "+372 5112 0002");
        var driver2Auth = await RegisterAsync(factory, driver2, $"rem-page-drv2-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kask", "+372 5112 0003");
        var passenger2Auth = await RegisterAsync(factory, passenger2, $"rem-page-pas2-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets", "+372 5112 0004");
        var driver3Auth = await RegisterAsync(factory, driver3, $"rem-page-drv3-{Guid.NewGuid():N}@rideshare.ee", "Tonu", "Tamm", "+372 5112 0005");
        var passenger3Auth = await RegisterAsync(factory, passenger3, $"rem-page-pas3-{Guid.NewGuid():N}@rideshare.ee", "Piret", "Paju", "+372 5112 0006");
        var driver4Auth = await RegisterAsync(factory, driver4, $"rem-page-drv4-{Guid.NewGuid():N}@rideshare.ee", "Peep", "Põld", "+372 5112 0007");
        var passenger4Auth = await RegisterAsync(factory, passenger4, $"rem-page-pas4-{Guid.NewGuid():N}@rideshare.ee", "Kadri", "Kivi", "+372 5112 0008");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerAuth.Token);
        driver2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver2Auth.Token);
        passenger2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passenger2Auth.Token);
        driver3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver3Auth.Token);
        passenger3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passenger3Auth.Token);
        driver4.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver4Auth.Token);
        passenger4.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passenger4Auth.Token);

        var sharedStartAt = DateTime.UtcNow.AddHours(23).AddMinutes(50);

        // First ride is within the 7-day lookahead window but not due yet (3h away for default [1440, 60])
        await CreateAcceptedRideAsync(driver, passenger, DateTime.UtcNow.AddHours(3));
        // Rides 2 & 3 share the exact same StartAt across the batchSize=2 boundary
        var (_, match2Id) = await CreateAcceptedRideAsync(driver, passenger, sharedStartAt);
        var (_, match3Id) = await CreateAcceptedRideAsync(driver2, passenger2, sharedStartAt);
        // Rides 4 & 5 sit in subsequent batches beyond batchSize=2
        var (_, match4Id) = await CreateAcceptedRideAsync(driver3, passenger3, DateTime.UtcNow.AddHours(23).AddMinutes(54));
        var (_, match5Id) = await CreateAcceptedRideAsync(driver4, passenger4, DateTime.UtcNow.AddHours(23).AddMinutes(56));

        using var scope = factory.Services.CreateScope();
        var reminderService = scope.ServiceProvider.GetRequiredService<IDepartureReminderService>();

        var dispatched = await reminderService.SendDueRemindersAsync(batchSize: 2);
        dispatched.Should().Be(8);

        var secondSweep = await reminderService.SendDueRemindersAsync(batchSize: 2);
        secondSweep.Should().Be(0);

        var sentMatchIds = new List<Guid>();
        foreach (var client in new[] { passenger, passenger2, passenger3, passenger4 })
        {
            var notifs = await (await client.GetAsync("api/v1/Notifications?page=1&pageSize=20"))
                .Content.ReadFromJsonAsync<NotificationsResponse>();
            sentMatchIds.AddRange(notifs!.Items
                .Where(n => n.Type == nameof(ENotificationType.DepartureReminder) && n.RelatedTransportId.HasValue)
                .Select(n => n.RelatedTransportId!.Value));
        }
        sentMatchIds.Should().BeEquivalentTo([match2Id, match3Id, match4Id, match5Id]);
    }

    [Fact]
    public async Task CalendarIcsEndpoint_EnforcesAcceptedParticipantAccess_AndReturnsValidRfc5545File()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var outsider = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverAuth = await RegisterAsync(factory, driver, $"ics-drv-{Guid.NewGuid():N}@rideshare.ee", "Marten", "Mägi", "+372 5222 0001");
        var passengerAuth = await RegisterAsync(factory, passenger, $"ics-pas-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp", "+372 5222 0002");
        var outsiderAuth = await RegisterAsync(factory, outsider, $"ics-out-{Guid.NewGuid():N}@rideshare.ee", "Peeter", "Puu", "+372 5222 0003");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerAuth.Token);
        outsider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderAuth.Token);

        // Create Submitted match first -> 403 for participants
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.437, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.378, Longitude = 26.729 },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "555ICS" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var reqResp = await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m });
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        (await anon.GetAsync($"api/v1/Transports/{match!.Id}/calendar.ics")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await passenger.GetAsync($"api/v1/Transports/{Guid.NewGuid()}/calendar.ics")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"api/v1/Transports/{match.Id}/calendar.ics")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.GetAsync($"api/v1/Transports/{match.Id}/calendar.ics")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Accept match -> both driver and passenger get valid .ics; outsider still gets 403
        (await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await outsider.GetAsync($"api/v1/Transports/{match.Id}/calendar.ics")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var icsResp = await passenger.GetAsync($"api/v1/Transports/{match.Id}/calendar.ics");
        icsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        icsResp.Content.Headers.ContentType?.MediaType.Should().Be("text/calendar");

        var icsBody = await icsResp.Content.ReadAsStringAsync();
        var unfolded = icsBody.Replace("\r\n ", string.Empty);
        unfolded.Should().Contain("BEGIN:VCALENDAR");
        unfolded.Should().Contain("BEGIN:VEVENT");
        unfolded.Should().Contain("Tallinn");
        unfolded.Should().Contain("Tartu");
        unfolded.Should().Contain($"/transportoffers/{offer.Id}");
        unfolded.Should().Contain("END:VCALENDAR");

        var driverIcsResp = await driver.GetAsync($"api/v1/Transports/{match.Id}/calendar.ics");
        driverIcsResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TripShareLifecycle_CreatesIdempotently_ExposesSanitizedPublicCard_RevokesAndExpires()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var outsider = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"shr-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"shr-pas-{Guid.NewGuid():N}@rideshare.ee";
        var driverPhone = "+372 5999 1111";
        var passengerPhone = "+372 5999 2222";

        var driverAuth = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi", driverPhone);
        var passengerAuth = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp", passengerPhone);
        var outsiderAuth = await RegisterAsync(factory, outsider, $"shr-out-{Guid.NewGuid():N}@rideshare.ee", "Peeter", "Puu", "+372 5999 3333");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerAuth.Token);
        outsider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsiderAuth.Token);

        var (offerId, matchId) = await CreateAcceptedRideAsync(driver, passenger, DateTime.UtcNow.AddDays(3));

        // Auth & ownership checks
        (await anon.PostAsync($"api/v1/Transports/{matchId}/share-link", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.DeleteAsync($"api/v1/Transports/{matchId}/share-link")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await outsider.PostAsync($"api/v1/Transports/{matchId}/share-link", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsider.DeleteAsync($"api/v1/Transports/{matchId}/share-link")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.PostAsync($"api/v1/Transports/{Guid.NewGuid()}/share-link", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Passenger creates share link; second call returns the same active token
        var createResp1 = await passenger.PostAsync($"api/v1/Transports/{matchId}/share-link", null);
        createResp1.StatusCode.Should().Be(HttpStatusCode.OK);
        var link1 = await createResp1.Content.ReadFromJsonAsync<TripShareLinkModel>();
        link1!.Token.Length.Should().BeGreaterThanOrEqualTo(24);
        link1.SharePath.Should().Be($"/trip/{link1.Token}");

        var createResp2 = await passenger.PostAsync($"api/v1/Transports/{matchId}/share-link", null);
        createResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        var link2 = await createResp2.Content.ReadFromJsonAsync<TripShareLinkModel>();
        link2!.Token.Should().Be(link1.Token);

        // Anonymous GET returns sanitized trip safety card with zero PII
        var publicResp = await anon.GetAsync($"api/v1/TripShares/{link1.Token}");
        publicResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawJson = await publicResp.Content.ReadAsStringAsync();
        rawJson.Should().NotContain(driverEmail);
        rawJson.Should().NotContain(passengerEmail);
        rawJson.Should().NotContain(driverPhone);
        rawJson.Should().NotContain(passengerPhone);
        rawJson.Should().NotContain("Mägi");
        rawJson.Should().NotContain("Lepp");
        rawJson.Should().NotContain("Viru väljak 1");
        rawJson.Should().NotContain("Raekoja plats 1");

        var card = JsonSerializer.Deserialize<PublicTripShareModel>(rawJson, WebJsonOptions);
        card!.OriginCity.Should().Be("Tallinn");
        card.DestinationCity.Should().Be("Tartu");
        card.PickupCity.Should().Be("Tallinn");
        card.DropoffCity.Should().Be("Tartu");
        card.EstimatedPickupAt.Should().NotBeNull();
        card.EstimatedPickupAt!.Value.Should().BeCloseTo(card.StartAt, TimeSpan.FromSeconds(1));
        card.Status.Should().Be("Accepted");
        card.DriverFirstName.Should().Be("Marten");
        card.VehicleColor.Should().BeNull();
        card.VehicleMake.Should().Be("Skoda");
        card.VehicleModel.Should().Be("Octavia");
        card.VehiclePlate.Should().Be("777XYZ");

        // Revoking immediately makes GET return 404
        (await passenger.DeleteAsync($"api/v1/Transports/{matchId}/share-link")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anon.GetAsync($"api/v1/TripShares/{link1.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Create a new link after revocation -> gets a fresh token
        var recreateResp = await passenger.PostAsync($"api/v1/Transports/{matchId}/share-link", null);
        recreateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var link3 = await recreateResp.Content.ReadFromJsonAsync<TripShareLinkModel>();
        link3!.Token.Should().NotBe(link1.Token);
        (await anon.GetAsync($"api/v1/TripShares/{link3.Token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Cancelling the ride shortens the token expiry to <= now + 2h + tolerance and updates public card status
        var cancelResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/cancel", new CancelTransportRequest { Reason = "Plans changed" });
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterCancelResp = await anon.GetAsync($"api/v1/TripShares/{link3.Token}");
        afterCancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterCancelCard = await afterCancelResp.Content.ReadFromJsonAsync<PublicTripShareModel>();
        afterCancelCard!.Status.Should().Be("Cancelled");
        afterCancelCard.ExpiresAtUtc.Should().BeOnOrBefore(DateTime.UtcNow.AddHours(2).AddMinutes(1));

        // Creating a share link on a cancelled ride fails with 409 Conflict
        (await passenger.PostAsync($"api/v1/Transports/{matchId}/share-link", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Once expired, anonymous GET returns 404
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var shareEntity = await db.TripShares.SingleAsync(s => s.Token == link3.Token);
            shareEntity.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        (await anon.GetAsync($"api/v1/TripShares/{link3.Token}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TripShare_ExposesVehicleColorBookedStopSegmentAndEstimatedPickupAt_WithoutStreetAddressesOrPii()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerFull = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerStopToStop = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerOriginToStop = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerStopToDest = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"shr-ms-drv-{Guid.NewGuid():N}@rideshare.ee";
        var driverPhone = "+372 5888 1111";
        var driverAuth = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi", driverPhone);
        var pFullAuth = await RegisterAsync(factory, passengerFull, $"shr-ms-p1-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp", "+372 5888 2221");
        var pStopToStopAuth = await RegisterAsync(factory, passengerStopToStop, $"shr-ms-p2-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask", "+372 5888 2222");
        var pOriginToStopAuth = await RegisterAsync(factory, passengerOriginToStop, $"shr-ms-p3-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Jõgi", "+372 5888 2223");
        var pStopToDestAuth = await RegisterAsync(factory, passengerStopToDest, $"shr-ms-p4-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets", "+372 5888 2224");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passengerFull.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pFullAuth.Token);
        passengerStopToStop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pStopToStopAuth.Token);
        passengerOriginToStop.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pOriginToStopAuth.Token);
        passengerStopToDest.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pStopToDestAuth.Token);

        var departureUtc = DateTime.UtcNow.AddDays(3);
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru väljak 1",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja plats 1",
                Latitude = 58.378,
                Longitude = 26.729
            },
            StopLocations = new List<StopLocationModel>
            {
                new()
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 5",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 55
                },
                new()
                {
                    OrderIndex = 1,
                    City = "Põltsamaa",
                    Address = "Lossi 1",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 90
                }
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Color = "Silver",
                Make = "Skoda",
                Model = "Octavia",
                Number = "777XYZ"
            },
            AvailableSeatCount = 4,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departureUtc
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideId = offer.StopLocations![0].Id!.Value;
        var poltsamaaId = offer.StopLocations![1].Id!.Value;

        async Task<PublicTripShareModel> BookAcceptAndFetchShareAsync(
            HttpClient passengerClient,
            Guid? pickupStopId,
            Guid? dropoffStopId)
        {
            var reqResp = await passengerClient.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{offer.Id}",
                new RequestForOfferRequest
                {
                    PersonCount = 1,
                    PickupStopId = pickupStopId,
                    DropoffStopId = dropoffStopId
                });
            reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

            (await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            var shareResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/share-link", null);
            shareResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var link = (await shareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

            var publicResp = await anon.GetAsync($"api/v1/TripShares/{link.Token}");
            publicResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var rawJson = await publicResp.Content.ReadAsStringAsync();

            rawJson.Should().NotContain(driverEmail);
            rawJson.Should().NotContain(driverPhone);
            rawJson.Should().NotContain("Mägi");
            rawJson.Should().NotContain("Viru väljak 1");
            rawJson.Should().NotContain("Raekoja plats 1");
            rawJson.Should().NotContain("Keskväljak 5");
            rawJson.Should().NotContain("Lossi 1");

            return JsonSerializer.Deserialize<PublicTripShareModel>(rawJson, WebJsonOptions)!;
        }

        var fullCard = await BookAcceptAndFetchShareAsync(passengerFull, null, null);
        fullCard.OriginCity.Should().Be("Tallinn");
        fullCard.DestinationCity.Should().Be("Tartu");
        fullCard.PickupCity.Should().Be("Tallinn");
        fullCard.DropoffCity.Should().Be("Tartu");
        fullCard.StopCities.Should().Equal("Paide", "Põltsamaa");
        fullCard.EstimatedPickupAt.Should().NotBeNull();
        fullCard.EstimatedPickupAt!.Value.Should().BeCloseTo(offer.StartAt, TimeSpan.FromSeconds(1));
        fullCard.VehicleColor.Should().Be("Silver");
        fullCard.VehicleMake.Should().Be("Skoda");
        fullCard.VehicleModel.Should().Be("Octavia");
        fullCard.VehiclePlate.Should().Be("777XYZ");

        var stopToStopCard = await BookAcceptAndFetchShareAsync(passengerStopToStop, paideId, poltsamaaId);
        stopToStopCard.OriginCity.Should().Be("Tallinn");
        stopToStopCard.DestinationCity.Should().Be("Tartu");
        stopToStopCard.PickupCity.Should().Be("Paide");
        stopToStopCard.DropoffCity.Should().Be("Põltsamaa");
        stopToStopCard.EstimatedPickupAt.Should().NotBeNull();
        stopToStopCard.EstimatedPickupAt!.Value.Should().BeCloseTo(offer.StartAt.AddMinutes(55), TimeSpan.FromSeconds(1));
        stopToStopCard.VehicleColor.Should().Be("Silver");

        var originToStopCard = await BookAcceptAndFetchShareAsync(passengerOriginToStop, null, paideId);
        originToStopCard.PickupCity.Should().Be("Tallinn");
        originToStopCard.DropoffCity.Should().Be("Paide");
        originToStopCard.EstimatedPickupAt.Should().NotBeNull();
        originToStopCard.EstimatedPickupAt!.Value.Should().BeCloseTo(offer.StartAt, TimeSpan.FromSeconds(1));

        var stopToDestCard = await BookAcceptAndFetchShareAsync(passengerStopToDest, poltsamaaId, null);
        stopToDestCard.PickupCity.Should().Be("Põltsamaa");
        stopToDestCard.DropoffCity.Should().Be("Tartu");
        stopToDestCard.EstimatedPickupAt.Should().NotBeNull();
        stopToDestCard.EstimatedPickupAt!.Value.Should().BeCloseTo(offer.StartAt.AddMinutes(90), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task PendingMatchTriageReminders_DispatchIdempotently_RespectCancelAndDecisionTransitions_AndExposeDecisionCutoff()
    {
        var (factory, _, pushSender) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger1 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverAuth = await RegisterAsync(factory, driver, $"triage-drv-{Guid.NewGuid():N}@rideshare.ee", "Marten", "Mägi", "+372 5333 0001");
        var p1Auth = await RegisterAsync(factory, passenger1, $"triage-p1-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp", "+372 5333 0002");
        var p2Auth = await RegisterAsync(factory, passenger2, $"triage-p2-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask", "+372 5333 0003");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverAuth.Token);
        passenger1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Auth.Token);
        passenger2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Auth.Token);

        (await driver.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = $"fcm-triage-{Guid.NewGuid():N}",
            DeviceName = "Driver Phone"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Offer 1: ~4h out with 2 pending requests -> 1 combined triage reminder for owner
        var offer1StartAt = DateTime.UtcNow.AddHours(4);
        var offer1Resp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111TRG" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = offer1StartAt
        });
        offer1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer1 = (await offer1Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var req1 = (await (await passenger1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        req1.DecisionCutoffAtUtc.Should().NotBeNull();
        req1.DecisionCutoffAtUtc!.Value.Should().BeCloseTo(offer1.StartAt.AddMinutes(-60), TimeSpan.FromSeconds(1));

        (await passenger2.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Verify schedule exposes decisionCutoffAtUtc for Submitted items
        var driverSchedule = await (await driver.GetAsync("api/v1/Transports/schedule/paged?needsAction=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        driverSchedule!.Items.Should().HaveCount(2);
        driverSchedule.Items.Should().OnlyContain(i =>
            i.Status == "Submitted"
            && i.DecisionCutoffAtUtc.HasValue
            && Math.Abs((i.DecisionCutoffAtUtc.Value - offer1.StartAt.AddMinutes(-60)).TotalSeconds) <= 2);

        // Offer 2: ~4h out, submitted and then cancelled before sweep -> no triage reminder
        var offer2 = (await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222TRG" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(4)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var cancelledMatch = (await (await passenger1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 10m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger1.PostAsJsonAsync($"api/v1/Transports/{cancelledMatch.Id}/cancel", new CancelTransportRequest { Reason = "Changed plans" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Offer 3: ~1.5h out (outside offer1's 2h schedule-conflict window), submitted and accepted before sweep -> no triage reminder
        var offer3 = (await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333TRG" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(1).AddMinutes(30)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var acceptedMatch = (await (await passenger1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer3.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var acceptResp = await driver.PostAsync($"api/v1/Transports/{acceptedMatch.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedDto = (await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        acceptedDto.DecisionCutoffAtUtc.Should().BeNull();

        while (pushSender.Sent.TryDequeue(out _)) { }

        var worker = factory.Services.GetServices<IHostedService>().OfType<DepartureReminderBackgroundService>().Single();
        var dispatched = await worker.RunSweepOnceAsync();
        dispatched.Should().Be(1);

        // Second sweep must be completely idempotent
        (await worker.RunSweepOnceAsync()).Should().Be(0);

        var driverNotifs = await (await driver.GetAsync("api/v1/Notifications?page=1&pageSize=20"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        var triageNotif = driverNotifs!.Items.Should().ContainSingle(n =>
            n.Type == nameof(ENotificationType.DepartureReminder)
            && n.LinkUrl == "/my-schedule?tab=needsAction").Subject;
        triageNotif.Title.Should().Contain("2 pending seat requests");
        triageNotif.Body.Should().Contain("Tallinn → Tartu");

        pushSender.Sent.Should().ContainSingle(p =>
            p.NotificationType == nameof(ENotificationType.DepartureReminder)
            && p.LinkUrl == "/my-schedule?tab=needsAction");

        // Now accept req1 on offer1 and verify the subsequent 1h accepted-ride departure reminder still fires
        (await driver.PostAsync($"api/v1/Transports/{req1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = factory.Services.CreateScope())
        {
            var reminderService = scope.ServiceProvider.GetRequiredService<IDepartureReminderService>();
            var acceptedLeadCount = await reminderService.SendDueRemindersAsync(
                batchSize: 50,
                utcNow: offer1.StartAt.AddMinutes(-45));
            acceptedLeadCount.Should().BeGreaterThanOrEqualTo(2);
        }
    }
}