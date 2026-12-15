using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace RideShare.API.Configuration;

/// <summary>
/// Registers configuration and maps anonymous <c>/.well-known</c> endpoints for Universal Links and Android App Links.
/// </summary>
public static class DeepLinksEndpointExtensions
{
    private static readonly JsonSerializerOptions WellKnownJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    /// <summary>
    /// Binds <see cref="DeepLinksOptions"/> from the <c>DeepLinks</c> configuration section.
    /// Supports both indexed configuration arrays and single comma/semicolon-separated scalar values.
    /// </summary>
    public static IServiceCollection AddDeepLinks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<DeepLinksOptions>(options =>
        {
            var section = configuration.GetSection(DeepLinksOptions.SectionName);
            section.Bind(options);

            if (options.AndroidSha256CertFingerprints.Count == 0)
            {
                var rawFingerprints = section[nameof(DeepLinksOptions.AndroidSha256CertFingerprints)];
                if (!string.IsNullOrWhiteSpace(rawFingerprints))
                {
                    options.AndroidSha256CertFingerprints.Add(rawFingerprints);
                }
            }

            if (options.Paths.Count == 0)
            {
                var rawPaths = section[nameof(DeepLinksOptions.Paths)];
                if (!string.IsNullOrWhiteSpace(rawPaths))
                {
                    options.Paths.Add(rawPaths);
                }
            }
        });

        return services;
    }

    /// <summary>
    /// Maps <c>/.well-known/apple-app-site-association</c> and <c>/.well-known/assetlinks.json</c>
    /// outside the versioned OpenAPI surface.
    /// </summary>
    public static IEndpointRouteBuilder MapDeepLinksWellKnownEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/.well-known/apple-app-site-association", HandleAppleAppSiteAssociation)
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints.MapGet("/.well-known/assetlinks.json", HandleAssetLinks)
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    private static IResult HandleAppleAppSiteAssociation(
        HttpContext httpContext,
        IOptionsSnapshot<DeepLinksOptions> optionsAccessor)
    {
        var options = optionsAccessor.Value;
        var payload = DeepLinksDocumentBuilder.BuildAppleAppSiteAssociation(options);
        return WriteWellKnownResult(httpContext, payload, options.CacheMaxAgeSeconds);
    }

    private static IResult HandleAssetLinks(
        HttpContext httpContext,
        IOptionsSnapshot<DeepLinksOptions> optionsAccessor)
    {
        var options = optionsAccessor.Value;
        var payload = DeepLinksDocumentBuilder.BuildAssetLinks(options);
        return WriteWellKnownResult(httpContext, payload, options.CacheMaxAgeSeconds);
    }

    private static IResult WriteWellKnownResult<T>(
        HttpContext httpContext,
        T? payload,
        int cacheMaxAgeSeconds)
        where T : class
    {
        if (payload is null)
        {
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.NotFound();
        }

        var maxAge = Math.Max(0, cacheMaxAgeSeconds);
        httpContext.Response.Headers.CacheControl = maxAge > 0
            ? $"public, max-age={maxAge}"
            : "no-cache";

        return Results.Json(payload, WellKnownJsonOptions, contentType: "application/json");
    }
}