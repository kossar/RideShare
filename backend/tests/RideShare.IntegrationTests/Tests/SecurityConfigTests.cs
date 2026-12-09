using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SecurityConfigTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public SecurityConfigTests(RideShareWebApplicationFactory factory)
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

    [Theory]
    [InlineData("http://localhost:3000")]
    [InlineData("http://localhost:5173")]
    public async Task Cors_DevelopmentEnvironment_WithoutManualOverride_ShouldAllowLocalDevOrigins(string origin)
    {
        await using var devFactory = new EnvironmentCorsFactory("Development");
        using var client = devFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var getRequest = new HttpRequestMessage(HttpMethod.Get, "/health");
        getRequest.Headers.Add("Origin", origin);
        var getResponse = await client.SendAsync(getRequest);

        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        Assert.True(getResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var getOrigins));
        Assert.Contains(origin, getOrigins);

        using var preflightRequest = new HttpRequestMessage(HttpMethod.Options, "/api/v1/Faq");
        preflightRequest.Headers.Add("Origin", origin);
        preflightRequest.Headers.Add("Access-Control-Request-Method", "GET");
        preflightRequest.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        var preflightResponse = await client.SendAsync(preflightRequest);

        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        Assert.True(preflightResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var preflightOrigins));
        Assert.Contains(origin, preflightOrigins);
        Assert.True(preflightResponse.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredentials));
        Assert.Contains("true", allowCredentials);
    }

    [Fact]
    public async Task Cors_DevelopmentEnvironment_WithoutManualOverride_ShouldDisallowUntrustedOrigin()
    {
        await using var devFactory = new EnvironmentCorsFactory("Development");
        using var client = devFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://evil.example.com");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("http://localhost:3000")]
    [InlineData("http://localhost:5173")]
    public async Task Cors_ProductionEnvironment_WithoutManualOverride_ShouldNotAllowLocalDevOrigins(string origin)
    {
        await using var prodFactory = new EnvironmentCorsFactory("Production");
        using var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", origin);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void AppSettingsDevelopment_ShouldBeSecretFree_AndConfigureLocalDevOrigins()
    {
        var devSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json");
        Assert.True(File.Exists(devSettingsPath), $"Expected {devSettingsPath} to exist in test output.");

        using var document = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
        var root = document.RootElement;

        Assert.False(root.TryGetProperty("ConnectionStrings", out _));
        Assert.False(root.TryGetProperty("JWT", out _));
        Assert.False(root.TryGetProperty("Email", out _));

        var allowedOrigins = root
            .GetProperty("Cors")
            .GetProperty("AllowedOrigins")
            .EnumerateArray()
            .Select(element => element.GetString())
            .ToArray();

        Assert.Contains("http://localhost:3000", allowedOrigins);
        Assert.Contains("http://localhost:5173", allowedOrigins);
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

    private sealed class EnvironmentCorsFactory(string environmentName) : RideShareWebApplicationFactory
    {
        protected override bool ConfigureDefaultCors => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environmentName);
            builder.UseSetting("test_seed_data", "false");
        }
    }
}