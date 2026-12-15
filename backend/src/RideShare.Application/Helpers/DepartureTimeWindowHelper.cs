using RideShare.Domain.Enums;

namespace RideShare.Application.Helpers;

public static class DepartureTimeWindowHelper
{
    public const int MinUtcOffsetMinutes = -720;
    public const int MaxUtcOffsetMinutes = 840;
    public const int MinutesPerDay = 1440;

    public static bool IsValidWindow(string? value) =>
        EnumParsingHelper.TryParseNamed<EDepartureTimeWindow>(value, out _);

    public static bool TryParseWindow(string? value, out EDepartureTimeWindow parsed) =>
        EnumParsingHelper.TryParseNamed(value, out parsed);

    public static IReadOnlyList<EDepartureTimeWindow> ParseDistinctWindows(IEnumerable<string>? rawWindows)
    {
        if (rawWindows == null)
        {
            return Array.Empty<EDepartureTimeWindow>();
        }

        var result = new List<EDepartureTimeWindow>();
        foreach (var raw in rawWindows)
        {
            if (TryParseWindow(raw, out var parsed) && !result.Contains(parsed))
            {
                result.Add(parsed);
            }
        }

        return result;
    }

    public static int GetLocalMinutesOfDay(DateTime startAtUtc, int utcOffsetMinutes)
    {
        var utc = startAtUtc.Kind == DateTimeKind.Local
            ? startAtUtc.ToUniversalTime()
            : startAtUtc;
        var raw = utc.Hour * 60 + utc.Minute + utcOffsetMinutes;
        return ((raw % MinutesPerDay) + MinutesPerDay) % MinutesPerDay;
    }

    public static EDepartureTimeWindow GetWindowForUtc(DateTime startAtUtc, int utcOffsetMinutes)
    {
        var localMinutes = GetLocalMinutesOfDay(startAtUtc, utcOffsetMinutes);
        return (EDepartureTimeWindow)(localMinutes / 360);
    }

    public static bool MatchesWindows(
        DateTime startAtUtc,
        IReadOnlyCollection<EDepartureTimeWindow> windows,
        int utcOffsetMinutes)
    {
        if (windows.Count == 0)
        {
            return true;
        }

        return windows.Contains(GetWindowForUtc(startAtUtc, utcOffsetMinutes));
    }
}