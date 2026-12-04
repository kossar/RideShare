using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class TransportMatchingTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public TransportMatchingTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterAsync(HttpClient client, string email, string phone, string firstName, string lastName)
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
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        bystanderList.Should().BeEmpty();

        // Passenger owner sees incoming offer and accepts it
        var ownerList = await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        ownerList.Should().ContainSingle();
        ownerList![0].CanDecide.Should().BeTrue();
        ownerList[0].Submitter!.PhoneNumber.Should().Be("+372 5100 0002");

        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        accepted!.Status.Should().Be("Accepted");

        // Driver cancels accepted match
        var cancelResp = await driverClient.PostAsync($"api/v1/Transports/{match.Id}/cancel", null);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await cancelResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        cancelled!.Status.Should().Be("Cancelled");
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

        var p2Resp = await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 2, Description = "Ka kahekesi" });
        p2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m2 = await p2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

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
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var reqResp = await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1 });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Attempt to hijack counterNeed via PUT with isAd = true must fail with 404
        var hijackPut = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{match!.TransportNeedId}", new TransportNeedModel
        {
            Id = match.TransportNeedId,
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "HACKED", Address = "X" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "HACKED", Address = "Y" },
            PersonCount = 1,
            Price = 1m,
            IsAd = true,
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
}