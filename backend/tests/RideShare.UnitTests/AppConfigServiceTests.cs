using FluentAssertions;
using Microsoft.Extensions.Options;
using RideShare.Application.Common;
using RideShare.Application.Services;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class AppConfigServiceTests
{
    [Fact]
    public void GetClientConfig_WhenOptionsOmittedOrWhitespace_ReturnsSafeNonNullDefaults()
    {
        var options = new AppConfigOptions
        {
            IosMinVersion = "  ",
            IosLatestVersion = null,
            IosStoreUrl = " ",
            AndroidMinVersion = null,
            AndroidLatestVersion = "",
            AndroidStoreUrl = null,
            MaintenanceMode = false,
            MaintenanceMessage = "   ",
            SupportEmail = null,
            PrivacyPolicyUrl = "",
            TermsOfServiceUrl = null
        };

        var service = new AppConfigService(options);
        var config = service.GetClientConfig();

        config.IosMinVersion.Should().Be(AppConfigOptions.DefaultVersion);
        config.IosLatestVersion.Should().Be(AppConfigOptions.DefaultVersion);
        config.IosStoreUrl.Should().BeEmpty();
        config.AndroidMinVersion.Should().Be(AppConfigOptions.DefaultVersion);
        config.AndroidLatestVersion.Should().Be(AppConfigOptions.DefaultVersion);
        config.AndroidStoreUrl.Should().BeEmpty();
        config.MaintenanceMode.Should().BeFalse();
        config.MaintenanceMessage.Should().BeEmpty();
        config.SupportEmail.Should().Be(AppConfigOptions.DefaultSupportEmail);
        config.PrivacyPolicyUrl.Should().Be($"{FrontendOptions.DefaultBaseUrl}/privacy");
        config.TermsOfServiceUrl.Should().Be($"{FrontendOptions.DefaultBaseUrl}/terms");
    }

    [Fact]
    public void GetClientConfig_WhenMinVersionSetWithoutLatest_DefaultsLatestToMinAndResolvesFrontendLegalUrls()
    {
        var options = new AppConfigOptions
        {
            IosMinVersion = " 2.1.0 ",
            AndroidMinVersion = "2.2.0"
        };
        var frontendUrlProvider = new FrontendUrlProvider(Options.Create(new FrontendOptions
        {
            BaseUrl = "https://app.rideshare.ee/"
        }));

        var service = new AppConfigService(options, frontendUrlProvider);
        var config = service.GetClientConfig();

        config.IosMinVersion.Should().Be("2.1.0");
        config.IosLatestVersion.Should().Be("2.1.0");
        config.AndroidMinVersion.Should().Be("2.2.0");
        config.AndroidLatestVersion.Should().Be("2.2.0");
        config.PrivacyPolicyUrl.Should().Be("https://app.rideshare.ee/privacy");
        config.TermsOfServiceUrl.Should().Be("https://app.rideshare.ee/terms");
    }

    [Fact]
    public void GetClientConfig_WhenAllValuesConfigured_ReturnsTrimmedConfiguredValues()
    {
        var options = new AppConfigOptions
        {
            IosMinVersion = " 1.2.0 ",
            IosLatestVersion = " 1.5.0 ",
            IosStoreUrl = " https://apps.apple.com/app/id123456 ",
            AndroidMinVersion = " 1.1.0 ",
            AndroidLatestVersion = " 1.4.0 ",
            AndroidStoreUrl = " https://play.google.com/store/apps/details?id=ee.rideshare.app ",
            MaintenanceMode = true,
            MaintenanceMessage = " Scheduled maintenance until 18:00 UTC. ",
            SupportEmail = " help@rideshare.ee ",
            PrivacyPolicyUrl = " https://legal.rideshare.ee/privacy ",
            TermsOfServiceUrl = " https://legal.rideshare.ee/terms "
        };

        var service = new AppConfigService(options);
        var config = service.GetClientConfig();

        config.IosMinVersion.Should().Be("1.2.0");
        config.IosLatestVersion.Should().Be("1.5.0");
        config.IosStoreUrl.Should().Be("https://apps.apple.com/app/id123456");
        config.AndroidMinVersion.Should().Be("1.1.0");
        config.AndroidLatestVersion.Should().Be("1.4.0");
        config.AndroidStoreUrl.Should().Be("https://play.google.com/store/apps/details?id=ee.rideshare.app");
        config.MaintenanceMode.Should().BeTrue();
        config.MaintenanceMessage.Should().Be("Scheduled maintenance until 18:00 UTC.");
        config.SupportEmail.Should().Be("help@rideshare.ee");
        config.PrivacyPolicyUrl.Should().Be("https://legal.rideshare.ee/privacy");
        config.TermsOfServiceUrl.Should().Be("https://legal.rideshare.ee/terms");
    }
}