using RideShare.Application.Common;
using RideShare.Application.DTOs.App;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public class AppConfigService : IAppConfigService
{
    private readonly AppConfigOptions _options;
    private readonly IFrontendUrlProvider? _frontendUrlProvider;

    public AppConfigService(
        AppConfigOptions options,
        IFrontendUrlProvider? frontendUrlProvider = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _frontendUrlProvider = frontendUrlProvider;
    }

    public AppClientConfigModel GetClientConfig()
    {
        var iosMinVersion = ResolveNonEmpty(_options.IosMinVersion, AppConfigOptions.DefaultVersion);
        var iosLatestVersion = ResolveNonEmpty(_options.IosLatestVersion, iosMinVersion);
        var androidMinVersion = ResolveNonEmpty(_options.AndroidMinVersion, AppConfigOptions.DefaultVersion);
        var androidLatestVersion = ResolveNonEmpty(_options.AndroidLatestVersion, androidMinVersion);

        return new AppClientConfigModel
        {
            IosMinVersion = iosMinVersion,
            IosLatestVersion = iosLatestVersion,
            IosStoreUrl = ResolveNonEmpty(_options.IosStoreUrl, string.Empty),
            AndroidMinVersion = androidMinVersion,
            AndroidLatestVersion = androidLatestVersion,
            AndroidStoreUrl = ResolveNonEmpty(_options.AndroidStoreUrl, string.Empty),
            MaintenanceMode = _options.MaintenanceMode,
            MaintenanceMessage = ResolveNonEmpty(_options.MaintenanceMessage, string.Empty),
            SupportEmail = ResolveNonEmpty(_options.SupportEmail, AppConfigOptions.DefaultSupportEmail),
            PrivacyPolicyUrl = ResolveNonEmpty(_options.PrivacyPolicyUrl, BuildFrontendUrl("/privacy")),
            TermsOfServiceUrl = ResolveNonEmpty(_options.TermsOfServiceUrl, BuildFrontendUrl("/terms"))
        };
    }

    private string BuildFrontendUrl(string relativePath) =>
        _frontendUrlProvider?.BuildUrl(relativePath) ?? $"{FrontendOptions.DefaultBaseUrl}{relativePath}";

    private static string ResolveNonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}