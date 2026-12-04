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

    private static async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Test",
            Lastname = "Filter"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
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

    private static async Task CreateOfferAsync(
        HttpClient client,
        string originCity,
        string destCity,
        decimal price,
        int seats,
        DateTime startAt)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Fabia", Number = "123ABC" },
            AvailableSeatCount = seats,
            Price = price,
            IsAd = true,
            StartAt = startAt
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private static async Task CreateNeedAsync(
        HttpClient client,
        string originCity,
        string destCity,
        decimal price,
        int persons,
        DateTime startAt)
    {
        var resp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            PersonCount = persons,
            Price = price,
            IsAd = true,
            StartAt = startAt
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}