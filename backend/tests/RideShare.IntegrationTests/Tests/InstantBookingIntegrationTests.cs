using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class InstantBookingIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public InstantBookingIntegrationTests(RideShareWebApplicationFactory factory)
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

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public ConcurrentQueue<(IReadOnlyCollection<Guid> Participants, MatchStatusChangedEvent Event)> MatchEvents { get; } = new();

        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyMatchStatusChangedAsync(
            IReadOnlyCollection<Guid> participantUserIds,
            MatchStatusChangedEvent matchStatusChanged,
            CancellationToken cancellationToken = default)
        {
            MatchEvents.Enqueue((participantUserIds.ToArray(), matchStatusChanged));
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender Email, RecordingPushSender Push, RecordingRealtimeNotifier Realtime)
        CreateFactoryWithRecorders()
    {
        var email = new RecordingEmailSender();
        var push = new RecordingPushSender();
        var realtime = new RecordingRealtimeNotifier();

        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(email);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(push);
                services.RemoveAll<IRealtimeNotifier>();
                services.AddSingleton<IRealtimeNotifier>(realtime);
            });
        });

        return (factory, email, push, realtime);
    }

    private static bool IsPostgres(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsNpgsql();
    }

    private static async Task<(HttpClient Client, Guid UserId, string Email)> CreateRegisteredClientAsync(
        WebApplicationFactory<Program> factory,
        string firstName,
        string lastName,
        bool emailConfirmed = false)
    {
        var email = $"ib-{Guid.NewGuid():N}@rideshare.ee";
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = "+372 5550 1111"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        if (emailConfirmed)
        {
            using var scope = factory.Services.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(jwt.UserId.ToString());
            user!.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
        }

        return (client, jwt.UserId, email);
    }

    private static async Task SeedCompletedReviewForUserAsync(
        WebApplicationFactory<Program> factory,
        Guid reviewerId,
        Guid revieweeId,
        int rating)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var loc1 = new Location { UserId = reviewerId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var loc2 = new Location { UserId = reviewerId, Country = "Estonia", City = "Tartu", Address = "Riia 1" };
        var veh = new Vehicle { UserId = revieweeId, Make = "Skoda", Model = "Octavia", Number = $"REV{Guid.NewGuid():N}"[..8] };
        var need = new TransportNeed
        {
            UserId = reviewerId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            PersonCount = 1,
            Price = 10m,
            IsAd = false,
            StartAt = DateTime.UtcNow.AddDays(-2)
        };
        var offer = new TransportOffer
        {
            UserId = revieweeId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            Vehicle = veh,
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = false,
            StartAt = DateTime.UtcNow.AddDays(-2)
        };
        var transport = new Transport
        {
            UserId = reviewerId,
            TransportNeed = need,
            TransportOffer = offer,
            Status = ETransportStatus.Completed
        };
        db.Transports.Add(transport);
        await db.SaveChangesAsync();

        db.Reviews.Add(new Review
        {
            TransportId = transport.Id,
            ReviewerId = reviewerId,
            RevieweeId = revieweeId,
            Rating = rating,
            Comment = "Great ride companion"
        });
        await db.SaveChangesAsync();
    }

    private static CreateUpdateTransportOfferModel BuildOfferRequest(
        string originCity = "Tallinn",
        string destCity = "Tartu",
        int seats = 3,
        bool instantBookEnabled = false,
        bool instantBookVerifiedOnly = false,
        decimal? instantBookMinRating = null) => new()
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123IBK" },
            AvailableSeatCount = seats,
            Price = 15m,
            IsAd = true,
            Description = "Instant book ride",
            StartAt = DateTime.UtcNow.AddDays(4),
            InstantBookEnabled = instantBookEnabled,
            InstantBookVerifiedOnly = instantBookVerifiedOnly,
            InstantBookMinRating = instantBookMinRating
        };

    [Fact]
    public async Task InstantBook_CreateUpdateFilterAndValidation_WorksEndToEnd()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        var (driverClient, _, _) = await CreateRegisteredClientAsync(factory, "Driver", "One");
        using var _c = driverClient;

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";

        // Invalid min rating -> 400 ValidationProblemDetails
        var invalidRatingResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(originCity, "Tartu", instantBookEnabled: true, instantBookMinRating: 5.5m));
        invalidRatingResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await invalidRatingResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("InstantBookMinRating");

        // Create Instant Book offer with guardrails
        var ibResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(originCity, "Tartu", instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.5m));
        ibResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var ibOffer = await ibResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        ibOffer!.InstantBookEnabled.Should().BeTrue();
        ibOffer.InstantBookVerifiedOnly.Should().BeTrue();
        ibOffer.InstantBookMinRating.Should().Be(4.5m);

        // Create regular offer without Instant Book
        var regResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(originCity, "Pärnu", instantBookEnabled: false));
        regResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var regOffer = await regResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        regOffer!.InstantBookEnabled.Should().BeFalse();

        // Filter instantBookOnly=true returns only Instant Book offer
        var filtered = await (await driverClient.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&instantBookOnly=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        filtered!.Items.Should().ContainSingle(x => x.Id == ibOffer.Id);
        filtered.Items[0].InstantBookEnabled.Should().BeTrue();
        filtered.Items[0].InstantBookVerifiedOnly.Should().BeTrue();
        filtered.Items[0].InstantBookMinRating.Should().Be(4.5m);

        // Update offer to disable Instant Book -> clears guardrails cleanly
        var detail = await (await driverClient.GetAsync($"api/v1/TransportOffers/{ibOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        detail!.InstantBookEnabled = false;
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{ibOffer.Id}", detail))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedDetail = await (await driverClient.GetAsync($"api/v1/TransportOffers/{ibOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        updatedDetail!.InstantBookEnabled.Should().BeFalse();
        updatedDetail.InstantBookVerifiedOnly.Should().BeFalse();
        updatedDetail.InstantBookMinRating.Should().BeNull();
    }

    [Fact]
    public async Task InstantBook_EligiblePassenger_AutoAcceptsDecrementsSeatsAndEmitsNotificationsAndRealtime()
    {
        var (factory, emailRecorder, pushRecorder, realtimeRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, driverEmail) = await CreateRegisteredClientAsync(factory, "Jaan", "Tamm", emailConfirmed: true);
        var (passengerClient, passengerId, passengerEmail) = await CreateRegisteredClientAsync(factory, "Kati", "Kask", emailConfirmed: true);
        using var _dc = driverClient;
        using var _pc = passengerClient;

        // Register a push device for passenger and driver to verify push delivery
        await passengerClient.PostAsJsonAsync("api/v1/Devices", new { platform = "iOS", pushToken = $"tok-p-{Guid.NewGuid():N}", deviceName = "iPhone" });
        await driverClient.PostAsJsonAsync("api/v1/Devices", new { platform = "Android", pushToken = $"tok-d-{Guid.NewGuid():N}", deviceName = "Pixel" });

        // Give passenger a 5-star review so minRating 4.0 passes
        await SeedCompletedReviewForUserAsync(factory, driverId, passengerId, rating: 5);

        var offer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 2, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.0m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        var bookResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m, Description = "Ready!" });
        bookResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var match = await bookResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        match!.Status.Should().Be("Accepted");
        match.ContactUnlocked.Should().BeTrue();
        match.InstantBookFallback.Should().BeFalse();
        match.InstantBookFallbackReason.Should().BeNull();

        // Offer remaining seats decremented atomically from 2 to 1
        var offerAfter = await (await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        offerAfter!.RemainingSeatCount.Should().Be(1);
        offerAfter.ContactUnlocked.Should().BeTrue();

        // In-app MatchAccepted notifications sent to passenger and driver
        var passengerNotifs = await (await passengerClient.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        passengerNotifs!.Items.Should().Contain(n => n.Type == "MatchAccepted" && n.RelatedTransportId == match.Id);

        var driverNotifs = await (await driverClient.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.Items.Should().Contain(n => n.Type == "MatchAccepted" && n.RelatedTransportId == match.Id);

        // Email and push notifications dispatched
        emailRecorder.Sent.Should().Contain(e => e.ToEmail == passengerEmail);
        emailRecorder.Sent.Should().Contain(e => e.ToEmail == driverEmail);
        pushRecorder.Sent.Should().Contain(p => p.UserId == passengerId && p.NotificationType == "MatchAccepted");
        pushRecorder.Sent.Should().Contain(p => p.UserId == driverId && p.NotificationType == "MatchAccepted");

        // SignalR MatchStatusChanged event broadcast with Accepted status to both participants
        realtimeRecorder.MatchEvents.Should().Contain(e =>
            e.Event.TransportId == match.Id
            && e.Event.Status == "Accepted"
            && e.Participants.Contains(passengerId)
            && e.Participants.Contains(driverId));
    }

    [Fact]
    public async Task InstantBook_GuardrailFailures_FallBackToSubmittedWithClearReason()
    {
        var (factory, _, _, realtimeRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Jaan", "Driver", emailConfirmed: true);
        var (unverifiedClient, _, _) = await CreateRegisteredClientAsync(factory, "Unver", "Rider", emailConfirmed: false);
        var (noRatingClient, _, _) = await CreateRegisteredClientAsync(factory, "New", "Rider", emailConfirmed: true);
        var (lowRatingClient, lowRatingUserId, _) = await CreateRegisteredClientAsync(factory, "Low", "Rider", emailConfirmed: true);
        using var _dc = driverClient;
        using var _uc = unverifiedClient;
        using var _nc = noRatingClient;
        using var _lc = lowRatingClient;

        await SeedCompletedReviewForUserAsync(factory, driverId, lowRatingUserId, rating: 2);

        // 1. Verified-only + MinRating 4.0 -> unverified user without reviews gets EmailNotVerifiedAndMinRatingNotMet
        var strictOffer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.0m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        var bothFailResp = await unverifiedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{strictOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        bothFailResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var bothFailMatch = await bothFailResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        bothFailMatch!.Status.Should().Be("Submitted");
        bothFailMatch.InstantBookFallback.Should().BeTrue();
        bothFailMatch.InstantBookFallbackReason.Should().Be("EmailNotVerifiedAndMinRatingNotMet");
        bothFailMatch.ContactUnlocked.Should().BeFalse();

        // 2. Verified-only -> unverified user gets EmailNotVerified
        var verifiedOnlyOffer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: null)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        var emailFailMatch = await (await unverifiedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{verifiedOnlyOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        emailFailMatch!.Status.Should().Be("Submitted");
        emailFailMatch.InstantBookFallback.Should().BeTrue();
        emailFailMatch.InstantBookFallbackReason.Should().Be("EmailNotVerified");

        // 3. MinRating 4.0 -> verified user with 0 reviews gets MinRatingNotMet
        var noRatingMatch = await (await noRatingClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{strictOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        noRatingMatch!.Status.Should().Be("Submitted");
        noRatingMatch.InstantBookFallback.Should().BeTrue();
        noRatingMatch.InstantBookFallbackReason.Should().Be("MinRatingNotMet");

        // 4. MinRating 4.0 -> verified user with rating 2.0 gets MinRatingNotMet
        var lowRatingMatch = await (await lowRatingClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{strictOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        lowRatingMatch!.Status.Should().Be("Submitted");
        lowRatingMatch.InstantBookFallback.Should().BeTrue();
        lowRatingMatch.InstantBookFallbackReason.Should().Be("MinRatingNotMet");

        // Remaining seats untouched when falling back to Submitted
        var strictOfferAfter = await (await driverClient.GetAsync($"api/v1/TransportOffers/{strictOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        strictOfferAfter!.RemainingSeatCount.Should().Be(3);

        // Driver received RequestReceived notification & SignalR Submitted event
        var driverNotifs = await (await driverClient.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.Items.Should().Contain(n => n.Type == "RequestReceived" && n.RelatedTransportId == lowRatingMatch.Id);

        realtimeRecorder.MatchEvents.Should().Contain(e =>
            e.Event.TransportId == lowRatingMatch.Id && e.Event.Status == "Submitted");
    }

    [Fact]
    public async Task InstantBook_ConcurrentBookingRequests_PreventOverbooking()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, _, _) = await CreateRegisteredClientAsync(factory, "Driver", "Cap", emailConfirmed: true);
        var (p1Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "One", emailConfirmed: true);
        var (p2Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "Two", emailConfirmed: true);
        using var _dc = driverClient;
        using var _p1 = p1Client;
        using var _p2 = p2Client;

        var offer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 1, instantBookEnabled: true)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        var payload = new RequestForOfferRequest { PersonCount = 1, Price = 15m };

        HttpResponseMessage resp1;
        HttpResponseMessage resp2;
        if (IsPostgres(factory))
        {
            var t1 = p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", payload);
            var t2 = p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", payload);
            var results = await Task.WhenAll(t1, t2);
            resp1 = results[0];
            resp2 = results[1];
        }
        else
        {
            resp1 = await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", payload);
            resp2 = await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", payload);
        }

        new[] { resp1.StatusCode, resp2.StatusCode }
            .Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);

        var offerAfter = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        offerAfter!.RemainingSeatCount.Should().Be(0);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedSeats = await db.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted && t.TransportOfferId == offer.Id && t.Status == ETransportStatus.Accepted)
            .SumAsync(t => t.TransportNeed!.PersonCount);
        acceptedSeats.Should().Be(1);
    }
}