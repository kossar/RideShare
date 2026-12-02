using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SecurityConfigTests : IClassFixture<AccountWebApplicationFactory<Program>>
{
    private readonly AccountWebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public SecurityConfigTests(AccountWebApplicationFactory<Program> factory)
    {
        _factory = factory;
        _client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            })
            .CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
    }

    [Fact]
    public async Task Health_Endpoint_ShouldReturnOk()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cors_AllowedOrigin_ShouldReturnAllowOriginHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "http://localhost:3000");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values));
        Assert.Contains("http://localhost:3000", values);
    }

    [Fact]
    public async Task Cors_DisallowedOrigin_ShouldNotReturnAllowOriginHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://evil.example.com");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void Startup_ShortJwtKey_ShouldThrowInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("JWT:Key", "too-short");
            });
            _ = factory.CreateClient();
        });
    }
}