using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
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
}