using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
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
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class LocalizationTimezoneIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _baseFactory;

    public LocalizationTimezoneIntegrationTests(RideShareWebApplicationFactory factory)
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

    private sealed class RecordingPushSender : IPushNotificationSender
    {
        public ConcurrentQueue<PushNotificationMessage> Sent { get; } = new();
        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender EmailSender, RecordingPushSender PushSender)
        CreateFactoryWithRecorders()
    {
        var emailRecorder = new RecordingEmailSender();
        var pushRecorder = new RecordingPushSender();
        var factory = _baseFactory.WithWebHostBuilder(builder =>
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
        return (factory, emailRecorder, pushRecorder);
    }

    [Fact]
    public void RequestLocalizationOptions_IncludesAcceptLanguageHeaderProvider()
    {
        using var scope = _baseFactory.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value;

        options.RequestCultureProviders.Should().Contain(p => p is AcceptLanguageHeaderRequestCultureProvider);
        options.SupportedUICultures.Should().NotBeNull();
        options.SupportedUICultures!.Select(c => c.Name).Should().Contain(["et", "en-GB", "uk", "ru"]);
    }

    [Theory]
    [InlineData("uk-UA,uk;q=0.9", "uk", "Підтвердіть вашу електронну адресу", "Нова пропозиція поїздки")]
    [InlineData("ru-RU,ru;q=0.9", "ru", "Подтвердите ваш адрес электронной почты", "Новое предложение поездки")]
    public async Task AcceptLanguageNegotiation_SupportsUkrainianAndRussianForRegistrationEmailsAndNotifications(
        string acceptLanguageHeader,
        string expectedCanonicalLocale,
        string expectedVerificationSubjectFragment,
        string expectedOfferTitle)
    {
        var (factory, emailRecorder, pushRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        passenger.DefaultRequestHeaders.AcceptLanguage.ParseAdd(acceptLanguageHeader);
        var pEmail = $"loc-p-{Guid.NewGuid():N}@rideshare.ee";
        var pReg = await passenger.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = pEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Olena",
            LastName = "Kovalenko"
        });
        pReg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(pEmail);
        var pJwt = (await pReg.Content.ReadFromJsonAsync<JwtResponse>())!;
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pJwt.Token);

        var profile = await (await passenger.GetAsync("api/v1/Account/Profile")).Content.ReadFromJsonAsync<UserProfile>();
        profile!.PreferredLocale.Should().Be(expectedCanonicalLocale);

        // Verification email rendered in Ukrainian or Russian
        emailRecorder.Sent.Should().Contain(e =>
            e.ToEmail == pEmail && e.Subject.Contains(expectedVerificationSubjectFragment));

        // Register a device in the same locale
        var pushToken = $"push-{expectedCanonicalLocale}-{Guid.NewGuid():N}";
        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = pushToken,
            Locale = expectedCanonicalLocale
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Driver submits an offer on passenger's ride need
        var dEmail = $"loc-d-{Guid.NewGuid():N}@rideshare.ee";
        var dReg = await driver.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = dEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Marten",
            LastName = "Tamm",
            PreferredLocale = "et"
        });
        dReg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(dEmail);
        var dJwt = (await dReg.Content.ReadFromJsonAsync<JwtResponse>())!;
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", dJwt.Token);

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Peetri plats 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "222UK" },
            AvailableSeatCount = 2,
            Price = 15m
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        var pNotifs = await (await passenger.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        pNotifs!.Items.Should().ContainSingle(n => n.Type == "OfferReceived" && n.Title == expectedOfferTitle);

        pushRecorder.Sent.Should().ContainSingle(p =>
            p.PushToken == pushToken && p.NotificationType == "OfferReceived" && p.Title == expectedOfferTitle);

        emailRecorder.Sent.Should().Contain(e =>
            e.ToEmail == pEmail && e.Subject.Contains(expectedOfferTitle));
    }

    [Fact]
    public async Task AcceptLanguageNegotiation_AndProfileDeviceLocale_LocalizeNotificationsEndToEnd()
    {
        var (factory, emailRecorder, pushRecorder) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Passenger registers with Accept-Language: et -> captured as PreferredLocale = "et"
        passenger.DefaultRequestHeaders.AcceptLanguage.ParseAdd("et-EE,et;q=0.9,en;q=0.8");
        var pEmail = $"et-p-{Guid.NewGuid():N}@rideshare.ee";
        var pReg = await passenger.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = pEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Kati",
            LastName = "Kask"
        });
        pReg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(pEmail);
        var pJwt = (await pReg.Content.ReadFromJsonAsync<JwtResponse>())!;
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pJwt.Token);

        var profile = await (await passenger.GetAsync("api/v1/Account/Profile")).Content.ReadFromJsonAsync<UserProfile>();
        profile!.PreferredLocale.Should().Be("et");

        // Invalid locale rejected on Profile & Devices
        (await passenger.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kati",
            LastName = "Kask",
            Email = pEmail,
            PreferredLocale = "xx-INVALID"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = $"push-bad-{Guid.NewGuid():N}",
            Locale = "xx-INVALID"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Passenger registers two devices with distinct locales (et and en-GB)
        var etPushToken = $"push-et-{Guid.NewGuid():N}";
        var enPushToken = $"push-en-{Guid.NewGuid():N}";
        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = etPushToken,
            Locale = "et"
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passenger.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = enPushToken,
            Locale = "en-GB"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Driver registers in English
        var dEmail = $"en-d-{Guid.NewGuid():N}@rideshare.ee";
        var dReg = await driver.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = dEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "John",
            LastName = "Driver",
            PreferredLocale = "en-GB"
        });
        dReg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(dEmail);
        var dJwt = (await dReg.Content.ReadFromJsonAsync<JwtResponse>())!;
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", dJwt.Token);

        // Passenger creates a ride need and saved alert
        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";
        var targetDay = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(5);

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12.50m,
            IsAd = true,
            StartAt = targetDay.UtcDateTime.AddHours(10)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        (await passenger.PostAsJsonAsync("api/v1/Alerts", new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = originCity,
            DestinationCity = destCity
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Driver submits offer on Need + posts matching Offer + sends chat message
        var offerMatch = await (await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111ET" },
            AvailableSeatCount = 2,
            Price = 12.50m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();

        (await driver.PostAsJsonAsync($"api/v1/Transports/{offerMatch!.Id}/messages", new SendChatMessageRequest
        {
            Content = "Tere!"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111ET" },
            AvailableSeatCount = 3,
            Price = 12.50m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = targetDay.UtcDateTime.AddHours(12)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Passenger's in-app notifications are localized in Estonian and carry template metadata
        var pNotifs = await (await passenger.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>();
        pNotifs!.Items.Should().HaveCount(3);
        var offerNotif = pNotifs.Items.Single(n => n.Type == "OfferReceived");
        offerNotif.Title.Should().Be("Uus sõidupakkumine");
        offerNotif.TemplateKey.Should().Be("notification.offerReceived");

        var chatNotif = pNotifs.Items.Single(n => n.Type == "ChatMessageReceived");
        chatNotif.Title.Should().StartWith("Uus sõnum:");
        chatNotif.TemplateKey.Should().Be("notification.chatMessageReceived");

        var alertNotif = pNotifs.Items.Single(n => n.Type == "AlertMatched");
        alertNotif.Title.Should().Be($"Uus sõidupakkumine: {originCity} → {destCity}");
        alertNotif.Body.Should().Contain("12,5 €").And.NotContain("UTC)");
        alertNotif.TemplateKey.Should().Be("notification.alertMatchedOffer");
        alertNotif.TemplateParams.Should().ContainKey("startAtUtc");

        // Push notifications respect each device's locale
        pushRecorder.Sent.Where(p => p.PushToken == etPushToken && p.NotificationType == "OfferReceived")
            .Should().ContainSingle(p => p.Title == "Uus sõidupakkumine");
        pushRecorder.Sent.Where(p => p.PushToken == enPushToken && p.NotificationType == "OfferReceived")
            .Should().ContainSingle(p => p.Title == "New ride offer received");

        // Emails for passenger use Estonian too
        emailRecorder.Sent.Where(e => e.ToEmail == pEmail && e.Subject.Contains("Uus sõidupakkumine"))
            .Should().HaveCount(2);
    }

    [Fact]
    public async Task DateInputs_EnforceExplicitUtcOffsets_AndHandleLocalOffsetMidnightToDateCorrectly()
    {
        var (factory, _, _) = CreateFactoryWithRecorders();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var subscriber = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var posterEmail = $"tz-poster-{Guid.NewGuid():N}@rideshare.ee";
        var reg = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = posterEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Poster",
            LastName = "User"
        });
        reg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(posterEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await reg.Content.ReadFromJsonAsync<JwtResponse>())!.Token);

        var subEmail = $"tz-sub-{Guid.NewGuid():N}@rideshare.ee";
        var subReg = await subscriber.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = subEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Sub",
            LastName = "User"
        });
        subReg.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(subEmail);
        subscriber.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            (await subReg.Content.ReadFromJsonAsync<JwtResponse>())!.Token);

        // 1. Offset-less StartAt on POST TransportNeeds and TransportOffers returns 400 ValidationProblemDetails
        var invalidNeedJson = $$"""
        {
          "startLocation": { "country": "Estonia", "city": "Tallinn", "address": "Viru 1" },
          "destinationLocation": { "country": "Estonia", "city": "Tartu", "address": "Raekoja 1" },
          "personCount": 1,
          "price": 10,
          "isAd": true,
          "startAt": "2027-06-15T12:00:00"
        }
        """;
        var badNeedResp = await client.PostAsync(
            "api/v1/TransportNeeds",
            new StringContent(invalidNeedJson, Encoding.UTF8, "application/json"));
        badNeedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badNeedResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var invalidOfferJson = $$"""
        {
          "startLocation": { "country": "Estonia", "city": "Tallinn", "address": "Viru 1" },
          "destinationLocation": { "country": "Estonia", "city": "Tartu", "address": "Raekoja 1" },
          "vehicle": { "make": "VW", "model": "Golf", "number": "123ABC" },
          "availableSeatCount": 2,
          "price": 10,
          "isAd": true,
          "startAt": "2027-06-15T12:00:00"
        }
        """;
        var badOfferResp = await client.PostAsync(
            "api/v1/TransportOffers",
            new StringContent(invalidOfferJson, Encoding.UTF8, "application/json"));
        badOfferResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Offset-less ToDate on query string & SavedAlert JSON returns 400
        (await client.GetAsync("api/v1/TransportOffers?toDate=2027-06-15T12:00:00"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var invalidAlertJson = """
        {
          "adType": "Offer",
          "originCity": "Tallinn",
          "toDate": "2027-06-15T12:00:00"
        }
        """;
        (await subscriber.PostAsync(
            "api/v1/Alerts",
            new StringContent(invalidAlertJson, Encoding.UTF8, "application/json")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Create offers around Estonia local date boundary (UTC+2):
        // Target local date: targetDate (e.g. 5 days from now)
        var targetDate = DateTime.UtcNow.Date.AddDays(5);
        var localDay = targetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";

        // Ride A: targetDate 10:00 UTC (inside local day in UTC+2 AND inside UTC date-only)
        await CreateOfferAsync(client, originCity, destCity, targetDate.AddHours(10));
        // Ride B: targetDate 21:30 UTC (23:30 UTC+2 -> inside local day in UTC+2, AFTER UTC midnight)
        await CreateOfferAsync(client, originCity, destCity, targetDate.AddHours(21).AddMinutes(30));
        // Ride C: targetDate 22:30 UTC (00:30 next day in UTC+2 -> outside local day in UTC+2)
        await CreateOfferAsync(client, originCity, destCity, targetDate.AddHours(22).AddMinutes(30));

        // Filter with UTC+2 local-offset midnight: fromDate=localDayT00:00:00+02:00 & toDate=localDayT00:00:00+02:00
        var fromPlus2 = Uri.EscapeDataString($"{localDay}T00:00:00+02:00");
        var toPlus2 = Uri.EscapeDataString($"{localDay}T00:00:00+02:00");
        var plus2Result = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&fromDate={fromPlus2}&toDate={toPlus2}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        plus2Result!.TotalCount.Should().Be(2); // Ride A & Ride B, NOT Ride C

        // Filter with explicit UTC+0 midnight (Z and +00:00) -> whole UTC day, returns all 3 rides (10:00Z, 21:30Z, 22:30Z)
        var toUtcMidnightZ = Uri.EscapeDataString($"{localDay}T00:00:00Z");
        var utcMidnightZResult = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&fromDate={Uri.EscapeDataString($"{localDay}T08:00:00Z")}&toDate={toUtcMidnightZ}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        utcMidnightZResult!.TotalCount.Should().Be(3);

        var toUtcMidnightPlusZero = Uri.EscapeDataString($"{localDay}T00:00:00+00:00");
        var utcMidnightPlusZeroResult = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&fromDate={Uri.EscapeDataString($"{localDay}T08:00:00+00:00")}&toDate={toUtcMidnightPlusZero}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        utcMidnightPlusZeroResult!.TotalCount.Should().Be(3);

        // Filter with non-midnight UTC timestamp toDate=localDayT09:59:59Z -> exact instant, returns 0 (all rides are >= 10:00Z)
        var toUtcExact = Uri.EscapeDataString($"{localDay}T09:59:59Z");
        var utcExactResult = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&toDate={toUtcExact}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        utcExactResult!.TotalCount.Should().Be(0);

        // SavedAlert with UTC+2 local-offset midnight matches Ride B (21:30 UTC)
        var alertJson = $$"""
        {
          "adType": "Offer",
          "originCity": "{{originCity}}",
          "fromDate": "{{localDay}}T00:00:00+02:00",
          "toDate": "{{localDay}}T00:00:00+02:00"
        }
        """;
        var alertResp = await subscriber.PostAsync(
            "api/v1/Alerts",
            new StringContent(alertJson, Encoding.UTF8, "application/json"));
        alertResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Post Ride B2 at 21:45 UTC (23:45 UTC+2) -> should trigger subscriber's alert
        await CreateOfferAsync(client, originCity, destCity, targetDate.AddHours(21).AddMinutes(45));
        var subNotifs = await (await subscriber.GetAsync("api/v1/Notifications"))
            .Content.ReadFromJsonAsync<NotificationsResponse>();
        subNotifs!.Items.Should().ContainSingle(n => n.Type == "AlertMatched");
    }

    [Fact]
    public void OpenApiSpec_ExposesFromDateAndToDateAsScalarStringQueryParameters()
    {
        using var scope = _baseFactory.Services.CreateScope();
        var swaggerProvider = scope.ServiceProvider.GetRequiredService<Swashbuckle.AspNetCore.Swagger.ISwaggerProvider>();
        var doc = swaggerProvider.GetSwagger("v1");

        foreach (var path in new[] { "/api/v1/TransportNeeds", "/api/v1/TransportOffers" })
        {
            doc.Paths.Should().ContainKey(path);
            var getOp = doc.Paths[path].Operations[Microsoft.OpenApi.Models.OperationType.Get];
            var paramNames = getOp.Parameters.Select(p => p.Name).ToList();

            paramNames.Should().Contain("fromDate");
            paramNames.Should().Contain("toDate");
            paramNames.Should().NotContain(n => n.StartsWith("fromDate.", StringComparison.OrdinalIgnoreCase));
            paramNames.Should().NotContain(n => n.StartsWith("toDate.", StringComparison.OrdinalIgnoreCase));

            var fromParam = getOp.Parameters.Single(p => p.Name == "fromDate");
            fromParam.Schema.Type.Should().Be("string");
            fromParam.Schema.Format.Should().Be("date-time");
            fromParam.Schema.Description.Should().Contain("yyyy-MM-dd");

            var toParam = getOp.Parameters.Single(p => p.Name == "toDate");
            toParam.Schema.Type.Should().Be("string");
            toParam.Schema.Format.Should().Be("date-time");
            toParam.Schema.Description.Should().Contain("T00:00:00");
        }
    }

    private static async Task CreateOfferAsync(HttpClient client, string originCity, string destCity, DateTime startAtUtc)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "777EST" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAtUtc
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}