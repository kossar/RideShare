namespace RideShare.Application.Helpers;

public static class EnumParsingHelper
{
    /// <summary>
    /// Parses a case-insensitive named enum value while rejecting raw numeric strings.
    /// </summary>
    public static bool TryParseNamed<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = default;
            return false;
        }

        var trimmed = value.Trim();
        if (int.TryParse(trimmed, out _))
        {
            parsed = default;
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    /// <summary>
    /// Parses an optional case-insensitive named enum value (null/whitespace yields null; invalid returns false).
    /// </summary>
    public static bool TryParseOptionalNamed<TEnum>(string? value, out TEnum? parsed)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = null;
            return true;
        }

        if (TryParseNamed<TEnum>(value, out var parsedValue))
        {
            parsed = parsedValue;
            return true;
        }

        parsed = null;
        return false;
    }

    /// <summary>
    /// Parses an optional case-insensitive named enum value, returning null when unset or invalid.
    /// </summary>
    public static TEnum? ParseOptionalNamed<TEnum>(string? value)
        where TEnum : struct, Enum =>
        TryParseOptionalNamed<TEnum>(value, out var parsed) ? parsed : null;
}