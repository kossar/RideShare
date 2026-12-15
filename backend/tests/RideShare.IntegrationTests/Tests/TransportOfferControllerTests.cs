using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Data;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;
using Xunit.Abstractions;

namespace RideShare.IntegrationTests.Tests;

public class TransportOfferControllerTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly ITestOutputHelper _testOutputHelper;

    private string? _token;
    public TransportOfferControllerTests(RideShareWebApplicationFactory factory, ITestOutputHelper testOutputHelper)
    {
        _factory = factory;
        _testOutputHelper = testOutputHelper;
        _client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("test_database_name", "transport_offer_db");
            })
            .CreateClient(new WebApplicationFactoryClientOptions()
            {
                // dont follow redirects
                AllowAutoRedirect = false
            }
            );
    }

    [Fact]
    public async Task TransportOffers_GetAll_ShouldNotBeUnAuthorized()
    {
        //ARRANGE
        var uri = "api/v1/TransportOffers";

        // ACT
        var response = await _client.GetAsync(uri);

        //ASSERT
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }


    [Fact]
    public async Task TransportOffers_GetAll_ShouldReturnTransportOffers()
    {
        //ARRANGE
        var uri = "api/v1/TransportOffers";
        await GetToken();

        var createResp = await _client.PostAsJsonAsync(uri, new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Start 1"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Dest 1"
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "BMW",
                Model = "X5",
                Number = "999TST"
            },
            AvailableSeatCount = 3,
            Price = 15,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        });
        createResp.EnsureSuccessStatusCode();

        // ACT
        var response = await _client.GetAsync(uri);

        //ASSERT
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        var data = JsonHelper.DeserializeWithWebDefaults<PagedResult<TransportAdListModel>>(body);

        Assert.NotNull(data);
        Assert.NotEmpty(data!.Items);
    }

    [Fact]
    public async Task TransportOffers_Add_ShouldAdd()
    {
        //ARRANGE
        await GetToken();
        var uri = "api/v1/TransportOffers";

        var dto = new CreateUpdateTransportOfferModel()
        {
            StartLocation = new CreateUpdateLocationModel()
            {
                Address = "xxx",
                City = "Tallinn",
                Country = "Eesti",
            },
            DestinationLocation = new CreateUpdateLocationModel()
            {
                Address = "ggg",
                City = "hhh",
                Country = "Eesti",
            },
            Vehicle = new CreateUpdateVehicleModel()
            {
                Number = "hhhh",
            },
            AvailableSeatCount = 1,
            Price = 10,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            Description = null,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        //ASSERT
        response.EnsureSuccessStatusCode();
        var data = await response.GetResultAsync<TransportOfferModel>();

        Assert.NotNull(data);
        Assert.True(data.Id != Guid.Empty);
        Assert.True(data.UserId != Guid.Empty);
        //Assert.Equal(dto.StartLocationId, data?.StartLocationId);
        //Assert.Equal(dto.DestinationLocationId, data?.DestinationLocationId);
        //Assert.Equal(dto.VehicleId, data?.VehicleId);
        Assert.Equal(dto.AvailableSeatCount, data?.AvailableSeatCount);
        Assert.Equal(dto.Price, data?.Price);
        Assert.Equal(dto.IsAd, data?.IsAd);
        Assert.Equal(dto.Description, data?.Description);
    }

    //[Fact]
    //public async Task TransportOffers_Add_ShouldAddAndGetByID()
    //{
    //    //ARRANGE
    //    await GetToken();
    //    var uri = "api/v1/TransportOffers";

    //    var dto = new TransportOfferAddModel
    //    {
    //        Make = "BMW",
    //        Model = "XĆ„ā‚¬Ä€Ā¤",
    //        Number = "FFF000"
    //    };

    //    // ACT

    //    var response = await _client.PostAsJsonAsync(uri, dto);
    //    response.EnsureSuccessStatusCode();
    //    var data = await response.GetResultAsync<TransportOfferModel>();
    //    Assert.NotNull(data);


    //    var responseGetById = await _client.GetAsync($"{uri}/{data?.Id}");

    //    var dataGetById = await responseGetById.GetResultAsync<TransportOfferModel>();
    //    //ASSERT
    //    responseGetById.EnsureSuccessStatusCode();

    //    Assert.Equal(dto.Make, dataGetById?.Make);
    //    Assert.Equal(dto.Model, dataGetById?.Model);
    //    Assert.Equal(dto.Number, dataGetById?.Number);
    //}

    //[Fact]
    //public async Task TransportOffers_Add_ShouldNotAdd()
    //{
    //    //ARRANGE
    //    await GetToken();
    //    var uri = "api/v1/TransportOffers";

    //    var dto = new TransportOfferAddModel
    //    {
    //        Make = "BMW",
    //        Model = "XĆ„ā‚¬Ä€Ā¤",
    //        Number = null
    //    };
    //    // ACT
    //    var response = await _client.PostAsJsonAsync(uri, dto);

    //    //ASSERT
    //    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    //}



    private async Task GetToken()
    {
        if (_token != null)
        {
            return;
        }
        var uri = "api/v1/Account/Login";

        var dto = new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        };
        var response = await _client.PostAsJsonAsync(uri, dto);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        var data = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);
        _token = data?.Token;
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _token);
    }

}