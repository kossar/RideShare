namespace RideShare.Infrastructure.Services;

public sealed class PushNotificationsOptions
{
    public const string SectionName = "PushNotifications";
    public const string LoggingProvider = "Logging";
    public const string FcmProvider = "Fcm";

    public string Provider { get; set; } = LoggingProvider;
    public int MaxQueueCapacity { get; set; } = 4096;
    public int MaxConcurrency { get; set; } = 8;
    public int MaxRetryAttempts { get; set; } = 3;
    public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan ShutdownDrainTimeout { get; set; } = TimeSpan.FromSeconds(15);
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