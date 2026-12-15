using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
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
        WebApplicationFactory<Program> factory,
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
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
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

        var passengerToken = await RegisterAsync(factory, passenger, passengerEmail, "+372 5300 0001", "Laura", "Lepp");
        var driverToken = await RegisterAsync(factory, driver, driverEmail, "+372 5300 0002", "Marten", "Mägi");
        var bystanderToken = await RegisterAsync(factory, bystander, bystanderEmail, "+372 5300 0003", "Oskar", "Oja");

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

    [Fact]
    public async Task Notifications_PaginationAndUnreadOnlyFilter_RespectPageBoundariesAndTotalCount()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerToken = await RegisterAsync(factory, passenger, $"np-page-{Guid.NewGuid():N}@rideshare.ee", "+372 5310 0001", "Laura", "Lepp");
        var driverToken = await RegisterAsync(factory, driver, $"nd-page-{Guid.NewGuid():N}@rideshare.ee", "+372 5310 0002", "Marten", "Mägi");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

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

        // 1 notification: OfferReceived
        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "321DEF" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 4 more notifications via chat messages -> 5 total notifications for passenger
        for (var i = 1; i <= 4; i++)
        {
            await Task.Delay(15);
            (await driver.PostAsJsonAsync($"api/v1/Transports/{match!.Id}/messages", new SendChatMessageRequest
            {
                Content = $"Ping {i}"
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Page 1 (pageSize=2) of all 5 notifications
        var page1 = await (await passenger.GetAsync("api/v1/Notifications?page=1&pageSize=2"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        page1.Should().NotBeNull();
        page1!.Page.Should().Be(1);
        page1.PageSize.Should().Be(2);
        page1.TotalCount.Should().Be(5);
        page1.TotalPages.Should().Be(3);
        page1.HasMore.Should().BeTrue();
        page1.UnreadCount.Should().Be(5);
        page1.Items.Should().HaveCount(2);

        // Page 2 & 3
        var page2 = await (await passenger.GetAsync("api/v1/Notifications?page=2&pageSize=2"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        page2!.HasMore.Should().BeTrue();
        page2.Items.Should().HaveCount(2);

        var page3 = await (await passenger.GetAsync("api/v1/Notifications?page=3&pageSize=2"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        page3!.HasMore.Should().BeFalse();
        page3.Items.Should().ContainSingle();

        var allPagedIds = page1.Items.Concat(page2.Items).Concat(page3.Items).Select(x => x.Id).ToList();
        allPagedIds.Should().HaveCount(5).And.OnlyHaveUniqueItems();

        // Mark 2 notifications as read -> 3 unread remain
        (await passenger.PostAsync($"api/v1/Notifications/{page1.Items[0].Id}/read", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passenger.PostAsync($"api/v1/Notifications/{page2.Items[0].Id}/read", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // unreadOnly=true paginates only the 3 unread items while reporting TotalCount=3 and UnreadCount=3
        var unreadPage1 = await (await passenger.GetAsync("api/v1/Notifications?page=1&pageSize=2&unreadOnly=true"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        unreadPage1!.TotalCount.Should().Be(3);
        unreadPage1.TotalPages.Should().Be(2);
        unreadPage1.HasMore.Should().BeTrue();
        unreadPage1.UnreadCount.Should().Be(3);
        unreadPage1.Items.Should().HaveCount(2).And.OnlyContain(n => !n.IsRead);

        var unreadPage2 = await (await passenger.GetAsync("api/v1/Notifications?page=2&pageSize=2&unreadOnly=true"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        unreadPage2!.HasMore.Should().BeFalse();
        unreadPage2.Items.Should().ContainSingle().Which.IsRead.Should().BeFalse();
        unreadPage1.Items.Concat(unreadPage2.Items).Select(n => n.Id).Should().OnlyHaveUniqueItems();

        // Oversized pageSize clamps to 100 and overflow page returns empty with TotalCount intact
        var overflow = await (await passenger.GetAsync("api/v1/Notifications?page=2147483647&pageSize=500"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        overflow!.PageSize.Should().Be(100);
        overflow.TotalCount.Should().Be(5);
        overflow.HasMore.Should().BeFalse();
        overflow.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task TransportAndChatMutations_WhenInAppNotificationSaveFails_DoNotReturnPostCommit500()
    {
        var interceptor = new AlwaysFailNotificationSaveInterceptor();
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IDbContextOptionsConfiguration<AppDbContext>>(
                    new AddSaveChangesInterceptorConfiguration(interceptor));
            });
        });

        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerToken = await RegisterAsync(factory, passenger, $"nf-pas-{Guid.NewGuid():N}@rideshare.ee", "+372 5320 0001", "Laura", "Lepp");
        var driverToken = await RegisterAsync(factory, driver, $"nf-drv-{Guid.NewGuid():N}@rideshare.ee", "+372 5320 0002", "Marten", "Mägi");
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "555NTF" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        interceptor.FailNotifications = true;

        // 1. Seat request commits and returns 201 even when Notification save fails
        var reqResp = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 12m
        });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        match.Should().NotBeNull();
        match!.Status.Should().Be("Submitted");

        // 2. Accept commits and returns 200 even when Notification save fails
        var acceptResp = await driver.PostAsync($"api/v1/Transports/{match.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        accepted!.Status.Should().Be("Accepted");

        // 3. Chat message commits and returns 201 even when Notification save fails
        var msgResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{match.Id}/messages", new SendChatMessageRequest
        {
            Content = "Meeting at Viru?"
        });
        msgResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var msg = await msgResp.Content.ReadFromJsonAsync<ChatMessageModel>();
        msg!.Content.Should().Be("Meeting at Viru?");

        // Verify primary data persisted and no Notification entities were written
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var dbMatch = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == match.Id);
        dbMatch.Status.Should().Be(ETransportStatus.Accepted);
        var dbMessages = await db.ChatMessages.AsNoTracking().Where(m => m.TransportId == match.Id).ToListAsync();
        dbMessages.Should().ContainSingle(m => m.Content == "Meeting at Viru?");
        var dbNotifications = await db.Notifications.AsNoTracking()
            .Where(n => n.RelatedTransportId == match.Id)
            .ToListAsync();
        dbNotifications.Should().BeEmpty();
    }

    private sealed class AddSaveChangesInterceptorConfiguration(IInterceptor interceptor)
        : IDbContextOptionsConfiguration<AppDbContext>
    {
        public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.AddInterceptors(interceptor);
    }

    private sealed class AlwaysFailNotificationSaveInterceptor : SaveChangesInterceptor
    {
        public bool FailNotifications { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (FailNotifications
                && eventData.Context != null
                && eventData.Context.ChangeTracker.Entries<Notification>().Any(e => e.State == EntityState.Added))
            {
                throw new DbUpdateException("Simulated transient notification save failure.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}