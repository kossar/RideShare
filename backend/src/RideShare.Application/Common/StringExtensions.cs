namespace RideShare.Application.Common;

public static class StringExtensions
{
    public static string Truncate(this string value, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public static string? TruncateOrNull(this string? value, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().Truncate(maxLength);
    }
}