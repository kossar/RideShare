using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace RideShare.Infrastructure.Services;

public sealed class FcmAccessTokenProvider : IDisposable
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly FcmPushOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private FcmServiceAccountCredentials? _credentials;
    private CachedToken? _cachedToken;
    private bool _disposed;

    public FcmAccessTokenProvider(
        IOptions<PushNotificationsOptions> options,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        PushNotificationsOptionsValidator.ValidateForFcmOrThrow(options.Value);

        _options = options.Value.Fcm;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<string> GetAccessTokenAsync(
        HttpClient httpClient,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(httpClient);

        var now = _timeProvider.GetUtcNow();
        if (!forceRefresh && TryGetValidCachedToken(now, out var cachedAccessToken))
        {
            return cachedAccessToken;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            now = _timeProvider.GetUtcNow();
            if (!forceRefresh && TryGetValidCachedToken(now, out cachedAccessToken))
            {
                return cachedAccessToken;
            }

            _credentials ??= FcmServiceAccountCredentials.Load(_options);
            var assertion = _credentials.CreateClientAssertionJwt(now);

            using var request = new HttpRequestMessage(HttpMethod.Post, _credentials.TokenEndpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = assertion
                })
            };

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var isTransient = PushNotificationBackgroundService.IsTransientHttpStatusCode(response.StatusCode);
                throw new FcmTokenAcquisitionException(
                    $"FCM OAuth token endpoint returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode,
                    isTransient);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var tokenResponse = await JsonSerializer.DeserializeAsync<OAuthTokenResponse>(
                stream,
                JsonOptions,
                cancellationToken);

            if (tokenResponse == null || string.IsNullOrWhiteSpace(tokenResponse.AccessToken))
            {
                throw new FcmTokenAcquisitionException("FCM OAuth token response did not include an access_token.");
            }

            var expiresInSeconds = tokenResponse.ExpiresIn > 0 ? tokenResponse.ExpiresIn : 3600;
            var margin = TimeSpan.FromSeconds(
                Math.Min(RefreshMargin.TotalSeconds, Math.Max(1, expiresInSeconds / 2.0)));

            var accessToken = tokenResponse.AccessToken.Trim();
            var expiresAtUtc = _timeProvider.GetUtcNow().AddSeconds(expiresInSeconds) - margin;
            Volatile.Write(ref _cachedToken, new CachedToken(accessToken, expiresAtUtc));

            return accessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private bool TryGetValidCachedToken(DateTimeOffset now, out string accessToken)
    {
        var cached = Volatile.Read(ref _cachedToken);
        if (cached != null && !string.IsNullOrEmpty(cached.AccessToken) && now < cached.ExpiresAtUtc)
        {
            accessToken = cached.AccessToken;
            return true;
        }

        accessToken = string.Empty;
        return false;
    }

    private sealed record CachedToken(string AccessToken, DateTimeOffset ExpiresAtUtc);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _credentials?.Dispose();
        _tokenLock.Dispose();
    }

    private sealed class OAuthTokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}

internal sealed class FcmTokenAcquisitionException : Exception
{
    public FcmTokenAcquisitionException(
        string message,
        HttpStatusCode? statusCode = null,
        bool isTransient = false)
        : base(message)
    {
        StatusCode = statusCode;
        IsTransient = isTransient;
    }

    public HttpStatusCode? StatusCode { get; }
    public bool IsTransient { get; }
}