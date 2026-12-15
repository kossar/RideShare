using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.API.Configuration;
using RideShare.IntegrationTests.Factories;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class DeepLinksWellKnownTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public DeepLinksWellKnownTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task WellKnownEndpoints_WhenUnconfigured_Return404WithoutRedirects()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var aasaResponse = await client.GetAsync("/.well-known/apple-app-site-association");
        aasaResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        aasaResponse.Headers.CacheControl?.NoStore.Should().BeTrue();

        var assetLinksResponse = await client.GetAsync("/.well-known/assetlinks.json");
        assetLinksResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        assetLinksResponse.Headers.CacheControl?.NoStore.Should().BeTrue();
    }

    [Theory]
    [InlineData("DeepLinks:AppleTeamId", "ABCDE12345")]
    [InlineData("DeepLinks:IosBundleId", "ee.rideshare.app")]
    public async Task AppleAppSiteAssociation_WhenPartiallyConfigured_Returns404(string key, string value)
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.UseSetting(key, value);
        });
        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/.well-known/apple-app-site-association");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("DeepLinks:AndroidPackageName", "ee.rideshare.app")]
    [InlineData("DeepLinks:AndroidSha256CertFingerprints:0", "14:6D:E9:83:C5:73:06:50:D8:EE:B9:95:2F:34:FC:64:16:A0:83:42:E6:1D:BE:A8:8A:04:96:B2:3F:CF:44:E5")]
    public async Task AssetLinks_WhenPartiallyConfigured_Returns404(string key, string value)
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.UseSetting(key, value);
        });
        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/.well-known/assetlinks.json");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AppleAppSiteAssociation_WhenConfiguredWithAppleAppId_ReturnsValidAasaJson()
    {
        const string expectedAppId = "ABCDE12345.ee.rideshare.app";

        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.UseSetting("DeepLinks:AppleAppId", expectedAppId);
        });
        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/.well-known/apple-app-site-association");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.Public.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(DeepLinksOptions.DefaultCacheMaxAgeSeconds));

        var rawJson = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(rawJson);
        var applinks = document.RootElement.GetProperty("applinks");
        applinks.GetProperty("apps").GetArrayLength().Should().Be(0);

        var details = applinks.GetProperty("details");
        details.GetArrayLength().Should().Be(1);

        var detail = details[0];
        detail.GetProperty("appID").GetString().Should().Be(expectedAppId);
        detail.GetProperty("appIDs").EnumerateArray().Select(x => x.GetString())
            .Should().Equal(expectedAppId);

        var expectedPaths = new[]
        {
            "/transportoffers/*",
            "/transportneeds/*",
            "/my-schedule*",
            "/identity/confirm-email*",
            "/identity/reset-password*",
            "/trip/*",
            "/trips/*"
        };

        detail.GetProperty("paths").EnumerateArray().Select(x => x.GetString())
            .Should().Contain(expectedPaths);

        detail.GetProperty("components").EnumerateArray()
            .Select(c => c.GetProperty("/").GetString())
            .Should().Contain(expectedPaths);

        // Android remains 404 when unconfigured
        var androidResponse = await client.GetAsync("/.well-known/assetlinks.json");
        androidResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AppleAppSiteAssociation_WhenConfiguredWithTeamAndBundleIdAndCustomPaths_UsesComposedAppIdAndCustomSettings()
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.UseSetting("DeepLinks:AppleTeamId", "TEAM999888");
            builder.UseSetting("DeepLinks:IosBundleId", "ee.rideshare.mobile");
            builder.UseSetting("DeepLinks:Paths:0", "/transportoffers/*");
            builder.UseSetting("DeepLinks:Paths:1", "/trip/*");
            builder.UseSetting("DeepLinks:CacheMaxAgeSeconds", "900");
        });
        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/.well-known/apple-app-site-association");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        response.Headers.CacheControl!.Public.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(900));

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var detail = document.RootElement.GetProperty("applinks").GetProperty("details")[0];
        detail.GetProperty("appID").GetString().Should().Be("TEAM999888.ee.rideshare.mobile");
        detail.GetProperty("appIDs").EnumerateArray().Select(x => x.GetString())
            .Should().Equal("TEAM999888.ee.rideshare.mobile");
        detail.GetProperty("paths").EnumerateArray().Select(x => x.GetString())
            .Should().Equal("/transportoffers/*", "/trip/*");
        detail.GetProperty("components").EnumerateArray().Select(x => x.GetProperty("/").GetString())
            .Should().Equal("/transportoffers/*", "/trip/*");
    }

    [Fact]
    public async Task AssetLinks_WhenConfigured_ReturnsValidDigitalAssetLinksArray()
    {
        const string packageName = "ee.rideshare.app";
        const string cert1Lower = "14:6d:e9:83:c5:73:06:50:d8:ee:b9:95:2f:34:fc:64:16:a0:83:42:e6:1d:be:a8:8a:04:96:b2:3f:cf:44:e5";
        const string cert2Upper = "AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99:AA:BB:CC:DD:EE:FF:00:11:22:33:44:55:66:77:88:99";

        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            builder.UseSetting("DeepLinks:AndroidPackageName", packageName);
            builder.UseSetting("DeepLinks:AndroidSha256CertFingerprints", $"{cert1Lower},{cert2Upper}");
        });
        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/.well-known/assetlinks.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.Public.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(DeepLinksOptions.DefaultCacheMaxAgeSeconds));

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        document.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        document.RootElement.GetArrayLength().Should().Be(1);

        var statement = document.RootElement[0];
        statement.GetProperty("relation").EnumerateArray().Select(x => x.GetString())
            .Should().Equal("delegate_permission/common.handle_all_urls");

        var target = statement.GetProperty("target");
        target.GetProperty("namespace").GetString().Should().Be("android_app");
        target.GetProperty("package_name").GetString().Should().Be(packageName);
        target.GetProperty("sha256_cert_fingerprints").EnumerateArray().Select(x => x.GetString())
            .Should().Equal(cert1Lower.ToUpperInvariant(), cert2Upper);

        // iOS remains 404 when unconfigured
        var iosResponse = await client.GetAsync("/.well-known/apple-app-site-association");
        iosResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void OpenApiDocument_ExcludesWellKnownDeepLinkEndpoints()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");

        document.Paths.Keys.Should().NotContain(path => path.Contains(".well-known", StringComparison.OrdinalIgnoreCase));
        document.Paths.Keys.Should().NotContain("/.well-known/apple-app-site-association");
        document.Paths.Keys.Should().NotContain("/.well-known/assetlinks.json");
    }
}