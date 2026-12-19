using Microsoft.EntityFrameworkCore;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

internal sealed class CorridorStopPoint
{
    public Guid Id { get; set; }
    public int OrderIndex { get; set; }
    public string City { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? EstimatedOffsetMinutes { get; set; }
    public decimal? PriceFromStart { get; set; }
}

internal sealed class CorridorCandidate
{
    public Guid Id { get; set; }
    public string StartCity { get; set; } = string.Empty;
    public double? StartLat { get; set; }
    public double? StartLng { get; set; }
    public string DestCity { get; set; } = string.Empty;
    public double? DestLat { get; set; }
    public double? DestLng { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }
    public DateTime StartAt { get; set; }
    public List<CorridorStopPoint>? StopPoints { get; set; }
    public IReadOnlyList<BookedSegmentInfo>? AcceptedSegments { get; set; }
}

internal sealed class PreparedAlertCriteria
{
    public Guid Id { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDateBound { get; set; }
    public bool IsToDateExclusive { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public string? OriginPattern { get; set; }
    public string? DestPattern { get; set; }
}

internal static class TransportAdQueryHelper
{
    public const int MaxCorridorCandidates = 1000;

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(ApiDateInput toDate) =>
        ApiDateInput.GetToDateBound(toDate);

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(DateTimeOffset toDate, bool isDateOnly = false) =>
        ApiDateInput.GetToDateBound(toDate, isDateOnly);

    public static IQueryable<PreparedAlertCriteria> BuildPreparedAlertsQuery(
        AppDbContext dbContext,
        Guid viewerUserId,
        Guid[] distinctAlertIds,
        bool isNpgsql)
    {
        var maxDateFloor = DateTime.SpecifyKind(DateTime.MaxValue.Date, DateTimeKind.Utc);
        var maxUtc = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);

        var query = dbContext.SavedAlerts
            .AsNoTracking()
            .Where(a => !a.IsDeleted
                        && a.UserId == viewerUserId
                        && distinctAlertIds.Contains(a.Id));

        if (isNpgsql)
        {
            return query.Select(a => new PreparedAlertCriteria
            {
                Id = a.Id,
                FromDate = a.FromDate,
                ToDateBound = a.ToDate == null
                    ? null
                    : a.IsToDateWholeDay
                        ? (a.ToDate.Value >= maxDateFloor ? maxUtc : a.ToDate.Value.AddDays(1))
                        : a.ToDate.Value,
                IsToDateExclusive = a.ToDate != null && a.IsToDateWholeDay && a.ToDate.Value < maxDateFloor,
                MaxPrice = a.MaxPrice,
                MinSeats = a.MinSeats,
                LuggageSize = a.LuggageSize,
                PetsAllowed = a.PetsAllowed,
                SmokingAllowed = a.SmokingAllowed,
                FlexiblePickup = a.FlexiblePickup,
                OriginPattern = a.OriginCity == null || a.OriginCity.Trim() == ""
                    ? null
                    : "%" + a.OriginCity.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%",
                DestPattern = a.DestinationCity == null || a.DestinationCity.Trim() == ""
                    ? null
                    : "%" + a.DestinationCity.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%"
            });
        }

        return query.Select(a => new PreparedAlertCriteria
        {
            Id = a.Id,
            FromDate = a.FromDate,
            ToDateBound = a.ToDate == null
                ? null
                : a.IsToDateWholeDay
                    ? (a.ToDate.Value >= maxDateFloor ? maxUtc : a.ToDate.Value.AddDays(1))
                    : a.ToDate.Value,
            IsToDateExclusive = a.ToDate != null && a.IsToDateWholeDay && a.ToDate.Value < maxDateFloor,
            MaxPrice = a.MaxPrice,
            MinSeats = a.MinSeats,
            LuggageSize = a.LuggageSize,
            PetsAllowed = a.PetsAllowed,
            SmokingAllowed = a.SmokingAllowed,
            FlexiblePickup = a.FlexiblePickup,
            OriginPattern = string.IsNullOrWhiteSpace(a.OriginCity) ? null : a.OriginCity.Trim(),
            DestPattern = string.IsNullOrWhiteSpace(a.DestinationCity) ? null : a.DestinationCity.Trim()
        });
    }

    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) GetSearchBoundingBox(AdFilterParams filter)
    {
        var maxDetourKm = filter.GetEffectiveMaxDetourKm();
        if (filter.HasFullCorridorSearch())
        {
            return GeoCorridorMath.GetBoundingBox(
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                filter.DestLat!.Value,
                filter.DestLng!.Value,
                maxDetourKm);
        }

        if (filter.HasOriginCorridor())
        {
            return GeoCorridorMath.GetBoundingBox(
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                maxDetourKm);
        }

        return GeoCorridorMath.GetBoundingBox(
            filter.DestLat!.Value,
            filter.DestLng!.Value,
            filter.DestLat!.Value,
            filter.DestLng!.Value,
            maxDetourKm);
    }

    public static (List<Guid> PageIds, int TotalCount) FilterAndPageCorridorCandidates(
        IEnumerable<CorridorCandidate> candidates,
        AdFilterParams filter,
        int page,
        int pageSize,
        bool isOfferCorridor)
    {
        var hasOrigin = filter.HasOriginCorridor();
        var hasDest = filter.HasDestCorridor();
        var maxDetourKm = filter.GetEffectiveMaxDetourKm();
        var effectiveMinSeats = isOfferCorridor
            ? filter.MinSeats ?? (filter.IncludeFull == true ? (int?)null : 1)
            : null;
        var departureWindows = DepartureTimeWindowHelper.ParseDistinctWindows(filter.DepartureWindows);
        var utcOffsetMinutes = filter.UtcOffsetMinutes;

        var matchedIds = new List<Guid>();
        foreach (var c in candidates)
        {
            if (departureWindows.Count > 0
                && !DepartureTimeWindowHelper.MatchesWindows(c.StartAt, departureWindows, utcOffsetMinutes))
            {
                continue;
            }

            var matchesGeo = isOfferCorridor
                ? MatchesOfferCorridor(c, filter, hasOrigin, hasDest, maxDetourKm)
                : MatchesNeedCorridor(c, filter, hasOrigin, hasDest, maxDetourKm);

            if (!matchesGeo)
            {
                continue;
            }

            if (isOfferCorridor && (effectiveMinSeats.HasValue || filter.MaxPrice.HasValue))
            {
                var (remainingForLeg, segmentPrice) = ComputeCandidateSegmentMetrics(c, filter);
                if (effectiveMinSeats.HasValue && remainingForLeg < effectiveMinSeats.Value)
                {
                    continue;
                }

                if (filter.MaxPrice.HasValue && segmentPrice > filter.MaxPrice.Value)
                {
                    continue;
                }
            }

            matchedIds.Add(c.Id);
        }

        var (_, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(page, pageSize);
        var pageIds = skip >= matchedIds.Count
            ? new List<Guid>()
            : matchedIds.Skip(skip).Take(normalizedPageSize).ToList();
        return (pageIds, matchedIds.Count);
    }

    private static bool MatchesOfferCorridor(
        CorridorCandidate c,
        AdFilterParams filter,
        bool hasOrigin,
        bool hasDest,
        double maxDetourKm)
    {
        var stopCoords = c.StopPoints?
            .Where(s => s.Latitude.HasValue && s.Longitude.HasValue)
            .Select(s => (s.Latitude!.Value, s.Longitude!.Value))
            .ToList();

        if (hasOrigin && hasDest)
        {
            return GeoCorridorMath.IsOfferInCorridor(
                c.StartLat,
                c.StartLng,
                c.DestLat,
                c.DestLng,
                stopCoords,
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                filter.DestLat!.Value,
                filter.DestLng!.Value,
                maxDetourKm);
        }

        if (hasOrigin)
        {
            if (!string.IsNullOrWhiteSpace(filter.DestinationCity))
            {
                var (start, stops, dest) = ToRouteInfo(c);
                return MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
                    start,
                    stops,
                    dest,
                    filter.OriginLat!.Value,
                    filter.OriginLng!.Value,
                    filter.DestinationCity,
                    maxDetourKm);
            }

            return GeoCorridorMath.IsOfferOriginInCorridor(
                c.StartLat,
                c.StartLng,
                c.DestLat,
                c.DestLng,
                stopCoords,
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                maxDetourKm);
        }

        if (!string.IsNullOrWhiteSpace(filter.OriginCity))
        {
            var (start, stops, dest) = ToRouteInfo(c);
            return MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
                start,
                stops,
                dest,
                filter.OriginCity,
                filter.DestLat!.Value,
                filter.DestLng!.Value,
                maxDetourKm);
        }

        return GeoCorridorMath.IsOfferDestInCorridor(
            c.StartLat,
            c.StartLng,
            c.DestLat,
            c.DestLng,
            stopCoords,
            filter.DestLat!.Value,
            filter.DestLng!.Value,
            maxDetourKm);
    }

    private static bool MatchesNeedCorridor(
        CorridorCandidate c,
        AdFilterParams filter,
        bool hasOrigin,
        bool hasDest,
        double maxDetourKm)
    {
        if (hasOrigin && hasDest)
        {
            return GeoCorridorMath.IsRideInCorridor(
                c.StartLat,
                c.StartLng,
                c.DestLat,
                c.DestLng,
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                filter.DestLat!.Value,
                filter.DestLng!.Value,
                maxDetourKm);
        }

        if (hasOrigin)
        {
            return GeoCorridorMath.IsRideOriginInCorridor(
                c.StartLat,
                c.StartLng,
                filter.OriginLat!.Value,
                filter.OriginLng!.Value,
                maxDetourKm);
        }

        return GeoCorridorMath.IsRideDestInCorridor(
            c.DestLat,
            c.DestLng,
            filter.DestLat!.Value,
            filter.DestLng!.Value,
            maxDetourKm);
    }

    private static (RouteEndpointInfo Start, List<RouteStopInfo> Stops, RouteEndpointInfo Dest) ToRouteInfo(
        CorridorCandidate c)
    {
        var stops = c.StopPoints?
            .OrderBy(s => s.OrderIndex)
            .Select(s => new RouteStopInfo(
                s.Id,
                s.OrderIndex,
                s.City,
                null,
                s.Latitude,
                s.Longitude,
                s.EstimatedOffsetMinutes,
                s.PriceFromStart))
            .ToList() ?? [];

        return (
            new RouteEndpointInfo(c.StartCity, null, c.StartLat, c.StartLng),
            stops,
            new RouteEndpointInfo(c.DestCity, null, c.DestLat, c.DestLng));
    }

    private static (int RemainingSeats, decimal SegmentPrice) ComputeCandidateSegmentMetrics(
        CorridorCandidate c,
        AdFilterParams filter)
    {
        var (start, stops, dest) = ToRouteInfo(c);

        var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
            c.AvailableSeatCount,
            stops,
            c.AcceptedSegments ?? []);

        var bounds = MultiStopRouteHelper.FindMatchedSegmentIndices(
            start,
            stops,
            dest,
            filter.OriginCity,
            filter.DestinationCity,
            filter.OriginLat,
            filter.OriginLng,
            filter.DestLat,
            filter.DestLng,
            filter.GetEffectiveMaxDetourKm());

        if (bounds.HasValue)
        {
            var remaining = MultiStopRouteHelper.GetSegmentRemainingSeats(
                legRemaining,
                bounds.Value.BoardIndex,
                bounds.Value.AlightIndex);
            var segmentPrice = stops.Count > 0
                ? MultiStopRouteHelper.ComputeSegmentPrice(
                    c.Price,
                    start,
                    stops,
                    dest,
                    bounds.Value.BoardIndex,
                    bounds.Value.AlightIndex)
                : c.Price;
            return (remaining, segmentPrice);
        }

        var fallbackRemaining = legRemaining.Length > 0 ? legRemaining.Max() : c.AvailableSeatCount;
        return (fallbackRemaining, c.Price);
    }

    public static PagedResult<TransportAdListModel> BuildOrderedCorridorPage(
        IReadOnlyCollection<TransportAdListModel> hydrated,
        IReadOnlyList<Guid> pageIds,
        int page,
        int pageSize,
        int totalCount)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var hydratedById = hydrated.ToDictionary(x => x.Id);
        var orderedPage = pageIds
            .Where(hydratedById.ContainsKey)
            .Select(id => hydratedById[id])
            .ToList();

        return new PagedResult<TransportAdListModel>
        {
            Items = orderedPage,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public static IQueryable<T> ApplyDepartureWindowFilters<T>(
        IQueryable<T> query,
        AdFilterParams filter)
        where T : class, IHasStartAt
    {
        var windows = DepartureTimeWindowHelper.ParseDistinctWindows(filter.DepartureWindows);
        if (windows.Count == 0 || windows.Count == 4)
        {
            return query;
        }

        var hasNight = windows.Contains(EDepartureTimeWindow.Night);
        var hasMorning = windows.Contains(EDepartureTimeWindow.Morning);
        var hasAfternoon = windows.Contains(EDepartureTimeWindow.Afternoon);
        var hasEvening = windows.Contains(EDepartureTimeWindow.Evening);
        var offset = filter.UtcOffsetMinutes;

        return query.Where(x =>
            (hasNight && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) < 360)
            || (hasMorning
                && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) >= 360
                && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) < 720)
            || (hasAfternoon
                && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) >= 720
                && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) < 1080)
            || (hasEvening
                && ((x.StartAt.Hour * 60 + x.StartAt.Minute + offset + DepartureTimeWindowHelper.MinutesPerDay) % DepartureTimeWindowHelper.MinutesPerDay) >= 1080));
    }

    public static IQueryable<T> ApplyPreferenceFilters<T>(
        IQueryable<T> query,
        AdFilterParams filter,
        bool matchMinimumLuggage = false)
        where T : class, IRidePreferences
    {
        if (RidePreferenceHelper.TryParseLuggageSize(filter.LuggageSize, out var luggageSize))
        {
            query = matchMinimumLuggage
                ? query.Where(x => x.LuggageSize != null && x.LuggageSize >= luggageSize)
                : query.Where(x => x.LuggageSize == luggageSize);
        }

        if (filter.PetsAllowed.HasValue)
        {
            var petsAllowed = filter.PetsAllowed.Value;
            query = query.Where(x => x.PetsAllowed == petsAllowed);
        }

        if (filter.SmokingAllowed.HasValue)
        {
            var smokingAllowed = filter.SmokingAllowed.Value;
            query = query.Where(x => x.SmokingAllowed == smokingAllowed);
        }

        if (filter.FlexiblePickup.HasValue)
        {
            var flexiblePickup = filter.FlexiblePickup.Value;
            query = query.Where(x => x.FlexiblePickup == flexiblePickup);
        }

        return query;
    }

    public static IQueryable<T> ApplyTrustFilters<T>(
        IQueryable<T> query,
        AdFilterParams filter)
        where T : class, IUserOwned
    {
        if (filter.VerifiedEmailOnly == true || filter.VerifiedOnly == true)
        {
            query = query.Where(x => x.User != null && x.User.EmailConfirmed);
        }

        if (filter.MinRating.HasValue)
        {
            var minRating = filter.MinRating.Value;
            query = query.Where(x =>
                x.User != null
                && x.User.ReviewsReceived!.Any(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow))
                && x.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating) >= minRating);
        }

        return query;
    }

    public static Task<bool> HasBilateralBlockAsync(
        AppDbContext dbContext,
        Guid userAId,
        Guid userBId,
        CancellationToken cancellationToken = default)
    {
        return dbContext.UserBlocks
            .AsNoTracking()
            .AnyAsync(
                b => !b.IsDeleted
                     && ((b.BlockerId == userAId && b.BlockedUserId == userBId)
                         || (b.BlockerId == userBId && b.BlockedUserId == userAId)),
                cancellationToken);
    }

    public static async Task PopulateOwnerAdActionCountsAsync(
        AppDbContext dbContext,
        IReadOnlyList<TransportAdListModel> items,
        Guid ownerUserId,
        bool isNeed,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0)
        {
            return;
        }

        var adIds = items.Select(i => i.Id).Distinct().ToList();

        var matchCounts = await (isNeed
            ? dbContext.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && adIds.Contains(t.TransportNeedId)
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                            && t.TransportOffer != null
                            && !t.TransportOffer.IsDeleted)
                .GroupBy(t => t.TransportNeedId)
                .Select(g => new
                {
                    AdId = g.Key,
                    PendingCount = g.Sum(t => t.Status == ETransportStatus.Submitted ? 1 : 0),
                    ActiveCount = g.Count()
                })
            : dbContext.Transports.AsNoTracking()
                .Where(t => !t.IsDeleted
                            && adIds.Contains(t.TransportOfferId)
                            && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                            && t.TransportNeed != null
                            && !t.TransportNeed.IsDeleted)
                .GroupBy(t => t.TransportOfferId)
                .Select(g => new
                {
                    AdId = g.Key,
                    PendingCount = g.Sum(t => t.Status == ETransportStatus.Submitted ? 1 : 0),
                    ActiveCount = g.Count()
                }))
            .ToListAsync(cancellationToken);

        var unreadRows = await (isNeed
            ? dbContext.ChatMessages.AsNoTracking()
                .Where(m => !m.IsDeleted
                            && m.SenderId != ownerUserId
                            && m.ReadAt == null
                            && m.Transport != null
                            && !m.Transport.IsDeleted
                            && adIds.Contains(m.Transport.TransportNeedId))
                .GroupBy(m => m.Transport!.TransportNeedId)
                .Select(g => new { AdId = g.Key, Count = g.Count() })
            : dbContext.ChatMessages.AsNoTracking()
                .Where(m => !m.IsDeleted
                            && m.SenderId != ownerUserId
                            && m.ReadAt == null
                            && m.Transport != null
                            && !m.Transport.IsDeleted
                            && adIds.Contains(m.Transport.TransportOfferId))
                .GroupBy(m => m.Transport!.TransportOfferId)
                .Select(g => new { AdId = g.Key, Count = g.Count() }))
            .ToListAsync(cancellationToken);

        var matchCountsByAdId = matchCounts.ToDictionary(r => r.AdId);
        var unreadByAdId = unreadRows.ToDictionary(r => r.AdId, r => r.Count);

        foreach (var item in items)
        {
            if (matchCountsByAdId.TryGetValue(item.Id, out var counts))
            {
                item.PendingRequestCount = counts.PendingCount;
                item.ActiveMatchCount = counts.ActiveCount;
            }
            else
            {
                item.ActiveMatchCount = 0;
            }
            item.UnreadMessageCount = unreadByAdId.GetValueOrDefault(item.Id);
        }
    }
}