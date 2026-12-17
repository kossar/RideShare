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
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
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
            TransportOffer = offer
        };
        transport.Accept(DateTime.UtcNow.AddDays(-3));
        transport.Complete();
        db.Transports.Add(transport);
        await db.SaveChangesAsync();

        var seededReview = new Review(reviewerId, revieweeId, transport.Id, rating, "Great ride companion");
        seededReview.Publish(DateTime.UtcNow);
        db.Reviews.Add(seededReview);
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
            AcceptedPaymentMethods = ["Cash"],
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
        var (driverClient, _, _) = await CreateRegisteredClientAsync(factory, "Driver", "One", emailConfirmed: true);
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
        ibOffer.InstantBookExcludeRecentNoShows.Should().BeTrue();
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

        // Create Instant Book offer omitting InstantBookExcludeRecentNoShows -> defaults to true
        var defaultedPayload = new
        {
            StartLocation = new { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new { Make = "Skoda", Model = "Octavia", Number = "123DEF" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = new[] { "Cash" },
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5),
            InstantBookEnabled = true,
            InstantBookVerifiedOnly = false
        };
        var defaultedResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", defaultedPayload);
        defaultedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var defaultedOffer = await defaultedResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        defaultedOffer!.InstantBookExcludeRecentNoShows.Should().BeTrue();

        // Update offer to opt out of reliability guardrail while keeping Instant Book enabled
        defaultedOffer.InstantBookExcludeRecentNoShows = false;
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{defaultedOffer.Id}", defaultedOffer))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var optedOutOffer = await (await driverClient.GetAsync($"api/v1/TransportOffers/{defaultedOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        optedOutOffer!.InstantBookEnabled.Should().BeTrue();
        optedOutOffer.InstantBookExcludeRecentNoShows.Should().BeFalse();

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
        updatedDetail.InstantBookExcludeRecentNoShows.Should().BeFalse();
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

        // 1. Unverified user is blocked at the email verification gate (403 email_verification_required)
        var strictOffer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.0m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        var unverifiedResp = await unverifiedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{strictOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        unverifiedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var unverifiedProblem = await unverifiedResp.Content.ReadFromJsonAsync<ProblemDetails>();
        unverifiedProblem!.Extensions["code"]?.ToString().Should().Be(ApiErrorCodes.EmailVerificationRequired);

        // 2. MinRating 4.0 -> verified user with 0 reviews gets MinRatingNotMet
        var noRatingMatch = await (await noRatingClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{strictOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        noRatingMatch!.Status.Should().Be("Submitted");
        noRatingMatch.InstantBookFallback.Should().BeTrue();
        noRatingMatch.InstantBookFallbackReason.Should().Be("MinRatingNotMet");

        // 3. MinRating 4.0 -> verified user with rating 2.0 gets MinRatingNotMet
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

    [Fact]
    public async Task InstantBook_UnderpricedOrZeroPriceRequest_DoesNotAutoAcceptOrUnlockDriverContactPii()
    {
        var (factory, emailRecorder, pushRecorder, realtimeRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, driverEmail) = await CreateRegisteredClientAsync(factory, "Jaan", "Driver", emailConfirmed: true);
        var (zeroPriceClient, zeroPriceId, _) = await CreateRegisteredClientAsync(factory, "Zero", "Rider", emailConfirmed: true);
        var (discountedClient, discountedId, _) = await CreateRegisteredClientAsync(factory, "Disc", "Rider", emailConfirmed: true);
        var (fullPriceClient, fullPriceId, _) = await CreateRegisteredClientAsync(factory, "Full", "Rider", emailConfirmed: true);
        using var _dc = driverClient;
        using var _zc = zeroPriceClient;
        using var _dsc = discountedClient;
        using var _fc = fullPriceClient;

        // Give all three passengers 5-star reviews so account guardrails pass
        await SeedCompletedReviewForUserAsync(factory, driverId, zeroPriceId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, discountedId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, fullPriceId, rating: 5);

        var offer = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.0m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        // 1. Explicit 0 price on a 15 EUR Instant Book offer must NOT auto-accept or unlock driver PII
        var zeroResp = await zeroPriceClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 0m, Description = "Free ride please" });
        zeroResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var zeroMatch = await zeroResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        zeroMatch!.Status.Should().Be("Submitted");
        zeroMatch.ContactUnlocked.Should().BeFalse();
        zeroMatch.InstantBookFallback.Should().BeTrue();
        zeroMatch.InstantBookFallbackReason.Should().Be("PriceBelowListedFare");
        zeroMatch.Price.Should().Be(0m);

        var offerForZero = await zeroPriceClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        offerForZero!.RemainingSeatCount.Should().Be(3);
        offerForZero.ContactUnlocked.Should().BeFalse();
        offerForZero.Poster!.ContactUnlocked.Should().BeFalse();
        offerForZero.Poster.Email.Should().BeNull();
        offerForZero.Poster.PhoneNumber.Should().BeNull();
        offerForZero.StartLocation!.Address.Should().BeNull();
        offerForZero.Vehicle!.Number.Should().BeNull();

        // 2. Discounted price for 2 seats (25 EUR < 15 * 2 = 30 EUR) must NOT auto-accept or unlock driver PII
        var discountedResp = await discountedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 25m, Description = "Discount?" });
        discountedResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var discountedMatch = await discountedResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        discountedMatch!.Status.Should().Be("Submitted");
        discountedMatch.ContactUnlocked.Should().BeFalse();
        discountedMatch.InstantBookFallback.Should().BeTrue();
        discountedMatch.InstantBookFallbackReason.Should().Be("PriceBelowListedFare");

        var offerForDiscounted = await discountedClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        offerForDiscounted!.RemainingSeatCount.Should().Be(3);
        offerForDiscounted.ContactUnlocked.Should().BeFalse();
        offerForDiscounted.Poster!.Email.Should().BeNull();
        offerForDiscounted.Poster.PhoneNumber.Should().BeNull();

        // Driver received RequestReceived (not MatchAccepted) and no MatchAccepted email/push was sent for underpriced attempts
        var driverNotifs = await driverClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications");
        driverNotifs!.Items.Should().Contain(n => n.Type == "RequestReceived" && n.RelatedTransportId == zeroMatch.Id);
        driverNotifs.Items.Should().Contain(n => n.Type == "RequestReceived" && n.RelatedTransportId == discountedMatch.Id);
        driverNotifs.Items.Should().NotContain(n => n.Type == "MatchAccepted");
        emailRecorder.Sent.Should().Contain(e => e.ToEmail == driverEmail && e.Subject.Contains("New seat request received"));
        emailRecorder.Sent.Should().NotContain(e =>
            e.Subject.Contains("Instant booking confirmed") || e.Subject.Contains("Ride match accepted"));
        pushRecorder.Sent.Should().BeEmpty();
        realtimeRecorder.MatchEvents.Should().Contain(e => e.Event.TransportId == zeroMatch.Id && e.Event.Status == "Submitted");
        realtimeRecorder.MatchEvents.Should().Contain(e => e.Event.TransportId == discountedMatch.Id && e.Event.Status == "Submitted");

        // 3. Standard Instant Book auto-acceptance still works when explicit Price >= segmentUnitPrice * PersonCount
        var fullResp = await fullPriceClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 30m });
        fullResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var fullMatch = await fullResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        fullMatch!.Status.Should().Be("Accepted");
        fullMatch.ContactUnlocked.Should().BeTrue();
        fullMatch.InstantBookFallback.Should().BeFalse();
        fullMatch.InstantBookFallbackReason.Should().BeNull();

        var offerForFull = await fullPriceClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        offerForFull!.RemainingSeatCount.Should().Be(1);
        offerForFull.ContactUnlocked.Should().BeTrue();
    }

    [Fact]
    public async Task InstantBook_MultiStopSegmentUnderpricedRequest_FallsBackWhileExactSegmentOrOmittedPriceAutoAccepts()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, _, _) = await CreateRegisteredClientAsync(factory, "Driver", "Stops", emailConfirmed: true);
        var (underpricedClient, _, _) = await CreateRegisteredClientAsync(factory, "Under", "Stops", emailConfirmed: true);
        var (exactClient, _, _) = await CreateRegisteredClientAsync(factory, "Exact", "Stops", emailConfirmed: true);
        var (omittedClient, _, _) = await CreateRegisteredClientAsync(factory, "Omit", "Stops", emailConfirmed: true);
        using var _dc = driverClient;
        using var _uc = underpricedClient;
        using var _ec = exactClient;
        using var _oc = omittedClient;

        var offerReq = BuildOfferRequest(seats: 3, instantBookEnabled: true);
        offerReq.Price = 16m;
        offerReq.StopLocations =
        [
            new StopLocationModel
            {
                OrderIndex = 0,
                City = "Paide",
                Address = "Keskväljak 12",
                Latitude = 58.8856,
                Longitude = 25.5572,
                EstimatedOffsetMinutes = 50,
                PriceFromStart = 6m
            }
        ];

        var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offerReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideId = offer!.StopLocations![0].Id!.Value;

        // Tallinn -> Paide segment unit price is 6 EUR; 2 seats requires 12 EUR. Offering 11 EUR must NOT auto-accept.
        var underResp = await underpricedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 11m, DropoffStopId = paideId });
        underResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var underMatch = await underResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        underMatch!.Status.Should().Be("Submitted");
        underMatch.ContactUnlocked.Should().BeFalse();
        underMatch.InstantBookFallback.Should().BeTrue();
        underMatch.InstantBookFallbackReason.Should().Be("PriceBelowListedFare");

        // Offering exact segment fare (12 EUR for 2 seats) auto-accepts
        var exactResp = await exactClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2, Price = 12m, DropoffStopId = paideId });
        exactResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var exactMatch = await exactResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        exactMatch!.Status.Should().Be("Accepted");
        exactMatch.ContactUnlocked.Should().BeTrue();
        exactMatch.InstantBookFallback.Should().BeFalse();

        // Omitting price on Paide -> Tartu (segment unit price 10 EUR) auto-accepts with default fare
        var omitResp = await omittedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = null, PickupStopId = paideId });
        omitResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var omitMatch = await omitResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        omitMatch!.Status.Should().Be("Accepted");
        omitMatch.Price.Should().Be(10m);
        omitMatch.ContactUnlocked.Should().BeTrue();
        omitMatch.InstantBookFallback.Should().BeFalse();
    }

    [Fact]
    public async Task InstantBook_WhenPassengerHasOverlappingAcceptedMatch_FallsBackToSubmittedWithScheduleConflict()
    {
        var (factory, emailRecorder, _, realtimeRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driver1Client, _, _) = await CreateRegisteredClientAsync(factory, "Driver", "One", emailConfirmed: true);
        var (driver2Client, _, driver2Email) = await CreateRegisteredClientAsync(factory, "Driver", "Two", emailConfirmed: true);
        var (passengerClient, _, _) = await CreateRegisteredClientAsync(factory, "Rider", "Overlap", emailConfirmed: true);
        using var _d1 = driver1Client;
        using var _d2 = driver2Client;
        using var _p = passengerClient;

        var baseStartAt = DateTime.UtcNow.AddDays(6);

        var offer1Req = BuildOfferRequest(seats: 2, instantBookEnabled: true);
        offer1Req.StartAt = baseStartAt;
        var offer1 = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", offer1Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2Req = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        offer2Req.StartAt = baseStartAt.AddHours(1);
        var offer2 = (await (await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", offer2Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer3Req = BuildOfferRequest(originCity: "Pärnu", destCity: "Tallinn", seats: 2, instantBookEnabled: true);
        offer3Req.StartAt = baseStartAt.AddHours(3);
        var offer3 = (await (await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", offer3Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // 1. Passenger Instant Books Offer 1 -> Accepted
        var firstResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        firstResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstMatch = (await firstResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        firstMatch.Status.Should().Be("Accepted");
        firstMatch.InstantBookFallback.Should().BeFalse();

        // 2. Passenger Instant Books overlapping Offer 2 (+1h) -> falls back to Submitted with ScheduleConflict & PII masked
        var overlapResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        overlapResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var overlapMatch = (await overlapResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        overlapMatch.Status.Should().Be("Submitted");
        overlapMatch.ContactUnlocked.Should().BeFalse();
        overlapMatch.InstantBookFallback.Should().BeTrue();
        overlapMatch.InstantBookFallbackReason.Should().Be("ScheduleConflict");

        var offer2View = await passengerClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer2.Id}");
        offer2View!.RemainingSeatCount.Should().Be(2);
        offer2View.ContactUnlocked.Should().BeFalse();
        offer2View.Poster!.Email.Should().BeNull();
        offer2View.Poster.PhoneNumber.Should().BeNull();

        emailRecorder.Sent.Should().Contain(e => e.ToEmail == driver2Email && e.Subject.Contains("New seat request received"));
        realtimeRecorder.MatchEvents.Should().Contain(e => e.Event.TransportId == overlapMatch.Id && e.Event.Status == "Submitted");

        // 3. Passenger Instant Books non-overlapping Offer 3 (+3h) -> Accepted
        var nonOverlapResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer3.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        nonOverlapResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var nonOverlapMatch = (await nonOverlapResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        nonOverlapMatch.Status.Should().Be("Accepted");
        nonOverlapMatch.ContactUnlocked.Should().BeTrue();
        nonOverlapMatch.InstantBookFallback.Should().BeFalse();
        nonOverlapMatch.InstantBookFallbackReason.Should().BeNull();
    }

    [Fact]
    public async Task InstantBook_ConcurrentOverlappingRequestsBySamePassenger_AutoAcceptsOnlyOneAndFallsBackOther()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driver1Client, _, _) = await CreateRegisteredClientAsync(factory, "Drv", "RaceOne", emailConfirmed: true);
        var (driver2Client, _, _) = await CreateRegisteredClientAsync(factory, "Drv", "RaceTwo", emailConfirmed: true);
        var (passengerClient, passengerId, _) = await CreateRegisteredClientAsync(factory, "Pas", "Race", emailConfirmed: true);
        using var _d1 = driver1Client;
        using var _d2 = driver2Client;
        using var _p = passengerClient;

        var baseStartAt = DateTime.UtcNow.AddDays(9);

        var offer1Req = BuildOfferRequest(seats: 2, instantBookEnabled: true);
        offer1Req.StartAt = baseStartAt;
        var offer1 = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", offer1Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2Req = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        offer2Req.StartAt = baseStartAt.AddHours(1);
        var offer2 = (await (await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", offer2Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var payload = new RequestForOfferRequest { PersonCount = 1, Price = 15m };

        HttpResponseMessage[] responses;
        if (IsPostgres(factory))
        {
            responses = await Task.WhenAll(
                passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1.Id}", payload),
                passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer2.Id}", payload));
        }
        else
        {
            responses =
            [
                await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1.Id}", payload),
                await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer2.Id}", payload)
            ];
        }

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created);
        var matches = (await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<TransportMatchModel>())))
            .Select(m => m!)
            .ToArray();

        matches.Should().ContainSingle(m =>
            m.Status == "Accepted" && !m.InstantBookFallback && m.InstantBookFallbackReason == null);
        matches.Should().ContainSingle(m =>
            m.Status == "Submitted" && m.InstantBookFallback && m.InstantBookFallbackReason == "ScheduleConflict");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedCount = await db.Transports
            .AsNoTracking()
            .CountAsync(t => !t.IsDeleted && t.UserId == passengerId && t.Status == ETransportStatus.Accepted);
        acceptedCount.Should().Be(1);
    }

    [Fact]
    public async Task InstantBook_ConcurrentWithManualAcceptForSamePassenger_AllowsAtMostOneAcceptedMatch()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driver1Client, _, _) = await CreateRegisteredClientAsync(factory, "Drv", "Manual", emailConfirmed: true);
        var (driver2Client, _, _) = await CreateRegisteredClientAsync(factory, "Drv", "Instant", emailConfirmed: true);
        var (passengerClient, passengerId, _) = await CreateRegisteredClientAsync(factory, "Pas", "Hybrid", emailConfirmed: true);
        using var _d1 = driver1Client;
        using var _d2 = driver2Client;
        using var _p = passengerClient;

        var baseStartAt = DateTime.UtcNow.AddDays(10);

        var manualOfferReq = BuildOfferRequest(seats: 2, instantBookEnabled: false);
        manualOfferReq.StartAt = baseStartAt;
        var manualOffer = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", manualOfferReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var manualMatch = (await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{manualOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        manualMatch.Status.Should().Be("Submitted");

        var instantOfferReq = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        instantOfferReq.StartAt = baseStartAt.AddHours(1);
        var instantOffer = (await (await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", instantOfferReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        HttpResponseMessage acceptResp;
        HttpResponseMessage instantResp;
        if (IsPostgres(factory))
        {
            var acceptTask = driver1Client.PostAsync($"api/v1/Transports/{manualMatch.Id}/accept", null);
            var instantTask = passengerClient.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{instantOffer.Id}",
                new RequestForOfferRequest { PersonCount = 1, Price = 15m });
            var results = await Task.WhenAll(acceptTask, instantTask);
            acceptResp = results[0];
            instantResp = results[1];
        }
        else
        {
            acceptResp = await driver1Client.PostAsync($"api/v1/Transports/{manualMatch.Id}/accept", null);
            instantResp = await passengerClient.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{instantOffer.Id}",
                new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        }

        instantResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var instantMatch = (await instantResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        if (acceptResp.StatusCode == HttpStatusCode.OK)
        {
            instantMatch.Status.Should().Be("Submitted");
            instantMatch.InstantBookFallback.Should().BeTrue();
            instantMatch.InstantBookFallbackReason.Should().Be("ScheduleConflict");
        }
        else
        {
            acceptResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var conflictProblem = await acceptResp.Content.ReadFromJsonAsync<ProblemDetails>();
            conflictProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");
            instantMatch.Status.Should().Be("Accepted");
            instantMatch.InstantBookFallback.Should().BeFalse();
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedCount = await db.Transports
            .AsNoTracking()
            .CountAsync(t => !t.IsDeleted && t.UserId == passengerId && t.Status == ETransportStatus.Accepted);
        acceptedCount.Should().Be(1);
    }

    [Fact]
    public async Task InstantBook_WhenDriverHasOverlappingAcceptedMatch_FallsBackToSubmittedWithScheduleConflict()
    {
        var (factory, emailRecorder, _, realtimeRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, _, driverEmail) = await CreateRegisteredClientAsync(factory, "Driver", "Schedule", emailConfirmed: true);
        var (passenger1Client, _, _) = await CreateRegisteredClientAsync(factory, "Rider", "First", emailConfirmed: true);
        var (passenger2Client, _, _) = await CreateRegisteredClientAsync(factory, "Rider", "Second", emailConfirmed: true);
        var (passenger3Client, _, _) = await CreateRegisteredClientAsync(factory, "Rider", "Third", emailConfirmed: true);
        using var _dc = driverClient;
        using var _p1 = passenger1Client;
        using var _p2 = passenger2Client;
        using var _p3 = passenger3Client;

        var baseStartAt = DateTime.UtcNow.AddDays(11);

        var offer1Req = BuildOfferRequest(seats: 2, instantBookEnabled: true);
        offer1Req.StartAt = baseStartAt;
        var offer1 = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offer1Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2Req = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        offer2Req.StartAt = baseStartAt.AddHours(1);
        var offer2 = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offer2Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer3Req = BuildOfferRequest(originCity: "Pärnu", destCity: "Tallinn", seats: 2, instantBookEnabled: true);
        offer3Req.StartAt = baseStartAt.AddHours(3);
        var offer3 = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offer3Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // 1. Passenger 1 Instant Books Offer 1 -> Accepted
        var firstResp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        firstResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstMatch = (await firstResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        firstMatch.Status.Should().Be("Accepted");
        firstMatch.InstantBookFallback.Should().BeFalse();

        // 2. Passenger 2 Instant Books another seat on the SAME Offer 1 -> Accepted (same-offer exemption)
        var secondSeatResp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        secondSeatResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondSeatMatch = (await secondSeatResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        secondSeatMatch.Status.Should().Be("Accepted");
        secondSeatMatch.InstantBookFallback.Should().BeFalse();

        // 3. Passenger 3 Instant Books driver's overlapping Offer 2 (+1h) -> falls back to Submitted with ScheduleConflict
        var overlapResp = await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        overlapResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var overlapMatch = (await overlapResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        overlapMatch.Status.Should().Be("Submitted");
        overlapMatch.ContactUnlocked.Should().BeFalse();
        overlapMatch.InstantBookFallback.Should().BeTrue();
        overlapMatch.InstantBookFallbackReason.Should().Be("ScheduleConflict");

        var offer2View = await passenger3Client.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer2.Id}");
        offer2View!.RemainingSeatCount.Should().Be(2);
        offer2View.ContactUnlocked.Should().BeFalse();
        offer2View.Poster!.Email.Should().BeNull();
        offer2View.Poster.PhoneNumber.Should().BeNull();

        emailRecorder.Sent.Should().Contain(e => e.ToEmail == driverEmail && e.Subject.Contains("New seat request received"));
        realtimeRecorder.MatchEvents.Should().Contain(e => e.Event.TransportId == overlapMatch.Id && e.Event.Status == "Submitted");

        // 4. Passenger 3 Instant Books driver's non-overlapping Offer 3 (+3h) -> Accepted
        var nonOverlapResp = await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer3.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        nonOverlapResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var nonOverlapMatch = (await nonOverlapResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        nonOverlapMatch.Status.Should().Be("Accepted");
        nonOverlapMatch.ContactUnlocked.Should().BeTrue();
        nonOverlapMatch.InstantBookFallback.Should().BeFalse();
        nonOverlapMatch.InstantBookFallbackReason.Should().BeNull();
    }

    [Fact]
    public async Task InstantBook_ConcurrentOverlappingRequestsForSameDriver_AutoAcceptsOnlyOneAndFallsBackOther()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Drv", "RaceDriver", emailConfirmed: true);
        var (passenger1Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "DriverRaceOne", emailConfirmed: true);
        var (passenger2Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "DriverRaceTwo", emailConfirmed: true);
        using var _dc = driverClient;
        using var _p1 = passenger1Client;
        using var _p2 = passenger2Client;

        var baseStartAt = DateTime.UtcNow.AddDays(12);

        var offer1Req = BuildOfferRequest(seats: 2, instantBookEnabled: true);
        offer1Req.StartAt = baseStartAt;
        var offer1 = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offer1Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2Req = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        offer2Req.StartAt = baseStartAt.AddHours(1);
        var offer2 = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", offer2Req))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var payload = new RequestForOfferRequest { PersonCount = 1, Price = 15m };

        HttpResponseMessage[] responses;
        if (IsPostgres(factory))
        {
            responses = await Task.WhenAll(
                passenger1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1.Id}", payload),
                passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer2.Id}", payload));
        }
        else
        {
            responses =
            [
                await passenger1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer1.Id}", payload),
                await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer2.Id}", payload)
            ];
        }

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created);
        var matches = (await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<TransportMatchModel>())))
            .Select(m => m!)
            .ToArray();

        matches.Should().ContainSingle(m =>
            m.Status == "Accepted" && !m.InstantBookFallback && m.InstantBookFallbackReason == null);
        matches.Should().ContainSingle(m =>
            m.Status == "Submitted" && m.InstantBookFallback && m.InstantBookFallbackReason == "ScheduleConflict");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedCount = await db.Transports
            .AsNoTracking()
            .CountAsync(t => !t.IsDeleted && t.TransportOffer!.UserId == driverId && t.Status == ETransportStatus.Accepted);
        acceptedCount.Should().Be(1);
    }

    [Fact]
    public async Task InstantBook_ConcurrentWithManualAcceptForSameDriver_AllowsAtMostOneAcceptedOffer()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Drv", "HybridDriver", emailConfirmed: true);
        var (passenger1Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "ManualOne", emailConfirmed: true);
        var (passenger2Client, _, _) = await CreateRegisteredClientAsync(factory, "Pas", "InstantTwo", emailConfirmed: true);
        using var _dc = driverClient;
        using var _p1 = passenger1Client;
        using var _p2 = passenger2Client;

        var baseStartAt = DateTime.UtcNow.AddDays(13);

        var manualOfferReq = BuildOfferRequest(seats: 2, instantBookEnabled: false);
        manualOfferReq.StartAt = baseStartAt;
        var manualOffer = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", manualOfferReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var manualMatch = (await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{manualOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        manualMatch.Status.Should().Be("Submitted");

        var instantOfferReq = BuildOfferRequest(originCity: "Tallinn", destCity: "Pärnu", seats: 2, instantBookEnabled: true);
        instantOfferReq.StartAt = baseStartAt.AddHours(1);
        var instantOffer = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", instantOfferReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        HttpResponseMessage acceptResp;
        HttpResponseMessage instantResp;
        if (IsPostgres(factory))
        {
            var acceptTask = driverClient.PostAsync($"api/v1/Transports/{manualMatch.Id}/accept", null);
            var instantTask = passenger2Client.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{instantOffer.Id}",
                new RequestForOfferRequest { PersonCount = 1, Price = 15m });
            var results = await Task.WhenAll(acceptTask, instantTask);
            acceptResp = results[0];
            instantResp = results[1];
        }
        else
        {
            acceptResp = await driverClient.PostAsync($"api/v1/Transports/{manualMatch.Id}/accept", null);
            instantResp = await passenger2Client.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{instantOffer.Id}",
                new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        }

        instantResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var instantMatch = (await instantResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        if (acceptResp.StatusCode == HttpStatusCode.OK)
        {
            instantMatch.Status.Should().Be("Submitted");
            instantMatch.InstantBookFallback.Should().BeTrue();
            instantMatch.InstantBookFallbackReason.Should().Be("ScheduleConflict");
        }
        else
        {
            acceptResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var conflictProblem = await acceptResp.Content.ReadFromJsonAsync<ProblemDetails>();
            conflictProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");
            instantMatch.Status.Should().Be("Accepted");
            instantMatch.InstantBookFallback.Should().BeFalse();
        }

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedCount = await db.Transports
            .AsNoTracking()
            .CountAsync(t => !t.IsDeleted && t.TransportOffer!.UserId == driverId && t.Status == ETransportStatus.Accepted);
        acceptedCount.Should().Be(1);
    }

    [Fact]
    public async Task InstantBook_OfferDetail_ExposesViewerEligibilityForEligibleUnverifiedAndZeroReviewPassengers()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Jaan", "Driver", emailConfirmed: true);
        var (eligibleClient, eligibleUserId, _) = await CreateRegisteredClientAsync(factory, "Eli", "Gible", emailConfirmed: true);
        var (unverifiedClient, _, _) = await CreateRegisteredClientAsync(factory, "Unver", "Viewer", emailConfirmed: false);
        var (zeroReviewClient, _, _) = await CreateRegisteredClientAsync(factory, "First", "Rider", emailConfirmed: true);
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var _dc = driverClient;
        using var _ec = eligibleClient;
        using var _uc = unverifiedClient;
        using var _zc = zeroReviewClient;

        await SeedCompletedReviewForUserAsync(factory, driverId, eligibleUserId, rating: 5);

        var verifiedOnlyOffer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: null)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var minRatingOffer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: false, instantBookMinRating: 4.5m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var strictOffer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.0m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var regularOffer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 3, instantBookEnabled: false)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Eligible passenger (verified email + 5.0 rating)
        var eligibleStrict = await eligibleClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{strictOffer.Id}");
        eligibleStrict!.InstantBookEligible.Should().BeTrue();
        eligibleStrict.InstantBookIneligibleReason.Should().BeNull();

        // Unverified email passenger
        var unverifiedVerifiedOnly = await unverifiedClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{verifiedOnlyOffer.Id}");
        unverifiedVerifiedOnly!.InstantBookEligible.Should().BeFalse();
        unverifiedVerifiedOnly.InstantBookIneligibleReason.Should().Be("EmailNotVerified");

        var unverifiedStrict = await unverifiedClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{strictOffer.Id}");
        unverifiedStrict!.InstantBookEligible.Should().BeFalse();
        unverifiedStrict.InstantBookIneligibleReason.Should().Be("EmailNotVerifiedAndMinRatingNotMet");

        // Verified 0-review first-time passenger
        var zeroReviewMinRating = await zeroReviewClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{minRatingOffer.Id}");
        zeroReviewMinRating!.InstantBookEligible.Should().BeFalse();
        zeroReviewMinRating.InstantBookIneligibleReason.Should().Be("MinRatingNotMet");

        var zeroReviewStrict = await zeroReviewClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{strictOffer.Id}");
        zeroReviewStrict!.InstantBookEligible.Should().BeFalse();
        zeroReviewStrict.InstantBookIneligibleReason.Should().Be("MinRatingNotMet");

        var zeroReviewVerifiedOnly = await zeroReviewClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{verifiedOnlyOffer.Id}");
        zeroReviewVerifiedOnly!.InstantBookEligible.Should().BeTrue();
        zeroReviewVerifiedOnly.InstantBookIneligibleReason.Should().BeNull();

        // Owner, unauthenticated viewer, and non-Instant-Book offer remain null
        var ownerView = await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{strictOffer.Id}");
        ownerView!.InstantBookEligible.Should().BeNull();
        ownerView.InstantBookIneligibleReason.Should().BeNull();

        var anonView = await anonClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{strictOffer.Id}");
        anonView!.InstantBookEligible.Should().BeNull();
        anonView.InstantBookIneligibleReason.Should().BeNull();

        var regularView = await eligibleClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{regularOffer.Id}");
        regularView!.InstantBookEligible.Should().BeNull();
        regularView.InstantBookIneligibleReason.Should().BeNull();
    }

    [Fact]
    public async Task InstantBook_ReliabilityGuardrail_FallsBackForConfirmedNoShowAndLateCancels_AndAllowsDismissedOrOptOut()
    {
        var (factory, _, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Jaan", "Driver", emailConfirmed: true);
        var (noShowRiderClient, noShowRiderId, _) = await CreateRegisteredClientAsync(factory, "NoShow", "Rider", emailConfirmed: true);
        var (lateCancelRiderClient, lateCancelRiderId, _) = await CreateRegisteredClientAsync(factory, "Late", "Rider", emailConfirmed: true);
        var (dismissedNoShowRiderClient, dismissedNoShowRiderId, _) = await CreateRegisteredClientAsync(factory, "Cleared", "Rider", emailConfirmed: true);
        var (disputedNoShowRiderClient, disputedNoShowRiderId, _) = await CreateRegisteredClientAsync(factory, "Disputed", "Rider", emailConfirmed: true);
        var (reliableRiderClient, reliableRiderId, _) = await CreateRegisteredClientAsync(factory, "Reliable", "Rider", emailConfirmed: true);
        using var _dc = driverClient;
        using var _nc = noShowRiderClient;
        using var _lc = lateCancelRiderClient;
        using var _cc = dismissedNoShowRiderClient;
        using var _pc = disputedNoShowRiderClient;
        using var _rc = reliableRiderClient;

        // All riders have 5.0 star ratings so only the reliability guardrail differentiates them
        await SeedCompletedReviewForUserAsync(factory, driverId, noShowRiderId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, lateCancelRiderId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, dismissedNoShowRiderId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, disputedNoShowRiderId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, reliableRiderId, rating: 5);

        await SeedPastNoShowAsync(factory, driverId, noShowRiderId, DateTime.UtcNow.AddDays(-45), reportStatus: null);
        await SeedPastLateCancellationAsync(factory, driverId, lateCancelRiderId, DateTime.UtcNow.AddDays(-20));
        await SeedPastLateCancellationAsync(factory, driverId, lateCancelRiderId, DateTime.UtcNow.AddDays(-10));
        await SeedPastNoShowAsync(factory, driverId, dismissedNoShowRiderId, DateTime.UtcNow.AddDays(-15), reportStatus: EReportStatus.Dismissed, restoredCompleted: true);
        await SeedPastNoShowAsync(factory, driverId, disputedNoShowRiderId, DateTime.UtcNow.AddDays(-15), reportStatus: EReportStatus.Open, disputedAtUtc: DateTime.UtcNow.AddDays(-14));
        // 1 late cancellation (< 2) and an older (>90d) no-show should NOT trigger the guardrail
        await SeedPastLateCancellationAsync(factory, driverId, reliableRiderId, DateTime.UtcNow.AddDays(-5));
        await SeedPastNoShowAsync(factory, driverId, reliableRiderId, DateTime.UtcNow.AddDays(-95), reportStatus: null);

        var guardedOffer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 6, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.5m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        guardedOffer.InstantBookExcludeRecentNoShows.Should().BeTrue();

        var optOutReq = BuildOfferRequest(seats: 4, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.5m);
        optOutReq.StartAt = DateTime.UtcNow.AddDays(6);
        optOutReq.InstantBookExcludeRecentNoShows = false;
        var optOutOffer = (await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", optOutReq))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        optOutOffer.InstantBookExcludeRecentNoShows.Should().BeFalse();

        // Detail endpoint reflects viewer eligibility accurately
        var noShowView = await noShowRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{guardedOffer.Id}");
        noShowView!.InstantBookEligible.Should().BeFalse();
        noShowView.InstantBookIneligibleReason.Should().Be("ReliabilityGuardrailNotMet");

        var lateCancelView = await lateCancelRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{guardedOffer.Id}");
        lateCancelView!.InstantBookEligible.Should().BeFalse();
        lateCancelView.InstantBookIneligibleReason.Should().Be("ReliabilityGuardrailNotMet");

        var dismissedView = await dismissedNoShowRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{guardedOffer.Id}");
        dismissedView!.InstantBookEligible.Should().BeTrue();
        dismissedView.InstantBookIneligibleReason.Should().BeNull();

        var disputedView = await disputedNoShowRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{guardedOffer.Id}");
        disputedView!.InstantBookEligible.Should().BeTrue();
        disputedView.InstantBookIneligibleReason.Should().BeNull();

        // 1. Confirmed no-show in 90 days -> Submitted fallback, driver notified, driver can accept manually
        var noShowResp = await noShowRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{guardedOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        noShowResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var noShowMatch = (await noShowResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        noShowMatch.Status.Should().Be("Submitted");
        noShowMatch.InstantBookFallback.Should().BeTrue();
        noShowMatch.InstantBookFallbackReason.Should().Be("ReliabilityGuardrailNotMet");

        var driverNotifs = await (await driverClient.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.Items.Should().Contain(n => n.Type == "RequestReceived" && n.RelatedTransportId == noShowMatch.Id);

        var manualAcceptResp = await driverClient.PostAsync($"api/v1/Transports/{noShowMatch.Id}/Accept", content: null);
        manualAcceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedManually = (await manualAcceptResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        acceptedManually.Status.Should().Be("Accepted");

        // 2. >= 2 late cancellations in 90 days -> Submitted fallback
        var lateCancelResp = await lateCancelRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{guardedOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        lateCancelResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var lateCancelMatch = (await lateCancelResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        lateCancelMatch.Status.Should().Be("Submitted");
        lateCancelMatch.InstantBookFallback.Should().BeTrue();
        lateCancelMatch.InstantBookFallbackReason.Should().Be("ReliabilityGuardrailNotMet");

        // 3. Reversed/dismissed no-show, disputed-open no-show, and reliable passenger -> Accepted
        var dismissedMatch = (await (await dismissedNoShowRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{guardedOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        dismissedMatch.Status.Should().Be("Accepted");
        dismissedMatch.InstantBookFallback.Should().BeFalse();

        var disputedMatch = (await (await disputedNoShowRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{guardedOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        disputedMatch.Status.Should().Be("Accepted");
        disputedMatch.InstantBookFallback.Should().BeFalse();

        var reliableMatch = (await (await reliableRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{guardedOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        reliableMatch.Status.Should().Be("Accepted");
        reliableMatch.InstantBookFallback.Should().BeFalse();

        // 4. When InstantBookExcludeRecentNoShows is disabled, rider with confirmed no-show still Instant Books
        var optOutMatch = (await (await noShowRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{optOutOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        optOutMatch.Status.Should().Be("Accepted");
        optOutMatch.InstantBookFallback.Should().BeFalse();
    }

    [Fact]
    public async Task InstantBook_LateCancellationGuardrail_Uses90DayWindowWithoutReliabilityMetricsFanOut()
    {
        var tracker = new ReliabilityCallTracker();
        var email = new RecordingEmailSender();
        var push = new RecordingPushSender();
        var realtime = new RecordingRealtimeNotifier();

        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(email);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(push);
                services.RemoveAll<IRealtimeNotifier>();
                services.AddSingleton<IRealtimeNotifier>(realtime);
                services.AddSingleton(tracker);
                services.RemoveAll<IUnitOfWork>();
                services.AddScoped<IUnitOfWork>(sp =>
                    new ReliabilityTrackingUnitOfWork(ActivatorUtilities.CreateInstance<UnitOfWork>(sp), tracker));
            });
        });

        var (driverClient, driverId, _) = await CreateRegisteredClientAsync(factory, "Jaan", "Driver", emailConfirmed: true);
        var (blockedRiderClient, blockedRiderId, _) = await CreateRegisteredClientAsync(factory, "Blocked", "Canceller", emailConfirmed: true);
        var (borderlineRiderClient, borderlineRiderId, _) = await CreateRegisteredClientAsync(factory, "Borderline", "Rider", emailConfirmed: true);
        using var _dc = driverClient;
        using var _bc = blockedRiderClient;
        using var _rc = borderlineRiderClient;

        await SeedCompletedReviewForUserAsync(factory, driverId, blockedRiderId, rating: 5);
        await SeedCompletedReviewForUserAsync(factory, driverId, borderlineRiderId, rating: 5);

        // 2 late cancellations within 90 days -> triggers guardrail
        await SeedPastLateCancellationAsync(factory, driverId, blockedRiderId, DateTime.UtcNow.AddDays(-20));
        await SeedPastLateCancellationAsync(factory, driverId, blockedRiderId, DateTime.UtcNow.AddDays(-10));

        // 1 late cancellation within 90 days + 2 older than 90 days -> below threshold, remains eligible
        await SeedPastLateCancellationAsync(factory, driverId, borderlineRiderId, DateTime.UtcNow.AddDays(-5));
        await SeedPastLateCancellationAsync(factory, driverId, borderlineRiderId, DateTime.UtcNow.AddDays(-95));
        await SeedPastLateCancellationAsync(factory, driverId, borderlineRiderId, DateTime.UtcNow.AddDays(-110));

        var offer = (await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOfferRequest(seats: 4, instantBookEnabled: true, instantBookVerifiedOnly: true, instantBookMinRating: 4.5m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>())!;
        offer.InstantBookExcludeRecentNoShows.Should().BeTrue();

        tracker.Reset();
        var blockedView = await blockedRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        blockedView!.InstantBookEligible.Should().BeFalse();
        blockedView.InstantBookIneligibleReason.Should().Be(InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason);
        tracker.GetConfirmedNoShowCountCalls.Should().Be(1);
        tracker.GetLateCancellationCountCalls.Should().Be(1);
        tracker.GetReliabilityMetricsCalls.Should().Be(0);

        tracker.Reset();
        var borderlineView = await borderlineRiderClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}");
        borderlineView!.InstantBookEligible.Should().BeTrue();
        borderlineView.InstantBookIneligibleReason.Should().BeNull();
        tracker.GetConfirmedNoShowCountCalls.Should().Be(1);
        tracker.GetLateCancellationCountCalls.Should().Be(1);
        tracker.GetReliabilityMetricsCalls.Should().Be(0);

        tracker.Reset();
        var blockedReqResp = await blockedRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        blockedReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var blockedMatch = (await blockedReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        blockedMatch.Status.Should().Be("Submitted");
        blockedMatch.InstantBookFallback.Should().BeTrue();
        blockedMatch.InstantBookFallbackReason.Should().Be(InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason);
        tracker.GetConfirmedNoShowCountCalls.Should().Be(1);
        tracker.GetLateCancellationCountCalls.Should().Be(1);
        tracker.GetReliabilityMetricsCalls.Should().Be(0);

        tracker.Reset();
        var borderlineReqResp = await borderlineRiderClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        borderlineReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var borderlineMatch = (await borderlineReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        borderlineMatch.Status.Should().Be("Accepted");
        borderlineMatch.InstantBookFallback.Should().BeFalse();
        borderlineMatch.InstantBookFallbackReason.Should().BeNull();
        tracker.GetConfirmedNoShowCountCalls.Should().Be(1);
        tracker.GetLateCancellationCountCalls.Should().Be(1);
        tracker.GetReliabilityMetricsCalls.Should().Be(0);
    }

    private sealed class ReliabilityCallTracker
    {
        public int GetConfirmedNoShowCountCalls;
        public int GetLateCancellationCountCalls;
        public int GetReliabilityMetricsCalls;

        public void Reset()
        {
            Interlocked.Exchange(ref GetConfirmedNoShowCountCalls, 0);
            Interlocked.Exchange(ref GetLateCancellationCountCalls, 0);
            Interlocked.Exchange(ref GetReliabilityMetricsCalls, 0);
        }
    }

    private sealed class ReliabilityTrackingUnitOfWork(IUnitOfWork inner, ReliabilityCallTracker tracker) : IUnitOfWork
    {
        public ILocationRepository Locations => inner.Locations;
        public IVehicleRepository Vehicles => inner.Vehicles;
        public ITransportNeedRepository TransportNeeds => inner.TransportNeeds;
        public ITransportOfferRepository TransportOffers => inner.TransportOffers;
        public IOfferWaitlistRepository OfferWaitlists => inner.OfferWaitlists;
        public ITransportRepository Transports { get; } = new TrackingTransportRepository(inner.Transports, tracker);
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
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        private sealed class TrackingTransportRepository(ITransportRepository innerRepo, ReliabilityCallTracker tracker) : ITransportRepository
        {
            public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetMatchesForNeedAsync(needId, onlySubmitterUserId, viewerUserId, page, pageSize, status, cancellationToken);
            public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetMatchesForOfferAsync(offerId, onlySubmitterUserId, viewerUserId, page, pageSize, status, cancellationToken);
            public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) =>
                innerRepo.GetMatchDtoByIdAsync(id, viewerUserId, cancellationToken);
            public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForDecisionAsync(id, cancellationToken);
            public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) =>
                innerRepo.LockParentListingForDecisionAsync(transport, cancellationToken);
            public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) =>
                innerRepo.TryTransitionDecisionStatusAsync(transport, expectedStatus, newStatus, cancellationReason, respondedAtUtc, cancelledByUserId, cancelledAtUtc, isLateCancellation, wasAccepted, cancellationToken);
            public Task<bool> TryCompleteAndClaimReviewRemindersAsync(Transport transport, DateTime completedAtUtc, DateTime reviewRemindersClaimedUntilUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryCompleteAndClaimReviewRemindersAsync(transport, completedAtUtc, reviewRemindersClaimedUntilUtc, cancellationToken);
            public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetChatAccessInfoAsync(id, cancellationToken);
            public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetReviewAccessInfoAsync(id, cancellationToken);
            public Task LockForReviewSubmissionAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.LockForReviewSubmissionAsync(transportId, cancellationToken);
            public Task LockForShareLinkAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.LockForShareLinkAsync(transportId, cancellationToken);
            public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.HasActiveSubmissionForNeedAsync(needId, userId, cancellationToken);
            public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.HasActiveSubmissionForOfferAsync(offerId, userId, cancellationToken);
            public Task<bool> HasOverlappingAcceptedMatchAsync(Guid userId, DateTime startAtUtc, TimeSpan conflictWindow, Guid? excludeOfferIdForDriver = null, CancellationToken cancellationToken = default) =>
                innerRepo.HasOverlappingAcceptedMatchAsync(userId, startAtUtc, conflictWindow, excludeOfferIdForDriver, cancellationToken);
            public Task<bool> HasOverlappingAcceptedMatchAsync(Guid userId, DateTime startAtUtc, TimeSpan conflictWindow, Guid? excludeOfferIdForDriver, Guid? excludeOfferId, Guid? excludeNeedId, CancellationToken cancellationToken = default) =>
                innerRepo.HasOverlappingAcceptedMatchAsync(userId, startAtUtc, conflictWindow, excludeOfferIdForDriver, excludeOfferId, excludeNeedId, cancellationToken);
            public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
                innerRepo.HasAcceptedMatchForNeedAsync(needId, cancellationToken);
            public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedOfferSeatCountForNeedAsync(needId, cancellationToken);
            public Task<AcceptedNeedMatchInfo?> GetAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedMatchForNeedAsync(needId, cancellationToken);
            public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedSeatCountForOfferAsync(offerId, cancellationToken);
            public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedBookedSegmentsForOfferAsync(offerId, cancellationToken);
            public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, Guid? excludeTransportId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedBookedSegmentsForOfferAsync(offerId, excludeTransportId, cancellationToken);
            public Task<IReadOnlyList<BookedSegmentInfo>> GetActiveBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveBookedSegmentsForOfferAsync(offerId, cancellationToken);
            public Task UpdateOfferActiveEstimatedPickupsAsync(Guid offerId, DateTime offerStartAtUtc, IReadOnlyList<RouteStopInfo> activeStops, CancellationToken cancellationToken = default) =>
                innerRepo.UpdateOfferActiveEstimatedPickupsAsync(offerId, offerStartAtUtc, activeStops, cancellationToken);
            public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) =>
                innerRepo.GetSchedulePagedAsync(userId, page, pageSize, includePast, timeframe, status, needsReview, cancellationToken);
            public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast, ScheduleTimeframeFilter? timeframe, ScheduleStatusFilter? status, bool needsReview, ScheduleRoleFilter? role, CancellationToken cancellationToken = default) =>
                innerRepo.GetSchedulePagedAsync(userId, page, pageSize, includePast, timeframe, status, needsReview, role, cancellationToken);
            public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast, ScheduleTimeframeFilter? timeframe, ScheduleStatusFilter? status, bool needsReview, ScheduleRoleFilter? role, bool needsAction, CancellationToken cancellationToken = default) =>
                innerRepo.GetSchedulePagedAsync(userId, page, pageSize, includePast, timeframe, status, needsReview, role, needsAction, cancellationToken);
            public Task<int> GetScheduleNeedsActionCountAsync(Guid userId, ScheduleRoleFilter? role = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetScheduleNeedsActionCountAsync(userId, role, cancellationToken);
            public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetConversationsPagedAsync(userId, page, pageSize, cancellationToken);
            public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetOfferBroadcastInfoAsync(offerId, cancellationToken);
            public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedMatchesForOfferBroadcastAsync(offerId, cancellationToken);
            public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetDueForCompletionAsync(cutoffUtc, batchSize, cancellationToken);
            public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryMarkAsCompletedAsync(transportId, completedAtUtc, cancellationToken);
            public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, DateTime? reviewRemindersClaimedUntilUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryMarkAsCompletedAsync(transportId, completedAtUtc, reviewRemindersClaimedUntilUtc, cancellationToken);
            public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.GetDueCompletionInfoByIdAsync(transportId, cancellationToken);
            public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetPendingReviewRemindersAsync(batchSize, cancellationToken);
            public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetPendingReviewRemindersAsync(utcNow, batchSize, cancellationToken);
            public Task<bool> TryClaimReviewRemindersAsync(Guid transportId, DateTime utcNow, DateTime leaseUntilUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryClaimReviewRemindersAsync(transportId, utcNow, leaseUntilUtc, cancellationToken);
            public Task ReleaseReviewRemindersClaimAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.ReleaseReviewRemindersClaimAsync(transportId, cancellationToken);
            public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.MarkReviewRemindersProcessedAsync(transportId, processedAtUtc, cancellationToken);
            public Task<bool> TryReportNoShowAsync(Transport transport, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) =>
                innerRepo.TryReportNoShowAsync(transport, expectedStatus, reportedByUserId, reportedAtUtc, reason, cancellationToken);
            public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetOverdueSubmittedAsync(utcNow, batchSize, cancellationToken);
            public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryMarkAsExpiredAsync(transportId, expiredAtUtc, cancellationToken);
            public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetCompletedRidesCountForUserAsync(userId, cancellationToken);
            public Task<int> GetPriorCompletedRidesCountAsync(Guid viewerUserId, Guid counterpartUserId, CancellationToken cancellationToken = default) =>
                innerRepo.GetPriorCompletedRidesCountAsync(viewerUserId, counterpartUserId, cancellationToken);
            public Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(Guid userId, int maxCount = 3, CancellationToken cancellationToken = default) =>
                innerRepo.GetFrequentRoutesAsync(userId, maxCount, cancellationToken);
            public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetNoShowCountForUserAsync(userId, cancellationToken);
            public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.GetConfirmedNoShowCountCalls);
                return innerRepo.GetConfirmedNoShowCountInWindowAsync(userId, windowStartUtc, cancellationToken);
            }
            public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.GetLateCancellationCountCalls);
                return innerRepo.GetLateCancellationCountInWindowAsync(userId, windowStartUtc, cancellationToken);
            }
            public Task<bool> TryRestoreCompletedFromNoShowAsync(Transport transport, DateTime restoredAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryRestoreCompletedFromNoShowAsync(transport, restoredAtUtc, cancellationToken);
            public Task<bool> TryUpdateCheckInAsync(Transport transport, bool isDriver, RideCheckIn checkIn, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.TryUpdateCheckInAsync(transport, isDriver, checkIn, modifiedAtUtc, cancellationToken);
            public Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.GetReliabilityMetricsCalls);
                return innerRepo.GetReliabilityMetricsForUserAsync(userId, cancellationToken);
            }
            public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveUpcomingMatchCountForUserAsync(userId, utcNow, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveMatchInfosForOfferAsync(offerId, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveMatchInfosForOffersAsync(offerIds, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveMatchInfosForNeedAsync(needId, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveMatchInfosForNeedsAsync(needIds, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetUpcomingActiveMatchInfosForUserAsync(userId, utcNow, cancellationToken);
            public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.HasHistoricalOrPastAcceptedMatchForOfferAsync(offerId, utcNow, cancellationToken);
            public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.HasHistoricalOrPastAcceptedMatchForNeedAsync(needId, utcNow, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetCancellableMatchInfosForOfferAsync(offerId, utcNow, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetCancellableMatchInfosForNeedAsync(needId, utcNow, cancellationToken);
            public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) =>
                innerRepo.CancelMatchesAsync(transportIds, allowedStatuses, cancellationReason, cancellationToken);
            public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, Guid? cancelledByUserId, DateTime? cancelledAtUtc, IReadOnlyCollection<Guid>? lateCancellationTransportIds = null, CancellationToken cancellationToken = default) =>
                innerRepo.CancelMatchesAsync(transportIds, allowedStatuses, cancellationReason, cancelledByUserId, cancelledAtUtc, lateCancellationTransportIds, cancellationToken);
            public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) =>
                innerRepo.GetSubmittedMatchInfosBetweenUsersAsync(userAId, userBId, cancellationToken);
            public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.HasUpcomingAcceptedMatchBetweenUsersAsync(userAId, userBId, utcNow, cancellationToken);
            public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.GetCalendarExportInfoAsync(transportId, cancellationToken);
            public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) =>
                innerRepo.GetShareAccessInfoAsync(transportId, cancellationToken);
            public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedRidesForDepartureRemindersAsync(minStartAtUtc, maxStartAtUtc, batchSize, afterStartAtUtc, afterTransportId, cancellationToken);
            public Task<IReadOnlyList<PendingMatchTriageCandidate>> GetPendingMatchesForTriageRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPendingMatchesForTriageRemindersAsync(minStartAtUtc, maxStartAtUtc, batchSize, afterStartAtUtc, afterTransportId, cancellationToken);
            public Task<IReadOnlyList<AcceptedOfferMatchInfo>> GetAcceptedOfferMatchesAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetAcceptedOfferMatchesAsync(offerId, cancellationToken);
            public Transport Add(Transport transport) => innerRepo.Add(transport);
        }
    }

    private static async Task SeedPastNoShowAsync(
        WebApplicationFactory<Program> factory,
        Guid reporterDriverId,
        Guid accusedPassengerId,
        DateTime noShowReportedAtUtc,
        EReportStatus? reportStatus,
        DateTime? disputedAtUtc = null,
        bool restoredCompleted = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var loc1 = new Location { UserId = reporterDriverId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var loc2 = new Location { UserId = reporterDriverId, Country = "Estonia", City = "Tartu", Address = "Riia 1" };
        var veh = new Vehicle { UserId = reporterDriverId, Make = "Skoda", Model = "Octavia", Number = $"NSH{Guid.NewGuid():N}"[..8] };
        var need = new TransportNeed
        {
            UserId = accusedPassengerId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            PersonCount = 1,
            Price = 10m,
            IsAd = false,
            StartAt = noShowReportedAtUtc.AddHours(-2)
        };
        var offer = new TransportOffer
        {
            UserId = reporterDriverId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            Vehicle = veh,
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = false,
            StartAt = noShowReportedAtUtc.AddHours(-2)
        };
        var transport = new Transport
        {
            UserId = accusedPassengerId,
            TransportNeed = need,
            TransportOffer = offer
        };
        transport.Accept(noShowReportedAtUtc.AddDays(-1));
        transport.ReportNoShow(reporterDriverId, noShowReportedAtUtc, "Did not show up");
        if (restoredCompleted)
        {
            transport.RestoreCompletedFromNoShow();
        }
        db.Transports.Add(transport);
        await db.SaveChangesAsync();

        if (reportStatus.HasValue)
        {
            var report = Report.CreateForNoShow(
                reporterDriverId,
                transport.Id,
                accusedPassengerId,
                targetAdId: null,
                targetAdType: null,
                reason: "NoShow");
            if (disputedAtUtc.HasValue)
            {
                report.FileNoShowDispute(accusedPassengerId, "Was at wrong stop", disputedAtUtc.Value);
            }

            if (reportStatus.Value == EReportStatus.Dismissed)
            {
                report.Dismiss(reporterDriverId, "Reversed by moderator", noShowReportedAtUtc.AddHours(1));
            }
            else if (reportStatus.Value == EReportStatus.Resolved)
            {
                report.Resolve(reporterDriverId, "Upheld by moderator", noShowReportedAtUtc.AddHours(1));
            }

            db.Reports.Add(report);
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedPastLateCancellationAsync(
        WebApplicationFactory<Program> factory,
        Guid driverId,
        Guid passengerId,
        DateTime cancelledAtUtc)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var loc1 = new Location { UserId = driverId, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
        var loc2 = new Location { UserId = driverId, Country = "Estonia", City = "Tartu", Address = "Riia 1" };
        var veh = new Vehicle { UserId = driverId, Make = "Skoda", Model = "Octavia", Number = $"LTC{Guid.NewGuid():N}"[..8] };
        var need = new TransportNeed
        {
            UserId = passengerId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            PersonCount = 1,
            Price = 10m,
            IsAd = false,
            StartAt = cancelledAtUtc.AddHours(6)
        };
        var offer = new TransportOffer
        {
            UserId = driverId,
            StartLocation = loc1,
            DestinationLocation = loc2,
            Vehicle = veh,
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = false,
            StartAt = cancelledAtUtc.AddHours(6)
        };
        var transport = new Transport
        {
            UserId = passengerId,
            TransportNeed = need,
            TransportOffer = offer
        };
        transport.Accept(cancelledAtUtc.AddDays(-1));
        transport.Cancel("Last minute change", passengerId, cancelledAtUtc, isLateCancellation: true);
        db.Transports.Add(transport);
        await db.SaveChangesAsync();
    }
}