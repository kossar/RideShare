using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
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
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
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
            Firstname = firstName,
            Lastname = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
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

        var driverToken = await RegisterAsync(driver, driverEmail, "Marten", "Mägi");
        var passengerToken = await RegisterAsync(passenger, passengerEmail, "Liis", "Lepp");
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

        // Move departure 8 hours into the past
        overdueOffer.StartAt = DateTime.UtcNow.AddHours(-8);
        (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{overdueOffer.Id}", overdueOffer))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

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

        recentNeed.StartAt = DateTime.UtcNow.AddHours(-2);
        (await passenger.PutAsJsonAsync($"api/v1/TransportNeeds/{recentNeed.Id}", recentNeed))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 3. Overdue Submitted ride (not accepted -> should stay Submitted)
        var submittedOfferResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Tallinna mnt 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333CMP" },
            AvailableSeatCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        });
        var submittedOffer = await submittedOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        var submittedMatch = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{submittedOffer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        submittedOffer.StartAt = DateTime.UtcNow.AddHours(-10);
        (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{submittedOffer.Id}", submittedOffer))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Execute background sweep
        var backgroundService = factory.Services.GetServices<IHostedService>()
            .OfType<RideCompletionBackgroundService>()
            .Single();

        var firstSweepCount = await backgroundService.RunSweepOnceAsync();
        firstSweepCount.Should().Be(1);

        // Verify database statuses
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var overdueEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == overdueMatch.Id);
            var recentEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == recentMatch.Id);
            var submittedEntity = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == submittedMatch!.Id);

            overdueEntity.Status.Should().Be(ETransportStatus.Completed);
            recentEntity.Status.Should().Be(ETransportStatus.Accepted);
            submittedEntity.Status.Should().Be(ETransportStatus.Submitted);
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

        // Verify review reminder emails were enqueued for both participants
        emailRecorder.Sent.Where(e => e.ToEmail == driverEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == passengerEmail && e.Subject.Contains("Rate your ride", StringComparison.Ordinal))
            .Should().ContainSingle();

        // Schedule reflects Completed status and CanReview=true
        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule?includePast=true"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s =>
            s.Id == overdueMatch.Id
            && s.Status == "Completed"
            && s.CanReview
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

        var driverToken = await RegisterAsync(driver, $"bg-drv-{Guid.NewGuid():N}@rideshare.ee", "Kalle", "Kask");
        var passengerToken = await RegisterAsync(passenger, $"bg-pas-{Guid.NewGuid():N}@rideshare.ee", "Mari", "Mets");
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var offer = await (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "999BGS" },
            AvailableSeatCount = 2,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(2)
        })).Content.ReadFromJsonAsync<TransportOfferModel>();

        var match = await (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 14m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driver.PostAsync($"api/v1/Transports/{match!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        offer.StartAt = DateTime.UtcNow.AddHours(-7);
        (await driver.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", offer))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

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
}