using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Identity;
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
            AcceptedPaymentMethods = ["Cash"],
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

    [Fact]
    public async Task MatchLists_AndAdminLists_PaginateCorrectly_FilterByStatus_AndHandleOverflowAndInvalidStatus()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        async Task<HttpClient> RegisterClientAsync(string prefix)
        {
            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee";
            var reg = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
            {
                Email = email,
                Password = "Password1!",
                PasswordConfirmation = "Password1!",
                FirstName = prefix,
                LastName = "Tester"
            });
            reg.EnsureSuccessStatusCode();
            await factory.ConfirmUserEmailAsync(email);
            var jwt = await reg.GetResultAsync<JwtResponse>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
            return client;
        }

        using var ownerClient = await RegisterClientAsync("owner");
        using var p1 = await RegisterClientAsync("pas1");
        using var p2 = await RegisterClientAsync("pas2");
        using var p3 = await RegisterClientAsync("pas3");
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var adminEmail = $"admin-{Guid.NewGuid():N}@rideshare.ee";
        var adminReg = await adminClient.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = adminEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Admin",
            LastName = "User"
        });
        adminReg.EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            await userManager.AddToRoleAsync(adminUser!, "Admin");
        }
        var adminLogin = await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = adminEmail,
            Password = "Password1!"
        });
        adminLogin.EnsureSuccessStatusCode();
        var adminJwt = await adminLogin.GetResultAsync<JwtResponse>();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt.Token);

        var startAt = DateTime.UtcNow.AddDays(4);
        var needResp = await ownerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = startAt,
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" }
        });
        needResp.EnsureSuccessStatusCode();
        var need = await needResp.GetResultAsync<TransportNeedModel>();

        var offerResp = await ownerClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 5,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(3),
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111AAA" },
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" }
        });
        offerResp.EnsureSuccessStatusCode();
        var offer = await offerResp.GetResultAsync<TransportOfferModel>();

        // Create 3 offers on the need and 3 requests on the offer, then accept 1 of each
        Guid acceptedNeedMatchId = Guid.Empty;
        Guid acceptedOfferMatchId = Guid.Empty;
        foreach (var (client, idx) in new[] { (p1, 1), (p2, 2), (p3, 3) })
        {
            var needOfferResp = await client.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
            {
                AvailableSeatCount = 2,
                Price = 10m,
                Vehicle = new CreateUpdateVehicleModel { Make = "Make", Model = "Model", Number = $"20{idx}BBB" }
            });
            Assert.Equal(HttpStatusCode.Created, needOfferResp.StatusCode);
            var needMatch = await needOfferResp.GetResultAsync<TransportMatchModel>();
            if (idx == 1)
            {
                acceptedNeedMatchId = needMatch.Id;
            }

            var offerReqResp = await client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
            {
                PersonCount = 1,
                Price = 10m
            });
            Assert.Equal(HttpStatusCode.Created, offerReqResp.StatusCode);
            var offerMatch = await offerReqResp.GetResultAsync<TransportMatchModel>();
            if (idx == 1)
            {
                acceptedOfferMatchId = offerMatch.Id;
            }

            // Create 3 reports for admin report pagination
            var repResp = await client.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
            {
                TargetAdId = need.Id,
                TargetAdType = "Need",
                Category = "SpamScam",
                Reason = $"Spam report #{idx}"
            });
            Assert.Equal(HttpStatusCode.Created, repResp.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"api/v1/Transports/{acceptedNeedMatchId}/accept", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PostAsync($"api/v1/Transports/{acceptedOfferMatchId}/accept", null)).StatusCode);

        // for-need pagination & status filter
        var needPage1 = await (await ownerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}?page=1&pageSize=2")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Equal(1, needPage1.Page);
        Assert.Equal(2, needPage1.PageSize);
        Assert.Equal(3, needPage1.TotalCount);
        Assert.Equal(2, needPage1.TotalPages);
        Assert.True(needPage1.HasMore);
        Assert.Equal(2, needPage1.Items.Count);

        var needPage2 = await (await ownerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}?page=2&pageSize=2")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Equal(2, needPage2.Page);
        Assert.False(needPage2.HasMore);
        Assert.Single(needPage2.Items);
        Assert.DoesNotContain(needPage2.Items[0].Id, needPage1.Items.Select(x => x.Id));

        var needAcceptedOnly = await (await ownerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}?status=Accepted")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Equal(1, needAcceptedOnly.TotalCount);
        Assert.Equal(acceptedNeedMatchId, Assert.Single(needAcceptedOnly.Items).Id);

        // for-offer pagination & status filter
        var offerPage1 = await (await ownerClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}?page=1&pageSize=2")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Equal(3, offerPage1.TotalCount);
        Assert.True(offerPage1.HasMore);
        Assert.Equal(2, offerPage1.Items.Count);

        var offerAcceptedOnly = await (await ownerClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}?status=Accepted")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Equal(1, offerAcceptedOnly.TotalCount);
        Assert.Equal(acceptedOfferMatchId, Assert.Single(offerAcceptedOnly.Items).Id);

        // Invalid status returns 400 ValidationProblemDetails
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}?status=Bogus")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}?status=10")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.GetAsync("api/v1/Admin/reports?status=Bogus")).StatusCode);

        // Admin/reports pagination
        var reportsPage1 = await (await adminClient.GetAsync("api/v1/Admin/reports?status=Open&page=1&pageSize=2")).GetResultAsync<PagedResult<ReportModel>>();
        Assert.Equal(1, reportsPage1.Page);
        Assert.Equal(2, reportsPage1.PageSize);
        Assert.Equal(3, reportsPage1.TotalCount);
        Assert.True(reportsPage1.HasMore);
        Assert.Equal(2, reportsPage1.Items.Count);

        var reportsPage2 = await (await adminClient.GetAsync("api/v1/Admin/reports?status=Open&page=2&pageSize=2")).GetResultAsync<PagedResult<ReportModel>>();
        Assert.False(reportsPage2.HasMore);
        Assert.Single(reportsPage2.Items);

        // Admin/users pagination & clamping & overflow
        var usersPage1 = await (await adminClient.GetAsync("api/v1/Admin/users?page=1&pageSize=2")).GetResultAsync<PagedResult<AdminUserModel>>();
        Assert.Equal(1, usersPage1.Page);
        Assert.Equal(2, usersPage1.PageSize);
        Assert.True(usersPage1.TotalCount >= 5);
        Assert.True(usersPage1.HasMore);
        Assert.Equal(2, usersPage1.Items.Count);

        var usersClamped = await (await adminClient.GetAsync("api/v1/Admin/users?page=-1&pageSize=500")).GetResultAsync<PagedResult<AdminUserModel>>();
        Assert.Equal(1, usersClamped.Page);
        Assert.Equal(PaginationParams.MaxPageSize, usersClamped.PageSize);

        const string overflowQuery = "page=2147483647&pageSize=100";
        var expectedOverflowPage = PaginationParams.GetMaxPage(100);

        var needOverflow = await (await ownerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}?{overflowQuery}")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Empty(needOverflow.Items);
        Assert.Equal(3, needOverflow.TotalCount);
        Assert.Equal(expectedOverflowPage, needOverflow.Page);

        var offerOverflow = await (await ownerClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}?{overflowQuery}")).GetResultAsync<PagedResult<TransportMatchModel>>();
        Assert.Empty(offerOverflow.Items);
        Assert.Equal(3, offerOverflow.TotalCount);
        Assert.Equal(expectedOverflowPage, offerOverflow.Page);

        var reportsOverflow = await (await adminClient.GetAsync($"api/v1/Admin/reports?{overflowQuery}")).GetResultAsync<PagedResult<ReportModel>>();
        Assert.Empty(reportsOverflow.Items);
        Assert.Equal(3, reportsOverflow.TotalCount);
        Assert.Equal(expectedOverflowPage, reportsOverflow.Page);

        var usersOverflow = await (await adminClient.GetAsync($"api/v1/Admin/users?{overflowQuery}")).GetResultAsync<PagedResult<AdminUserModel>>();
        Assert.Empty(usersOverflow.Items);
        Assert.True(usersOverflow.TotalCount >= 5);
        Assert.Equal(expectedOverflowPage, usersOverflow.Page);
    }
}