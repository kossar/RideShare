using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.Common;
using RideShare.Application.DTOs.App;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AppConfigControllerTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AppConfigControllerTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetConfig_AnonymousRequest_ReturnsDefaultNonNullConfigAndCacheControlHeader()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("api/v1/App/config");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/json");
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.Public.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(AppConfigOptions.CacheMaxAgeSeconds));

        var payload = await response.Content.ReadFromJsonAsync<AppClientConfigModel>();
        payload.Should().NotBeNull();
        payload!.IosMinVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.IosLatestVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.IosStoreUrl.Should().BeEmpty();
        payload.AndroidMinVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.AndroidLatestVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.AndroidStoreUrl.Should().BeEmpty();
        payload.MaintenanceMode.Should().BeFalse();
        payload.MaintenanceMessage.Should().BeEmpty();
        payload.SupportEmail.Should().Be(AppConfigOptions.DefaultSupportEmail);
        payload.PrivacyPolicyUrl.Should().Be("http://localhost:3000/privacy");
        payload.TermsOfServiceUrl.Should().Be("http://localhost:3000/terms");
    }

    [Fact]
    public async Task GetConfig_WhenConfiguredInAppSettings_BindsAllOptionsAndPreservesCacheHeaders()
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString("N"));
            builder.UseSetting("AppConfig:IosMinVersion", "1.3.0");
            builder.UseSetting("AppConfig:IosLatestVersion", "1.6.2");
            builder.UseSetting("AppConfig:IosStoreUrl", "https://apps.apple.com/app/id987654321");
            builder.UseSetting("AppConfig:AndroidMinVersion", "1.4.0");
            builder.UseSetting("AppConfig:AndroidLatestVersion", "1.7.0");
            builder.UseSetting("AppConfig:AndroidStoreUrl", "https://play.google.com/store/apps/details?id=ee.rideshare.app");
            builder.UseSetting("AppConfig:MaintenanceMode", "true");
            builder.UseSetting("AppConfig:MaintenanceMessage", "Database upgrade in progress.");
            builder.UseSetting("AppConfig:SupportEmail", "support@rideshare.ee");
            builder.UseSetting("AppConfig:PrivacyPolicyUrl", "https://rideshare.ee/legal/privacy");
            builder.UseSetting("AppConfig:TermsOfServiceUrl", "https://rideshare.ee/legal/terms");
        });

        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("api/v1/App/config");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.Public.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromSeconds(AppConfigOptions.CacheMaxAgeSeconds));

        var payload = await response.Content.ReadFromJsonAsync<AppClientConfigModel>();
        payload.Should().NotBeNull();
        payload!.IosMinVersion.Should().Be("1.3.0");
        payload.IosLatestVersion.Should().Be("1.6.2");
        payload.IosStoreUrl.Should().Be("https://apps.apple.com/app/id987654321");
        payload.AndroidMinVersion.Should().Be("1.4.0");
        payload.AndroidLatestVersion.Should().Be("1.7.0");
        payload.AndroidStoreUrl.Should().Be("https://play.google.com/store/apps/details?id=ee.rideshare.app");
        payload.MaintenanceMode.Should().BeTrue();
        payload.MaintenanceMessage.Should().Be("Database upgrade in progress.");
        payload.SupportEmail.Should().Be("support@rideshare.ee");
        payload.PrivacyPolicyUrl.Should().Be("https://rideshare.ee/legal/privacy");
        payload.TermsOfServiceUrl.Should().Be("https://rideshare.ee/legal/terms");
    }

    [Fact]
    public async Task GetConfig_WhenOptionalConfigValuesCleared_FallsBackToSafeNonNullDefaults()
    {
        using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString("N"));
            builder.UseSetting("Frontend:BaseUrl", "https://mobile.rideshare.ee");
            builder.UseSetting("AppConfig:IosMinVersion", "2.0.0");
            builder.UseSetting("AppConfig:IosLatestVersion", "");
            builder.UseSetting("AppConfig:AndroidMinVersion", "");
            builder.UseSetting("AppConfig:AndroidLatestVersion", "");
            builder.UseSetting("AppConfig:SupportEmail", "");
            builder.UseSetting("AppConfig:PrivacyPolicyUrl", "");
            builder.UseSetting("AppConfig:TermsOfServiceUrl", "");
        });

        using var client = configuredFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("api/v1/App/config");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await response.Content.ReadFromJsonAsync<AppClientConfigModel>();
        payload.Should().NotBeNull();
        payload!.IosMinVersion.Should().Be("2.0.0");
        payload.IosLatestVersion.Should().Be("2.0.0");
        payload.AndroidMinVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.AndroidLatestVersion.Should().Be(AppConfigOptions.DefaultVersion);
        payload.SupportEmail.Should().Be(AppConfigOptions.DefaultSupportEmail);
        payload.PrivacyPolicyUrl.Should().Be("https://mobile.rideshare.ee/privacy");
        payload.TermsOfServiceUrl.Should().Be("https://mobile.rideshare.ee/terms");
    }
}