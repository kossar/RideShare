using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class NotificationIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public NotificationIntegrationTests(RideShareWebApplicationFactory factory)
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

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender EmailSender) CreateFactoryWithEmailRecorder()
    {
        var recorder = new RecordingEmailSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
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
        string phone,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = firstName,
            Lastname = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task RideEvents_CreateNotificationsAndSendEmails_WithReadAndIdorEnforcement()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bystander = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerEmail = $"np-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"nd-{Guid.NewGuid():N}@rideshare.ee";
        var bystanderEmail = $"nb-{Guid.NewGuid():N}@rideshare.ee";

        var passengerToken = await RegisterAsync(passenger, passengerEmail, "+372 5300 0001", "Laura", "Lepp");
        var driverToken = await RegisterAsync(driver, driverEmail, "+372 5300 0002", "Marten", "Mägi");
        var bystanderToken = await RegisterAsync(bystander, bystanderEmail, "+372 5300 0003", "Oskar", "Oja");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        // Unauthenticated requests rejected with 401
        (await anon.GetAsync("api/v1/Notifications")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsync($"api/v1/Notifications/{Guid.NewGuid()}/read", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsync("api/v1/Notifications/read-all", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Passenger creates a ride need
        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // 1. Driver submits an offer -> notifies passenger + sends email
        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "321DEF" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 2. Driver sends a chat message -> notifies passenger + sends email
        (await driver.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest
        {
            Content = "Tere, kas kell 10 sobib?"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Passenger has 2 unread notifications
        var passengerNotifs = await (await passenger.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        passengerNotifs.Should().NotBeNull();
        passengerNotifs!.UnreadCount.Should().Be(2);
        passengerNotifs.Items.Should().HaveCount(2);
        passengerNotifs.Items.Select(n => n.Type).Should().Contain("OfferReceived").And.Contain("ChatMessageReceived");

        // Emails were triggered for passenger (excluding registration verification email)
        emailRecorder.Sent.Where(e => e.ToEmail == passengerEmail && !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal)).Should().HaveCount(2);

        // Bystander cannot read/mark passenger's notification (403 Forbidden)
        var targetNotifId = passengerNotifs.Items[0].Id;
        (await bystander.PostAsync($"api/v1/Notifications/{targetNotifId}/read", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        // Unknown notification ID returns 404
        (await passenger.PostAsync($"api/v1/Notifications/{Guid.NewGuid()}/read", null)).StatusCode
            .Should().Be(HttpStatusCode.NotFound);

        // Passenger marks one notification as read
        var markOneResp = await passenger.PostAsync($"api/v1/Notifications/{targetNotifId}/read", null);
        markOneResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var markedNotif = await markOneResp.Content.ReadFromJsonAsync<NotificationModel>();
        markedNotif!.IsRead.Should().BeTrue();
        markedNotif.ReadAt.Should().NotBeNull();

        var afterOne = await (await passenger.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        afterOne!.UnreadCount.Should().Be(1);

        // Passenger marks all remaining notifications as read
        var markAllResp = await passenger.PostAsync("api/v1/Notifications/read-all", null);
        markAllResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var markAllData = await markAllResp.Content.ReadFromJsonAsync<MarkAllReadResponse>();
        markAllData!.MarkedCount.Should().Be(1);

        var afterAll = await (await passenger.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        afterAll!.UnreadCount.Should().Be(0);

        // 3. Passenger accepts the offer -> notifies driver + sends email
        (await passenger.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        // 4. Passenger cancels the accepted match with a reason -> notifies driver + sends email containing reason
        const string cancellationReason = "Flight was delayed until tomorrow";
        (await passenger.PostAsJsonAsync(
            $"api/v1/Transports/{match.Id}/cancel",
            new CancelTransportRequest { Reason = cancellationReason })).StatusCode
            .Should().Be(HttpStatusCode.OK);

        var driverNotifs = await (await driver.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.UnreadCount.Should().Be(2);
        driverNotifs.Items.Select(n => n.Type).Should().Contain("MatchAccepted").And.Contain("MatchCancelled");
        driverNotifs.Items.First(n => n.Type == "MatchCancelled").Body.Should().Contain(cancellationReason);

        var driverNonVerifyEmails = emailRecorder.Sent
            .Where(e => e.ToEmail == driverEmail && !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            .ToList();
        driverNonVerifyEmails.Should().HaveCount(2);
        driverNonVerifyEmails.Should().Contain(e => e.Body.Contains(cancellationReason, StringComparison.Ordinal));
    }
}