namespace RideShare.Application.Helpers;

public static class GeoCorridorMath
{
    private const double EarthRadiusKm = 6371.0;
    private const double DegToRad = Math.PI / 180.0;
    private const double DirectionTolerance = 0.05;

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = (lat2 - lat1) * DegToRad;
        var dLon = (lon2 - lon1) * DegToRad;
        var rLat1 = lat1 * DegToRad;
        var rLat2 = lat2 * DegToRad;

        var sinDLat = Math.Sin(dLat / 2.0);
        var sinDLon = Math.Sin(dLon / 2.0);
        var a = (sinDLat * sinDLat) + (Math.Cos(rLat1) * Math.Cos(rLat2) * sinDLon * sinDLon);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        return EarthRadiusKm * c;
    }

    public static (double DistanceKm, double Progress) ProjectPointOntoSegment(
        double pLat,
        double pLon,
        double aLat,
        double aLon,
        double bLat,
        double bLon)
    {
        var meanLatRad = ((aLat + bLat) / 2.0) * DegToRad;
        var cosLat = Math.Max(0.01, Math.Cos(meanLatRad));

        var ax = aLon * cosLat;
        var ay = aLat;
        var bx = bLon * cosLat;
        var by = bLat;
        var px = pLon * cosLat;
        var py = pLat;

        var abx = bx - ax;
        var aby = by - ay;
        var abLenSq = (abx * abx) + (aby * aby);

        if (abLenSq < 1e-12)
        {
            return (HaversineKm(pLat, pLon, aLat, aLon), 0.0);
        }

        var t = (((px - ax) * abx) + ((py - ay) * aby)) / abLenSq;
        var clampedT = Math.Clamp(t, 0.0, 1.0);

        var closestLat = aLat + (clampedT * (bLat - aLat));
        var closestLon = aLon + (clampedT * (bLon - aLon));

        return (HaversineKm(pLat, pLon, closestLat, closestLon), clampedT);
    }

    public static bool IsRideInCorridor(
        double? rideStartLat,
        double? rideStartLon,
        double? rideDestLat,
        double? rideDestLon,
        double searchOriginLat,
        double searchOriginLon,
        double searchDestLat,
        double searchDestLon,
        double maxDetourKm)
    {
        if (!rideStartLat.HasValue || !rideStartLon.HasValue || !rideDestLat.HasValue || !rideDestLon.HasValue)
        {
            return false;
        }

        var (startDist, startT) = ProjectPointOntoSegment(
            rideStartLat.Value,
            rideStartLon.Value,
            searchOriginLat,
            searchOriginLon,
            searchDestLat,
            searchDestLon);

        if (startDist > maxDetourKm)
        {
            return false;
        }

        var (destDist, destT) = ProjectPointOntoSegment(
            rideDestLat.Value,
            rideDestLon.Value,
            searchOriginLat,
            searchOriginLon,
            searchDestLat,
            searchDestLon);

        if (destDist > maxDetourKm)
        {
            return false;
        }

        return startT <= destT + DirectionTolerance;
    }

    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) GetBoundingBox(
        double originLat,
        double originLon,
        double destLat,
        double destLon,
        double maxDetourKm)
    {
        var polewardLatRad = Math.Max(Math.Abs(originLat), Math.Abs(destLat)) * DegToRad;
        var latDelta = (maxDetourKm / 111.0) + 0.05;
        var lonDelta = (maxDetourKm / (111.0 * Math.Max(0.1, Math.Cos(polewardLatRad)))) + 0.05;

        return (
            MinLat: Math.Max(-90.0, Math.Min(originLat, destLat) - latDelta),
            MaxLat: Math.Min(90.0, Math.Max(originLat, destLat) + latDelta),
            MinLon: Math.Max(-180.0, Math.Min(originLon, destLon) - lonDelta),
            MaxLon: Math.Min(180.0, Math.Max(originLon, destLon) + lonDelta)
        );
    }
}