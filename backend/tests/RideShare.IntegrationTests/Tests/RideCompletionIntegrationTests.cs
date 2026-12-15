using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RideCompletionIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public RideCompletionIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _baseFactory = factory;
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        private int _blockNextMatchEmail;
        private TaskCompletionSource? _blockedEntered;
        private TaskCompletionSource? _releaseBlocked;

        public ConcurrentQueue<EmailMessage> Sent { get; } = new();

        public (Task Entered, TaskCompletionSource Release) ArmNextReviewReminderGate()
        {
            _blockedEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _releaseBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _blockNextMatchEmail, 1);
            return (_blockedEntered.Task, _releaseBlocked);
        }

        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.Subject.Contains("Rate your ride", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _blockNextMatchEmail, 0, 1) == 1)
            {
                _blockedEntered?.TrySetResult();
                if (_releaseBlocked != null)
                {
                    await _releaseBlocked.Task;
                }
            }

            Sent.Enqueue(message);
        }
    }

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender EmailSender) CreateFactoryWithEmailRecorder(
        TimeSpan? pollingInterval = null)
    {
        var recorder = new RecordingEmailSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            if (pollingInterval.HasValue)
            {
                builder.UseSetting("RideCompletion:PollingInterval", pollingInterval.Value.ToString());
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(recorder);
            });
        });
        return (factory, recorder);
    }

    private static async Task<string> RegisterAsync(
        WebApplicationFactory<Program> factory,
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
        await factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task BackdateOfferAsync(WebApplicationFactory<Program> factory, Guid offerId, DateTime startAtUtc)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportOffer.SingleAsync(o => o.Id == offerId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    private static async Task BackdateNeedAsync(WebApplicationFactory<Program> factory, Guid needId, DateTime startAtUtc)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.TransportNeed.SingleAsync(n => n.Id == needId);
        entity.StartAt = startAtUtc;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task BackgroundSweep_CompletesOverdueAcceptedRidesIdempotently_AndNotifiesBothParticipants()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"comp-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"comp-pas-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        // 1. Overdue Accepted ride (StartAt 8h ago, outside default 6h grace period)
        var overdueOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111CMP" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        overdueOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var overdueOffer = await overdueOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var overdueReqResp = await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{overdueOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m });
        overdueReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var overdueMatch = await overdueReqResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{overdueMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Move departure 8 hours into the past in DB
        await BackdateOfferAsync(factory, overdueOffer.Id, DateTime.UtcNow.AddHours(-8));

        // 2. Recent Accepted ride (StartAt 2h ago, within 6h grace period -> should stay Accepted)
        var recentNeedResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        recentNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var recentNeed = await recentNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var recentOfferResp = await driver.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{recentNeed!.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222CMP" },
                AvailableSeatCount = 2,
                Price = 10m
            });
        recentOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var recentMatch = await recentOfferResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passenger.PostAsync($"api/v1/Transports/{recentMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await BackdateNeedAsync(factory, recentNeed.Id, DateTime.UtcNow.AddHours(-2));

        // 3. Overdue Submitted ride (not accepted, StartAt passed -> should transition to Expired and notify submitter)
        var submittedOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Tallinna mnt 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333CMP" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        var submittedOffer = await submittedOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var submittedMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{submittedOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        await BackdateOfferAsync(factory, submittedOffer.Id, DateTime.UtcNow.AddHours(-10));

        // Execute background sweep
        var backgroundService = factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();

        var firstSweepCount = await backgroundService.RunSweepOnceAsync();
        firstSweepCount.Should().Be(2);

        // Verify database statuses
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var overdueEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == overdueMatch.Id);
            var recentEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == recentMatch.Id);
            var submittedEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == submittedMatch!.Id);

            overdueEntity.Status.Should().Be(ETransportStatus.Completed);
            recentEntity.Status.Should().Be(ETransportStatus.Accepted);
            submittedEntity.Status.Should().Be(ETransportStatus.Expired);
        }

        // Verify both participants received review reminder in-app notifications with deep link
        var expectedDeepLink = $"/my-schedule?reviewTransportId={overdueMatch.Id}";
        var driverNotifs = await (await driver.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        var passengerNotifs = await (await passenger.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();

        driverNotifs!.Items.Should().ContainSingle(n =>
            n.Type == "ReviewReminder"
            && n.RelatedTransportId == overdueMatch.Id
            && n.LinkUrl == expectedDeepLink);

        passengerNotifs!.Items.Should().ContainSingle(n =>
            n.Type == "ReviewReminder"
            && n.RelatedTransportId == overdueMatch.Id
            && n.LinkUrl == expectedDeepLink);

        passengerNotifs.Items.Should().ContainSingle(n =>
            n.Type == "RideUpdated"
            && n.RelatedTransportId == submittedMatch!.Id
            && n.Title.Contains("expired", StringComparison.OrdinalIgnoreCase));

        driverNotifs.Items.Should().NotContain(n =>
            n.Type == "RideUpdated"
            && n.RelatedTransportId == submittedMatch!.Id);

        // Verify review reminder emails were enqueued for both participants
        emailRecorder.Sent.Where(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().ContainSingle();

        // Schedule reflects Completed status and CanReview=true, plus Expired status with CanReview=false
        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s =>
            s.Id == overdueMatch.Id
            && s.Status == "Completed"
            && s.CanReview
            && !s.HasReviewed);
        passengerSchedule.Items.Should().ContainSingle(s =>
            s.Id == submittedMatch!.Id
            && s.Status == "Expired"
            && !s.CanReview
            && !s.HasReviewed);

        // Running sweep again is idempotent (no additional transitions or notifications)
        var secondSweepCount = await backgroundService.RunSweepOnceAsync();
        secondSweepCount.Should().Be(0);

        var driverNotifsAfter = await (await driver.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifsAfter!.Items.Count(n => n.Type == "ReviewReminder").Should().Be(1);
        emailRecorder.Sent.Count(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Fact]
    public async Task BackgroundService_RunsPeriodicallyAndStopsCleanlyOnCancellation()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder(TimeSpan.FromMilliseconds(50));
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driver, $"bg-drv-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kask");
        var passengerToken = await RegisterAsync(factory, passenger, $"bg-pas-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "999BGS" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddHours(-7));

        // Wait briefly for the periodic timer to transition the ride automatically
        var completed = false;
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(50);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            if (entity.Status == ETransportStatus.Completed)
            {
                completed = true;
                break;
            }
        }

        completed.Should().BeTrue();

        // Stop the hosted service cleanly via StopAsync
        var backgroundService = factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();
        await backgroundService.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ParticipantCompleteEndpoint_CompletesRideImmediatelyAndSendsReviewReminders()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bystander = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"pc-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"pc-pas-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        var bystanderToken = await RegisterAsync(factory, bystander, $"pc-bys-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kask");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111PAR" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unauthenticated -> 401; bystander -> 403; before StartAt -> 409
        (await anon.PostAsync($"api/v1/Transports/{match.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await bystander.PostAsync($"api/v1/Transports/{match.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Move StartAt just 10 minutes into the past in DB (well inside 6h grace period)
        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddMinutes(-10));

        // Passenger confirms completion immediately
        var completeResp = await passenger.PostAsync($"api/v1/Transports/{match.Id}/complete", null);
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completed = await completeResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        completed!.Status.Should().Be("Completed");
        completed.CanComplete.Should().BeFalse();
        completed.CanReportNoShow.Should().BeFalse();

        // Both participants receive ReviewReminder notifications & emails immediately
        var driverNotifs = await (await driver.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        var passengerNotifs = await (await passenger.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.Items.Should().ContainSingle(n => n.Type == "ReviewReminder" && n.RelatedTransportId == match.Id);
        passengerNotifs!.Items.Should().ContainSingle(n => n.Type == "ReviewReminder" && n.RelatedTransportId == match.Id);
        emailRecorder.Sent.Where(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal)).Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal)).Should().ContainSingle();

        // Duplicate complete returns 409 Conflict
        (await driver.PostAsync($"api/v1/Transports/{match.Id}/complete", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task NoShowEndpoint_ReportsCounterpartWithinWindow_PreventsAutoCompletion_SuppressesCredit_AndSurfacesModerationSignal()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bystander = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var admin = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"ns-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"ns-pas-{Guid.NewGuid():N}@rideshare.ee";
        var adminEmail = $"ns-adm-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        var bystanderToken = await RegisterAsync(factory, bystander, $"ns-bys-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kask");
        await RegisterAsync(factory, admin, adminEmail, "Admin", "Mod");

        Guid driverId;
        Guid passengerId;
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
            driverId = (await userManager.FindByEmailAsync(driverEmail))!.Id;
            passengerId = (await userManager.FindByEmailAsync(passengerEmail))!.Id;
        }

        var adminLoginResp = await admin.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = adminEmail,
            Password = "Password1!"
        });
        var adminToken = (await adminLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222NSH" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 10m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unauthenticated -> 401; bystander -> 403; before StartAt -> 409
        (await anon.PostAsync($"api/v1/Transports/{match.Id}/no-show", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await bystander.PostAsync($"api/v1/Transports/{match.Id}/no-show", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/no-show", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Move StartAt 25h into the past in DB (outside 24h window) -> 409 Conflict
        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddHours(-25));
        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/no-show", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Move StartAt 8h into the past in DB (inside 24h window, past 6h grace period)
        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddHours(-8));

        // Overlong reason (>300) -> 400
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{match.Id}/no-show", new ReportNoShowRequest { Reason = new string('x', 301) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid no-show report within 24h window -> 200 OK
        var noShowResp = await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/no-show",
            new ReportNoShowRequest { Reason = "  Driver never arrived at pickup point  " });
        noShowResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var noShowMatch = await noShowResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        noShowMatch!.Status.Should().Be("NoShow");
        noShowMatch.NoShowReason.Should().Be("Driver never arrived at pickup point");
        noShowMatch.CanComplete.Should().BeFalse();
        noShowMatch.CanReportNoShow.Should().BeFalse();

        // Background sweep does NOT auto-complete the NoShow ride
        var backgroundService = factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();
        await backgroundService.RunSweepOnceAsync();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            entity.Status.Should().Be(ETransportStatus.NoShow);
        }

        // Completed-ride credit is suppressed; NoShowCount increments for counterpart (driver), not reporter (passenger)
        var driverProfile = await (await passenger.GetAsync($"api/v1/Users/{driverId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        driverProfile!.CompletedRidesCount.Should().Be(0);
        driverProfile.NoShowCount.Should().Be(1);

        var passengerProfile = await (await driver.GetAsync($"api/v1/Users/{passengerId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>();
        passengerProfile!.CompletedRidesCount.Should().Be(0);
        passengerProfile.NoShowCount.Should().Be(0);

        // Moderation signal: Open report + AdminUserModel.NoShowCount
        var reports = await (await admin.GetAsync("api/v1/Admin/reports?status=Open"))
            .Content.ReadFromJsonAsync<PagedResult<ReportModel>>();
        reports!.Items.Should().ContainSingle(r =>
            r.TargetUserId == driverId
            && r.ReporterId == passengerId
            && r.Reason.Contains("Driver never arrived at pickup point", StringComparison.Ordinal));

        var adminUsers = await (await admin.GetAsync($"api/v1/Admin/users?search={Uri.EscapeDataString(driverEmail)}"))
            .Content.ReadFromJsonAsync<PagedResult<AdminUserModel>>();
        adminUsers!.Items.Should().ContainSingle(u => u.Id == driverId && u.NoShowCount == 1);

        // Schedule displays NoShow badge with CanReview=false; Reviews & Chat are blocked
        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s =>
            s.Id == match.Id
            && s.Status == "NoShow"
            && !s.CanReview
            && !s.CanComplete
            && !s.CanReportNoShow);

        (await passenger.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match.Id,
            Rating = 1,
            Comment = "No show"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await passenger.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest
        {
            Content = "Where were you?"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Duplicate no-show returns 409 Conflict
        (await driver.PostAsync($"api/v1/Transports/{match.Id}/no-show", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task BackgroundSweep_WhenFirstRideNotificationSaveFails_IsolatesChangeTracker_CompletesSecondRide_AndRetriesFirstOnNextSweep()
    {
        var emailRecorder = new RecordingEmailSender();
        var interceptor = new FailFirstNotificationBatchSaveInterceptor();
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailRecorder);
                services.AddSingleton<IDbContextOptionsConfiguration<AppDbContext>>(
                    new AddSaveChangesInterceptorConfiguration(interceptor));
            });
        });

        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"iso-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"iso-pas-{Guid.NewGuid():N}@rideshare.ee";
        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        // Create two overdue accepted rides (ride1 departs earlier than ride2)
        var offer1 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111ISO" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match1 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer1!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(factory, offer1.Id, DateTime.UtcNow.AddHours(-10));

        var offer2 = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222ISO" },
            AvailableSeatCount = 2,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match2 = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer2!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match2!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(factory, offer2.Id, DateTime.UtcNow.AddHours(-8));

        // Arm the fault right before the completion sweep
        interceptor.Arm();

        using (var sweepScope = factory.Services.CreateScope())
        {
            var completionService = sweepScope.ServiceProvider.GetRequiredService<Application.Services.IRideCompletionService>();
            var db = sweepScope.ServiceProvider.GetRequiredService<AppDbContext>();

            var count = await completionService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
            count.Should().Be(2);

            // ChangeTracker must not contain any leaked Added notifications from the failed first ride
            db.ChangeTracker.Entries<Domain.Entities.Notification>()
                .Where(e => e.State == EntityState.Added)
                .Should().BeEmpty();
        }

        // After Sweep 1: both rides are Completed, only match2 has ReviewReminder notifications & processed marker
        using (var checkScope = factory.Services.CreateScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity1 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match1.Id);
            var entity2 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match2.Id);

            entity1.Status.Should().Be(ETransportStatus.Completed);
            entity1.ReviewRemindersProcessedAt.Should().BeNull();
            entity1.ReviewRemindersClaimedUntilUtc.Should().BeNull();
            entity2.Status.Should().Be(ETransportStatus.Completed);
            entity2.ReviewRemindersProcessedAt.Should().NotBeNull();
            entity2.ReviewRemindersClaimedUntilUtc.Should().BeNull();

            var remindersAfterFirstSweep = await db.Notifications.AsNoTracking()
                .Where(n => n.Type == ENotificationType.ReviewReminder)
                .ToListAsync();
            remindersAfterFirstSweep.Should().HaveCount(2);
            remindersAfterFirstSweep.Should().OnlyContain(n => n.RelatedTransportId == match2.Id);
        }

        // Sweep 2 retries match1's pending review reminders cleanly without duplicating match2's reminders
        using (var retryScope = factory.Services.CreateScope())
        {
            var completionService = retryScope.ServiceProvider.GetRequiredService<Application.Services.IRideCompletionService>();
            var retryCount = await completionService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
            retryCount.Should().Be(0);
        }

        using (var finalScope = factory.Services.CreateScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity1 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match1.Id);
            entity1.ReviewRemindersProcessedAt.Should().NotBeNull();
            entity1.ReviewRemindersClaimedUntilUtc.Should().BeNull();

            var allReminders = await db.Notifications.AsNoTracking()
                .Where(n => n.Type == ENotificationType.ReviewReminder)
                .ToListAsync();
            allReminders.Count(n => n.RelatedTransportId == match1.Id).Should().Be(2);
            allReminders.Count(n => n.RelatedTransportId == match2.Id).Should().Be(2);
        }

        emailRecorder.Sent.Count(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(2);
        emailRecorder.Sent.Count(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(2);
    }

    [Fact]
    public async Task ParticipantCompleteEndpoint_AndConcurrentBackgroundRetrySweep_EmitAtMostOneReviewReminderAndEmailPerParticipant()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"race-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"race-pas-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "777RAC" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddMinutes(-10));

        // Pause CompleteAsync mid-reminder delivery (after Status=Completed commit, before ReviewRemindersProcessedAt is set)
        var (enteredEmailSend, releaseEmailSend) = emailRecorder.ArmNextReviewReminderGate();
        var completeTask = passenger.PostAsync($"api/v1/Transports/{match.Id}/complete", null);
        await enteredEmailSend;

        // Overlap RetryPendingReviewRemindersAsync from a separate DI scope while CompleteAsync is in-flight
        using (var sweepScope = factory.Services.CreateScope())
        {
            var completionService = sweepScope.ServiceProvider.GetRequiredService<Application.Services.IRideCompletionService>();
            var swept = await completionService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
            swept.Should().Be(0);
        }

        releaseEmailSend.SetResult();
        var completeResp = await completeTask;
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            entity.Status.Should().Be(ETransportStatus.Completed);
            entity.ReviewRemindersProcessedAt.Should().NotBeNull();
            entity.ReviewRemindersClaimedUntilUtc.Should().BeNull();

            var notifications = await db.Notifications.AsNoTracking()
                .Where(n => n.Type == ENotificationType.ReviewReminder && n.RelatedTransportId == match.Id)
                .ToListAsync();
            notifications.Should().HaveCount(2);
            notifications.Select(n => n.UserId).Should().OnlyHaveUniqueItems();
        }

        emailRecorder.Sent.Count(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(1);
        emailRecorder.Sent.Count(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentBackgroundSweeps_OnUnclaimedCompletedRide_EmitAtMostOneReviewReminderAndEmailPerParticipant()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"swp-drv-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"swp-pas-{Guid.NewGuid():N}@rideshare.ee";

        var driverToken = await RegisterAsync(factory, driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "Liis", "Lepp");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "888SWP" },
            AvailableSeatCount = 2,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await BackdateOfferAsync(factory, offer.Id, DateTime.UtcNow.AddMinutes(-10));

        // Put the match into Completed with unclaimed pending reminders (simulating a post-failure retry state)
        using (var setupScope = factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == match.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        var (enteredEmailSend, releaseEmailSend) = emailRecorder.ArmNextReviewReminderGate();
        var sweep1Task = Task.Run(async () =>
        {
            using var scope1 = factory.Services.CreateScope();
            var service1 = scope1.ServiceProvider.GetRequiredService<Application.Services.IRideCompletionService>();
            await service1.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
        });

        await enteredEmailSend;

        // Run second concurrent sweep from a separate DI scope while Sweep 1 is mid-delivery
        using (var scope2 = factory.Services.CreateScope())
        {
            var service2 = scope2.ServiceProvider.GetRequiredService<Application.Services.IRideCompletionService>();
            await service2.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100);
        }

        releaseEmailSend.SetResult();
        await sweep1Task;

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
            entity.ReviewRemindersProcessedAt.Should().NotBeNull();
            entity.ReviewRemindersClaimedUntilUtc.Should().BeNull();

            var notifications = await db.Notifications.AsNoTracking()
                .Where(n => n.Type == ENotificationType.ReviewReminder && n.RelatedTransportId == match.Id)
                .ToListAsync();
            notifications.Should().HaveCount(2);
            notifications.Select(n => n.UserId).Should().OnlyHaveUniqueItems();
        }

        emailRecorder.Sent.Count(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(1);
        emailRecorder.Sent.Count(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().Be(1);
    }

    private sealed class AddSaveChangesInterceptorConfiguration(IInterceptor interceptor)
        : IDbContextOptionsConfiguration<AppDbContext>
    {
        public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.AddInterceptors(interceptor);
    }

    private sealed class FailFirstNotificationBatchSaveInterceptor : SaveChangesInterceptor
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context != null
                && eventData.Context.ChangeTracker.Entries<Domain.Entities.Notification>().Any(e => e.State == EntityState.Added)
                && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
            {
                throw new DbUpdateException("Simulated transient notification save failure.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task BackgroundSweep_ExpiresSubmittedMatchesAtPreDepartureCutoff_WithLocalizedNotifications()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerEt = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerEn = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverToken = await RegisterAsync(factory, driver, $"cut-drv-{Guid.NewGuid():N}@rideshare.ee", "Marten", "Mägi");
        var etEmail = $"cut-et-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEtToken = await RegisterAsync(factory, passengerEt, etEmail, "Liis", "Lepp");
        var passengerEnToken = await RegisterAsync(factory, passengerEn, $"cut-en-{Guid.NewGuid():N}@rideshare.ee", "John", "Doe");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerEt.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerEtToken);
        passengerEn.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerEnToken);

        using (var localeScope = factory.Services.CreateScope())
        {
            var db = localeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var etUser = await db.Users.SingleAsync(u => u.Email == etEmail);
            etUser.PreferredLocale = "et";
            await db.SaveChangesAsync();
        }

        // Offer 1: created in future, then moved to +45m (within 60m pre-departure cutoff -> should expire!)
        var cutoffOffer = (await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111CUT" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var etMatch = (await (await passengerEt.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{cutoffOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 12m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Offer 2: +2h out (outside 60m cutoff -> stays Submitted)
        var futureOffer = (await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "222CUT" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var enMatch = (await (await passengerEn.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{futureOffer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 10m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;

        await BackdateOfferAsync(factory, cutoffOffer.Id, DateTime.UtcNow.AddMinutes(45));

        var backgroundService = factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();

        var expiredCount = await backgroundService.RunSweepOnceAsync();
        expiredCount.Should().Be(1);

        var etMatchAfter = await (await passengerEt.GetAsync($"api/v1/Transports/{etMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        etMatchAfter!.Status.Should().Be("Expired");
        etMatchAfter.DecisionCutoffAtUtc.Should().BeNull();

        var enMatchAfter = await (await passengerEn.GetAsync($"api/v1/Transports/{enMatch.Id}"))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        enMatchAfter!.Status.Should().Be("Submitted");
        enMatchAfter.DecisionCutoffAtUtc.Should().NotBeNull();

        var etNotifs = await (await passengerEt.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        var etExpiredNotif = etNotifs!.Items.Should().ContainSingle(n =>
            n.Type == "RideUpdated" && n.RelatedTransportId == etMatch.Id).Subject;
        etExpiredNotif.Title.Should().Contain("Kohasoov aegus");
        etExpiredNotif.Body.Should().Contain("enne väljumist");

        // Second sweep is idempotent
        (await backgroundService.RunSweepOnceAsync()).Should().Be(0);
    }
}