namespace RideShare.Domain.ValueObjects;

/// <summary>
/// Ephemeral latest-only live driver location snapshot enforcing coordinate bounds and ride-day active window invariants.
/// </summary>
public sealed record LiveDriverLocation
{
    public const double MinLatitude = -90.0;
    public const double MaxLatitude = 90.0;
    public const double MinLongitude = -180.0;
    public const double MaxLongitude = 180.0;
    public const double MinHeading = 0.0;
    public const double MaxHeading = 360.0;

    public static readonly TimeSpan BeforeDepartureWindow = TimeSpan.FromHours(1);
    public static readonly TimeSpan AfterDepartureGraceWindow = TimeSpan.FromHours(6);
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(15);

    public double Latitude { get; }
    public double Longitude { get; }
    public double? Heading { get; }
    public DateTime UpdatedAtUtc { get; }
    public DateTime ExpiresAtUtc { get; }

    private LiveDriverLocation(
        double latitude,
        double longitude,
        double? heading,
        DateTime updatedAtUtc,
        DateTime expiresAtUtc)
    {
        Latitude = latitude;
        Longitude = longitude;
        Heading = heading;
        UpdatedAtUtc = updatedAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        IsFiniteInRange(latitude, MinLatitude, MaxLatitude)
        && IsFiniteInRange(longitude, MinLongitude, MaxLongitude);

    public static bool IsValidHeading(double? heading) =>
        !heading.HasValue || IsFiniteInRange(heading.Value, MinHeading, MaxHeading);

    public static LiveDriverLocation Create(
        double latitude,
        double longitude,
        double? heading,
        DateTime utcNow,
        DateTime? maxExpiresAtUtc = null)
    {
        if (!IsFiniteInRange(latitude, MinLatitude, MaxLatitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(latitude),
                latitude,
                $"Latitude must be a finite number between {MinLatitude} and {MaxLatitude}.");
        }

        if (!IsFiniteInRange(longitude, MinLongitude, MaxLongitude))
        {
            throw new ArgumentOutOfRangeException(
                nameof(longitude),
                longitude,
                $"Longitude must be a finite number between {MinLongitude} and {MaxLongitude}.");
        }

        if (heading.HasValue && !IsFiniteInRange(heading.Value, MinHeading, MaxHeading))
        {
            throw new ArgumentOutOfRangeException(
                nameof(heading),
                heading,
                $"Heading must be a finite number between {MinHeading} and {MaxHeading}.");
        }

        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var expiresAtUtc = normalizedNow + DefaultTtl;
        if (maxExpiresAtUtc.HasValue)
        {
            var normalizedMax = DateTime.SpecifyKind(maxExpiresAtUtc.Value, DateTimeKind.Utc);
            if (normalizedMax < expiresAtUtc)
            {
                expiresAtUtc = normalizedMax;
            }
        }

        return new LiveDriverLocation(latitude, longitude, heading, normalizedNow, expiresAtUtc);
    }

    public static LiveDriverLocation? FromPersisted(
        double? latitude,
        double? longitude,
        double? heading,
        DateTime? updatedAtUtc,
        DateTime? expiresAtUtc,
        DateTime utcNow)
    {
        if (!latitude.HasValue
            || !longitude.HasValue
            || !updatedAtUtc.HasValue
            || !expiresAtUtc.HasValue)
        {
            return null;
        }

        if (!IsValidCoordinate(latitude.Value, longitude.Value) || !IsValidHeading(heading))
        {
            return null;
        }

        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var normalizedExpiresAt = DateTime.SpecifyKind(expiresAtUtc.Value, DateTimeKind.Utc);
        if (normalizedExpiresAt <= normalizedNow)
        {
            return null;
        }

        var normalizedUpdatedAt = DateTime.SpecifyKind(updatedAtUtc.Value, DateTimeKind.Utc);
        return new LiveDriverLocation(
            latitude.Value,
            longitude.Value,
            heading,
            normalizedUpdatedAt,
            normalizedExpiresAt);
    }

    public static bool IsWithinWindow(DateTime startAtUtc, DateTime utcNow)
    {
        var normalizedStart = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc);
        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return normalizedNow >= normalizedStart - BeforeDepartureWindow
               && normalizedNow <= normalizedStart + AfterDepartureGraceWindow;
    }

    private static bool IsFiniteInRange(double value, double min, double max) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value >= min && value <= max;
}