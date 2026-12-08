using RideShare.Domain.Enums;

namespace RideShare.Application.Helpers;

public static class RidePreferenceHelper
{
    public static bool IsValidLuggageSize(string? value) =>
        TryParseLuggageSize(value, out _);

    public static bool TryParseLuggageSize(string? value, out ELuggageSize parsed)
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

    public static ELuggageSize? ParseNullableLuggageSize(string? value) =>
        TryParseLuggageSize(value, out var parsed) ? parsed : null;
}