using System.Collections.Concurrent;
using System.Data.Common;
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
using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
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
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SavedAlertIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public SavedAlertIntegrationTests(RideShareWebApplicationFactory factory)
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

    private sealed class RecordingPushNotificationSender : IPushNotificationSender
    {
        public ConcurrentQueue<PushNotificationMessage> Sent { get; } = new();

        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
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
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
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
            LastName = lastName,
            PhoneNumber = "+372 5400 0000"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task AlertsCrud_EnforcesAuthValidationAndIdor()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var userA = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var userB = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Unauthenticated rejected
        (await anon.GetAsync("api/v1/Alerts")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.DeleteAsync($"api/v1/Alerts/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        userA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, userA, $"alerts-a-{Guid.NewGuid():N}@rideshare.ee", "Alice", "Alert"));
        userB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, userB, $"alerts-b-{Guid.NewGuid():N}@rideshare.ee", "Bob", "Alert"));

        // Invalid input returns 400
        (await userA.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "",
            DestinationCity = ""
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await userA.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "InvalidType",
            OriginCity = "Tallinn"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Create valid alert
        var createResp = await userA.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            MaxPrice = 15m,
            MinSeats = 2
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<SavedAlertModel>();
        created.Should().NotBeNull();
        created!.OriginCity.Should().Be("Tallinn");
        created.DestinationCity.Should().Be("Tartu");
        created.AdType.Should().Be("Offer");
        created.IsActive.Should().BeTrue();

        // Owner sees alert in list and GET by ID
        var listResp = await userA.GetAsync("api/v1/Alerts");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await listResp.Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>();
        list!.Items.Should().ContainSingle(a => a.Id == created.Id);

        (await userA.GetAsync($"api/v1/Alerts/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // User B cannot see or delete User A's alert (IDOR)
        var listB = await (await userB.GetAsync("api/v1/Alerts"))
            .Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>();
        listB!.Items.Should().BeEmpty();
        (await userB.GetAsync($"api/v1/Alerts/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await userB.DeleteAsync($"api/v1/Alerts/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner deletes alert
        (await userA.DeleteAsync($"api/v1/Alerts/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await userA.GetAsync($"api/v1/Alerts/{created.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreatingMatchingNeedOrOffer_NotifiesSubscribersWithEmail_AndExcludesPosterAndDeletedUsers()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var poster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var offerSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anySub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var needSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var mismatchSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var deletedSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var posterEmail = $"poster-{Guid.NewGuid():N}@rideshare.ee";
        var offerSubEmail = $"offersub-{Guid.NewGuid():N}@rideshare.ee";
        var anySubEmail = $"anysub-{Guid.NewGuid():N}@rideshare.ee";
        var needSubEmail = $"needsub-{Guid.NewGuid():N}@rideshare.ee";
        var mismatchSubEmail = $"mismatch-{Guid.NewGuid():N}@rideshare.ee";
        var deletedSubEmail = $"deleted-{Guid.NewGuid():N}@rideshare.ee";

        poster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, poster, posterEmail, "Poster", "User"));
        offerSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, offerSub, offerSubEmail, "Offer", "Sub"));
        anySub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, anySub, anySubEmail, "Any", "Sub"));
        needSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, needSub, needSubEmail, "Need", "Sub"));
        mismatchSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, mismatchSub, mismatchSubEmail, "Mismatch", "Sub"));
        deletedSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RegisterAsync(factory, deletedSub, deletedSubEmail, "Deleted", "Sub"));

        var targetDay = DateTime.UtcNow.Date.AddDays(5);

        // Poster subscribes to their own route -> must NEVER be notified
        (await poster.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Any",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Offer subscriber (matches Tallinn -> Tartu, price <= 15, seats >= 2, date window)
        (await offerSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "tallinn",
            DestinationCity = "tartu",
            FromDate = targetDay.AddDays(-1),
            ToDate = targetDay.AddDays(1),
            MaxPrice = 15m,
            MinSeats = 2
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Any subscriber (matches both Offer and Need)
        (await anySub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Any",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Need-only subscriber
        (await needSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Need",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Non-matching subscribers (different destination & too-low MaxPrice)
        (await mismatchSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            DestinationCity = "Pärnu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await mismatchSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            MaxPrice = 5m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Deleted user creates an alert then deletes their account -> must NEVER be notified
        (await deletedSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Any",
            OriginCity = "Tallinn",
            DestinationCity = "Tartu"
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await deletedSub.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 1. Poster posts a matching TransportOffer
        var offerResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = targetDay.AddHours(10)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // OfferSub & AnySub received AlertMatched notification + email
        var offerSubNotifs = await (await offerSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        offerSubNotifs!.UnreadCount.Should().Be(1);
        offerSubNotifs.Items.Should().ContainSingle(n =>
            n.Type == "AlertMatched" && n.LinkUrl == $"/transportoffers/{createdOffer!.Id}");

        var anySubNotifsAfterOffer = await (await anySub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        anySubNotifsAfterOffer!.UnreadCount.Should().Be(1);

        // NeedSub, MismatchSub, Poster got 0 notifications
        (await (await needSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();
        (await (await mismatchSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();
        (await (await poster.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();

        // 2. Poster posts a matching TransportNeed
        var needResp = await poster.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = targetDay.AddHours(14)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // NeedSub & AnySub notified for the Need; OfferSub still has only 1 notification
        var needSubNotifs = await (await needSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        needSubNotifs!.UnreadCount.Should().Be(1);
        needSubNotifs.Items.Should().ContainSingle(n =>
            n.Type == "AlertMatched" && n.LinkUrl == $"/transportneeds/{createdNeed!.Id}");

        var anySubNotifsAfterNeed = await (await anySub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        anySubNotifsAfterNeed!.UnreadCount.Should().Be(2);

        (await (await offerSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .UnreadCount.Should().Be(1);

        // Verify queued alert emails (excluding registration verification emails)
        var alertEmails = emailRecorder.Sent
            .Where(e => !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            .ToList();
        alertEmails.Where(e => e.ToEmail == offerSubEmail).Should().ContainSingle();
        alertEmails.Where(e => e.ToEmail == needSubEmail).Should().ContainSingle();
        alertEmails.Where(e => e.ToEmail == anySubEmail).Should().HaveCount(2);
        alertEmails.Where(e => e.ToEmail == posterEmail).Should().BeEmpty();
        alertEmails.Where(e => e.ToEmail == mismatchSubEmail).Should().BeEmpty();
        alertEmails.Where(e => e.ToEmail == deletedSubEmail || e.ToEmail.Contains("deleted.invalid"))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task Alerts_UpdatePauseResumeMatchesAndPreferences_WorkEndToEnd()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var poster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var subscriber = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var otherUser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        poster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, poster, $"pref-poster-{Guid.NewGuid():N}@rideshare.ee", "Poster", "Driver"));
        subscriber.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, subscriber, $"pref-sub-{Guid.NewGuid():N}@rideshare.ee", "Sub", "Rider"));
        otherUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, otherUser, $"pref-other-{Guid.NewGuid():N}@rideshare.ee", "Other", "User"));

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";
        var startAt = DateTime.UtcNow.Date.AddDays(4).AddHours(10);

        // Create an existing matching offer (Large luggage, pets allowed, non-smoking, flexible pickup)
        var existingOfferResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "777PRE" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt,
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        });
        existingOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var existingOffer = (await existingOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Create a non-matching offer (Small luggage, pets not allowed)
        var mismatchOfferResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "888MIS" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(2),
            LuggageSize = "Small",
            PetsAllowed = false,
            SmokingAllowed = false,
            FlexiblePickup = true
        });
        mismatchOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Creating an alert with Medium luggage + petsAllowed=true should immediately report MatchingActiveCount == 1
        var createAlertResp = await subscriber.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = originCity,
            DestinationCity = destCity,
            MaxPrice = 15m,
            LuggageSize = "Medium",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        });
        createAlertResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var alert = (await createAlertResp.Content.ReadFromJsonAsync<SavedAlertModel>())!;
        alert.LuggageSize.Should().Be("Medium");
        alert.PetsAllowed.Should().BeTrue();
        alert.SmokingAllowed.Should().BeFalse();
        alert.FlexiblePickup.Should().BeTrue();
        alert.MatchingActiveCount.Should().Be(1);

        // GET /api/v1/Alerts/{id}/matches returns only the matching offer
        var matchesResp = await subscriber.GetAsync($"api/v1/Alerts/{alert.Id}/matches");
        matchesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var matches = (await matchesResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        matches.TotalCount.Should().Be(1);
        matches.Items.Should().ContainSingle(x => x.Id == existingOffer.Id);

        // Unauthenticated and IDOR checks on PUT, PATCH, GET matches
        (await anon.PutAsJsonAsync($"api/v1/Alerts/{alert.Id}", new UpdateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = originCity
        })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PatchAsJsonAsync($"api/v1/Alerts/{alert.Id}/active", new SetSavedAlertActiveRequest { IsActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.GetAsync($"api/v1/Alerts/{alert.Id}/matches")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await otherUser.PutAsJsonAsync($"api/v1/Alerts/{alert.Id}", new UpdateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = originCity
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherUser.PatchAsJsonAsync($"api/v1/Alerts/{alert.Id}/active", new SetSavedAlertActiveRequest { IsActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherUser.GetAsync($"api/v1/Alerts/{alert.Id}/matches")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Pause alert -> new matching offer must NOT notify subscriber
        var pauseResp = await subscriber.PatchAsJsonAsync(
            $"api/v1/Alerts/{alert.Id}/active",
            new SetSavedAlertActiveRequest { IsActive = false });
        pauseResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var paused = (await pauseResp.Content.ReadFromJsonAsync<SavedAlertModel>())!;
        paused.IsActive.Should().BeFalse();

        (await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "999PAU" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(3),
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var notifsWhilePaused = await (await subscriber.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifsWhilePaused!.Items.Should().BeEmpty();

        // Resume alert and edit criteria via PUT to require Large luggage
        (await subscriber.PatchAsJsonAsync(
            $"api/v1/Alerts/{alert.Id}/active",
            new SetSavedAlertActiveRequest { IsActive = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        var putResp = await subscriber.PutAsJsonAsync($"api/v1/Alerts/{alert.Id}", new UpdateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = originCity,
            DestinationCity = destCity,
            MaxPrice = 20m,
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        });
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await putResp.Content.ReadFromJsonAsync<SavedAlertModel>())!;
        updated.LuggageSize.Should().Be("Large");
        updated.MatchingActiveCount.Should().Be(2);

        // Posting a Medium luggage offer does NOT match the Large-luggage alert
        (await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111MED" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(4),
            LuggageSize = "Medium",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var notifsAfterMismatchPref = await (await subscriber.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifsAfterMismatchPref!.Items.Should().BeEmpty();

        // Posting a matching Large luggage offer DOES notify subscriber
        var matchOfferResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "320", Number = "222LRG" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(5),
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        });
        matchOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchedOffer = (await matchOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var notifsAfterMatchPref = await (await subscriber.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        notifsAfterMatchPref!.Items.Should().ContainSingle(n =>
            n.Type == "AlertMatched" && n.LinkUrl == $"/transportoffers/{matchedOffer.Id}");
    }

    [Fact]
    public async Task GetAlerts_ExecutesConstantQueryCountAcrossMultipleSavedAlerts()
    {
        var tracker = new AlertQueryTracker();
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(tracker);
                services.AddSingleton<IDbContextOptionsConfiguration<AppDbContext>>(
                    new QueryTrackerDbContextConfiguration(tracker));
                services.RemoveAll<IUnitOfWork>();
                services.AddScoped<IUnitOfWork>(sp =>
                    new CountingUnitOfWork(ActivatorUtilities.CreateInstance<UnitOfWork>(sp), tracker));
            });
        });

        using var poster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var mixedSmallUser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var mixedLargeUser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var offerOnlyUser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var needOnlyUser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var mixedSmallEmail = $"qcnt-small-{Guid.NewGuid():N}@rideshare.ee";
        var mixedLargeEmail = $"qcnt-large-{Guid.NewGuid():N}@rideshare.ee";

        poster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, poster, $"qcnt-poster-{Guid.NewGuid():N}@rideshare.ee", "Poster", "Ads"));
        mixedSmallUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, mixedSmallUser, mixedSmallEmail, "Small", "User"));
        mixedLargeUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, mixedLargeUser, mixedLargeEmail, "Large", "User"));
        offerOnlyUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, offerOnlyUser, $"qcnt-offer-{Guid.NewGuid():N}@rideshare.ee", "Offer", "User"));
        needOnlyUser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(factory, needOnlyUser, $"qcnt-need-{Guid.NewGuid():N}@rideshare.ee", "Need", "User"));

        var futureStart = DateTime.UtcNow.Date.AddDays(4).AddHours(10);
        (await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "101QRY" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = futureStart
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await poster.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = futureStart.AddHours(1)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // User with 2 mixed alerts
        foreach (var adType in new[] { "Offer", "Need" })
        {
            (await mixedSmallUser.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
            {
                AdType = adType,
                OriginCity = "Tallinn",
                DestinationCity = "Tartu"
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // User with 12 mixed alerts (4 Offer, 4 Need, 4 Any)
        for (var i = 0; i < 4; i++)
        {
            foreach (var adType in new[] { "Offer", "Need", "Any" })
            {
                (await mixedLargeUser.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
                {
                    AdType = adType,
                    OriginCity = "Tallinn",
                    DestinationCity = "Tartu",
                    MaxPrice = 10m + i
                })).StatusCode.Should().Be(HttpStatusCode.Created);
            }
        }

        // Offer-only user with 5 Offer alerts
        for (var i = 0; i < 5; i++)
        {
            (await offerOnlyUser.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = "Tallinn",
                DestinationCity = "Tartu"
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Need-only user with 5 Need alerts
        for (var i = 0; i < 5; i++)
        {
            (await needOnlyUser.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
            {
                AdType = "Need",
                OriginCity = "Tallinn",
                DestinationCity = "Tartu"
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // 1. Small mixed list (2 alerts)
        bool isRelational;
        Guid mixedSmallUserId;
        Guid mixedLargeUserId;
        using (var scope = factory.Services.CreateScope())
        {
            isRelational = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsRelational();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            mixedSmallUserId = (await userManager.FindByEmailAsync(mixedSmallEmail))!.Id;
            mixedLargeUserId = (await userManager.FindByEmailAsync(mixedLargeEmail))!.Id;
        }

        tracker.Reset();
        var smallResp = await mixedSmallUser.GetAsync("api/v1/Alerts?pageSize=50");
        smallResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var smallPage = (await smallResp.Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        smallPage.Items.Should().HaveCount(2);
        smallPage.Items.Should().AllSatisfy(a => a.MatchingActiveCount.Should().Be(1));
        tracker.SnapshotPageCalls.Should().Be(1);
        tracker.OfferSingleCountCalls.Should().Be(0);
        tracker.NeedSingleCountCalls.Should().Be(0);
        tracker.OfferBatchCountCalls.Should().Be(1);
        tracker.NeedBatchCountCalls.Should().Be(1);
        if (isRelational)
        {
            // 2 JWT TokenSessionValidator queries + 2 SavedAlerts page queries + 1 Offer batch + 1 Need batch
            tracker.SqlCommandCount.Should().Be(6);
        }

        // 2. Large mixed list (12 alerts) must execute the exact same O(1) query count!
        tracker.Reset();
        var largeResp = await mixedLargeUser.GetAsync("api/v1/Alerts?pageSize=50");
        largeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var largePage = (await largeResp.Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        largePage.Items.Should().HaveCount(12);
        largePage.Items.Where(a => a.AdType is "Offer" or "Need").Should().AllSatisfy(a => a.MatchingActiveCount.Should().Be(1));
        largePage.Items.Where(a => a.AdType == "Any").Should().AllSatisfy(a => a.MatchingActiveCount.Should().Be(2));
        tracker.SnapshotPageCalls.Should().Be(1);
        tracker.OfferSingleCountCalls.Should().Be(0);
        tracker.NeedSingleCountCalls.Should().Be(0);
        tracker.OfferBatchCountCalls.Should().Be(1);
        tracker.NeedBatchCountCalls.Should().Be(1);
        if (isRelational)
        {
            tracker.SqlCommandCount.Should().Be(6);
        }

        // 3. Offer-only list skips Need count query completely
        tracker.Reset();
        var offerOnlyPage = (await (await offerOnlyUser.GetAsync("api/v1/Alerts?pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        offerOnlyPage.Items.Should().HaveCount(5);
        offerOnlyPage.Items.Should().AllSatisfy(a => a.MatchingActiveCount.Should().Be(1));
        tracker.SnapshotPageCalls.Should().Be(1);
        tracker.OfferSingleCountCalls.Should().Be(0);
        tracker.NeedSingleCountCalls.Should().Be(0);
        tracker.OfferBatchCountCalls.Should().Be(1);
        tracker.NeedBatchCountCalls.Should().Be(0);
        if (isRelational)
        {
            tracker.SqlCommandCount.Should().Be(5);
        }

        // 4. Need-only list skips Offer count query completely
        tracker.Reset();
        var needOnlyPage = (await (await needOnlyUser.GetAsync("api/v1/Alerts?pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        needOnlyPage.Items.Should().HaveCount(5);
        needOnlyPage.Items.Should().AllSatisfy(a => a.MatchingActiveCount.Should().Be(1));
        tracker.SnapshotPageCalls.Should().Be(1);
        tracker.OfferSingleCountCalls.Should().Be(0);
        tracker.NeedSingleCountCalls.Should().Be(0);
        tracker.OfferBatchCountCalls.Should().Be(0);
        tracker.NeedBatchCountCalls.Should().Be(1);
        if (isRelational)
        {
            tracker.SqlCommandCount.Should().Be(5);
        }

        // 5. Out-of-range page executes 0 ad count queries
        tracker.Reset();
        var emptyPage = (await (await mixedLargeUser.GetAsync("api/v1/Alerts?page=10&pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        emptyPage.Items.Should().BeEmpty();
        tracker.SnapshotPageCalls.Should().Be(1);
        tracker.OfferBatchCountCalls.Should().Be(0);
        tracker.NeedBatchCountCalls.Should().Be(0);
        if (isRelational)
        {
            tracker.SqlCommandCount.Should().Be(3);
        }

        // 6. Direct SavedAlertService.GetAllByUserAsync executes exactly 4 SQL queries for both 2 and 12 alerts
        using (var scope = factory.Services.CreateScope())
        {
            var alertService = scope.ServiceProvider.GetRequiredService<RideShare.Application.Services.ISavedAlertService>();

            tracker.Reset();
            var directSmall = await alertService.GetAllByUserAsync(mixedSmallUserId, page: 1, pageSize: 50);
            directSmall.Items.Should().HaveCount(2);
            tracker.OfferSingleCountCalls.Should().Be(0);
            tracker.NeedSingleCountCalls.Should().Be(0);
            tracker.OfferBatchCountCalls.Should().Be(1);
            tracker.NeedBatchCountCalls.Should().Be(1);
            if (isRelational)
            {
                tracker.SqlCommandCount.Should().Be(4);
            }

            tracker.Reset();
            var directLarge = await alertService.GetAllByUserAsync(mixedLargeUserId, page: 1, pageSize: 50);
            directLarge.Items.Should().HaveCount(12);
            tracker.OfferSingleCountCalls.Should().Be(0);
            tracker.NeedSingleCountCalls.Should().Be(0);
            tracker.OfferBatchCountCalls.Should().Be(1);
            tracker.NeedBatchCountCalls.Should().Be(1);
            if (isRelational)
            {
                tracker.SqlCommandCount.Should().Be(4);
            }
        }
    }

    [Fact]
    public async Task GetAlerts_BatchedCountsPreserveExactParityAcrossDatesPreferencesStopsBlocksAndExclusions()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;

        using var subscriber = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverA = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverB = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var blockerPoster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var blockedBySubPoster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var deletedPoster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var lockedPoster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var expiredLockPoster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var subEmail = $"par-sub-{Guid.NewGuid():N}@rideshare.ee";
        var driverAEmail = $"par-drva-{Guid.NewGuid():N}@rideshare.ee";
        var driverBEmail = $"par-drvb-{Guid.NewGuid():N}@rideshare.ee";
        var blockerEmail = $"par-blk1-{Guid.NewGuid():N}@rideshare.ee";
        var blockedBySubEmail = $"par-blk2-{Guid.NewGuid():N}@rideshare.ee";
        var deletedEmail = $"par-del-{Guid.NewGuid():N}@rideshare.ee";
        var lockedEmail = $"par-lck-{Guid.NewGuid():N}@rideshare.ee";
        var expiredLockEmail = $"par-exp-{Guid.NewGuid():N}@rideshare.ee";
        var adminEmail = $"par-adm-{Guid.NewGuid():N}@rideshare.ee";

        var subToken = await RegisterAsync(factory, subscriber, subEmail, "Sub", "Viewer");
        subscriber.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", subToken);
        driverA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, driverA, driverAEmail, "Driver", "Alpha"));
        driverB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, driverB, driverBEmail, "Driver", "Beta"));
        blockerPoster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, blockerPoster, blockerEmail, "Blocker", "User"));
        blockedBySubPoster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, blockedBySubPoster, blockedBySubEmail, "Blocked", "User"));
        deletedPoster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, deletedPoster, deletedEmail, "Deleted", "User"));
        lockedPoster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, lockedPoster, lockedEmail, "Locked", "User"));
        expiredLockPoster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, expiredLockPoster, expiredLockEmail, "Expired", "Lock"));
        await RegisterAsync(factory, adminClient, adminEmail, "Admin", "User");

        Guid subId, blockedBySubId, lockedPosterId, expiredLockPosterId;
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

            subId = (await userManager.FindByEmailAsync(subEmail))!.Id;
            blockedBySubId = (await userManager.FindByEmailAsync(blockedBySubEmail))!.Id;
            lockedPosterId = (await userManager.FindByEmailAsync(lockedEmail))!.Id;
            expiredLockPosterId = (await userManager.FindByEmailAsync(expiredLockEmail))!.Id;

            var expUser = await userManager.FindByIdAsync(expiredLockPosterId.ToString());
            expUser!.LockoutEnabled = true;
            expUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(-1);
            await userManager.UpdateAsync(expUser);
        }

        var adminJwt = await (await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = adminEmail,
            Password = "Password1!"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt!.Token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var origin = $"Tallinn-{tag}";
        var stop1 = $"Paide-{tag}";
        var stop2 = $"Põltsamaa-{tag}";
        var dest = $"Tartu-{tag}";
        var day5 = DateTime.UtcNow.Date.AddDays(5);
        var day6 = day5.AddDays(1);

        // 1. Offer A1 (day5 12:00 UTC): 3 seats, 2 booked -> 1 remaining seat; price 15; Large luggage, Pets=true, Smoking=false, Flexible=true
        var offerA1 = (await (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "111PAR" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day5.AddHours(12),
            LuggageSize = "Large",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Accept a 2-seat booking on Offer A1 so remaining seats = 1
        var bookingForA1 = (await (await driverB.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerA1.Id}", new RequestForOfferRequest
        {
            PersonCount = 2,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverA.PostAsync($"api/v1/Transports/{bookingForA1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Offer A2 (day6 10:00 UTC): Multi-stop origin -> stop1 -> stop2 -> dest, 2 seats, price 12, Medium luggage, Pets=false, Smoking=false, Flexible=false
        (await driverB.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 2" },
            StopLocations = new List<StopLocationModel>
            {
                new() { OrderIndex = 0, City = stop1, Address = "Keskväljak 1", EstimatedOffsetMinutes = 50 },
                new() { OrderIndex = 1, City = stop2, Address = "Lossi 2", EstimatedOffsetMinutes = 85 }
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Superb", Number = "222PAR" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day6.AddHours(10),
            LuggageSize = "Medium",
            PetsAllowed = false,
            SmokingAllowed = false,
            FlexiblePickup = false
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Full offer (2 seats, 2 booked -> 0 remaining -> excluded)
        var fullOffer = (await (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "333PAR" },
            AvailableSeatCount = 2,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day5.AddHours(15)
        })).Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var bookingForFull = (await (await driverB.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{fullOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 2,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverA.PostAsync($"api/v1/Transports/{bookingForFull.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Non-ad offer and subscriber's own offer -> both excluded
        (await driverA.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Number = "444PAR" },
            AvailableSeatCount = 3,
            Price = 8m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = false,
            StartAt = day5.AddHours(16)
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await subscriber.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "BMW", Model = "X3", Number = "555PAR" },
            AvailableSeatCount = 3,
            Price = 8m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day5.AddHours(17)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 5. Needs: Need 1 (day5 18:00, PersonCount=2, price 14, Medium luggage, Pets=true, Smoking=false, Flexible=true)
        (await driverA.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 6" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 6" },
            PersonCount = 2,
            Price = 14m,
            IsAd = true,
            StartAt = day5.AddHours(18),
            LuggageSize = "Medium",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Need 2 (day6 14:00, PersonCount=1, price 10, Large luggage, Pets=false, Smoking=true, Flexible=false)
        (await driverB.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 7" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 7" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = day6.AddHours(14),
            LuggageSize = "Large",
            PetsAllowed = false,
            SmokingAllowed = true,
            FlexiblePickup = false
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 6. Bilateral blocks, deleted poster, locked poster, and expired-lockout poster
        (await blockerPoster.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = subId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await subscriber.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = blockedBySubId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        foreach (var excludedClient in new[] { blockerPoster, blockedBySubPoster, deletedPoster, lockedPoster })
        {
            (await excludedClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Excl 1" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Excl 2" },
                Vehicle = new CreateUpdateVehicleModel { Make = "Opel", Model = "Astra", Number = "666EXC" },
                AvailableSeatCount = 4,
                Price = 5m,
                AcceptedPaymentMethods = ["Cash"],
                IsAd = true,
                StartAt = day5.AddHours(9)
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            (await excludedClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
            {
                StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Excl 3" },
                DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Excl 4" },
                PersonCount = 1,
                Price = 5m,
                IsAd = true,
                StartAt = day5.AddHours(9)
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // Expired lockout poster's Offer + Need MUST remain visible and counted
        (await expiredLockPoster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Exp 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Exp 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "777EXP" },
            AvailableSeatCount = 2,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = day6.AddHours(8)
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await expiredLockPoster.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Exp 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Exp 4" },
            PersonCount = 1,
            Price = 9m,
            IsAd = true,
            StartAt = day6.AddHours(9)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await deletedPoster.DeleteAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await adminClient.PostAsync($"api/v1/Admin/users/{lockedPosterId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Create alerts exercising all rules
        var alertSpecs = new (string Name, CreateSavedAlertRequest Req, int ExpectedCount)[]
        {
            ("Offer whole-day ToDate day5", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = origin,
                DestinationCity = dest,
                ToDate = new ApiDateInput(new DateTimeOffset(day5, TimeSpan.Zero), isDateOnly: true)
            }, 1), // Only Offer A1 (day5 12:00 UTC)
            ("Offer whole-day ToDate day5 UTC+0 midnight", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = origin,
                DestinationCity = dest,
                ToDate = new ApiDateInput(new DateTimeOffset(day5, TimeSpan.Zero), isDateOnly: false)
            }, 1), // Uniform with whole-day: Offer A1 (day5 12:00 UTC) matches
            ("Offer exact-instant ToDate day5 06:00Z", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = origin,
                DestinationCity = dest,
                ToDate = new ApiDateInput(new DateTimeOffset(day5.AddHours(6), TimeSpan.Zero), isDateOnly: false)
            }, 0), // Offer A1 is at 12:00 UTC > 06:00 UTC
            ("Offer MinSeats >= 2", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = origin,
                DestinationCity = dest,
                MinSeats = 2
            }, 2), // Offer A2 + ExpiredLockOffer (Offer A1 has only 1 remaining seat)
            ("Offer preferences (Medium+ luggage, Pets, NonSmoking, Flexible)", new CreateSavedAlertRequest
            {
                AdType = "Offer",
                OriginCity = origin,
                DestinationCity = dest,
                LuggageSize = "Medium",
                PetsAllowed = true,
                SmokingAllowed = false,
                FlexiblePickup = true
            }, 1), // Offer A1 (Large >= Medium)
            ("Need exact luggage Medium", new CreateSavedAlertRequest
            {
                AdType = "Need",
                OriginCity = origin,
                DestinationCity = dest,
                LuggageSize = "Medium"
            }, 1), // Need 1 only (Need 2 is Large)
            ("Any multi-stop forward leg stop1 -> dest", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = stop1,
                DestinationCity = dest
            }, 1), // Offer A2 via stop1 -> dest
            ("Any multi-stop wrong direction stop2 -> stop1", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = stop2,
                DestinationCity = stop1
            }, 0),
            ("Any MaxPrice <= 12", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = origin,
                DestinationCity = dest,
                MaxPrice = 12m
            }, 4), // Offer A2 (12), ExpiredLockOffer (11), Need 2 (10), ExpiredLockNeed (9)
            ("Need MinSeats >= 2 with preferences", new CreateSavedAlertRequest
            {
                AdType = "Need",
                OriginCity = origin,
                DestinationCity = dest,
                MinSeats = 2,
                PetsAllowed = true,
                SmokingAllowed = false,
                FlexiblePickup = true
            }, 1), // Need 1
            ("Any FromDate day6 + ToDate day6 whole day", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = origin,
                DestinationCity = dest,
                FromDate = day6,
                ToDate = new ApiDateInput(new DateTimeOffset(day6, TimeSpan.Zero), isDateOnly: true)
            }, 4) // Offer A2, ExpiredLockOffer, Need 2, ExpiredLockNeed
        };

        var createdAlerts = new List<(string Name, Guid Id, int ExpectedCount)>();
        foreach (var (name, req, expected) in alertSpecs)
        {
            var resp = await subscriber.PostAsJsonAsync("api/v1/Alerts", req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created, because: name);
            var created = (await resp.Content.ReadFromJsonAsync<SavedAlertModel>())!;
            createdAlerts.Add((name, created.Id, expected));
        }

        // Fetch paged list (batched path)
        var listResp = await subscriber.GetAsync("api/v1/Alerts?pageSize=50");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var paged = (await listResp.Content.ReadFromJsonAsync<PagedResult<SavedAlertModel>>())!;
        paged.TotalCount.Should().Be(createdAlerts.Count);
        var byId = paged.Items.ToDictionary(x => x.Id);

        // Verify both expected count AND 100% parity with single-alert GET /api/v1/Alerts/{id}
        foreach (var (name, id, expected) in createdAlerts)
        {
            byId.Should().ContainKey(id, because: name);
            byId[id].MatchingActiveCount.Should().Be(expected, because: name);

            var single = (await (await subscriber.GetAsync($"api/v1/Alerts/{id}"))
                .Content.ReadFromJsonAsync<SavedAlertModel>())!;
            byId[id].MatchingActiveCount.Should().Be(single.MatchingActiveCount, because: $"list count must match single-alert count for {name}");
        }
    }

    [Fact]
    public async Task CreatingMultiStopOffer_DispatchesStopAwareAlerts_WithSegmentPriceAndPickupTime_AndRejectsReverseOrOverBudget()
    {
        var (factory, emailRecorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;

        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var midSegmentSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var startToStopSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var stopToDestSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var overBudgetSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var reverseOrderSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var multiAlertSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var outOfWindowSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var tag = Guid.NewGuid().ToString("N")[..6];
        var origin = $"Tallinn-{tag}";
        var stop1 = $"Paide-{tag}";
        var stop2 = $"Põltsamaa-{tag}";
        var dest = $"Tartu-{tag}";

        var midEmail = $"ms-mid-{tag}@rideshare.ee";
        var startStopEmail = $"ms-startstop-{tag}@rideshare.ee";
        var stopDestEmail = $"ms-stopdest-{tag}@rideshare.ee";
        var overBudgetEmail = $"ms-overbudget-{tag}@rideshare.ee";
        var reverseEmail = $"ms-reverse-{tag}@rideshare.ee";
        var multiEmail = $"ms-multi-{tag}@rideshare.ee";
        var outWindowEmail = $"ms-outwin-{tag}@rideshare.ee";

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, driver, $"ms-drv-{tag}@rideshare.ee", "Driver", "Multi"));
        midSegmentSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, midSegmentSub, midEmail, "Mid", "Rider"));
        startToStopSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, startToStopSub, startStopEmail, "Start", "Stop"));
        stopToDestSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, stopToDestSub, stopDestEmail, "Stop", "Dest"));
        overBudgetSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, overBudgetSub, overBudgetEmail, "Cheap", "Rider"));
        reverseOrderSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, reverseOrderSub, reverseEmail, "Reverse", "Rider"));
        multiAlertSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, multiAlertSub, multiEmail, "Multi", "Alert"));
        outOfWindowSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, outOfWindowSub, outWindowEmail, "Out", "Window"));

        // Departure at 23:30Z on Day +5; Paide (+60m) is 00:30Z on Day +6; Põltsamaa (+90m) is 01:00Z on Day +6
        var day5 = DateTime.UtcNow.Date.AddDays(5);
        var departure = day5.AddHours(23).AddMinutes(30);
        var paidePickup = departure.AddMinutes(60);

        // 1. Mid-segment subscriber (Paide -> Põltsamaa): segment price = 13 - 7 = 6, pickup = Day+6 00:30Z
        //    FromDate is Day+6 00:00Z (AFTER offer StartAt 23:30Z!) to prove pickup time is evaluated at Paide
        (await midSegmentSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop1,
            DestinationCity = stop2,
            FromDate = day5.AddDays(1),
            ToDate = day5.AddDays(1).AddHours(1),
            MaxPrice = 6m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Origin -> stop1 subscriber (Tallinn -> Paide): segment price = 7 <= MaxPrice 8 (< full offer price 20)
        (await startToStopSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = origin,
            DestinationCity = stop1,
            MaxPrice = 8m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Stop2 -> dest subscriber (Põltsamaa -> Tartu): segment price = 20 - 13 = 7 <= MaxPrice 10
        (await stopToDestSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop2,
            DestinationCity = dest,
            MaxPrice = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 4. Over-budget subscriber (Paide -> Põltsamaa, segment price 6 > MaxPrice 5) -> excluded
        (await overBudgetSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop1,
            DestinationCity = stop2,
            MaxPrice = 5m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 5. Reverse stop order (Põltsamaa -> Paide and Tartu -> Paide) -> excluded
        (await reverseOrderSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop2,
            DestinationCity = stop1
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await reverseOrderSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = dest,
            DestinationCity = stop1
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 6. Multi-alert subscriber with 2 matching segment alerts -> must receive at most 1 notification
        (await multiAlertSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = origin,
            DestinationCity = stop1,
            MaxPrice = 10m
        })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await multiAlertSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop1,
            DestinationCity = dest,
            MaxPrice = 15m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 7. Out-of-window subscriber: ToDate is whole-day Day+5, while Paide pickup is Day+6 00:30Z -> excluded
        (await outOfWindowSub.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = stop1,
            DestinationCity = dest,
            ToDate = new ApiDateInput(new DateTimeOffset(day5, TimeSpan.Zero), isDateOnly: true)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Driver posts multi-stop offer: Tallinn -> Paide (+60m, 7€) -> Põltsamaa (+90m, 13€) -> Tartu (20€)
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = origin,
                Address = "Viru 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = dest,
                Address = "Raekoja 1",
                Latitude = 58.3780,
                Longitude = 26.7290
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = stop1,
                    Address = "Keskväljak 5",
                    Latitude = 58.8856,
                    Longitude = 25.5572,
                    EstimatedOffsetMinutes = 60,
                    PriceFromStart = 7m
                },
                new StopLocationModel
                {
                    OrderIndex = 1,
                    City = stop2,
                    Address = "Kesk 3",
                    Latitude = 58.6525,
                    Longitude = 25.9706,
                    EstimatedOffsetMinutes = 90,
                    PriceFromStart = 13m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "353STP" },
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Assert mid-segment subscriber notification payload displays segment city pair, pickup time, and segment price
        var midNotifs = (await (await midSegmentSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>())!;
        midNotifs.Items.Should().ContainSingle();
        var midNotif = midNotifs.Items[0];
        midNotif.Type.Should().Be("AlertMatched");
        midNotif.LinkUrl.Should().Be($"/transportoffers/{createdOffer.Id}");
        midNotif.Title.Should().Contain($"{stop1} → {stop2}");
        midNotif.Body.Should().Contain("€6");
        midNotif.TemplateParams.Should().NotBeNull();
        midNotif.TemplateParams!["originCity"].Should().Be(stop1);
        midNotif.TemplateParams["destinationCity"].Should().Be(stop2);
        midNotif.TemplateParams["price"].Should().Be("6");
        DateTime.Parse(midNotif.TemplateParams["startAtUtc"], null, System.Globalization.DateTimeStyles.RoundtripKind)
            .Should().BeCloseTo(paidePickup, TimeSpan.FromSeconds(1));

        // Assert startToStop & stopToDest subscribers matched with segment prices
        var startToStopNotifs = (await (await startToStopSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>())!;
        startToStopNotifs.Items.Should().ContainSingle();
        startToStopNotifs.Items[0].Title.Should().Contain($"{origin} → {stop1}");
        startToStopNotifs.Items[0].TemplateParams!["price"].Should().Be("7");

        var stopToDestNotifs = (await (await stopToDestSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>())!;
        stopToDestNotifs.Items.Should().ContainSingle();
        stopToDestNotifs.Items[0].Title.Should().Contain($"{stop2} → {dest}");
        stopToDestNotifs.Items[0].TemplateParams!["price"].Should().Be("7");

        // Assert multi-alert subscriber received at most 1 notification
        var multiNotifs = (await (await multiAlertSub.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>())!;
        multiNotifs.Items.Should().ContainSingle();

        // Assert over-budget, reverse-order, and out-of-window subscribers received 0 notifications
        (await (await overBudgetSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();
        (await (await reverseOrderSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();
        (await (await outOfWindowSub.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!
            .Items.Should().BeEmpty();

        // Assert email dispatch counts match exact recipients (excluding registration confirmation emails)
        var alertEmails = emailRecorder.Sent
            .Where(e => e.Subject.StartsWith("[Tahan Küüti] New ride offer", StringComparison.Ordinal))
            .ToList();
        alertEmails.Where(e => e.ToEmail == midEmail).Should().ContainSingle(e => e.Subject.Contains($"{stop1} → {stop2}") && e.Body.Contains("€6"));
        alertEmails.Where(e => e.ToEmail == startStopEmail).Should().ContainSingle();
        alertEmails.Where(e => e.ToEmail == stopDestEmail).Should().ContainSingle();
        alertEmails.Where(e => e.ToEmail == multiEmail).Should().ContainSingle();
        alertEmails.Where(e => e.ToEmail == overBudgetEmail).Should().BeEmpty();
        alertEmails.Where(e => e.ToEmail == reverseEmail).Should().BeEmpty();
        alertEmails.Where(e => e.ToEmail == outWindowEmail).Should().BeEmpty();
    }

    [Fact]
    public async Task CreatingMatchingRide_ExcludesAdminLockedSubscribers_UntilUnlocked_AndAllowsExpiredOrDisabledLockout()
    {
        var emailRecorder = new RecordingEmailSender();
        var pushRecorder = new RecordingPushNotificationSender();
        using var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailRecorder);
                services.RemoveAll<IPushNotificationSender>();
                services.AddSingleton<IPushNotificationSender>(pushRecorder);
            });
        });

        using var poster = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var lockedSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var expiredLockSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var lockoutDisabledSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var activeSub = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var posterEmail = $"lck-poster-{Guid.NewGuid():N}@rideshare.ee";
        var adminEmail = $"lck-admin-{Guid.NewGuid():N}@rideshare.ee";
        var lockedSubEmail = $"lck-sub-{Guid.NewGuid():N}@rideshare.ee";
        var expiredSubEmail = $"lck-exp-{Guid.NewGuid():N}@rideshare.ee";
        var disabledSubEmail = $"lck-dis-{Guid.NewGuid():N}@rideshare.ee";
        var activeSubEmail = $"lck-act-{Guid.NewGuid():N}@rideshare.ee";

        poster.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, poster, posterEmail, "Poster", "Driver"));
        await RegisterAsync(factory, adminClient, adminEmail, "Admin", "Mod");
        lockedSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, lockedSub, lockedSubEmail, "Locked", "Sub"));
        expiredLockSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, expiredLockSub, expiredSubEmail, "Expired", "Sub"));
        lockoutDisabledSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, lockoutDisabledSub, disabledSubEmail, "Disabled", "Sub"));
        activeSub.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await RegisterAsync(factory, activeSub, activeSubEmail, "Active", "Sub"));

        Guid lockedSubId, expiredSubId, disabledSubId, activeSubId;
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

            lockedSubId = (await userManager.FindByEmailAsync(lockedSubEmail))!.Id;
            expiredSubId = (await userManager.FindByEmailAsync(expiredSubEmail))!.Id;
            disabledSubId = (await userManager.FindByEmailAsync(disabledSubEmail))!.Id;
            activeSubId = (await userManager.FindByEmailAsync(activeSubEmail))!.Id;

            var expiredUser = await userManager.FindByIdAsync(expiredSubId.ToString());
            expiredUser!.LockoutEnabled = true;
            expiredUser.LockoutEnd = DateTimeOffset.UtcNow.AddHours(-1);
            await userManager.UpdateAsync(expiredUser);

            var disabledUser = await userManager.FindByIdAsync(disabledSubId.ToString());
            disabledUser!.LockoutEnabled = false;
            disabledUser.LockoutEnd = DateTimeOffset.UtcNow.AddDays(1);
            await userManager.UpdateAsync(disabledUser);
        }

        var adminJwt = await (await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = adminEmail,
            Password = "Password1!"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt!.Token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var origin = $"Tallinn-{tag}";
        var dest = $"Tartu-{tag}";

        foreach (var (client, idx) in new[] { (lockedSub, 1), (expiredLockSub, 2), (lockoutDisabledSub, 3), (activeSub, 4) })
        {
            (await client.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
            {
                AdType = "Any",
                OriginCity = origin,
                DestinationCity = dest
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            (await client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
            {
                Platform = "Android",
                PushToken = $"alert-lock-token-{idx}-{tag}"
            })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Admin locks lockedSub; their SavedAlert remains active in DB, but must not trigger notifications
        (await adminClient.PostAsync($"api/v1/Admin/users/{lockedSubId}/lock", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var departure = DateTime.UtcNow.Date.AddDays(3).AddHours(10);
        var offerResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "101LCK" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var needResp = await poster.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = departure.AddHours(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lockedNotifs = await db.Notifications.AsNoTracking()
                .Where(n => n.UserId == lockedSubId && n.Type == ENotificationType.AlertMatched)
                .ToListAsync();
            lockedNotifs.Should().BeEmpty();

            foreach (var eligibleId in new[] { expiredSubId, disabledSubId, activeSubId })
            {
                var notifs = await db.Notifications.AsNoTracking()
                    .Where(n => n.UserId == eligibleId && n.Type == ENotificationType.AlertMatched)
                    .ToListAsync();
                notifs.Should().HaveCount(2);
            }
        }

        var alertEmails = emailRecorder.Sent
            .Where(e => !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            .ToList();
        alertEmails.Where(e => e.ToEmail == lockedSubEmail).Should().BeEmpty();
        alertEmails.Where(e => e.ToEmail == expiredSubEmail).Should().HaveCount(2);
        alertEmails.Where(e => e.ToEmail == disabledSubEmail).Should().HaveCount(2);
        alertEmails.Where(e => e.ToEmail == activeSubEmail).Should().HaveCount(2);

        pushRecorder.Sent.Where(p => p.UserId == lockedSubId).Should().BeEmpty();
        pushRecorder.Sent.Where(p => p.UserId == activeSubId).Should().HaveCount(2);

        // Unlocking restores eligibility for subsequent matching rides
        (await adminClient.PostAsync($"api/v1/Admin/users/{lockedSubId}/unlock", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var secondOfferResp = await poster.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = origin, Address = "Viru 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = dest, Address = "Riia 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "202LCK" },
            AvailableSeatCount = 2,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = departure.AddDays(1)
        });
        secondOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondOffer = (await secondOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lockedNotifsAfterUnlock = await db.Notifications.AsNoTracking()
                .Where(n => n.UserId == lockedSubId && n.Type == ENotificationType.AlertMatched)
                .ToListAsync();
            lockedNotifsAfterUnlock.Should().ContainSingle(n =>
                n.LinkUrl == $"/transportoffers/{secondOffer.Id}");
        }

        emailRecorder.Sent
            .Where(e => e.ToEmail == lockedSubEmail && !e.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            .Should().ContainSingle();
    }

    private sealed class AlertQueryTracker
    {
        public int SnapshotPageCalls;
        public int OfferSingleCountCalls;
        public int NeedSingleCountCalls;
        public int OfferBatchCountCalls;
        public int NeedBatchCountCalls;
        public int SqlCommandCount;

        public void Reset()
        {
            Interlocked.Exchange(ref SnapshotPageCalls, 0);
            Interlocked.Exchange(ref OfferSingleCountCalls, 0);
            Interlocked.Exchange(ref NeedSingleCountCalls, 0);
            Interlocked.Exchange(ref OfferBatchCountCalls, 0);
            Interlocked.Exchange(ref NeedBatchCountCalls, 0);
            Interlocked.Exchange(ref SqlCommandCount, 0);
        }
    }

    private sealed class QueryTrackerDbContextConfiguration(AlertQueryTracker tracker)
        : IDbContextOptionsConfiguration<AppDbContext>
    {
        public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.AddInterceptors(new SqlCommandCountingInterceptor(tracker));
        }

        private sealed class SqlCommandCountingInterceptor(AlertQueryTracker tracker) : DbCommandInterceptor
        {
            public override InterceptionResult<DbDataReader> ReaderExecuting(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result)
            {
                Interlocked.Increment(ref tracker.SqlCommandCount);
                return base.ReaderExecuting(command, eventData, result);
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.SqlCommandCount);
                return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }

            public override InterceptionResult<object> ScalarExecuting(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<object> result)
            {
                Interlocked.Increment(ref tracker.SqlCommandCount);
                return base.ScalarExecuting(command, eventData, result);
            }

            public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<object> result,
                CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.SqlCommandCount);
                return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
            }
        }
    }

    private sealed class CountingUnitOfWork(IUnitOfWork inner, AlertQueryTracker tracker) : IUnitOfWork
    {
        public ILocationRepository Locations => inner.Locations;
        public IVehicleRepository Vehicles => inner.Vehicles;
        public ITransportNeedRepository TransportNeeds { get; } = new CountingNeedRepo(inner.TransportNeeds, tracker);
        public ITransportOfferRepository TransportOffers { get; } = new CountingOfferRepo(inner.TransportOffers, tracker);
        public IOfferWaitlistRepository OfferWaitlists => inner.OfferWaitlists;
        public ITransportRepository Transports => inner.Transports;
        public IChatMessageRepository ChatMessages => inner.ChatMessages;
        public INotificationRepository Notifications => inner.Notifications;
        public INotificationPreferenceRepository NotificationPreferences => inner.NotificationPreferences;
        public IDepartureReminderLogRepository DepartureReminderLogs => inner.DepartureReminderLogs;
        public ITripShareRepository TripShares => inner.TripShares;
        public IUserDeviceRepository UserDevices => inner.UserDevices;
        public IReviewRepository Reviews => inner.Reviews;
        public IReportRepository Reports => inner.Reports;
        public IFaqRepository Faqs => inner.Faqs;
        public ISavedAlertRepository SavedAlerts { get; } = new CountingSavedAlertRepo(inner.SavedAlerts, tracker);
        public IUserBlockRepository UserBlocks => inner.UserBlocks;
        public IRefreshTokenRepository RefreshTokens => inner.RefreshTokens;
        public IUserRepository Users => inner.Users;

        public Schedule AddSchedule(Schedule schedule) => inner.AddSchedule(schedule);
        public void Detach(object entity) => inner.Detach(entity);
        public void ClearChangeTracker() => inner.ClearChangeTracker();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            inner.ExecuteInTransactionAsync(action, cancellationToken);

        private sealed class CountingSavedAlertRepo(ISavedAlertRepository innerRepo, AlertQueryTracker tracker) : ISavedAlertRepository
        {
            public Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedByUserAsync(userId, page, pageSize, cancellationToken);
            public Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.SnapshotPageCalls);
                return innerRepo.GetPagedSnapshotsByUserAsync(userId, page, pageSize, cancellationToken);
            }
            public Task<SavedAlertModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetDtoByIdAsync(id, userId, cancellationToken);
            public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetSnapshotByIdAsync(id, userId, cancellationToken);
            public Task<SavedAlert?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForUpdateAsync(id, userId, cancellationToken);
            public Task<SavedAlert?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForDeleteAsync(id, userId, cancellationToken);
            public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.CountActiveByUserAsync(userId, cancellationToken);
            public Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(
                RideShare.Domain.Enums.EAlertAdType targetAdType,
                Guid posterUserId,
                string originCity,
                string destinationCity,
                decimal price,
                int seatOrPersonCount,
                DateTime minStartAtUtc,
                DateTime maxStartAtUtc,
                RideShare.Domain.Enums.ELuggageSize? luggageSize = null,
                bool? petsAllowed = null,
                bool? smokingAllowed = null,
                bool? flexiblePickup = null,
                IReadOnlyList<RideShare.Application.Helpers.RouteStopInfo>? stopLocations = null,
                CancellationToken cancellationToken = default) =>
                innerRepo.GetMatchingCandidatesAsync(
                    targetAdType,
                    posterUserId,
                    originCity,
                    destinationCity,
                    price,
                    seatOrPersonCount,
                    minStartAtUtc,
                    maxStartAtUtc,
                    luggageSize,
                    petsAllowed,
                    smokingAllowed,
                    flexiblePickup,
                    stopLocations,
                    cancellationToken);
            public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) =>
                innerRepo.SoftDeleteByUserIdAsync(userId, deletedAtUtc, cancellationToken);
            public SavedAlert Add(SavedAlert entity) => innerRepo.Add(entity);
            public void Remove(SavedAlert entity) => innerRepo.Remove(entity);
        }

        private sealed class CountingOfferRepo(ITransportOfferRepository innerRepo, AlertQueryTracker tracker) : ITransportOfferRepository
        {
            public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, cancellationToken);
            public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, excludeUserId, cancellationToken);
            public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.OfferSingleCountCalls);
                return innerRepo.CountActiveAdsAsync(filterUserId, viewerUserId, filter, excludeUserId, cancellationToken);
            }
            public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.OfferBatchCountCalls);
                return innerRepo.CountActiveAdsByAlertIdsAsync(viewerUserId, alertIds, cancellationToken);
            }
            public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedUserAdsAsync(userId, page, pageSize, status, cancellationToken);
            public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) =>
                innerRepo.GetLatestActiveAdsAsync(count, viewerUserId, cancellationToken);
            public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
            public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityByIdAsync(id, cancellationToken);
            public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityForUpdateAsync(id, cancellationToken);
            public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityForDeleteAsync(id, cancellationToken);
            public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForUpdateAsync(id, userId, cancellationToken);
            public Task<OfferRouteData?> GetRouteDataForBookingAsync(Guid offerId, CancellationToken cancellationToken = default) =>
                innerRepo.GetRouteDataForBookingAsync(offerId, cancellationToken);
            public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) =>
                innerRepo.LockForUpdateAsync(offer, cancellationToken);
            public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForDeleteAsync(id, userId, cancellationToken);
            public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetFutureByScheduleForDeleteAsync(scheduleId, userId, utcNow, cancellationToken);
            public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetFutureOpenAdsForUserAsync(userId, utcNow, cancellationToken);
            public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.ExistsAsync(id, userId, cancellationToken);
            public TransportOffer Add(TransportOffer transportOffer) => innerRepo.Add(transportOffer);
            public void Update(TransportOffer transportOffer) => innerRepo.Update(transportOffer);
            public void Remove(TransportOffer transportOffer) => innerRepo.Remove(transportOffer);
            public void RemoveRange(IEnumerable<TransportOffer> transportOffers) => innerRepo.RemoveRange(transportOffers);
            public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) => innerRepo.RemoveStopLocations(stopLocations);
        }

        private sealed class CountingNeedRepo(ITransportNeedRepository innerRepo, AlertQueryTracker tracker) : ITransportNeedRepository
        {
            public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, cancellationToken);
            public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, excludeUserId, maxPersonCount, cancellationToken);
            public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.NeedSingleCountCalls);
                return innerRepo.CountActiveAdsAsync(filterUserId, viewerUserId, filter, excludeUserId, maxPersonCount, cancellationToken);
            }
            public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default)
            {
                Interlocked.Increment(ref tracker.NeedBatchCountCalls);
                return innerRepo.CountActiveAdsByAlertIdsAsync(viewerUserId, alertIds, cancellationToken);
            }
            public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetPagedUserAdsAsync(userId, page, pageSize, status, cancellationToken);
            public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) =>
                innerRepo.GetLatestActiveAdsAsync(count, viewerUserId, cancellationToken);
            public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) =>
                innerRepo.GetDtoByIdAsync(id, viewerUserId, cancellationToken);
            public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityByIdAsync(id, cancellationToken);
            public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityForUpdateAsync(id, cancellationToken);
            public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
                innerRepo.GetActiveEntityForDeleteAsync(id, cancellationToken);
            public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForUpdateAsync(id, userId, cancellationToken);
            public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default) =>
                innerRepo.LockForUpdateAsync(need, cancellationToken);
            public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.GetByIdForDeleteAsync(id, userId, cancellationToken);
            public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetFutureByScheduleForDeleteAsync(scheduleId, userId, utcNow, cancellationToken);
            public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) =>
                innerRepo.GetFutureOpenAdsForUserAsync(userId, utcNow, cancellationToken);
            public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
                innerRepo.ExistsAsync(id, userId, cancellationToken);
            public TransportNeed Add(TransportNeed transportNeed) => innerRepo.Add(transportNeed);
            public void Update(TransportNeed transportNeed) => innerRepo.Update(transportNeed);
            public void Remove(TransportNeed transportNeed) => innerRepo.Remove(transportNeed);
            public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) => innerRepo.RemoveRange(transportNeeds);
        }
    }
}