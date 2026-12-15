using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class DepartureTimeWindowIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public DepartureTimeWindowIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OffersAndNeeds_FilterByDepartureWindowsAndUtcOffsetAcrossMidnight_InSqlAndCorridorQueries()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var driver = await RegisterAndAuthenticateAsync(client, $"tw-driver-{Guid.NewGuid():N}@rideshare.ee");

        var baseDay = DateTime.UtcNow.Date.AddDays(10);

        // Tallin -> Tartu coordinates
        const double tallinnLat = 59.4370;
        const double tallinnLng = 24.7536;
        const double tartuLat = 58.3780;
        const double tartuLng = 26.7290;

        // Distinct marker cities to isolate this test's listings cleanly
        var prefix = $"TW{Guid.NewGuid():N}"[..10];
        var nightMarker = $"{prefix}Night";       // 22:30Z -> 00:30 at UTC+2 (Night)
        var morningMarker = $"{prefix}Morning";   // 04:30Z -> 06:30 at UTC+2 (Morning)
        var afternoonMarker = $"{prefix}Afternoon"; // 10:30Z -> 12:30 at UTC+2 (Afternoon)
        var eveningMarker = $"{prefix}Evening";   // 16:30Z -> 18:30 at UTC+2 (Evening)
        var negCrossMarker = $"{prefix}NegCross"; // 01:30Z -> 22:30 at UTC-3 (Evening), 03:30 at UTC+2 (Night)

        var offerNightId = await CreateOfferAsync(client, nightMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddHours(22).AddMinutes(30));
        var offerMorningId = await CreateOfferAsync(client, morningMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(1).AddHours(4).AddMinutes(30));
        var offerAfternoonId = await CreateOfferAsync(client, afternoonMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(1).AddHours(10).AddMinutes(30));
        var offerEveningId = await CreateOfferAsync(client, eveningMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(1).AddHours(16).AddMinutes(30));
        var offerNegCrossId = await CreateOfferAsync(client, negCrossMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(2).AddHours(1).AddMinutes(30));

        var needNightId = await CreateNeedAsync(client, nightMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddHours(22).AddMinutes(30));
        var needMorningId = await CreateNeedAsync(client, morningMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(1).AddHours(4).AddMinutes(30));
        var needEveningId = await CreateNeedAsync(client, eveningMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(1).AddHours(16).AddMinutes(30));
        var needNegCrossId = await CreateNeedAsync(client, negCrossMarker, "Tartu", tallinnLat, tallinnLng, tartuLat, tartuLng, baseDay.AddDays(2).AddHours(1).AddMinutes(30));

        // 1) SQL listing queries (non-corridor): cross-midnight +120 Night matches 22:30Z (00:30) and 01:30Z (03:30)
        var nightOffers = await GetPagedAdsAsync(
            client,
            $"api/v1/TransportOffers?OriginCity={Uri.EscapeDataString(prefix)}&DepartureWindows=Night&UtcOffsetMinutes=120");
        nightOffers.Items.Select(x => x.Id).Should().BeEquivalentTo([offerNightId, offerNegCrossId]);

        var nightNeeds = await GetPagedAdsAsync(
            client,
            $"api/v1/TransportNeeds?OriginCity={Uri.EscapeDataString(prefix)}&DepartureWindows=Night&UtcOffsetMinutes=120");
        needNightId.Should().NotBeEmpty();
        nightNeeds.Items.Select(x => x.Id).Should().BeEquivalentTo([needNightId, needNegCrossId]);

        // 2) SQL listing queries: multiple windows (Morning + Afternoon) at +120
        var daytimeOffers = await GetPagedAdsAsync(
            client,
            $"api/v1/TransportOffers?OriginCity={Uri.EscapeDataString(prefix)}&DepartureWindows=Morning&DepartureWindows=Afternoon&UtcOffsetMinutes=120");
        daytimeOffers.Items.Select(x => x.Id).Should().BeEquivalentTo([offerMorningId, offerAfternoonId]);

        // 3) SQL listing queries: negative cross-midnight offset (-180) Evening matches 01:30Z (22:30 local) and 22:30Z (19:30 local)
        var negEveningOffers = await GetPagedAdsAsync(
            client,
            $"api/v1/TransportOffers?OriginCity={Uri.EscapeDataString(prefix)}&DepartureWindows=Evening&UtcOffsetMinutes=-180");
        negEveningOffers.Items.Select(x => x.Id).Should().BeEquivalentTo([offerNightId, offerNegCrossId]);

        // 4) Corridor search queries for BOTH Offers and Needs using FromDate/ToDate + DepartureWindows + UtcOffsetMinutes
        var fromDate = baseDay.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toDate = baseDay.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var corridorOfferUrl = FormattableString.Invariant(
            $"api/v1/TransportOffers?OriginLat={tallinnLat}&OriginLng={tallinnLng}&DestLat={tartuLat}&DestLng={tartuLng}&FromDate={fromDate}&ToDate={toDate}&DepartureWindows=Morning&DepartureWindows=Evening&UtcOffsetMinutes=120");
        var corridorOffers = await GetPagedAdsAsync(client, corridorOfferUrl);
        var corridorOfferIds = corridorOffers.Items.Select(x => x.Id).ToList();
        corridorOfferIds.Should().Contain([offerMorningId, offerEveningId]);
        corridorOfferIds.Should().NotContain([offerAfternoonId, offerNegCrossId, offerNightId]);

        var corridorNeedUrl = FormattableString.Invariant(
            $"api/v1/TransportNeeds?OriginLat={tallinnLat}&OriginLng={tallinnLng}&DestLat={tartuLat}&DestLng={tartuLng}&FromDate={fromDate}&ToDate={toDate}&DepartureWindows=Morning&DepartureWindows=Evening&UtcOffsetMinutes=120");
        var corridorNeeds = await GetPagedAdsAsync(client, corridorNeedUrl);
        var corridorNeedIds = corridorNeeds.Items.Select(x => x.Id).ToList();
        corridorNeedIds.Should().Contain([needMorningId, needEveningId]);
        corridorNeedIds.Should().NotContain([needNightId, needNegCrossId]);

        _ = driver;
    }

    [Theory]
    [InlineData("api/v1/TransportOffers?DepartureWindows=Midnight")]
    [InlineData("api/v1/TransportOffers?DepartureWindows=1")]
    [InlineData("api/v1/TransportOffers?UtcOffsetMinutes=-721")]
    [InlineData("api/v1/TransportOffers?UtcOffsetMinutes=841")]
    [InlineData("api/v1/TransportNeeds?DepartureWindows=InvalidWindow")]
    [InlineData("api/v1/TransportNeeds?UtcOffsetMinutes=-721")]
    [InlineData("api/v1/TransportNeeds?UtcOffsetMinutes=841")]
    public async Task OffersAndNeeds_InvalidDepartureWindowOrOffset_Returns400ValidationProblemDetails(string url)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be(400);
        problem.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void OpenApiSpec_ExposesDepartureWindowsEnumArrayAndUtcOffsetMinutes()
    {
        using var scope = _factory.Services.CreateScope();
        var swaggerProvider = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>();
        var doc = swaggerProvider.GetSwagger("v1");
        var json = RideShare.API.Services.OpenApiExportHelper.SerializeV3(doc);
        using var parsed = JsonDocument.Parse(json);

        foreach (var path in new[] { "/api/v1/TransportNeeds", "/api/v1/TransportOffers" })
        {
            var parameters = parsed.RootElement
                .GetProperty("paths")
                .GetProperty(path)
                .GetProperty("get")
                .GetProperty("parameters")
                .EnumerateArray()
                .ToList();

            var windowsParam = parameters.Single(p => p.GetProperty("name").GetString() == "DepartureWindows");
            var windowsSchema = windowsParam.GetProperty("schema");
            windowsSchema.GetProperty("type").GetString().Should().Be("array");
            var items = windowsSchema.GetProperty("items");
            items.GetProperty("type").GetString().Should().Be("string");
            items.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).Should()
                .BeEquivalentTo(["Night", "Morning", "Afternoon", "Evening"]);

            var offsetParam = parameters.Single(p => p.GetProperty("name").GetString() == "UtcOffsetMinutes");
            var offsetSchema = offsetParam.GetProperty("schema");
            offsetSchema.GetProperty("type").GetString().Should().Be("integer");
            offsetSchema.GetProperty("default").GetInt32().Should().Be(0);
        }
    }

    private async Task<JwtResponse> RegisterAndAuthenticateAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Mets"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        return jwt;
    }

    private static async Task<Guid> CreateOfferAsync(
        HttpClient client,
        string originCity,
        string destCity,
        double originLat,
        double originLng,
        double destLat,
        double destLng,
        DateTime startAtUtc)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = originCity,
                Address = "Viru 1",
                Latitude = originLat,
                Longitude = originLng
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = destCity,
                Address = "Raekoja 1",
                Latitude = destLat,
                Longitude = destLng
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "123ABC"
            },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAtUtc
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await resp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        return created.Id;
    }

    private static async Task<Guid> CreateNeedAsync(
        HttpClient client,
        string originCity,
        string destCity,
        double originLat,
        double originLng,
        double destLat,
        double destLng,
        DateTime startAtUtc)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = originCity,
                Address = "Viru 1",
                Latitude = originLat,
                Longitude = originLng
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = destCity,
                Address = "Raekoja 1",
                Latitude = destLat,
                Longitude = destLng
            },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = startAtUtc
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await resp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
        return created.Id;
    }

    private static async Task<PagedResult<TransportAdListModel>> GetPagedAdsAsync(HttpClient client, string url)
    {
        var resp = await client.GetAsync(url);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
    }
}