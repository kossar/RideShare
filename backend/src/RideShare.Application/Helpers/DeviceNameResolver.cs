using RideShare.Application.Interfaces;

namespace RideShare.Application.Helpers;

public static class DeviceNameResolver
{
    public static async Task<string> ResolveReplacementAsync(
        IRefreshTokenRepository refreshTokens,
        Guid userId,
        string? explicitDeviceName,
        string? userAgent,
        Guid? currentSessionId,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDeviceName))
        {
            return Resolve(explicitDeviceName, userAgent);
        }

        if (currentSessionId.HasValue)
        {
            var currentSession = await refreshTokens.GetActiveSessionByIdOrFamilyAsync(
                currentSessionId.Value,
                userId,
                utcNow,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(currentSession?.DeviceName))
            {
                return currentSession.DeviceName;
            }
        }

        return Resolve(null, userAgent);
    }

    public static string Resolve(string? explicitDeviceName, string? userAgent)
    {
        if (!string.IsNullOrWhiteSpace(explicitDeviceName))
        {
            var trimmed = explicitDeviceName.Trim();
            return trimmed.Length <= 256 ? trimmed : trimmed[..256];
        }

        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Unknown device";
        }

        var ua = userAgent.Trim();
        var browser = ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase) ? "Edge"
            : ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chromium", StringComparison.OrdinalIgnoreCase) ? "Chrome"
            : ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase) ? "Firefox"
            : ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase) ? "Safari"
            : null;

        var os = ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ? "iPhone"
            : ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "iPad"
            : ua.Contains("Android", StringComparison.OrdinalIgnoreCase) ? "Android"
            : ua.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows"
            : ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase) || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase) ? "macOS"
            : ua.Contains("Linux", StringComparison.OrdinalIgnoreCase) ? "Linux"
            : null;

        if (browser != null && os != null)
        {
            return $"{browser} on {os}";
        }

        if (browser != null)
        {
            return browser;
        }

        return ua.Length <= 120 ? ua : ua[..120];
    }
}