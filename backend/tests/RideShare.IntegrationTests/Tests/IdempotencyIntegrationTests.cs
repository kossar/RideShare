using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class IdempotencyIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public IdempotencyIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(HttpClient Client, Guid UserId)> CreateAuthenticatedClientAsync(string prefix)
    {
        var client = CreateClient();
        var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Test",
            Lastname = "User",
            PhoneNumber = "+372 5111 2222"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var normalizedEmail = email.ToUpperInvariant();
        var userId = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail == normalizedEmail)
            .Select(u => u.Id)
            .SingleAsync();
        return (client, userId);
    }

    private static async Task<HttpResponseMessage> PostJsonWithKeyAsync<T>(
        HttpClient client,
        string url,
        T payload,
        string idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostEmptyWithKeyAsync(
        HttpClient client,
        string url,
        string idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task PostLocation_And_PostVehicle_WithIdempotencyKey_ReplayOriginalResourceWithoutDuplicates()
    {
        var (client, userId) = await CreateAuthenticatedClientAsync("idem-lv");
        using var _ = client;

        var locKey = $"loc-{Guid.NewGuid():N}";
        var locPayload = new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };

        var loc1 = await PostJsonWithKeyAsync(client, "api/v1/Locations", locPayload, locKey);
        loc1.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto1 = await loc1.Content.ReadFromJsonAsync<CreateUpdateLocationModel>();

        var loc2 = await PostJsonWithKeyAsync(client, "api/v1/Locations", locPayload, locKey);
        loc2.StatusCode.Should().Be(HttpStatusCode.Created);
        loc2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var locReplayed).Should().BeTrue();
        locReplayed.Should().Contain("true");
        loc2.Headers.Location.Should().Be(loc1.Headers.Location);
        var dto2 = await loc2.Content.ReadFromJsonAsync<CreateUpdateLocationModel>();
        dto2!.Id.Should().Be(dto1!.Id);

        var vehKey = $"veh-{Guid.NewGuid():N}";
        var vehPayload = new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "123IDM"
        };

        var veh1 = await PostJsonWithKeyAsync(client, "api/v1/Vehicles", vehPayload, vehKey);
        veh1.StatusCode.Should().Be(HttpStatusCode.Created);
        var vehDto1 = await veh1.Content.ReadFromJsonAsync<VehicleModel>();

        var veh2 = await PostJsonWithKeyAsync(client, "api/v1/Vehicles", vehPayload, vehKey);
        veh2.StatusCode.Should().Be(HttpStatusCode.Created);
        veh2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var vehReplayed).Should().BeTrue();
        vehReplayed.Should().Contain("true");
        var vehDto2 = await veh2.Content.ReadFromJsonAsync<VehicleModel>();
        vehDto2!.Id.Should().Be(vehDto1!.Id);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Location.CountAsync(l => l.UserId == userId && !l.IsDeleted)).Should().Be(1);
        (await db.Vehicle.CountAsync(v => v.UserId == userId && !v.IsDeleted)).Should().Be(1);
    }

    [Fact]
    public async Task PostTransportNeed_And_PostTransportOffer_WithRecurrence_ReplayWithoutDuplicateListingsOrAlertNotifications()
    {
        var (poster, posterId) = await CreateAuthenticatedClientAsync("idem-ad-poster");
        var (subscriber, subscriberId) = await CreateAuthenticatedClientAsync("idem-ad-sub");
        using var _p = poster;
        using var _s = subscriber;

        var uniqueCity = $"IdemCity{Guid.NewGuid():N}"[..16];

        // Subscribe to alerts matching the upcoming ads
        var alertKey = $"alert-{Guid.NewGuid():N}";
        var alertReq = new CreateSavedAlertRequest
        {
            AdType = "Any",
            OriginCity = uniqueCity,
            DestinationCity = "Tartu"
        };
        var alert1 = await PostJsonWithKeyAsync(subscriber, "api/v1/Alerts", alertReq, alertKey);
        alert1.StatusCode.Should().Be(HttpStatusCode.Created);
        var alertDto1 = await alert1.Content.ReadFromJsonAsync<SavedAlertModel>();

        var alert2 = await PostJsonWithKeyAsync(subscriber, "api/v1/Alerts", alertReq, alertKey);
        alert2.StatusCode.Should().Be(HttpStatusCode.Created);
        var alertDto2 = await alert2.Content.ReadFromJsonAsync<SavedAlertModel>();
        alertDto2!.Id.Should().Be(alertDto1!.Id);

        var day1 = DateTime.UtcNow.AddDays(3);
        var day2 = DateTime.UtcNow.AddDays(4);
        var day3 = DateTime.UtcNow.AddDays(5);

        var needPayload = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = uniqueCity, Address = "Start 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Dest 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = day1,
            RecurrenceDates = [day2, day3]
        };

        var needKey = $"need-{Guid.NewGuid():N}";
        var need1 = await PostJsonWithKeyAsync(poster, "api/v1/TransportNeeds", needPayload, needKey);
        need1.StatusCode.Should().Be(HttpStatusCode.Created);
        var needDto1 = await need1.Content.ReadFromJsonAsync<TransportNeedModel>();

        var need2 = await PostJsonWithKeyAsync(poster, "api/v1/TransportNeeds", needPayload, needKey);
        need2.StatusCode.Should().Be(HttpStatusCode.Created);
        need2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var needDto2 = await need2.Content.ReadFromJsonAsync<TransportNeedModel>();
        needDto2!.Id.Should().Be(needDto1!.Id);

        var offerPayload = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = uniqueCity, Address = "Start 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Dest 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "555IDM" },
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = day1,
            RecurrenceDates = [day2]
        };

        var offerKey = $"offer-{Guid.NewGuid():N}";
        var offer1 = await PostJsonWithKeyAsync(poster, "api/v1/TransportOffers", offerPayload, offerKey);
        offer1.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerDto1 = await offer1.Content.ReadFromJsonAsync<TransportOfferModel>();

        var offer2 = await PostJsonWithKeyAsync(poster, "api/v1/TransportOffers", offerPayload, offerKey);
        offer2.StatusCode.Should().Be(HttpStatusCode.Created);
        offer2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var offerDto2 = await offer2.Content.ReadFromJsonAsync<TransportOfferModel>();
        offerDto2!.Id.Should().Be(offerDto1!.Id);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.SavedAlerts.CountAsync(a => a.UserId == subscriberId && !a.IsDeleted)).Should().Be(1);
        (await db.TransportNeed.CountAsync(n => n.UserId == posterId && !n.IsDeleted)).Should().Be(3);
        (await db.TransportOffer.CountAsync(o => o.UserId == posterId && !o.IsDeleted)).Should().Be(2);
        // Only 1 alert notification per distinct listing creation (1 for need, 1 for offer)
        (await db.Notifications.CountAsync(n => n.UserId == subscriberId && !n.IsDeleted)).Should().Be(2);
    }

    [Fact]
    public async Task SendMessage_And_CreateReport_WithIdempotencyKey_ReplayWithoutDuplicates()
    {
        var (passenger, passengerId) = await CreateAuthenticatedClientAsync("idem-chat-p");
        var (driver, driverId) = await CreateAuthenticatedClientAsync("idem-chat-d");
        using var _p = passenger;
        using var _d = driver;

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var matchResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "777CHT" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        var msgKey = $"msg-{Guid.NewGuid():N}";
        var msgPayload = new SendChatMessageRequest { Content = "Olen kohal!" };

        var msg1 = await PostJsonWithKeyAsync(driver, $"api/v1/Transports/{match!.Id}/messages", msgPayload, msgKey);
        msg1.StatusCode.Should().Be(HttpStatusCode.Created);
        var msgDto1 = await msg1.Content.ReadFromJsonAsync<ChatMessageModel>();

        var msg2 = await PostJsonWithKeyAsync(driver, $"api/v1/Transports/{match.Id}/messages", msgPayload, msgKey);
        msg2.StatusCode.Should().Be(HttpStatusCode.Created);
        msg2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var msgDto2 = await msg2.Content.ReadFromJsonAsync<ChatMessageModel>();
        msgDto2!.Id.Should().Be(msgDto1!.Id);

        var reportKey = $"rep-{Guid.NewGuid():N}";
        var reportPayload = new CreateReportRequest
        {
            TargetUserId = driverId,
            Reason = "Duplicate retry test report"
        };

        var rep1 = await PostJsonWithKeyAsync(passenger, "api/v1/Reports", reportPayload, reportKey);
        rep1.StatusCode.Should().Be(HttpStatusCode.Created);
        var repDto1 = await rep1.Content.ReadFromJsonAsync<ReportModel>();

        var rep2 = await PostJsonWithKeyAsync(passenger, "api/v1/Reports", reportPayload, reportKey);
        rep2.StatusCode.Should().Be(HttpStatusCode.Created);
        rep2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var repDto2 = await rep2.Content.ReadFromJsonAsync<ReportModel>();
        repDto2!.Id.Should().Be(repDto1!.Id);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.ChatMessages.CountAsync(m => m.TransportId == match.Id && !m.IsDeleted)).Should().Be(1);
        (await db.Reports.CountAsync(r => r.ReporterId == passengerId && !r.IsDeleted)).Should().Be(1);
        // 1 OfferReceived + 1 ChatMessageReceived (not 2)
        (await db.Notifications.CountAsync(n => n.UserId == passengerId && !n.IsDeleted)).Should().Be(2);
    }

    [Fact]
    public async Task StateTransitions_AcceptDeclineCancel_ReplayWithIdempotencyKey_AndDistinguishAlreadyInTargetStateWithoutKey()
    {
        var (driver, driverId) = await CreateAuthenticatedClientAsync("idem-st-d");
        var (p1, p1Id) = await CreateAuthenticatedClientAsync("idem-st-p1");
        var (p2, p2Id) = await CreateAuthenticatedClientAsync("idem-st-p2");
        var (p3, p3Id) = await CreateAuthenticatedClientAsync("idem-st-p3");
        using var _d = driver;
        using var _p1 = p1;
        using var _p2 = p2;
        using var _p3 = p3;

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111STA" },
            AvailableSeatCount = 4,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var m1 = await (await p1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m2 = await (await p2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m3 = await (await p3.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        // 1. Accept with Idempotency-Key -> retries return 200 OK with original TransportMatchModel
        var acceptKey = $"acc-{Guid.NewGuid():N}";
        var acc1 = await PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{m1!.Id}/accept", acceptKey);
        acc1.StatusCode.Should().Be(HttpStatusCode.OK);
        var accDto1 = await acc1.Content.ReadFromJsonAsync<TransportMatchModel>();
        accDto1!.Status.Should().Be("Accepted");

        var acc2 = await PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{m1.Id}/accept", acceptKey);
        acc2.StatusCode.Should().Be(HttpStatusCode.OK);
        acc2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var accDto2 = await acc2.Content.ReadFromJsonAsync<TransportMatchModel>();
        accDto2!.Id.Should().Be(accDto1.Id);
        accDto2.Status.Should().Be("Accepted");

        // Accept without Idempotency-Key when already accepted -> 409 with distinguishing code "already_accepted"
        var accConflict = await driver.PostAsync($"api/v1/Transports/{m1.Id}/accept", null);
        accConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var accJson = await accConflict.Content.ReadFromJsonAsync<JsonElement>();
        accJson.GetProperty("code").GetString().Should().Be("already_accepted");

        // 2. Decline with Idempotency-Key -> retries return 200 OK
        var declineKey = $"dec-{Guid.NewGuid():N}";
        var dec1 = await PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{m2!.Id}/decline", declineKey);
        dec1.StatusCode.Should().Be(HttpStatusCode.OK);
        var dec2 = await PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{m2.Id}/decline", declineKey);
        dec2.StatusCode.Should().Be(HttpStatusCode.OK);
        dec2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        (await dec2.Content.ReadFromJsonAsync<TransportMatchModel>())!.Status.Should().Be("Denied");

        // Decline without Idempotency-Key when already declined -> 409 with "already_declined"
        var decConflict = await driver.PostAsync($"api/v1/Transports/{m2.Id}/decline", null);
        decConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var decJson = await decConflict.Content.ReadFromJsonAsync<JsonElement>();
        decJson.GetProperty("code").GetString().Should().Be("already_declined");

        // 3. Cancel with Idempotency-Key -> retries return 200 OK
        var cancelKey = $"can-{Guid.NewGuid():N}";
        var cancelBody = new CancelTransportRequest { Reason = "Delayed flight" };
        var can1 = await PostJsonWithKeyAsync(p3, $"api/v1/Transports/{m3!.Id}/cancel", cancelBody, cancelKey);
        can1.StatusCode.Should().Be(HttpStatusCode.OK);
        var can2 = await PostJsonWithKeyAsync(p3, $"api/v1/Transports/{m3.Id}/cancel", cancelBody, cancelKey);
        can2.StatusCode.Should().Be(HttpStatusCode.OK);
        can2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var canDto2 = await can2.Content.ReadFromJsonAsync<TransportMatchModel>();
        canDto2!.Status.Should().Be("Cancelled");
        canDto2.CancellationReason.Should().Be("Delayed flight");

        // Cancel without Idempotency-Key when already cancelled -> 409 with "already_cancelled"
        var canConflict = await p3.PostAsync($"api/v1/Transports/{m3.Id}/cancel", null);
        canConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var canJson = await canConflict.Content.ReadFromJsonAsync<JsonElement>();
        canJson.GetProperty("code").GetString().Should().Be("already_cancelled");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Each participant should only receive 1 notification (not duplicated on retries)
        (await db.Notifications.CountAsync(n => n.UserId == p1Id && !n.IsDeleted)).Should().Be(1);
        (await db.Notifications.CountAsync(n => n.UserId == p2Id && !n.IsDeleted)).Should().Be(1);
        // Driver received 3 RequestReceived + 1 MatchCancelled = 4
        (await db.Notifications.CountAsync(n => n.UserId == driverId && !n.IsDeleted)).Should().Be(4);
    }

    [Fact]
    public async Task IdempotencyKey_HandlesPayloadMismatch_InvalidHeaders_FailedAttemptRelease_AndUserIsolation()
    {
        var (userA, _) = await CreateAuthenticatedClientAsync("idem-edge-a");
        var (userB, _) = await CreateAuthenticatedClientAsync("idem-edge-b");
        using var _a = userA;
        using var _b = userB;

        // Invalid headers -> 400 ProblemDetails
        var emptyHeaderResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "VW", Model = "Polo", Number = "001EMP" },
            "   ");
        emptyHeaderResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        emptyHeaderResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var tooLongKey = new string('k', IdempotencyHeaders.MaxKeyLength + 1);
        var longHeaderResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "VW", Model = "Polo", Number = "002LNG" },
            tooLongKey);
        longHeaderResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Failed 400 validation request does not poison the key
        var recoverableKey = $"rec-{Guid.NewGuid():N}";
        var invalidPayloadResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "VW", Model = "Polo", Number = "" },
            recoverableKey);
        invalidPayloadResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var fixedPayloadResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "VW", Model = "Polo", Number = "003FIX" },
            recoverableKey);
        fixedPayloadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var fixedVehicle = await fixedPayloadResp.Content.ReadFromJsonAsync<VehicleModel>();

        // Reusing the same key with a DIFFERENT payload -> 409 Conflict
        var mismatchResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "BMW", Model = "X5", Number = "999MIS" },
            recoverableKey);
        mismatchResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var mismatchJson = await mismatchResp.Content.ReadFromJsonAsync<JsonElement>();
        mismatchJson.GetProperty("code").GetString().Should().Be("idempotency_key_payload_mismatch");

        // Another user reusing the exact same key succeeds independently
        var userBResp = await PostJsonWithKeyAsync(
            userB,
            "api/v1/Vehicles",
            new CreateUpdateVehicleModel { Make = "Honda", Model = "Jazz", Number = "004USB" },
            recoverableKey);
        userBResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var userBVehicle = await userBResp.Content.ReadFromJsonAsync<VehicleModel>();
        userBVehicle!.Id.Should().NotBe(fixedVehicle!.Id);

        // Same user reusing the same key on a DIFFERENT endpoint succeeds independently
        var userALocResp = await PostJsonWithKeyAsync(
            userA,
            "api/v1/Locations",
            new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            recoverableKey);
        userALocResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}