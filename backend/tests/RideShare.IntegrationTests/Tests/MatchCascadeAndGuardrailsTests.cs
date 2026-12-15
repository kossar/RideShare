using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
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

public class MatchCascadeAndGuardrailsTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public MatchCascadeAndGuardrailsTests(RideShareWebApplicationFactory factory)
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

    private static async Task<(string Token, Guid UserId)> RegisterAsync(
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
            LastName = lastName,
            PhoneNumber = "+372 5550 0000"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        var parsed = handler.ReadJwtToken(jwt!.Token);
        var userId = Guid.Parse(parsed.Claims.First(c => c.Type == System.Security.Claims.ClaimTypes.NameIdentifier).Value);
        return (jwt.Token, userId);
    }

    private static async Task<string> CreateAdminAndLoginAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email)
    {
        await RegisterAsync(factory, client, email, "Admin", "Mod");

        using (var scope = factory.Services.CreateScope())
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

    private static CreateUpdateTransportOfferModel BuildOfferRequest(
        int seats = 3,
        decimal price = 15m,
        DateTime? startAt = null) => new()
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = seats,
            Price = price,
            AcceptedPaymentMethods = price > 0 ? ["Cash"] : null,
            IsAd = true,
            Description = "Test ride offer",
            StartAt = startAt ?? DateTime.UtcNow.AddDays(5)
        };

    private static CreateUpdateTransportNeedModel BuildNeedRequest(
        int persons = 1,
        decimal price = 12m,
        DateTime? startAt = null) => new()
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Solaris 1" },
            PersonCount = persons,
            Price = price,
            IsAd = true,
            Description = "Test ride need",
            StartAt = startAt ?? DateTime.UtcNow.AddDays(6)
        };

    [Fact]
    public async Task DeletingOfferAndNeed_AndAdminHideAd_CancelActiveMatchesAndNotifyCounterparts()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger1Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var p1Email = $"p1-{Guid.NewGuid():N}@rideshare.ee";
        var p2Email = $"p2-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"drv-{Guid.NewGuid():N}@rideshare.ee";

        var (driverToken, _) = await RegisterAsync(factory, driverClient, driverEmail, "Jaan", "Tamm");
        var (p1Token, _) = await RegisterAsync(factory, passenger1Client, p1Email, "Kati", "Kask");
        var (p2Token, _) = await RegisterAsync(factory, passenger2Client, p2Email, "Mari", "Mets");
        var adminToken = await CreateAdminAndLoginAsync(factory, adminClient, $"adm-{Guid.NewGuid():N}@rideshare.ee");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Driver creates an offer; P1 is Accepted, P2 is Submitted
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest(seats: 3));
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var req1 = await (await passenger1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var req2 = await (await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driverClient.PostAsync($"api/v1/Transports/{req1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify ActiveMatchCount on offer detail for owner vs non-owner
        var ownerView = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}")).Content.ReadFromJsonAsync<TransportOfferModel>();
        ownerView!.ActiveMatchCount.Should().Be(2);
        var nonOwnerView = await (await passenger1Client.GetAsync($"api/v1/TransportOffers/{offer.Id}")).Content.ReadFromJsonAsync<TransportOfferModel>();
        nonOwnerView!.ActiveMatchCount.Should().Be(0);

        // Driver deletes offer -> both matches cancelled in DB, schedules cleared, and both passengers notified in-app + email
        (await driverClient.DeleteAsync($"api/v1/TransportOffers/{offer.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m1 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == req1.Id);
            var m2 = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == req2!.Id);
            m1.Status.Should().Be(ETransportStatus.Cancelled);
            m2.Status.Should().Be(ETransportStatus.Cancelled);
        }

        var p1Notifs = await (await passenger1Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        var p2Notifs = await (await passenger2Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        p1Notifs!.Items.Should().Contain(n => n.Type == "MatchCancelled" && n.RelatedTransportId == req1.Id);
        p2Notifs!.Items.Should().Contain(n => n.Type == "MatchCancelled" && n.RelatedTransportId == req2!.Id);

        emailRecorder.Sent.Where(e => e.ToEmail == p1Email && e.Subject.Contains("Ride match cancelled", StringComparison.Ordinal)).Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == p2Email && e.Subject.Contains("Ride match cancelled", StringComparison.Ordinal)).Should().ContainSingle();

        // Passenger 1 creates a Need, Driver submits an offer, Admin hides the Need -> Driver gets MatchCancelled
        var needResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest());
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerForNeedResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "999AAA" },
            AvailableSeatCount = 2,
            Price = 12m
        });
        offerForNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var needMatch = await offerForNeedResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        (await adminClient.DeleteAsync($"api/v1/Admin/ads/Need/{need.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == needMatch!.Id);
            m.Status.Should().Be(ETransportStatus.Cancelled);
        }

        var driverNotifs = await (await driverClient.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifs!.Items.Should().Contain(n => n.Type == "MatchCancelled" && n.RelatedTransportId == needMatch!.Id);
        emailRecorder.Sent.Where(e => e.ToEmail == driverEmail && e.Subject.Contains("Ride match cancelled", StringComparison.Ordinal)).Should().ContainSingle();

        // Passenger 2 creates a Need, Driver submits an offer, Passenger 2 deletes the Need -> Driver gets MatchCancelled
        var need2 = await (await passenger2Client.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest())).Content.ReadFromJsonAsync<TransportNeedModel>();
        var need2Match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "999AAA" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passenger2Client.DeleteAsync($"api/v1/TransportNeeds/{need2.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m = await db.Transports.AsNoTracking().SingleAsync(t => t.Id == need2Match!.Id);
            m.Status.Should().Be(ETransportStatus.Cancelled);
        }

        var driverNotifsAfterNeedDelete = await (await driverClient.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        driverNotifsAfterNeedDelete!.Items.Should().Contain(n => n.Type == "MatchCancelled" && n.RelatedTransportId == need2Match!.Id);
    }

    [Fact]
    public async Task UpdateOffer_EnforcesSeatReduction409Guardrail_AndNotifiesActiveCounterpartsOnMaterialChanges()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var p1Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var p2Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var p3DeclinedClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var p1Email = $"sp1-{Guid.NewGuid():N}@rideshare.ee";
        var p2Email = $"sp2-{Guid.NewGuid():N}@rideshare.ee";
        var p3Email = $"sp3-{Guid.NewGuid():N}@rideshare.ee";

        var (driverToken, _) = await RegisterAsync(factory, driverClient, $"sdrv-{Guid.NewGuid():N}@rideshare.ee", "Driver", "One");
        var (p1Token, _) = await RegisterAsync(factory, p1Client, p1Email, "Accepted", "Rider");
        var (p2Token, _) = await RegisterAsync(factory, p2Client, p2Email, "Pending", "Rider");
        var (p3Token, _) = await RegisterAsync(factory, p3DeclinedClient, p3Email, "Declined", "Rider");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        p1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        p2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        p3DeclinedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var offer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest(seats: 3, price: 15m)))
            .Content.ReadFromJsonAsync<TransportOfferModel>();

        // P1 requests 2 seats -> Accepted; P2 requests 1 seat -> Submitted; P3 requests 1 seat -> Declined
        var m1 = await (await p1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer!.Id}", new RequestForOfferRequest { PersonCount = 2, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m2 = await (await p2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();
        var m3 = await (await p3DeclinedClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 15m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driverClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await driverClient.PostAsync($"api/v1/Transports/{m3!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Reducing AvailableSeatCount from 3 to 1 (below 2 accepted seats) -> 409 Conflict
        var fetched = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer.Id}")).Content.ReadFromJsonAsync<TransportOfferModel>();
        fetched!.AvailableSeatCount = 1;
        var conflictResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", fetched);
        conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await conflictResp.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(409);

        // Reducing AvailableSeatCount to 2 (equal to accepted seats) with only description change -> 204, no RideUpdated notification
        fetched.AvailableSeatCount = 2;
        fetched.Description = "Updated non-material notes";
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", fetched)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var p1NotifsBefore = await (await p1Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        p1NotifsBefore!.Items.Should().NotContain(n => n.Type == "RideUpdated");

        // Material change (Price + StartAt + Vehicle) -> notifies active Accepted (P1) and Submitted (P2), NOT Declined (P3)
        fetched.Price = 18m;
        fetched.StartAt = fetched.StartAt.AddHours(2);
        fetched.Vehicle!.Number = "888XYZ";
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{offer.Id}", fetched)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var p1NotifsAfter = await (await p1Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        var p2NotifsAfter = await (await p2Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        var p3NotifsAfter = await (await p3DeclinedClient.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();

        p1NotifsAfter!.Items.Should().Contain(n => n.Type == "RideUpdated" && n.RelatedTransportId == m1.Id);
        p2NotifsAfter!.Items.Should().Contain(n => n.Type == "RideUpdated" && n.RelatedTransportId == m2!.Id);
        p3NotifsAfter!.Items.Should().NotContain(n => n.Type == "RideUpdated");

        emailRecorder.Sent.Where(e => e.ToEmail == p1Email && e.Subject.Contains("Ride details updated", StringComparison.Ordinal)).Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == p2Email && e.Subject.Contains("Ride details updated", StringComparison.Ordinal)).Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == p3Email && e.Subject.Contains("Ride details updated", StringComparison.Ordinal)).Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateNeed_EnforcesAcceptedOfferCapacity409Guardrail_AndNotifiesActiveCounterpartsOnMaterialChanges()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var d1Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var d2Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var d1Email = $"nd1-{Guid.NewGuid():N}@rideshare.ee";
        var d2Email = $"nd2-{Guid.NewGuid():N}@rideshare.ee";

        var (passengerToken, _) = await RegisterAsync(factory, passengerClient, $"npas-{Guid.NewGuid():N}@rideshare.ee", "Need", "Passenger");
        var (d1Token, _) = await RegisterAsync(factory, d1Client, d1Email, "Accepted", "Driver");
        var (d2Token, _) = await RegisterAsync(factory, d2Client, d2Email, "Declined", "Driver");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        d1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", d1Token);
        d2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", d2Token);

        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest(persons: 2, price: 12m)))
            .Content.ReadFromJsonAsync<TransportNeedModel>();

        var m1 = await (await d1Client.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var m2 = await (await d2Client.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "222BBB" },
            AvailableSeatCount = 4,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await passengerClient.PostAsync($"api/v1/Transports/{m1!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passengerClient.PostAsync($"api/v1/Transports/{m2!.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Increasing PersonCount from 2 to 4 (exceeding accepted offer's 3 seats) -> 409 Conflict
        var fetched = await (await passengerClient.GetAsync($"api/v1/TransportNeeds/{need.Id}")).Content.ReadFromJsonAsync<TransportNeedModel>();
        fetched!.PersonCount = 4;
        var conflictResp = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", fetched);
        conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await conflictResp.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(409);

        var afterConflict = await (await passengerClient.GetAsync($"api/v1/TransportNeeds/{need.Id}")).Content.ReadFromJsonAsync<TransportNeedModel>();
        afterConflict!.PersonCount.Should().Be(2);

        // Increasing PersonCount to 3 (within accepted offer's 3 seats) -> 204 NoContent and notifies accepted driver
        fetched.PersonCount = 3;
        (await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", fetched)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var d1Notifs = await (await d1Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        var d2Notifs = await (await d2Client.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        d1Notifs!.Items.Should().Contain(n => n.Type == "RideUpdated" && n.RelatedTransportId == m1.Id);
        d2Notifs!.Items.Should().NotContain(n => n.Type == "RideUpdated");
        emailRecorder.Sent.Where(e => e.ToEmail == d1Email && e.Subject.Contains("Ride details updated", StringComparison.Ordinal)).Should().ContainSingle();
        emailRecorder.Sent.Where(e => e.ToEmail == d2Email && e.Subject.Contains("Ride details updated", StringComparison.Ordinal)).Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateOfferAndNeed_RejectDepartedCompletedNoShowListingsAndPastStartAt()
    {
        var timeProvider = new MutableTimeProvider();
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(timeProvider);
            });
        });

        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var (driverToken, _) = await RegisterAsync(factory, driverClient, $"grd-drv-{Guid.NewGuid():N}@rideshare.ee", "Guard", "Driver");
        var (passengerToken, _) = await RegisterAsync(factory, passengerClient, $"grd-pas-{Guid.NewGuid():N}@rideshare.ee", "Guard", "Passenger");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var baseNow = DateTime.UtcNow;
        timeProvider.SetUtcNow(baseNow);

        // 1. Active offer & need: backdating StartAt to past or exact current time -> 400 ValidationProblemDetails
        var activeOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest(startAt: baseNow.AddHours(4))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var activeNeed = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest(startAt: baseNow.AddHours(4))))
            .Content.ReadFromJsonAsync<TransportNeedModel>();

        activeOffer!.StartAt = baseNow.AddMinutes(-5);
        var backdateOfferResp = await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{activeOffer.Id}", activeOffer);
        backdateOfferResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await backdateOfferResp.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Status.Should().Be(400);

        activeNeed!.StartAt = baseNow;
        var boundaryNeedResp = await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{activeNeed.Id}", activeNeed);
        boundaryNeedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await boundaryNeedResp.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Status.Should().Be(400);

        // 2. Listing with Completed match (even if StartAt is still in future relative to request) -> 409 Conflict
        var completedOffer = await (await driverClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest(startAt: baseNow.AddHours(6))))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var completedMatch = await (await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{completedOffer!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await driverClient.PostAsync($"api/v1/Transports/{completedMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var noShowNeed = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest(startAt: baseNow.AddHours(9))))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var noShowMatch = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{noShowNeed!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "333CCC" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        (await passengerClient.PostAsync($"api/v1/Transports/{noShowMatch!.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var t1 = await db.Transports.SingleAsync(t => t.Id == completedMatch.Id);
            t1.Complete();
            var t2 = await db.Transports.SingleAsync(t => t.Id == noShowMatch.Id);
            t2.ReportNoShow(noShowNeed.UserId, baseNow);
            await db.SaveChangesAsync();
        }

        completedOffer.Price = 99m;
        completedOffer.StartAt = baseNow.AddDays(2);
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{completedOffer.Id}", completedOffer))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        noShowNeed.Price = 99m;
        noShowNeed.StartAt = baseNow.AddDays(2);
        (await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{noShowNeed.Id}", noShowNeed))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Departed listing (existing.StartAt <= utcNow) -> 409 Conflict even when moving StartAt to future or keeping past
        timeProvider.SetUtcNow(baseNow.AddHours(4));

        activeOffer.Price = 42m;
        activeOffer.StartAt = baseNow.AddDays(3);
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{activeOffer.Id}", activeOffer))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        activeNeed.Price = 42m;
        (await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{activeNeed.Id}", activeNeed))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        timeProvider.SetUtcNow(baseNow.AddHours(5));
        (await driverClient.PutAsJsonAsync($"api/v1/TransportOffers/{activeOffer.Id}", activeOffer))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{activeNeed.Id}", activeNeed))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTime utcNow) =>
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), TimeSpan.Zero);
    }

    [Fact]
    public async Task DeleteAccountAndAdminLockUser_HideFutureAds_CancelUpcomingMatches_AndRejectInactiveOwners()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var userAClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var userBClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var userCClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var emailA = $"ua-{Guid.NewGuid():N}@rideshare.ee";
        var emailB = $"ub-{Guid.NewGuid():N}@rideshare.ee";
        var emailC = $"uc-{Guid.NewGuid():N}@rideshare.ee";

        var (tokenA, userIdA) = await RegisterAsync(factory, userAClient, emailA, "User", "Alpha");
        var (tokenB, userIdB) = await RegisterAsync(factory, userBClient, emailB, "User", "Beta");
        var (tokenC, _) = await RegisterAsync(factory, userCClient, emailC, "User", "Gamma");
        var adminToken = await CreateAdminAndLoginAsync(factory, adminClient, $"adm2-{Guid.NewGuid():N}@rideshare.ee");

        userAClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        userBClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        userCClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenC);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // User A creates a future offer; User C requests a seat on it
        var offerA = await (await userAClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest()))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var matchAC = await (await userCClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerA!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // User C creates a future need; User A submits an offer on it
        var needC = await (await userCClient.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest()))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        var matchCA = await (await userAClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{needC!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "555AAA" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        // Check User A's Profile UpcomingMatchCount before deletion
        var profileA = await (await userAClient.GetAsync("api/v1/Account/Profile")).Content.ReadFromJsonAsync<UserProfile>();
        profileA!.UpcomingMatchCount.Should().Be(2);

        // User A deletes their account -> User A's future offer hidden, both upcoming matches cancelled, User C notified twice
        (await userAClient.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var publicOffersAfterDelete = await (await userCClient.GetAsync("api/v1/TransportOffers")).Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicOffersAfterDelete!.Items.Should().NotContain(ad => ad.Id == offerA.Id);
        (await userCClient.GetAsync($"api/v1/TransportOffers/{offerA.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Transports.AsNoTracking().SingleAsync(t => t.Id == matchAC!.Id)).Status.Should().Be(ETransportStatus.Cancelled);
            (await db.Transports.AsNoTracking().SingleAsync(t => t.Id == matchCA!.Id)).Status.Should().Be(ETransportStatus.Cancelled);
        }

        var cNotifsAfterDelete = await (await userCClient.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        cNotifsAfterDelete!.Items.Where(n => n.Type == "MatchCancelled").Select(n => n.RelatedTransportId)
            .Should().Contain([matchAC!.Id, matchCA!.Id]);

        // User B creates a future offer; User C requests a seat -> Admin locks User B
        var offerB = await (await userBClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest()))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var matchBC = await (await userCClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerB!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await adminClient.PostAsync($"api/v1/Admin/users/{userIdB}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var publicOffersAfterLock = await (await userCClient.GetAsync("api/v1/TransportOffers")).Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicOffersAfterLock!.Items.Should().NotContain(ad => ad.Id == offerB.Id);
        (await userCClient.GetAsync($"api/v1/TransportOffers/{offerB.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Transports.AsNoTracking().SingleAsync(t => t.Id == matchBC!.Id)).Status.Should().Be(ETransportStatus.Cancelled);
        }

        var cNotifsAfterLock = await (await userCClient.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        cNotifsAfterLock!.Items.Should().Contain(n => n.Type == "MatchCancelled" && n.RelatedTransportId == matchBC!.Id);
        emailRecorder.Sent.Where(e => e.ToEmail == emailC && e.Subject.Contains("Ride match cancelled", StringComparison.Ordinal)).Should().HaveCount(3);

        // Even if an un-deleted ad exists in DB for a locked-out owner, public queries & RequestForOfferAsync/OfferForNeedAsync reject it
        var offerC = await (await userCClient.PostAsJsonAsync("api/v1/TransportOffers", BuildOfferRequest()))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        var needC2 = await (await userCClient.PostAsJsonAsync("api/v1/TransportNeeds", BuildNeedRequest()))
            .Content.ReadFromJsonAsync<TransportNeedModel>();

        // Lock User C directly at identity level (simulating concurrent/bypassed ad cleanup) and verify queries + match submission reject
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var userC = await userManager.FindByIdAsync(offerC!.UserId.ToString());
            userC!.LockoutEnabled = true;
            userC.LockoutEnd = DateTimeOffset.MaxValue;
            await userManager.UpdateAsync(userC);
        }

        using var bystanderClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var (bystanderToken, _) = await RegisterAsync(factory, bystanderClient, $"by-{Guid.NewGuid():N}@rideshare.ee", "Bystander", "User");
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var publicOffers = await (await bystanderClient.GetAsync("api/v1/TransportOffers")).Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicOffers!.Items.Should().NotContain(ad => ad.Id == offerC!.Id);

        var publicNeeds = await (await bystanderClient.GetAsync("api/v1/TransportNeeds")).Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        publicNeeds!.Items.Should().NotContain(ad => ad.Id == needC2!.Id);

        (await bystanderClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerC!.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await bystanderClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{needC2!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Ford", Model = "Focus", Number = "111BBB" },
            AvailableSeatCount = 2,
            Price = 12m
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Sanity check unused variable
        userIdA.Should().NotBeEmpty();
    }
}