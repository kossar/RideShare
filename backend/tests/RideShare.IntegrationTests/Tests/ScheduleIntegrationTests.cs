using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ScheduleIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ScheduleIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterAsync(HttpClient client, string email, string firstName, string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = firstName,
            Lastname = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task Schedule_RequiresAuthentication()
    {
        using var client = CreateClient();
        var resp = await client.GetAsync("api/v1/Transports/schedule");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Schedule_ReturnsUpcomingRidesForDriverAndPassenger_WithoutCrossUserLeak()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var bystanderClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"sched-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, $"sched-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var bystanderToken = await RegisterAsync(bystanderClient, $"sched-bys-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Mets");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var sooner = DateTime.UtcNow.AddDays(2);
        var later = DateTime.UtcNow.AddDays(5);

        // Driver creates an upcoming offer (later) and an upcoming open need (sooner)
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = true,
            StartAt = later
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var needResp = await driverClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Ülemiste 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = sooner
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Passenger requests a seat on driver's offer -> driver accepts
        var matchResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 2 });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driverClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Driver's schedule: 2 items ordered by StartAt ascending (open need first, accepted offer second)
        var driverSchedule = await (await driverClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        driverSchedule.Should().HaveCount(2);
        driverSchedule![0].Role.Should().Be("Passenger");
        driverSchedule[0].Status.Should().Be("Open");
        driverSchedule[0].OriginCity.Should().Be("Pärnu");

        driverSchedule[1].Role.Should().Be("Driver");
        driverSchedule[1].Status.Should().Be("Accepted");
        driverSchedule[1].TargetAdId.Should().Be(offer.Id);
        driverSchedule[1].TargetAdType.Should().Be("Offer");
        driverSchedule[1].CounterpartName.Should().Be("Kati Kask");

        // Passenger's schedule: 1 accepted match as Passenger with driver's name
        var passengerSchedule = await (await passengerClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        passengerSchedule.Should().ContainSingle();
        passengerSchedule![0].Role.Should().Be("Passenger");
        passengerSchedule[0].Status.Should().Be("Accepted");
        passengerSchedule[0].CounterpartName.Should().Be("Jaan Tamm");

        // Bystander sees empty schedule
        var bystanderSchedule = await (await bystanderClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        bystanderSchedule.Should().BeEmpty();

        // Past rides and cancelled matches are excluded from schedule
        await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 8m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(-1)
        });

        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/cancel", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var passengerAfterCancel = await (await passengerClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        passengerAfterCancel.Should().BeEmpty();
    }

    [Fact]
    public async Task SchedulePaged_RequiresAuthentication()
    {
        using var client = CreateClient();
        var resp = await client.GetAsync("api/v1/Transports/schedule/paged");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SchedulePaged_PaginatesFullHistoryBeyond50ItemsWithoutOverlap()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"sched-paged-{Guid.NewGuid():N}@rideshare.ee", "Peeter", "Paat");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const int totalItems = 55;
        var baseStart = DateTime.UtcNow.AddDays(1);
        for (var i = 0; i < totalItems; i++)
        {
            var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"City{i:D2}", Address = $"Addr {i}" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
                PersonCount = 1,
                Price = 5m,
                IsAd = true,
                StartAt = baseStart.AddHours(i + 1)
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        var page1Resp = await client.GetAsync("api/v1/Transports/schedule/paged?page=1&pageSize=50&includePast=true");
        page1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var page1 = await page1Resp.Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();

        var page2Resp = await client.GetAsync("api/v1/Transports/schedule/paged?page=2&pageSize=50&includePast=true");
        page2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var page2 = await page2Resp.Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();

        page1.Should().NotBeNull();
        page1!.TotalCount.Should().Be(totalItems);
        page1.TotalPages.Should().Be(2);
        page1.Items.Should().HaveCount(50);

        page2.Should().NotBeNull();
        page2!.TotalCount.Should().Be(totalItems);
        page2.TotalPages.Should().Be(2);
        page2.Items.Should().HaveCount(5);

        var allIds = page1.Items.Select(x => x.Id).Concat(page2.Items.Select(x => x.Id)).ToList();
        allIds.Should().OnlyHaveUniqueItems();
        allIds.Should().HaveCount(totalItems);
    }
}