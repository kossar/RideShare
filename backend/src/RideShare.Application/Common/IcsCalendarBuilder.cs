using System.Globalization;
using System.Text;

namespace RideShare.Application.Common;

public sealed record CalendarRideDetails(
    Guid TransportId,
    string OriginCity,
    string? OriginAddress,
    string DestinationCity,
    string? DestinationAddress,
    DateTime StartAtUtc,
    int EstimatedDurationMinutes,
    string Role,
    string CounterpartName,
    string? VehicleSummary,
    string DeepLinkUrl,
    DateTime GeneratedAtUtc);

public static class IcsCalendarBuilder
{
    private const double EarthRadiusKm = 6371.0;
    private const double EstimatedRoadFactor = 1.2;
    private const double AverageIntercitySpeedKmh = 75.0;
    private const int FallbackDurationMinutes = 60;
    private const int MinEstimatedDurationMinutes = 15;
    private const int MaxOctetsPerLine = 75;

    public static int EstimateDurationMinutes(
        double? startLat,
        double? startLng,
        double? destLat,
        double? destLng,
        IReadOnlyList<(double Latitude, double Longitude)>? waypoints = null)
    {
        if (!IsValidCoordinate(startLat, startLng) || !IsValidCoordinate(destLat, destLng))
        {
            return FallbackDurationMinutes;
        }

        var points = new List<(double Lat, double Lng)>(2 + (waypoints?.Count ?? 0))
        {
            (startLat!.Value, startLng!.Value)
        };

        if (waypoints != null)
        {
            foreach (var wp in waypoints)
            {
                if (IsValidCoordinate(wp.Latitude, wp.Longitude))
                {
                    points.Add((wp.Latitude, wp.Longitude));
                }
            }
        }

        points.Add((destLat!.Value, destLng!.Value));

        var totalKm = 0.0;
        for (var i = 0; i < points.Count - 1; i++)
        {
            totalKm += HaversineKm(points[i].Lat, points[i].Lng, points[i + 1].Lat, points[i + 1].Lng);
        }

        if (totalKm <= 0.05)
        {
            return FallbackDurationMinutes;
        }

        var estimatedMinutes = (int)Math.Round((totalKm * EstimatedRoadFactor / AverageIntercitySpeedKmh) * 60.0);
        return Math.Max(MinEstimatedDurationMinutes, estimatedMinutes);
    }

    public static byte[] BuildRideCalendarBytes(CalendarRideDetails details)
    {
        var startUtc = DateTime.SpecifyKind(details.StartAtUtc, DateTimeKind.Utc);
        var durationMinutes = Math.Max(MinEstimatedDurationMinutes, details.EstimatedDurationMinutes);
        var endUtc = startUtc.AddMinutes(durationMinutes);
        var stampUtc = DateTime.SpecifyKind(details.GeneratedAtUtc, DateTimeKind.Utc);

        var originLabel = string.IsNullOrWhiteSpace(details.OriginAddress)
            ? details.OriginCity
            : $"{details.OriginAddress.Trim()}, {details.OriginCity}";
        var destinationLabel = string.IsNullOrWhiteSpace(details.DestinationAddress)
            ? details.DestinationCity
            : $"{details.DestinationAddress.Trim()}, {details.DestinationCity}";

        var summary = $"Tahan Küüti: {details.OriginCity} → {details.DestinationCity}";
        var location = $"{originLabel} → {destinationLabel}";

        var descriptionLines = new List<string>
        {
            $"Route: {details.OriginCity} -> {details.DestinationCity}",
            $"Pickup: {originLabel}",
            $"Drop-off: {destinationLabel}",
            $"Estimated duration: {durationMinutes} min",
            $"Role: {details.Role}"
        };

        if (!string.IsNullOrWhiteSpace(details.CounterpartName))
        {
            descriptionLines.Add($"Ride companion: {details.CounterpartName.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(details.VehicleSummary))
        {
            descriptionLines.Add($"Vehicle: {details.VehicleSummary.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(details.DeepLinkUrl))
        {
            descriptionLines.Add($"View ride: {details.DeepLinkUrl}");
        }

        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//Tahan Kuuti//RideShare//EN",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "BEGIN:VEVENT",
            $"UID:rideshare-transport-{details.TransportId:D}@rideshare.ee",
            $"DTSTAMP:{FormatUtc(stampUtc)}",
            $"DTSTART:{FormatUtc(startUtc)}",
            $"DTEND:{FormatUtc(endUtc)}",
            $"SUMMARY:{EscapeText(summary)}",
            $"LOCATION:{EscapeText(location)}",
            $"DESCRIPTION:{EscapeText(string.Join("\n", descriptionLines))}"
        };

        if (!string.IsNullOrWhiteSpace(details.DeepLinkUrl))
        {
            lines.Add($"URL:{EscapeText(details.DeepLinkUrl)}");
        }

        lines.Add("STATUS:CONFIRMED");
        lines.Add("END:VEVENT");
        lines.Add("END:VCALENDAR");

        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            sb.Append(FoldLine(line));
            sb.Append("\r\n");
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string FormatUtc(DateTime utc) =>
        utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    public static string EscapeText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal);
    }

    private static string FoldLine(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= MaxOctetsPerLine)
        {
            return line;
        }

        var result = new StringBuilder();
        var currentLineBytes = 0;
        var limit = MaxOctetsPerLine;

        var enumerator = StringInfo.GetTextElementEnumerator(line);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            var elementBytes = Encoding.UTF8.GetByteCount(element);

            if (currentLineBytes + elementBytes > limit && currentLineBytes > 0)
            {
                result.Append("\r\n ");
                currentLineBytes = 1; // leading space octet on folded line
                limit = MaxOctetsPerLine;
            }

            result.Append(element);
            currentLineBytes += elementBytes;
        }

        return result.ToString();
    }

    private static bool IsValidCoordinate(double? lat, double? lng) =>
        lat.HasValue && lng.HasValue
        && double.IsFinite(lat.Value) && double.IsFinite(lng.Value)
        && lat.Value is >= -90 and <= 90
        && lng.Value is >= -180 and <= 180;

    private static double HaversineKm(double lat1, double lng1, double lat2, double lng2)
    {
        var dLat = ToRadians(lat2 - lat1);
        var dLng = ToRadians(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
                * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0, 1 - a)));
        return EarthRadiusKm * c;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}