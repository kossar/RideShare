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
}