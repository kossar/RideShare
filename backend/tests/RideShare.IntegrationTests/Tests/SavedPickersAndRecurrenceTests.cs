using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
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

public class SavedPickersAndRecurrenceTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public SavedPickersAndRecurrenceTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Recur",
            LastName = "User"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task CreateOffer_ReusesOwnedLocationAndVehicle_AndBlocksForeignIds()
    {
        using var ownerClient = CreateClient();
        using var otherClient = CreateClient();

        var ownerToken = await RegisterAsync(ownerClient, $"reuse-a-{Guid.NewGuid():N}@rideshare.ee");
        var otherToken = await RegisterAsync(otherClient, $"reuse-b-{Guid.NewGuid():N}@rideshare.ee");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var loc1 = await (await ownerClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        })).Content.ReadFromJsonAsync<LocationModel>();

        var loc2 = await (await ownerClient.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tartu",
            Address = "Raekoja 1"
        })).Content.ReadFromJsonAsync<LocationModel>();

        var veh = await (await ownerClient.PostAsJsonAsync("api/v1/Vehicles", new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Number = "123ABC"
        })).Content.ReadFromJsonAsync<VehicleModel>();

        // Owner reuses saved IDs without duplicating records
        var createResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = loc1!.Id,
            DestinationLocationId = loc2!.Id,
            VehicleId = veh!.Id,
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        created!.StartLocationId.Should().Be(loc1.Id);
        created.DestinationLocationId.Should().Be(loc2.Id);
        created.VehicleId.Should().Be(veh.Id);

        var ownerLocations = await (await ownerClient.GetAsync("api/v1/Locations"))
            .Content.ReadFromJsonAsync<PagedResult<LocationModel>>();
        ownerLocations!.TotalCount.Should().Be(2);

        var ownerVehicles = await (await ownerClient.GetAsync("api/v1/Vehicles"))
            .Content.ReadFromJsonAsync<PagedResult<VehicleModel>>();
        ownerVehicles!.TotalCount.Should().Be(1);

        // Other user cannot reference owner's location or vehicle IDs (IDOR -> 404)
        var foreignLocResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocationId = loc1.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "A 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "999ZZZ" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignLocResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var foreignVehResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "B 2" },
            VehicleId = veh.Id,
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignVehResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Other user cannot reference owner's location ID on TransportNeeds either (IDOR -> 404)
        var foreignNeedResp = await otherClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = loc1.Id,
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "A 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        foreignNeedResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateRecurringRide_CreatesLinkedScheduleAndEnforcesOccurrenceCap()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"recur-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var d1 = DateTime.UtcNow.AddDays(2);
        var d2 = DateTime.UtcNow.AddDays(9);
        var d3 = DateTime.UtcNow.AddDays(16);

        var createResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tallinn-{tag}", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tartu-{tag}", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = d1,
            RecurrenceDates = new List<DateTime> { d2, d3 },
            ScheduleName = "Weekly commute"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var primary = await createResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        primary!.ScheduleId.Should().NotBeNull();

        // All 3 occurrences appear in search & Minu plaan
        var searchRes = await (await client.GetAsync($"api/v1/TransportNeeds?originCity=Tallinn-{tag}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        searchRes!.TotalCount.Should().Be(3);

        var scheduleRes = await (await client.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        scheduleRes!.Items.Should().HaveCount(3);

        // Inline locations default to snapshots (uncluttered GET /Locations) and are shared across all 3 occurrences
        var locRes = await (await client.GetAsync("api/v1/Locations"))
            .Content.ReadFromJsonAsync<PagedResult<LocationModel>>();
        locRes!.TotalCount.Should().Be(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sharedIds = await db.TransportNeed
                .AsNoTracking()
                .Where(n => n.ScheduleId == primary.ScheduleId)
                .Select(n => new { n.StartLocationId, n.DestinationLocationId })
                .ToListAsync();
            sharedIds.Select(x => x.StartLocationId).Distinct().Should().HaveCount(1);
            sharedIds.Select(x => x.DestinationLocationId).Distinct().Should().HaveCount(1);
        }

        // Exceeding 12 total occurrences returns 400
        var tooManyResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            RecurrenceDates = Enumerable.Range(2, 12).Select(d => DateTime.UtcNow.AddDays(d)).ToList()
        });
        tooManyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RecurringNeedSeries_ExposesScheduleMetadataAndDeletesOnlyFutureOwnedOccurrences()
    {
        using var ownerClient = CreateClient();
        using var otherClient = CreateClient();
        using var anonClient = CreateClient();

        var ownerToken = await RegisterAsync(ownerClient, $"need-series-owner-{Guid.NewGuid():N}@rideshare.ee");
        var otherToken = await RegisterAsync(otherClient, $"need-series-other-{Guid.NewGuid():N}@rideshare.ee");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var d1 = DateTime.UtcNow.AddDays(2);
        var d2 = DateTime.UtcNow.AddDays(9);
        var d3 = DateTime.UtcNow.AddDays(16);

        var recurringResp = await ownerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tallinn-{tag}", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tartu-{tag}", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = d1,
            RecurrenceDates = new List<DateTime> { d2, d3 },
            ScheduleName = "Friday commute"
        });
        recurringResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var primary = await recurringResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        var scheduleId = primary!.ScheduleId!.Value;

        // Also create a standalone need so we verify non-recurring ads stay untouched and have null ScheduleId/ScheduleName
        var singleResp = await ownerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Single-{tag}", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Pärnu-{tag}", Address = "Rüütli 2" },
            PersonCount = 1,
            Price = 11m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        singleResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var singleNeed = await singleResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Other user creates their own recurring need series
        var otherResp = await otherClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Other-{tag}", Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Narva-{tag}", Address = "B 1" },
            PersonCount = 1,
            Price = 9m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3),
            RecurrenceDates = new List<DateTime> { DateTime.UtcNow.AddDays(10) },
            ScheduleName = "Other user series"
        });
        otherResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherPrimary = await otherResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Backdate the primary occurrence so the series has 1 past occurrence and 2 future occurrences
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pastEntity = await db.TransportNeed.SingleAsync(x => x.Id == primary.Id);
            pastEntity.StartAt = DateTime.UtcNow.AddDays(-2);
            await db.SaveChangesAsync();
        }

        // /mine exposes ScheduleId and ScheduleName on recurring ads and nulls on standalone ads
        var activeMine = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=active");
        activeMine!.Items.Should().HaveCount(3);
        var activeSeriesItems = activeMine.Items.Where(x => x.ScheduleId == scheduleId).ToList();
        activeSeriesItems.Should().HaveCount(2);
        activeSeriesItems.Should().OnlyContain(x => x.ScheduleName == "Friday commute");
        var standaloneItem = activeMine.Items.Single(x => x.Id == singleNeed!.Id);
        standaloneItem.ScheduleId.Should().BeNull();
        standaloneItem.ScheduleName.Should().BeNull();

        // Unauthenticated delete returns 401
        var unauthDelete = await anonClient.DeleteAsync($"api/v1/TransportNeeds/schedule/{scheduleId}");
        unauthDelete.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Other user cannot delete owner's series (IDOR -> 404)
        var otherDelete = await otherClient.DeleteAsync($"api/v1/TransportNeeds/schedule/{scheduleId}");
        otherDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Wrong resource endpoint (TransportOffers) returns 404
        var wrongTypeDelete = await ownerClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}");
        wrongTypeDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner deletes future occurrences of their series -> 204 NoContent
        var ownerDelete = await ownerClient.DeleteAsync($"api/v1/TransportNeeds/schedule/{scheduleId}");
        ownerDelete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Standalone ad remains active; future series occurrences are soft-deleted
        var activeMineAfter = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=active");
        activeMineAfter!.Items.Select(x => x.Id).Should().Equal(singleNeed!.Id);

        // Past occurrence in the series is preserved
        var pastMineAfter = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=past");
        pastMineAfter!.Items.Should().ContainSingle(x => x.Id == primary.Id && x.ScheduleId == scheduleId && x.ScheduleName == "Friday commute");

        // Public search & Minu plaan exclude the deleted future occurrences
        var publicSearch = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>($"api/v1/TransportNeeds?originCity=Tallinn-{tag}");
        publicSearch!.TotalCount.Should().Be(0);

        var scheduleItems = await ownerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule");
        scheduleItems!.Items.Should().ContainSingle(x => x.TargetAdId == singleNeed.Id);

        // Other user's series is completely unaffected
        var otherMine = await otherClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?status=active");
        otherMine!.Items.Where(x => x.ScheduleId == otherPrimary!.ScheduleId).Should().HaveCount(2);

        // Deleting again when no future occurrences remain returns 404
        var secondDelete = await ownerClient.DeleteAsync($"api/v1/TransportNeeds/schedule/{scheduleId}");
        secondDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RecurringOfferSeries_ExposesScheduleMetadataAndDeletesOnlyFutureOwnedOccurrences()
    {
        using var ownerClient = CreateClient();
        using var otherClient = CreateClient();
        using var anonClient = CreateClient();

        var ownerToken = await RegisterAsync(ownerClient, $"offer-series-owner-{Guid.NewGuid():N}@rideshare.ee");
        var otherToken = await RegisterAsync(otherClient, $"offer-series-other-{Guid.NewGuid():N}@rideshare.ee");

        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        otherClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var d1 = DateTime.UtcNow.AddDays(2);
        var d2 = DateTime.UtcNow.AddDays(9);
        var d3 = DateTime.UtcNow.AddDays(16);

        var recurringResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tartu-{tag}", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tallinn-{tag}", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "555ABC" },
            AvailableSeatCount = 3,
            Price = 16m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = d1,
            RecurrenceDates = new List<DateTime> { d2, d3 },
            ScheduleName = "Monday return"
        });
        recurringResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var primary = await recurringResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var scheduleId = primary!.ScheduleId!.Value;

        var otherResp = await otherClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Pärnu-{tag}", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = $"Tallinn-{tag}", Address = "Viru 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "777XYZ" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5),
            RecurrenceDates = new List<DateTime> { DateTime.UtcNow.AddDays(12) },
            ScheduleName = "Other offer series"
        });
        otherResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var otherPrimary = await otherResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Backdate primary occurrence so 1 is past and 2 are future
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pastEntity = await db.TransportOffer.SingleAsync(x => x.Id == primary.Id);
            pastEntity.StartAt = DateTime.UtcNow.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var activeMine = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=active");
        activeMine!.Items.Should().HaveCount(2);
        activeMine.Items.Should().OnlyContain(x => x.ScheduleId == scheduleId && x.ScheduleName == "Monday return");

        // Unauthenticated -> 401
        (await anonClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Other user -> 404 (IDOR)
        (await otherClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Wrong resource endpoint (TransportNeeds) -> 404
        (await ownerClient.DeleteAsync($"api/v1/TransportNeeds/schedule/{scheduleId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner deletes future occurrences -> 204
        (await ownerClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var activeMineAfter = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=active");
        activeMineAfter!.Items.Should().BeEmpty();

        var pastMineAfter = await ownerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=past");
        pastMineAfter!.Items.Should().ContainSingle(x => x.Id == primary.Id && x.ScheduleId == scheduleId && x.ScheduleName == "Monday return");

        // Other user's offers remain untouched
        var otherMine = await otherClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?status=active");
        otherMine!.Items.Where(x => x.ScheduleId == otherPrimary!.ScheduleId).Should().HaveCount(2);

        // Repeating delete returns 404
        (await ownerClient.DeleteAsync($"api/v1/TransportOffers/schedule/{scheduleId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}