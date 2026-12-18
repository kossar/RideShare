using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class TransportMatchingTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public TransportMatchingTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private bool IsPostgres()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsNpgsql();
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private Task<string> RegisterAsync(HttpClient client, string email, string phone, string firstName, string lastName) =>
        RegisterAsync(_factory, client, email, phone, firstName, lastName);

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
    public async Task OfferForNeed_FullLifecycle_EnforcesOwnershipAndPreventsSelfMatching()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();
        using var bystanderClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"p-{Guid.NewGuid():N}@rideshare.ee", "+372 5100 0001", "Kati", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"d-{Guid.NewGuid():N}@rideshare.ee", "+372 5100 0002", "Jaan", "Tamm");
        var bystanderToken = await RegisterAsync(bystanderClient, $"b-{Guid.NewGuid():N}@rideshare.ee", "+372 5100 0003", "Peeter", "Paju");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        // Passenger creates a need for 2 people
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerRequest = new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 14m,
            Description = "Võin peale võtta"
        };

        // Self-matching rejected (400)
        var selfMatch = await passengerClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", offerRequest);
        selfMatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Insufficient seats rejected (400)
        var tooFewSeats = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = offerRequest.Vehicle,
            AvailableSeatCount = 1,
            Price = 14m
        });
        tooFewSeats.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Driver submits valid offer (201)
        var submitResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", offerRequest);
        submitResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await submitResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        match!.Status.Should().Be("Submitted");
        match.CanDecide.Should().BeFalse();
        match.CanCancel.Should().BeTrue();

        // Duplicate active offer by same driver rejected (409)
        var duplicateResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", offerRequest);
        duplicateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Driver cannot accept their own offer (403)
        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        // Bystander cannot accept, decline, cancel, or see driver's offer
        (await bystanderClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await bystanderClient.PostAsync($"api/v1/Transports/{match.Id}/cancel", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        var bystanderList = await (await bystanderClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        bystanderList!.Items.Should().BeEmpty();

        // Passenger owner sees incoming offer (contact PII & plate masked while Submitted) and accepts it
        var ownerList = await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        ownerList!.Items.Should().ContainSingle();
        ownerList.Items[0].CanDecide.Should().BeTrue();
        ownerList.Items[0].ContactUnlocked.Should().BeFalse();
        ownerList.Items[0].Submitter!.ContactUnlocked.Should().BeFalse();
        ownerList.Items[0].Submitter!.Email.Should().BeNull();
        ownerList.Items[0].Submitter!.PhoneNumber.Should().BeNull();
        ownerList.Items[0].Vehicle!.Number.Should().BeNull();

        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        accepted!.Status.Should().Be("Accepted");
        accepted.ContactUnlocked.Should().BeTrue();
        accepted.Submitter!.ContactUnlocked.Should().BeTrue();
        accepted.Submitter.PhoneNumber.Should().Be("+372 5100 0002");
        accepted.Vehicle!.Number.Should().Be("123ABC");

        // Driver cancels accepted match with reason; overlong reason is rejected with 400
        var invalidCancelResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/cancel",
            new CancelTransportRequest { Reason = new string('a', 301) });
        invalidCancelResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var cancelResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/cancel",
            new CancelTransportRequest { Reason = "  Car needs urgent repair  " });
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await cancelResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        cancelled!.Status.Should().Be("Cancelled");
        cancelled.CancellationReason.Should().Be("Car needs urgent repair");

        var ownerAfterCancel = await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        ownerAfterCancel!.Items.Should().ContainSingle(x => x.Id == match.Id && x.CancellationReason == "Car needs urgent repair");
    }

    [Fact]
    public async Task RequestForOffer_EnforcesSeatCapacityAndDecline()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0001", "Toomas", "Kivi");
        var p1Token = await RegisterAsync(passenger1Client, $"p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0002", "Anna", "Lepik");
        var p2Token = await RegisterAsync(passenger2Client, $"p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0003", "Mati", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        // Driver creates an offer with 2 seats
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "777XYZ" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Self-matching rejected
        var selfReq = await driverClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1 });
        selfReq.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Both passengers submit 2-seat requests while seats are still open
        var p1Resp = await passenger1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2, Description = "Kahekesi" });
        p1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m1 = await p1Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        m1!.Price.Should().Be(20m);

        var p2Resp = await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2, Price = 18m, Description = "Ka kahekesi" });
        p2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m2 = await p2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        m2!.Price.Should().Be(18m);

        // Driver accepts passenger 1 (uses all 2 seats)
        (await driverClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        // Accepting passenger 2 exceeds available seats -> 409 Conflict
        (await driverClient.PostAsync($"api/v1/Transports/{m2!.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);

        // Driver declines passenger 2 -> 200 Denied
        var declineResp = await driverClient.PostAsync($"api/v1/Transports/{m2.Id}/decline", null);
        declineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var declined = await declineResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        declined!.Status.Should().Be("Denied");

        // Invalid state transitions return 409 Conflict
        (await driverClient.PostAsync($"api/v1/Transports/{m1.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);
        (await driverClient.PostAsync($"api/v1/Transports/{m2.Id}/decline", null)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);
        (await passenger2Client.PostAsync($"api/v1/Transports/{m2.Id}/cancel", null)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);

        // New request on a full offer returns 409 Conflict
        (await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task MatchingEndpoints_RequireAuth_AndBlockCounterEntityIdorAndSecondNeedAccept()
    {
        using var anonClient = CreateClient();
        (await anonClient.GetAsync($"api/v1/Transports/for-need/{Guid.NewGuid()}")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{Guid.NewGuid()}", new RequestForOfferRequest { PersonCount = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var driver2Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"sec-d1-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0001", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, $"sec-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0002", "Kati", "Kask");
        var driver2Token = await RegisterAsync(driver2Client, $"sec-d2-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0003", "Mati", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver2Token);

        // SEC-02 regression: passenger cannot PUT their non-ad counterNeed to overwrite driver's location or self-accept
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "555AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var reqResp = await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1 });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Attempt to hijack counterNeed via PUT must fail with 404
        var hijackPut = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{match!.TransportNeedId}", new UpdateTransportNeedRequest
        {
            Id = match.TransportNeedId,
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "HACKED", Address = "X" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "HACKED", Address = "Y" },
            PersonCount = 1,
            Price = 1m,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        hijackPut.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Passenger still cannot accept or decline their own request
        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/decline", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        // Bystander cannot decline
        (await driver2Client.PostAsync($"api/v1/Transports/{match.Id}/decline", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        // Second offer on a TransportNeed cannot be accepted once one offer is already Accepted
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "B" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var d1Offer = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        var d2Offer = await (await driver2Client.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 14m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passengerClient.PostAsync($"api/v1/Transports/{d1Offer!.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await passengerClient.PostAsync($"api/v1/Transports/{d2Offer!.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RequestForOffer_MultiPassengerBooking_TracksRemainingSeatsAndRestoresOnCancel()
    {
        using var driverClient = CreateClient();
        using var p1Client = CreateClient();
        using var p2Client = CreateClient();
        using var p3Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"mp-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(p1Client, $"mp-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(p2Client, $"mp-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0003", "Mati", "Mets");
        var p3Token = await RegisterAsync(p3Client, $"mp-p3-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0004", "Mari", "Kivi");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        p1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        p2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        p3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "321MPR" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        offer!.RemainingSeatCount.Should().Be(3);

        // All 3 passengers submit requests before seats are accepted
        var m1 = await (await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m2 = await (await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m3 = await (await p3Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        // Accept passenger 1 (1 seat) -> 2 seats remain
        (await driverClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var afterOne = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        afterOne!.RemainingSeatCount.Should().Be(2);

        var minSeats3 = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&minSeats=3"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        minSeats3!.Items.Should().BeEmpty();

        var minSeats2 = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&minSeats=2"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        minSeats2!.Items.Should().ContainSingle(x => x.Id == offer.Id && x.RemainingSeatCount == 2);

        // Accept passenger 2 (2 seats) -> 0 seats remain (Full)
        (await driverClient.PostAsync($"api/v1/Transports/{m2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var afterTwo = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        afterTwo!.RemainingSeatCount.Should().Be(0);

        // Default public list excludes full offers (RemainingSeatCount == 0), while includeFull=true exposes them
        var defaultOffersWhileFull = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        defaultOffersWhileFull!.Items.Should().BeEmpty();

        var includeFullWhileFull = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&includeFull=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        includeFullWhileFull!.Items.Should().ContainSingle(x => x.Id == offer.Id && x.RemainingSeatCount == 0);

        var minSeats1WhileFull = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&includeFull=true&minSeats=1"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        minSeats1WhileFull!.Items.Should().BeEmpty();

        // Accepting passenger 3 while full fails with 409 Conflict
        (await driverClient.PostAsync($"api/v1/Transports/{m3!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Passenger 1 cancels accepted booking -> restores 1 remaining seat
        (await p1Client.PostAsync($"api/v1/Transports/{m1.Id}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var afterCancel = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        afterCancel!.RemainingSeatCount.Should().Be(1);

        var minSeats1AfterCancel = await (await p3Client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&minSeats=1"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        minSeats1AfterCancel!.Items.Should().ContainSingle(x => x.Id == offer.Id && x.RemainingSeatCount == 1);

        // Now driver can accept passenger 3 for the restored seat
        (await driverClient.PostAsync($"api/v1/Transports/{m3.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var finalOffer = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        finalOffer!.RemainingSeatCount.Should().Be(0);
    }

    [Fact]
    public async Task AcceptAndCancel_AtAndAfterStartAt_EnforceLifecycleGuardsAndAllowPendingCancellation()
    {
        var timeProvider = new MutableTimeProvider();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"startat_guards_{Guid.NewGuid():N}");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
            });
        });

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger1Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driverClient, $"st-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(factory, passenger1Client, $"st-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(factory, passenger2Client, $"st-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0003", "Mari", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        // Offer-based matches: one accepted before departure, one left submitted, one to test Accept at exact StartAt
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "555STG" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var acceptedMatch = await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{acceptedMatch!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var pendingMatch = await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        // Need-based match left Submitted to verify AcceptAsync guard on TransportNeed ads too
        var needResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = offer.StartAt
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var needOfferMatch = await (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need!.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "777STG" },
                AvailableSeatCount = 2,
                Price = 10m
            }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        // At exact StartAt boundary: AcceptAsync -> 409 Conflict; CancelAsync on Accepted -> 409 Conflict
        timeProvider.SetUtcNow(offer.StartAt);

        (await driverClient.PostAsync($"api/v1/Transports/{pendingMatch!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await passenger1Client.PostAsync($"api/v1/Transports/{needOfferMatch!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/{acceptedMatch.Id}/cancel",
            new CancelTransportRequest { Reason = "At departure boundary" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{acceptedMatch.Id}/cancel",
            new CancelTransportRequest { Reason = "Driver at departure boundary" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // After StartAt (2 hours post-departure, inside 6h completion grace period):
        // Also persist StartAt in DB to verify LockParentListingForDecisionAsync + CanCancel projection
        timeProvider.SetUtcNow(offer.StartAt.AddHours(2));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOffer = await db.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            dbOffer.StartAt = DateTime.UtcNow.AddHours(-2);
            var dbNeed = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
            dbNeed.StartAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
        }

        (await driverClient.PostAsync($"api/v1/Transports/{pendingMatch.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await passenger1Client.PostAsync($"api/v1/Transports/{needOfferMatch.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/{acceptedMatch.Id}/cancel",
            new CancelTransportRequest { Reason = "Evading no-show" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{acceptedMatch.Id}/cancel",
            new CancelTransportRequest { Reason = "Driver evading no-show" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Projection reports CanCancel=false for past Accepted match, while Submitted match remains cancellable
        var offerMatches = await (await driverClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        offerMatches!.Items.Single(m => m.Id == acceptedMatch.Id).CanCancel.Should().BeFalse();
        offerMatches.Items.Single(m => m.Id == pendingMatch.Id).CanCancel.Should().BeTrue();

        var cancelPendingResp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/{pendingMatch.Id}/cancel",
            new CancelTransportRequest { Reason = "Withdrawing expired request" });
        cancelPendingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await cancelPendingResp.Content.ReadFromJsonAsync<TransportMatchModel>())!.Status.Should().Be("Cancelled");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persistedAccepted = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == acceptedMatch.Id);
            var persistedNeedOffer = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == needOfferMatch.Id);
            persistedAccepted.Status.Should().Be(ETransportStatus.Accepted);
            persistedNeedOffer.Status.Should().Be(ETransportStatus.Submitted);
        }
    }

    [Fact]
    public async Task GetById_EnforcesParticipantAuthorization_Returns403ForNonParticipant_404WhenMissing_AndWorksAfterAdDeletion()
    {
        using var anonClient = CreateClient();
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();
        using var bystanderClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"getbyid-p-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0001", "Kadi", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"getbyid-d-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0002", "Mikk", "Mets");
        var bystanderToken = await RegisterAsync(bystanderClient, $"getbyid-b-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0003", "Olev", "Oja");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var offerResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "888ABC" },
                AvailableSeatCount = 2,
                Price = 15m
            });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Unauthenticated -> 401
        (await anonClient.GetAsync($"api/v1/Transports/{match.Id}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Missing -> 404
        (await passengerClient.GetAsync($"api/v1/Transports/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Non-participant -> 403
        (await bystanderClient.GetAsync($"api/v1/Transports/{match.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Both participants can read while Submitted (contact PII and plate remain masked)
        var passengerViewResp = await passengerClient.GetAsync($"api/v1/Transports/{match.Id}");
        passengerViewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var passengerView = (await passengerViewResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        passengerView.Id.Should().Be(match.Id);
        passengerView.Status.Should().Be("Submitted");
        passengerView.CanDecide.Should().BeTrue();
        passengerView.ContactUnlocked.Should().BeFalse();
        passengerView.Submitter!.PhoneNumber.Should().BeNull();
        passengerView.Vehicle!.Number.Should().BeNull();

        var driverViewResp = await driverClient.GetAsync($"api/v1/Transports/{match.Id}");
        driverViewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var driverView = (await driverViewResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        driverView.Id.Should().Be(match.Id);
        driverView.CanDecide.Should().BeFalse();
        driverView.CanCancel.Should().BeTrue();

        // Accept unlocks PII on GET /{id}
        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedView = (await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{match.Id}"))!;
        acceptedView.Status.Should().Be("Accepted");
        acceptedView.ContactUnlocked.Should().BeTrue();
        acceptedView.Submitter!.PhoneNumber.Should().Be("+372 5500 0002");
        acceptedView.Vehicle!.Number.Should().Be("888ABC");

        // Deleting parent listing cancels the match, yet both participants can still fetch GET /{id}
        (await passengerClient.DeleteAsync($"api/v1/TransportNeeds/{need.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterDeleteDriverResp = await driverClient.GetAsync($"api/v1/Transports/{match.Id}");
        afterDeleteDriverResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterDeleteDriverView = (await afterDeleteDriverResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        afterDeleteDriverView.Status.Should().Be("Cancelled");
        afterDeleteDriverView.ContactUnlocked.Should().BeFalse();
        afterDeleteDriverView.CancellationReason.Should().NotBeNullOrWhiteSpace();

        // Bystander still gets 403 after deletion
        (await bystanderClient.GetAsync($"api/v1/Transports/{match.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetForOffer_ProjectsCanReviewAndHasReviewedFlagsAcrossReviewLifecycle()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"rev-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5511 0001", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, $"rev-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5511 0002", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "777REV" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var matchResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Before departure, CanReview is false on for-offer/{id} and /{id}
        var beforeDeparture = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        beforeDeparture!.Items.Should().ContainSingle();
        beforeDeparture.Items[0].CanReview.Should().BeFalse();
        beforeDeparture.Items[0].HasReviewed.Should().BeFalse();

        var byIdBeforeDeparture = await passengerClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdBeforeDeparture!.CanReview.Should().BeFalse();
        byIdBeforeDeparture.HasReviewed.Should().BeFalse();

        // Move departure to the past: Accepted past ride already exposes CanReview=true before Complete
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
        }

        var acceptedAfterDeparture = await passengerClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        acceptedAfterDeparture!.Status.Should().Be("Accepted");
        acceptedAfterDeparture.CanReview.Should().BeTrue();
        acceptedAfterDeparture.HasReviewed.Should().BeFalse();

        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var afterComplete = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        afterComplete!.Items.Should().ContainSingle();
        afterComplete.Items[0].Status.Should().Be("Completed");
        afterComplete.Items[0].CanReview.Should().BeTrue();
        afterComplete.Items[0].HasReviewed.Should().BeFalse();

        // Submit review as passenger -> CanReview becomes false, HasReviewed becomes true for passenger (still true for driver)
        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new
        {
            transportId = match.Id,
            rating = 5,
            comment = "Sujuv sõit"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var afterReviewPassenger = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        afterReviewPassenger!.Items[0].CanReview.Should().BeFalse();
        afterReviewPassenger.Items[0].HasReviewed.Should().BeTrue();

        var byIdAfterReviewPassenger = await passengerClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdAfterReviewPassenger!.CanReview.Should().BeFalse();
        byIdAfterReviewPassenger.HasReviewed.Should().BeTrue();

        var afterReviewDriver = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{offer.Id}");
        afterReviewDriver!.Items[0].CanReview.Should().BeTrue();
        afterReviewDriver.Items[0].HasReviewed.Should().BeFalse();

        var byIdAfterReviewDriver = await driverClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdAfterReviewDriver!.CanReview.Should().BeTrue();
        byIdAfterReviewDriver.HasReviewed.Should().BeFalse();
    }

    [Fact]
    public async Task GetForNeedAndById_ProjectsCanReviewAndHasReviewedFlagsAcrossReviewLifecycle()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"needrev-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5522 0001", "Mari", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"needrev-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5522 0002", "Peeter", "Puu");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var matchResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                AvailableSeatCount = 3,
                Price = 14m,
                Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "555NRV" }
            });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Before departure, CanReview is false on for-need/{id} and /{id}
        var forNeedBefore = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        forNeedBefore!.Items.Should().ContainSingle();
        forNeedBefore.Items[0].CanReview.Should().BeFalse();
        forNeedBefore.Items[0].HasReviewed.Should().BeFalse();

        var byIdBefore = await driverClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdBefore!.CanReview.Should().BeFalse();
        byIdBefore.HasReviewed.Should().BeFalse();

        // Move departure to the past -> Accepted ride exposes CanReview=true on both for-need/{id} and /{id}
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
        }

        var forNeedAfterDeparture = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        forNeedAfterDeparture!.Items[0].Status.Should().Be("Accepted");
        forNeedAfterDeparture.Items[0].CanReview.Should().BeTrue();
        forNeedAfterDeparture.Items[0].HasReviewed.Should().BeFalse();

        // Confirm completion -> CanReview remains true on for-need/{id} and /{id}
        var completeResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/complete", null);
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completedDto = (await completeResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        completedDto.Status.Should().Be("Completed");
        completedDto.CanReview.Should().BeTrue();
        completedDto.HasReviewed.Should().BeFalse();

        // Submit review as passenger (need owner) -> CanReview becomes false, HasReviewed becomes true for passenger, still true for driver
        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new
        {
            transportId = match.Id,
            rating = 5,
            comment = "Väga hea sõit"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var forNeedAfterPassengerReview = await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        forNeedAfterPassengerReview!.Items[0].CanReview.Should().BeFalse();
        forNeedAfterPassengerReview.Items[0].HasReviewed.Should().BeTrue();

        var byIdAfterPassengerReview = await passengerClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdAfterPassengerReview!.CanReview.Should().BeFalse();
        byIdAfterPassengerReview.HasReviewed.Should().BeTrue();

        var forNeedDriver = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-need/{need.Id}");
        forNeedDriver!.Items[0].CanReview.Should().BeTrue();
        forNeedDriver.Items[0].HasReviewed.Should().BeFalse();

        var byIdDriver = await driverClient.GetFromJsonAsync<TransportMatchModel>(
            $"api/v1/Transports/{match.Id}");
        byIdDriver!.CanReview.Should().BeTrue();
        byIdDriver.HasReviewed.Should().BeFalse();
    }

    [Fact]
    public async Task UpdateRequest_PreservesMatchIdStatusAndChatThread_EnforcesCapacityAndConflicts()
    {
        using var anonClient = CreateClient();
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"upd-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(passenger1Client, $"upd-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"upd-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0003", "Mati", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        // Driver creates an offer with 3 seats
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "321UPD" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Passenger 1 books 2 seats and driver accepts (leaving 1 remaining seat)
        var p1Resp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 2 });
        p1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var p1Match = (await p1Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{p1Match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 submits a 1-seat request
        var p2Resp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m, Description = "Original pickup note" });
        p2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await p2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Passenger 2 sends a chat message before editing
        var chatBeforeResp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/messages",
            new SendChatMessageRequest { Content = "Can we meet near station?" });
        chatBeforeResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Auth & ownership checks
        (await anonClient.PutAsJsonAsync($"api/v1/Transports/{match.Id}", new UpdateTransportRequest { PersonCount = 1, Price = 12m }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await driverClient.PutAsJsonAsync($"api/v1/Transports/{match.Id}", new UpdateTransportRequest { PersonCount = 1, Price = 12m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger1Client.PutAsJsonAsync($"api/v1/Transports/{match.Id}", new UpdateTransportRequest { PersonCount = 1, Price = 12m }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Validation error (0 seats) -> 400
        (await passenger2Client.PutAsJsonAsync($"api/v1/Transports/{match.Id}", new UpdateTransportRequest { PersonCount = 0, Price = 12m }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Seat capacity over-allocation (2 seats when only 1 remains) -> 409 Conflict
        var overCapResp = await passenger2Client.PutAsJsonAsync(
            $"api/v1/Transports/{match.Id}",
            new UpdateTransportRequest { PersonCount = 2, Price = 24m, Description = "Two seats" });
        overCapResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Valid in-place edit (within 1 remaining seat, updated price and note) with Idempotency-Key -> 200 OK
        var idemKey = $"upd-req-{Guid.NewGuid():N}";
        using (var putReq1 = new HttpRequestMessage(HttpMethod.Put, $"api/v1/Transports/{match.Id}")
        {
            Content = JsonContent.Create(new UpdateTransportRequest
            {
                PersonCount = 1,
                Price = 14m,
                Description = "  Updated pickup at Ülemiste  "
            })
        })
        {
            putReq1.Headers.Add("Idempotency-Key", idemKey);
            var updateResp = await passenger2Client.SendAsync(putReq1);
            updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var updated = (await updateResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            updated.Id.Should().Be(match.Id);
            updated.Status.Should().Be("Submitted");
            updated.PersonCount.Should().Be(1);
            updated.Price.Should().Be(14m);
            updated.Description.Should().Be("Updated pickup at Ülemiste");
        }

        // Idempotent replay returns same 200 OK with Idempotency-Replayed header
        using (var putReq2 = new HttpRequestMessage(HttpMethod.Put, $"api/v1/Transports/{match.Id}")
        {
            Content = JsonContent.Create(new UpdateTransportRequest
            {
                PersonCount = 1,
                Price = 14m,
                Description = "  Updated pickup at Ülemiste  "
            })
        })
        {
            putReq2.Headers.Add("Idempotency-Key", idemKey);
            var replayResp = await passenger2Client.SendAsync(putReq2);
            replayResp.StatusCode.Should().Be(HttpStatusCode.OK);
            replayResp.Headers.Contains("Idempotency-Replayed").Should().BeTrue();
        }

        // Chat thread remains active and preserves earlier messages
        var chatAfterResp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/messages",
            new SendChatMessageRequest { Content = "Updated my note!" });
        chatAfterResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var messages = (await passenger2Client.GetFromJsonAsync<ChatMessagesResponse>($"api/v1/Transports/{match.Id}/messages"))!;
        messages.Items.Should().HaveCount(2);

        // Driver received RideUpdated (seatRequestUpdated) and NO MatchCancelled notification
        var driverNotifs = (await driverClient.GetFromJsonAsync<NotificationsResponse>("api/v1/Notifications?page=1&pageSize=20"))!;
        driverNotifs.Items.Should().Contain(n =>
            n.Type == "RideUpdated"
            && n.TemplateKey == "notification.seatRequestUpdated"
            && n.RelatedTransportId == match.Id);
        driverNotifs.Items.Should().NotContain(n =>
            n.Type == "MatchCancelled" && n.RelatedTransportId == match.Id);

        // Post-departure update -> 409 Conflict (create another pending match on a second offer, then move StartAt to past)
        var offer2Resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "322UPD" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        offer2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer2 = (await offer2Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var m2Resp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        m2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m2 = (await m2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportOffer.SingleAsync(o => o.Id == offer2.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
        }

        (await passenger2Client.PutAsJsonAsync(
            $"api/v1/Transports/{m2.Id}",
            new UpdateTransportRequest { PersonCount = 1, Price = 11m }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Post-decision (Accepted) update -> 409 Conflict
        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passenger2Client.PutAsJsonAsync(
            $"api/v1/Transports/{match.Id}",
            new UpdateTransportRequest { PersonCount = 1, Price = 15m }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Accept_EnforcesScheduleOverlapGuard_WithSameOfferMultiPassengerExemption()
    {
        using var driver1Client = CreateClient();
        using var driver2Client = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();
        using var passenger3Client = CreateClient();

        var driver1Token = await RegisterAsync(driver1Client, $"ov-d1-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0001", "Jaan", "Tamm");
        var driver2Token = await RegisterAsync(driver2Client, $"ov-d2-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0002", "Peeter", "Paju");
        var p1Token = await RegisterAsync(passenger1Client, $"ov-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0003", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"ov-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0004", "Mari", "Maasik");
        var p3Token = await RegisterAsync(passenger3Client, $"ov-p3-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0005", "Juri", "Sepp");

        driver1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver1Token);
        driver2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver2Token);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passenger3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var baseStartAt = DateTime.UtcNow.AddDays(5);

        // Driver 1 creates Offer A at T (3 seats), Offer B at T+1h (overlapping), and Offer C at T+3h (non-overlapping)
        var offerAResp = await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111OVL" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt
        });
        offerAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerA = (await offerAResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offerBResp = await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111OVL" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddHours(1)
        });
        offerBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerB = (await offerBResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offerCResp = await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111OVL" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddHours(3)
        });
        offerCResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerC = (await offerCResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Driver 2 creates Offer D at T+90m (overlapping for Passenger 1)
        var offerDResp = await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222OVL" },
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddMinutes(90)
        });
        offerDResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerD = (await offerDResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Passenger 1 & Passenger 2 request seats on Offer A; Driver 1 accepts BOTH (same-offer exemption)
        var mA1 = (await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerA.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var mA2 = (await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerA.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await driver1Client.PostAsync($"api/v1/Transports/{mA1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await driver1Client.PostAsync($"api/v1/Transports/{mA2.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 3 requests on overlapping Offer B -> Driver 1 accept is rejected with 409 schedule_conflict
        var mB3 = (await (await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerB.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var driverOverlapResp = await driver1Client.PostAsync($"api/v1/Transports/{mB3.Id}/accept", null);
        driverOverlapResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var driverOverlapProblem = await driverOverlapResp.Content.ReadFromJsonAsync<ProblemDetails>();
        driverOverlapProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");

        // Passenger 3 requests on non-overlapping Offer C (T+3h) -> Driver 1 accept succeeds
        var mC3 = (await (await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerC.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driver1Client.PostAsync($"api/v1/Transports/{mC3.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 1 (already accepted on Offer A at T) requests on Driver 2's Offer D (T+90m) -> Driver 2 accept rejected with 409 schedule_conflict
        var mD1 = (await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerD.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var passengerOverlapResp = await driver2Client.PostAsync($"api/v1/Transports/{mD1.Id}/accept", null);
        passengerOverlapResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var passengerOverlapProblem = await passengerOverlapResp.Content.ReadFromJsonAsync<ProblemDetails>();
        passengerOverlapProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");

        // Passenger 1 creates a Need at T-1h and Driver 2 submits an offer on it -> Passenger 1 accept is rejected with 409 schedule_conflict
        var needResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Haapsalu", Address = "Posti 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = baseStartAt.AddHours(-1)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need1 = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
        var mNeed = (await (await driver2Client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need1.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222OVL" },
                AvailableSeatCount = 2,
                Price = 10m
            })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var needOwnerOverlapResp = await passenger1Client.PostAsync($"api/v1/Transports/{mNeed.Id}/accept", null);
        needOwnerOverlapResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var needOwnerProblem = await needOwnerOverlapResp.Content.ReadFromJsonAsync<ProblemDetails>();
        needOwnerProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");

        // Once Passenger 1 cancels mA1, Driver 2 can accept mD1
        (await passenger1Client.PostAsJsonAsync($"api/v1/Transports/{mA1.Id}/cancel", new CancelTransportRequest { Reason = "Switch ride" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await driver2Client.PostAsync($"api/v1/Transports/{mD1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Accept_ConcurrentOverlappingAcceptsForSameParticipant_AllowsOnlyOne()
    {
        using var driver1Client = CreateClient();
        using var driver2Client = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();

        var driver1Token = await RegisterAsync(driver1Client, $"cov-d1-{Guid.NewGuid():N}@rideshare.ee", "+372 5610 0001", "Jaan", "Tamm");
        var driver2Token = await RegisterAsync(driver2Client, $"cov-d2-{Guid.NewGuid():N}@rideshare.ee", "+372 5610 0002", "Peeter", "Paju");
        var p1Token = await RegisterAsync(passenger1Client, $"cov-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5610 0003", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"cov-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5610 0004", "Mari", "Maasik");

        driver1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver1Token);
        driver2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver2Token);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        var baseStartAt = DateTime.UtcNow.AddDays(8);

        // Sub-case A: Same driver concurrently accepting two different overlapping offers (T and T+1h)
        var offer1 = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "101CON" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2 = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "101CON" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddHours(1)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var m1 = (await (await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var m2 = (await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        HttpResponseMessage[] driverRaceResponses;
        if (IsPostgres())
        {
            driverRaceResponses = await Task.WhenAll(
                driver1Client.PostAsync($"api/v1/Transports/{m1.Id}/accept", null),
                driver1Client.PostAsync($"api/v1/Transports/{m2.Id}/accept", null));
        }
        else
        {
            driverRaceResponses =
            [
                await driver1Client.PostAsync($"api/v1/Transports/{m1.Id}/accept", null),
                await driver1Client.PostAsync($"api/v1/Transports/{m2.Id}/accept", null)
            ];
        }

        driverRaceResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var driverConflictResp = driverRaceResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        var driverConflictProblem = await driverConflictResp.Content.ReadFromJsonAsync<ProblemDetails>();
        driverConflictProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");

        // Sub-case B: Two drivers concurrently accepting overlapping requests from the same passenger (Passenger 2 at T+6h and T+6h30m)
        var offer3 = (await (await driver1Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "101CON" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddHours(6)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer4 = (await (await driver2Client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "202CON" },
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStartAt.AddHours(6).AddMinutes(30)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var m3 = (await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer3.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var m4 = (await (await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer4.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        HttpResponseMessage[] passengerRaceResponses;
        if (IsPostgres())
        {
            passengerRaceResponses = await Task.WhenAll(
                driver1Client.PostAsync($"api/v1/Transports/{m3.Id}/accept", null),
                driver2Client.PostAsync($"api/v1/Transports/{m4.Id}/accept", null));
        }
        else
        {
            passengerRaceResponses =
            [
                await driver1Client.PostAsync($"api/v1/Transports/{m3.Id}/accept", null),
                await driver2Client.PostAsync($"api/v1/Transports/{m4.Id}/accept", null)
            ];
        }

        passengerRaceResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var passengerConflictResp = passengerRaceResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        var passengerConflictProblem = await passengerConflictResp.Content.ReadFromJsonAsync<ProblemDetails>();
        passengerConflictProblem!.Extensions["code"]?.ToString().Should().Be("schedule_conflict");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var acceptedDriverIds = new[] { m1.Id, m2.Id };
        (await db.Transports.AsNoTracking().CountAsync(t => acceptedDriverIds.Contains(t.Id) && t.Status == ETransportStatus.Accepted))
            .Should().Be(1);
        var acceptedPassengerIds = new[] { m3.Id, m4.Id };
        (await db.Transports.AsNoTracking().CountAsync(t => acceptedPassengerIds.Contains(t.Id) && t.Status == ETransportStatus.Accepted))
            .Should().Be(1);
    }

    [Fact]
    public async Task OfferForNeed_WithExistingOfferId_LinksOfferPreservesPaymentAndValidatesGuardrails()
    {
        using var driverClient = CreateClient();
        using var otherDriverClient = CreateClient();
        using var passengerClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"drv-link-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0001", "Jaan", "Tamm");
        var otherDriverToken = await RegisterAsync(otherDriverClient, $"odrv-link-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0002", "Mati", "Karu");
        var passengerToken = await RegisterAsync(passengerClient, $"pax-link-{Guid.NewGuid():N}@rideshare.ee", "+372 5500 0003", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        otherDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherDriverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var departure = DateTime.UtcNow.AddDays(4);

        // Driver posts a public ride offer with payment methods & instructions
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "555AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash", "BankTransfer"],
            PaymentInstructions = "IBAN EE1234567890",
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var publicOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Other driver posts an offer to verify ownership check (403)
        var otherOfferResp = await otherDriverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Honda", Model = "Civic", Number = "666BBB" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        otherOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherOffer = (await otherOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Driver posts a second offer and soft-deletes it to verify deleted check (404)
        var deletedOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Ford", Model = "Focus", Number = "777CCC" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        deletedOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var deletedOffer = (await deletedOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        (await driverClient.DeleteAsync($"api/v1/TransportOffers/{deletedOffer.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Passenger posts a ride need for 2 people
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = departure
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Mutually exclusive ExistingOfferId + Vehicle rejected (400)
        var invalidBothResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                ExistingOfferId = publicOffer.Id,
                Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" }
            });
        invalidBothResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Linking another driver's offer rejected (403)
        var foreignOfferResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = otherOffer.Id });
        foreignOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Linking a deleted offer rejected (404)
        var deletedLinkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = deletedOffer.Id });
        deletedLinkResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Linking a departed offer rejected (409)
        var pastOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "999EEE" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        pastOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pastOffer = (await pastOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        using (var scopePast = _factory.Services.CreateScope())
        {
            var dbPast = scopePast.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await dbPast.TransportOffer.FirstAsync(o => o.Id == pastOffer.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-2);
            await dbPast.SaveChangesAsync();
        }
        var pastLinkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = pastOffer.Id });
        pastLinkResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Linking driver's own active public offer succeeds (201) without creating a shadow offer
        int offerCountBefore;
        using (var scopeBefore = _factory.Services.CreateScope())
        {
            var dbBefore = scopeBefore.ServiceProvider.GetRequiredService<AppDbContext>();
            offerCountBefore = await dbBefore.TransportOffer.CountAsync();
        }

        var linkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        linkResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await linkResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        match.TransportOfferId.Should().Be(publicOffer.Id);
        match.TransportNeedId.Should().Be(need.Id);
        match.Status.Should().Be("Submitted");
        match.AcceptedPaymentMethods.Should().BeEquivalentTo(["Cash", "BankTransfer"]);
        // Driver viewing their own match sees their payment instructions
        match.PaymentInstructions.Should().Be("IBAN EE1234567890");

        using (var scopeAfter = _factory.Services.CreateScope())
        {
            var dbAfter = scopeAfter.ServiceProvider.GetRequiredService<AppDbContext>();
            (await dbAfter.TransportOffer.CountAsync()).Should().Be(offerCountBefore);
        }

        // Passenger sees payment methods while Submitted, instructions masked until Accepted
        var passengerPending = await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        passengerPending!.Items.Should().ContainSingle();
        passengerPending.Items[0].AcceptedPaymentMethods.Should().BeEquivalentTo(["Cash", "BankTransfer"]);
        passengerPending.Items[0].PaymentInstructions.Should().BeNull();

        // Passenger accepts -> instructions unlocked and offer remaining seats decremented
        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = (await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        accepted.Status.Should().Be("Accepted");
        accepted.PaymentInstructions.Should().Be("IBAN EE1234567890");

        var refreshedOffer = await (await driverClient.GetAsync($"api/v1/TransportOffers/{publicOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        refreshedOffer!.RemainingSeatCount.Should().Be(1);
    }

    [Fact]
    public async Task OfferForNeed_WithExistingOfferId_SupportsMultiPassengerAcceptanceWithoutScheduleConflictAndEnforcesRemainingSeats()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();
        using var passenger3Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"drv-multi-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(passenger1Client, $"p1-multi-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"p2-multi-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0003", "Mari", "Mets");
        var p3Token = await RegisterAsync(passenger3Client, $"p3-multi-{Guid.NewGuid():N}@rideshare.ee", "+372 5600 0004", "Peeter", "Paju");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passenger3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var departure = DateTime.UtcNow.AddDays(5);

        // Driver posts a 3-seat public offer
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "888DDD" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var publicOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Passenger 1 books 1 seat directly via request-for-offer and driver accepts -> 2 seats remain
        var p1ReqResp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{publicOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        p1ReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var p1Match = (await p1ReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{p1Match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 and Passenger 3 both post 2-seat needs at the same departure time
        var need2Resp = await passenger2Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = departure
        });
        need2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need2 = (await need2Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var need3Resp = await passenger3Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = departure
        });
        need3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need3 = (await need3Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Driver links the SAME public offer to BOTH Need 2 and Need 3 (verifies IX_Transports_Active_Offer_User allows multiple distinct needs)
        var link2Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need2.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        link2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match2 = (await link2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var link3Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need3.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        link3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match3 = (await link3Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Passenger 2 accepts -> succeeds without ScheduleConflict (driver already has Passenger 1 on same offer)
        var accept2Resp = await passenger2Client.PostAsync($"api/v1/Transports/{match2.Id}/accept", null);
        accept2Resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 3 tries to accept -> rejected (409) because 0 seats remain on the public offer
        var accept3Resp = await passenger3Client.PostAsync($"api/v1/Transports/{match3.Id}/accept", null);
        accept3Resp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Attempting to link the now-full offer to another new need is rejected (409) at submission time
        var need4Resp = await passenger3Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = departure
        });
        need4Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need4 = (await need4Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var fullLinkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need4.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        fullLinkResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UpdateTransportNeed_WithLinkedPublicOffer_EnforcesRemainingSeatCapacityAcrossOtherAcceptedPassengers()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"drv-upd-{Guid.NewGuid():N}@rideshare.ee", "+372 5601 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(passenger1Client, $"p1-upd-{Guid.NewGuid():N}@rideshare.ee", "+372 5601 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"p2-upd-{Guid.NewGuid():N}@rideshare.ee", "+372 5601 0003", "Mari", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);

        var departure = DateTime.UtcNow.AddDays(5);

        // Driver posts a 4-seat public offer
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "520AAA" },
            AvailableSeatCount = 4,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var publicOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Passenger 1 books 2 seats directly and driver accepts -> 2 seats remain on the 4-seat offer
        var p1ReqResp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{publicOffer.Id}",
            new RequestForOfferRequest { PersonCount = 2 });
        p1ReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var p1Match = (await p1ReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{p1Match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 posts a 1-seat need, driver links the shared public offer, Passenger 2 accepts
        var needResp = await passenger2Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = departure
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var linkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        linkResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var linkedMatch = (await linkResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger2Client.PostAsync($"api/v1/Transports/{linkedMatch.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Increasing PersonCount to 3 would total 2 + 3 = 5 > 4 seats -> must return 409 Conflict
        var overbookResp = await passenger2Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need.StartLocationId,
            DestinationLocationId = need.DestinationLocationId,
            PersonCount = 3,
            Price = 12m,
            StartAt = departure
        });
        overbookResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Increasing PersonCount to 2 totals 2 + 2 = 4 <= 4 seats -> allowed
        var validIncreaseResp = await passenger2Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need.StartLocationId,
            DestinationLocationId = need.DestinationLocationId,
            PersonCount = 2,
            Price = 12m,
            StartAt = departure
        });
        validIncreaseResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedNeed = await passenger2Client.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{need.Id}");
        updatedNeed!.PersonCount.Should().Be(2);
    }

    [Fact]
    public async Task UpdateTransportNeed_WithLinkedMultiStopOffer_EnforcesRemainingSegmentSeatCapacity()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();
        using var passenger3Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"drv-seg-{Guid.NewGuid():N}@rideshare.ee", "+372 5602 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(passenger1Client, $"p1-seg-{Guid.NewGuid():N}@rideshare.ee", "+372 5602 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"p2-seg-{Guid.NewGuid():N}@rideshare.ee", "+372 5602 0003", "Mari", "Mets");
        var p3Token = await RegisterAsync(passenger3Client, $"p3-seg-{Guid.NewGuid():N}@rideshare.ee", "+372 5602 0004", "Peeter", "Paju");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passenger3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var departure = DateTime.UtcNow.AddDays(5);

        // Driver posts a 3-seat multi-stop public offer: Tallinn -> Paide -> Tartu
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 1",
                    EstimatedOffsetMinutes = 60,
                    PriceFromStart = 5m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "520BBB" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var publicOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        publicOffer.StopLocations.Should().ContainSingle();
        var paideStopId = publicOffer.StopLocations![0].Id;

        // Passenger 1 books Tallinn -> Paide (leg 0) for 2 seats and driver accepts (leg 0: 2/3, leg 1: 0/3)
        var p1ReqResp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{publicOffer.Id}",
            new RequestForOfferRequest { PersonCount = 2, DropoffStopId = paideStopId });
        p1ReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var p1Match = (await p1ReqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{p1Match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 has a 1-seat need for Paide -> Tartu (leg 1, disjoint from Passenger 1)
        var need2Resp = await passenger2Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Paide", Address = "Keskväljak 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 7m,
            IsAd = true,
            StartAt = departure.AddMinutes(60)
        });
        need2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need2 = (await need2Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var link2Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need2.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id, PickupStopId = paideStopId });
        link2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match2 = (await link2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger2Client.PostAsync($"api/v1/Transports/{match2.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 can increase to 3 seats on Paide -> Tartu because leg 1 has 0 other accepted seats
        var p2ValidIncrease = await passenger2Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need2.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need2.StartLocationId,
            DestinationLocationId = need2.DestinationLocationId,
            PersonCount = 3,
            Price = 7m,
            StartAt = departure.AddMinutes(60)
        });
        p2ValidIncrease.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Passenger 2 cannot increase to 4 seats (exceeds 3-seat offer capacity on leg 1)
        var p2Overbook = await passenger2Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need2.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need2.StartLocationId,
            DestinationLocationId = need2.DestinationLocationId,
            PersonCount = 4,
            Price = 7m,
            StartAt = departure.AddMinutes(60)
        });
        p2Overbook.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Reduce Passenger 2 back to 1 seat so leg 0 has 2/3 and leg 1 has 1/3
        var p2Reduce = await passenger2Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need2.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need2.StartLocationId,
            DestinationLocationId = need2.DestinationLocationId,
            PersonCount = 1,
            Price = 7m,
            StartAt = departure.AddMinutes(60)
        });
        p2Reduce.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Passenger 3 has a 1-seat full-route need (Tallinn -> Tartu, spans legs 0 and 1)
        var need3Resp = await passenger3Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = departure
        });
        need3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need3 = (await need3Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var link3Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need3.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        link3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match3 = (await link3Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger3Client.PostAsync($"api/v1/Transports/{match3.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 3 cannot increase to 2 seats because leg 0 has 2 other seats occupied (only 1 remaining)
        var p3Overbook = await passenger3Client.PutAsJsonAsync($"api/v1/TransportNeeds/{need3.Id}", new UpdateTransportNeedRequest
        {
            StartLocationId = need3.StartLocationId,
            DestinationLocationId = need3.DestinationLocationId,
            PersonCount = 2,
            Price = 12m,
            StartAt = departure
        });
        p3Overbook.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GetMatchesForOffer_AfterOfferForNeedWithExistingOfferId_ProjectsPassengerSubmitterReliabilityCoTravelerAndPiiMasking()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var otherDriverClient = CreateClient();

        var driverEmail = $"driver-524-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"passenger-524-{Guid.NewGuid():N}@rideshare.ee";
        var otherDriverEmail = $"other-driver-524-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(driverClient, driverEmail, "+372 5240 0002", "Mati", "Autojuht");
        var passengerToken = await RegisterAsync(passengerClient, passengerEmail, "+372 5240 0001", "Liis", "Reisija");
        var otherDriverToken = await RegisterAsync(otherDriverClient, otherDriverEmail, "+372 5240 0003", "Toomas", "Kolmas");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        otherDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherDriverToken);

        Guid driverId;
        Guid passengerId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var driver = await db.Users.SingleAsync(u => u.Email == driverEmail);
            var passenger = await db.Users.SingleAsync(u => u.Email == passengerEmail);
            var otherDriver = await db.Users.SingleAsync(u => u.Email == otherDriverEmail);
            driverId = driver.Id;
            passengerId = passenger.Id;

            var pastTime = DateTime.UtcNow.AddDays(-5);
            var locStart = new RideShare.Domain.Entities.Location { UserId = driver.Id, Country = "Estonia", City = "Tallinn", Address = "Viru 1" };
            var locDest = new RideShare.Domain.Entities.Location { UserId = driver.Id, Country = "Estonia", City = "Tartu", Address = "Raekoja 1" };
            var driverHistVehicle = new RideShare.Domain.Entities.Vehicle { UserId = driver.Id, Make = "Skoda", Model = "Octavia", Number = "HIST01" };
            var otherHistVehicle = new RideShare.Domain.Entities.Vehicle { UserId = otherDriver.Id, Make = "Toyota", Model = "Corolla", Number = "HIST02" };

            // Prior completed ride #1: driver drove passenger (co-traveler count = 1, driver completed = 1, passenger completed = 1)
            var histOffer1 = new RideShare.Domain.Entities.TransportOffer
            {
                UserId = driver.Id,
                StartLocation = locStart,
                DestinationLocation = locDest,
                Vehicle = driverHistVehicle,
                AvailableSeatCount = 3,
                Price = 10m,
                IsAd = true,
                StartAt = pastTime
            };
            var histNeed1 = new RideShare.Domain.Entities.TransportNeed
            {
                UserId = passenger.Id,
                StartLocation = locStart,
                DestinationLocation = locDest,
                PersonCount = 1,
                Price = 10m,
                IsAd = false,
                StartAt = pastTime
            };
            var histTransport1 = new RideShare.Domain.Entities.Transport
            {
                UserId = passenger.Id,
                TransportOffer = histOffer1,
                TransportNeed = histNeed1
            };
            histTransport1.Accept(pastTime);
            histTransport1.Complete();

            // Prior completed ride #2: otherDriver drove passenger (passenger completed = 2, driver completed remains 1)
            var histOffer2 = new RideShare.Domain.Entities.TransportOffer
            {
                UserId = otherDriver.Id,
                StartLocation = locStart,
                DestinationLocation = locDest,
                Vehicle = otherHistVehicle,
                AvailableSeatCount = 3,
                Price = 10m,
                IsAd = true,
                StartAt = pastTime.AddDays(-1)
            };
            var histNeed2 = new RideShare.Domain.Entities.TransportNeed
            {
                UserId = passenger.Id,
                StartLocation = locStart,
                DestinationLocation = locDest,
                PersonCount = 1,
                Price = 10m,
                IsAd = false,
                StartAt = pastTime.AddDays(-1)
            };
            var histTransport2 = new RideShare.Domain.Entities.Transport
            {
                UserId = passenger.Id,
                TransportOffer = histOffer2,
                TransportNeed = histNeed2
            };
            histTransport2.Accept(pastTime.AddDays(-1));
            histTransport2.Complete();

            db.Transports.AddRange(histTransport1, histTransport2);
            await db.SaveChangesAsync();
        }

        var departure = DateTime.UtcNow.AddDays(3);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Color = "Black", DefaultSeatCount = 4, Number = "524ABC" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var publicOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 14m,
            IsAd = true,
            StartAt = departure
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var linkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest { ExistingOfferId = publicOffer.Id });
        linkResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var linkedMatch = (await linkResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Submitted state: GET /for-offer/{offerId} must project the passenger as Submitter with PII masked
        var pendingOfferMatchesResp = await driverClient.GetAsync($"api/v1/Transports/for-offer/{publicOffer.Id}");
        pendingOfferMatchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pendingOfferMatches = (await pendingOfferMatchesResp.Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!;
        pendingOfferMatches.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id);

        var pendingMatch = pendingOfferMatches.Items.Single();
        pendingMatch.SubmitterUserId.Should().Be(passengerId);
        pendingMatch.SubmitterUserId.Should().NotBe(driverId);
        pendingMatch.Submitter.Should().NotBeNull();
        pendingMatch.Submitter!.FirstName.Should().Be("Liis");
        pendingMatch.Submitter.LastName.Should().Be("Reisija");
        pendingMatch.ContactUnlocked.Should().BeFalse();
        pendingMatch.Submitter.ContactUnlocked.Should().BeFalse();
        pendingMatch.Submitter.Email.Should().BeNull();
        pendingMatch.Submitter.PhoneNumber.Should().BeNull();
        pendingMatch.Vehicle.Should().NotBeNull();
        pendingMatch.Vehicle!.Number.Should().BeNull();
        pendingMatch.Submitter.PassengerCompletedRidesCount.Should().Be(2);
        pendingMatch.Submitter.DriverCompletedRidesCount.Should().Be(0);
        pendingMatch.PriorCompletedRidesWithViewer.Should().Be(1);
        pendingMatch.CanDecide.Should().BeFalse();

        // Passenger (non-owner) viewing the offer sees their linked match; unrelated user sees none
        var passengerOfferMatchesResp = await passengerClient.GetAsync($"api/v1/Transports/for-offer/{publicOffer.Id}");
        passengerOfferMatchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var passengerOfferMatches = (await passengerOfferMatchesResp.Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!;
        passengerOfferMatches.Items.Should().ContainSingle(m => m.Id == linkedMatch.Id);
        passengerOfferMatches.Items[0].SubmitterUserId.Should().Be(passengerId);
        passengerOfferMatches.Items[0].CanDecide.Should().BeTrue();

        var unrelatedOfferMatchesResp = await otherDriverClient.GetAsync($"api/v1/Transports/for-offer/{publicOffer.Id}");
        unrelatedOfferMatchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var unrelatedOfferMatches = (await unrelatedOfferMatchesResp.Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!;
        unrelatedOfferMatches.Items.Should().BeEmpty();

        // Need side still projects the driver as Submitter
        var needMatchesResp = await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}");
        needMatchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var needMatches = (await needMatchesResp.Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!;
        var needMatch = needMatches.Items.Single(m => m.Id == linkedMatch.Id);
        needMatch.SubmitterUserId.Should().Be(driverId);
        needMatch.Submitter!.FirstName.Should().Be("Mati");
        needMatch.CanDecide.Should().BeTrue();

        // Passenger accepts the linked offer
        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{linkedMatch.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Accepted state: GET /for-offer/{offerId} unlocks passenger's PII and vehicle number
        var acceptedOfferMatchesResp = await driverClient.GetAsync($"api/v1/Transports/for-offer/{publicOffer.Id}");
        acceptedOfferMatchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedOfferMatches = (await acceptedOfferMatchesResp.Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!;
        var acceptedMatch = acceptedOfferMatches.Items.Single(m => m.Id == linkedMatch.Id);

        acceptedMatch.SubmitterUserId.Should().Be(passengerId);
        acceptedMatch.Submitter.Should().NotBeNull();
        acceptedMatch.Submitter!.FirstName.Should().Be("Liis");
        acceptedMatch.Submitter.LastName.Should().Be("Reisija");
        acceptedMatch.ContactUnlocked.Should().BeTrue();
        acceptedMatch.Submitter.ContactUnlocked.Should().BeTrue();
        acceptedMatch.Submitter.Email.Should().Be(passengerEmail);
        acceptedMatch.Submitter.PhoneNumber.Should().Be("+372 5240 0001");
        acceptedMatch.Vehicle.Should().NotBeNull();
        acceptedMatch.Vehicle!.Number.Should().Be("524ABC");
        acceptedMatch.Submitter.PassengerCompletedRidesCount.Should().Be(2);
        acceptedMatch.Submitter.DriverCompletedRidesCount.Should().Be(0);
        acceptedMatch.PriorCompletedRidesWithViewer.Should().Be(1);
    }

    [Fact]
    public async Task OfferForNeed_WithExistingOfferId_EnforcesDepartureAlignmentAndDriverScheduleConflictUsingOfferStartAt()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();
        using var passenger3Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"d-align-{Guid.NewGuid():N}@rideshare.ee", "+372 5250 0001", "Mati", "Juht");
        var p1Token = await RegisterAsync(passenger1Client, $"p1-align-{Guid.NewGuid():N}@rideshare.ee", "+372 5250 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"p2-align-{Guid.NewGuid():N}@rideshare.ee", "+372 5250 0003", "Liis", "Lepp");
        var p3Token = await RegisterAsync(passenger3Client, $"p3-align-{Guid.NewGuid():N}@rideshare.ee", "+372 5250 0004", "Mari", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passenger3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var baseStart = DateTime.UtcNow.AddDays(4);

        // Driver publishes Offer 1 at baseStart (3 seats) and Offer 2 at baseStart - 1h (overlaps Offer 1 within 2h conflict window)
        var offer1Resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Color = "Blue", DefaultSeatCount = 4, Number = "521AA1" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStart
        });
        offer1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer1 = (await offer1Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer2Resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Color = "Grey", DefaultSeatCount = 4, Number = "521AA2" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = baseStart.AddHours(-1)
        });
        offer2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer2 = (await offer2Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Need far from Offer 1 (+4h) must be rejected when linking ExistingOfferId
        var farNeedResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = baseStart.AddHours(4)
        });
        farNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var farNeed = (await farNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var misalignedLinkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{farNeed.Id}",
            new OfferForNeedRequest { ExistingOfferId = offer1.Id });
        misalignedLinkResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Need 1 at baseStart + 1h30m (within 2h of Offer 1, but 2h30m away from Offer 2!)
        var need1Resp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = baseStart.AddHours(1).AddMinutes(30)
        });
        need1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need1 = (await need1Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var link1Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need1.Id}",
            new OfferForNeedRequest { ExistingOfferId = offer1.Id });
        link1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var linkedMatch1 = (await link1Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passenger1Client.PostAsync($"api/v1/Transports/{linkedMatch1.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Passenger 2 requests a seat on Offer 2 (baseStart - 1h): driver accepting MUST fail with ScheduleConflict
        // because Offer 1 (baseStart) overlaps Offer 2 (baseStart - 1h), even though Need 1 is at baseStart + 1h30m.
        var reqOffer2Resp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m });
        reqOffer2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer2Match = (await reqOffer2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var conflictAcceptResp = await driverClient.PostAsync($"api/v1/Transports/{offer2Match.Id}/accept", null);
        conflictAcceptResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var conflictProblem = await conflictAcceptResp.Content.ReadFromJsonAsync<ProblemDetails>();
        conflictProblem!.Extensions["code"]?.ToString().Should().Be(ApiErrorCodes.ScheduleConflict);

        // Multi-passenger acceptance on the SAME Offer 1 must still succeed (excludeOfferIdForDriver preserved)
        var reqOffer1P3Resp = await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        reqOffer1P3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer1P3Match = (await reqOffer1P3Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await driverClient.PostAsync($"api/v1/Transports/{offer1P3Match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Reverse direction: driver has accepted match on Offer 3 (T2), then links Offer 4 (T2 + 1h) to Need 4 (T2 + 2h30m).
        // Passenger accepting Need 4 MUST fail with ScheduleConflict because driver conflict is checked at Offer 4 StartAt (T2 + 1h).
        var secondBaseStart = DateTime.UtcNow.AddDays(6);
        var offer3Resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Color = "Silver", DefaultSeatCount = 4, Number = "521AA3" },
            AvailableSeatCount = 2,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = secondBaseStart
        });
        offer3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer3 = (await offer3Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var offer4Resp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Color = "White", DefaultSeatCount = 4, Number = "521AA4" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = secondBaseStart.AddHours(1)
        });
        offer4Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer4 = (await offer4Resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var reqOffer3Resp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer3.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 16m });
        reqOffer3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer3Match = (await reqOffer3Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{offer3Match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var need4Resp = await passenger3Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 4" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = secondBaseStart.AddHours(2).AddMinutes(30)
        });
        need4Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need4 = (await need4Resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var link4Resp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need4.Id}",
            new OfferForNeedRequest { ExistingOfferId = offer4.Id });
        link4Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var linkedMatch4 = (await link4Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var reverseConflictResp = await passenger3Client.PostAsync($"api/v1/Transports/{linkedMatch4.Id}/accept", null);
        reverseConflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var reverseConflictProblem = await reverseConflictResp.Content.ReadFromJsonAsync<ProblemDetails>();
        reverseConflictProblem!.Extensions["code"]?.ToString().Should().Be(ApiErrorCodes.ScheduleConflict);
    }

    [Fact]
    public async Task DualAdMatch_WhenOfferAndNeedStartAtDiffer_EnforcesLifecycleAndScheduleDeleteGuards()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"d-life-{Guid.NewGuid():N}@rideshare.ee", "+372 5251 0001", "Mati", "Juht");
        var passengerToken = await RegisterAsync(passengerClient, $"p-life-{Guid.NewGuid():N}@rideshare.ee", "+372 5251 0002", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        // Scenario A: Offer.StartAt already passed while Need.StartAt is still in the future
        var startA = DateTime.UtcNow.AddDays(3);
        var offerAResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Color = "Black", DefaultSeatCount = 4, Number = "521BB1" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startA
        });
        offerAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerA = (await offerAResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var needAResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = startA.AddHours(1)
        });
        needAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needA = (await needAResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var linkAResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needA.Id}",
            new OfferForNeedRequest { ExistingOfferId = offerA.Id });
        linkAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchA = (await linkAResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passengerClient.PostAsync($"api/v1/Transports/{matchA.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Move OfferA.StartAt into the past (-30m) while keeping NeedA.StartAt in the future (+30m)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOfferA = await db.TransportOffer.SingleAsync(o => o.Id == offerA.Id);
            var dbNeedA = await db.TransportNeed.SingleAsync(n => n.Id == needA.Id);
            dbOfferA.StartAt = DateTime.UtcNow.AddMinutes(-30);
            dbNeedA.StartAt = DateTime.UtcNow.AddMinutes(30);
            await db.SaveChangesAsync();
        }

        // Cannot cancel accepted match or delete need once Offer.StartAt has passed
        (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/{matchA.Id}/cancel",
            new CancelTransportRequest { Reason = "Trying to cancel after offer departed" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await passengerClient.DeleteAsync($"api/v1/TransportNeeds/{needA.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Can complete once Offer.StartAt has passed
        (await driverClient.PostAsync($"api/v1/Transports/{matchA.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Scenario B: Need.StartAt already passed while Offer.StartAt is still in the future (on a recurring offer schedule)
        var startB = DateTime.UtcNow.AddDays(5);
        var offerBResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A6", Color = "Black", DefaultSeatCount = 4, Number = "521BB2" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startB.AddHours(1),
            RecurrenceDates = [startB.AddDays(7).AddHours(1)]
        });
        offerBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerB = (await offerBResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        offerB.ScheduleId.Should().NotBeNull();

        var needBResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = startB
        });
        needBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needB = (await needBResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var linkBResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needB.Id}",
            new OfferForNeedRequest { ExistingOfferId = offerB.Id });
        linkBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchB = (await linkBResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;

        (await passengerClient.PostAsync($"api/v1/Transports/{matchB.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Move NeedB.StartAt into the past (-30m) while keeping OfferB.StartAt in the future (+30m)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbOfferB = await db.TransportOffer.SingleAsync(o => o.Id == offerB.Id);
            var dbNeedB = await db.TransportNeed.SingleAsync(n => n.Id == needB.Id);
            dbOfferB.StartAt = DateTime.UtcNow.AddMinutes(30);
            dbNeedB.StartAt = DateTime.UtcNow.AddMinutes(-30);
            await db.SaveChangesAsync();
        }

        // Cannot complete or report no-show while OfferB.StartAt is still in the future
        (await driverClient.PostAsync($"api/v1/Transports/{matchB.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{matchB.Id}/no-show",
            new ReportNoShowRequest { Reason = "Premature no-show" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Even if a future schedule occurrence has a historical Completed match in DB, DeleteScheduleAsync must reject with 409 Conflict
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbMatchB = await db.Transports.SingleAsync(t => t.Id == matchB.Id);
            dbMatchB.Complete();
            await db.SaveChangesAsync();
        }

        var deleteScheduleResp = await driverClient.DeleteAsync($"api/v1/TransportOffers/schedule/{offerB.ScheduleId}");
        deleteScheduleResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persistedOfferB = await db.TransportOffer.IgnoreQueryFilters().SingleAsync(o => o.Id == offerB.Id);
            persistedOfferB.IsDeleted.Should().BeFalse();
        }
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTime utcNow) =>
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }
}