using System.Globalization;

namespace RideShare.Application.Common;

public static class SupportedLocales
{
    public const string DefaultLocale = "en-GB";
    public const string Estonian = "et";
    public const string EnglishUk = "en-GB";
    public const string Ukrainian = "uk";
    public const string Russian = "ru";

    public static readonly IReadOnlyList<string> CanonicalLocales = [EnglishUk, Estonian, Ukrainian, Russian];

    public static bool IsValidOrEmpty(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        return NormalizeOrNull(raw) != null;
    }

    public static string? NormalizeOrNull(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim().Replace('_', '-');
        if (trimmed.Equals("et", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("et-", StringComparison.OrdinalIgnoreCase))
        {
            return Estonian;
        }

        if (trimmed.Equals("en", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
        {
            return EnglishUk;
        }

        if (trimmed.Equals("uk", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("uk-", StringComparison.OrdinalIgnoreCase))
        {
            return Ukrainian;
        }

        if (trimmed.Equals("ru", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("ru-", StringComparison.OrdinalIgnoreCase))
        {
            return Russian;
        }

        return null;
    }

    public static string ResolveEffectiveLocale(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var normalized = NormalizeOrNull(candidate);
            if (normalized != null)
            {
                return normalized;
            }
        }

        return DefaultLocale;
    }

    public static CultureInfo GetCultureInfo(string? locale)
    {
        var effective = ResolveEffectiveLocale(locale);
        return effective switch
        {
            Estonian => CultureInfo.GetCultureInfo("et-EE"),
            Ukrainian => CultureInfo.GetCultureInfo("uk-UA"),
            Russian => CultureInfo.GetCultureInfo("ru-RU"),
            _ => CultureInfo.GetCultureInfo("en-GB")
        };
    }

    public static TimeZoneInfo GetDisplayTimeZone(string? locale)
    {
        var effective = ResolveEffectiveLocale(locale);
        if (effective is Estonian or Ukrainian or Russian)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("Europe/Tallinn");
            }
            catch (TimeZoneNotFoundException)
            {
                // Fallback if OS lacks timezone database
            }
        }

        return TimeZoneInfo.Utc;
    }
}