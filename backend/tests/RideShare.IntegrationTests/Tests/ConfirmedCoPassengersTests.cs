using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ConfirmedCoPassengersTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ConfirmedCoPassengersTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(HttpClient Client, Guid UserId, string Email)> CreateConfirmedUserAsync(
        string prefix,
        string firstName,
        string lastName,
        string phone)
    {
        var client = CreateClient();
        var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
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
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        await _factory.ConfirmUserEmailAsync(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        return (client, jwt.UserId, email);
    }

    [Fact]
    public async Task GetTransportOffer_PopulatesConfirmedPassengersWithoutPiiLeakage_AndRespectsStatuses()
    {
        var (driverClient, driverId, _) = await CreateConfirmedUserAsync(
            "co-drv", "Jaan", "SecretDriverLast", "+372 5111 1001");
        var (p1Client, p1Id, p1Email) = await CreateConfirmedUserAsync(
            "co-p1", "Kati", "SecretPassOneLast", "+372 5111 1002");
        var (p2Client, p2Id, p2Email) = await CreateConfirmedUserAsync(
            "co-p2", "Mati", "SecretPassTwoLast", "+372 5111 1003");
        var (p3Client, _, p3Email) = await CreateConfirmedUserAsync(
            "co-p3", "Liis", "SecretPendingLast", "+372 5111 1004");
        var (p4Client, _, p4Email) = await CreateConfirmedUserAsync(
            "co-p4", "Peeter", "SecretDeniedLast", "+372 5111 1005");
        var (viewerClient, _, _) = await CreateConfirmedUserAsync(
            "co-view", "Mari", "ViewerLast", "+372 5111 1006");
        using var _drv = driverClient;
        using var _p1 = p1Client;
        using var _p2 = p2Client;
        using var _p3 = p3Client;
        using var _p4 = p4Client;
        using var _vw = viewerClient;
        using var anonClient = CreateClient();

        // Create multi-stop ride offer: Tallinn -> Paide -> Tartu
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Secret Origin Street 1"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Secret Destination Street 2"
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Secret Stop Street 3",
                    Latitude = 58.885,
                    Longitude = 25.557,
                    EstimatedOffsetMinutes = 60,
                    PriceFromStart = 6m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "111SEC"
            },
            AvailableSeatCount = 4,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var paideStopId = offer!.StopLocations!.Single().Id!.Value;

        // Seed published and unpublished reviews for Kati (p1), and mark Mati (p2) emailConfirmed = false
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r1 = new Review { ReviewerId = driverId, RevieweeId = p1Id, TransportId = Guid.NewGuid(), Rating = 5 };
            r1.Publish(DateTime.UtcNow.AddDays(-2));
            var r2 = new Review { ReviewerId = p2Id, RevieweeId = p1Id, TransportId = Guid.NewGuid(), Rating = 4 };
            r2.Publish(DateTime.UtcNow.AddDays(-1));
            var unpublished = new Review { ReviewerId = p1Id, RevieweeId = p1Id, TransportId = Guid.NewGuid(), Rating = 1 };
            db.Reviews.AddRange(r1, r2, unpublished);
            await db.SaveChangesAsync();
        }

        // p1 books Tallinn -> Paide (1 seat) and driver accepts
        var m1Resp = await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            DropoffStopId = paideStopId
        });
        m1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m1 = await m1Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // p2 books Paide -> Tartu (2 seats) and driver accepts
        var m2Resp = await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 2,
            PickupStopId = paideStopId
        });
        m2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m2 = await m2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{m2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // p3 submits (stays Submitted -> must NOT appear)
        var m3Resp = await p3Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1
        });
        m3Resp.StatusCode.Should().Be(HttpStatusCode.Created);

        // p4 submits and driver declines (Denied -> must NOT appear)
        var m4Resp = await p4Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1
        });
        m4Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m4 = await m4Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{m4!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Check as signed-in prospective viewer AND anonymous viewer
        foreach (var client in new[] { viewerClient, anonClient })
        {
            var getResp = await client.GetAsync($"api/v1/TransportOffers/{offer.Id}");
            getResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var rawJson = await getResp.Content.ReadAsStringAsync();

            // Zero PII leakage check on raw JSON payload
            rawJson.Should().NotContain("SecretPassOneLast");
            rawJson.Should().NotContain("SecretPassTwoLast");
            rawJson.Should().NotContain("SecretPendingLast");
            rawJson.Should().NotContain("SecretDeniedLast");
            rawJson.Should().NotContain(p1Email);
            rawJson.Should().NotContain(p2Email);
            rawJson.Should().NotContain(p3Email);
            rawJson.Should().NotContain(p4Email);
            rawJson.Should().NotContain("+372 5111 1002");
            rawJson.Should().NotContain("+372 5111 1003");
            rawJson.Should().NotContain("Secret Origin Street 1");
            rawJson.Should().NotContain("Secret Destination Street 2");
            rawJson.Should().NotContain("Secret Stop Street 3");
            rawJson.Should().NotContain("Liis");
            rawJson.Should().NotContain("Peeter");

            var dto = JsonHelper.DeserializeWithWebDefaults<TransportOfferModel>(rawJson);
            dto.Should().NotBeNull();
            dto!.HasBlockedCoPassenger.Should().BeFalse();
            dto.ConfirmedPassengers.Should().NotBeNull();
            dto.ConfirmedPassengers!.Should().HaveCount(2);

            var first = dto.ConfirmedPassengers![0];
            first.UserId.Should().Be(p1Id);
            first.FirstName.Should().Be("Kati");
            first.EmailConfirmed.Should().BeTrue();
            first.ReviewCount.Should().Be(2);
            first.AverageRating.Should().BeApproximately(4.5, 0.01);
            first.PersonCount.Should().Be(1);
            first.PickupCity.Should().Be("Tallinn");
            first.DropoffCity.Should().Be("Paide");

            var second = dto.ConfirmedPassengers[1];
            second.UserId.Should().Be(p2Id);
            second.FirstName.Should().Be("Mati");
            second.EmailConfirmed.Should().BeTrue();
            second.ReviewCount.Should().Be(0);
            second.AverageRating.Should().BeNull();
            second.PersonCount.Should().Be(2);
            second.PickupCity.Should().Be("Paide");
            second.DropoffCity.Should().Be("Tartu");
        }
    }

    [Fact]
    public async Task GetTransportOffer_BilateralUserBlock_WithholdsBlockedCoPassengerAndFlagsWarning()
    {
        var (driverClient, _, _) = await CreateConfirmedUserAsync(
            "blkco-drv", "Jaan", "Driver", "+372 5222 1001");
        var (p1Client, p1Id, _) = await CreateConfirmedUserAsync(
            "blkco-p1", "Kati", "BlockedByViewer", "+372 5222 1002");
        var (p2Client, p2Id, _) = await CreateConfirmedUserAsync(
            "blkco-p2", "Mati", "BlocksViewer", "+372 5222 1003");
        var (p3Client, p3Id, _) = await CreateConfirmedUserAsync(
            "blkco-p3", "Liis", "NormalCoPassenger", "+372 5222 1004");
        var (viewerClient, viewerId, _) = await CreateConfirmedUserAsync(
            "blkco-vw", "Mari", "Viewer", "+372 5222 1005");
        using var _drv = driverClient;
        using var _p1 = p1Client;
        using var _p2 = p2Client;
        using var _p3 = p3Client;
        using var _vw = viewerClient;

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "222BLK" },
            AvailableSeatCount = 4,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        foreach (var pClient in new[] { p1Client, p2Client, p3Client })
        {
            var mResp = await pClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
            {
                PersonCount = 1
            });
            mResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = await mResp.Content.ReadFromJsonAsync<TransportMatchModel>();
            (await driverClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Viewer blocks Kati (p1); Mati (p2) blocks Viewer (reverse direction)
        (await viewerClient.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = p1Id }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await p2Client.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = viewerId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var viewerOfferResp = await viewerClient.GetAsync($"api/v1/TransportOffers/{offer!.Id}");
        viewerOfferResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawJson = await viewerOfferResp.Content.ReadAsStringAsync();

        // Neither Kati nor Mati should appear in the response at all
        rawJson.Should().NotContain("Kati");
        rawJson.Should().NotContain("Mati");
        rawJson.Should().NotContain(p1Id.ToString());
        rawJson.Should().NotContain(p2Id.ToString());

        var viewerOffer = await (await viewerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        viewerOffer!.HasBlockedCoPassenger.Should().BeTrue();
        viewerOffer.ConfirmedPassengers.Should().ContainSingle();
        viewerOffer.ConfirmedPassengers![0].UserId.Should().Be(p3Id);
        viewerOffer.ConfirmedPassengers[0].FirstName.Should().Be("Liis");

        // Unblock Kati and Mati unblocks Viewer -> warning clears and all 3 appear
        (await viewerClient.DeleteAsync($"api/v1/Account/Blocks/{p1Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await p2Client.DeleteAsync($"api/v1/Account/Blocks/{viewerId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var restoredOffer = await (await viewerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        restoredOffer!.HasBlockedCoPassenger.Should().BeFalse();
        restoredOffer.ConfirmedPassengers.Should().HaveCount(3);
        restoredOffer.ConfirmedPassengers!.Select(p => p.UserId).Should().BeEquivalentTo([p1Id, p2Id, p3Id]);
    }

    [Fact]
    public async Task RepositoryGetDtoByIdAsync_IncludesCompletedPastRidePassengers_AndExcludesSoftDeletedOrUnblocked()
    {
        var (driverClient, _, _) = await CreateConfirmedUserAsync(
            "pastco-drv", "Jaan", "Driver", "+372 5333 1001");
        var (p1Client, p1Id, _) = await CreateConfirmedUserAsync(
            "pastco-p1", "Kadri", "PastRider", "+372 5333 1002");
        var (p2Client, p2Id, _) = await CreateConfirmedUserAsync(
            "pastco-p2", "Toomas", "DeletedMatch", "+372 5333 1003");
        var (viewerClient, viewerId, _) = await CreateConfirmedUserAsync(
            "pastco-vw", "Tiina", "Viewer", "+372 5333 1004");
        using var _drv = driverClient;
        using var _p1 = p1Client;
        using var _p2 = p2Client;
        using var _vw = viewerClient;

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "333PST" },
            AvailableSeatCount = 3,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var m1Resp = await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 1 });
        m1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m1 = await m1Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var m2Resp = await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1 });
        m2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var m2 = await m2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{m2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Move ride to the past, complete m1, soft-delete m2
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offerEntity = await db.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            offerEntity.StartAt = DateTime.UtcNow.AddHours(-3);
            var t1 = await db.Transports.SingleAsync(t => t.Id == m1.Id);
            t1.Complete();
            var t2 = await db.Transports.SingleAsync(t => t.Id == m2.Id);
            t2.SoftDelete(DateTime.UtcNow);
            await db.SaveChangesAsync();

            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dto = await unitOfWork.TransportOffers.GetDtoByIdAsync(offer.Id, viewerId);
            dto.Should().NotBeNull();
            dto!.HasBlockedCoPassenger.Should().BeFalse();
            dto.ConfirmedPassengers.Should().ContainSingle();
            dto.ConfirmedPassengers![0].UserId.Should().Be(p1Id);
            dto.ConfirmedPassengers[0].FirstName.Should().Be("Kadri");
            dto.ConfirmedPassengers[0].PickupCity.Should().Be("Tallinn");
            dto.ConfirmedPassengers[0].DropoffCity.Should().Be("Pärnu");

            // Now add bilateral block for p1 and verify empty list + HasBlockedCoPassenger = true
            db.UserBlocks.Add(new UserBlock
            {
                BlockerId = viewerId,
                BlockedUserId = p1Id
            });
            await db.SaveChangesAsync();

            var blockedDto = await unitOfWork.TransportOffers.GetDtoByIdAsync(offer.Id, viewerId);
            blockedDto.Should().NotBeNull();
            blockedDto!.HasBlockedCoPassenger.Should().BeTrue();
            blockedDto.ConfirmedPassengers.Should().BeEmpty();
        }
    }
}