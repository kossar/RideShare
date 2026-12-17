using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.API.Hubs;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Services;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class LiveLocationIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public LiveLocationIntegrationTests(RideShareWebApplicationFactory factory)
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
        int permitLimit = 30)
    {
        var timeProvider = new MutableTimeProvider();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"live_loc_{Guid.NewGuid():N}");
            if (enableRateLimiting)
            {
                builder.UseSetting("RateLimiting:Enabled", "true");
                builder.UseSetting("RateLimiting:LiveLocationPermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("RateLimiting:LiveLocationWindowSeconds", "60");
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
            });
        });
        return (factory, timeProvider);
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
    public async Task LiveLocation_EnforcesAuthWindowGatingSignalRScheduleTripShareAndExpiryCleanup()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var acceptedPassengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var submittedPassengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bystanderClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ll-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0001", "Jaan", "Tamm");
        var acceptedToken = await RegisterAsync(factory, acceptedPassengerClient, $"ll-acc-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0002", "Kati", "Kask");
        var submittedToken = await RegisterAsync(factory, submittedPassengerClient, $"ll-sub-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0003", "Mari", "Mets");
        var bystanderToken = await RegisterAsync(factory, bystanderClient, $"ll-bys-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0004", "Peeter", "Puu");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        acceptedPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", acceptedToken);
        submittedPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", submittedToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        await using var driverHub = CreateHubConnection(factory, driverToken);
        await using var acceptedHub = CreateHubConnection(factory, acceptedToken);
        await using var submittedHub = CreateHubConnection(factory, submittedToken);
        await using var bystanderHub = CreateHubConnection(factory, bystanderToken);

        var driverEvents = new ConcurrentQueue<RideLocationUpdatedEvent>();
        var acceptedEvents = new ConcurrentQueue<RideLocationUpdatedEvent>();
        var submittedEvents = new ConcurrentQueue<RideLocationUpdatedEvent>();
        var bystanderEvents = new ConcurrentQueue<RideLocationUpdatedEvent>();

        driverHub.On<RideLocationUpdatedEvent>(RidesHub.Events.RideLocationUpdated, e => driverEvents.Enqueue(e));
        acceptedHub.On<RideLocationUpdatedEvent>(RidesHub.Events.RideLocationUpdated, e => acceptedEvents.Enqueue(e));
        submittedHub.On<RideLocationUpdatedEvent>(RidesHub.Events.RideLocationUpdated, e => submittedEvents.Enqueue(e));
        bystanderHub.On<RideLocationUpdatedEvent>(RidesHub.Events.RideLocationUpdated, e => bystanderEvents.Enqueue(e));

        await driverHub.StartAsync();
        await acceptedHub.StartAsync();
        await submittedHub.StartAsync();
        await bystanderHub.StartAsync();

        var baseNow = timeProvider.GetUtcNow().UtcDateTime;
        var startAt = baseNow.AddHours(3);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.437, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.378, Longitude = 26.729 },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "555LIV" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // 1. Unauthenticated caller is rejected with 401
        var anonPost = await anonClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536
        });
        anonPost.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Offer with 0 matches is gated even if clock is inside active window
        timeProvider.SetUtcNow(startAt.AddMinutes(-30));
        var noMatchPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536
        });
        noMatchPost.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Reset clock before creating/accepting matches
        timeProvider.SetUtcNow(baseNow);

        var acceptedReqResp = await acceptedPassengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        acceptedReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var acceptedMatch = (await acceptedReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var submittedReqResp = await submittedPassengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        submittedReqResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Only Submitted match (not yet Accepted) is still gated with 409 even inside active window
        timeProvider.SetUtcNow(startAt.AddMinutes(-30));
        var submittedOnlyPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536
        });
        submittedOnlyPost.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Accept first passenger
        timeProvider.SetUtcNow(baseNow);
        var acceptResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{acceptedMatch.Id}/accept", new { });
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Create TripShare link for accepted match
        var shareResp = await acceptedPassengerClient.PostAsync($"api/v1/Transports/{acceptedMatch.Id}/share-link", null);
        shareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var shareLink = (await shareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        // 4. Outside window (StartAt - 2h < StartAt - 1h): gated with 409 on both POST and DELETE
        timeProvider.SetUtcNow(startAt.AddHours(-2));
        var tooEarlyPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536
        });
        tooEarlyPost.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var tooEarlyDelete = await driverClient.DeleteAsync($"api/v1/TransportOffers/{offer.Id}/live-location");
        tooEarlyDelete.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 5. Non-owner (accepted passenger / bystander) forbidden
        timeProvider.SetUtcNow(startAt.AddMinutes(-30));
        var passengerPost = await acceptedPassengerClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536
        });
        passengerPost.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var bystanderDelete = await bystanderClient.DeleteAsync($"api/v1/TransportOffers/{offer.Id}/live-location");
        bystanderDelete.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 6. Invalid coordinates rejected with 400
        var invalidCoords = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 95,
            Longitude = 24.7536
        });
        invalidCoords.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7. Inside active window [StartAt - 1h, StartAt + 6h]: driver updates location -> SignalR, Schedule, TripShare
        var firstPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.437,
            Longitude = 24.7536,
            Heading = 120
        });
        firstPost.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstLoc = (await firstPost.Content.ReadFromJsonAsync<LiveLocationModel>())!;
        firstLoc.Latitude.Should().Be(59.437);
        firstLoc.Longitude.Should().Be(24.7536);
        firstLoc.Heading.Should().Be(120);
        firstLoc.ExpiresAtUtc.Should().BeCloseTo(firstLoc.UpdatedAtUtc + LiveDriverLocation.DefaultTtl, TimeSpan.FromSeconds(1));

        var receivedFirst = await WaitForEventAsync(
            acceptedEvents,
            e => e.TransportOfferId == offer.Id && e.IsActive && Math.Abs((e.Latitude ?? 0) - 59.437) < 0.0001);
        receivedFirst.Heading.Should().Be(120);

        // Second update overwrites latest-only coordinates
        var secondPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.410,
            Longitude = 24.790,
            Heading = 185
        });
        secondPost.StatusCode.Should().Be(HttpStatusCode.OK);

        var receivedSecond = await WaitForEventAsync(
            acceptedEvents,
            e => e.TransportOfferId == offer.Id && e.IsActive && Math.Abs((e.Latitude ?? 0) - 59.410) < 0.0001);
        receivedSecond.Longitude.Should().Be(24.790);

        await Task.Delay(150);
        driverEvents.Should().BeEmpty();
        submittedEvents.Should().BeEmpty();
        bystanderEvents.Should().BeEmpty();

        // ScheduleItemModel exposes latest coords to driver and accepted passenger, NOT to submitted passenger
        var driverSchedule = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        var driverItem = driverSchedule!.Items.Should().ContainSingle(i => i.Id == acceptedMatch.Id).Subject;
        driverItem.TransportOfferId.Should().Be(offer.Id);
        driverItem.CanShareLiveLocation.Should().BeTrue();
        driverItem.LiveLocation.Should().NotBeNull();
        driverItem.LiveLocation!.Latitude.Should().Be(59.410);

        var paxSchedule = await acceptedPassengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        var paxItem = paxSchedule!.Items.Should().ContainSingle(i => i.Id == acceptedMatch.Id).Subject;
        paxItem.CanShareLiveLocation.Should().BeFalse();
        paxItem.LiveLocation.Should().NotBeNull();
        paxItem.LiveLocation!.Latitude.Should().Be(59.410);
        paxItem.LiveLocation.Longitude.Should().Be(24.790);

        var subSchedule = await submittedPassengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        subSchedule!.Items.Should().OnlyContain(i => i.LiveLocation == null && !i.CanShareLiveLocation);

        // TransportMatchModel (for-offer & by-id) exposes latest coords to accepted passenger & driver,
        // NOT to submitted passenger or non-participant callers
        var paxMatches = await acceptedPassengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        var paxMatch = paxMatches!.Items.Should().ContainSingle(m => m.Id == acceptedMatch.Id).Subject;
        paxMatch.LiveLocation.Should().NotBeNull();
        paxMatch.LiveLocation!.Latitude.Should().Be(59.410);
        paxMatch.LiveLocation.Longitude.Should().Be(24.790);
        paxMatch.LiveLocation.Heading.Should().Be(185);

        var paxMatchById = await acceptedPassengerClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{acceptedMatch.Id}");
        paxMatchById!.LiveLocation.Should().NotBeNull();
        paxMatchById.LiveLocation!.Latitude.Should().Be(59.410);

        var subMatches = await submittedPassengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        subMatches!.Items.Should().NotBeEmpty();
        subMatches.Items.Should().OnlyContain(m => m.LiveLocation == null);

        var driverMatches = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        driverMatches!.Items.Should().ContainSingle(m => m.Id == acceptedMatch.Id)
            .Which.LiveLocation.Should().NotBeNull();
        driverMatches.Items.Where(m => m.Status != "Accepted")
            .Should().OnlyContain(m => m.LiveLocation == null);

        var bystanderByIdResp = await bystanderClient.GetAsync($"api/v1/Transports/{acceptedMatch.Id}");
        bystanderByIdResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var bystanderMatches = await bystanderClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        bystanderMatches!.Items.Should().BeEmpty();

        using (var repoScope = factory.Services.CreateScope())
        {
            var uow = repoScope.ServiceProvider.GetRequiredService<RideShare.Application.Interfaces.IUnitOfWork>();
            var nonParticipantDto = await uow.Transports.GetMatchDtoByIdAsync(acceptedMatch.Id, Guid.NewGuid());
            nonParticipantDto.Should().NotBeNull();
            nonParticipantDto!.LiveLocation.Should().BeNull();
        }

        // PublicTripShareModel exposes latest coords while sharing is active
        var publicShare = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{shareLink.Token}");
        publicShare.Should().NotBeNull();
        publicShare!.LiveLocation.Should().NotBeNull();
        publicShare.LiveLocation!.Latitude.Should().Be(59.410);
        publicShare.LiveLocation.Longitude.Should().Be(24.790);

        // 8. Expiry hides coordinates immediately and background sweep clears DB columns
        timeProvider.SetUtcNow(startAt.AddMinutes(-10));
        var expiredPaxSchedule = await acceptedPassengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        expiredPaxSchedule!.Items.Should().ContainSingle(i => i.Id == acceptedMatch.Id)
            .Which.LiveLocation.Should().BeNull();

        var expiredPaxMatches = await acceptedPassengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        expiredPaxMatches!.Items.Should().ContainSingle(m => m.Id == acceptedMatch.Id)
            .Which.LiveLocation.Should().BeNull();

        var expiredPublicShare = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{shareLink.Token}");
        expiredPublicShare!.LiveLocation.Should().BeNull();

        using (var sweepScope = factory.Services.CreateScope())
        {
            var completionService = sweepScope.ServiceProvider.GetRequiredService<IRideCompletionService>();
            await completionService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
        }

        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            dbOffer.LiveLatitude.Should().BeNull();
            dbOffer.LiveLongitude.Should().BeNull();
            dbOffer.LiveLocationExpiresAtUtc.Should().BeNull();
        }

        // 9. Driver stops sharing via DELETE -> broadcasts IsActive=false to accepted passenger
        var rePost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.350,
            Longitude = 25.010
        });
        rePost.StatusCode.Should().Be(HttpStatusCode.OK);

        var stopResp = await driverClient.DeleteAsync($"api/v1/TransportOffers/{offer.Id}/live-location");
        stopResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var stoppedEvent = await WaitForEventAsync(
            acceptedEvents,
            e => e.TransportOfferId == offer.Id && !e.IsActive);
        stoppedEvent.Latitude.Should().BeNull();
        stoppedEvent.Longitude.Should().BeNull();

        var afterStopShare = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{shareLink.Token}");
        afterStopShare!.LiveLocation.Should().BeNull();

        // 10. Completing the accepted match automatically clears live coordinates
        var thirdPost = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 58.500,
            Longitude = 26.500
        });
        thirdPost.StatusCode.Should().Be(HttpStatusCode.OK);

        timeProvider.SetUtcNow(startAt.AddMinutes(5));
        var completeResp = await driverClient.PostAsync($"api/v1/Transports/{acceptedMatch.Id}/complete", null);
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            dbOffer.LiveLatitude.Should().BeNull();
            dbOffer.LiveLongitude.Should().BeNull();
            dbOffer.LiveLocationExpiresAtUtc.Should().BeNull();
        }

        var completedShare = await anonClient.GetFromJsonAsync<PublicTripShareModel>($"api/v1/TripShares/{shareLink.Token}");
        completedShare!.Status.Should().Be("Completed");
        completedShare.LiveLocation.Should().BeNull();
    }

    [Fact]
    public async Task LiveLocation_EnforcesRateLimiting_ClearsOnLastCancellation_AndSupportsOfferForNeed()
    {
        var (factory, timeProvider) = CreateConfiguredFactory(enableRateLimiting: true, permitLimit: 2);
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger1Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ll-rl-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0011", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(factory, passenger1Client, $"ll-rl-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0012", "Kati", "Kask");
        var p2Token = await RegisterAsync(factory, passenger2Client, $"ll-rl-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0013", "Mari", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        var baseNow = timeProvider.GetUtcNow().UtcDateTime;
        var startAt = baseNow.AddHours(2);

        // Offer with two accepted passengers
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "777LVE" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var m1 = (await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var m2 = (await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{m1.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{m2.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Enter active window [StartAt - 1h, StartAt + 6h]
        timeProvider.SetUtcNow(startAt.AddMinutes(-30));

        // Rate limit: 2 permitted, 3rd returns 429 TooManyRequests
        var ok1 = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest { Latitude = 59.1, Longitude = 24.7 });
        var ok2 = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest { Latitude = 59.2, Longitude = 24.7 });
        var limited = await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest { Latitude = 59.3, Longitude = 24.7 });

        ok1.StatusCode.Should().Be(HttpStatusCode.OK);
        ok2.StatusCode.Should().Be(HttpStatusCode.OK);
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();

        // Cancelling 1 of 2 accepted matches keeps live location active for passenger 2
        (await passenger1Client.PostAsJsonAsync($"api/v1/Transports/{m1.Id}/cancel", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        var p2Sched = await passenger2Client.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=upcoming");
        p2Sched!.Items.Should().ContainSingle(i => i.Id == m2.Id)
            .Which.LiveLocation.Should().NotBeNull();

        // Cancelling the last accepted match clears live location automatically
        (await passenger2Client.PostAsJsonAsync($"api/v1/Transports/{m2.Id}/cancel", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            dbOffer.LiveLatitude.Should().BeNull();
            dbOffer.LiveLocationExpiresAtUtc.Should().BeNull();
        }

        // Also verify OfferForNeed counter-offer exposes TransportOfferId on driver's ScheduleItemModel
        var needStartAt = startAt.AddHours(1);
        var needResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = needStartAt
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var offerForNeedResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            AvailableSeatCount = 2,
            Price = 12m,
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "999NED" }
        });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needMatch = (await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passenger1Client.PostAsJsonAsync($"api/v1/Transports/{needMatch.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        timeProvider.SetUtcNow(needStartAt.AddMinutes(-20));
        var drvSched = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=upcoming");
        var drvNeedItem = drvSched!.Items.Should().ContainSingle(i => i.Id == needMatch.Id).Subject;
        drvNeedItem.TargetAdType.Should().Be("Need");
        drvNeedItem.TransportOfferId.Should().Be(needMatch.TransportOfferId);
        drvNeedItem.CanShareLiveLocation.Should().BeTrue();
    }

    [Fact]
    public async Task LiveLocation_OfferForNeed_ExposesLiveLocationOnForNeedMatchesAndHidesWhenStopped()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ll-need-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0021", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"ll-need-pax-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0022", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var baseNow = timeProvider.GetUtcNow().UtcDateTime;
        var needStartAt = baseNow.AddHours(2);

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = needStartAt
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var offerForNeedResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            AvailableSeatCount = 2,
            Price = 12m,
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "999NED" }
        });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needMatch = (await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passengerClient.PostAsJsonAsync($"api/v1/Transports/{needMatch.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        timeProvider.SetUtcNow(needStartAt.AddMinutes(-20));
        var needLocPost = await driverClient.PostAsJsonAsync(
            $"api/v1/TransportOffers/{needMatch.TransportOfferId}/live-location",
            new UpdateLiveLocationRequest { Latitude = 58.385, Longitude = 24.497, Heading = 210 });
        needLocPost.StatusCode.Should().Be(HttpStatusCode.OK);

        var needMatches = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        var acceptedNeedMatch = needMatches!.Items.Should().ContainSingle(m => m.Id == needMatch.Id).Subject;
        acceptedNeedMatch.LiveLocation.Should().NotBeNull();
        acceptedNeedMatch.LiveLocation!.Latitude.Should().Be(58.385);
        acceptedNeedMatch.LiveLocation.Longitude.Should().Be(24.497);
        acceptedNeedMatch.LiveLocation.Heading.Should().Be(210);

        (await driverClient.DeleteAsync($"api/v1/TransportOffers/{needMatch.TransportOfferId}/live-location"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterStopMatches = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        afterStopMatches!.Items.Should().ContainSingle(m => m.Id == needMatch.Id)
            .Which.LiveLocation.Should().BeNull();
    }

    [Fact]
    public async Task DeleteProfile_AfterDepartureWhileSharingLiveLocation_ClearsCoordinatesCancelsMatchAndHidesLiveLocation()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var pendingPassengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherDriverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherPassengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"ll-del-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0031", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"ll-del-pax-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0032", "Kati", "Kask");
        var pendingToken = await RegisterAsync(factory, pendingPassengerClient, $"ll-del-pnd-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0033", "Peeter", "Puu");
        var otherDriverToken = await RegisterAsync(factory, otherDriverClient, $"ll-del-odrv-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0034", "Mati", "Mets");
        var otherPassengerToken = await RegisterAsync(factory, otherPassengerClient, $"ll-del-opax-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0035", "Liis", "Lepp");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        pendingPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pendingToken);
        otherDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherDriverToken);
        otherPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherPassengerToken);

        var startAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(2);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "549DEL" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var acceptedMatch = (await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{acceptedMatch.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        var submittedMatch = (await (await pendingPassengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Unrelated in-progress ride whose live location must stay untouched
        var otherOfferResp = await otherDriverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "549OTH" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        otherOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherOffer = (await otherOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var otherMatch = (await (await otherPassengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{otherOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await otherDriverClient.PostAsJsonAsync($"api/v1/Transports/{otherMatch.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Advance clock past StartAt (inside the 2-hour post-departure live-location window)
        timeProvider.SetUtcNow(startAt.AddMinutes(30));

        (await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.1234,
            Longitude = 25.5678,
            Heading = 145
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await otherDriverClient.PostAsJsonAsync($"api/v1/TransportOffers/{otherOffer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 58.9001,
            Longitude = 24.8002,
            Heading = 90
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Before deletion: passenger sees live location in schedule and transport detail
        var preSchedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=all");
        preSchedule!.Items.Should().ContainSingle(i => i.Id == acceptedMatch.Id)
            .Which.LiveLocation.Should().NotBeNull();
        var preDetail = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{acceptedMatch.Id}");
        preDetail!.LiveLocation.Should().NotBeNull();

        // Driver deletes account while ride is in progress
        var deleteResp = await driverClient.DeleteAsync("api/v1/Account/Profile");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Database verification: coordinates cleared, both active post-departure matches cancelled, unrelated driver untouched
        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == offer.Id);
            dbOffer.LiveLatitude.Should().BeNull();
            dbOffer.LiveLongitude.Should().BeNull();
            dbOffer.LiveHeading.Should().BeNull();
            dbOffer.LiveLocationUpdatedAtUtc.Should().BeNull();
            dbOffer.LiveLocationExpiresAtUtc.Should().BeNull();

            var dbAccepted = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == acceptedMatch.Id);
            dbAccepted.Status.Should().Be(ETransportStatus.Cancelled);
            dbAccepted.CancellationReason.Should().Be("Participant account was deleted.");

            var dbSubmitted = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == submittedMatch.Id);
            dbSubmitted.Status.Should().Be(ETransportStatus.Cancelled);

            var dbOtherOffer = await db.TransportOffer.AsNoTracking().SingleAsync(o => o.Id == otherOffer.Id);
            dbOtherOffer.LiveLatitude.Should().BeApproximately(58.9001, 0.0001);
        }

        // API verification: schedule and transport detail no longer expose LiveLocation
        var postSchedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=all");
        postSchedule!.Items.Should().NotContain(i => i.Id == acceptedMatch.Id && i.LiveLocation != null);

        var postCancelledSchedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=all&status=cancelled");
        var postScheduleItem = postCancelledSchedule!.Items.Should().ContainSingle(i => i.Id == acceptedMatch.Id).Subject;
        postScheduleItem.Status.Should().Be("Cancelled");
        postScheduleItem.LiveLocation.Should().BeNull();

        var postDetail = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{acceptedMatch.Id}");
        postDetail!.Status.Should().Be("Cancelled");
        postDetail.LiveLocation.Should().BeNull();
    }

    [Fact]
    public async Task LiveLocationProjections_HideCoordinates_WhenDriverUserIsDeletedEvenIfCoordinatesPersist()
    {
        var (factory, timeProvider) = CreateConfiguredFactory();
        using var _ = factory;

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"ll-proj-drv-{Guid.NewGuid():N}@rideshare.ee";
        var driverToken = await RegisterAsync(factory, driverClient, driverEmail, "+372 5700 0041", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(factory, passengerClient, $"ll-proj-pax-{Guid.NewGuid():N}@rideshare.ee", "+372 5700 0042", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var startAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(2);
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "549PRJ" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var match = (await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{match.Id}/accept", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        timeProvider.SetUtcNow(startAt.AddMinutes(30));
        (await driverClient.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/live-location", new UpdateLiveLocationRequest
        {
            Latitude = 59.2222,
            Longitude = 25.3333,
            Heading = 180
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Simulate stale persisted coordinates on an Accepted match whose driver was soft-deleted
        using (var dbScope = factory.Services.CreateScope())
        {
            var db = dbScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var driverUser = await db.Users.SingleAsync(u => u.Email == driverEmail);
            driverUser.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        var schedule = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged?timeframe=all");
        schedule!.Items.Should().ContainSingle(i => i.Id == match.Id)
            .Which.LiveLocation.Should().BeNull();

        var detail = await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{match.Id}");
        detail!.LiveLocation.Should().BeNull();
    }
}