using System.Collections.Frozen;
using System.Text;
using System.Text.RegularExpressions;
using RideShare.Domain.Enums;

namespace RideShare.Domain.Identity;

/// <summary>
/// Domain rules and canonical serialization helpers for non-PII traveler profile attributes.
/// </summary>
public static partial class TravelerProfileRules
{
    public const int MaxBioLength = 300;
    public const int MaxSpokenLanguagesCount = 10;
    public const int MaxSpokenLanguagesColumnLength = 64;

    private static readonly FrozenSet<string> Iso639OneCodes = new[]
    {
        "aa", "ab", "ae", "af", "ak", "am", "an", "ar", "as", "av", "ay", "az",
        "ba", "be", "bg", "bh", "bi", "bm", "bn", "bo", "br", "bs",
        "ca", "ce", "ch", "co", "cr", "cs", "cu", "cv", "cy",
        "da", "de", "dv", "dz",
        "ee", "el", "en", "eo", "es", "et", "eu",
        "fa", "ff", "fi", "fj", "fo", "fr", "fy",
        "ga", "gd", "gl", "gn", "gu", "gv",
        "ha", "he", "hi", "ho", "hr", "ht", "hu", "hy", "hz",
        "ia", "id", "ie", "ig", "ii", "ik", "io", "is", "it", "iu",
        "ja", "jv",
        "ka", "kg", "ki", "kj", "kk", "kl", "km", "kn", "ko", "kr", "ks", "ku", "kv", "kw", "ky",
        "la", "lb", "lg", "li", "ln", "lo", "lt", "lu", "lv",
        "mg", "mh", "mi", "mk", "ml", "mn", "mr", "ms", "mt", "my",
        "na", "nb", "nd", "ne", "ng", "nl", "nn", "no", "nr", "nv", "ny",
        "oc", "oj", "om", "or", "os",
        "pa", "pi", "pl", "ps", "pt",
        "qu",
        "rm", "rn", "ro", "ru", "rw",
        "sa", "sc", "sd", "se", "sg", "si", "sk", "sl", "sm", "sn", "so", "sq", "sr", "ss", "st", "su", "sv", "sw",
        "ta", "te", "tg", "th", "ti", "tk", "tl", "tn", "to", "tr", "ts", "tt", "tw", "ty",
        "ug", "uk", "ur", "uz",
        "ve", "vi", "vo",
        "wa", "wo",
        "xh",
        "yi", "yo",
        "za", "zh", "zu"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex("<[^<>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    public static bool IsValidLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var trimmed = code.Trim();
        return trimmed.Length == 2 && Iso639OneCodes.Contains(trimmed);
    }

    public static string? SanitizeBio(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var withoutTags = HtmlTagRegex().Replace(raw, string.Empty);
        var normalized = withoutTags.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        var trimmed = sb.ToString().Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    public static bool TryNormalizeSpokenLanguages(
        IEnumerable<string>? rawCodes,
        out IReadOnlyList<string> normalized,
        out string? error)
    {
        if (rawCodes == null)
        {
            normalized = Array.Empty<string>();
            error = null;
            return true;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        var rawCount = 0;

        foreach (var raw in rawCodes)
        {
            rawCount++;
            if (rawCount > MaxSpokenLanguagesCount)
            {
                normalized = Array.Empty<string>();
                error = $"At most {MaxSpokenLanguagesCount} spoken languages are allowed.";
                return false;
            }

            if (!IsValidLanguageCode(raw))
            {
                normalized = Array.Empty<string>();
                error = $"'{raw}' is not a valid ISO 639-1 two-letter language code.";
                return false;
            }

            var canonical = raw.Trim().ToLowerInvariant();
            if (seen.Add(canonical))
            {
                result.Add(canonical);
            }
        }

        normalized = result.ToArray();
        error = null;
        return true;
    }

    public static IReadOnlyList<string> ParseSpokenLanguages(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return Array.Empty<string>();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IsValidLanguageCode(part))
            {
                continue;
            }

            var canonical = part.ToLowerInvariant();
            if (seen.Add(canonical))
            {
                result.Add(canonical);
                if (result.Count >= MaxSpokenLanguagesCount)
                {
                    break;
                }
            }
        }

        return result.ToArray();
    }

    public static string? SerializeSpokenLanguages(IEnumerable<string>? codes)
    {
        if (!TryNormalizeSpokenLanguages(codes, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(codes));
        }

        return normalized.Count == 0
            ? null
            : string.Join(',', normalized);
    }

    public static string? FormatChattiness(EChattiness? value) => value switch
    {
        EChattiness.Quiet => nameof(EChattiness.Quiet),
        EChattiness.Moderate => nameof(EChattiness.Moderate),
        EChattiness.Chatty => nameof(EChattiness.Chatty),
        _ => null
    };

    public static string? FormatMusicPreference(EMusicPreference? value) => value switch
    {
        EMusicPreference.NoMusic => nameof(EMusicPreference.NoMusic),
        EMusicPreference.DriversChoice => nameof(EMusicPreference.DriversChoice),
        EMusicPreference.OpenToRequests => nameof(EMusicPreference.OpenToRequests),
        _ => null
    };
}