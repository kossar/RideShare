using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PaginationIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public PaginationIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Locations_Get_RespectsPageAndPageSize_AndClampsMaxPageSize()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // Seeded user has 5 active locations: request page 1 with pageSize 2
        var page1Resp = await client.GetAsync("api/v1/Locations?page=1&pageSize=2");
        page1Resp.EnsureSuccessStatusCode();
        var page1 = await page1Resp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();

        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page1.PageSize);
        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);

        // Requesting pageSize=500 must clamp to 100
        var clampedResp = await client.GetAsync("api/v1/Locations?page=-1&pageSize=500");
        clampedResp.EnsureSuccessStatusCode();
        var clamped = await clampedResp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();

        Assert.Equal(1, clamped.Page);
        Assert.Equal(PaginationParams.MaxPageSize, clamped.PageSize);
        Assert.Equal(5, clamped.Items.Count);
    }

    [Fact]
    public async Task Transports_Latest_ClampsInvalidAndOversizedCount()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var respNegative = await client.GetAsync("api/v1/Transports/Latest?count=-5");
        respNegative.EnsureSuccessStatusCode();
        var negativeItems = await respNegative.GetResultAsync<List<TransportAdListModel>>();
        Assert.NotNull(negativeItems);

        var respLarge = await client.GetAsync("api/v1/Transports/Latest?count=5000");
        respLarge.EnsureSuccessStatusCode();
        var largeItems = await respLarge.GetResultAsync<List<TransportAdListModel>>();
        Assert.NotNull(largeItems);
        Assert.True(largeItems.Count <= PaginationParams.MaxLatestCount);
    }

    [Theory]
    [InlineData(2147483647, 100)]
    [InlineData(21474838, 100)]
    [InlineData(2147483647, 20)]
    public async Task Locations_Get_WithOverflowPage_ReturnsEmptyPagedResult(int page, int pageSize)
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var (expectedPage, expectedPageSize) = PaginationParams.Normalize(page, pageSize);
        var resp = await client.GetAsync($"api/v1/Locations?page={page}&pageSize={pageSize}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var result = await resp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();
        Assert.Empty(result.Items);
        Assert.Equal(5, result.TotalCount);
        Assert.Equal(expectedPage, result.Page);
        Assert.Equal(expectedPageSize, result.PageSize);
    }

    [Fact]
    public async Task PublicAndAuthenticatedListEndpoints_WithMaxIntPage_Return200EmptyPagedResult()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var authClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await authClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // Seed public Need & Offer (with coordinates so corridor search also executes)
        var startAt = DateTime.UtcNow.AddDays(3);
        var needResp = await authClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = startAt,
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 1",
                Latitude = 58.378,
                Longitude = 26.729
            }
        });
        Assert.Equal(HttpStatusCode.Created, needResp.StatusCode);
        var createdNeed = await needResp.GetResultAsync<TransportNeedModel>();

        var offerResp = await authClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = startAt.AddHours(2),
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "123ABC"
            },
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 2",
                Latitude = 59.437,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Raekoja 2",
                Latitude = 58.378,
                Longitude = 26.729
            }
        });
        Assert.Equal(HttpStatusCode.Created, offerResp.StatusCode);

        const string overflowQuery = "page=2147483647&pageSize=100";
        var expectedPage = PaginationParams.GetMaxPage(100);

        // Public endpoints (anonymous)
        var publicNeedsResp = await anonClient.GetAsync($"api/v1/TransportNeeds?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, publicNeedsResp.StatusCode);
        var publicNeeds = await publicNeedsResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(publicNeeds.Items);
        Assert.Equal(1, publicNeeds.TotalCount);
        Assert.Equal(expectedPage, publicNeeds.Page);

        var corridorNeedsResp = await anonClient.GetAsync(
            $"api/v1/TransportNeeds?originLat=59.437&originLng=24.7536&destLat=58.378&destLng=26.729&{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, corridorNeedsResp.StatusCode);
        var corridorNeeds = await corridorNeedsResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(corridorNeeds.Items);
        Assert.Equal(1, corridorNeeds.TotalCount);
        Assert.Equal(expectedPage, corridorNeeds.Page);

        var publicOffersResp = await anonClient.GetAsync($"api/v1/TransportOffers?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, publicOffersResp.StatusCode);
        var publicOffers = await publicOffersResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(publicOffers.Items);
        Assert.Equal(1, publicOffers.TotalCount);
        Assert.Equal(expectedPage, publicOffers.Page);

        var corridorOffersResp = await anonClient.GetAsync(
            $"api/v1/TransportOffers?originLat=59.437&originLng=24.7536&destLat=58.378&destLng=26.729&{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, corridorOffersResp.StatusCode);
        var corridorOffers = await corridorOffersResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(corridorOffers.Items);
        Assert.Equal(1, corridorOffers.TotalCount);
        Assert.Equal(expectedPage, corridorOffers.Page);

        // Authenticated endpoints
        var profileResp = await authClient.GetAsync($"api/v1/Users/{createdNeed.UserId}/public-profile?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profile = await profileResp.GetResultAsync<PublicUserProfileModel>();
        Assert.Empty(profile.RecentReviews.Items);
        Assert.Equal(expectedPage, profile.RecentReviews.Page);

        var vehiclesResp = await authClient.GetAsync($"api/v1/Vehicles?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, vehiclesResp.StatusCode);
        var vehicles = await vehiclesResp.GetResultAsync<PagedResult<VehicleModel>>();
        Assert.Empty(vehicles.Items);
        Assert.True(vehicles.TotalCount >= 1);
        Assert.Equal(expectedPage, vehicles.Page);

        var sessionsResp = await authClient.GetAsync($"api/v1/Account/Sessions?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, sessionsResp.StatusCode);
        var sessions = await sessionsResp.GetResultAsync<PagedResult<SessionModel>>();
        Assert.Empty(sessions.Items);
        Assert.True(sessions.TotalCount >= 1);
        Assert.Equal(expectedPage, sessions.Page);

        var blocksResp = await authClient.GetAsync($"api/v1/Account/Blocks?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, blocksResp.StatusCode);
        var blocks = await blocksResp.GetResultAsync<PagedResult<BlockedUserModel>>();
        Assert.Empty(blocks.Items);
        Assert.Equal(expectedPage, blocks.Page);

        var alertsResp = await authClient.GetAsync($"api/v1/Alerts?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, alertsResp.StatusCode);
        var alerts = await alertsResp.GetResultAsync<PagedResult<SavedAlertModel>>();
        Assert.Empty(alerts.Items);
        Assert.Equal(expectedPage, alerts.Page);

        var devicesResp = await authClient.GetAsync($"api/v1/Devices?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, devicesResp.StatusCode);
        var devices = await devicesResp.GetResultAsync<PagedResult<UserDeviceModel>>();
        Assert.Empty(devices.Items);
        Assert.Equal(expectedPage, devices.Page);

        var myNeedsResp = await authClient.GetAsync($"api/v1/TransportNeeds/mine?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, myNeedsResp.StatusCode);
        var myNeeds = await myNeedsResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(myNeeds.Items);
        Assert.Equal(1, myNeeds.TotalCount);
        Assert.Equal(expectedPage, myNeeds.Page);

        var myOffersResp = await authClient.GetAsync($"api/v1/TransportOffers/mine?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, myOffersResp.StatusCode);
        var myOffers = await myOffersResp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.Empty(myOffers.Items);
        Assert.Equal(1, myOffers.TotalCount);
        Assert.Equal(expectedPage, myOffers.Page);

        var scheduleResp = await authClient.GetAsync($"api/v1/Transports/schedule/paged?{overflowQuery}&includePast=true");
        Assert.Equal(HttpStatusCode.OK, scheduleResp.StatusCode);
        var schedule = await scheduleResp.GetResultAsync<PagedResult<ScheduleItemModel>>();
        Assert.Empty(schedule.Items);
        Assert.Equal(2, schedule.TotalCount);
        Assert.Equal(expectedPage, schedule.Page);

        var scheduleDirectResp = await authClient.GetAsync($"api/v1/Transports/schedule?{overflowQuery}&includePast=true");
        Assert.Equal(HttpStatusCode.OK, scheduleDirectResp.StatusCode);
        var scheduleDirect = await scheduleDirectResp.GetResultAsync<PagedResult<ScheduleItemModel>>();
        Assert.Empty(scheduleDirect.Items);
        Assert.Equal(2, scheduleDirect.TotalCount);
        Assert.Equal(expectedPage, scheduleDirect.Page);
        Assert.False(scheduleDirect.HasMore);

        var notificationsResp = await authClient.GetAsync($"api/v1/Notifications?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, notificationsResp.StatusCode);
        var notifications = await notificationsResp.GetResultAsync<NotificationsResponse>();
        Assert.Empty(notifications.Items);
        Assert.Equal(expectedPage, notifications.Page);
        Assert.False(notifications.HasMore);

        var reviewsResp = await anonClient.GetAsync($"api/v1/Reviews/user/{createdNeed.UserId}?{overflowQuery}");
        Assert.Equal(HttpStatusCode.OK, reviewsResp.StatusCode);
        var reviews = await reviewsResp.GetResultAsync<UserRatingSummaryModel>();
        Assert.Empty(reviews.RecentReviews);
        Assert.Equal(expectedPage, reviews.Page);
        Assert.False(reviews.HasMore);
    }
}