namespace RideShare.Domain.ValueObjects;

/// <summary>
/// Immutable geographic coordinate pair enforcing valid finite latitude [-90, 90] and longitude [-180, 180] bounds.
/// </summary>
public sealed record GeoPoint
{
    public const double MinLatitude = -90.0;
    public const double MaxLatitude = 90.0;
    public const double MinLongitude = -180.0;
    public const double MaxLongitude = 180.0;

    public double Latitude { get; private set; }
    public double Longitude { get; private set; }

    private GeoPoint()
    {
    }

    private GeoPoint(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    public static GeoPoint Create(double latitude, double longitude)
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

        return new GeoPoint(latitude, longitude);
    }

    public static GeoPoint? FromNullable(double? latitude, double? longitude)
    {
        if (!latitude.HasValue && !longitude.HasValue)
        {
            return null;
        }

        if (!latitude.HasValue || !longitude.HasValue)
        {
            throw new ArgumentException("Latitude and Longitude must both be provided or both be null.");
        }

        return Create(latitude.Value, longitude.Value);
    }

    public static bool IsValid(double latitude, double longitude) =>
        IsFiniteInRange(latitude, MinLatitude, MaxLatitude)
        && IsFiniteInRange(longitude, MinLongitude, MaxLongitude);

    private static bool IsFiniteInRange(double value, double min, double max) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value >= min && value <= max;
}