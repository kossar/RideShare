using Microsoft.Extensions.Options;

namespace RideShare.Infrastructure.Services;

public sealed class PushNotificationsOptionsValidator : IValidateOptions<PushNotificationsOptions>
{
    public ValidateOptionsResult Validate(string? name, PushNotificationsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = ValidateCore(options);
        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    internal static void ValidateForFcmOrThrow(PushNotificationsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = ValidateFcmSection(options.Fcm);
        if (failures.Count > 0)
        {
            throw new OptionsValidationException(
                PushNotificationsOptions.SectionName,
                typeof(PushNotificationsOptions),
                failures);
        }
    }

    private static List<string> ValidateCore(PushNotificationsOptions options)
    {
        var failures = new List<string>();
        if (options.MaxQueueCapacity <= 0)
        {
            failures.Add("PushNotifications:MaxQueueCapacity must be greater than zero.");
        }

        if (options.MaxConcurrency <= 0)
        {
            failures.Add("PushNotifications:MaxConcurrency must be greater than zero.");
        }

        if (options.MaxRetryAttempts < 0)
        {
            failures.Add("PushNotifications:MaxRetryAttempts must be zero or greater.");
        }

        if (options.InitialRetryDelay < TimeSpan.Zero)
        {
            failures.Add("PushNotifications:InitialRetryDelay must be zero or greater.");
        }

        if (options.MaxRetryDelay < TimeSpan.Zero)
        {
            failures.Add("PushNotifications:MaxRetryDelay must be zero or greater.");
        }
        else if (options.MaxRetryDelay < options.InitialRetryDelay)
        {
            failures.Add("PushNotifications:MaxRetryDelay must be greater than or equal to PushNotifications:InitialRetryDelay.");
        }

        if (options.ShutdownDrainTimeout <= TimeSpan.Zero)
        {
            failures.Add("PushNotifications:ShutdownDrainTimeout must be greater than zero.");
        }

        var provider = string.IsNullOrWhiteSpace(options.Provider)
            ? PushNotificationsOptions.LoggingProvider
            : options.Provider.Trim();

        if (string.Equals(provider, PushNotificationsOptions.LoggingProvider, StringComparison.OrdinalIgnoreCase))
        {
            return failures;
        }

        if (!string.Equals(provider, PushNotificationsOptions.FcmProvider, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add(
                $"PushNotifications:Provider must be '{PushNotificationsOptions.LoggingProvider}' or '{PushNotificationsOptions.FcmProvider}'.");
            return failures;
        }

        failures.AddRange(ValidateFcmSection(options.Fcm));
        return failures;
    }

    private static List<string> ValidateFcmSection(FcmPushOptions? fcm)
    {
        var failures = new List<string>();
        if (fcm == null)
        {
            failures.Add("PushNotifications:Fcm configuration section is required when Provider is 'Fcm'.");
            return failures;
        }

        if (string.IsNullOrWhiteSpace(fcm.ProjectId))
        {
            failures.Add("PushNotifications:Fcm:ProjectId is required when Provider is 'Fcm'.");
        }

        if (fcm.RequestTimeout <= TimeSpan.Zero)
        {
            failures.Add("PushNotifications:Fcm:RequestTimeout must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(fcm.ApiBaseUrl)
            || !Uri.TryCreate(fcm.ApiBaseUrl.Trim(), UriKind.Absolute, out var apiUri)
            || (apiUri.Scheme != Uri.UriSchemeHttp && apiUri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("PushNotifications:Fcm:ApiBaseUrl must be a valid absolute http/https URI.");
        }

        if (!string.IsNullOrWhiteSpace(fcm.TokenEndpoint)
            && (!Uri.TryCreate(fcm.TokenEndpoint.Trim(), UriKind.Absolute, out var tokenUri)
                || (tokenUri.Scheme != Uri.UriSchemeHttp && tokenUri.Scheme != Uri.UriSchemeHttps)))
        {
            failures.Add("PushNotifications:Fcm:TokenEndpoint must be a valid absolute http/https URI.");
        }

        if (string.IsNullOrWhiteSpace(fcm.ServiceAccountJson)
            && string.IsNullOrWhiteSpace(fcm.CredentialsPath))
        {
            failures.Add(
                "Either PushNotifications:Fcm:ServiceAccountJson or PushNotifications:Fcm:CredentialsPath must be configured when Provider is 'Fcm'.");
            return failures;
        }

        try
        {
            using var credentials = FcmServiceAccountCredentials.Load(fcm);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            failures.Add(ex.Message);
        }

        return failures;
    }
}