namespace RideShare.Application.Helpers;

public static class GeoCorridorMath
{
    private const double EarthRadiusKm = 6371.0;
    private const double DegToRad = Math.PI / 180.0;
    private const double DirectionTolerance = 0.05;
    private const double MaxBackwardToleranceKm = 5.0;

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

    /// <summary>
    /// Evaluates whether a passenger's ride [rideStart, rideDest] lies along a searched driver corridor
    /// [searchOrigin, searchDest] within maxDetourKm in forward progress order (used for TransportNeeds).
    /// </summary>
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

        return DoesRouteCoverSegment(
            [(searchOriginLat, searchOriginLon), (searchDestLat, searchDestLon)],
            rideStartLat.Value,
            rideStartLon.Value,
            rideDestLat.Value,
            rideDestLon.Value,
            maxDetourKm);
    }

    /// <summary>
    /// Evaluates whether a driver's route [rideStart, ...stopPoints, rideDest] passes within maxDetourKm
    /// of the searcher's origin and destination in forward progress order (used for TransportOffers).
    /// </summary>
    public static bool IsOfferInCorridor(
        double? rideStartLat,
        double? rideStartLon,
        double? rideDestLat,
        double? rideDestLon,
        IReadOnlyList<(double Lat, double Lon)>? stopPoints,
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

        var routePoints = new List<(double Lat, double Lon)>(2 + (stopPoints?.Count ?? 0))
        {
            (rideStartLat.Value, rideStartLon.Value)
        };
        if (stopPoints != null)
        {
            routePoints.AddRange(stopPoints);
        }
        routePoints.Add((rideDestLat.Value, rideDestLon.Value));

        return DoesRouteCoverSegment(
            routePoints,
            searchOriginLat,
            searchOriginLon,
            searchDestLat,
            searchDestLon,
            maxDetourKm);
    }

    /// <summary>
    /// Checks whether a polyline route passes within maxDetourKm of segmentStart followed by segmentDest
    /// in forward cumulative distance order along the polyline.
    /// </summary>
    public static bool DoesRouteCoverSegment(
        IReadOnlyList<(double Lat, double Lon)> routePoints,
        double segmentStartLat,
        double segmentStartLon,
        double segmentDestLat,
        double segmentDestLon,
        double maxDetourKm)
    {
        if (routePoints.Count == 0)
        {
            return false;
        }

        if (routePoints.Count == 1)
        {
            var pt = routePoints[0];
            return HaversineKm(segmentStartLat, segmentStartLon, pt.Lat, pt.Lon) <= maxDetourKm
                   && HaversineKm(segmentDestLat, segmentDestLon, pt.Lat, pt.Lon) <= maxDetourKm;
        }

        var minOriginProgressKm = double.PositiveInfinity;
        var maxDestProgressKm = double.NegativeInfinity;
        var cumulativeKm = 0.0;

        for (var i = 0; i < routePoints.Count - 1; i++)
        {
            var a = routePoints[i];
            var b = routePoints[i + 1];
            var segLenKm = HaversineKm(a.Lat, a.Lon, b.Lat, b.Lon);

            var (originDist, originT) = ProjectPointOntoSegment(
                segmentStartLat,
                segmentStartLon,
                a.Lat,
                a.Lon,
                b.Lat,
                b.Lon);

            if (originDist <= maxDetourKm)
            {
                var originProgKm = cumulativeKm + (originT * segLenKm);
                if (originProgKm < minOriginProgressKm)
                {
                    minOriginProgressKm = originProgKm;
                }
            }

            var (destDist, destT) = ProjectPointOntoSegment(
                segmentDestLat,
                segmentDestLon,
                a.Lat,
                a.Lon,
                b.Lat,
                b.Lon);

            if (destDist <= maxDetourKm)
            {
                var destProgKm = cumulativeKm + (destT * segLenKm);
                if (destProgKm > maxDestProgressKm)
                {
                    maxDestProgressKm = destProgKm;
                }
            }

            cumulativeKm += segLenKm;
        }

        if (double.IsPositiveInfinity(minOriginProgressKm) || double.IsNegativeInfinity(maxDestProgressKm))
        {
            return false;
        }

        var toleranceKm = Math.Min(cumulativeKm * DirectionTolerance, MaxBackwardToleranceKm);
        return minOriginProgressKm <= maxDestProgressKm + toleranceKm;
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