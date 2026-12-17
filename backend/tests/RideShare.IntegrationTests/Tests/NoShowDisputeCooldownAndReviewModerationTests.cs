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
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class NoShowDisputeCooldownAndReviewModerationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public NoShowDisputeCooldownAndReviewModerationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(string Token, Guid UserId)> RegisterWithIdAsync(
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
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        var profile = await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        return (jwt.Token, profile!.Id);
    }

    private async Task<string> PromoteAdminAndLoginAsync(HttpClient client, string email)
    {
        await RegisterWithIdAsync(client, email, "Admin", "Mod");

        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var adminUser = await userManager.FindByEmailAsync(email);
            await userManager.AddToRoleAsync(adminUser!, "Admin");
        }

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return token;
    }

    private static CreateUpdateTransportOfferModel BuildOfferPayload(DateTime startAtUtc) => new()
    {
        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
        Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "777NSD" },
        AvailableSeatCount = 2,
        Price = 12m,
        AcceptedPaymentMethods = ["Cash"],
        IsAd = true,
        StartAt = startAtUtc
    };

    private static CreateUpdateTransportNeedModel BuildNeedPayload(DateTime startAtUtc) => new()
    {
        StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
        DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
        PersonCount = 1,
        Price = 10m,
        IsAd = true,
        StartAt = startAtUtc
    };

    private async Task BackdateOfferAsync(Guid offerId, DateTime startAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportOffer.SingleAsync(o => o.Id == offerId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CompletedRide_RejectsNoShowTransition_AndHidesCanReportNoShow()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();

        await RegisterWithIdAsync(driver, $"comp-drv-{Guid.NewGuid():N}@rideshare.ee", "Mikk", "Mägi");
        await RegisterWithIdAsync(passenger, $"comp-pax-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await BackdateOfferAsync(offer.Id, DateTime.UtcNow.AddHours(-2));

        // While Accepted within 24h, CanReportNoShow is true
        var acceptedDto = await (await passenger.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        acceptedDto!.CanReportNoShow.Should().BeTrue();

        // Confirm completed -> Completed rides must reject ReportNoShow with 409 Conflict
        var completeResp = await passenger.PostAsync($"api/v1/Transports/{match.Id}/complete", null);
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completedDto = await completeResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        completedDto!.Status.Should().Be("Completed");
        completedDto.CanReportNoShow.Should().BeFalse();

        (await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/no-show",
            new ReportNoShowRequest { Reason = "Trying to overwrite completed ride" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var schedule = await (await driver.GetAsync("api/v1/Transports/schedule/paged?timeframe=past&includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        schedule!.Items.Should().ContainSingle(s => s.Id == match.Id && !s.CanReportNoShow);
    }

    [Fact]
    public async Task NoShowDisputeAndAdminDismissal_ExcludesDisputedCount_AndRestoresCompletedRide()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var bystander = CreateClient();
        using var admin = CreateClient();

        var (_, driverId) = await RegisterWithIdAsync(driver, $"disp-drv-{Guid.NewGuid():N}@rideshare.ee", "Tõnis", "Tamm");
        var (_, passengerId) = await RegisterWithIdAsync(passenger, $"disp-pax-{Guid.NewGuid():N}@rideshare.ee", "Liina", "Lepp");
        await RegisterWithIdAsync(bystander, $"disp-bys-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Jõgi");
        await PromoteAdminAndLoginAsync(admin, $"disp-adm-{Guid.NewGuid():N}@rideshare.ee");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer.Id, DateTime.UtcNow.AddHours(-3));

        // Passenger reports driver no-show
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver did not arrive" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Before dispute: NoShowCount == 1, CanDisputeNoShow == true for driver, false for reporter
        var preDisputeProfile = await (await passenger.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        preDisputeProfile!.NoShowCount.Should().Be(1);

        var driverMatch = await (await driver.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        driverMatch!.CanDisputeNoShow.Should().BeTrue();
        driverMatch.HasDisputedNoShow.Should().BeFalse();

        // Authorization & validation checks
        (await bystander.PostAsJsonAsync($"api/v1/Transports/{match.Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "Bystander" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{match.Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "Self dispute" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await driver.PostAsJsonAsync($"api/v1/Transports/{match.Id}/dispute-no-show", new DisputeNoShowRequest { Reason = "   " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Driver submits dispute within 48h
        var disputeResp = await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Passenger went to the wrong entrance; ride happened." });
        disputeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var disputedMatch = await disputeResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        disputedMatch!.CanDisputeNoShow.Should().BeFalse();
        disputedMatch.HasDisputedNoShow.Should().BeTrue();

        // Duplicate dispute -> 409 Conflict
        (await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Another try" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Actively disputed no-show is excluded from NoShowCount
        var duringDisputeProfile = await (await passenger.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        duringDisputeProfile!.NoShowCount.Should().Be(0);

        // Admin sees disputed report details
        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report = reports!.Items.Should().ContainSingle(r =>
            r.TransportId == match.Id
            && r.IsDisputed
            && r.DisputeReason == "Passenger went to the wrong entrance; ride happened.").Subject;

        // Admin dismisses the false no-show report -> Transport restored to Completed, NoShowReportedByUserId cleared
        var dismissResp = await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Verified ride took place." });
        dismissResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var restored = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            restored.Status.Should().Be(ETransportStatus.Completed);
            restored.NoShowReportedByUserId.Should().BeNull();
            restored.NoShowReportedAt.Should().BeNull();
        }

        // CompletedRidesCount restored and NoShowCount remains 0
        var afterDismissProfile = await (await passenger.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        afterDismissProfile!.CompletedRidesCount.Should().Be(1);
        afterDismissProfile.NoShowCount.Should().Be(0);

        // 48h window expiration check on a second ride
        var offer2 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match2 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer2.Id, DateTime.UtcNow.AddHours(-4));
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match2.Id}/no-show",
            new ReportNoShowRequest { Reason = "Late check" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var t2 = await db.Transports.SingleAsync(t => t.Id == match2.Id);
            db.Entry(t2).Property(x => x.NoShowReportedAt).CurrentValue = DateTime.UtcNow.AddHours(-49);
            await db.SaveChangesAsync();
        }

        (await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match2.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Expired" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RepeatOffenderCooldown_RestrictsNewOffersAndRequests_UntilDisputedExpiredOrAdminCleared()
    {
        using var offender = CreateClient();
        using var victim1 = CreateClient();
        using var victim2 = CreateClient();
        using var bystander = CreateClient();
        using var admin = CreateClient();

        var offenderEmail = $"cool-off-{Guid.NewGuid():N}@rideshare.ee";
        var (_, offenderId) = await RegisterWithIdAsync(offender, offenderEmail, "Karl", "Karu");
        await RegisterWithIdAsync(victim1, $"cool-v1-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Meri");
        await RegisterWithIdAsync(victim2, $"cool-v2-{Guid.NewGuid():N}@rideshare.ee", "Jüri", "Järv");
        await RegisterWithIdAsync(bystander, $"cool-by-{Guid.NewGuid():N}@rideshare.ee", "Anna", "Aas");
        await PromoteAdminAndLoginAsync(admin, $"cool-adm-{Guid.NewGuid():N}@rideshare.ee");

        // Bystander creates an active Need and Offer to test offender submissions against later
        var openNeed = await (await bystander.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(3))))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var openOffer = await (await bystander.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        // 1st no-show against offender
        var offer1 = await (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match1 = await (await victim1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await offender.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer1.Id, DateTime.UtcNow.AddHours(-3));
        (await victim1.PostAsJsonAsync($"api/v1/Transports/{match1.Id}/no-show", new ReportNoShowRequest { Reason = "No show 1" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // With 1 no-show, offender can still create offers
        var offer2Resp = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2)));
        offer2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer2 = await offer2Resp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // 2nd no-show against offender -> triggers warning notification + cooldown
        var match2 = await (await victim2.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await offender.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer2.Id, DateTime.UtcNow.AddHours(-2));
        (await victim2.PostAsJsonAsync($"api/v1/Transports/{match2.Id}/no-show", new ReportNoShowRequest { Reason = "No show 2" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Warning notification delivered
        var notifications = await (await offender.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifications!.Items.Should().Contain(n => n.TemplateKey == "notification.noShowCooldownWarning");

        // All 4 offer/request creation paths are blocked with 403 Forbidden (no_show_cooldown)
        var blockedOfferResp = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(4)));
        blockedOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var blockedProblem = await blockedOfferResp.Content.ReadFromJsonAsync<ProblemDetails>();
        blockedProblem!.Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        (await offender.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(4))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await offender.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{openNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "111AAA" },
            AvailableSeatCount = 2,
            Price = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await offender.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{openOffer!.Id}", new RequestForOfferRequest { PersonCount = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Offender disputes 2nd no-show -> confirmed count drops below 2, cooldown lifted pending review
        (await offender.PostAsJsonAsync(
            $"api/v1/Transports/{match2.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Flat tire" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Admin upholds ("Resolved") the 2nd no-show -> confirmed count back to 2 -> cooldown re-enabled
        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var secondReport = reports!.Items.Single(r => r.TransportId == match2.Id);
        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{secondReport.Id}/resolve",
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Upheld" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Offender is restricted again
        (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(5))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Non-admin cannot clear cooldown
        (await bystander.PostAsync($"api/v1/Admin/users/{offenderId}/clear-cooldown", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Admin sees active cooldown in Admin/users and clears it
        var adminUsers = await (await admin.GetAsync($"api/v1/Admin/users?search={Uri.EscapeDataString(offenderEmail)}"))
            .Content.ReadFromJsonAsync<PagedResult<AdminUserModel>>();
        adminUsers!.Items.Should().ContainSingle(u => u.Id == offenderId && u.NoShowCooldownUntilUtc != null);

        var clearResp = await admin.PostAsync($"api/v1/Admin/users/{offenderId}/clear-cooldown", null);
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var clearedUser = await clearResp.Content.ReadFromJsonAsync<AdminUserModel>();
        clearedUser.Should().NotBeNull();
        clearedUser!.Id.Should().Be(offenderId);
        clearedUser.Email.Should().Be(offenderEmail);
        clearedUser.FirstName.Should().NotBeNullOrWhiteSpace();
        clearedUser.LastName.Should().NotBeNullOrWhiteSpace();
        clearedUser.IsLockedOut.Should().BeFalse();
        clearedUser.NoShowCooldownUntilUtc.Should().BeNull();

        // Offender can now create offers/requests again
        (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(5))))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Review14DayWindow_AndReviewReportingWithAdminSoftDelete_WorkEndToEnd()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var bystander = CreateClient();
        using var admin = CreateClient();

        var (_, driverId) = await RegisterWithIdAsync(driver, $"revmod-drv-{Guid.NewGuid():N}@rideshare.ee", "Priit", "Põld");
        await RegisterWithIdAsync(passenger, $"revmod-pax-{Guid.NewGuid():N}@rideshare.ee", "Kertu", "Kivi");
        await RegisterWithIdAsync(bystander, $"revmod-by-{Guid.NewGuid():N}@rideshare.ee", "Toomas", "Tuul");
        await PromoteAdminAndLoginAsync(admin, $"revmod-adm-{Guid.NewGuid():N}@rideshare.ee");

        // 1. Ride older than 14 days cannot be reviewed (409) and CanReview=false
        var oldOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var oldMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{oldOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{oldMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(oldOffer.Id, DateTime.UtcNow.AddDays(-15));

        var oldDto = await (await passenger.GetAsync($"api/v1/Transports/{oldMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        oldDto!.CanReview.Should().BeFalse();

        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = oldMatch.Id,
            Rating = 4,
            Comment = "Too late to review"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2. Ride 3 days ago can be reviewed; retaliatory review can be reported & soft-deleted by Admin
        var recentOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var recentMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{recentOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{recentMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(recentOffer.Id, DateTime.UtcNow.AddDays(-3));

        var reviewResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = recentMatch.Id,
            Rating = 1,
            Comment = "Retaliatory false review"
        });
        reviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var review = await reviewResp.Content.ReadFromJsonAsync<ReviewModel>();

        // Cannot report own review (400) or nonexistent review (404)
        (await passenger.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetReviewId = review!.Id,
            Category = "Harassment",
            Reason = "Self report"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await driver.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetReviewId = Guid.NewGuid(),
            Category = "Harassment",
            Reason = "Missing"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Driver reports the retaliatory review
        var reportResp = await driver.PostAsJsonAsync("api/v1/Reports", new CreateReportRequest
        {
            TargetReviewId = review.Id,
            Category = "Harassment",
            Reason = "False retaliatory review"
        });
        reportResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var report = await reportResp.Content.ReadFromJsonAsync<ReportModel>();
        report!.TargetReviewId.Should().Be(review.Id);
        report.TargetReviewComment.Should().Be("Retaliatory false review");
        report.TargetReviewRating.Should().Be(1);
        report.TargetReviewIsDeleted.Should().BeFalse();

        // Non-admin cannot delete reviews (403)
        (await bystander.DeleteAsync($"api/v1/Admin/reviews/{review.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Admin soft-deletes the review (204) -> disappears from public reviews & ratings
        (await admin.DeleteAsync($"api/v1/Admin/reviews/{review.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.DeleteAsync($"api/v1/Admin/reviews/{review.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var ratingSummary = await (await driver.GetAsync($"api/v1/Reviews/user/{driverId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        ratingSummary!.ReviewCount.Should().Be(0);
        ratingSummary.AverageRating.Should().BeNull();
        ratingSummary.RecentReviews.Should().BeEmpty();
    }

    [Fact]
    public async Task AdminDeleteReview_RecordsModeration_SetsCanReviewFalse_AndRejectsResubmissionWithConflict()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var admin = CreateClient();

        await RegisterWithIdAsync(driver, $"modrev-drv-{Guid.NewGuid():N}@rideshare.ee", "Marek", "Mets");
        await RegisterWithIdAsync(passenger, $"modrev-pax-{Guid.NewGuid():N}@rideshare.ee", "Signe", "Saar");
        await PromoteAdminAndLoginAsync(admin, $"modrev-adm-{Guid.NewGuid():N}@rideshare.ee");

        var adminProfile = await (await admin.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer.Id, DateTime.UtcNow.AddDays(-2));

        // Passenger posts an abusive review within the 14-day window
        var createResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 1,
            Comment = "Abusive retaliatory review"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdReview = await createResp.Content.ReadFromJsonAsync<ReviewModel>();

        // Admin deletes the review
        (await admin.DeleteAsync($"api/v1/Admin/reviews/{createdReview!.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Database records moderation metadata alongside soft deletion
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var moderatedEntity = await db.Reviews.AsNoTracking().SingleAsync(r => r.Id == createdReview.Id);
            moderatedEntity.IsDeleted.Should().BeTrue();
            moderatedEntity.IsModerated.Should().BeTrue();
            moderatedEntity.ModeratedAt.Should().NotBeNull();
            moderatedEntity.ModeratedByUserId.Should().Be(adminProfile!.Id);
        }

        // All CanReview projections for the moderated reviewer return CanReview = false
        var matchDetail = await (await passenger.GetAsync($"api/v1/Transports/{match.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        matchDetail!.CanReview.Should().BeFalse();

        var passengerForOffer = await (await passenger.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        passengerForOffer!.Items.Should().ContainSingle(m => m.Id == match.Id && !m.CanReview);

        var driverForOffer = await (await driver.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        driverForOffer!.Items.Should().ContainSingle(m => m.Id == match.Id && m.CanReview);

        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s => s.Id == match.Id && !s.CanReview);

        var passengerSchedulePaged = await (await passenger.GetAsync("api/v1/Transports/schedule/paged?timeframe=past&includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedulePaged!.Items.Should().ContainSingle(s => s.Id == match.Id && !s.CanReview);

        var passengerNeedsReview = await (await passenger.GetAsync("api/v1/Transports/schedule/paged?timeframe=past&needsReview=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerNeedsReview!.Items.Should().NotContain(s => s.Id == match.Id);

        // Counterpart (driver) still sees the ride in needsReview=true and can submit their review
        var driverNeedsReview = await (await driver.GetAsync("api/v1/Transports/schedule/paged?timeframe=past&needsReview=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        driverNeedsReview!.Items.Should().ContainSingle(s => s.Id == match.Id && s.CanReview);

        // Moderated reviewer cannot re-submit a review for the same ride (409 Conflict)
        var resubmitResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 1,
            Comment = "Attempted re-submission"
        });
        resubmitResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var resubmitProblem = await resubmitResp.Content.ReadFromJsonAsync<ProblemDetails>();
        resubmitProblem.Should().NotBeNull();
        resubmitProblem!.Title.Should().Be("Your review for this ride was removed by moderation and cannot be resubmitted.");

        // Driver can still submit their review normally
        (await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 5,
            Comment = "Smooth trip"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task ResolveReportAsync_ReResolvingClosedNoShowReport_ReturnsConflictWithoutMutatingOrNotifying()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var admin = CreateClient();

        var (_, driverId) = await RegisterWithIdAsync(driver, $"reres-drv-{Guid.NewGuid():N}@rideshare.ee", "Kaur", "Kallas");
        await RegisterWithIdAsync(passenger, $"reres-pax-{Guid.NewGuid():N}@rideshare.ee", "Piret", "Põder");
        await PromoteAdminAndLoginAsync(admin, $"reres-adm-{Guid.NewGuid():N}@rideshare.ee");

        // Case 1: Dismissed -> Resolved / Dismissed returns 409 Conflict and preserves Completed status & single NoShowDismissed notification
        var offer1 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match1 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer1.Id, DateTime.UtcNow.AddHours(-2));
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match1.Id}/no-show",
            new ReportNoShowRequest { Reason = "False report" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reports1 = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report1 = reports1!.Items.Single(r => r.TransportId == match1.Id);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report1.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Dismissed first" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report1.Id}/resolve",
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Flip to resolved" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report1.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Duplicate dismiss" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Case 2: Resolved -> Dismissed / Resolved returns 409 Conflict and preserves NoShow status & resolution metadata
        var offer2 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match2 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer2.Id, DateTime.UtcNow.AddHours(-2));
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match2.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver absent" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reports2 = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report2 = reports2!.Items.Single(r => r.TransportId == match2.Id);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report2.Id}/resolve",
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Confirmed" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report2.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Flip to dismissed" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report2.Id}/resolve",
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Duplicate resolve" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var r1After = await db.Reports.AsNoTracking().SingleAsync(r => r.Id == report1.Id);
        r1After.Status.Should().Be(EReportStatus.Dismissed);
        r1After.ResolutionNote.Should().Be("Dismissed first");

        var t1After = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match1.Id);
        t1After.Status.Should().Be(ETransportStatus.Completed);

        var r2After = await db.Reports.AsNoTracking().SingleAsync(r => r.Id == report2.Id);
        r2After.Status.Should().Be(EReportStatus.Resolved);
        r2After.ResolutionNote.Should().Be("Confirmed");

        var t2After = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match2.Id);
        t2After.Status.Should().Be(ETransportStatus.NoShow);

        var match1Notifs = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == driverId && n.RelatedTransportId == match1.Id)
            .ToListAsync();
        match1Notifs.Should().HaveCount(3); // 1 seat request + 1 no-show reported + 1 no-show dismissed
        match1Notifs.Count(n => n.TemplateKey == "notification.noShowDismissed").Should().Be(1);

        var match2Notifs = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == driverId && n.RelatedTransportId == match2.Id)
            .ToListAsync();
        match2Notifs.Should().HaveCount(2); // 1 seat request + 1 no-show reported (no duplicate cooldown/dismissed)
    }

    [Fact]
    public async Task ResolveReportAsync_UndisputedNoShowAfterInitialCooldownExpired_DoesNotReimposeCooldown()
    {
        using var offender = CreateClient();
        using var victim1 = CreateClient();
        using var victim2 = CreateClient();
        using var admin = CreateClient();

        var (_, offenderId) = await RegisterWithIdAsync(offender, $"expcool-off-{Guid.NewGuid():N}@rideshare.ee", "Tarmo", "Täht");
        await RegisterWithIdAsync(victim1, $"expcool-v1-{Guid.NewGuid():N}@rideshare.ee", "Elen", "Eelmäe");
        await RegisterWithIdAsync(victim2, $"expcool-v2-{Guid.NewGuid():N}@rideshare.ee", "Rait", "Raud");
        await PromoteAdminAndLoginAsync(admin, $"expcool-adm-{Guid.NewGuid():N}@rideshare.ee");

        // 1st no-show
        var offer1 = await (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match1 = await (await victim1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await offender.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer1.Id, DateTime.UtcNow.AddHours(-3));
        (await victim1.PostAsJsonAsync($"api/v1/Transports/{match1.Id}/no-show", new ReportNoShowRequest { Reason = "No show 1" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 2nd undisputed no-show -> triggers initial 7-day cooldown
        var offer2 = await (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match2 = await (await victim2.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await offender.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer2.Id, DateTime.UtcNow.AddHours(-2));
        (await victim2.PostAsJsonAsync($"api/v1/Transports/{match2.Id}/no-show", new ReportNoShowRequest { Reason = "No show 2" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Simulate 8 days passing so the initial 7-day cooldown has expired
        var expiredCooldown = DateTime.UtcNow.AddDays(-1);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == offenderId);
            user.NoShowCooldownUntilUtc = expiredCooldown;
            await db.SaveChangesAsync();
        }

        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var secondReport = reports!.Items.Single(r => r.TransportId == match2.Id && !r.IsDisputed);

        var resolveResp = await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{secondReport.Id}/resolve",
            new ResolveReportRequest { Status = "Resolved", ResolutionNote = "Resolved after cooldown expired" });
        resolveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userAfter = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == offenderId);
            userAfter.NoShowCooldownUntilUtc.Should().NotBeNull();
            userAfter.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(expiredCooldown, TimeSpan.FromSeconds(5));
        }

        // Offender is not re-restricted and did not receive a duplicate cooldown warning
        (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3))))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var notifications = await (await offender.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifications!.Items.Count(n => n.TemplateKey == "notification.noShowCooldownWarning").Should().Be(1);
    }

    [Fact]
    public async Task RollingLateCancellations_EnforceCooldownAcrossAllGates_NotifyOffender_AndCanBeClearedByAdmin()
    {
        using var offender = CreateClient();
        using var counterpart = CreateClient();
        using var bystander = CreateClient();
        using var admin = CreateClient();

        var (_, offenderId) = await RegisterWithIdAsync(offender, $"latecool-off-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kivi");
        await RegisterWithIdAsync(counterpart, $"latecool-cp-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        await RegisterWithIdAsync(bystander, $"latecool-by-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Mets");
        await PromoteAdminAndLoginAsync(admin, $"latecool-adm-{Guid.NewGuid():N}@rideshare.ee");

        var openNeed = await (await bystander.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(3))))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var openOffer = await (await bystander.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        async Task<Guid> CreateMatchAndCancelAsync(DateTime startAtUtc, bool acceptFirst)
        {
            var offerResp = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(startAtUtc));
            offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{offer.Id}",
                new RequestForOfferRequest { PersonCount = 1 });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            if (acceptFirst)
            {
                (await offender.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            (await offender.PostAsJsonAsync(
                $"api/v1/Transports/{match.Id}/cancel",
                new CancelTransportRequest { Reason = "Plans changed" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            return match.Id;
        }

        // Non-late (>=24h) and Submitted (<24h) cancellations do not count toward threshold
        await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(30), acceptFirst: true);
        await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(6), acceptFirst: false);

        // 1st and 2nd late cancellations (<24h Accepted) -> below threshold of 3
        var firstLateMatchId = await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);
        await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);

        var profileBeforeThreshold = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileBeforeThreshold!.NoShowCooldownUntilUtc.Should().BeNull();

        // Age 1st late cancellation outside the 30-day rolling window -> 3rd total, only 2 in window -> still allowed
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var oldCancel = await db.Transports.SingleAsync(t => t.Id == firstLateMatchId);
            db.Entry(oldCancel).Property(x => x.CancelledAt).CurrentValue = DateTime.UtcNow.AddDays(-31);
            await db.SaveChangesAsync();
        }

        await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);
        var profileWithTwoInWindow = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileWithTwoInWindow!.NoShowCooldownUntilUtc.Should().BeNull();

        // 3rd late cancellation within the 30-day rolling window -> imposes cooldown and notifies offender
        await CreateMatchAndCancelAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);

        var notifications = await (await offender.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifications!.Items.Should().Contain(n =>
            n.TemplateKey == "notification.lateCancellationCooldownWarning"
            && n.LinkUrl == "/profile");

        var restrictedProfile = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        restrictedProfile!.NoShowCooldownUntilUtc.Should().NotBeNull();
        restrictedProfile.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        // All 4 cooldown gates reject with 403 Forbidden (no_show_cooldown)
        var blockedOfferResp = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(4)));
        blockedOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var blockedProblem = await blockedOfferResp.Content.ReadFromJsonAsync<ProblemDetails>();
        blockedProblem!.Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        var blockedNeedResp = await offender.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(4)));
        blockedNeedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedNeedResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        var blockedOfferForNeedResp = await offender.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{openNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "222BBB" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        blockedOfferForNeedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedOfferForNeedResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        var blockedRequestForOfferResp = await offender.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{openOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 });
        blockedRequestForOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedRequestForOfferResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        // Admin clears cooldown -> Profile shows no restriction and user can post again
        var clearResp = await admin.PostAsync($"api/v1/Admin/users/{offenderId}/clear-cooldown", null);
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var clearedUser = await clearResp.Content.ReadFromJsonAsync<AdminUserModel>();
        clearedUser!.NoShowCooldownUntilUtc.Should().BeNull();

        var clearedProfile = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        clearedProfile!.NoShowCooldownUntilUtc.Should().BeNull();

        (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(5))))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task DeletingOfferOrNeedWithLateAcceptedMatches_EnforcesRollingLateCancellationCooldownAtThreshold()
    {
        using var offerOffender = CreateClient();
        using var needOffender = CreateClient();
        using var counterpart = CreateClient();

        await RegisterWithIdAsync(offerOffender, $"deloff-{Guid.NewGuid():N}@rideshare.ee", "Marek", "Mägi");
        await RegisterWithIdAsync(needOffender, $"delneed-{Guid.NewGuid():N}@rideshare.ee", "Signe", "Saar");
        await RegisterWithIdAsync(counterpart, $"delcp-{Guid.NewGuid():N}@rideshare.ee", "Toomas", "Tamm");

        // Part A: Offer deletions (non-late >=24h and Submitted <24h don't count; 3rd <24h Accepted triggers cooldown)
        async Task DeleteOfferAfterMatchAsync(DateTime startAtUtc, bool acceptFirst)
        {
            var offerResp = await offerOffender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(startAtUtc));
            offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{offer.Id}",
                new RequestForOfferRequest { PersonCount = 1 });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            if (acceptFirst)
            {
                (await offerOffender.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            (await offerOffender.DeleteAsync($"api/v1/TransportOffers/{offer.Id}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        await DeleteOfferAfterMatchAsync(DateTime.UtcNow.AddHours(30), acceptFirst: true);
        await DeleteOfferAfterMatchAsync(DateTime.UtcNow.AddHours(6), acceptFirst: false);
        await DeleteOfferAfterMatchAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);
        await DeleteOfferAfterMatchAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);

        var offerProfileBefore = await (await offerOffender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        offerProfileBefore!.NoShowCooldownUntilUtc.Should().BeNull();

        await DeleteOfferAfterMatchAsync(DateTime.UtcNow.AddHours(6), acceptFirst: true);

        var offerProfileAfter = await (await offerOffender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        offerProfileAfter!.NoShowCooldownUntilUtc.Should().NotBeNull();
        offerProfileAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        var offerNotifs = await (await offerOffender.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        offerNotifs!.Items.Should().Contain(n =>
            n.TemplateKey == "notification.lateCancellationCooldownWarning"
            && n.LinkUrl == "/profile");

        var blockedOfferResp = await offerOffender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3)));
        blockedOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedOfferResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        // Part B: Need deletions (3 <24h Accepted matches -> triggers cooldown)
        for (var i = 0; i < 3; i++)
        {
            var needResp = await needOffender.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddHours(6)));
            needResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/offer-for-need/{need.Id}",
                new OfferForNeedRequest
                {
                    Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "333CCC" },
                    AvailableSeatCount = 2,
                    Price = 10m
                });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            (await needOffender.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await needOffender.DeleteAsync($"api/v1/TransportNeeds/{need.Id}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var needProfileAfter = await (await needOffender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        needProfileAfter!.NoShowCooldownUntilUtc.Should().NotBeNull();
        needProfileAfter.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        var needNotifs = await (await needOffender.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        needNotifs!.Items.Should().Contain(n =>
            n.TemplateKey == "notification.lateCancellationCooldownWarning"
            && n.LinkUrl == "/profile");

        var blockedNeedResp = await needOffender.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(3)));
        blockedNeedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedNeedResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");
    }

    [Fact]
    public async Task DeletingRecurringOfferOrNeedScheduleWithLateAcceptedMatches_EnforcesRollingLateCancellationCooldown()
    {
        using var offerOwner = CreateClient();
        using var needOwner = CreateClient();
        using var counterpart = CreateClient();

        await RegisterWithIdAsync(offerOwner, $"schedoff-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Raud");
        await RegisterWithIdAsync(needOwner, $"schedneed-{Guid.NewGuid():N}@rideshare.ee", "Karmen", "Kask");
        await RegisterWithIdAsync(counterpart, $"schedcp-{Guid.NewGuid():N}@rideshare.ee", "Oskar", "Oja");

        // Part A: Recurring Offer Schedule with 3 <24h accepted matches
        var baseNow = DateTime.UtcNow;
        var offerPayload = BuildOfferPayload(baseNow.AddHours(4));
        offerPayload.RecurrenceDates = [baseNow.AddHours(8), baseNow.AddHours(12)];
        offerPayload.ScheduleName = "Late offer series";

        var createdOffer = await (await offerOwner.PostAsJsonAsync("api/v1/TransportOffers", offerPayload))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var offerScheduleId = createdOffer!.ScheduleId!.Value;

        var ownerOffers = await (await offerOwner.GetAsync("api/v1/TransportOffers/mine?status=active&page=1&pageSize=10"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        var seriesOffers = ownerOffers!.Items.Where(o => o.ScheduleId == offerScheduleId).ToList();
        seriesOffers.Should().HaveCount(3);

        foreach (var occurrence in seriesOffers)
        {
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{occurrence.Id}",
                new RequestForOfferRequest { PersonCount = 1 });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            (await offerOwner.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await offerOwner.DeleteAsync($"api/v1/TransportOffers/schedule/{offerScheduleId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var offerOwnerProfile = await (await offerOwner.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        offerOwnerProfile!.NoShowCooldownUntilUtc.Should().NotBeNull();
        offerOwnerProfile.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        var offerOwnerNotifs = await (await offerOwner.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        offerOwnerNotifs!.Items.Should().Contain(n =>
            n.TemplateKey == "notification.lateCancellationCooldownWarning"
            && n.LinkUrl == "/profile");

        var blockedOfferResp = await offerOwner.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3)));
        blockedOfferResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedOfferResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        // Part B: Recurring Need Schedule with 3 <24h accepted matches
        var needBaseNow = DateTime.UtcNow;
        var needPayload = BuildNeedPayload(needBaseNow.AddHours(4));
        needPayload.RecurrenceDates = [needBaseNow.AddHours(8), needBaseNow.AddHours(12)];
        needPayload.ScheduleName = "Late need series";

        var createdNeed = await (await needOwner.PostAsJsonAsync("api/v1/TransportNeeds", needPayload))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var needScheduleId = createdNeed!.ScheduleId!.Value;

        var ownerNeeds = await (await needOwner.GetAsync("api/v1/TransportNeeds/mine?status=active&page=1&pageSize=10"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        var seriesNeeds = ownerNeeds!.Items.Where(n => n.ScheduleId == needScheduleId).ToList();
        seriesNeeds.Should().HaveCount(3);

        foreach (var occurrence in seriesNeeds)
        {
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/offer-for-need/{occurrence.Id}",
                new OfferForNeedRequest
                {
                    Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "444DDD" },
                    AvailableSeatCount = 2,
                    Price = 10m
                });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            (await needOwner.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await needOwner.DeleteAsync($"api/v1/TransportNeeds/schedule/{needScheduleId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var needOwnerProfile = await (await needOwner.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        needOwnerProfile!.NoShowCooldownUntilUtc.Should().NotBeNull();
        needOwnerProfile.NoShowCooldownUntilUtc!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        var needOwnerNotifs = await (await needOwner.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        needOwnerNotifs!.Items.Should().Contain(n =>
            n.TemplateKey == "notification.lateCancellationCooldownWarning"
            && n.LinkUrl == "/profile");

        var blockedNeedResp = await needOwner.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(3)));
        blockedNeedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedNeedResp.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");
    }

    [Fact]
    public async Task DisputingOrDismissingNoShow_WhenRollingLateCancellationsAtOrAboveThreshold_PreservesActiveCooldown()
    {
        using var offender = CreateClient();
        using var counterpart = CreateClient();
        using var victim = CreateClient();
        using var admin = CreateClient();

        await RegisterWithIdAsync(offender, $"preserve-off-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kivi");
        await RegisterWithIdAsync(counterpart, $"preserve-cp-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");
        await RegisterWithIdAsync(victim, $"preserve-vic-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Mets");
        await PromoteAdminAndLoginAsync(admin, $"preserve-adm-{Guid.NewGuid():N}@rideshare.ee");

        // Create and accept a separate ride before triggering the late-cancellation cooldown
        var victimOffer = await (await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var victimMatch = await (await victim.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{victimOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await offender.PostAsync($"api/v1/Transports/{victimMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Trigger 3 rolling late cancellations (<24h Accepted) -> imposes active cooldown
        for (var i = 0; i < 3; i++)
        {
            var offerResp = await offender.PostAsJsonAsync(
                "api/v1/TransportOffers",
                BuildOfferPayload(DateTime.UtcNow.AddHours(6 + (i * 4))));
            offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
            var matchResp = await counterpart.PostAsJsonAsync(
                $"api/v1/Transports/request-for-offer/{offer.Id}",
                new RequestForOfferRequest { PersonCount = 1 });
            matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = (await matchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
            (await offender.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await offender.PostAsJsonAsync(
                $"api/v1/Transports/{match.Id}/cancel",
                new CancelTransportRequest { Reason = $"Late cancel {i + 1}" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var profileAfterLateCancels = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        var originalCooldown = profileAfterLateCancels!.NoShowCooldownUntilUtc;
        originalCooldown.Should().NotBeNull();
        originalCooldown!.Value.Should().BeAfter(DateTime.UtcNow.AddDays(6));

        // Backdate the separate accepted ride and have victim report a single no-show
        await BackdateOfferAsync(victimOffer.Id, DateTime.UtcNow.AddHours(-2));
        (await victim.PostAsJsonAsync(
            $"api/v1/Transports/{victimMatch.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver did not arrive" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 1. Disputing the no-show (0 remaining confirmed no-shows) must preserve the late-cancellation cooldown
        (await offender.PostAsJsonAsync(
            $"api/v1/Transports/{victimMatch.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Passenger was at the wrong pickup point" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var profileAfterDispute = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileAfterDispute!.NoShowCooldownUntilUtc.Should().NotBeNull();
        profileAfterDispute.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(originalCooldown.Value, TimeSpan.FromSeconds(1));

        var blockedAfterDispute = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(4)));
        blockedAfterDispute.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedAfterDispute.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");

        // 2. Admin dismissing the no-show report must restore Completed while preserving the late-cancellation cooldown
        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report = reports!.Items.Single(r => r.TransportId == victimMatch.Id);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Dismissing no-show only" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var restoredMatch = await (await offender.GetAsync($"api/v1/Transports/{victimMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        restoredMatch!.Status.Should().Be("Completed");

        var profileAfterDismiss = await (await offender.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileAfterDismiss!.NoShowCooldownUntilUtc.Should().NotBeNull();
        profileAfterDismiss.NoShowCooldownUntilUtc!.Value.Should().BeCloseTo(originalCooldown.Value, TimeSpan.FromSeconds(1));

        var blockedAfterDismiss = await offender.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(4)));
        blockedAfterDismiss.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blockedAfterDismiss.Content.ReadFromJsonAsync<ProblemDetails>())!
            .Extensions["code"]?.ToString().Should().Be("no_show_cooldown");
    }

    [Fact]
    public async Task ReviewSubmittedBeforeNoShow_IsExcludedFromAutoPublishAndRatings_AndResumesAfterDisputeDismissal()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var admin = CreateClient();

        var (_, driverId) = await RegisterWithIdAsync(driver, $"nsrev-drv-{Guid.NewGuid():N}@rideshare.ee", "Kaur", "Kask");
        await RegisterWithIdAsync(passenger, $"nsrev-pax-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets");
        await PromoteAdminAndLoginAsync(admin, $"nsrev-adm-{Guid.NewGuid():N}@rideshare.ee");

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Move departure into the recent past so both review creation and no-show reporting are within their windows
        await BackdateOfferAsync(offer.Id, DateTime.UtcNow.AddHours(-2));

        // Passenger submits a single-sided review (unpublished until counterpart reviews or 14-day window expires)
        var reviewResp = await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 1,
            Comment = "Submitted before no-show report"
        });
        reviewResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdReview = (await reviewResp.Content.ReadFromJsonAsync<ReviewModel>())!;
        createdReview.IsPublished.Should().BeFalse();

        // Passenger then reports driver as NoShow within 24h
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver never showed up" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Advance past the 14-day review window by backdating the offer's StartAt
        await BackdateOfferAsync(offer.Id, DateTime.UtcNow.AddDays(-15));

        using (var scope = _factory.Services.CreateScope())
        {
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await unitOfWork.Reviews.PublishExpiredWindowReviewsAsync(
                DateTime.UtcNow.AddDays(-14),
                DateTime.UtcNow,
                batchSize: 100);

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Reviews.AsNoTracking().SingleAsync(r => r.Id == createdReview.Id);
            persisted.IsPublished.Should().BeFalse("reviews on NoShow transports must not auto-publish after 14 days");
        }

        var summaryWhileNoShow = await (await passenger.GetAsync($"api/v1/Reviews/user/{driverId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        summaryWhileNoShow!.ReviewCount.Should().Be(0);
        summaryWhileNoShow.AverageRating.Should().BeNull();
        summaryWhileNoShow.RecentReviews.Should().BeEmpty();

        // Driver disputes the no-show and admin dismisses it, restoring Transport.Status to Completed
        (await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Ride took place as scheduled" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report = reports!.Items.Single(r => r.TransportId == match.Id);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Verified ride completed" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Now that the transport is Completed again, the expired-window publisher publishes the pre-existing review
        using (var scope = _factory.Services.CreateScope())
        {
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await unitOfWork.Reviews.PublishExpiredWindowReviewsAsync(
                DateTime.UtcNow.AddDays(-14),
                DateTime.UtcNow,
                batchSize: 100);

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await db.Reviews.AsNoTracking().SingleAsync(r => r.Id == createdReview.Id);
            persisted.IsPublished.Should().BeTrue("restored Completed transport reviews should resume normal publication");
        }

        var summaryAfterDismiss = await (await passenger.GetAsync($"api/v1/Reviews/user/{driverId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        summaryAfterDismiss!.ReviewCount.Should().Be(1);
        summaryAfterDismiss.AverageRating.Should().Be(1.0);
        summaryAfterDismiss.RecentReviews.Should().ContainSingle(r => r.Id == createdReview.Id);
    }

    [Fact]
    public async Task MutualPublishedReviewsBeforeNoShow_AreSuppressedAcrossAllRatingSurfaces_AndRestoredAfterDisputeDismissal()
    {
        using var driver = CreateClient();
        using var passenger = CreateClient();
        using var bystander = CreateClient();
        using var admin = CreateClient();

        var (_, driverId) = await RegisterWithIdAsync(driver, $"nssup-drv-{Guid.NewGuid():N}@rideshare.ee", "Rasmus", "Rebane");
        var (_, passengerId) = await RegisterWithIdAsync(passenger, $"nssup-pax-{Guid.NewGuid():N}@rideshare.ee", "Signe", "Saar");
        await RegisterWithIdAsync(bystander, $"nssup-bys-{Guid.NewGuid():N}@rideshare.ee", "Oskar", "Oja");
        await PromoteAdminAndLoginAsync(admin, $"nssup-adm-{Guid.NewGuid():N}@rideshare.ee");

        // 1. Complete a baseline ride between bystander and passenger so passenger has a legitimate 5-star review
        var baselineOffer = await (await bystander.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(2))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var baselineMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{baselineOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await bystander.PostAsync($"api/v1/Transports/{baselineMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(baselineOffer.Id, DateTime.UtcNow.AddHours(-4));
        (await bystander.PostAsync($"api/v1/Transports/{baselineMatch.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bystander.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = baselineMatch.Id, Rating = 5, Comment = "Great passenger" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = baselineMatch.Id, Rating = 5, Comment = "Great driver" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Create match #1 between driver and passenger; both submit reviews after StartAt (publishing both via double-blind)
        var offer1 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddHours(3))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var match1 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(offer1.Id, DateTime.UtcNow.AddHours(-2));

        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = match1.Id, Rating = 2, Comment = "Low rating before no-show" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var mutualResp = await driver.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest { TransportId = match1.Id, Rating = 1, Comment = "Retaliatory 1-star" });
        mutualResp.StatusCode.Should().Be(HttpStatusCode.Created);
        (await mutualResp.Content.ReadFromJsonAsync<ReviewModel>())!.IsPublished.Should().BeTrue();

        // 3. Create future listings to verify list/detail/trust-filter/match/co-passenger/InstantBook surfaces
        var futureOffer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferPayload(DateTime.UtcNow.AddDays(3))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var futureMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{futureOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1 }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{futureMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var futureNeed = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedPayload(DateTime.UtcNow.AddDays(4))))
            .Content.ReadFromJsonAsync<TransportNeedModel>();

        var instantBookPayload = BuildOfferPayload(DateTime.UtcNow.AddDays(5));
        instantBookPayload.InstantBookEnabled = true;
        instantBookPayload.InstantBookMinRating = 4.0m;
        var instantBookOffer = await (await bystander.PostAsJsonAsync("api/v1/TransportOffers", instantBookPayload))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        // Before NoShow: passenger's average is (5 + 1) / 2 = 3.0 -> NOT eligible for Instant Book >= 4.0
        var ibBeforeNoShow = await (await passenger.GetAsync($"api/v1/TransportOffers/{instantBookOffer!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        ibBeforeNoShow!.InstantBookEligible.Should().BeFalse();

        // 4. Transition match #1 to NoShow
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match1.Id}/no-show",
            new ReportNoShowRequest { Reason = "Driver did not show up" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify ReviewRepository.GetPagedForUserAsync + UserRatingQueryHelper.BuildRoleSplitStatsQuery
        var driverReviewsNoShow = await (await bystander.GetAsync($"api/v1/Reviews/user/{driverId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        driverReviewsNoShow!.ReviewCount.Should().Be(0);
        driverReviewsNoShow.AverageRating.Should().BeNull();
        driverReviewsNoShow.RecentReviews.Should().BeEmpty();

        var passengerReviewsNoShow = await (await bystander.GetAsync($"api/v1/Reviews/user/{passengerId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        passengerReviewsNoShow!.ReviewCount.Should().Be(1);
        passengerReviewsNoShow.AverageRating.Should().Be(5.0);
        passengerReviewsNoShow.RecentReviews.Should().ContainSingle(r => r.TransportId == baselineMatch.Id);

        // Verify TransportOfferRepository.ToListModel + TransportAdQueryHelper.ApplyTrustFilters
        var offersMinRatingResp = await bystander.GetAsync("api/v1/TransportOffers?minRating=1.5&pageSize=100");
        offersMinRatingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var offersMinRatingNoShow = await offersMinRatingResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        offersMinRatingNoShow!.Items.Should().NotContain(o => o.Id == futureOffer.Id);

        var offersListResp = await bystander.GetAsync("api/v1/TransportOffers?pageSize=100");
        offersListResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var offersListNoShow = await offersListResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        var futureOfferListItem = offersListNoShow!.Items.Single(o => o.Id == futureOffer.Id);
        futureOfferListItem.PosterReviewCount.Should().Be(0);
        futureOfferListItem.PosterAverageRating.Should().BeNull();

        // Verify TransportOfferRepository.GetDtoByIdAsync (both Poster and ConfirmedPassengers)
        var futureOfferDetailNoShow = await (await bystander.GetAsync($"api/v1/TransportOffers/{futureOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        futureOfferDetailNoShow!.Poster!.ReviewCount.Should().Be(0);
        futureOfferDetailNoShow.Poster.AverageRating.Should().BeNull();
        var confirmedPassengerNoShow = futureOfferDetailNoShow.ConfirmedPassengers.Should().ContainSingle(p => p.UserId == passengerId).Subject;
        confirmedPassengerNoShow.ReviewCount.Should().Be(1);
        confirmedPassengerNoShow.AverageRating.Should().Be(5.0);

        // Verify TransportNeedRepository.ToListModel + GetDtoByIdAsync + ApplyTrustFilters
        var needsMinRatingResp = await bystander.GetAsync("api/v1/TransportNeeds?minRating=4.5&pageSize=100");
        needsMinRatingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var needsMinRatingNoShow = await needsMinRatingResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        var futureNeedListItem = needsMinRatingNoShow!.Items.Should().ContainSingle(n => n.Id == futureNeed!.Id).Subject;
        futureNeedListItem.PosterReviewCount.Should().Be(1);
        futureNeedListItem.PosterAverageRating.Should().Be(5.0);

        var futureNeedDetailNoShow = await (await bystander.GetAsync($"api/v1/TransportNeeds/{futureNeed!.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        futureNeedDetailNoShow!.Poster!.ReviewCount.Should().Be(1);
        futureNeedDetailNoShow.Poster.AverageRating.Should().Be(5.0);

        // Verify TransportRepository.ProjectMatches (Submitter rating)
        var futureMatchDetailNoShow = await (await driver.GetAsync($"api/v1/Transports/{futureMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        futureMatchDetailNoShow!.Submitter!.ReviewCount.Should().Be(1);
        futureMatchDetailNoShow.Submitter.AverageRating.Should().Be(5.0);

        // Verify Instant Book guardrail now sees passenger's 5.0 average
        var ibDuringNoShow = await (await passenger.GetAsync($"api/v1/TransportOffers/{instantBookOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        ibDuringNoShow!.InstantBookEligible.Should().BeTrue();

        // 5. Driver disputes no-show and admin dismisses -> Transport restored to Completed; reviews resume visibility
        (await driver.PostAsJsonAsync(
            $"api/v1/Transports/{match1.Id}/dispute-no-show",
            new DisputeNoShowRequest { Reason = "Ride happened, dispute" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open&category=NoShow"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        var report = reports!.Items.Single(r => r.TransportId == match1.Id);

        (await admin.PostAsJsonAsync(
            $"api/v1/Admin/reports/{report.Id}/resolve",
            new ResolveReportRequest { Status = "Dismissed", ResolutionNote = "Restoring completed ride" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var driverReviewsRestored = await (await bystander.GetAsync($"api/v1/Reviews/user/{driverId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        driverReviewsRestored!.ReviewCount.Should().Be(1);
        driverReviewsRestored.AverageRating.Should().Be(2.0);
        driverReviewsRestored.RecentReviews.Should().ContainSingle(r => r.TransportId == match1.Id);

        var futureOfferDetailRestored = await (await bystander.GetAsync($"api/v1/TransportOffers/{futureOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        futureOfferDetailRestored!.Poster!.ReviewCount.Should().Be(1);
        futureOfferDetailRestored.Poster.AverageRating.Should().Be(2.0);
        var confirmedPassengerRestored = futureOfferDetailRestored.ConfirmedPassengers.Should().ContainSingle(p => p.UserId == passengerId).Subject;
        confirmedPassengerRestored.ReviewCount.Should().Be(2);
        confirmedPassengerRestored.AverageRating.Should().Be(3.0);

        var futureNeedDetailRestored = await (await bystander.GetAsync($"api/v1/TransportNeeds/{futureNeed.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        futureNeedDetailRestored!.Poster!.ReviewCount.Should().Be(2);
        futureNeedDetailRestored.Poster.AverageRating.Should().Be(3.0);

        var futureMatchDetailRestored = await (await driver.GetAsync($"api/v1/Transports/{futureMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        futureMatchDetailRestored!.Submitter!.ReviewCount.Should().Be(2);
        futureMatchDetailRestored.Submitter.AverageRating.Should().Be(3.0);

        var ibAfterDismiss = await (await passenger.GetAsync($"api/v1/TransportOffers/{instantBookOffer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        ibAfterDismiss!.InstantBookEligible.Should().BeFalse();
    }
}