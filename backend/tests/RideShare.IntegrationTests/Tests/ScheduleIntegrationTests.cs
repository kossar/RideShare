using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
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

    private async Task<string> RegisterAsync(HttpClient client, string email, string firstName, string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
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
            AcceptedPaymentMethods = ["Cash"],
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
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        driverSchedule!.Items.Should().HaveCount(2);
        driverSchedule.TotalCount.Should().Be(2);
        driverSchedule.HasMore.Should().BeFalse();
        driverSchedule.Items[0].Role.Should().Be("Passenger");
        driverSchedule.Items[0].Status.Should().Be("Open");
        driverSchedule.Items[0].OriginCity.Should().Be("Pärnu");

        driverSchedule.Items[1].Role.Should().Be("Driver");
        driverSchedule.Items[1].Status.Should().Be("Accepted");
        driverSchedule.Items[1].TargetAdId.Should().Be(offer.Id);
        driverSchedule.Items[1].TargetAdType.Should().Be("Offer");
        driverSchedule.Items[1].CounterpartName.Should().Be("Kati Kask");

        // Passenger's schedule: 1 accepted match as Passenger with driver's name
        var passengerSchedule = await (await passengerClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle();
        passengerSchedule.Items[0].Role.Should().Be("Passenger");
        passengerSchedule.Items[0].Status.Should().Be("Accepted");
        passengerSchedule.Items[0].CounterpartName.Should().Be("Jaan Tamm");

        // Bystander sees empty schedule
        var bystanderSchedule = await (await bystanderClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        bystanderSchedule!.Items.Should().BeEmpty();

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
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerAfterCancel!.Items.Should().BeEmpty();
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

    [Fact]
    public async Task Schedule_IncludePast_DoesNotHidePastRidesWhenUpcomingItemsFillPages()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"sched-hist-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"sched-hist-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        // Create 2 past accepted matches
        var pastMatchIds = new List<Guid>(2);
        for (var i = 0; i < 2; i++)
        {
            var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"PastCity{i}", Address = "Addr 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
                PersonCount = 1,
                Price = 10m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddHours(2 + i)
            })).Content.ReadFromJsonAsync<TransportNeedModel>();

            var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
                AvailableSeatCount = 2,
                Price = 10m
            })).Content.ReadFromJsonAsync<TransportMatchModel>();

            (await passengerClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var entity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
                // Beyond the 6h ride-completion grace period so the accepted ride is no longer active.
                entity.StartAt = DateTime.UtcNow.AddHours(-(i + 7));
                await db.SaveChangesAsync();
            }
            pastMatchIds.Add(match.Id);
        }

        // Create 3 upcoming open listings so upcoming.Count == pageSize (3), filling page 1 completely
        for (var i = 0; i < 3; i++)
        {
            var resp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"UpCity{i}", Address = "Addr 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
                PersonCount = 1,
                Price = 12m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(i + 1)
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // includePast=false sees only the 3 upcoming rides
        var upcomingOnly = await (await passengerClient.GetAsync("api/v1/Transports/schedule?page=1&pageSize=3&includePast=false"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        upcomingOnly!.TotalCount.Should().Be(3);
        upcomingOnly.HasMore.Should().BeFalse();
        upcomingOnly.Items.Should().HaveCount(3);

        // includePast=true with pageSize=3: page 1 is full of upcoming items, page 2 still returns both past rides
        var page1 = await (await passengerClient.GetAsync("api/v1/Transports/schedule?page=1&pageSize=3&includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        page1!.Page.Should().Be(1);
        page1.PageSize.Should().Be(3);
        page1.TotalCount.Should().Be(5);
        page1.TotalPages.Should().Be(2);
        page1.HasMore.Should().BeTrue();
        page1.Items.Should().HaveCount(3);
        page1.Items.Should().OnlyContain(i => i.OriginCity.StartsWith("UpCity", StringComparison.Ordinal));

        var page2 = await (await passengerClient.GetAsync("api/v1/Transports/schedule?page=2&pageSize=3&includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        page2!.Page.Should().Be(2);
        page2.TotalCount.Should().Be(5);
        page2.HasMore.Should().BeFalse();
        page2.Items.Should().HaveCount(2);
        page2.Items.Select(i => i.Id).Should().BeEquivalentTo(pastMatchIds);
        page2.Items.Should().OnlyContain(i => i.CanReview);
    }

    [Fact]
    public async Task Schedule_SupportsTimeframeStatusAndNeedsReviewFilters_WithCancelledDeniedAndCancellationReason()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"sched-flt-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, $"sched-flt-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        // 1. Upcoming accepted ride
        var upcomingOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var upcomingMatch = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{upcomingOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{upcomingMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Cancelled match with reason
        var cancelledOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var cancelledMatch = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{cancelledOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{cancelledMatch!.Id}/cancel",
            new CancelTransportRequest { Reason = "Plaanid muutusid" })).StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Denied match
        var deniedOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Kesk 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Kesk 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333CCC" },
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        var deniedMatch = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{deniedOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{deniedMatch!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Two past completed rides: one reviewed by passenger, one unreviewed
        var pastNeed1 = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Turu 1" },
            PersonCount = 1,
            Price = 11m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var pastMatchReviewed = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed1!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "444DDD" },
            AvailableSeatCount = 2,
            Price = 11m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passengerClient.PostAsync($"api/v1/Transports/{pastMatchReviewed!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var pastNeed2 = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Haapsalu", Address = "Posti 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Estonia 1" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(5)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var pastMatchUnreviewed = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{pastNeed2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "555EEE" },
            AvailableSeatCount = 2,
            Price = 14m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passengerClient.PostAsync($"api/v1/Transports/{pastMatchUnreviewed!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var n1 = await db.TransportNeed.SingleAsync(n => n.Id == pastNeed1.Id);
            var n2 = await db.TransportNeed.SingleAsync(n => n.Id == pastNeed2.Id);
            n1.StartAt = DateTime.UtcNow.AddHours(-5);
            n2.StartAt = DateTime.UtcNow.AddHours(-3);
            await db.SaveChangesAsync();
        }

        (await passengerClient.PostAsync($"api/v1/Transports/{pastMatchReviewed.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passengerClient.PostAsync($"api/v1/Transports/{pastMatchUnreviewed.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new
        {
            transportId = pastMatchReviewed.Id,
            rating = 5,
            comment = "Great trip!"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // timeframe=upcoming excludes past, cancelled, denied
        var upcoming = await (await passengerClient.GetAsync("api/v1/Transports/schedule?timeframe=upcoming"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        upcoming!.Items.Should().ContainSingle(i => i.Id == upcomingMatch.Id);

        // timeframe=past returns only past matches
        var past = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=past"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        past!.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { pastMatchReviewed.Id, pastMatchUnreviewed.Id });

        // status=Cancelled returns cancelled match with cancellationReason
        var cancelledOnly = await (await passengerClient.GetAsync("api/v1/Transports/schedule?status=Cancelled"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        cancelledOnly!.Items.Should().ContainSingle();
        cancelledOnly.Items[0].Id.Should().Be(cancelledMatch.Id);
        cancelledOnly.Items[0].Status.Should().Be("Cancelled");
        cancelledOnly.Items[0].CancellationReason.Should().Be("Plaanid muutusid");
        cancelledOnly.Items[0].Price.Should().Be(12m);
        cancelledOnly.Items[0].SeatCount.Should().Be(1);

        // status=Denied returns denied match with null cancellationReason
        var deniedOnly = await (await passengerClient.GetAsync("api/v1/Transports/schedule?status=Denied"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        deniedOnly!.Items.Should().ContainSingle();
        deniedOnly.Items[0].Id.Should().Be(deniedMatch.Id);
        deniedOnly.Items[0].Status.Should().Be("Denied");
        deniedOnly.Items[0].CancellationReason.Should().BeNull();

        // status=CancelledOrDenied on /schedule/paged returns both
        var cancelledOrDenied = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=all&status=CancelledOrDenied"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        cancelledOrDenied!.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { cancelledMatch.Id, deniedMatch.Id });

        // needsReview=true returns only the unreviewed past ride
        var needsReview = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?timeframe=past&needsReview=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        needsReview!.Items.Should().ContainSingle();
        needsReview.Items[0].Id.Should().Be(pastMatchUnreviewed.Id);
        needsReview.Items[0].CanReview.Should().BeTrue();
        needsReview.Items[0].HasReviewed.Should().BeFalse();

        // Invalid timeframe or status -> 400 ValidationProblemDetails
        (await passengerClient.GetAsync("api/v1/Transports/schedule?timeframe=invalid")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passengerClient.GetAsync("api/v1/Transports/schedule/paged?status=InvalidStatus")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passengerClient.GetAsync("api/v1/Transports/schedule?role=InvalidRole")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Schedule_RoleFilter_AndRideDayDtoFields_EnforceStrictPiiGating()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var declinedClient = CreateClient();

        var driverEmail = $"sched-pii-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"sched-pii-pas-{Guid.NewGuid():N}@rideshare.ee";
        var declinedEmail = $"sched-pii-dec-{Guid.NewGuid():N}@rideshare.ee";

        foreach (var (client, email, phone, first, last) in new[]
        {
            (driverClient, driverEmail, "+372 5111 0001", "Jaan", "Tamm"),
            (passengerClient, passengerEmail, "+372 5222 0002", "Kati", "Kask"),
            (declinedClient, declinedEmail, "+372 5333 0003", "Mati", "Mets")
        })
        {
            var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
            {
                Email = email,
                Password = "Password1!",
                PasswordConfirmation = "Password1!",
                FirstName = first,
                LastName = last,
                PhoneNumber = phone
            });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            await _factory.ConfirmUserEmailAsync(email);
            var token = (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        // Driver posts an offer and also posts an open need (so driver has both Driver and Passenger roles)
        var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 10" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "888XYZ" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var driverNeed = await (await driverClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Estonia 3" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        // Open offer in schedule hides Vehicle & CounterpartPhoneNumber, exposes own DestinationAddress, CanDecide=false
        var driverOpenSchedule = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?role=Driver");
        driverOpenSchedule!.Items.Should().ContainSingle(i => i.TargetAdId == offer!.Id && i.Status == "Open");
        var openOfferItem = driverOpenSchedule.Items.Single(i => i.TargetAdId == offer!.Id);
        openOfferItem.DestinationAddress.Should().Be("Raekoja 5");
        openOfferItem.Vehicle.Should().BeNull();
        openOfferItem.CounterpartPhoneNumber.Should().BeNull();
        openOfferItem.CanDecide.Should().BeFalse();

        // role=Passenger returns only driver's open need
        var driverPassengerRole = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?role=Passenger");
        driverPassengerRole!.Items.Should().ContainSingle(i => i.TargetAdId == driverNeed!.Id && i.Role == "Passenger");

        // Passenger & Declined passenger submit requests on offer (Status = Submitted)
        var acceptedMatch = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var declinedMatch = await (await declinedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // While Submitted:
        // - Driver sees CanDecide = true, PII (phone/vehicle) still hidden
        // - Passenger sees CanDecide = false, OriginAddress/DestinationAddress/phone/vehicle all hidden
        var driverSubmitted = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?role=Driver&status=Submitted");
        driverSubmitted!.Items.Should().HaveCount(2);
        driverSubmitted.Items.Should().AllSatisfy(i =>
        {
            i.CanDecide.Should().BeTrue();
            i.CounterpartPhoneNumber.Should().BeNull();
            i.Vehicle.Should().BeNull();
        });

        var passengerSubmitted = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?role=Passenger");
        var pasSubItem = passengerSubmitted!.Items.Single(i => i.Id == acceptedMatch!.Id);
        pasSubItem.CanDecide.Should().BeFalse();
        pasSubItem.OriginAddress.Should().BeEmpty();
        pasSubItem.DestinationAddress.Should().BeEmpty();
        pasSubItem.CounterpartPhoneNumber.Should().BeNull();
        pasSubItem.Vehicle.Should().BeNull();

        // Decline one request -> PII remains hidden
        (await driverClient.PostAsync($"api/v1/Transports/{declinedMatch!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var declinedSchedule = await declinedClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?status=Denied");
        var decItem = declinedSchedule!.Items.Single(i => i.Id == declinedMatch.Id);
        decItem.OriginAddress.Should().BeEmpty();
        decItem.DestinationAddress.Should().BeEmpty();
        decItem.CounterpartPhoneNumber.Should().BeNull();
        decItem.Vehicle.Should().BeNull();
        decItem.CanDecide.Should().BeFalse();

        // Accept the other request -> DestinationAddress, CounterpartPhoneNumber, and Vehicle unlock for both
        (await driverClient.PostAsync($"api/v1/Transports/{acceptedMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var passengerAccepted = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?role=Passenger");
        var pasAccItem = passengerAccepted!.Items.Single(i => i.Id == acceptedMatch.Id);
        pasAccItem.CanDecide.Should().BeFalse();
        pasAccItem.OriginAddress.Should().Be("Viru 10");
        pasAccItem.DestinationAddress.Should().Be("Raekoja 5");
        pasAccItem.CounterpartPhoneNumber.Should().Be("+372 5111 0001");
        pasAccItem.Vehicle.Should().NotBeNull();
        pasAccItem.Vehicle!.Make.Should().Be("Skoda");
        pasAccItem.Vehicle.Model.Should().Be("Octavia");
        pasAccItem.Vehicle.Number.Should().Be("888XYZ");

        var driverAccepted = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?role=Driver&status=Accepted");
        var drvAccItem = driverAccepted!.Items.Single(i => i.Id == acceptedMatch.Id);
        drvAccItem.CounterpartPhoneNumber.Should().Be("+372 5222 0002");
        drvAccItem.Vehicle.Should().NotBeNull();
        drvAccItem.Vehicle!.Number.Should().Be("888XYZ");

        // Verify for-offer match ordering pins Submitted? Accepted? Denied? Let's test pinning on a fresh offer with 1 Denied, 1 Accepted, 1 Submitted
        var pinOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "888XYZ" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var mDenied = await (await declinedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{pinOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{mDenied!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var mAccepted = await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{pinOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{mAccepted!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Third user submits request (created last, or even if accepted was created later)
        using var thirdClient = CreateClient();
        var thirdToken = await RegisterAsync(thirdClient, $"sched-pin-3-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        thirdClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", thirdToken);
        var mSubmitted = await (await thirdClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{pinOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>();

        var ownerMatches = await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{pinOffer.Id}");
        ownerMatches!.Items.Select(m => m.Id).Should().ContainInOrder(mSubmitted!.Id, mAccepted!.Id, mDenied.Id);
    }

    [Fact]
    public async Task Schedule_NeedsActionFilterAndCountEndpoint_ExcludeOutgoingSubmittedAndRespectRoleFilter()
    {
        using var userAClient = CreateClient();
        using var userBClient = CreateClient();

        var tokenA = await RegisterAsync(userAClient, $"na-a-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        var tokenB = await RegisterAsync(userBClient, $"na-b-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        userAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        userBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        // User A owns an offer (Driver role when deciding incoming request)
        var offerA = (await (await userAClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // User B owns an offer (User A submits an outgoing request on it -> CanDecide=false for User A)
        var offerB = (await (await userBClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // User A owns a need (Passenger role when deciding incoming offer)
        var needA = (await (await userAClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Kesk 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Turu 1" },
            PersonCount = 1,
            Price = 18m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        })).Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var incomingDriverDecision = (await (await userBClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerA.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var outgoingRequestByA = (await (await userAClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerB.Id}",
            new RequestForOfferRequest { PersonCount = 1 })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var incomingPassengerDecision = (await (await userBClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needA.Id}",
            new OfferForNeedRequest
            {
                AvailableSeatCount = 2,
                Price = 18m,
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222BBB" }
            })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // status=Submitted includes all 3 for User A, whereas needsAction=true excludes outgoingRequestByA
        var allSubmitted = await userAClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&status=Submitted");
        allSubmitted!.TotalCount.Should().Be(3);
        allSubmitted.Items.Select(i => i.Id).Should().Contain(outgoingRequestByA.Id);

        var needsActionAll = await userAClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&needsAction=true");
        needsActionAll!.TotalCount.Should().Be(2);
        needsActionAll.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { incomingDriverDecision.Id, incomingPassengerDecision.Id });
        needsActionAll.Items.Should().OnlyContain(i => i.CanDecide);

        // Role filter works on both needsAction=true and /schedule/needs-action-count
        var needsActionDriver = await userAClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule?timeframe=upcoming&needsAction=true&role=Driver");
        needsActionDriver!.TotalCount.Should().Be(1);
        needsActionDriver.Items.Should().ContainSingle(i => i.Id == incomingDriverDecision.Id);

        var countAll = await userAClient.GetFromJsonAsync<ScheduleNeedsActionCountModel>(
            "api/v1/Transports/schedule/needs-action-count");
        countAll!.Count.Should().Be(2);

        var countDriver = await userAClient.GetFromJsonAsync<ScheduleNeedsActionCountModel>(
            "api/v1/Transports/schedule/needs-action-count?role=Driver");
        countDriver!.Count.Should().Be(1);

        var countPassenger = await userAClient.GetFromJsonAsync<ScheduleNeedsActionCountModel>(
            "api/v1/Transports/schedule/needs-action-count?role=Passenger");
        countPassenger!.Count.Should().Be(1);

        // Invalid role on needs-action-count -> 400 ValidationProblemDetails; unauthenticated -> 401
        (await userAClient.GetAsync("api/v1/Transports/schedule/needs-action-count?role=Invalid"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var anonClient = CreateClient();
        (await anonClient.GetAsync("api/v1/Transports/schedule/needs-action-count"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<Guid> CreateAcceptedRideAsync(
        HttpClient passengerClient,
        HttpClient driverClient,
        string originCity,
        TimeSpan startOffsetFromNow)
    {
        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Pickup 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passengerClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
        entity.StartAt = DateTime.UtcNow.Add(startOffsetFromNow);
        await db.SaveChangesAsync();

        return match.Id;
    }

    [Fact]
    public async Task Schedule_ActiveAcceptedRideWithinGracePeriod_StaysInUpcomingWithoutDuplicatingInPastOrNeedsReview()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"sched-active-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"sched-active-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        // Departed 2h ago: still within the 6h auto-completion grace period -> active / in progress.
        var activeRideId = await CreateAcceptedRideAsync(passengerClient, driverClient, "ActiveCity", TimeSpan.FromHours(-2));
        // Departed 7h ago: past the grace period -> belongs to Past (may already be auto-completed).
        var overdueRideId = await CreateAcceptedRideAsync(passengerClient, driverClient, "OverdueCity", TimeSpan.FromHours(-7));
        // Departs tomorrow.
        var futureRideId = await CreateAcceptedRideAsync(passengerClient, driverClient, "FutureCity", TimeSpan.FromDays(1));

        // Upcoming (timeframe=upcoming and legacy includePast=false) keeps the active ride first, then the future ride.
        foreach (var url in new[]
                 {
                     "api/v1/Transports/schedule/paged?timeframe=upcoming",
                     "api/v1/Transports/schedule/paged?includePast=false",
                     "api/v1/Transports/schedule?includePast=false"
                 })
        {
            var upcoming = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(url);
            upcoming!.TotalCount.Should().Be(2, url);
            upcoming.Items.Select(i => i.Id).Should().Equal([activeRideId, futureRideId], url);
            var active = upcoming.Items[0];
            active.Status.Should().Be("Accepted");
            active.CanComplete.Should().BeTrue();
            active.CanReportNoShow.Should().BeTrue();
            active.Vehicle.Should().NotBeNull();
            active.OriginAddress.Should().Be("Pickup 1");
        }

        // Driver sees the active ride in Upcoming as well.
        var driverUpcoming = await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        driverUpcoming!.Items.Select(i => i.Id).Should().Equal([activeRideId, futureRideId]);

        // Past contains only the overdue ride, never the active one.
        var past = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=past");
        past!.TotalCount.Should().Be(1);
        past.Items.Select(i => i.Id).Should().Equal([overdueRideId]);

        // Needs-review excludes the still-active ride.
        var needsReview = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=past&needsReview=true");
        needsReview!.Items.Select(i => i.Id).Should().NotContain(activeRideId);

        // Status-filtered views follow the same active-ride boundary.
        var upcomingAccepted = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&status=Accepted");
        upcomingAccepted!.Items.Select(i => i.Id).Should().Equal([activeRideId, futureRideId]);
        var pastAccepted = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=past&status=Accepted");
        pastAccepted!.Items.Select(i => i.Id).Should().NotContain(activeRideId);

        // Role filters respect the active window too.
        var passengerRole = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&role=Passenger");
        passengerRole!.Items.Select(i => i.Id).Should().Equal([activeRideId, futureRideId]);
        var driverRole = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&role=Driver");
        driverRole!.TotalCount.Should().Be(0);

        // Full history paginates one row per page with zero duplicates.
        var allIds = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var slice = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
                $"api/v1/Transports/schedule/paged?timeframe=all&page={page}&pageSize=1");
            slice!.TotalCount.Should().Be(3);
            slice.Items.Should().ContainSingle();
            allIds.Add(slice.Items[0].Id);
        }
        allIds.Should().OnlyHaveUniqueItems();
        allIds.Should().BeEquivalentTo([activeRideId, futureRideId, overdueRideId]);

        // Once confirmed complete, the ride moves from Upcoming to Past.
        (await passengerClient.PostAsync($"api/v1/Transports/{activeRideId}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var upcomingAfterComplete = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        upcomingAfterComplete!.Items.Select(i => i.Id).Should().Equal([futureRideId]);
        var pastAfterComplete = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=past");
        pastAfterComplete!.Items.Select(i => i.Id).Should().BeEquivalentTo([activeRideId, overdueRideId]);
    }

    [Fact]
    public async Task Schedule_SubmittedMatchPastDeparture_IsNotKeptInUpcoming()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"sched-sub-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var driverToken = await RegisterAsync(driverClient, $"sched-sub-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Turu 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();
        var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
        }

        var upcoming = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming");
        upcoming!.Items.Select(i => i.Id).Should().NotContain(match!.Id);
        var upcomingSubmitted = await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=upcoming&status=Submitted");
        upcomingSubmitted!.Items.Select(i => i.Id).Should().NotContain(match.Id);
    }
}