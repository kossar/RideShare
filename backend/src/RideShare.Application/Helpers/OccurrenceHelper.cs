using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.Helpers;

public static class OccurrenceHelper
{
    public static List<DateTime> BuildOccurrences(DateTime primaryStartAt, List<DateTime>? recurrenceDates)
    {
        var dates = new List<DateTime> { AdFilterParams.ToUtc(primaryStartAt) };
        if (recurrenceDates != null)
        {
            foreach (var d in recurrenceDates)
            {
                var utc = AdFilterParams.ToUtc(d);
                if (!dates.Contains(utc))
                {
                    dates.Add(utc);
                }
            }
        }

        dates.Sort();
        return dates;
    }
}