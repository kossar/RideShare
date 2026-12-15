using Microsoft.Extensions.Options;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public class FrontendUrlProvider : IFrontendUrlProvider
{
    public FrontendUrlProvider(IOptions<FrontendOptions> options)
    {
        var configuredBaseUrl = options?.Value?.BaseUrl;
        BaseUrl = Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var parsedUri)
            && (parsedUri.Scheme == Uri.UriSchemeHttp || parsedUri.Scheme == Uri.UriSchemeHttps)
            ? configuredBaseUrl.TrimEnd('/')
            : FrontendOptions.DefaultBaseUrl;
    }

    public string BaseUrl { get; }

    public string BuildUrl(string relativePath, params (string Key, string Value)[] queryParameters)
    {
        var normalizedPath = relativePath.StartsWith('/') ? relativePath : $"/{relativePath}";
        if (queryParameters.Length == 0)
        {
            return $"{BaseUrl}{normalizedPath}";
        }

        var query = string.Join(
            "&",
            queryParameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return $"{BaseUrl}{normalizedPath}?{query}";
    }
}