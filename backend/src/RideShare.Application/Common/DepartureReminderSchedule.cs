using System.Globalization;

namespace RideShare.Application.Common;

public static class DepartureReminderSchedule
{
    public const int MinLeadMinutes = 1;
    public const int MaxLeadMinutes = 10080; // 7 days
    public const int MaxLeadTimesCount = 10;

    public static readonly IReadOnlyList<int> DefaultLeadMinutes = [1440, 60];

    public static IReadOnlyList<int> Parse(string? stored)
    {
        if (stored == null)
        {
            return DefaultLeadMinutes;
        }

        if (string.IsNullOrWhiteSpace(stored))
        {
            return Array.Empty<int>();
        }

        var parsed = new List<int>();
        foreach (var part in stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
                && minutes is >= MinLeadMinutes and <= MaxLeadMinutes)
            {
                parsed.Add(minutes);
            }
        }

        return parsed
            .Distinct()
            .OrderByDescending(x => x)
            .Take(MaxLeadTimesCount)
            .ToArray();
    }

    public static IReadOnlyList<int> Normalize(IEnumerable<int> leadMinutes)
    {
        return leadMinutes
            .Where(m => m is >= MinLeadMinutes and <= MaxLeadMinutes)
            .Distinct()
            .OrderByDescending(m => m)
            .Take(MaxLeadTimesCount)
            .ToArray();
    }

    public static string Serialize(IEnumerable<int> leadMinutes)
    {
        var normalized = Normalize(leadMinutes);
        return normalized.Count == 0
            ? string.Empty
            : string.Join(',', normalized.Select(m => m.ToString(CultureInfo.InvariantCulture)));
    }

    public static IReadOnlyList<int> GetDueLeadMinutes(
        IReadOnlyList<int> sortedDescendingLeadMinutes,
        DateTime startAtUtc,
        DateTime nowUtc)
    {
        if (sortedDescendingLeadMinutes.Count == 0)
        {
            return Array.Empty<int>();
        }

        var normalizedStart = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc);
        var normalizedNow = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        var remainingMinutes = (normalizedStart - normalizedNow).TotalMinutes;
        if (remainingMinutes <= 0)
        {
            return Array.Empty<int>();
        }

        var due = new List<int>();
        for (var i = 0; i < sortedDescendingLeadMinutes.Count; i++)
        {
            var lead = sortedDescendingLeadMinutes[i];
            if (lead < MinLeadMinutes || lead > MaxLeadMinutes)
            {
                continue;
            }

            var nextSmaller = i + 1 < sortedDescendingLeadMinutes.Count
                ? sortedDescendingLeadMinutes[i + 1]
                : 0;
            var lowerBound = Math.Max(nextSmaller, lead >= 120 ? lead * 0.5 : 0d);

            if (remainingMinutes <= lead && remainingMinutes > lowerBound)
            {
                due.Add(lead);
            }
        }

        return due;
    }
}