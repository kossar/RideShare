namespace RideShare.Infrastructure.Services;

public sealed class PushNotificationsOptions
{
    public const string SectionName = "PushNotifications";
    public const string LoggingProvider = "Logging";
    public const string FcmProvider = "Fcm";

    public string Provider { get; set; } = LoggingProvider;
    public FcmPushOptions Fcm { get; set; } = new();
}

public sealed class FcmPushOptions
{
    public const string DefaultApiBaseUrl = "https://fcm.googleapis.com/";
    public const string DefaultTokenEndpoint = "https://oauth2.googleapis.com/token";
    public const string MessagingScope = "https://www.googleapis.com/auth/firebase.messaging";

    public string? ProjectId { get; set; }
    public string? ServiceAccountJson { get; set; }
    public string? CredentialsPath { get; set; }
    public string ApiBaseUrl { get; set; } = DefaultApiBaseUrl;
    public string? TokenEndpoint { get; set; }
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);
}