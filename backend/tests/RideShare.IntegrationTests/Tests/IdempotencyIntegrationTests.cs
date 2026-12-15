using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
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
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "+372 5111 2222"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var normalizedEmail = email.ToUpperInvariant();
        var user = await db.Users.SingleAsync(u => u.NormalizedEmail == normalizedEmail);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();
        return (client, user.Id);
    }

    private static async Task<HttpResponseMessage> PostJsonWithKeyAsync<T>(
        HttpClient client,
        string url,
        T payload,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<HttpResponseMessage> PostEmptyWithKeyAsync(
        HttpClient client,
        string url,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add(IdempotencyHeaders.Key, idempotencyKey);
        return await client.SendAsync(request, cancellationToken);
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
        var dto1 = await loc1.Content.ReadFromJsonAsync<LocationModel>();

        var loc2 = await PostJsonWithKeyAsync(client, "api/v1/Locations", locPayload, locKey);
        loc2.StatusCode.Should().Be(HttpStatusCode.Created);
        loc2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var locReplayed).Should().BeTrue();
        locReplayed.Should().Contain("true");
        loc2.Headers.Location.Should().Be(loc1.Headers.Location);
        var dto2 = await loc2.Content.ReadFromJsonAsync<LocationModel>();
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
            AcceptedPaymentMethods = ["Cash"],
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
            Category = "Other",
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
    public async Task CreateReview_WithIdempotencyKey_ReplaysCreatedWithoutConflict()
    {
        var (passenger, passengerId) = await CreateAuthenticatedClientAsync("idem-rev-p");
        var (driver, _) = await CreateAuthenticatedClientAsync("idem-rev-d");
        using var _p = passenger;
        using var _d = driver;

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var matchResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "338REV" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passenger.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var needEntity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
            needEntity.StartAt = DateTime.UtcNow.AddHours(-3);
            await db.SaveChangesAsync();
        }

        var reviewKey = $"rev-{Guid.NewGuid():N}";
        var reviewPayload = new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 5,
            Comment = "Smooth ride!"
        };

        var rev1 = await PostJsonWithKeyAsync(passenger, "api/v1/Reviews", reviewPayload, reviewKey);
        rev1.StatusCode.Should().Be(HttpStatusCode.Created);
        rev1.Headers.Contains(IdempotencyHeaders.Replayed).Should().BeFalse();
        var revDto1 = await rev1.Content.ReadFromJsonAsync<ReviewModel>();
        revDto1.Should().NotBeNull();
        revDto1!.Rating.Should().Be(5);
        revDto1.Comment.Should().Be("Smooth ride!");

        var rev2 = await PostJsonWithKeyAsync(passenger, "api/v1/Reviews", reviewPayload, reviewKey);
        rev2.StatusCode.Should().Be(HttpStatusCode.Created);
        rev2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var replayed).Should().BeTrue();
        replayed.Should().Contain("true");
        var revDto2 = await rev2.Content.ReadFromJsonAsync<ReviewModel>();
        revDto2!.Id.Should().Be(revDto1.Id);
        revDto2.Rating.Should().Be(revDto1.Rating);
        revDto2.Comment.Should().Be(revDto1.Comment);

        var differentKeyConflict = await PostJsonWithKeyAsync(
            passenger,
            "api/v1/Reviews",
            reviewPayload,
            $"rev-other-{Guid.NewGuid():N}");
        differentKeyConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await verifyDb.Reviews.CountAsync(r =>
            r.TransportId == match.Id && r.ReviewerId == passengerId && !r.IsDeleted)).Should().Be(1);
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
            AcceptedPaymentMethods = ["Cash"],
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

    [Fact]
    public async Task OfferForNeed_RequestForOffer_And_BlockUser_WithIdempotencyKey_ReplayWithoutDuplicatesOrConflict()
    {
        var (passenger, passengerId) = await CreateAuthenticatedClientAsync("idem-match-p");
        var (driver, driverId) = await CreateAuthenticatedClientAsync("idem-match-d");
        var (blockedUser, blockedUserId) = await CreateAuthenticatedClientAsync("idem-match-b");
        using var _p = passenger;
        using var _d = driver;
        using var _b = blockedUser;

        // 1. OfferForNeed replay
        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerForNeedKey = $"ofn-{Guid.NewGuid():N}";
        var offerForNeedPayload = new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "101OFN" },
            AvailableSeatCount = 3,
            Price = 10m,
            Description = "Happy to drive"
        };

        var ofn1 = await PostJsonWithKeyAsync(driver, $"api/v1/Transports/offer-for-need/{need!.Id}", offerForNeedPayload, offerForNeedKey);
        ofn1.StatusCode.Should().Be(HttpStatusCode.Created);
        var ofnDto1 = await ofn1.Content.ReadFromJsonAsync<TransportMatchModel>();

        var ofn2 = await PostJsonWithKeyAsync(driver, $"api/v1/Transports/offer-for-need/{need.Id}", offerForNeedPayload, offerForNeedKey);
        ofn2.StatusCode.Should().Be(HttpStatusCode.Created);
        ofn2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var ofnReplayed).Should().BeTrue();
        ofnReplayed.Should().Contain("true");
        var ofnDto2 = await ofn2.Content.ReadFromJsonAsync<TransportMatchModel>();
        ofnDto2!.Id.Should().Be(ofnDto1!.Id);

        // 2. RequestForOffer replay
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "202RFO" },
            AvailableSeatCount = 3,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var requestForOfferKey = $"rfo-{Guid.NewGuid():N}";
        var requestForOfferPayload = new RequestForOfferRequest
        {
            PersonCount = 2,
            Price = 11m,
            Description = "2 seats please"
        };

        var rfo1 = await PostJsonWithKeyAsync(passenger, $"api/v1/Transports/request-for-offer/{offer!.Id}", requestForOfferPayload, requestForOfferKey);
        rfo1.StatusCode.Should().Be(HttpStatusCode.Created);
        var rfoDto1 = await rfo1.Content.ReadFromJsonAsync<TransportMatchModel>();

        var rfo2 = await PostJsonWithKeyAsync(passenger, $"api/v1/Transports/request-for-offer/{offer.Id}", requestForOfferPayload, requestForOfferKey);
        rfo2.StatusCode.Should().Be(HttpStatusCode.Created);
        rfo2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var rfoReplayed).Should().BeTrue();
        rfoReplayed.Should().Contain("true");
        var rfoDto2 = await rfo2.Content.ReadFromJsonAsync<TransportMatchModel>();
        rfoDto2!.Id.Should().Be(rfoDto1!.Id);

        // 3. Account/Blocks replay
        var blockKey = $"blk-{Guid.NewGuid():N}";
        var blockPayload = new CreateUserBlockRequest { BlockedUserId = blockedUserId };

        var blk1 = await PostJsonWithKeyAsync(passenger, "api/v1/Account/Blocks", blockPayload, blockKey);
        blk1.StatusCode.Should().Be(HttpStatusCode.Created);
        var blkDto1 = await blk1.Content.ReadFromJsonAsync<BlockedUserModel>();

        var blk2 = await PostJsonWithKeyAsync(passenger, "api/v1/Account/Blocks", blockPayload, blockKey);
        blk2.StatusCode.Should().Be(HttpStatusCode.Created);
        blk2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out var blkReplayed).Should().BeTrue();
        blkReplayed.Should().Contain("true");
        var blkDto2 = await blk2.Content.ReadFromJsonAsync<BlockedUserModel>();
        blkDto2!.Id.Should().Be(blkDto1!.Id);
        blkDto2.BlockedUserId.Should().Be(blockedUserId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Transports.CountAsync(t => t.TransportNeedId == need.Id && !t.IsDeleted)).Should().Be(1);
        (await db.Transports.CountAsync(t => t.TransportOfferId == offer.Id && !t.IsDeleted)).Should().Be(1);
        (await db.UserBlocks.CountAsync(b => b.BlockerId == passengerId && b.BlockedUserId == blockedUserId && !b.IsDeleted)).Should().Be(1);
        // Passenger received 1 OfferReceived notification; driver received 1 RequestReceived notification
        (await db.Notifications.CountAsync(n => n.UserId == passengerId && !n.IsDeleted)).Should().Be(1);
        (await db.Notifications.CountAsync(n => n.UserId == driverId && !n.IsDeleted)).Should().Be(1);
    }

    [Fact]
    public async Task PostCommit_NotificationAlertRealtimeFailure_And_ClientAbort_StillCompleteIdempotencyAndReplay()
    {
        var activeClientDisconnectSignal = new DisconnectSignal();
        using var isolatedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(activeClientDisconnectSignal);
                services.RemoveAll<ISavedAlertService>();
                services.AddScoped<ISavedAlertService, AbortingAndFailingSavedAlertService>();
                services.RemoveAll<INotificationService>();
                services.AddScoped<INotificationService, AbortingAndFailingNotificationService>();
                services.RemoveAll<IRealtimeNotifier>();
                services.AddSingleton<IRealtimeNotifier, FailingRealtimeNotifier>();
            });
        });

        async Task<(HttpClient Client, Guid UserId)> CreateUserAsync(string prefix)
        {
            var client = isolatedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
            var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
            {
                Email = email,
                Password = "Password1!",
                PasswordConfirmation = "Password1!",
                FirstName = "Test",
                LastName = "User",
                PhoneNumber = "+372 5111 2222"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

            using var scope = isolatedFactory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var normalized = email.ToUpperInvariant();
            var user = await db.Users.SingleAsync(u => u.NormalizedEmail == normalized);
            user.EmailConfirmed = true;
            await db.SaveChangesAsync();
            return (client, user.Id);
        }

        var (driver, driverId) = await CreateUserAsync("idem-postfail-d");
        var (passenger, _) = await CreateUserAsync("idem-postfail-p");
        using var _d = driver;
        using var _p = passenger;

        // 1. Listing creation: client disconnects after DB commit during post-commit alert fan-out (which also fails).
        // Server must still complete idempotency so retry replays 201 Created without creating duplicate listings.
        var offerKey = $"pf-offer-{Guid.NewGuid():N}";
        var offerPayload = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "303PFL" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        };

        using (var offerAbortCts = new CancellationTokenSource())
        {
            activeClientDisconnectSignal.Set(offerAbortCts);
            try
            {
                await PostJsonWithKeyAsync(driver, "api/v1/TransportOffers", offerPayload, offerKey, offerAbortCts.Token);
            }
            catch (OperationCanceledException) when (offerAbortCts.IsCancellationRequested)
            {
                // Expected: client connection dropped right after commit.
            }
        }

        // Wait briefly for server pipeline to finish CompleteAsync after client disconnect
        var offer2 = await RetryUntilNotInProgressAsync(
            () => PostJsonWithKeyAsync(driver, "api/v1/TransportOffers", offerPayload, offerKey));
        offer2.StatusCode.Should().Be(HttpStatusCode.Created);
        offer2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var offerDto2 = await offer2.Content.ReadFromJsonAsync<TransportOfferModel>();
        offerDto2.Should().NotBeNull();

        // 2. RequestForOffer + Accept: post-commit notification/SignalR failure and client disconnect still complete idempotency.
        var rfoKey = $"pf-rfo-{Guid.NewGuid():N}";
        var rfoPayload = new RequestForOfferRequest { PersonCount = 1, Price = 15m };
        using (var rfoAbortCts = new CancellationTokenSource())
        {
            activeClientDisconnectSignal.Set(rfoAbortCts);
            try
            {
                await PostJsonWithKeyAsync(passenger, $"api/v1/Transports/request-for-offer/{offerDto2!.Id}", rfoPayload, rfoKey, rfoAbortCts.Token);
            }
            catch (OperationCanceledException) when (rfoAbortCts.IsCancellationRequested)
            {
                // Expected: client connection dropped right after commit.
            }
        }

        var rfo2 = await RetryUntilNotInProgressAsync(
            () => PostJsonWithKeyAsync(passenger, $"api/v1/Transports/request-for-offer/{offerDto2!.Id}", rfoPayload, rfoKey));
        rfo2.StatusCode.Should().Be(HttpStatusCode.Created);
        rfo2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var match2 = await rfo2.Content.ReadFromJsonAsync<TransportMatchModel>();
        match2.Should().NotBeNull();

        var acceptKey = $"pf-acc-{Guid.NewGuid():N}";
        using (var accAbortCts = new CancellationTokenSource())
        {
            activeClientDisconnectSignal.Set(accAbortCts);
            try
            {
                await PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{match2!.Id}/accept", acceptKey, accAbortCts.Token);
            }
            catch (OperationCanceledException) when (accAbortCts.IsCancellationRequested)
            {
                // Expected: client connection dropped right after commit.
            }
        }

        var acc2 = await RetryUntilNotInProgressAsync(
            () => PostEmptyWithKeyAsync(driver, $"api/v1/Transports/{match2!.Id}/accept", acceptKey));
        acc2.StatusCode.Should().Be(HttpStatusCode.OK);
        acc2.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        (await acc2.Content.ReadFromJsonAsync<TransportMatchModel>())!.Status.Should().Be("Accepted");

        using var verifyScope = isolatedFactory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await verifyDb.TransportOffer.CountAsync(o => o.UserId == driverId && !o.IsDeleted)).Should().Be(1);
        (await verifyDb.Transports.CountAsync(t => t.TransportOfferId == offerDto2!.Id && !t.IsDeleted)).Should().Be(1);
    }

    private static async Task<HttpResponseMessage> RetryUntilNotInProgressAsync(Func<Task<HttpResponseMessage>> sendAsync)
    {
        for (var i = 0; i < 20; i++)
        {
            var resp = await sendAsync();
            if (resp.StatusCode != HttpStatusCode.Conflict)
            {
                return resp;
            }

            resp.Dispose();
            await Task.Delay(25);
        }

        return await sendAsync();
    }

    [Fact]
    public async Task ConcurrentRetries_AgainstExpiredIdempotencyKey_DoNotThrow500_AndOnlyExecuteOnce()
    {
        var (client, userId) = await CreateAuthenticatedClientAsync("idem-exp-conc");
        using var _c = client;

        var key = $"exp-{Guid.NewGuid():N}";
        var payload = new CreateUpdateVehicleModel
        {
            Make = "Mazda",
            Model = "6",
            Number = "888EXP"
        };

        var initial = await PostJsonWithKeyAsync(client, "api/v1/Vehicles", payload, key);
        initial.StatusCode.Should().Be(HttpStatusCode.Created);
        var initialVehicle = await initial.Content.ReadFromJsonAsync<VehicleModel>();

        // Expire the stored idempotency record
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var record = await db.IdempotencyRecords.SingleAsync(r => r.UserId == userId && r.IdempotencyKey == key);
            record.CreatedAtUtc = DateTime.UtcNow.AddHours(-25);
            record.ExpiresAtUtc = DateTime.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
        }

        // Fire concurrent retries against the expired key
        const int concurrency = 8;
        var responses = await Task.WhenAll(
            Enumerable.Range(0, concurrency)
                .Select(_ => PostJsonWithKeyAsync(client, "api/v1/Vehicles", payload, key)));

        foreach (var resp in responses)
        {
            resp.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            resp.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);
        }

        var createdResponses = responses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        createdResponses.Should().NotBeEmpty();
        var newVehicle = await createdResponses[0].Content.ReadFromJsonAsync<VehicleModel>();
        newVehicle!.Id.Should().NotBe(initialVehicle!.Id);

        // Subsequent sequential retry replays the single newly created vehicle
        var replay = await PostJsonWithKeyAsync(client, "api/v1/Vehicles", payload, key);
        replay.StatusCode.Should().Be(HttpStatusCode.Created);
        replay.Headers.TryGetValues(IdempotencyHeaders.Replayed, out _).Should().BeTrue();
        var replayedVehicle = await replay.Content.ReadFromJsonAsync<VehicleModel>();
        replayedVehicle!.Id.Should().Be(newVehicle.Id);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Vehicle.CountAsync(v => v.UserId == userId && !v.IsDeleted)).Should().Be(2);
        }

        // Also test concurrent retries against an expired InProgress record
        var staleInProgressKey = $"exp-inp-{Guid.NewGuid():N}";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                RequestMethod = "POST",
                RequestPath = "/api/v1/vehicles",
                IdempotencyKey = staleInProgressKey,
                RequestHash = "stale-hash",
                IsCompleted = false,
                CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10),
                ExpiresAtUtc = DateTime.UtcNow.AddHours(24)
            });
            await db.SaveChangesAsync();
        }

        var inProgressResponses = await Task.WhenAll(
            Enumerable.Range(0, concurrency)
                .Select(_ => PostJsonWithKeyAsync(client, "api/v1/Vehicles", payload, staleInProgressKey)));

        foreach (var resp in inProgressResponses)
        {
            resp.StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);
            resp.StatusCode.Should().BeOneOf(HttpStatusCode.Created, HttpStatusCode.Conflict);
        }

        inProgressResponses.Should().Contain(r => r.StatusCode == HttpStatusCode.Created);
    }

    [Fact]
    public async Task IdempotencyCleanupBackgroundService_PurgesExpiredRecordsInBoundedBatches_WithoutTouchingActiveRecords()
    {
        using var isolatedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("IdempotencyCleanup:BatchSize", "2");
            builder.UseSetting("IdempotencyCleanup:PollingInterval", "12:00:00");
        });

        var (client, userId) = await CreateUserWithFactoryAsync(isolatedFactory, "idem-cleanup");
        using var _c = client;

        var now = DateTime.UtcNow;
        var expiredIds = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var activeIds = Enumerable.Range(0, 2).Select(_ => Guid.NewGuid()).ToArray();

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            for (var i = 0; i < expiredIds.Length; i++)
            {
                db.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    Id = expiredIds[i],
                    UserId = userId,
                    RequestMethod = "POST",
                    RequestPath = "/api/v1/vehicles",
                    IdempotencyKey = $"cleanup-exp-{i}-{Guid.NewGuid():N}",
                    RequestHash = "hash",
                    IsCompleted = true,
                    ResponseStatusCode = 201,
                    CreatedAtUtc = now.AddHours(-30 - i),
                    ExpiresAtUtc = now.AddMinutes(-10 - i)
                });
            }

            for (var i = 0; i < activeIds.Length; i++)
            {
                db.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    Id = activeIds[i],
                    UserId = userId,
                    RequestMethod = "POST",
                    RequestPath = "/api/v1/vehicles",
                    IdempotencyKey = $"cleanup-act-{i}-{Guid.NewGuid():N}",
                    RequestHash = "hash",
                    IsCompleted = true,
                    ResponseStatusCode = 201,
                    CreatedAtUtc = now,
                    ExpiresAtUtc = now.AddHours(12)
                });
            }

            await db.SaveChangesAsync();
        }

        var cleanupService = isolatedFactory.Services
            .GetServices<IHostedService>()
            .OfType<IdempotencyCleanupBackgroundService>()
            .Single();

        (await cleanupService.RunSweepOnceAsync()).Should().Be(2);
        (await cleanupService.RunSweepOnceAsync()).Should().Be(2);
        (await cleanupService.RunSweepOnceAsync()).Should().Be(1);
        (await cleanupService.RunSweepOnceAsync()).Should().Be(0);

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.IdempotencyRecords.CountAsync(r => expiredIds.Contains(r.Id))).Should().Be(0);
            (await db.IdempotencyRecords.CountAsync(r => activeIds.Contains(r.Id))).Should().Be(2);
        }
    }

    private static async Task<(HttpClient Client, Guid UserId)> CreateUserWithFactoryAsync(
        WebApplicationFactory<Program> factory,
        string prefix)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "+372 5111 2222"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var normalized = email.ToUpperInvariant();
        var user = await db.Users.SingleAsync(u => u.NormalizedEmail == normalized);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();
        return (client, user.Id);
    }

    private sealed class DisconnectSignal
    {
        private CancellationTokenSource? _current;

        public void Set(CancellationTokenSource cts) => Interlocked.Exchange(ref _current, cts);

        public void TriggerDisconnect()
        {
            var cts = Interlocked.Exchange(ref _current, null);
            cts?.Cancel();
        }
    }

    private sealed class AbortingAndFailingSavedAlertService(DisconnectSignal disconnectSignal) : ISavedAlertService
    {
        public Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<SavedAlertModel>());

        public Task<ServiceResult<SavedAlertModel>> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.NotFound<SavedAlertModel>("Saved alert not found."));

        public Task<ServiceResult<SavedAlertModel>> CreateAsync(CreateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<SavedAlertModel>> UpdateAsync(Guid id, UpdateSavedAlertRequest request, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<SavedAlertModel>> SetActiveAsync(Guid id, bool isActive, Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>>> GetMatchesAsync(Guid id, Guid userId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.NotFound("Saved alert not found."));

        public Task NotifyMatchingAlertsAsync(AlertMatchContext context, CancellationToken cancellationToken = default)
        {
            disconnectSignal.TriggerDisconnect();
            throw new InvalidOperationException("Simulated saved alert dispatch failure.");
        }
    }

    private sealed class AbortingAndFailingNotificationService(DisconnectSignal disconnectSignal) : INotificationService
    {
        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = 1, int pageSize = 20, bool unreadOnly = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new NotificationsResponse());

        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MarkAllReadResponse());

        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            disconnectSignal.TriggerDisconnect();
            throw new InvalidOperationException("Simulated notification failure.");
        }

        public Task NotifyTemplatedAsync(Guid recipientUserId, ENotificationType type, NotificationTemplate notificationTemplate, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            disconnectSignal.TriggerDisconnect();
            throw new InvalidOperationException("Simulated templated notification failure.");
        }

        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated bulk notification failure.");

        public Task NotifyManyTemplatedAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated bulk templated notification failure.");
    }

    private sealed class FailingRealtimeNotifier : IRealtimeNotifier
    {
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            throw new OperationCanceledException("Simulated SignalR broadcast cancellation.");

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            throw new OperationCanceledException("Simulated SignalR notification cancellation.");

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> recipientUserIds, MatchStatusChangedEvent matchEvent, CancellationToken cancellationToken = default) =>
            throw new OperationCanceledException("Simulated SignalR match status cancellation.");
    }
}