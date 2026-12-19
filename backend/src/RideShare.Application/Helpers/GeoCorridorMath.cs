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

    public static bool IsRideOriginInCorridor(
        double? rideStartLat,
        double? rideStartLon,
        double searchOriginLat,
        double searchOriginLon,
        double maxDetourKm)
    {
        if (!rideStartLat.HasValue || !rideStartLon.HasValue)
        {
            return false;
        }

        return HaversineKm(rideStartLat.Value, rideStartLon.Value, searchOriginLat, searchOriginLon) <= maxDetourKm;
    }

    public static bool IsRideDestInCorridor(
        double? rideDestLat,
        double? rideDestLon,
        double searchDestLat,
        double searchDestLon,
        double maxDetourKm)
    {
        if (!rideDestLat.HasValue || !rideDestLon.HasValue)
        {
            return false;
        }

        return HaversineKm(rideDestLat.Value, rideDestLon.Value, searchDestLat, searchDestLon) <= maxDetourKm;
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
        var routePoints = BuildOfferRoutePoints(rideStartLat, rideStartLon, rideDestLat, rideDestLon, stopPoints);
        if (routePoints == null)
        {
            return false;
        }

        return DoesRouteCoverSegment(
            routePoints,
            searchOriginLat,
            searchOriginLon,
            searchDestLat,
            searchDestLon,
            maxDetourKm);
    }

    /// <summary>
    /// Evaluates whether a driver's route [rideStart, ...stopPoints, rideDest] passes within maxDetourKm
    /// of the searcher's origin before reaching the final destination (single-sided origin search).
    /// </summary>
    public static bool IsOfferOriginInCorridor(
        double? rideStartLat,
        double? rideStartLon,
        double? rideDestLat,
        double? rideDestLon,
        IReadOnlyList<(double Lat, double Lon)>? stopPoints,
        double searchOriginLat,
        double searchOriginLon,
        double maxDetourKm)
    {
        var routePoints = BuildOfferRoutePoints(rideStartLat, rideStartLon, rideDestLat, rideDestLon, stopPoints);
        if (routePoints == null)
        {
            return false;
        }

        return DoesRouteCoverOriginPoint(routePoints, searchOriginLat, searchOriginLon, maxDetourKm);
    }

    /// <summary>
    /// Evaluates whether a driver's route [rideStart, ...stopPoints, rideDest] passes within maxDetourKm
    /// of the searcher's destination after departing the start location (single-sided destination search).
    /// </summary>
    public static bool IsOfferDestInCorridor(
        double? rideStartLat,
        double? rideStartLon,
        double? rideDestLat,
        double? rideDestLon,
        IReadOnlyList<(double Lat, double Lon)>? stopPoints,
        double searchDestLat,
        double searchDestLon,
        double maxDetourKm)
    {
        var routePoints = BuildOfferRoutePoints(rideStartLat, rideStartLon, rideDestLat, rideDestLon, stopPoints);
        if (routePoints == null)
        {
            return false;
        }

        return DoesRouteCoverDestPoint(routePoints, searchDestLat, searchDestLon, maxDetourKm);
    }

    private static List<(double Lat, double Lon)>? BuildOfferRoutePoints(
        double? rideStartLat,
        double? rideStartLon,
        double? rideDestLat,
        double? rideDestLon,
        IReadOnlyList<(double Lat, double Lon)>? stopPoints)
    {
        if (!rideStartLat.HasValue || !rideStartLon.HasValue || !rideDestLat.HasValue || !rideDestLon.HasValue)
        {
            return null;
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
        return routePoints;
    }

    /// <summary>
    /// Evaluates whether a route prefix covers the searched origin within maxDetourKm.
    /// When <paramref name="endsAtDestination"/> is true, the origin must lie strictly before
    /// the final point of <paramref name="prefixPoints"/> (not at the destination itself).
    /// When false, every point in <paramref name="prefixPoints"/> already precedes the destination stop.
    /// </summary>
    public static bool DoesPrefixCoverOriginPoint(
        IReadOnlyList<(double Lat, double Lon)> prefixPoints,
        bool endsAtDestination,
        double originLat,
        double originLon,
        double maxDetourKm)
    {
        if (prefixPoints.Count == 0)
        {
            return false;
        }

        if (endsAtDestination)
        {
            if (prefixPoints.Count == 1)
            {
                return false;
            }

            return DoesRouteCoverOriginPoint(prefixPoints, originLat, originLon, maxDetourKm);
        }

        return IsPointNearPolyline(prefixPoints, originLat, originLon, maxDetourKm);
    }

    /// <summary>
    /// Evaluates whether a route suffix covers the searched destination within maxDetourKm.
    /// When <paramref name="startsAtOrigin"/> is true, the destination must lie strictly after
    /// the first point of <paramref name="suffixPoints"/> (not at the origin itself).
    /// When false, every point in <paramref name="suffixPoints"/> already follows the origin stop.
    /// </summary>
    public static bool DoesSuffixCoverDestPoint(
        IReadOnlyList<(double Lat, double Lon)> suffixPoints,
        bool startsAtOrigin,
        double destLat,
        double destLon,
        double maxDetourKm)
    {
        if (suffixPoints.Count == 0)
        {
            return false;
        }

        if (startsAtOrigin)
        {
            if (suffixPoints.Count == 1)
            {
                return false;
            }

            return DoesRouteCoverDestPoint(suffixPoints, destLat, destLon, maxDetourKm);
        }

        return IsPointNearPolyline(suffixPoints, destLat, destLon, maxDetourKm);
    }

    private static bool IsPointNearPolyline(
        IReadOnlyList<(double Lat, double Lon)> routePoints,
        double pointLat,
        double pointLon,
        double maxDetourKm)
    {
        if (routePoints.Count == 0) return false;
        if (routePoints.Count == 1)
        {
            return HaversineKm(pointLat, pointLon, routePoints[0].Lat, routePoints[0].Lon) <= maxDetourKm;
        }

        for (var i = 0; i < routePoints.Count - 1; i++)
        {
            var a = routePoints[i];
            var b = routePoints[i + 1];
            var (dist, _) = ProjectPointOntoSegment(pointLat, pointLon, a.Lat, a.Lon, b.Lat, b.Lon);
            if (dist <= maxDetourKm)
            {
                return true;
            }
        }

        return false;
    }

    private static bool DoesRouteCoverOriginPoint(
        IReadOnlyList<(double Lat, double Lon)> routePoints,
        double originLat,
        double originLon,
        double maxDetourKm)
    {
        if (routePoints.Count == 0) return false;
        if (routePoints.Count == 1)
        {
            return HaversineKm(originLat, originLon, routePoints[0].Lat, routePoints[0].Lon) <= maxDetourKm;
        }

        var totalKm = ComputeTotalRouteKm(routePoints);
        var minRemainingThresholdKm = totalKm < 0.5 ? 0.0 : Math.Min(1.0, totalKm * 0.05);
        var cumulativeKm = 0.0;

        for (var i = 0; i < routePoints.Count - 1; i++)
        {
            var a = routePoints[i];
            var b = routePoints[i + 1];
            var segLenKm = HaversineKm(a.Lat, a.Lon, b.Lat, b.Lon);
            var (dist, t) = ProjectPointOntoSegment(originLat, originLon, a.Lat, a.Lon, b.Lat, b.Lon);
            if (dist <= maxDetourKm)
            {
                var traveledKm = cumulativeKm + (t * segLenKm);
                var remainingKm = totalKm - traveledKm;
                if (totalKm < 0.5 || remainingKm > minRemainingThresholdKm)
                {
                    return true;
                }
            }

            cumulativeKm += segLenKm;
        }

        return false;
    }

    private static bool DoesRouteCoverDestPoint(
        IReadOnlyList<(double Lat, double Lon)> routePoints,
        double destLat,
        double destLon,
        double maxDetourKm)
    {
        if (routePoints.Count == 0) return false;
        if (routePoints.Count == 1)
        {
            return HaversineKm(destLat, destLon, routePoints[0].Lat, routePoints[0].Lon) <= maxDetourKm;
        }

        var totalKm = ComputeTotalRouteKm(routePoints);
        var minTraveledThresholdKm = totalKm < 0.5 ? 0.0 : Math.Min(1.0, totalKm * 0.05);
        var cumulativeKm = 0.0;

        for (var i = 0; i < routePoints.Count - 1; i++)
        {
            var a = routePoints[i];
            var b = routePoints[i + 1];
            var segLenKm = HaversineKm(a.Lat, a.Lon, b.Lat, b.Lon);
            var (dist, t) = ProjectPointOntoSegment(destLat, destLon, a.Lat, a.Lon, b.Lat, b.Lon);
            if (dist <= maxDetourKm)
            {
                var traveledKm = cumulativeKm + (t * segLenKm);
                if (totalKm < 0.5 || traveledKm > minTraveledThresholdKm)
                {
                    return true;
                }
            }

            cumulativeKm += segLenKm;
        }

        return false;
    }

    private static double ComputeTotalRouteKm(IReadOnlyList<(double Lat, double Lon)> routePoints)
    {
        var total = 0.0;
        for (var i = 0; i < routePoints.Count - 1; i++)
        {
            total += HaversineKm(
                routePoints[i].Lat,
                routePoints[i].Lon,
                routePoints[i + 1].Lat,
                routePoints[i + 1].Lon);
        }
        return total;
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