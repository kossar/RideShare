using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AdSearchFilterSortTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AdSearchFilterSortTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Test",
            LastName = "Filter"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    [Fact]
    public async Task TransportOffers_FilterSortAndPaginate_WorksEndToEnd()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"filter-offer-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destTartu = $"Tartu-{tag}";
        var destParnu = $"Parnu-{tag}";

        var day2 = DateTime.UtcNow.Date.AddDays(2).AddHours(10);
        var day5 = DateTime.UtcNow.Date.AddDays(5).AddHours(14);
        var day8 = DateTime.UtcNow.Date.AddDays(8).AddHours(9);

        await CreateOfferAsync(client, originCity, destTartu, 15m, 2, day5);
        await CreateOfferAsync(client, originCity, destTartu, 8m, 4, day8);
        await CreateOfferAsync(client, originCity, destParnu, 25m, 3, day2);

        // Case-insensitive origin & destination city + priceAsc sorting
        var citySorted = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity.ToLowerInvariant()}&destinationCity=tartu-{tag}&sortBy=priceAsc"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        citySorted!.TotalCount.Should().Be(2);
        citySorted.Items.Select(x => x.Price).Should().Equal(8m, 15m);

        // maxPrice & minSeats
        var seatsPrice = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&maxPrice=15&minSeats=3"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        seatsPrice!.TotalCount.Should().Be(1);
        seatsPrice.Items[0].Price.Should().Be(8m);

        // Date range (date-only inclusive toDate) + startAtAsc + pagination (page 1 & page 2)
        var fromStr = day2.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toStr = day5.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var datePaged1 = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&fromDate={fromStr}&toDate={toStr}&sortBy=startAtAsc&page=1&pageSize=1"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        datePaged1!.TotalCount.Should().Be(2);
        datePaged1.TotalPages.Should().Be(2);
        datePaged1.Items.Should().ContainSingle();
        datePaged1.Items[0].DestinationLocationCity.Should().Be(destParnu);

        var datePaged2 = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&fromDate={fromStr}&toDate={toStr}&sortBy=startAtAsc&page=2&pageSize=1"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        datePaged2!.Items.Should().ContainSingle();
        datePaged2.Items[0].DestinationLocationCity.Should().Be(destTartu);

        // Max DateTime boundary does not throw 500
        (await client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&toDate=9999-12-31"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Wildcard characters are treated literally, not as SQL wildcards
        var wildcardResp = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity=%25{tag}%25"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        wildcardResp!.TotalCount.Should().Be(0);

        // Invalid filters return 400 ValidationProblemDetails
        (await client.GetAsync("api/v1/TransportOffers?maxPrice=-5")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("api/v1/TransportOffers?minSeats=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("api/v1/TransportOffers?fromDate=2026-12-20&toDate=2026-12-10")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var badOfferSortResp = await client.GetAsync("api/v1/TransportOffers?sortBy=invalidSort");
        badOfferSortResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badOfferSortResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var badOfferSortProblem = await badOfferSortResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        badOfferSortProblem!.Errors.Should().ContainKey("sortBy");

        var badNeedSortResp = await client.GetAsync("api/v1/TransportNeeds?sortBy=invalidSort");
        badNeedSortResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badNeedSortResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var badNeedSortProblem = await badNeedSortResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        badNeedSortProblem!.Errors.Should().ContainKey("sortBy");
    }

    [Fact]
    public async Task TransportNeeds_FilterAndSort_WorksEndToEnd()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"filter-need-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Narva-{tag}";
        var destCity = $"Tallinn-{tag}";

        var day2 = DateTime.UtcNow.Date.AddDays(2).AddHours(10);
        var day4 = DateTime.UtcNow.Date.AddDays(4).AddHours(10);
        await CreateNeedAsync(client, originCity, destCity, 10m, 1, day4);
        await CreateNeedAsync(client, originCity, destCity, 20m, 3, day2);

        var result = await (await client.GetAsync(
            $"api/v1/TransportNeeds?originCity={originCity.ToUpperInvariant()}&destinationCity={destCity.ToLowerInvariant()}&sortBy=priceDesc"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();

        result!.TotalCount.Should().Be(2);
        result.Items.Select(x => x.Price).Should().Equal(20m, 10m);

        var minSeatsResult = await (await client.GetAsync(
            $"api/v1/TransportNeeds?originCity={originCity}&minSeats=2"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        minSeatsResult!.TotalCount.Should().Be(1);
        minSeatsResult.Items[0].PersonSeatCount.Should().Be(3);

        var maxPriceDateResult = await (await client.GetAsync(
            $"api/v1/TransportNeeds?originCity={originCity}&maxPrice=15&fromDate={day4.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        maxPriceDateResult!.TotalCount.Should().Be(1);
        maxPriceDateResult.Items[0].Price.Should().Be(10m);
    }

    [Fact]
    public async Task Ads_FilterByRidePreferences_WorksForOffersAndNeeds()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"filter-prefs-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";
        var startAt = DateTime.UtcNow.AddDays(3);

        // Offer 1: Large, PetsAllowed=true, SmokingAllowed=false, FlexiblePickup=true
        await CreateOfferAsync(client, originCity, destCity, 12m, 3, startAt, "Large", true, false, true);
        // Offer 2: Small, PetsAllowed=false, SmokingAllowed=false, FlexiblePickup=false
        await CreateOfferAsync(client, originCity, destCity, 10m, 2, startAt.AddHours(2), "Small", false, false, false);
        // Offer 3: no preferences (legacy null)
        await CreateOfferAsync(client, originCity, destCity, 9m, 1, startAt.AddHours(4));

        // No preference filter returns all 3 offers (including null preferences)
        var allOffers = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        allOffers!.TotalCount.Should().Be(3);

        // Filter by luggageSize + petsAllowed + smokingAllowed + flexiblePickup
        var filteredOffers = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&luggageSize=Large&petsAllowed=true&smokingAllowed=false&flexiblePickup=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        filteredOffers!.TotalCount.Should().Be(1);
        filteredOffers.Items[0].Price.Should().Be(12m);
        filteredOffers.Items[0].LuggageSize.Should().Be("Large");
        filteredOffers.Items[0].PetsAllowed.Should().BeTrue();
        filteredOffers.Items[0].SmokingAllowed.Should().BeFalse();
        filteredOffers.Items[0].FlexiblePickup.Should().BeTrue();

        // Filter non-smoking returns both Offer 1 and Offer 2, excluding null Offer 3
        var nonSmokingOffers = await (await client.GetAsync(
            $"api/v1/TransportOffers?originCity={originCity}&smokingAllowed=false"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        nonSmokingOffers!.TotalCount.Should().Be(2);

        // Need with preferences vs without preferences
        await CreateNeedAsync(client, originCity, destCity, 11m, 1, startAt, "Medium", true, false, true);
        await CreateNeedAsync(client, originCity, destCity, 8m, 1, startAt.AddHours(1));

        var filteredNeeds = await (await client.GetAsync(
            $"api/v1/TransportNeeds?originCity={originCity}&luggageSize=Medium&petsAllowed=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        filteredNeeds!.TotalCount.Should().Be(1);
        filteredNeeds.Items[0].LuggageSize.Should().Be("Medium");
        filteredNeeds.Items[0].PetsAllowed.Should().BeTrue();
        filteredNeeds.Items[0].SmokingAllowed.Should().BeFalse();
        filteredNeeds.Items[0].FlexiblePickup.Should().BeTrue();

        // Invalid luggageSize filter returns 400 BadRequest
        (await client.GetAsync($"api/v1/TransportOffers?originCity={originCity}&luggageSize=Invalid"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TransportOffers_LuggageFilterMatchesAtLeastRequestedSize_AndExcludesFullOffersByDefault()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        var driverToken = await RegisterAsync(driverClient, $"lug-drv-{Guid.NewGuid():N}@rideshare.ee");
        var passengerToken = await RegisterAsync(passengerClient, $"lug-pas-{Guid.NewGuid():N}@rideshare.ee");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Parnu-{tag}";
        var destCity = $"Tartu-{tag}";
        var startAt = DateTime.UtcNow.AddDays(3);

        await CreateOfferAsync(driverClient, originCity, destCity, 8m, 2, startAt, "None");
        await CreateOfferAsync(driverClient, originCity, destCity, 10m, 2, startAt.AddHours(1), "Small");
        await CreateOfferAsync(driverClient, originCity, destCity, 12m, 2, startAt.AddHours(2), "Medium");
        await CreateOfferAsync(driverClient, originCity, destCity, 14m, 2, startAt.AddHours(3), "Large");
        await CreateOfferAsync(driverClient, originCity, destCity, 9m, 2, startAt.AddHours(4), null);

        // Create a 1-seat offer and book it completely so RemainingSeatCount == 0
        var fullOfferResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "555FUL" },
            AvailableSeatCount = 1,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = startAt.AddHours(5),
            LuggageSize = "Large"
        });
        fullOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var fullOffer = (await fullOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var matchResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{fullOffer.Id}",
            new RideShare.Application.DTOs.Transport.RequestForOfferRequest { PersonCount = 1 });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await matchResp.Content.ReadFromJsonAsync<RideShare.Application.DTOs.Transport.TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Default browse excludes the full offer (returns 5 open offers)
        var defaultResults = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        defaultResults!.TotalCount.Should().Be(5);
        defaultResults.Items.Should().NotContain(x => x.Id == fullOffer.Id);

        // includeFull=true includes the full offer (returns 6 offers)
        var withFullResults = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&includeFull=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        withFullResults!.TotalCount.Should().Be(6);
        withFullResults.Items.Should().ContainSingle(x => x.Id == fullOffer.Id && x.RemainingSeatCount == 0);

        // luggageSize=Small matches Small, Medium, Large (excludes None, null, and full Large by default)
        var smallLuggage = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&luggageSize=Small"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        smallLuggage!.Items.Select(x => x.LuggageSize).Should().BeEquivalentTo(["Small", "Medium", "Large"]);

        // luggageSize=Medium matches Medium and Large
        var mediumLuggage = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&luggageSize=Medium"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        mediumLuggage!.Items.Select(x => x.LuggageSize).Should().BeEquivalentTo(["Medium", "Large"]);

        // luggageSize=None matches None, Small, Medium, Large (excludes null)
        var noneLuggage = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&luggageSize=None"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        noneLuggage!.Items.Select(x => x.LuggageSize).Should().BeEquivalentTo(["None", "Small", "Medium", "Large"]);

        // luggageSize=Large with includeFull=true includes both open and full Large offers
        var largeWithFull = await (await passengerClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&luggageSize=Large&includeFull=true"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        largeWithFull!.TotalCount.Should().Be(2);
    }

    private static async Task CreateOfferAsync(
        HttpClient client,
        string originCity,
        string destCity,
        decimal price,
        int seats,
        DateTime startAt,
        string? luggageSize = null,
        bool? petsAllowed = null,
        bool? smokingAllowed = null,
        bool? flexiblePickup = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "123ABC" },
            AvailableSeatCount = seats,
            Price = price,
            AcceptedPaymentMethods = price > 0 ? ["Cash"] : null,
            IsAd = true,
            StartAt = startAt,
            LuggageSize = luggageSize,
            PetsAllowed = petsAllowed,
            SmokingAllowed = smokingAllowed,
            FlexiblePickup = flexiblePickup
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private static async Task CreateNeedAsync(
        HttpClient client,
        string originCity,
        string destCity,
        decimal price,
        int persons,
        DateTime startAt,
        string? luggageSize = null,
        bool? petsAllowed = null,
        bool? smokingAllowed = null,
        bool? flexiblePickup = null)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            PersonCount = persons,
            Price = price,
            IsAd = true,
            StartAt = startAt,
            LuggageSize = luggageSize,
            PetsAllowed = petsAllowed,
            SmokingAllowed = smokingAllowed,
            FlexiblePickup = flexiblePickup
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task TransportOffersAndNeeds_BindCamelCaseAndPascalCaseQueryParams_AndEmitCamelCaseValidationErrors()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client, $"case-compat-{Guid.NewGuid():N}@rideshare.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";
        var startAt = DateTime.UtcNow.Date.AddDays(3).AddHours(10);

        await CreateOfferAsync(client, originCity, destCity, 12m, 2, startAt, luggageSize: "Medium", petsAllowed: true);
        await CreateNeedAsync(client, originCity, destCity, 12m, 2, startAt, luggageSize: "Medium", petsAllowed: true);

        // Both camelCase and legacy PascalCase query param names bind case-insensitively
        var camelOffers = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={originCity}&destinationCity={destCity}&maxPrice=15&minSeats=2&luggageSize=Medium&petsAllowed=true&sortBy=priceAsc");
        var pascalOffers = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?OriginCity={originCity}&DestinationCity={destCity}&MaxPrice=15&MinSeats=2&LuggageSize=Medium&PetsAllowed=true&SortBy=priceAsc");

        camelOffers!.TotalCount.Should().Be(1);
        pascalOffers!.TotalCount.Should().Be(1);
        camelOffers.Items[0].Id.Should().Be(pascalOffers.Items[0].Id);

        var camelNeeds = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportNeeds?originCity={originCity}&destinationCity={destCity}&maxPrice=15&minSeats=2&luggageSize=Medium&petsAllowed=true&sortBy=priceAsc");
        var pascalNeeds = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportNeeds?OriginCity={originCity}&DestinationCity={destCity}&MaxPrice=15&MinSeats=2&LuggageSize=Medium&PetsAllowed=true&SortBy=priceAsc");

        camelNeeds!.TotalCount.Should().Be(1);
        pascalNeeds!.TotalCount.Should().Be(1);
        camelNeeds.Items[0].Id.Should().Be(pascalNeeds.Items[0].Id);

        // ValidationProblemDetails.Errors keys use camelCase query parameter names
        var invalidResp = await client.GetAsync(
            "api/v1/TransportOffers?maxPrice=-1&minSeats=0&sortBy=bogus&luggageSize=Huge&paymentMethod=Crypto&minRating=6&utcOffsetMinutes=999&departureWindows=Midnight");
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await invalidResp.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("maxPrice");
        problem.Errors.Should().ContainKey("minSeats");
        problem.Errors.Should().ContainKey("sortBy");
        problem.Errors.Should().ContainKey("luggageSize");
        problem.Errors.Should().ContainKey("paymentMethod");
        problem.Errors.Should().ContainKey("minRating");
        problem.Errors.Should().ContainKey("utcOffsetMinutes");
        problem.Errors.Should().ContainKey("departureWindows[0]");
    }
}