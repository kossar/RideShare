using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.Tokens;

namespace RideShare.Infrastructure.Services;

internal sealed class FcmServiceAccountCredentials : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RSA _rsa;

    private FcmServiceAccountCredentials(
        string clientEmail,
        string? privateKeyId,
        Uri tokenEndpoint,
        RSA rsa)
    {
        ClientEmail = clientEmail;
        PrivateKeyId = privateKeyId;
        TokenEndpoint = tokenEndpoint;
        _rsa = rsa;
    }

    public string ClientEmail { get; }
    public string? PrivateKeyId { get; }
    public Uri TokenEndpoint { get; }

    public static FcmServiceAccountCredentials Load(FcmPushOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string json;
        if (!string.IsNullOrWhiteSpace(options.ServiceAccountJson))
        {
            json = options.ServiceAccountJson;
        }
        else if (!string.IsNullOrWhiteSpace(options.CredentialsPath))
        {
            var path = options.CredentialsPath.Trim();
            if (!File.Exists(path))
            {
                throw new InvalidOperationException($"FCM credentials file was not found at '{path}'.");
            }

            json = File.ReadAllText(path);
        }
        else
        {
            throw new InvalidOperationException(
                "Either PushNotifications:Fcm:ServiceAccountJson or PushNotifications:Fcm:CredentialsPath must be configured.");
        }

        ServiceAccountPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ServiceAccountPayload>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("FCM service account credentials JSON is malformed.", ex);
        }

        if (payload == null)
        {
            throw new InvalidOperationException("FCM service account credentials JSON is empty.");
        }

        if (!string.IsNullOrWhiteSpace(payload.Type)
            && !string.Equals(payload.Type.Trim(), "service_account", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("FCM credentials must have type 'service_account'.");
        }

        if (string.IsNullOrWhiteSpace(payload.ClientEmail))
        {
            throw new InvalidOperationException("FCM service account credentials must include 'client_email'.");
        }

        if (string.IsNullOrWhiteSpace(payload.PrivateKey))
        {
            throw new InvalidOperationException("FCM service account credentials must include 'private_key'.");
        }

        var rawTokenEndpoint = !string.IsNullOrWhiteSpace(options.TokenEndpoint)
            ? options.TokenEndpoint.Trim()
            : (!string.IsNullOrWhiteSpace(payload.TokenUri)
                ? payload.TokenUri.Trim()
                : FcmPushOptions.DefaultTokenEndpoint);

        if (!Uri.TryCreate(rawTokenEndpoint, UriKind.Absolute, out var tokenEndpoint)
            || (tokenEndpoint.Scheme != Uri.UriSchemeHttp && tokenEndpoint.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("FCM OAuth token endpoint must be a valid absolute http/https URI.");
        }

        var rsa = RSA.Create();
        try
        {
            var normalizedPem = payload.PrivateKey.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
            rsa.ImportFromPem(normalizedPem);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            rsa.Dispose();
            throw new InvalidOperationException("FCM service account 'private_key' is not a valid PEM-encoded RSA private key.", ex);
        }

        return new FcmServiceAccountCredentials(
            payload.ClientEmail.Trim(),
            string.IsNullOrWhiteSpace(payload.PrivateKeyId) ? null : payload.PrivateKeyId.Trim(),
            tokenEndpoint,
            rsa);
    }

    public string CreateClientAssertionJwt(DateTimeOffset utcNow)
    {
        var issuedAt = utcNow.ToUnixTimeSeconds();
        var expiresAt = issuedAt + 3600;

        var headerJson = PrivateKeyId != null
            ? JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT", kid = PrivateKeyId })
            : JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT" });

        var payloadJson = JsonSerializer.Serialize(new
        {
            iss = ClientEmail,
            scope = FcmPushOptions.MessagingScope,
            aud = TokenEndpoint.AbsoluteUri,
            iat = issuedAt,
            exp = expiresAt
        });

        var encodedHeader = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(headerJson));
        var encodedPayload = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{encodedHeader}.{encodedPayload}";
        var signature = _rsa.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        return $"{signingInput}.{Base64UrlEncoder.Encode(signature)}";
    }

    public void Dispose() => _rsa.Dispose();

    private sealed class ServiceAccountPayload
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("client_email")]
        public string? ClientEmail { get; set; }

        [JsonPropertyName("private_key")]
        public string? PrivateKey { get; set; }

        [JsonPropertyName("private_key_id")]
        public string? PrivateKeyId { get; set; }

        [JsonPropertyName("token_uri")]
        public string? TokenUri { get; set; }
    }
}