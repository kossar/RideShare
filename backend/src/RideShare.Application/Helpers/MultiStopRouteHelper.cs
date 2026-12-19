using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.Helpers;

public sealed record RouteEndpointInfo(
    string City,
    string? Address,
    double? Latitude,
    double? Longitude);

public sealed record RouteStopInfo(
    Guid Id,
    int OrderIndex,
    string City,
    string? Address,
    double? Latitude,
    double? Longitude,
    int? EstimatedOffsetMinutes,
    decimal? PriceFromStart);

public sealed record BookedSegmentInfo(
    Guid? PickupStopId,
    Guid? DropoffStopId,
    int PersonCount);

public enum SegmentResolutionError
{
    None = 0,
    PickupStopNotFound = 1,
    DropoffStopNotFound = 2,
    InvalidStopOrder = 3
}

public static class MultiStopRouteHelper
{
    public static (int BoardIndex, int AlightIndex, SegmentResolutionError Error) ResolveSegmentBounds(
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        Guid? pickupStopId,
        Guid? dropoffStopId)
    {
        var boardIndex = 0;
        if (pickupStopId.HasValue)
        {
            var foundIdx = -1;
            for (var i = 0; i < activeOrderedStops.Count; i++)
            {
                if (activeOrderedStops[i].Id == pickupStopId.Value)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx < 0)
            {
                return (0, 0, SegmentResolutionError.PickupStopNotFound);
            }

            boardIndex = 1 + foundIdx;
        }

        var alightIndex = activeOrderedStops.Count + 1;
        if (dropoffStopId.HasValue)
        {
            var foundIdx = -1;
            for (var i = 0; i < activeOrderedStops.Count; i++)
            {
                if (activeOrderedStops[i].Id == dropoffStopId.Value)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx < 0)
            {
                return (0, 0, SegmentResolutionError.DropoffStopNotFound);
            }

            alightIndex = 1 + foundIdx;
        }

        if (boardIndex >= alightIndex)
        {
            return (0, 0, SegmentResolutionError.InvalidStopOrder);
        }

        return (boardIndex, alightIndex, SegmentResolutionError.None);
    }

    /// <summary>
    /// Resolves segment bounds for an already-persisted booking. If a stop was later soft-deleted,
    /// falls back conservatively to the route origin/destination so occupied seats are never undercounted.
    /// </summary>
    public static (int BoardIndex, int AlightIndex) ResolvePersistedSegmentBounds(
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        Guid? pickupStopId,
        Guid? dropoffStopId)
    {
        var legCount = activeOrderedStops.Count + 1;
        var boardIndex = 0;
        if (pickupStopId.HasValue)
        {
            for (var i = 0; i < activeOrderedStops.Count; i++)
            {
                if (activeOrderedStops[i].Id == pickupStopId.Value)
                {
                    boardIndex = 1 + i;
                    break;
                }
            }
        }

        var alightIndex = legCount;
        if (dropoffStopId.HasValue)
        {
            for (var i = 0; i < activeOrderedStops.Count; i++)
            {
                if (activeOrderedStops[i].Id == dropoffStopId.Value)
                {
                    alightIndex = 1 + i;
                    break;
                }
            }
        }

        if (boardIndex >= alightIndex)
        {
            return (0, legCount);
        }

        return (boardIndex, alightIndex);
    }

    public static int[] ComputeLegOccupiedSeats(
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        IReadOnlyList<BookedSegmentInfo> acceptedBookings)
    {
        var legCount = activeOrderedStops.Count + 1;
        var occupied = new int[legCount];

        if (acceptedBookings.Count > 0)
        {
            var stopIndexById = new Dictionary<Guid, int>(activeOrderedStops.Count);
            for (var i = 0; i < activeOrderedStops.Count; i++)
            {
                if (activeOrderedStops[i].Id != Guid.Empty)
                {
                    stopIndexById[activeOrderedStops[i].Id] = 1 + i;
                }
            }

            foreach (var booking in acceptedBookings)
            {
                if (booking.PersonCount <= 0)
                {
                    continue;
                }

                var bBoard = booking.PickupStopId.HasValue && stopIndexById.TryGetValue(booking.PickupStopId.Value, out var pIdx)
                    ? pIdx
                    : 0;
                var bAlight = booking.DropoffStopId.HasValue && stopIndexById.TryGetValue(booking.DropoffStopId.Value, out var dIdx)
                    ? dIdx
                    : legCount;

                if (bBoard >= bAlight)
                {
                    bBoard = 0;
                    bAlight = legCount;
                }

                for (var leg = bBoard; leg < bAlight; leg++)
                {
                    occupied[leg] += booking.PersonCount;
                }
            }
        }

        return occupied;
    }

    public static int[] ComputeLegRemainingSeats(
        int availableSeatCount,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        IReadOnlyList<BookedSegmentInfo> acceptedBookings)
    {
        var occupied = ComputeLegOccupiedSeats(activeOrderedStops, acceptedBookings);
        var remaining = new int[occupied.Length];
        for (var leg = 0; leg < occupied.Length; leg++)
        {
            remaining[leg] = Math.Max(0, availableSeatCount - occupied[leg]);
        }

        return remaining;
    }

    public static int GetSegmentRemainingSeats(int[] legRemainingSeats, int boardIndex, int alightIndex)
    {
        if (legRemainingSeats.Length == 0 || boardIndex >= alightIndex)
        {
            return 0;
        }

        var start = Math.Max(0, boardIndex);
        var end = Math.Min(legRemainingSeats.Length, alightIndex);
        if (start >= end)
        {
            return 0;
        }

        var min = int.MaxValue;
        for (var i = start; i < end; i++)
        {
            if (legRemainingSeats[i] < min)
            {
                min = legRemainingSeats[i];
            }
        }

        return min == int.MaxValue ? 0 : min;
    }

    public static decimal[] ComputeCumulativePricesFromStart(
        decimal totalPrice,
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest)
    {
        var count = activeOrderedStops.Count;
        var prices = new decimal[count + 2];
        prices[0] = 0m;
        prices[count + 1] = Math.Max(0m, totalPrice);

        if (count == 0)
        {
            return prices;
        }

        // Build cumulative positions (km if all coordinates are valid, otherwise uniform step index).
        var positions = new double[count + 2];
        var coordsValid = HasValidCoords(start.Latitude, start.Longitude)
                          && HasValidCoords(dest.Latitude, dest.Longitude)
                          && activeOrderedStops.All(s => HasValidCoords(s.Latitude, s.Longitude));

        if (coordsValid)
        {
            var points = new (double Lat, double Lon)[count + 2];
            points[0] = (start.Latitude!.Value, start.Longitude!.Value);
            for (var i = 0; i < count; i++)
            {
                points[i + 1] = (activeOrderedStops[i].Latitude!.Value, activeOrderedStops[i].Longitude!.Value);
            }
            points[count + 1] = (dest.Latitude!.Value, dest.Longitude!.Value);

            positions[0] = 0.0;
            for (var i = 1; i < points.Length; i++)
            {
                positions[i] = positions[i - 1] + GeoCorridorMath.HaversineKm(
                    points[i - 1].Lat, points[i - 1].Lon,
                    points[i].Lat, points[i].Lon);
            }

            if (positions[count + 1] <= 0.0)
            {
                coordsValid = false;
            }
        }

        if (!coordsValid)
        {
            for (var i = 0; i < prices.Length; i++)
            {
                positions[i] = i;
            }
        }

        // Anchor known explicit stop prices first, clamped within [0, totalPrice] and monotonic.
        var isExplicit = new bool[count + 2];
        isExplicit[0] = true;
        isExplicit[count + 1] = true;

        var lastExplicitPrice = 0m;
        for (var i = 1; i <= count; i++)
        {
            var explicitPrice = activeOrderedStops[i - 1].PriceFromStart;
            if (explicitPrice.HasValue)
            {
                var clamped = Math.Clamp(explicitPrice.Value, lastExplicitPrice, prices[count + 1]);
                prices[i] = clamped;
                isExplicit[i] = true;
                lastExplicitPrice = clamped;
            }
        }

        // Prorate any omitted stops between surrounding explicit anchors using distance/position ratios.
        var prevAnchor = 0;
        for (var i = 1; i <= count + 1; i++)
        {
            if (!isExplicit[i])
            {
                continue;
            }

            if (i - prevAnchor > 1)
            {
                var spanPos = positions[i] - positions[prevAnchor];
                var spanPrice = prices[i] - prices[prevAnchor];
                for (var k = prevAnchor + 1; k < i; k++)
                {
                    var ratio = spanPos > 0.0
                        ? (positions[k] - positions[prevAnchor]) / spanPos
                        : (double)(k - prevAnchor) / (i - prevAnchor);
                    var prorated = prices[prevAnchor] + Math.Round(spanPrice * (decimal)ratio, 2, MidpointRounding.AwayFromZero);
                    prices[k] = Math.Clamp(prorated, prices[k - 1], prices[i]);
                }
            }

            prevAnchor = i;
        }

        return prices;
    }

    public static decimal ComputeSegmentPrice(
        decimal totalPrice,
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest,
        int boardIndex,
        int alightIndex)
    {
        if (boardIndex == 0 && alightIndex == activeOrderedStops.Count + 1)
        {
            return Math.Max(0m, totalPrice);
        }

        var cumPrices = ComputeCumulativePricesFromStart(totalPrice, start, activeOrderedStops, dest);
        var b = Math.Clamp(boardIndex, 0, cumPrices.Length - 1);
        var a = Math.Clamp(alightIndex, 0, cumPrices.Length - 1);
        return Math.Max(0m, cumPrices[a] - cumPrices[b]);
    }

    public static DateTime? ComputeEstimatedPickupAt(
        DateTime offerStartAt,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        int boardIndex)
    {
        if (boardIndex == 0)
        {
            return offerStartAt;
        }

        var stopIdx = boardIndex - 1;
        if (stopIdx >= 0 && stopIdx < activeOrderedStops.Count)
        {
            var offset = activeOrderedStops[stopIdx].EstimatedOffsetMinutes;
            return offset.HasValue ? offerStartAt.AddMinutes(offset.Value) : null;
        }

        return null;
    }

    public static MatchedStopModel BuildMatchedStopModel(
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest,
        int pointIndex,
        bool includeAddress)
    {
        if (pointIndex <= 0)
        {
            return new MatchedStopModel
            {
                StopId = null,
                OrderIndex = -1,
                City = start.City,
                Address = includeAddress ? start.Address : null,
                Latitude = start.Latitude,
                Longitude = start.Longitude,
                EstimatedOffsetMinutes = 0,
                IsRouteOrigin = true,
                IsRouteDestination = false
            };
        }

        var stopIdx = pointIndex - 1;
        if (stopIdx < activeOrderedStops.Count)
        {
            var stop = activeOrderedStops[stopIdx];
            return new MatchedStopModel
            {
                StopId = stop.Id,
                OrderIndex = stop.OrderIndex,
                City = stop.City,
                Address = includeAddress ? stop.Address : null,
                Latitude = stop.Latitude,
                Longitude = stop.Longitude,
                EstimatedOffsetMinutes = stop.EstimatedOffsetMinutes,
                IsRouteOrigin = false,
                IsRouteDestination = false
            };
        }

        return new MatchedStopModel
        {
            StopId = null,
            OrderIndex = activeOrderedStops.Count,
            City = dest.City,
            Address = includeAddress ? dest.Address : null,
            Latitude = dest.Latitude,
            Longitude = dest.Longitude,
            EstimatedOffsetMinutes = null,
            IsRouteOrigin = false,
            IsRouteDestination = true
        };
    }

    public static bool MatchesOriginCorridorWithDestinationCity(
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest,
        double originLat,
        double originLng,
        string destinationCity,
        double maxDetourKm)
    {
        if (string.IsNullOrWhiteSpace(destinationCity))
        {
            return false;
        }

        var (cities, coords) = BuildRouteArrays(start, activeOrderedStops, dest);
        var trimmedDest = destinationCity.Trim();
        var maxDestIndex = FindLastMatchingCityIndex(cities, trimmedDest, startIndex: 1, endIndex: cities.Length - 1);
        if (maxDestIndex < 1)
        {
            return false;
        }

        return CoversOriginBeforeIndex(coords, maxDestIndex, originLat, originLng, maxDetourKm);
    }

    public static bool MatchesOriginCityWithDestCorridor(
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest,
        string originCity,
        double destLat,
        double destLng,
        double maxDetourKm)
    {
        if (string.IsNullOrWhiteSpace(originCity))
        {
            return false;
        }

        var (cities, coords) = BuildRouteArrays(start, activeOrderedStops, dest);
        var trimmedOrigin = originCity.Trim();
        var minOriginIndex = FindFirstMatchingCityIndex(cities, trimmedOrigin, startIndex: 0, endIndex: cities.Length - 2);
        if (minOriginIndex < 0)
        {
            return false;
        }

        return CoversDestAfterIndex(coords, minOriginIndex, destLat, destLng, maxDetourKm);
    }

    public static (int BoardIndex, int AlightIndex)? FindMatchedSegmentIndices(
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest,
        string? originCity,
        string? destinationCity,
        double? originLat,
        double? originLng,
        double? destLat,
        double? destLng,
        double maxDetourKm)
    {
        var hasOriginText = !string.IsNullOrWhiteSpace(originCity);
        var hasDestText = !string.IsNullOrWhiteSpace(destinationCity);
        var hasOriginCoords = originLat.HasValue && originLng.HasValue;
        var hasDestCoords = destLat.HasValue && destLng.HasValue;

        if (!hasOriginText && !hasDestText && !hasOriginCoords && !hasDestCoords)
        {
            return null;
        }

        var (cities, coords) = BuildRouteArrays(start, activeOrderedStops, dest);
        var lastIndex = cities.Length - 1;

        var trimmedOrigin = hasOriginText ? originCity!.Trim() : null;
        var trimmedDest = hasDestText ? destinationCity!.Trim() : null;

        bool MatchesPointText(int idx, string? query) =>
            string.IsNullOrWhiteSpace(query)
            || cities[idx].Contains(query, StringComparison.OrdinalIgnoreCase);

        if (hasOriginCoords && !hasDestCoords && hasDestText)
        {
            var maxDestIndex = FindLastMatchingCityIndex(cities, trimmedDest!, startIndex: 1, endIndex: lastIndex);
            if (maxDestIndex < 1
                || !CoversOriginBeforeIndex(coords, maxDestIndex, originLat!.Value, originLng!.Value, maxDetourKm))
            {
                return null;
            }

            var boardIndex = FindClosestBoardingIndex(
                coords,
                originLat.Value,
                originLng.Value,
                maxDetourKm,
                maxExclusiveIndex: maxDestIndex);
            if (!boardIndex.HasValue)
            {
                return null;
            }

            var alightIndex = FindFirstMatchingCityIndex(cities, trimmedDest!, startIndex: boardIndex.Value + 1, endIndex: lastIndex);
            return alightIndex >= 0 ? (boardIndex.Value, alightIndex) : null;
        }

        if (!hasOriginCoords && hasDestCoords && hasOriginText)
        {
            var minOriginIndex = FindFirstMatchingCityIndex(cities, trimmedOrigin!, startIndex: 0, endIndex: lastIndex - 1);
            if (minOriginIndex < 0
                || !CoversDestAfterIndex(coords, minOriginIndex, destLat!.Value, destLng!.Value, maxDetourKm))
            {
                return null;
            }

            var alightIndex = FindClosestAlightingIndex(
                coords,
                destLat.Value,
                destLng.Value,
                minOriginIndex,
                maxDetourKm);
            return alightIndex.HasValue ? (minOriginIndex, alightIndex.Value) : null;
        }

        if (hasOriginCoords || hasDestCoords)
        {
            var boardIndex = 0;
            if (hasOriginCoords)
            {
                boardIndex = FindClosestBoardingIndex(
                    coords,
                    originLat!.Value,
                    originLng!.Value,
                    maxDetourKm) ?? 0;
            }

            var alightIndex = lastIndex;
            if (hasDestCoords)
            {
                alightIndex = FindClosestAlightingIndex(
                    coords,
                    destLat!.Value,
                    destLng!.Value,
                    boardIndex,
                    maxDetourKm) ?? lastIndex;
            }

            if (boardIndex >= alightIndex)
            {
                alightIndex = Math.Min(lastIndex, boardIndex + 1);
                if (boardIndex >= alightIndex)
                {
                    boardIndex = Math.Max(0, alightIndex - 1);
                }
            }

            return (boardIndex, alightIndex);
        }

        // Plain-text only matching in forward order
        if (hasOriginText && hasDestText)
        {
            for (var b = 0; b < lastIndex; b++)
            {
                if (!MatchesPointText(b, trimmedOrigin)) continue;
                for (var a = b + 1; a <= lastIndex; a++)
                {
                    if (MatchesPointText(a, trimmedDest))
                    {
                        return (b, a);
                    }
                }
            }
        }
        else if (hasOriginText)
        {
            for (var b = 0; b < lastIndex; b++)
            {
                if (MatchesPointText(b, trimmedOrigin))
                {
                    return (b, lastIndex);
                }
            }
        }
        else if (hasDestText)
        {
            for (var a = 1; a <= lastIndex; a++)
            {
                if (MatchesPointText(a, trimmedDest))
                {
                    return (0, a);
                }
            }
        }

        return null;
    }

    private static (string[] Cities, (double Lat, double Lon)?[] Coords) BuildRouteArrays(
        RouteEndpointInfo start,
        IReadOnlyList<RouteStopInfo> activeOrderedStops,
        RouteEndpointInfo dest)
    {
        var pointCount = activeOrderedStops.Count + 2;
        var lastIndex = pointCount - 1;

        var cities = new string[pointCount];
        var coords = new (double Lat, double Lon)?[pointCount];
        cities[0] = start.City;
        coords[0] = HasValidCoords(start.Latitude, start.Longitude) ? (start.Latitude!.Value, start.Longitude!.Value) : null;
        for (var i = 0; i < activeOrderedStops.Count; i++)
        {
            var s = activeOrderedStops[i];
            cities[i + 1] = s.City;
            coords[i + 1] = HasValidCoords(s.Latitude, s.Longitude) ? (s.Latitude!.Value, s.Longitude!.Value) : null;
        }
        cities[lastIndex] = dest.City;
        coords[lastIndex] = HasValidCoords(dest.Latitude, dest.Longitude) ? (dest.Latitude!.Value, dest.Longitude!.Value) : null;

        return (cities, coords);
    }

    private static int FindFirstMatchingCityIndex(string[] cities, string trimmedQuery, int startIndex, int endIndex)
    {
        for (var i = startIndex; i <= endIndex; i++)
        {
            if (cities[i].Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindLastMatchingCityIndex(string[] cities, string trimmedQuery, int startIndex, int endIndex)
    {
        for (var i = endIndex; i >= startIndex; i--)
        {
            if (cities[i].Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool CoversOriginBeforeIndex(
        (double Lat, double Lon)?[] coords,
        int maxDestIndex,
        double originLat,
        double originLng,
        double maxDetourKm)
    {
        var prefixPoints = new List<(double Lat, double Lon)>(maxDestIndex + 1);
        for (var i = 0; i <= maxDestIndex; i++)
        {
            if (coords[i].HasValue)
            {
                prefixPoints.Add(coords[i]!.Value);
            }
        }

        return GeoCorridorMath.DoesPrefixCoverOriginPoint(
            prefixPoints,
            endsAtDestination: coords[maxDestIndex].HasValue,
            originLat,
            originLng,
            maxDetourKm);
    }

    private static bool CoversDestAfterIndex(
        (double Lat, double Lon)?[] coords,
        int minOriginIndex,
        double destLat,
        double destLng,
        double maxDetourKm)
    {
        var suffixPoints = new List<(double Lat, double Lon)>(coords.Length - minOriginIndex);
        for (var i = minOriginIndex; i < coords.Length; i++)
        {
            if (coords[i].HasValue)
            {
                suffixPoints.Add(coords[i]!.Value);
            }
        }

        return GeoCorridorMath.DoesSuffixCoverDestPoint(
            suffixPoints,
            startsAtOrigin: coords[minOriginIndex].HasValue,
            destLat,
            destLng,
            maxDetourKm);
    }

    private static int? FindClosestBoardingIndex(
        (double Lat, double Lon)?[] coords,
        double targetLat,
        double targetLng,
        double maxDetourKm,
        int? maxExclusiveIndex = null)
    {
        var exclusiveEnd = Math.Min(maxExclusiveIndex ?? (coords.Length - 1), coords.Length - 1);
        var bestVertexIdx = -1;
        var bestVertexDist = double.PositiveInfinity;

        for (var i = 0; i < exclusiveEnd; i++)
        {
            if (!coords[i].HasValue) continue;
            var dist = GeoCorridorMath.HaversineKm(targetLat, targetLng, coords[i]!.Value.Lat, coords[i]!.Value.Lon);
            if (dist <= maxDetourKm && dist < bestVertexDist)
            {
                bestVertexDist = dist;
                bestVertexIdx = i;
            }
        }

        if (bestVertexIdx >= 0)
        {
            return bestVertexIdx;
        }

        // Fall back to segment projection if target is between two route points.
        var bestSegStartIdx = -1;
        var bestSegDist = double.PositiveInfinity;
        var prevIdx = -1;
        for (var i = 0; i <= exclusiveEnd; i++)
        {
            if (!coords[i].HasValue) continue;
            if (prevIdx >= 0 && prevIdx < exclusiveEnd)
            {
                var (dist, _) = GeoCorridorMath.ProjectPointOntoSegment(
                    targetLat, targetLng,
                    coords[prevIdx]!.Value.Lat, coords[prevIdx]!.Value.Lon,
                    coords[i]!.Value.Lat, coords[i]!.Value.Lon);
                if (dist <= maxDetourKm && dist < bestSegDist)
                {
                    bestSegDist = dist;
                    bestSegStartIdx = prevIdx;
                }
            }
            prevIdx = i;
        }

        return bestSegStartIdx >= 0 ? bestSegStartIdx : null;
    }

    private static int? FindClosestAlightingIndex(
        (double Lat, double Lon)?[] coords,
        double targetLat,
        double targetLng,
        int minExclusiveIndex,
        double maxDetourKm)
    {
        var lastIndex = coords.Length - 1;
        var bestVertexIdx = -1;
        var bestVertexDist = double.PositiveInfinity;

        for (var i = minExclusiveIndex + 1; i <= lastIndex; i++)
        {
            if (!coords[i].HasValue) continue;
            var dist = GeoCorridorMath.HaversineKm(targetLat, targetLng, coords[i]!.Value.Lat, coords[i]!.Value.Lon);
            if (dist <= maxDetourKm && dist < bestVertexDist)
            {
                bestVertexDist = dist;
                bestVertexIdx = i;
            }
        }

        if (bestVertexIdx >= 0)
        {
            return bestVertexIdx;
        }

        var bestSegEndIdx = -1;
        var bestSegDist = double.PositiveInfinity;
        var prevIdx = -1;
        for (var i = minExclusiveIndex; i <= lastIndex; i++)
        {
            if (!coords[i].HasValue) continue;
            if (prevIdx >= 0 && i > minExclusiveIndex)
            {
                var (dist, _) = GeoCorridorMath.ProjectPointOntoSegment(
                    targetLat, targetLng,
                    coords[prevIdx]!.Value.Lat, coords[prevIdx]!.Value.Lon,
                    coords[i]!.Value.Lat, coords[i]!.Value.Lon);
                if (dist <= maxDetourKm && dist < bestSegDist)
                {
                    bestSegDist = dist;
                    bestSegEndIdx = i;
                }
            }
            prevIdx = i;
        }

        return bestSegEndIdx >= 0 ? bestSegEndIdx : null;
    }

    private static bool HasValidCoords(double? lat, double? lng) =>
        lat.HasValue && lng.HasValue && double.IsFinite(lat.Value) && double.IsFinite(lng.Value);
}