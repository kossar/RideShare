using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public sealed class FcmPushNotificationSender : IPushNotificationTransport, IPushNotificationSender
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ErrorJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly FcmAccessTokenProvider _tokenProvider;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FcmPushNotificationSender> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Uri _sendEndpoint;

    public FcmPushNotificationSender(
        HttpClient httpClient,
        IOptions<PushNotificationsOptions> options,
        FcmAccessTokenProvider tokenProvider,
        IServiceScopeFactory scopeFactory,
        ILogger<FcmPushNotificationSender> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        PushNotificationsOptionsValidator.ValidateForFcmOrThrow(options.Value);

        var fcmOptions = options.Value.Fcm;
        var normalizedBaseUrl = fcmOptions.ApiBaseUrl.Trim().TrimEnd('/') + "/";
        _sendEndpoint = new Uri(
            new Uri(normalizedBaseUrl, UriKind.Absolute),
            $"v1/projects/{Uri.EscapeDataString(fcmOptions.ProjectId!.Trim())}/messages:send");

        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
    {
        _ = await SendWithResultAsync(message, cancellationToken);
    }

    public async Task<PushDeliveryResult> SendWithResultAsync(
        PushNotificationMessage message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(message.PushToken))
        {
            _logger.LogDebug(
                "Skipping FCM push dispatch for user {UserId} on platform {Platform} because push token is empty.",
                message.UserId,
                message.Platform);
            return PushDeliveryResult.Succeeded;
        }

        var normalizedToken = message.PushToken.Trim();
        var payload = BuildPayload(message, normalizedToken);

        try
        {
            var accessToken = await _tokenProvider.GetAccessTokenAsync(
                _httpClient,
                forceRefresh: false,
                cancellationToken);

            using var initialResponse = await PostMessageAsync(payload, accessToken, cancellationToken);
            if (initialResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                var refreshedToken = await _tokenProvider.GetAccessTokenAsync(
                    _httpClient,
                    forceRefresh: true,
                    cancellationToken);

                using var retryResponse = await PostMessageAsync(payload, refreshedToken, cancellationToken);
                return await HandleFcmResponseAsync(retryResponse, message, normalizedToken, cancellationToken);
            }

            return await HandleFcmResponseAsync(initialResponse, message, normalizedToken, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(
                ex,
                "Transient timeout delivering FCM push notification of type {NotificationType} for user {UserId} on platform {Platform}.",
                message.NotificationType,
                message.UserId,
                message.Platform);
            return PushDeliveryResult.TransientFailure("FCM request timed out.", ex);
        }
        catch (Exception ex)
        {
            if (PushNotificationBackgroundService.IsTransientFailure(ex))
            {
                _logger.LogWarning(
                    ex,
                    "Transient error delivering FCM push notification of type {NotificationType} for user {UserId} on platform {Platform}.",
                    message.NotificationType,
                    message.UserId,
                    message.Platform);
                return PushDeliveryResult.TransientFailure(ex.Message, ex);
            }

            _logger.LogWarning(
                ex,
                "Permanent error delivering FCM push notification of type {NotificationType} for user {UserId} on platform {Platform}.",
                message.NotificationType,
                message.UserId,
                message.Platform);
            return PushDeliveryResult.PermanentFailure(ex.Message, ex);
        }
    }

    private async Task<HttpResponseMessage> PostMessageAsync(
        FcmSendRequest payload,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _sendEndpoint)
        {
            Content = JsonContent.Create(payload, options: RequestJsonOptions)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
    }

    private async Task<PushDeliveryResult> HandleFcmResponseAsync(
        HttpResponseMessage response,
        PushNotificationMessage message,
        string normalizedToken,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            _logger.LogDebug(
                "Delivered FCM push notification of type {NotificationType} for user {UserId} on platform {Platform}.",
                message.NotificationType,
                message.UserId,
                message.Platform);
            return PushDeliveryResult.Succeeded;
        }

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var fcmError = TryParseError(responseBody);
        var fcmErrorCode = ExtractFcmErrorCode(fcmError);

        if (IsPermanentTokenError(response.StatusCode, fcmError, fcmErrorCode))
        {
            _logger.LogWarning(
                "FCM rejected push token for user {UserId} on platform {Platform} with permanent error (Status={StatusCode}, FcmStatus={FcmStatus}, FcmErrorCode={FcmErrorCode}); deactivating stale device token.",
                message.UserId,
                message.Platform,
                (int)response.StatusCode,
                fcmError?.Status,
                fcmErrorCode);

            await PruneStaleTokenSafelyAsync(normalizedToken, message.UserId, cancellationToken);
            return PushDeliveryResult.PermanentFailure(
                $"FCM permanent token error (HTTP {(int)response.StatusCode}, Status={fcmError?.Status}, Code={fcmErrorCode}).");
        }

        if (PushNotificationBackgroundService.IsTransientHttpStatusCode(response.StatusCode))
        {
            _logger.LogWarning(
                "FCM push delivery failed with transient HTTP error for user {UserId} on platform {Platform} (Status={StatusCode}, FcmStatus={FcmStatus}, FcmErrorCode={FcmErrorCode}).",
                message.UserId,
                message.Platform,
                (int)response.StatusCode,
                fcmError?.Status,
                fcmErrorCode);
            return PushDeliveryResult.TransientFailure(
                $"FCM transient HTTP error (HTTP {(int)response.StatusCode}, Status={fcmError?.Status}, Code={fcmErrorCode}).");
        }

        _logger.LogWarning(
            "FCM push delivery failed with permanent non-token error for user {UserId} on platform {Platform} (Status={StatusCode}, FcmStatus={FcmStatus}, FcmErrorCode={FcmErrorCode}).",
            message.UserId,
            message.Platform,
            (int)response.StatusCode,
            fcmError?.Status,
            fcmErrorCode);
        return PushDeliveryResult.PermanentFailure(
            $"FCM permanent error (HTTP {(int)response.StatusCode}, Status={fcmError?.Status}, Code={fcmErrorCode}).");
    }

    private async Task PruneStaleTokenSafelyAsync(
        string normalizedToken,
        Guid userId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var deactivatedCount = await unitOfWork.UserDevices.SoftDeleteByPushTokenAsync(
                normalizedToken,
                nowUtc,
                cancellationToken);

            if (deactivatedCount > 0)
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
                _logger.LogInformation(
                    "Deactivated {Count} stale UserDevice record(s) after permanent FCM token error for user {UserId}.",
                    deactivatedCount,
                    userId);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to deactivate stale UserDevice record after permanent FCM token error for user {UserId}.",
                userId);
        }
    }

    internal static FcmSendRequest BuildPayload(PushNotificationMessage message, string normalizedToken)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(message.NotificationType))
        {
            data["type"] = message.NotificationType;
        }

        if (!string.IsNullOrWhiteSpace(message.LinkUrl))
        {
            data["linkUrl"] = message.LinkUrl;
        }

        if (message.RelatedTransportId.HasValue)
        {
            data["relatedTransportId"] = message.RelatedTransportId.Value.ToString("D");
        }

        var isAndroid = string.Equals(message.Platform, "Android", StringComparison.OrdinalIgnoreCase);
        var isIos = string.Equals(message.Platform, "iOS", StringComparison.OrdinalIgnoreCase);

        return new FcmSendRequest(
            new FcmMessagePayload(
                Token: normalizedToken,
                Notification: new FcmNotificationPayload(message.Title, message.Body),
                Data: data.Count > 0 ? data : null,
                Android: isAndroid
                    ? new FcmAndroidConfig(
                        Priority: "HIGH",
                        Notification: new FcmAndroidNotification(ChannelId: "rideshare_notifications"))
                    : null,
                Apns: isIos
                    ? new FcmApnsConfig(
                        Headers: new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["apns-priority"] = "10"
                        },
                        Payload: new FcmApnsPayload(new FcmApsPayload(Sound: "default")))
                    : null));
    }

    private static FcmErrorBody? TryParseError(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            var wrapper = JsonSerializer.Deserialize<FcmErrorEnvelope>(responseBody, ErrorJsonOptions);
            return wrapper?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ExtractFcmErrorCode(FcmErrorBody? error)
    {
        if (error?.Details == null)
        {
            return null;
        }

        foreach (var detail in error.Details)
        {
            if (!string.IsNullOrWhiteSpace(detail.ErrorCode))
            {
                return detail.ErrorCode.Trim();
            }
        }

        return null;
    }

    private static bool IsPermanentTokenError(
        HttpStatusCode statusCode,
        FcmErrorBody? error,
        string? fcmErrorCode)
    {
        if (string.Equals(fcmErrorCode, "UNREGISTERED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fcmErrorCode, "INVALID_ARGUMENT", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (error == null)
        {
            return false;
        }

        if (string.Equals(error.Status, "UNREGISTERED", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (statusCode == HttpStatusCode.NotFound
            && string.Equals(error.Status, "NOT_FOUND", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(error.Message)
                || !error.Message.Contains("project", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (statusCode == HttpStatusCode.BadRequest
            && string.Equals(error.Status, "INVALID_ARGUMENT", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(error.Message)
            && (error.Message.Contains("token", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("registration", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    internal sealed record FcmSendRequest(
        [property: JsonPropertyName("message")] FcmMessagePayload Message);

    internal sealed record FcmMessagePayload(
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("notification")] FcmNotificationPayload Notification,
        [property: JsonPropertyName("data")] IReadOnlyDictionary<string, string>? Data,
        [property: JsonPropertyName("android")] FcmAndroidConfig? Android,
        [property: JsonPropertyName("apns")] FcmApnsConfig? Apns);

    internal sealed record FcmNotificationPayload(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("body")] string Body);

    internal sealed record FcmAndroidConfig(
        [property: JsonPropertyName("priority")] string Priority,
        [property: JsonPropertyName("notification")] FcmAndroidNotification Notification);

    internal sealed record FcmAndroidNotification(
        [property: JsonPropertyName("channel_id")] string ChannelId);

    internal sealed record FcmApnsConfig(
        [property: JsonPropertyName("headers")] IReadOnlyDictionary<string, string> Headers,
        [property: JsonPropertyName("payload")] FcmApnsPayload Payload);

    internal sealed record FcmApnsPayload(
        [property: JsonPropertyName("aps")] FcmApsPayload Aps);

    internal sealed record FcmApsPayload(
        [property: JsonPropertyName("sound")] string Sound);

    private sealed class FcmErrorEnvelope
    {
        [JsonPropertyName("error")]
        public FcmErrorBody? Error { get; set; }
    }

    private sealed class FcmErrorBody
    {
        [JsonPropertyName("code")]
        public int Code { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("details")]
        public List<FcmErrorDetail>? Details { get; set; }
    }

    private sealed class FcmErrorDetail
    {
        [JsonPropertyName("@type")]
        public string? Type { get; set; }

        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }
    }
}