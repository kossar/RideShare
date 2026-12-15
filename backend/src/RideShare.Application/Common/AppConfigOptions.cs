namespace RideShare.Application.Common;

public sealed class AppConfigOptions
{
    public const string SectionName = "AppConfig";
    public const string DefaultVersion = "1.0.0";
    public const string DefaultSupportEmail = "rideshare@info.ee";
    public const int CacheMaxAgeSeconds = 300;

    public string? IosMinVersion { get; set; }
    public string? IosLatestVersion { get; set; }
    public string? IosStoreUrl { get; set; }
    public string? AndroidMinVersion { get; set; }
    public string? AndroidLatestVersion { get; set; }
    public string? AndroidStoreUrl { get; set; }
    public bool MaintenanceMode { get; set; }
    public string? MaintenanceMessage { get; set; }
    public string? SupportEmail { get; set; }
    public string? PrivacyPolicyUrl { get; set; }
    public string? TermsOfServiceUrl { get; set; }
}