namespace RideShare.API.Configuration;

/// <summary>
/// Configuration options for iOS Universal Links (Apple App Site Association)
/// and Android App Links (<c>assetlinks.json</c>).
/// </summary>
public sealed class DeepLinksOptions
{
    /// <summary>
    /// Configuration section name (<c>DeepLinks</c>).
    /// </summary>
    public const string SectionName = "DeepLinks";

    /// <summary>
    /// Default <c>Cache-Control</c> <c>max-age</c> in seconds (1 hour) when <c>.well-known</c> metadata is configured.
    /// </summary>
    public const int DefaultCacheMaxAgeSeconds = 3600;

    /// <summary>
    /// Default deep-link path patterns supported by native mobile clients.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultPaths =
    [
        "/transportoffers/*",
        "/transportneeds/*",
        "/my-schedule*",
        "/identity/confirm-email*",
        "/identity/reset-password*",
        "/trip/*",
        "/trips/*"
    ];

    /// <summary>
    /// Full Apple App ID (<c>&lt;TeamId&gt;.&lt;BundleId&gt;</c>), e.g. <c>ABCDE12345.ee.rideshare.app</c>.
    /// Optional if <see cref="AppleTeamId"/> and <see cref="IosBundleId"/> are both configured.
    /// </summary>
    public string? AppleAppId { get; set; }

    /// <summary>
    /// Apple Developer Team ID used together with <see cref="IosBundleId"/> when <see cref="AppleAppId"/> is not set.
    /// </summary>
    public string? AppleTeamId { get; set; }

    /// <summary>
    /// iOS bundle identifier used together with <see cref="AppleTeamId"/> when <see cref="AppleAppId"/> is not set.
    /// </summary>
    public string? IosBundleId { get; set; }

    /// <summary>
    /// Android application package name, e.g. <c>ee.rideshare.app</c>.
    /// </summary>
    public string? AndroidPackageName { get; set; }

    /// <summary>
    /// SHA-256 signing certificate fingerprints (colon-separated hex) for Android App Links verification.
    /// </summary>
    public List<string> AndroidSha256CertFingerprints { get; set; } = [];

    /// <summary>
    /// Supported deep-link path patterns for Apple App Site Association <c>applinks.details</c>.
    /// Uses <see cref="DefaultPaths"/> when empty.
    /// </summary>
    public List<string> Paths { get; set; } = [];

    /// <summary>
    /// Cache duration in seconds for configured <c>.well-known</c> responses.
    /// </summary>
    public int CacheMaxAgeSeconds { get; set; } = DefaultCacheMaxAgeSeconds;
}