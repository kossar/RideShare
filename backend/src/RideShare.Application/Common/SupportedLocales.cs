using System.Globalization;

namespace RideShare.Application.Common;

public static class SupportedLocales
{
    public const string DefaultLocale = "en-GB";
    public const string Estonian = "et";
    public const string EnglishUk = "en-GB";

    public static readonly IReadOnlyList<string> CanonicalLocales = [EnglishUk, Estonian];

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
        return effective == Estonian
            ? CultureInfo.GetCultureInfo("et-EE")
            : CultureInfo.GetCultureInfo("en-GB");
    }

    public static TimeZoneInfo GetDisplayTimeZone(string? locale)
    {
        var effective = ResolveEffectiveLocale(locale);
        if (effective == Estonian)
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