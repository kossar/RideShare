using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AdDeletionHistoryPreservationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AdDeletionHistoryPreservationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(string Token, Guid UserId)> RegisterAsync(
        HttpClient client,
        string email,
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
            PhoneNumber = "+372 5550 1234"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        await _factory.ConfirmUserEmailAsync(email);
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        var parsed = handler.ReadJwtToken(jwt!.Token);
        var userId = Guid.Parse(parsed.Claims.First(c => c.Type == System.Security.Claims.ClaimTypes.NameIdentifier).Value);
        return (jwt.Token, userId);
    }

    private async Task<string> CreateAdminAndLoginAsync(HttpClient client, string email)
    {
        await RegisterAsync(client, email, "Admin", "Mod");

        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByEmailAsync(email);
            await userManager.AddToRoleAsync(user!, "Admin");
        }

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task<TransportOfferModel> CreateOfferAsync(HttpClient client, int seats = 2, DateTime? startAt = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = seats,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = "Audit test offer",
            StartAt = startAt ?? DateTime.UtcNow.AddDays(3)
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
    }

    private static async Task<TransportNeedModel> CreateNeedAsync(HttpClient client, int persons = 1, DateTime? startAt = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Solaris 1" },
            PersonCount = persons,
            Price = 12m,
            IsAd = true,
            Description = "Audit test need",
            StartAt = startAt ?? DateTime.UtcNow.AddDays(3)
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
    }

    private static async Task<TransportMatchModel> RequestAndAcceptOfferAsync(HttpClient passenger, HttpClient driver, Guid offerId)
    {
        var reqResp = await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offerId}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        return match;
    }

    private static async Task<TransportMatchModel> OfferAndAcceptNeedAsync(HttpClient driver, HttpClient passenger, Guid needId)
    {
        var offerResp = await driver.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{needId}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "777XYZ" },
                AvailableSeatCount = 2,
                Price = 12m
            });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        return match;
    }

    private async Task BackdateOfferAsync(Guid offerId, DateTime startAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportOffer.SingleAsync(o => o.Id == offerId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    private async Task BackdateNeedAsync(Guid needId, DateTime startAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportNeed.SingleAsync(n => n.Id == needId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    private static async Task AssertDeleteReturnsConflictAsync(HttpClient client, string url)
    {
        var resp = await client.DeleteAsync(url);
        resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await resp.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be(409);
    }

    [Fact]
    public async Task OwnerDeleteOfferAndNeed_WithPastAcceptedCompletedOrNoShowMatches_Returns409AndPreservesHistory()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();

        var (driverToken, driverId) = await RegisterAsync(driverClient, $"own-drv-{Guid.NewGuid():N}@rideshare.ee", "Driver", "Owner");
        var (passengerToken, passengerId) = await RegisterAsync(passengerClient, $"own-pas-{Guid.NewGuid():N}@rideshare.ee", "Passenger", "Owner");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        // 1. Offer with past Accepted match -> 409 Conflict; then Completed -> 409 Conflict
        var offerCompleted = await CreateOfferAsync(driverClient);
        var offerCompletedMatch = await RequestAndAcceptOfferAsync(passengerClient, driverClient, offerCompleted.Id);
        await BackdateOfferAsync(offerCompleted.Id, DateTime.UtcNow.AddHours(-4));

        await AssertDeleteReturnsConflictAsync(driverClient, $"api/v1/TransportOffers/{offerCompleted.Id}");
        (await passengerClient.PostAsync($"api/v1/Transports/{offerCompletedMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertDeleteReturnsConflictAsync(driverClient, $"api/v1/TransportOffers/{offerCompleted.Id}");

        // 2. Offer with NoShow match -> 409 Conflict
        var offerNoShow = await CreateOfferAsync(driverClient);
        var offerNoShowMatch = await RequestAndAcceptOfferAsync(passengerClient, driverClient, offerNoShow.Id);
        await BackdateOfferAsync(offerNoShow.Id, DateTime.UtcNow.AddHours(-3));
        (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/{offerNoShowMatch.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver did not arrive" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertDeleteReturnsConflictAsync(driverClient, $"api/v1/TransportOffers/{offerNoShow.Id}");

        // 3. Need with past Accepted match -> 409 Conflict; then Completed -> 409 Conflict
        var needCompleted = await CreateNeedAsync(passengerClient);
        var needCompletedMatch = await OfferAndAcceptNeedAsync(driverClient, passengerClient, needCompleted.Id);
        await BackdateNeedAsync(needCompleted.Id, DateTime.UtcNow.AddHours(-4));

        await AssertDeleteReturnsConflictAsync(passengerClient, $"api/v1/TransportNeeds/{needCompleted.Id}");
        (await driverClient.PostAsync($"api/v1/Transports/{needCompletedMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertDeleteReturnsConflictAsync(passengerClient, $"api/v1/TransportNeeds/{needCompleted.Id}");

        // 4. Need with NoShow match -> 409 Conflict
        var needNoShow = await CreateNeedAsync(passengerClient);
        var needNoShowMatch = await OfferAndAcceptNeedAsync(driverClient, passengerClient, needNoShow.Id);
        await BackdateNeedAsync(needNoShow.Id, DateTime.UtcNow.AddHours(-3));
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{needNoShowMatch.Id}/no-show",
            new ReportNoShowRequest { Reason = "Passenger was absent" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertDeleteReturnsConflictAsync(passengerClient, $"api/v1/TransportNeeds/{needNoShow.Id}");

        // 5. Past unmatched Offer & Need (no Completed/NoShow/past Accepted matches) -> 204 NoContent still allowed
        var pastUnmatchedOffer = await CreateOfferAsync(driverClient);
        await BackdateOfferAsync(pastUnmatchedOffer.Id, DateTime.UtcNow.AddHours(-2));
        (await driverClient.DeleteAsync($"api/v1/TransportOffers/{pastUnmatchedOffer.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var pastUnmatchedNeed = await CreateNeedAsync(passengerClient);
        await BackdateNeedAsync(pastUnmatchedNeed.Id, DateTime.UtcNow.AddHours(-2));
        (await passengerClient.DeleteAsync($"api/v1/TransportNeeds/{pastUnmatchedNeed.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Verify all counts, schedule history, export data, and reviewability are preserved
        var driverProfile = await (await passengerClient.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        driverProfile!.CompletedRidesCount.Should().Be(2);
        driverProfile.NoShowCount.Should().Be(1);

        var passengerProfile = await (await driverClient.GetAsync($"api/v1/Users/{passengerId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        passengerProfile!.CompletedRidesCount.Should().Be(2);
        passengerProfile.NoShowCount.Should().Be(1);

        var passengerSchedule = await (await passengerClient.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Select(s => s.Id).Should().Contain([
            offerCompletedMatch.Id,
            offerNoShowMatch.Id,
            needCompletedMatch.Id,
            needNoShowMatch.Id
        ]);

        var export = await (await passengerClient.GetAsync("api/v1/Account/ExportData"))
            .Content.ReadFromJsonAsync<AccountDataExportModel>();
        export!.Bookings.Select(b => b.Id).Should().Contain([
            offerCompletedMatch.Id,
            offerNoShowMatch.Id,
            needCompletedMatch.Id,
            needNoShowMatch.Id
        ]);

        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = offerCompletedMatch.Id,
            Rating = 5,
            Comment = "Great ride"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task AdminHideAd_HidesPublicVisibilityWithoutErasingNoShowCompletedOrReviewHistory()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var adminClient = CreateClient();

        var driverEmail = $"mod-drv-{Guid.NewGuid():N}@rideshare.ee";
        var (driverToken, driverId) = await RegisterAsync(driverClient, driverEmail, "Driver", "Hidden");
        var (passengerToken, passengerId) = await RegisterAsync(passengerClient, $"mod-pas-{Guid.NewGuid():N}@rideshare.ee", "Passenger", "Visible");
        var adminToken = await CreateAdminAndLoginAsync(adminClient, $"mod-adm-{Guid.NewGuid():N}@rideshare.ee");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // 1. Offer with NoShow strike
        var offerNoShow = await CreateOfferAsync(driverClient);
        var offerNoShowMatch = await RequestAndAcceptOfferAsync(passengerClient, driverClient, offerNoShow.Id);
        await BackdateOfferAsync(offerNoShow.Id, DateTime.UtcNow.AddHours(-5));
        (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/{offerNoShowMatch.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver vanished" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Offer with Completed ride + chat message (not yet reviewed)
        var offerCompleted = await CreateOfferAsync(driverClient);
        var offerCompletedMatch = await RequestAndAcceptOfferAsync(passengerClient, driverClient, offerCompleted.Id);
        (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/{offerCompletedMatch.Id}/messages",
            new SendChatMessageRequest { Content = "See you at Viru" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await BackdateOfferAsync(offerCompleted.Id, DateTime.UtcNow.AddHours(-6));
        (await passengerClient.PostAsync($"api/v1/Transports/{offerCompletedMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Need with past Accepted match (still within 24h no-show window)
        var needForNoShow = await CreateNeedAsync(passengerClient);
        var needNoShowMatch = await OfferAndAcceptNeedAsync(driverClient, passengerClient, needForNoShow.Id);
        await BackdateNeedAsync(needForNoShow.Id, DateTime.UtcNow.AddHours(-4));

        // 4. Need with past Accepted match (to be completed & reviewed after admin hide)
        var needForComplete = await CreateNeedAsync(passengerClient);
        var needCompleteMatch = await OfferAndAcceptNeedAsync(driverClient, passengerClient, needForComplete.Id);
        await BackdateNeedAsync(needForComplete.Id, DateTime.UtcNow.AddHours(-4));

        // Admin hides all four ads
        (await adminClient.DeleteAsync($"api/v1/Admin/ads/Offer/{offerNoShow.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await adminClient.DeleteAsync($"api/v1/Admin/ads/Offer/{offerCompleted.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await adminClient.DeleteAsync($"api/v1/Admin/ads/Need/{needForNoShow.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await adminClient.DeleteAsync($"api/v1/Admin/ads/Need/{needForComplete.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Public listing visibility and detail endpoints are hidden (404)
        (await passengerClient.GetAsync($"api/v1/TransportOffers/{offerNoShow.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await passengerClient.GetAsync($"api/v1/TransportOffers/{offerCompleted.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await driverClient.GetAsync($"api/v1/TransportNeeds/{needForNoShow.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await driverClient.GetAsync($"api/v1/TransportNeeds/{needForComplete.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var publicOffers = await (await passengerClient.GetAsync("api/v1/TransportOffers?page=1&pageSize=100"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicOffers!.Items.Select(a => a.Id).Should().NotContain([offerNoShow.Id, offerCompleted.Id]);

        var publicNeeds = await (await driverClient.GetAsync("api/v1/TransportNeeds?page=1&pageSize=100"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicNeeds!.Items.Select(a => a.Id).Should().NotContain([needForNoShow.Id, needForComplete.Id]);

        // Admin NoShowCount and Public Profile NoShowCount & CompletedRidesCount remain intact
        var adminUsers = await (await adminClient.GetAsync($"api/v1/Admin/users?search={Uri.EscapeDataString(driverEmail)}"))
            .Content.ReadFromJsonAsync<PagedResult<AdminUserModel>>();
        adminUsers!.Items.Should().ContainSingle(u => u.Id == driverId && u.NoShowCount == 1);

        var driverProfileBeforePostHideActions = await (await passengerClient.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        driverProfileBeforePostHideActions!.NoShowCount.Should().Be(1);
        driverProfileBeforePostHideActions.CompletedRidesCount.Should().Be(3);

        // Schedule history preserves all 4 items with review/complete/no-show flags
        var passengerSchedule = await (await passengerClient.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s => s.Id == offerNoShowMatch.Id && s.Status == "NoShow");
        passengerSchedule.Items.Should().ContainSingle(s => s.Id == offerCompletedMatch.Id && s.Status == "Completed" && s.CanReview);
        passengerSchedule.Items.Should().ContainSingle(s => s.Id == needNoShowMatch.Id && s.Status == "Accepted" && s.CanComplete && s.CanReportNoShow && s.CanReview);
        passengerSchedule.Items.Should().ContainSingle(s => s.Id == needCompleteMatch.Id && s.Status == "Accepted" && s.CanComplete && s.CanReportNoShow && s.CanReview);

        // GDPR ExportData still includes bookings even though ads were hidden
        var passengerExport = await (await passengerClient.GetAsync("api/v1/Account/ExportData"))
            .Content.ReadFromJsonAsync<AccountDataExportModel>();
        passengerExport!.Bookings.Select(b => b.Id).Should().Contain([
            offerNoShowMatch.Id,
            offerCompletedMatch.Id,
            needNoShowMatch.Id,
            needCompleteMatch.Id
        ]);

        // Chat history remains accessible
        var chatResp = await passengerClient.GetAsync($"api/v1/Transports/{offerCompletedMatch.Id}/messages");
        chatResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var chat = await chatResp.Content.ReadFromJsonAsync<ChatMessagesResponse>();
        chat!.Items.Should().ContainSingle(m => m.Content == "See you at Viru");

        // Post-ride review on Completed hidden offer still succeeds
        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = offerCompletedMatch.Id,
            Rating = 4,
            Comment = "Smooth ride"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 24h No-Show reporting on past Accepted hidden need still succeeds
        (await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/{needNoShowMatch.Id}/no-show",
            new ReportNoShowRequest { Reason = "No passenger at pickup" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Completing & reviewing past Accepted hidden need still succeeds
        (await driverClient.PostAsync($"api/v1/Transports/{needCompleteMatch.Id}/complete", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await driverClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = needCompleteMatch.Id,
            Rating = 5,
            Comment = "Punctual passenger"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Verify updated NoShowCount for passenger after post-hide no-show report
        var passengerProfile = await (await driverClient.GetAsync($"api/v1/Users/{passengerId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        passengerProfile!.NoShowCount.Should().Be(1);
        passengerProfile.CompletedRidesCount.Should().Be(2);
    }
}