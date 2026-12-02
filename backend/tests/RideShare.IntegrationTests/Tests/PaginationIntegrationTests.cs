using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PaginationIntegrationTests : IClassFixture<LocationWebApplicationFactory<Program>>
{
    private readonly LocationWebApplicationFactory<Program> _factory;

    public PaginationIntegrationTests(LocationWebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Locations_Get_RespectsPageAndPageSize_AndClampsMaxPageSize()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "test@user2.ee",
            Password = "Test123"
        });
        loginResp.EnsureSuccessStatusCode();
        var jwt = await loginResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // Seeded user has 5 active locations: request page 1 with pageSize 2
        var page1Resp = await client.GetAsync("api/v1/Locations?page=1&pageSize=2");
        page1Resp.EnsureSuccessStatusCode();
        var page1 = await page1Resp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();

        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page1.PageSize);
        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(3, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);

        // Requesting pageSize=500 must clamp to 100
        var clampedResp = await client.GetAsync("api/v1/Locations?page=-1&pageSize=500");
        clampedResp.EnsureSuccessStatusCode();
        var clamped = await clampedResp.GetResultAsync<PagedResult<CreateUpdateLocationModel>>();

        Assert.Equal(1, clamped.Page);
        Assert.Equal(PaginationParams.MaxPageSize, clamped.PageSize);
        Assert.Equal(5, clamped.Items.Count);
    }

    [Fact]
    public async Task Transports_Latest_ClampsInvalidAndOversizedCount()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var respNegative = await client.GetAsync("api/v1/Transports/Latest?count=-5");
        respNegative.EnsureSuccessStatusCode();
        var negativeItems = await respNegative.GetResultAsync<List<TransportAdListModel>>();
        Assert.NotNull(negativeItems);

        var respLarge = await client.GetAsync("api/v1/Transports/Latest?count=5000");
        respLarge.EnsureSuccessStatusCode();
        var largeItems = await respLarge.GetResultAsync<List<TransportAdListModel>>();
        Assert.NotNull(largeItems);
        Assert.True(largeItems.Count <= PaginationParams.MaxLatestCount);
    }
}