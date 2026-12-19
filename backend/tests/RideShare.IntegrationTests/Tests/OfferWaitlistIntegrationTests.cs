using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class OfferWaitlistIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public OfferWaitlistIntegrationTests(RideShareWebApplicationFactory factory)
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

    private (WebApplicationFactory<Program> Factory, MutableTimeProvider TimeProvider) CreateConfiguredFactory(
        bool enableRateLimiting = false,
        int writePermitLimit = 20)
    {
        var timeProvider = new MutableTimeProvider();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"offer_waitlist_{Guid.NewGuid():N}");
            if (enableRateLimiting)
            {
                builder.UseSetting("RateLimiting:Enabled", "true");
                builder.UseSetting("RateLimiting:WritePermitLimit", writePermitLimit.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("RateLimiting:WriteWindowSeconds", "60");
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
            });
        });

        return (factory, timeProvider);
    }

    private static async Task<(string Token, Guid UserId)> RegisterAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = "Tester",
            PhoneNumber = "+3725550000"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users
            .Where(u => u.Email == email)
            .Select(u => u.Id)
            .SingleAsync();

        return (jwt!.Token, userId);
    }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<TransportOfferModel> CreateOfferAsync(
        HttpClient driverClient,
        DateTime startAtUtc,
        int availableSeatCount = 2)
    {
        var resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 1"
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "123ABC"
            },
            AvailableSeatCount = availableSeatCount,
            Price = 12,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAtUtc
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
    }

    private static async Task<TransportMatchModel> BookAndAcceptAsync(
        HttpClient passengerClient,
        HttpClient driverClient,
        Guid offerId,
        int personCount)
    {
        var reqResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerId}",
            new RequestForOfferRequest { PersonCount = personCount, Price = 12 * personCount });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var acceptResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{created.Id}/accept", new { });
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
    }

    [Fact]
    public async Task Waitlist_JoinAndLeave_EnforcesValidationAccessBlocksAndIdempotency()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, driverId) = await RegisterAsync(factory, anonClient, "wl-driver@test.ee", "Driver");
        var (rider1Token, _) = await RegisterAsync(factory, anonClient, "wl-rider1@test.ee", "Rider1");
        var (rider2Token, _) = await RegisterAsync(factory, anonClient, "wl-rider2@test.ee", "Rider2");
        var (blockedToken, blockedUserId) = await RegisterAsync(factory, anonClient, "wl-blocked@test.ee", "Blocked");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var rider1Client = CreateAuthenticatedClient(factory, rider1Token);
        using var rider2Client = CreateAuthenticatedClient(factory, rider2Token);
        using var blockedClient = CreateAuthenticatedClient(factory, blockedToken);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 2);

        // Unauthenticated
        var unauthResp = await anonClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest());
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Missing offer
        var missingResp = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{Guid.NewGuid()}/waitlist", new JoinOfferWaitlistRequest());
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner cannot join own waitlist
        var ownerResp = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest());
        ownerResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Requested seats cannot exceed total capacity
        var tooManyResp = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 3 });
        tooManyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Cannot join when requested seats are already available (RemainingSeatCount = 2)
        var openResp = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        openResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Book 1 of 2 seats -> RemainingSeatCount = 1: joining for 1 seat still conflicts, joining for 2 seats is allowed
        await BookAndAcceptAsync(rider1Client, driverClient, offer.Id, personCount: 1);
        var oneSeatConflict = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        oneSeatConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Driver blocks blockedUser -> 403 Forbidden on join/leave
        var blockResp = await driverClient.PostAsJsonAsync("api/v1/Account/blocks", new CreateUserBlockRequest { BlockedUserId = blockedUserId });
        blockResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var blockedJoinResp = await blockedClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 });
        blockedJoinResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Join with Idempotency-Key for 2 seats when only 1 seat remains
        var idempKey = Guid.NewGuid().ToString("N");
        using var idempReq1 = new HttpRequestMessage(HttpMethod.Post, $"api/v1/TransportOffers/{offer.Id}/waitlist")
        {
            Content = JsonContent.Create(new JoinOfferWaitlistRequest { RequestedSeats = 2 })
        };
        idempReq1.Headers.Add("Idempotency-Key", idempKey);
        var joinResp = await rider2Client.SendAsync(idempReq1);
        joinResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var entry = await joinResp.Content.ReadFromJsonAsync<OfferWaitlistEntryModel>();
        entry!.RequestedSeats.Should().Be(2);
        entry.TransportOfferId.Should().Be(offer.Id);

        // Replay with same Idempotency-Key
        using var idempReq2 = new HttpRequestMessage(HttpMethod.Post, $"api/v1/TransportOffers/{offer.Id}/waitlist")
        {
            Content = JsonContent.Create(new JoinOfferWaitlistRequest { RequestedSeats = 2 })
        };
        idempReq2.Headers.Add("Idempotency-Key", idempKey);
        var replayResp = await rider2Client.SendAsync(idempReq2);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResp.Headers.TryGetValues("Idempotency-Replayed", out var replayedValues).Should().BeTrue();
        replayedValues!.Should().Contain("true");

        // Duplicate active join without same Idempotency-Key -> 409 Conflict
        var dupResp = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 });
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Verify TransportOfferModel exposes IsOnWaitlist, WaitlistCount, and WaitlistRequestedSeats
        var rider2Offer = await rider2Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        rider2Offer!.IsOnWaitlist.Should().BeTrue();
        rider2Offer.WaitlistCount.Should().Be(1);
        rider2Offer.WaitlistRequestedSeats.Should().Be(2);

        var driverOffer = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        driverOffer!.IsOnWaitlist.Should().BeFalse();
        driverOffer.WaitlistCount.Should().Be(1);
        driverOffer.WaitlistRequestedSeats.Should().BeNull();

        // Leave waitlist -> 204 No Content
        var leaveResp = await rider2Client.DeleteAsync($"api/v1/TransportOffers/{offer.Id}/waitlist");
        leaveResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var rider2OfferAfterLeave = await rider2Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        rider2OfferAfterLeave!.IsOnWaitlist.Should().BeFalse();
        rider2OfferAfterLeave.WaitlistRequestedSeats.Should().BeNull();

        var afterLeaveOffer = await rider2Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        afterLeaveOffer!.IsOnWaitlist.Should().BeFalse();
        afterLeaveOffer.WaitlistCount.Should().Be(0);

        // Leaving again when not on waitlist -> 404 Not Found
        var leaveAgainResp = await rider2Client.DeleteAsync($"api/v1/TransportOffers/{offer.Id}/waitlist");
        leaveAgainResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Past departure -> 409 Conflict
        timeProvider.SetUtcNow(startAt.AddMinutes(1));
        var pastResp = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 });
        pastResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Waitlist_Join_IsRateLimited()
    {
        var (factory, timeProvider) = CreateConfiguredFactory(enableRateLimiting: true, writePermitLimit: 2);
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-rl-driver@test.ee", "Driver");
        var (rider1Token, _) = await RegisterAsync(factory, anonClient, "wl-rl-r1@test.ee", "Rider1");
        var (rider2Token, _) = await RegisterAsync(factory, anonClient, "wl-rl-r2@test.ee", "Rider2");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var rider1Client = CreateAuthenticatedClient(factory, rider1Token);
        using var rider2Client = CreateAuthenticatedClient(factory, rider2Token);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 1);
        await BookAndAcceptAsync(rider1Client, driverClient, offer.Id, personCount: 1);

        var r1 = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        r1.StatusCode.Should().Be(HttpStatusCode.Created);

        var r2 = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        r2.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var r3 = await rider2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        r3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Waitlist_NotifiesFittingEntriesAndConsumesOnce_WhenAcceptedMatchCancelled()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-cancel-driver@test.ee", "Driver");
        var (booked1Token, _) = await RegisterAsync(factory, anonClient, "wl-cancel-b1@test.ee", "Booked1");
        var (booked2Token, _) = await RegisterAsync(factory, anonClient, "wl-cancel-b2@test.ee", "Booked2");
        var (wait1Token, wait1UserId) = await RegisterAsync(factory, anonClient, "wl-cancel-w1@test.ee", "Wait1");
        var (wait2Token, wait2UserId) = await RegisterAsync(factory, anonClient, "wl-cancel-w2@test.ee", "Wait2");
        var (waitBlockedToken, waitBlockedUserId) = await RegisterAsync(factory, anonClient, "wl-cancel-wb@test.ee", "WaitBlocked");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var booked1Client = CreateAuthenticatedClient(factory, booked1Token);
        using var booked2Client = CreateAuthenticatedClient(factory, booked2Token);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);
        using var waitBlockedClient = CreateAuthenticatedClient(factory, waitBlockedToken);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 2);
        var match1 = await BookAndAcceptAsync(booked1Client, driverClient, offer.Id, personCount: 1);
        var match2 = await BookAndAcceptAsync(booked2Client, driverClient, offer.Id, personCount: 1);

        // Wait1 wants 1 seat, Wait2 wants 2 seats, WaitBlocked wants 1 seat then gets blocked
        (await wait1Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await wait2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await waitBlockedClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await driverClient.PostAsJsonAsync("api/v1/Account/blocks", new CreateUserBlockRequest { BlockedUserId = waitBlockedUserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // First cancellation frees 1 seat -> only Wait1 (RequestedSeats=1) should be notified
        var cancel1Resp = await booked1Client.PostAsJsonAsync($"api/v1/Transports/{match1.Id}/cancel", new CancelTransportRequest { Reason = "Plans changed" });
        cancel1Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var wait1Notifs = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        var wait2NotifsBefore = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        var blockedNotifs = await waitBlockedClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        blockedNotifs!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // Second cancellation frees a 2nd seat (RemainingSeatCount=2) -> Wait2 is notified, Wait1 is NOT notified a second time
        var cancel2Resp = await booked2Client.PostAsJsonAsync($"api/v1/Transports/{match2.Id}/cancel", new CancelTransportRequest { Reason = "Also cancelled" });
        cancel2Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var wait1NotifsAfter = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1NotifsAfter!.Items.Count(n => n.TemplateKey == "notification.waitlistSeatOpened").Should().Be(1);

        var wait2NotifsAfter = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsAfter!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.OfferWaitlistEntries
            .IgnoreQueryFilters()
            .Where(w => w.TransportOfferId == offer.Id && (w.UserId == wait1UserId || w.UserId == wait2UserId))
            .ToListAsync();
        entries.Should().HaveCount(2);
        entries.Should().OnlyContain(e => e.NotifiedAt != null && !e.IsDeleted);
    }

    [Fact]
    public async Task Waitlist_NotifiesFittingEntries_WhenOfferAvailableSeatsIncreased()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-upd-driver@test.ee", "Driver");
        var (bookedToken, _) = await RegisterAsync(factory, anonClient, "wl-upd-booked@test.ee", "Booked");
        var (wait1Token, _) = await RegisterAsync(factory, anonClient, "wl-upd-w1@test.ee", "Wait1");
        var (wait2Token, _) = await RegisterAsync(factory, anonClient, "wl-upd-w2@test.ee", "Wait2");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var bookedClient = CreateAuthenticatedClient(factory, bookedToken);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 2);
        await BookAndAcceptAsync(bookedClient, driverClient, offer.Id, personCount: 2);

        (await wait1Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await wait2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Increase AvailableSeatCount from 2 -> 3 (RemainingSeatCount goes 0 -> 1)
        var update1Resp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            AvailableSeatCount = 3,
            Price = offer.Price,
            AcceptedPaymentMethods = offer.AcceptedPaymentMethods,
            StartAt = startAt
        });
        update1Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var wait1Notifs = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        var wait2NotifsBefore = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // Increase AvailableSeatCount from 3 -> 4 (RemainingSeatCount goes 1 -> 2)
        var update2Resp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            VehicleId = offer.VehicleId,
            AvailableSeatCount = 4,
            Price = offer.Price,
            AcceptedPaymentMethods = offer.AcceptedPaymentMethods,
            StartAt = startAt
        });
        update2Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var wait1NotifsAfter = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1NotifsAfter!.Items.Count(n => n.TemplateKey == "notification.waitlistSeatOpened").Should().Be(1);

        var wait2NotifsAfter = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsAfter!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");
    }

    [Fact]
    public async Task Waitlist_MultiStopPartialLegAndMultiSeat_SupportsSegmentLevelJoiningAndExposesRequestedSeats()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(3);
        timeProvider.SetUtcNow(startAt.AddDays(-3));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-ms-driver@test.ee", "Driver");
        var (bookedToken, _) = await RegisterAsync(factory, anonClient, "wl-ms-booked@test.ee", "Booked");
        var (wait1Token, _) = await RegisterAsync(factory, anonClient, "wl-ms-wait1@test.ee", "Wait1");
        var (wait2Token, _) = await RegisterAsync(factory, anonClient, "wl-ms-wait2@test.ee", "Wait2");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var bookedClient = CreateAuthenticatedClient(factory, bookedToken);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);

        // Offer 1: Tallinn -> Paide -> Tartu (3 seats), Leg 0 completely full [0, 3]
        var partialFullOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 1, City = "Paide", EstimatedOffsetMinutes = 60 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "321XYZ" },
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        partialFullOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var partialFullOffer = (await partialFullOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStopId1 = partialFullOffer.StopLocations!.Single().Id!.Value;

        var leg0BookResp = await bookedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{partialFullOffer.Id}",
            new RequestForOfferRequest { PersonCount = 3, Price = 24, DropoffStopId = paideStopId1 });
        leg0BookResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg0Match = (await leg0BookResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg0Match.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Leg 0 has 0 seats while Leg 1 has 3 seats -> both 1-seat and 2-seat waitlist joins succeed
        var join1Resp = await wait1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{partialFullOffer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        join1Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        var join2Resp = await wait2Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{partialFullOffer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2 });
        join2Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        var wait1Dto = await wait1Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{partialFullOffer.Id}");
        wait1Dto!.LegRemainingSeatCounts.Should().Equal(0, 3);
        wait1Dto.IsOnWaitlist.Should().BeTrue();
        wait1Dto.WaitlistRequestedSeats.Should().Be(1);
        wait1Dto.WaitlistCount.Should().Be(2);

        var wait2Dto = await wait2Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{partialFullOffer.Id}");
        wait2Dto!.IsOnWaitlist.Should().BeTrue();
        wait2Dto.WaitlistRequestedSeats.Should().Be(2);
        wait2Dto.WaitlistCount.Should().Be(2);

        // Offer 2: Tallinn -> Paide -> Tartu (3 seats), Leg 0 has 1 seat left [1, 3]
        var partialInsufficientOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 1, City = "Paide", EstimatedOffsetMinutes = 60 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "321XYZ" },
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddDays(1)
        });
        partialInsufficientOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var partialInsufficientOffer = (await partialInsufficientOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStopId2 = partialInsufficientOffer.StopLocations!.Single().Id!.Value;

        var leg0PartialResp = await bookedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{partialInsufficientOffer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 16, DropoffStopId = paideStopId2 });
        leg0PartialResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg0PartialMatch = (await leg0PartialResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg0PartialMatch.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 1 seat is available on all legs -> 1-seat waitlist join conflicts, 2-seat waitlist join succeeds
        var singleSeatConflict = await wait1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{partialInsufficientOffer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1 });
        singleSeatConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var twoSeatJoin = await wait1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{partialInsufficientOffer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2 });
        twoSeatJoin.StatusCode.Should().Be(HttpStatusCode.Created);

        var wait1Dto2 = await wait1Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{partialInsufficientOffer.Id}");
        wait1Dto2!.LegRemainingSeatCounts.Should().Equal(1, 3);
        wait1Dto2.IsOnWaitlist.Should().BeTrue();
        wait1Dto2.WaitlistRequestedSeats.Should().Be(2);
    }

    [Fact]
    public async Task Waitlist_MultiStopCancellation_NotifiesReopenedSegmentWhileOtherLegRemainsFull()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(3);
        timeProvider.SetUtcNow(startAt.AddDays(-3));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-driver@test.ee", "Driver");
        var (bookedLeg0Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-b0@test.ee", "Booked0");
        var (bookedLeg1Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-b1@test.ee", "Booked1");
        var (waitLeg1Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-w1@test.ee", "WaitLeg1");
        var (waitLeg0Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-w0@test.ee", "WaitLeg0");
        var (waitFullToken, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-wf@test.ee", "WaitFull");
        var (lateJoinerToken, _) = await RegisterAsync(factory, anonClient, "wl-seg-cancel-late@test.ee", "Late");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var bookedLeg0Client = CreateAuthenticatedClient(factory, bookedLeg0Token);
        using var bookedLeg1Client = CreateAuthenticatedClient(factory, bookedLeg1Token);
        using var waitLeg1Client = CreateAuthenticatedClient(factory, waitLeg1Token);
        using var waitLeg0Client = CreateAuthenticatedClient(factory, waitLeg0Token);
        using var waitFullClient = CreateAuthenticatedClient(factory, waitFullToken);
        using var lateJoinerClient = CreateAuthenticatedClient(factory, lateJoinerToken);

        // Tallinn -> Paide -> Tartu (3 seats)
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 1, City = "Paide", EstimatedOffsetMinutes = 60 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "553AAA" },
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStopId = offer.StopLocations!.Single().Id!.Value;

        // Fill Leg 0 (Tallinn -> Paide) and Leg 1 (Paide -> Tartu) -> [0, 0]
        var leg0Req = await bookedLeg0Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 3, Price = 24, DropoffStopId = paideStopId });
        leg0Req.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg0Match = (await leg0Req.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg0Match.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var leg1Req = await bookedLeg1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 3, Price = 24, PickupStopId = paideStopId });
        leg1Req.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg1Match = (await leg1Req.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg1Match.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Invalid segment bounds rejected with 400
        (await waitLeg1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await waitLeg1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1, PickupStopId = paideStopId, DropoffStopId = paideStopId }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Join segment-scoped waitlists: Leg 1 (2 seats), Leg 0 (1 seat), Full route (1 seat)
        var joinLeg1Resp = await waitLeg1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2, PickupStopId = paideStopId });
        joinLeg1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var joinLeg1Entry = await joinLeg1Resp.Content.ReadFromJsonAsync<OfferWaitlistEntryModel>();
        joinLeg1Entry!.PickupStopId.Should().Be(paideStopId);
        joinLeg1Entry.DropoffStopId.Should().BeNull();

        (await waitLeg0Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1, DropoffStopId = paideStopId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await waitFullClient.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Cancel Leg 1 booking: leg remaining goes [0, 0] -> [0, 3] while Leg 0 stays 0
        var cancelLeg1Resp = await bookedLeg1Client.PostAsJsonAsync(
            $"api/v1/Transports/{leg1Match.Id}/cancel",
            new CancelTransportRequest { Reason = "Changed plans" });
        cancelLeg1Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // WaitLeg1 is notified with 3 seats opened; WaitLeg0 and WaitFull remain unnotified
        var waitLeg1Notifs = await waitLeg1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}"
            && n.Body.Contains("3 seats", StringComparison.OrdinalIgnoreCase));

        var waitLeg0NotifsBefore = await waitLeg0Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg0NotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        var waitFullNotifsBefore = await waitFullClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitFullNotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // Joining waitlist for reopened Leg 1 now conflicts (seats available), while Leg 0 still allows joining
        (await lateJoinerClient.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2, PickupStopId = paideStopId }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Cancel Leg 0 booking: leg remaining goes [0, 3] -> [3, 3]
        var cancelLeg0Resp = await bookedLeg0Client.PostAsJsonAsync(
            $"api/v1/Transports/{leg0Match.Id}/cancel",
            new CancelTransportRequest { Reason = "Also cancelled" });
        cancelLeg0Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var waitLeg0NotifsAfter = await waitLeg0Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg0NotifsAfter!.Items.Should().ContainSingle(n => n.TemplateKey == "notification.waitlistSeatOpened");

        var waitFullNotifsAfter = await waitFullClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitFullNotifsAfter!.Items.Should().ContainSingle(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // WaitLeg1 is not notified a second time
        var waitLeg1NotifsAfter = await waitLeg1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg1NotifsAfter!.Items.Count(n => n.TemplateKey == "notification.waitlistSeatOpened").Should().Be(1);
    }

    [Fact]
    public async Task Waitlist_MultiStopCapacityIncrease_NotifiesReopenedSegmentWhenOtherLegIsTighter()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(3);
        timeProvider.SetUtcNow(startAt.AddDays(-3));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-seg-upd-driver@test.ee", "Driver");
        var (bookedLeg0Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-upd-b0@test.ee", "Booked0");
        var (bookedLeg1Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-upd-b1@test.ee", "Booked1");
        var (waitLeg1Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-upd-w1@test.ee", "WaitLeg1");
        var (waitLeg0Token, _) = await RegisterAsync(factory, anonClient, "wl-seg-upd-w0@test.ee", "WaitLeg0");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var bookedLeg0Client = CreateAuthenticatedClient(factory, bookedLeg0Token);
        using var bookedLeg1Client = CreateAuthenticatedClient(factory, bookedLeg1Token);
        using var waitLeg1Client = CreateAuthenticatedClient(factory, waitLeg1Token);
        using var waitLeg0Client = CreateAuthenticatedClient(factory, waitLeg0Token);

        // Tallinn -> Paide -> Tartu (3 seats)
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 1, City = "Paide", EstimatedOffsetMinutes = 60 }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "553BBB" },
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStop = offer.StopLocations!.Single();
        var paideStopId = paideStop.Id!.Value;

        // Leg 0 booked for 3 seats (remaining 0), Leg 1 booked for 2 seats (remaining 1) -> [0, 1]
        var leg0Req = await bookedLeg0Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 3, Price = 24, DropoffStopId = paideStopId });
        leg0Req.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg0Match = (await leg0Req.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg0Match.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var leg1Req = await bookedLeg1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 16, PickupStopId = paideStopId });
        leg1Req.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg1Match = (await leg1Req.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{leg1Match.Id}/accept", new { }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Both wait for 2 seats on their respective legs
        (await waitLeg1Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2, PickupStopId = paideStopId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await waitLeg0Client.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/waitlist",
            new JoinOfferWaitlistRequest { RequestedSeats = 2, DropoffStopId = paideStopId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Increase capacity 3 -> 4: leg remaining goes [0, 1] -> [1, 2]
        // Global min is 1 (< 2), but Leg 1 now has 2 seats so WaitLeg1 must be notified while WaitLeg0 waits
        var update1Resp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            StopLocations =
            [
                new StopLocationModel
                {
                    Id = paideStopId,
                    OrderIndex = paideStop.OrderIndex,
                    City = paideStop.City,
                    EstimatedOffsetMinutes = paideStop.EstimatedOffsetMinutes
                }
            ],
            VehicleId = offer.VehicleId,
            AvailableSeatCount = 4,
            Price = offer.Price,
            AcceptedPaymentMethods = offer.AcceptedPaymentMethods,
            StartAt = startAt
        });
        update1Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var waitLeg1Notifs = await waitLeg1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}"
            && n.Body.Contains("2 seats", StringComparison.OrdinalIgnoreCase));

        var waitLeg0NotifsBefore = await waitLeg0Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg0NotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // Increase capacity 4 -> 5: leg remaining goes [1, 2] -> [2, 3] -> WaitLeg0 is now notified
        var update2Resp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", new UpdateTransportOfferRequest
        {
            Id = offer.Id,
            StartLocationId = offer.StartLocationId,
            DestinationLocationId = offer.DestinationLocationId,
            StopLocations =
            [
                new StopLocationModel
                {
                    Id = paideStopId,
                    OrderIndex = paideStop.OrderIndex,
                    City = paideStop.City,
                    EstimatedOffsetMinutes = paideStop.EstimatedOffsetMinutes
                }
            ],
            VehicleId = offer.VehicleId,
            AvailableSeatCount = 5,
            Price = offer.Price,
            AcceptedPaymentMethods = offer.AcceptedPaymentMethods,
            StartAt = startAt
        });
        update2Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var waitLeg0NotifsAfter = await waitLeg0Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg0NotifsAfter!.Items.Should().ContainSingle(n => n.TemplateKey == "notification.waitlistSeatOpened");

        var waitLeg1NotifsAfter = await waitLeg1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        waitLeg1NotifsAfter!.Items.Count(n => n.TemplateKey == "notification.waitlistSeatOpened").Should().Be(1);
    }

    [Fact]
    public async Task Waitlist_NotifiesFittingEntriesAndConsumesOnce_WhenLinkedNeedPersonCountReduced()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-need-driver@test.ee", "Driver");
        var (passengerToken, _) = await RegisterAsync(factory, anonClient, "wl-need-pax@test.ee", "Passenger");
        var (wait1Token, wait1UserId) = await RegisterAsync(factory, anonClient, "wl-need-w1@test.ee", "Wait1");
        var (wait2Token, wait2UserId) = await RegisterAsync(factory, anonClient, "wl-need-w2@test.ee", "Wait2");
        var (waitBlockedToken, waitBlockedUserId) = await RegisterAsync(factory, anonClient, "wl-need-wb@test.ee", "WaitBlocked");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var passengerClient = CreateAuthenticatedClient(factory, passengerToken);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);
        using var waitBlockedClient = CreateAuthenticatedClient(factory, waitBlockedToken);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 3);

        var createNeedResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 1"
            },
            PersonCount = 3,
            Price = 36,
            IsAd = true,
            StartAt = startAt
        });
        createNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await createNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Driver links the public offer to the passenger's need and passenger accepts
        var offerForNeedResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = offer.Id });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var acceptResp = await passengerClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/accept", new { });
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Offer now has 0 remaining seats; Wait1 wants 1 seat, Wait2 wants 2 seats, WaitBlocked wants 1 seat then gets blocked
        (await wait1Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await wait2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await waitBlockedClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await driverClient.PostAsJsonAsync("api/v1/Account/blocks", new CreateUserBlockRequest { BlockedUserId = waitBlockedUserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // First reduction: PersonCount 3 -> 2 (frees 1 seat -> RemainingSeatCount = 1) -> only Wait1 is notified
        var update1Resp = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", new UpdateTransportNeedRequest
        {
            Id = need.Id,
            StartLocationId = need.StartLocationId,
            DestinationLocationId = need.DestinationLocationId,
            PersonCount = 2,
            Price = need.Price,
            StartAt = startAt
        });
        update1Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var wait1Notifs = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        var wait2NotifsBefore = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsBefore!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        var blockedNotifs = await waitBlockedClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        blockedNotifs!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        // Second reduction: PersonCount 2 -> 1 (frees 2nd seat -> RemainingSeatCount = 2) -> Wait2 is notified, Wait1 is NOT notified again
        var update2Resp = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", new UpdateTransportNeedRequest
        {
            Id = need.Id,
            StartLocationId = need.StartLocationId,
            DestinationLocationId = need.DestinationLocationId,
            PersonCount = 1,
            Price = need.Price,
            StartAt = startAt
        });
        update2Resp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var wait1NotifsAfter = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1NotifsAfter!.Items.Count(n => n.TemplateKey == "notification.waitlistSeatOpened").Should().Be(1);

        var wait2NotifsAfter = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2NotifsAfter!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.OfferWaitlistEntries
            .IgnoreQueryFilters()
            .Where(w => w.TransportOfferId == offer.Id && (w.UserId == wait1UserId || w.UserId == wait2UserId))
            .ToListAsync();
        entries.Should().HaveCount(2);
        entries.Should().OnlyContain(e => e.NotifiedAt != null && !e.IsDeleted);
    }

    [Fact]
    public async Task Waitlist_NotifiesEligibleRiders_WhenAdminLocksBookedPassenger()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-lock-driver@test.ee", "Driver");
        var (booked1Token, booked1UserId) = await RegisterAsync(factory, anonClient, "wl-lock-pax1@test.ee", "Booked1");
        var (booked2Token, _) = await RegisterAsync(factory, anonClient, "wl-lock-pax2@test.ee", "Booked2");
        var (wait1Token, wait1UserId) = await RegisterAsync(factory, anonClient, "wl-lock-w1@test.ee", "Wait1");
        var (wait2Token, wait2UserId) = await RegisterAsync(factory, anonClient, "wl-lock-w2@test.ee", "Wait2");
        await RegisterAsync(factory, anonClient, "wl-lock-admin@test.ee", "Admin");

        using (var roleScope = factory.Services.CreateScope())
        {
            var roleManager = roleScope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = roleScope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var adminUser = await userManager.FindByEmailAsync("wl-lock-admin@test.ee");
            await userManager.AddToRoleAsync(adminUser!, "Admin");
        }

        var adminLoginResp = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "wl-lock-admin@test.ee",
            Password = "Password1!"
        });
        adminLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminJwt = (await adminLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var booked1Client = CreateAuthenticatedClient(factory, booked1Token);
        using var booked2Client = CreateAuthenticatedClient(factory, booked2Token);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);
        using var adminClient = CreateAuthenticatedClient(factory, adminJwt.Token);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 2);
        await BookAndAcceptAsync(booked1Client, driverClient, offer.Id, personCount: 1);
        await BookAndAcceptAsync(booked2Client, driverClient, offer.Id, personCount: 1);

        (await wait1Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await wait2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var lockResp = await adminClient.PostAsync($"api/v1/Admin/users/{booked1UserId}/lock", null);
        lockResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var wait1Notifs = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        var wait2Notifs = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2Notifs!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.OfferWaitlistEntries
            .IgnoreQueryFilters()
            .Where(w => w.TransportOfferId == offer.Id)
            .ToListAsync();
        entries.Single(e => e.UserId == wait1UserId).NotifiedAt.Should().NotBeNull();
        entries.Single(e => e.UserId == wait2UserId).NotifiedAt.Should().BeNull();
    }

    [Fact]
    public async Task Waitlist_NotifiesEligibleRiders_WhenBookedPassengerDeletesProfile()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;
        var startAt = DateTime.UtcNow.AddDays(2);
        timeProvider.SetUtcNow(startAt.AddDays(-2));

        using var anonClient = factory.CreateClient();
        var (driverToken, _) = await RegisterAsync(factory, anonClient, "wl-del-driver@test.ee", "Driver");
        var (booked1Token, _) = await RegisterAsync(factory, anonClient, "wl-del-pax1@test.ee", "Booked1");
        var (booked2Token, _) = await RegisterAsync(factory, anonClient, "wl-del-pax2@test.ee", "Booked2");
        var (wait1Token, wait1UserId) = await RegisterAsync(factory, anonClient, "wl-del-w1@test.ee", "Wait1");
        var (wait2Token, wait2UserId) = await RegisterAsync(factory, anonClient, "wl-del-w2@test.ee", "Wait2");

        using var driverClient = CreateAuthenticatedClient(factory, driverToken);
        using var booked1Client = CreateAuthenticatedClient(factory, booked1Token);
        using var booked2Client = CreateAuthenticatedClient(factory, booked2Token);
        using var wait1Client = CreateAuthenticatedClient(factory, wait1Token);
        using var wait2Client = CreateAuthenticatedClient(factory, wait2Token);

        var offer = await CreateOfferAsync(driverClient, startAt, availableSeatCount: 2);
        await BookAndAcceptAsync(booked1Client, driverClient, offer.Id, personCount: 1);
        await BookAndAcceptAsync(booked2Client, driverClient, offer.Id, personCount: 1);

        (await wait1Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await wait2Client.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/waitlist", new JoinOfferWaitlistRequest { RequestedSeats = 2 }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var deleteResp = await booked1Client.DeleteAsync("api/v1/Account/Profile");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var wait1Notifs = await wait1Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait1Notifs!.Items.Should().ContainSingle(n =>
            n.TemplateKey == "notification.waitlistSeatOpened"
            && n.LinkUrl == $"/transportoffers/{offer.Id}");

        var wait2Notifs = await wait2Client.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20");
        wait2Notifs!.Items.Should().NotContain(n => n.TemplateKey == "notification.waitlistSeatOpened");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entries = await db.OfferWaitlistEntries
            .IgnoreQueryFilters()
            .Where(w => w.TransportOfferId == offer.Id)
            .ToListAsync();
        entries.Single(e => e.UserId == wait1UserId).NotifiedAt.Should().NotBeNull();
        entries.Single(e => e.UserId == wait2UserId).NotifiedAt.Should().BeNull();
    }
}