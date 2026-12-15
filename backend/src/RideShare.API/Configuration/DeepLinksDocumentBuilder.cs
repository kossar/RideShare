using System.Text.Json.Serialization;

namespace RideShare.API.Configuration;

/// <summary>
/// Builds Apple App Site Association and Android Digital Asset Links payloads from <see cref="DeepLinksOptions"/>.
/// </summary>
public static class DeepLinksDocumentBuilder
{
    /// <summary>
    /// Android Digital Asset Links relation required for App Links URL handling.
    /// </summary>
    public const string AndroidHandleAllUrlsRelation = "delegate_permission/common.handle_all_urls";

    /// <summary>
    /// Android Digital Asset Links target namespace.
    /// </summary>
    public const string AndroidTargetNamespace = "android_app";

    /// <summary>
    /// Builds the AASA document if iOS identifiers are configured, or <c>null</c> when unconfigured.
    /// </summary>
    public static AppleAppSiteAssociationDocument? BuildAppleAppSiteAssociation(DeepLinksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var appIds = ResolveAppleAppIds(options);
        if (appIds.Count == 0)
        {
            return null;
        }

        var paths = ResolvePaths(options);
        var components = paths
            .Select(path => new AppleAppLinkComponent { Path = path })
            .ToArray();

        return new AppleAppSiteAssociationDocument
        {
            Applinks = new AppleAppLinksSection
            {
                Apps = [],
                Details =
                [
                    new AppleAppLinkDetail
                    {
                        AppId = appIds.Count == 1 ? appIds[0] : null,
                        AppIds = appIds,
                        Paths = paths,
                        Components = components
                    }
                ]
            }
        };
    }

    /// <summary>
    /// Builds the Android Digital Asset Links statement array if Android identifiers are configured,
    /// or <c>null</c> when unconfigured.
    /// </summary>
    public static IReadOnlyList<AndroidAssetLinkStatement>? BuildAssetLinks(DeepLinksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var packageName = options.AndroidPackageName?.Trim();
        var fingerprints = NormalizeList(options.AndroidSha256CertFingerprints, uppercase: true);

        if (string.IsNullOrWhiteSpace(packageName) || fingerprints.Count == 0)
        {
            return null;
        }

        return
        [
            new AndroidAssetLinkStatement
            {
                Relation = [AndroidHandleAllUrlsRelation],
                Target = new AndroidAssetLinkTarget
                {
                    Namespace = AndroidTargetNamespace,
                    PackageName = packageName,
                    Sha256CertFingerprints = fingerprints
                }
            }
        ];
    }

    /// <summary>
    /// Resolves configured Apple App IDs from <see cref="DeepLinksOptions.AppleAppId"/>
    /// or <see cref="DeepLinksOptions.AppleTeamId"/> + <see cref="DeepLinksOptions.IosBundleId"/>.
    /// </summary>
    public static IReadOnlyList<string> ResolveAppleAppIds(DeepLinksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.AppleAppId))
        {
            return NormalizeList([options.AppleAppId], uppercase: false);
        }

        var teamId = options.AppleTeamId?.Trim();
        var bundleId = options.IosBundleId?.Trim();
        if (!string.IsNullOrWhiteSpace(teamId) && !string.IsNullOrWhiteSpace(bundleId))
        {
            return [$"{teamId}.{bundleId}"];
        }

        return [];
    }

    /// <summary>
    /// Resolves configured deep-link path patterns, falling back to <see cref="DeepLinksOptions.DefaultPaths"/>.
    /// </summary>
    public static IReadOnlyList<string> ResolvePaths(DeepLinksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var configured = NormalizeList(options.Paths, uppercase: false);
        return configured.Count > 0 ? configured : DeepLinksOptions.DefaultPaths;
    }

    private static List<string> NormalizeList(IEnumerable<string>? rawValues, bool uppercase)
    {
        if (rawValues is null)
        {
            return [];
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in rawValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (var segment in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.IsNullOrWhiteSpace(segment))
                {
                    continue;
                }

                var normalized = uppercase ? segment.ToUpperInvariant() : segment;
                if (seen.Add(normalized))
                {
                    results.Add(normalized);
                }
            }
        }

        return results;
    }
}

/// <summary>
/// Root Apple App Site Association JSON payload.
/// </summary>
public sealed class AppleAppSiteAssociationDocument
{
    /// <summary>
    /// Universal Links configuration section.
    /// </summary>
    [JsonPropertyName("applinks")]
    public required AppleAppLinksSection Applinks { get; init; }
}

/// <summary>
/// <c>applinks</c> section of an AASA document.
/// </summary>
public sealed class AppleAppLinksSection
{
    /// <summary>
    /// Legacy empty array required by older iOS versions.
    /// </summary>
    [JsonPropertyName("apps")]
    public IReadOnlyList<string> Apps { get; init; } = [];

    /// <summary>
    /// Associated app detail entries.
    /// </summary>
    [JsonPropertyName("details")]
    public required IReadOnlyList<AppleAppLinkDetail> Details { get; init; }
}

/// <summary>
/// Per-app Universal Links matching entry inside <c>applinks.details</c>.
/// </summary>
public sealed class AppleAppLinkDetail
{
    /// <summary>
    /// Legacy single App ID (<c>&lt;TeamId&gt;.&lt;BundleId&gt;</c>) included when a single app is configured.
    /// </summary>
    [JsonPropertyName("appID")]
    public string? AppId { get; init; }

    /// <summary>
    /// Modern iOS 13+ array of App IDs (<c>&lt;TeamId&gt;.&lt;BundleId&gt;</c>).
    /// </summary>
    [JsonPropertyName("appIDs")]
    public required IReadOnlyList<string> AppIds { get; init; }

    /// <summary>
    /// Legacy iOS path patterns.
    /// </summary>
    [JsonPropertyName("paths")]
    public required IReadOnlyList<string> Paths { get; init; }

    /// <summary>
    /// Modern iOS 13+ component path matchers.
    /// </summary>
    [JsonPropertyName("components")]
    public required IReadOnlyList<AppleAppLinkComponent> Components { get; init; }
}

/// <summary>
/// Modern AASA component rule matching a URL path pattern.
/// </summary>
public sealed class AppleAppLinkComponent
{
    /// <summary>
    /// URL path pattern (e.g. <c>/transportoffers/*</c>).
    /// </summary>
    [JsonPropertyName("/")]
    public required string Path { get; init; }
}

/// <summary>
/// Android Digital Asset Links statement object.
/// </summary>
public sealed class AndroidAssetLinkStatement
{
    /// <summary>
    /// Granted relation identifiers.
    /// </summary>
    [JsonPropertyName("relation")]
    public required IReadOnlyList<string> Relation { get; init; }

    /// <summary>
    /// Target Android application descriptor.
    /// </summary>
    [JsonPropertyName("target")]
    public required AndroidAssetLinkTarget Target { get; init; }
}

/// <summary>
/// Target Android app identity inside an Asset Links statement.
/// </summary>
public sealed class AndroidAssetLinkTarget
{
    /// <summary>
    /// Asset Links namespace (<c>android_app</c>).
    /// </summary>
    [JsonPropertyName("namespace")]
    public string Namespace { get; init; } = DeepLinksDocumentBuilder.AndroidTargetNamespace;

    /// <summary>
    /// Android application package name.
    /// </summary>
    [JsonPropertyName("package_name")]
    public required string PackageName { get; init; }

    /// <summary>
    /// SHA-256 signing certificate fingerprints.
    /// </summary>
    [JsonPropertyName("sha256_cert_fingerprints")]
    public required IReadOnlyList<string> Sha256CertFingerprints { get; init; }
}