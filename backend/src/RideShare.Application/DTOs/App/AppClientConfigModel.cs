namespace RideShare.Application.DTOs.App;

public class AppClientConfigModel
{
    public string IosMinVersion { get; set; } = string.Empty;
    public string IosLatestVersion { get; set; } = string.Empty;
    public string IosStoreUrl { get; set; } = string.Empty;
    public string AndroidMinVersion { get; set; } = string.Empty;
    public string AndroidLatestVersion { get; set; } = string.Empty;
    public string AndroidStoreUrl { get; set; } = string.Empty;
    public bool MaintenanceMode { get; set; }
    public string MaintenanceMessage { get; set; } = string.Empty;
    public string SupportEmail { get; set; } = string.Empty;
    public string PrivacyPolicyUrl { get; set; } = string.Empty;
    public string TermsOfServiceUrl { get; set; } = string.Empty;
}