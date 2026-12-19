using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportOfferRepository : BaseRepository<TransportOffer>, ITransportOfferRepository
{
    private readonly TimeProvider _timeProvider;
    private readonly IFileStorageService? _fileStorageService;

    public TransportOfferRepository(
        AppDbContext dbContext,
        TimeProvider? timeProvider = null,
        IFileStorageService? fileStorageService = null) : base(dbContext)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fileStorageService = fileStorageService;
    }

    public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        AdFilterParams? filter = null,
        CancellationToken cancellationToken = default) =>
        GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, excludeUserId: null, cancellationToken);

    public async Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        AdFilterParams? filter,
        Guid? excludeUserId,
        CancellationToken cancellationToken = default)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;

        var effectiveMinSeats = filter?.MinSeats ?? (filter?.IncludeFull == true ? (int?)null : 1);
        var hasSegmentMaxPrice = filter?.MaxPrice.HasValue == true && filter.HasSegmentSearch();

        if (filter?.HasCorridorSearch() == true)
        {
            var corridorOrdered = BuildActiveAdsOrderedQuery(
                filterUserId,
                filter,
                now,
                nowOffset,
                viewerUserId,
                excludeUserId,
                allowMultiStopLegCheck: true,
                allowMultiStopPriceCheck: hasSegmentMaxPrice);

            var (minLat, maxLat, minLon, maxLon) = TransportAdQueryHelper.GetSearchBoundingBox(filter);

            var candidates = await BuildCorridorCandidatesQuery(corridorOrdered, minLat, maxLat, minLon, maxLon)
                .ToListAsync(cancellationToken);

            if (candidates.Count > 0 && effectiveMinSeats.HasValue)
            {
                var acceptedByOfferId = await LoadAcceptedSegmentsByOfferIdAsync(
                    candidates.Select(c => c.Id).Distinct().ToList(),
                    cancellationToken);
                foreach (var candidate in candidates)
                {
                    candidate.AcceptedSegments = acceptedByOfferId.TryGetValue(candidate.Id, out var segs)
                        ? segs
                        : Array.Empty<BookedSegmentInfo>();
                }
            }

            var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
            var (pageIds, matchedTotalCount) = TransportAdQueryHelper.FilterAndPageCorridorCandidates(
                candidates, filter, normalizedPage, normalizedPageSize, isOfferCorridor: true);
            if (pageIds.Count == 0)
            {
                return PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, matchedTotalCount);
            }

            var hydrated = await ReadOnlyQueryable
                .Where(to => pageIds.Contains(to.Id))
                .Select(ToListModel(canView))
                .ToListAsync(cancellationToken);

            await PopulateListSegmentMetadataAsync(hydrated, filter, cancellationToken);
            await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
                DbContext,
                ReadOnlyQueryable,
                hydrated,
                now,
                cancellationToken);
            ResolveAdListAvatarUrls(hydrated);

            return TransportAdQueryHelper.BuildOrderedCorridorPage(hydrated, pageIds, normalizedPage, normalizedPageSize, matchedTotalCount);
        }

        var (normPage, normPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normPage, normPageSize);

        List<Guid>? rescuedIds = null;
        if (effectiveMinSeats.HasValue || hasSegmentMaxPrice)
        {
            rescuedIds = await FindRescuedMultiStopOfferIdsAsync(
                filterUserId,
                filter,
                now,
                nowOffset,
                viewerUserId,
                excludeUserId,
                effectiveMinSeats,
                cancellationToken);
        }

        var ordered = BuildActiveAdsOrderedQuery(
            filterUserId,
            filter,
            now,
            nowOffset,
            viewerUserId,
            excludeUserId,
            allowMultiStopLegCheck: false,
            rescuedMultiStopOfferIds: rescuedIds,
            allowMultiStopPriceCheck: hasSegmentMaxPrice && rescuedIds is { Count: > 0 });

        var totalCount = await ordered.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<TransportAdListModel>(normPage, normPageSize, totalCount);
        }

        var items = await ordered
            .Skip(skip)
            .Take(normPageSize)
            .Select(ToListModel(canView))
            .ToListAsync(cancellationToken);

        await PopulateListSegmentMetadataAsync(items, filter, cancellationToken);
        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = normPage,
            PageSize = normPageSize,
            TotalCount = totalCount
        };
    }

    internal sealed record RescuedMultiStopCandidate(
        Guid Id,
        int AvailableSeatCount,
        decimal Price,
        string StartCity,
        double? StartLat,
        double? StartLng,
        string DestCity,
        double? DestLat,
        double? DestLng,
        List<RouteStopInfo> Stops);

    internal static IQueryable<CorridorCandidate> BuildCorridorCandidatesQuery(
        IQueryable<TransportOffer> corridorOrdered,
        double minLat,
        double maxLat,
        double minLon,
        double maxLon) =>
        corridorOrdered
            .Where(to =>
                to.StartLocation != null
                && to.DestinationLocation != null
                && to.StartLocation.Coordinates != null
                && to.DestinationLocation.Coordinates != null
                && (to.StartLocation.Coordinates.Latitude >= minLat
                    || to.DestinationLocation.Coordinates.Latitude >= minLat
                    || to.StopLocations!.Any(s => !s.IsDeleted && s.Coordinates != null && s.Coordinates.Latitude >= minLat))
                && (to.StartLocation.Coordinates.Latitude <= maxLat
                    || to.DestinationLocation.Coordinates.Latitude <= maxLat
                    || to.StopLocations!.Any(s => !s.IsDeleted && s.Coordinates != null && s.Coordinates.Latitude <= maxLat))
                && (to.StartLocation.Coordinates.Longitude >= minLon
                    || to.DestinationLocation.Coordinates.Longitude >= minLon
                    || to.StopLocations!.Any(s => !s.IsDeleted && s.Coordinates != null && s.Coordinates.Longitude >= minLon))
                && (to.StartLocation.Coordinates.Longitude <= maxLon
                    || to.DestinationLocation.Coordinates.Longitude <= maxLon
                    || to.StopLocations!.Any(s => !s.IsDeleted && s.Coordinates != null && s.Coordinates.Longitude <= maxLon)))
            .Take(TransportAdQueryHelper.MaxCorridorCandidates)
            .Select(to => new CorridorCandidate
            {
                Id = to.Id,
                StartCity = to.StartLocation!.City,
                StartLat = to.StartLocation.Coordinates!.Latitude,
                StartLng = to.StartLocation.Coordinates.Longitude,
                DestCity = to.DestinationLocation!.City,
                DestLat = to.DestinationLocation.Coordinates!.Latitude,
                DestLng = to.DestinationLocation.Coordinates.Longitude,
                AvailableSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                StartAt = to.StartAt,
                StopPoints = to.StopLocations!
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new CorridorStopPoint
                    {
                        Id = s.Id,
                        OrderIndex = s.OrderIndex,
                        City = s.City,
                        Latitude = s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                        Longitude = s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                        EstimatedOffsetMinutes = s.EstimatedOffsetMinutes,
                        PriceFromStart = s.PriceFromStart
                    })
                    .ToList()
            });

    internal IQueryable<RescuedMultiStopCandidate> BuildRescuedMultiStopCandidatesQuery(
        Guid? filterUserId,
        AdFilterParams? filter,
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId,
        Guid? excludeUserId,
        int? minSeats)
    {
        var hasSegmentMaxPrice = filter?.MaxPrice.HasValue == true && filter.HasSegmentSearch();

        // Only multi-stop offers whose global seat sum falls below minSeats or whose full-route price
        // exceeds MaxPrice can pass per-segment evaluation while failing strict SQL filters.
        var baseFiltered = ApplyNonSeatActiveFilters(
            filterUserId,
            filter,
            now,
            nowOffset,
            viewerUserId,
            excludeUserId,
            allowMultiStopPriceCheck: hasSegmentMaxPrice);

        IQueryable<TransportOffer> borderlineQuery;
        if (minSeats.HasValue && hasSegmentMaxPrice)
        {
            var minSeatsVal = minSeats.Value;
            var maxPriceVal = filter!.MaxPrice!.Value;
            borderlineQuery = baseFiltered.Where(to =>
                to.AvailableSeatCount >= minSeatsVal
                && to.StopLocations!.Any(s => !s.IsDeleted)
                && (to.Price > maxPriceVal
                    || (to.Transports!.Any(t => !t.IsDeleted
                                                && t.Status == ETransportStatus.Accepted
                                                && t.TransportNeed != null
                                                && !t.TransportNeed.IsDeleted)
                        && to.AvailableSeatCount - to.Transports!
                            .Where(t => !t.IsDeleted
                                        && t.Status == ETransportStatus.Accepted
                                        && t.TransportNeed != null
                                        && !t.TransportNeed.IsDeleted)
                            .Sum(t => t.TransportNeed!.PersonCount) < minSeatsVal)));
        }
        else if (minSeats.HasValue)
        {
            var minSeatsVal = minSeats.Value;
            borderlineQuery = baseFiltered.Where(to =>
                to.AvailableSeatCount >= minSeatsVal
                && to.StopLocations!.Any(s => !s.IsDeleted)
                && to.Transports!.Any(t => !t.IsDeleted
                                          && t.Status == ETransportStatus.Accepted
                                          && t.TransportNeed != null
                                          && !t.TransportNeed.IsDeleted)
                && to.AvailableSeatCount - to.Transports!
                    .Where(t => !t.IsDeleted
                                && t.Status == ETransportStatus.Accepted
                                && t.TransportNeed != null
                                && !t.TransportNeed.IsDeleted)
                    .Sum(t => t.TransportNeed!.PersonCount) < minSeatsVal);
        }
        else if (hasSegmentMaxPrice)
        {
            var maxPriceVal = filter!.MaxPrice!.Value;
            borderlineQuery = baseFiltered.Where(to =>
                to.StopLocations!.Any(s => !s.IsDeleted)
                && to.Price > maxPriceVal);
        }
        else
        {
            borderlineQuery = baseFiltered.Where(_ => false);
        }

        return ApplyActiveAdsOrdering(borderlineQuery, filter)
            .Take(TransportAdQueryHelper.MaxCorridorCandidates)
            .Select(to => new RescuedMultiStopCandidate(
                to.Id,
                to.AvailableSeatCount,
                to.Price,
                to.StartLocation != null ? to.StartLocation.City : string.Empty,
                to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Latitude : null,
                to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Longitude : null,
                to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Latitude : null,
                to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Longitude : null,
                to.StopLocations!
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new RouteStopInfo(
                        s.Id,
                        s.OrderIndex,
                        s.City,
                        null,
                        s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                        s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                        s.EstimatedOffsetMinutes,
                        s.PriceFromStart))
                    .ToList()));
    }

    private async Task<List<Guid>?> FindRescuedMultiStopOfferIdsAsync(
        Guid? filterUserId,
        AdFilterParams? filter,
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId,
        Guid? excludeUserId,
        int? minSeats,
        CancellationToken cancellationToken)
    {
        var hasSegmentMaxPrice = filter?.MaxPrice.HasValue == true && filter.HasSegmentSearch();
        if (!minSeats.HasValue && !hasSegmentMaxPrice)
        {
            return null;
        }

        var candidates = await BuildRescuedMultiStopCandidatesQuery(
                filterUserId,
                filter,
                now,
                nowOffset,
                viewerUserId,
                excludeUserId,
                minSeats)
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            return null;
        }

        var acceptedByOfferId = minSeats.HasValue
            ? await LoadAcceptedSegmentsByOfferIdAsync(
                candidates.Select(c => c.Id).Distinct().ToList(),
                cancellationToken)
            : new Dictionary<Guid, IReadOnlyList<BookedSegmentInfo>>();

        var rescued = new List<Guid>(candidates.Count);
        foreach (var c in candidates)
        {
            var start = new RouteEndpointInfo(c.StartCity, null, c.StartLat, c.StartLng);
            var dest = new RouteEndpointInfo(c.DestCity, null, c.DestLat, c.DestLng);
            var bounds = filter == null
                ? null
                : MultiStopRouteHelper.FindMatchedSegmentIndices(
                    start,
                    c.Stops,
                    dest,
                    filter.OriginCity,
                    filter.DestinationCity,
                    filter.OriginLat,
                    filter.OriginLng,
                    filter.DestLat,
                    filter.DestLng,
                    filter.GetEffectiveMaxDetourKm());

            if (minSeats.HasValue)
            {
                var acceptedSegments = acceptedByOfferId.TryGetValue(c.Id, out var segs)
                    ? segs
                    : Array.Empty<BookedSegmentInfo>();
                var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    c.AvailableSeatCount,
                    c.Stops,
                    acceptedSegments);
                var availableForQuery = bounds.HasValue
                    ? MultiStopRouteHelper.GetSegmentRemainingSeats(legRemaining, bounds.Value.BoardIndex, bounds.Value.AlightIndex)
                    : (legRemaining.Length > 0 ? legRemaining.Max() : c.AvailableSeatCount);

                if (availableForQuery < minSeats.Value)
                {
                    continue;
                }
            }

            if (hasSegmentMaxPrice)
            {
                var segmentPrice = bounds.HasValue && c.Stops.Count > 0
                    ? MultiStopRouteHelper.ComputeSegmentPrice(
                        c.Price,
                        start,
                        c.Stops,
                        dest,
                        bounds.Value.BoardIndex,
                        bounds.Value.AlightIndex)
                    : c.Price;

                if (segmentPrice > filter!.MaxPrice!.Value)
                {
                    continue;
                }
            }

            rescued.Add(c.Id);
        }

        return rescued.Count > 0 ? rescued : null;
    }

    public async Task<int> CountActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        AdFilterParams? filter = null,
        Guid? excludeUserId = null,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var effectiveMinSeats = filter?.MinSeats ?? (filter?.IncludeFull == true ? (int?)null : 1);
        var hasSegmentMaxPrice = filter?.MaxPrice.HasValue == true && filter.HasSegmentSearch();

        List<Guid>? rescuedIds = null;
        if (filter?.HasCorridorSearch() != true && (effectiveMinSeats.HasValue || hasSegmentMaxPrice))
        {
            rescuedIds = await FindRescuedMultiStopOfferIdsAsync(
                filterUserId,
                filter,
                now,
                nowOffset,
                viewerUserId,
                excludeUserId,
                effectiveMinSeats,
                cancellationToken);
        }

        return await BuildActiveAdsOrderedQuery(
                filterUserId,
                filter,
                now,
                nowOffset,
                viewerUserId,
                excludeUserId,
                allowMultiStopLegCheck: false,
                rescuedMultiStopOfferIds: rescuedIds,
                allowMultiStopPriceCheck: hasSegmentMaxPrice && rescuedIds is { Count: > 0 })
            .CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(
        Guid viewerUserId,
        IReadOnlyCollection<Guid> alertIds,
        CancellationToken cancellationToken = default)
    {
        if (viewerUserId == Guid.Empty || alertIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var distinctAlertIds = alertIds.Distinct().ToArray();
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var isNpgsql = DbContext.Database.IsNpgsql();

        var activeOffers = BuildBaseActiveAdsQuery(now, nowOffset, viewerUserId, excludeUserId: viewerUserId);
        var preparedAlerts = TransportAdQueryHelper.BuildPreparedAlertsQuery(
            DbContext,
            viewerUserId,
            distinctAlertIds,
            isNpgsql);

        var pairs =
            from a in preparedAlerts
            from to in activeOffers
            where to.AvailableSeatCount - to.Transports!
                      .Where(t => !t.IsDeleted
                                  && t.Status == ETransportStatus.Accepted
                                  && t.TransportNeed != null
                                  && !t.TransportNeed.IsDeleted)
                      .Sum(t => t.TransportNeed!.PersonCount) >= (a.MinSeats ?? 1)
                  && (a.FromDate == null || to.StartAt >= a.FromDate.Value)
                  && (a.ToDateBound == null
                      || (a.IsToDateExclusive
                          ? to.StartAt < a.ToDateBound.Value
                          : to.StartAt <= a.ToDateBound.Value))
                  && (a.MaxPrice == null || to.Price <= a.MaxPrice.Value)
                  && (a.LuggageSize == null || (to.LuggageSize != null && to.LuggageSize >= a.LuggageSize.Value))
                  && (a.PetsAllowed == null || (to.PetsAllowed != null && to.PetsAllowed == a.PetsAllowed.Value))
                  && (a.SmokingAllowed == null || (to.SmokingAllowed != null && to.SmokingAllowed == a.SmokingAllowed.Value))
                  && (a.FlexiblePickup == null || (to.FlexiblePickup != null && to.FlexiblePickup == a.FlexiblePickup.Value))
            select new { Alert = a, Offer = to };

        pairs = isNpgsql
            ? pairs.Where(x =>
                (x.Alert.OriginPattern == null && x.Alert.DestPattern == null)
                || (x.Alert.OriginPattern != null
                    && x.Alert.DestPattern == null
                    && ((x.Offer.StartLocation != null && EF.Functions.ILike(x.Offer.StartLocation.City, x.Alert.OriginPattern, @"\"))
                        || x.Offer.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, x.Alert.OriginPattern, @"\"))))
                || (x.Alert.OriginPattern == null
                    && x.Alert.DestPattern != null
                    && ((x.Offer.DestinationLocation != null && EF.Functions.ILike(x.Offer.DestinationLocation.City, x.Alert.DestPattern, @"\"))
                        || x.Offer.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, x.Alert.DestPattern, @"\"))))
                || (x.Alert.OriginPattern != null
                    && x.Alert.DestPattern != null
                    && ((x.Offer.StartLocation != null
                            && EF.Functions.ILike(x.Offer.StartLocation.City, x.Alert.OriginPattern, @"\")
                            && ((x.Offer.DestinationLocation != null && EF.Functions.ILike(x.Offer.DestinationLocation.City, x.Alert.DestPattern, @"\"))
                                || x.Offer.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, x.Alert.DestPattern, @"\"))))
                        || x.Offer.StopLocations!.Any(so =>
                            !so.IsDeleted
                            && EF.Functions.ILike(so.City, x.Alert.OriginPattern, @"\")
                            && ((x.Offer.DestinationLocation != null && EF.Functions.ILike(x.Offer.DestinationLocation.City, x.Alert.DestPattern, @"\"))
                                || x.Offer.StopLocations!.Any(sd => !sd.IsDeleted && sd.OrderIndex > so.OrderIndex && EF.Functions.ILike(sd.City, x.Alert.DestPattern, @"\")))))))
            : pairs.Where(x =>
                (x.Alert.OriginPattern == null && x.Alert.DestPattern == null)
                || (x.Alert.OriginPattern != null
                    && x.Alert.DestPattern == null
                    && ((x.Offer.StartLocation != null && x.Offer.StartLocation.City.Contains(x.Alert.OriginPattern, StringComparison.OrdinalIgnoreCase))
                        || x.Offer.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(x.Alert.OriginPattern, StringComparison.OrdinalIgnoreCase))))
                || (x.Alert.OriginPattern == null
                    && x.Alert.DestPattern != null
                    && ((x.Offer.DestinationLocation != null && x.Offer.DestinationLocation.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))
                        || x.Offer.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))))
                || (x.Alert.OriginPattern != null
                    && x.Alert.DestPattern != null
                    && ((x.Offer.StartLocation != null
                            && x.Offer.StartLocation.City.Contains(x.Alert.OriginPattern, StringComparison.OrdinalIgnoreCase)
                            && ((x.Offer.DestinationLocation != null && x.Offer.DestinationLocation.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))
                                || x.Offer.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))))
                        || x.Offer.StopLocations!.Any(so =>
                            !so.IsDeleted
                            && so.City.Contains(x.Alert.OriginPattern, StringComparison.OrdinalIgnoreCase)
                            && ((x.Offer.DestinationLocation != null && x.Offer.DestinationLocation.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))
                                || x.Offer.StopLocations!.Any(sd => !sd.IsDeleted && sd.OrderIndex > so.OrderIndex && sd.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase)))))));

        return await pairs
            .GroupBy(x => x.Alert.Id)
            .Select(g => new { AlertId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AlertId, x => x.Count, cancellationToken);
    }

    internal IQueryable<TransportOffer> BuildActiveAdsOrderedQuery(
        Guid? filterUserId,
        AdFilterParams? filter,
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId = null,
        Guid? excludeUserId = null,
        bool allowMultiStopLegCheck = false,
        IReadOnlyCollection<Guid>? rescuedMultiStopOfferIds = null,
        bool allowMultiStopPriceCheck = false)
    {
        var hasSegmentMaxPrice = allowMultiStopPriceCheck
                                 && filter?.MaxPrice.HasValue == true
                                 && filter.HasSegmentSearch();

        var query = ApplyNonSeatActiveFilters(
            filterUserId,
            filter,
            now,
            nowOffset,
            viewerUserId,
            excludeUserId,
            allowMultiStopPriceCheck: hasSegmentMaxPrice);

        var effectiveMinSeats = filter?.MinSeats ?? (filter?.IncludeFull == true ? (int?)null : 1);
        if (effectiveMinSeats.HasValue)
        {
            var minSeats = effectiveMinSeats.Value;
            if (allowMultiStopLegCheck)
            {
                query = query.Where(to =>
                    to.AvailableSeatCount >= minSeats
                    && (to.StopLocations!.Any(s => !s.IsDeleted)
                        || to.AvailableSeatCount - to.Transports!
                            .Where(t => !t.IsDeleted
                                        && t.Status == ETransportStatus.Accepted
                                        && t.TransportNeed != null
                                        && !t.TransportNeed.IsDeleted)
                            .Sum(t => t.TransportNeed!.PersonCount) >= minSeats));
            }
            else if (rescuedMultiStopOfferIds is { Count: > 0 })
            {
                if (hasSegmentMaxPrice)
                {
                    var maxPrice = filter!.MaxPrice!.Value;
                    query = query.Where(to =>
                        rescuedMultiStopOfferIds.Contains(to.Id)
                        || (to.Price <= maxPrice
                            && to.AvailableSeatCount - to.Transports!
                                .Where(t => !t.IsDeleted
                                            && t.Status == ETransportStatus.Accepted
                                            && t.TransportNeed != null
                                            && !t.TransportNeed.IsDeleted)
                                .Sum(t => t.TransportNeed!.PersonCount) >= minSeats));
                }
                else
                {
                    query = query.Where(to =>
                        rescuedMultiStopOfferIds.Contains(to.Id)
                        || to.AvailableSeatCount - to.Transports!
                            .Where(t => !t.IsDeleted
                                        && t.Status == ETransportStatus.Accepted
                                        && t.TransportNeed != null
                                        && !t.TransportNeed.IsDeleted)
                            .Sum(t => t.TransportNeed!.PersonCount) >= minSeats);
                }
            }
            else
            {
                query = query.Where(to =>
                    to.AvailableSeatCount - to.Transports!
                        .Where(t => !t.IsDeleted
                                    && t.Status == ETransportStatus.Accepted
                                    && t.TransportNeed != null
                                    && !t.TransportNeed.IsDeleted)
                        .Sum(t => t.TransportNeed!.PersonCount) >= minSeats);
            }
        }
        else if (!allowMultiStopLegCheck && hasSegmentMaxPrice && rescuedMultiStopOfferIds is { Count: > 0 })
        {
            var maxPrice = filter!.MaxPrice!.Value;
            query = query.Where(to =>
                rescuedMultiStopOfferIds.Contains(to.Id)
                || to.Price <= maxPrice);
        }

        return ApplyActiveAdsOrdering(query, filter);
    }

    private IQueryable<TransportOffer> BuildBaseActiveAdsQuery(
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId,
        Guid? excludeUserId)
    {
        var query = ReadOnlyQueryable
            .Where(to => to.StartAt > now
                         && to.IsAd
                         && to.User != null
                         && !to.User.IsDeleted
                         && (!to.User.LockoutEnabled || to.User.LockoutEnd == null || to.User.LockoutEnd <= nowOffset));

        if (viewerUserId.HasValue && viewerUserId.Value != Guid.Empty)
        {
            var viewerId = viewerUserId.Value;
            query = query.Where(to => !DbContext.UserBlocks.Any(b =>
                !b.IsDeleted
                && ((b.BlockerId == viewerId && b.BlockedUserId == to.UserId)
                    || (b.BlockerId == to.UserId && b.BlockedUserId == viewerId))));
        }

        if (excludeUserId.HasValue && excludeUserId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId != excludeUserId.Value);
        }

        return query;
    }

    private IQueryable<TransportOffer> ApplyNonSeatActiveFilters(
        Guid? filterUserId,
        AdFilterParams? filter,
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId,
        Guid? excludeUserId,
        bool allowMultiStopPriceCheck = false)
    {
        var query = BuildBaseActiveAdsQuery(now, nowOffset, viewerUserId, excludeUserId);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId == filterUserId.Value);
        }

        if (filter != null)
        {
            var isNpgsql = DbContext.Database.IsNpgsql();
            // Skip strict city ILike filters when corridor coordinates cover that endpoint
            // so along-the-way rides (e.g. Tallinn -> Tartu when searching Tallinn -> Paide) are preserved.
            var hasOriginCity = !filter.HasOriginCorridor() && !string.IsNullOrWhiteSpace(filter.OriginCity);
            var hasDestCity = !filter.HasDestCorridor() && !string.IsNullOrWhiteSpace(filter.DestinationCity);

            if (hasOriginCity && hasDestCity)
            {
                var origin = filter.OriginCity!.Trim();
                var dest = filter.DestinationCity!.Trim();
                if (isNpgsql)
                {
                    var originPattern = $"%{LikePatternHelper.Escape(origin)}%";
                    var destPattern = $"%{LikePatternHelper.Escape(dest)}%";
                    query = query.Where(to =>
                        (
                            to.StartLocation != null
                            && EF.Functions.ILike(to.StartLocation.City, originPattern)
                            && (
                                (to.DestinationLocation != null && EF.Functions.ILike(to.DestinationLocation.City, destPattern))
                                || to.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, destPattern))
                            )
                        )
                        || to.StopLocations!.Any(so =>
                            !so.IsDeleted
                            && EF.Functions.ILike(so.City, originPattern)
                            && (
                                (to.DestinationLocation != null && EF.Functions.ILike(to.DestinationLocation.City, destPattern))
                                || to.StopLocations!.Any(sd => !sd.IsDeleted && sd.OrderIndex > so.OrderIndex && EF.Functions.ILike(sd.City, destPattern))
                            )));
                }
                else
                {
                    query = query.Where(to =>
                        (
                            to.StartLocation != null
                            && to.StartLocation.City.Contains(origin, StringComparison.OrdinalIgnoreCase)
                            && (
                                (to.DestinationLocation != null && to.DestinationLocation.City.Contains(dest, StringComparison.OrdinalIgnoreCase))
                                || to.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(dest, StringComparison.OrdinalIgnoreCase))
                            )
                        )
                        || to.StopLocations!.Any(so =>
                            !so.IsDeleted
                            && so.City.Contains(origin, StringComparison.OrdinalIgnoreCase)
                            && (
                                (to.DestinationLocation != null && to.DestinationLocation.City.Contains(dest, StringComparison.OrdinalIgnoreCase))
                                || to.StopLocations!.Any(sd => !sd.IsDeleted && sd.OrderIndex > so.OrderIndex && sd.City.Contains(dest, StringComparison.OrdinalIgnoreCase))
                            )));
                }
            }
            else if (hasOriginCity)
            {
                var origin = filter.OriginCity!.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{LikePatternHelper.Escape(origin)}%";
                    query = query.Where(to =>
                        (to.StartLocation != null && EF.Functions.ILike(to.StartLocation.City, pattern))
                        || to.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, pattern)));
                }
                else
                {
                    query = query.Where(to =>
                        (to.StartLocation != null && to.StartLocation.City.Contains(origin, StringComparison.OrdinalIgnoreCase))
                        || to.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(origin, StringComparison.OrdinalIgnoreCase)));
                }
            }
            else if (hasDestCity)
            {
                var dest = filter.DestinationCity!.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{LikePatternHelper.Escape(dest)}%";
                    query = query.Where(to =>
                        (to.DestinationLocation != null && EF.Functions.ILike(to.DestinationLocation.City, pattern))
                        || to.StopLocations!.Any(s => !s.IsDeleted && EF.Functions.ILike(s.City, pattern)));
                }
                else
                {
                    query = query.Where(to =>
                        (to.DestinationLocation != null && to.DestinationLocation.City.Contains(dest, StringComparison.OrdinalIgnoreCase))
                        || to.StopLocations!.Any(s => !s.IsDeleted && s.City.Contains(dest, StringComparison.OrdinalIgnoreCase)));
                }
            }

            if (filter.FromDate.HasValue)
            {
                var fromUtc = AdFilterParams.ToUtc(filter.FromDate.Value);
                query = query.Where(to => to.StartAt >= fromUtc);
            }

            if (filter.ToDate.HasValue)
            {
                var (endBound, isExclusive) = TransportAdQueryHelper.GetToDateBound(filter.ToDate.Value);
                query = isExclusive
                    ? query.Where(to => to.StartAt < endBound)
                    : query.Where(to => to.StartAt <= endBound);
            }

            if (filter.MaxPrice.HasValue)
            {
                var maxPrice = filter.MaxPrice.Value;
                if (allowMultiStopPriceCheck)
                {
                    query = query.Where(to =>
                        to.Price <= maxPrice
                        || to.StopLocations!.Any(s => !s.IsDeleted));
                }
                else
                {
                    query = query.Where(to => to.Price <= maxPrice);
                }
            }

            query = TransportAdQueryHelper.ApplyDepartureWindowFilters(query, filter);
            query = TransportAdQueryHelper.ApplyPreferenceFilters(query, filter, matchMinimumLuggage: true);
            query = TransportAdQueryHelper.ApplyTrustFilters(query, filter);

            if (PaymentMethodHelper.TryParsePaymentMethod(filter.PaymentMethod, out var paymentMethod))
            {
                query = paymentMethod switch
                {
                    EPaymentMethod.Cash => query.Where(to => to.AcceptsCash),
                    EPaymentMethod.BankTransfer => query.Where(to => to.AcceptsBankTransfer),
                    _ => query
                };
            }

            if (filter.InstantBookOnly == true)
            {
                query = query.Where(to => to.InstantBookEnabled);
            }
        }

        return query;
    }

    private static IQueryable<TransportOffer> ApplyActiveAdsOrdering(
        IQueryable<TransportOffer> query,
        AdFilterParams? filter)
    {
        return (filter?.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "startatasc" => query.OrderBy(to => to.StartAt).ThenByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id),
            "priceasc" => query.OrderBy(to => to.Price).ThenByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id),
            "pricedesc" => query.OrderByDescending(to => to.Price).ThenByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id),
            _ => query.OrderByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id)
        };
    }

    public async Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(
        Guid userId,
        int page,
        int pageSize,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var ordered = BuildUserAdsOrderedQuery(userId, status, now);

        var totalCount = await ordered.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await ordered
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(ToListModel(canView: true))
            .ToListAsync(cancellationToken);

        await PopulateListSegmentMetadataAsync(items, filter: null, cancellationToken);

        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);

        await TransportAdQueryHelper.PopulateOwnerAdActionCountsAsync(
            DbContext,
            items,
            userId,
            isNeed: false,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    internal IQueryable<TransportOffer> BuildUserAdsOrderedQuery(Guid userId, string? status, DateTime now)
    {
        var baseQuery = ReadOnlyQueryable
            .Where(to => to.IsAd && to.UserId == userId);

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        IQueryable<TransportOffer> filtered = normalizedStatus switch
        {
            "past" => baseQuery.Where(to => to.StartAt <= now),
            "all" => baseQuery,
            _ => baseQuery.Where(to => to.StartAt > now)
        };

        return normalizedStatus is "past" or "all"
            ? filtered.OrderByDescending(to => to.StartAt).ThenByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id)
            : filtered.OrderByDescending(to => to.CreatedAt).ThenByDescending(to => to.Id);
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(
        int count,
        Guid? viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var items = await BuildLatestActiveAdsQuery(count, viewerUserId, now, nowOffset)
            .ToListAsync(cancellationToken);

        await PopulateListSegmentMetadataAsync(items, filter: null, cancellationToken);

        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return items;
    }

    internal IQueryable<TransportAdListModel> BuildLatestActiveAdsQuery(
        int count,
        Guid? viewerUserId,
        DateTime now,
        DateTimeOffset nowOffset)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;

        var query = ReadOnlyQueryable
            .Where(to => to.StartAt > now
                         && to.IsAd
                         && to.User != null
                         && !to.User.IsDeleted
                         && (!to.User.LockoutEnabled || to.User.LockoutEnd == null || to.User.LockoutEnd <= nowOffset));

        if (canView)
        {
            var viewerId = viewerUserId!.Value;
            query = query.Where(to => !DbContext.UserBlocks.Any(b =>
                !b.IsDeleted
                && ((b.BlockerId == viewerId && b.BlockedUserId == to.UserId)
                    || (b.BlockerId == to.UserId && b.BlockedUserId == viewerId))));
        }

        return query
            .OrderByDescending(to => to.CreatedAt)
            .ThenByDescending(to => to.Id)
            .Take(count)
            .Select(ToListModel(canView));
    }

    internal static Expression<Func<TransportOffer, TransportAdListModel>> ToListModel(bool canView) =>
        to => new TransportAdListModel
        {
            Id = to.Id,
            StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
            DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
            StartLatitude = to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Latitude : null,
            StartLongitude = to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Longitude : null,
            DestinationLatitude = to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Latitude : null,
            DestinationLongitude = to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Longitude : null,
            StopLocations = to.StopLocations!
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .Select(s => new StopLocationModel
                {
                    Id = s.Id,
                    OrderIndex = s.OrderIndex,
                    City = s.City,
                    Address = null,
                    Latitude = s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                    Longitude = s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                    EstimatedOffsetMinutes = s.EstimatedOffsetMinutes,
                    PriceFromStart = s.PriceFromStart
                })
                .ToList(),
            PersonSeatCount = to.AvailableSeatCount,
            RemainingSeatCount = Math.Max(
                0,
                to.AvailableSeatCount - to.Transports!
                    .Where(t => !t.IsDeleted
                                && t.Status == ETransportStatus.Accepted
                                && t.TransportNeed != null
                                && !t.TransportNeed.IsDeleted)
                    .Sum(t => t.TransportNeed!.PersonCount)),
            Price = to.Price,
            AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(to.AcceptsCash, to.AcceptsBankTransfer),
            IsTransportNeed = false,
            StartAt = to.StartAt,
            CreatedAt = to.CreatedAt,
            ScheduleId = to.ScheduleId,
            ScheduleName = to.Schedule != null && !to.Schedule.IsDeleted ? to.Schedule.Name : null,
            UserCanView = canView,
            PosterFirstName = to.User != null ? to.User.FirstName : null,
            PosterAvatarUrl = to.User != null ? to.User.AvatarUrl : null,
            PosterEmailConfirmed = to.User != null && to.User.EmailConfirmed,
            PosterReviewCount = to.User != null
                ? to.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow))
                : 0,
            PosterAverageRating = to.User != null
                ? to.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                : null,
            VehicleMake = to.Vehicle != null ? to.Vehicle.Make : null,
            VehicleModel = to.Vehicle != null ? to.Vehicle.Model : null,
            VehicleColor = to.Vehicle != null ? to.Vehicle.Color : null,
            LuggageSize = to.LuggageSize == null
                ? null
                : to.LuggageSize == ELuggageSize.None
                    ? nameof(ELuggageSize.None)
                    : to.LuggageSize == ELuggageSize.Small
                        ? nameof(ELuggageSize.Small)
                        : to.LuggageSize == ELuggageSize.Medium
                            ? nameof(ELuggageSize.Medium)
                            : nameof(ELuggageSize.Large),
            PetsAllowed = to.PetsAllowed,
            SmokingAllowed = to.SmokingAllowed,
            FlexiblePickup = to.FlexiblePickup,
            InstantBookEnabled = to.InstantBookEnabled,
            InstantBookVerifiedOnly = to.InstantBookVerifiedOnly,
            InstantBookMinRating = to.InstantBookMinRating
        };

    public async Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;
        var nowOffset = _timeProvider.GetUtcNow();

        var access = await ReadOnlyQueryable
            .Where(to => to.Id == id
                         && (to.IsAd || (hasViewer && to.UserId == viewerId))
                         && to.User != null
                         && !to.User.IsDeleted
                         && (!to.User.LockoutEnabled || to.User.LockoutEnd == null || to.User.LockoutEnd <= nowOffset))
            .Select(to => new
            {
                to.UserId,
                IsOwner = hasViewer && to.UserId == viewerId,
                ContactUnlocked = hasViewer && (
                    (to.IsAd && to.UserId == viewerId)
                    || to.Transports!.Any(t =>
                        !t.IsDeleted
                        && (t.UserId == viewerId
                            || (t.TransportNeed != null
                                && !t.TransportNeed.IsDeleted
                                && t.TransportNeed.UserId == viewerId))
                        && (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (access == null)
        {
            return null;
        }

        if (hasViewer
            && !access.IsOwner
            && !access.ContactUnlocked
            && await TransportAdQueryHelper.HasBilateralBlockAsync(DbContext, viewerId, access.UserId, cancellationToken))
        {
            return null;
        }

        var isOwner = access.IsOwner;
        var contactUnlocked = access.ContactUnlocked;
        var vehicleNumberUnlocked = contactUnlocked || isOwner;

        var dto = await ReadOnlyQueryable
            .Where(to => to.Id == id
                         && (to.IsAd || (hasViewer && to.UserId == viewerId))
                         && to.User != null
                         && !to.User.IsDeleted
                         && (!to.User.LockoutEnabled || to.User.LockoutEnd == null || to.User.LockoutEnd <= nowOffset))
            .Select(to => new TransportOfferModel
            {
                Id = to.Id,
                UserId = to.UserId,
                ScheduleId = to.ScheduleId,
                StartLocationId = to.StartLocationId,
                DestinationLocationId = to.DestinationLocationId,
                VehicleId = to.VehicleId,
                CreatedAt = to.CreatedAt,
                IsOwner = isOwner,
                ContactUnlocked = contactUnlocked,
                Poster = to.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = to.User.FirstName,
                        LastName = hasViewer ? to.User.LastName : null,
                        AvatarUrl = to.User.AvatarUrl,
                        Bio = to.User.Bio,
                        Chattiness = TravelerProfileRules.FormatChattiness(to.User.Chattiness),
                        MusicPreference = TravelerProfileRules.FormatMusicPreference(to.User.MusicPreference),
                        SpokenLanguages = TravelerProfileRules.ParseSpokenLanguages(to.User.SpokenLanguages),
                        Email = contactUnlocked ? to.User.Email : null,
                        PhoneNumber = contactUnlocked ? to.User.PhoneNumber : null,
                        ContactUnlocked = contactUnlocked,
                        EmailConfirmed = to.User.EmailConfirmed,
                        ReviewCount = to.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)),
                        AverageRating = to.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                    },
                AvailableSeatCount = to.AvailableSeatCount,
                RemainingSeatCount = Math.Max(
                    0,
                    to.AvailableSeatCount - to.Transports!
                        .Where(t => !t.IsDeleted
                                    && t.Status == ETransportStatus.Accepted
                                    && t.TransportNeed != null
                                    && !t.TransportNeed.IsDeleted)
                        .Sum(t => t.TransportNeed!.PersonCount)),
                ActiveMatchCount = hasViewer && to.UserId == viewerId
                    ? to.Transports!.Count(t => !t.IsDeleted
                                               && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                                               && t.TransportNeed != null
                                               && !t.TransportNeed.IsDeleted)
                    : 0,
                Price = to.Price,
                AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(to.AcceptsCash, to.AcceptsBankTransfer),
                PaymentInstructions = vehicleNumberUnlocked ? to.PaymentInstructions : null,
                IsAd = to.IsAd,
                Description = to.Description,
                StartAt = to.StartAt,
                LuggageSize = to.LuggageSize == null
                    ? null
                    : to.LuggageSize == ELuggageSize.None
                        ? nameof(ELuggageSize.None)
                        : to.LuggageSize == ELuggageSize.Small
                            ? nameof(ELuggageSize.Small)
                            : to.LuggageSize == ELuggageSize.Medium
                                ? nameof(ELuggageSize.Medium)
                                : nameof(ELuggageSize.Large),
                PetsAllowed = to.PetsAllowed,
                SmokingAllowed = to.SmokingAllowed,
                FlexiblePickup = to.FlexiblePickup,
                InstantBookEnabled = to.InstantBookEnabled,
                InstantBookVerifiedOnly = to.InstantBookVerifiedOnly,
                InstantBookExcludeRecentNoShows = to.InstantBookExcludeRecentNoShows,
                InstantBookMinRating = to.InstantBookMinRating,
                StartLocation = to.StartLocation == null
                    ? null!
                    : new MaskedLocationModel
                    {
                        Id = to.StartLocation.Id,
                        Country = to.StartLocation.Country,
                        Province = to.StartLocation.Province,
                        City = to.StartLocation.City,
                        Address = contactUnlocked ? to.StartLocation.Address : null,
                        Description = to.StartLocation.Description,
                        Latitude = to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Latitude : null,
                        Longitude = to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Longitude : null
                    },
                DestinationLocation = to.DestinationLocation == null
                    ? null!
                    : new MaskedLocationModel
                    {
                        Id = to.DestinationLocation.Id,
                        Country = to.DestinationLocation.Country,
                        Province = to.DestinationLocation.Province,
                        City = to.DestinationLocation.City,
                        Address = contactUnlocked ? to.DestinationLocation.Address : null,
                        Description = to.DestinationLocation.Description,
                        Latitude = to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Latitude : null,
                        Longitude = to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Longitude : null
                    },
                StopLocations = to.StopLocations!
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new StopLocationModel
                    {
                        Id = s.Id,
                        OrderIndex = s.OrderIndex,
                        City = s.City,
                        Address = contactUnlocked ? s.Address : null,
                        Latitude = s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                        Longitude = s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                        EstimatedOffsetMinutes = s.EstimatedOffsetMinutes,
                        PriceFromStart = s.PriceFromStart
                    })
                    .ToList(),
                Vehicle = to.Vehicle == null
                    ? null!
                    : new MaskedVehicleModel
                    {
                        Id = to.Vehicle.Id,
                        Make = to.Vehicle.Make,
                        Model = to.Vehicle.Model,
                        Color = to.Vehicle.Color,
                        DefaultSeatCount = to.Vehicle.DefaultSeatCount,
                        Number = vehicleNumberUnlocked ? to.Vehicle.Number : null
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (dto != null)
        {
            var confirmedRows = await ReadOnlyQueryableFor<Transport>()
                .Where(t => t.TransportOfferId == id
                            && (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                            && t.TransportNeed != null
                            && !t.TransportNeed.IsDeleted)
                .OrderBy(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .Select(t => new
                {
                    t.Status,
                    t.PickupStopId,
                    t.DropoffStopId,
                    PickupStopCity = t.PickupStop != null && !t.PickupStop.IsDeleted ? t.PickupStop.City : null,
                    DropoffStopCity = t.DropoffStop != null && !t.DropoffStop.IsDeleted ? t.DropoffStop.City : null,
                    PassengerUserId = t.TransportNeed!.UserId,
                    HasActiveUser = t.TransportNeed.User != null && !t.TransportNeed.User.IsDeleted,
                    FirstName = t.TransportNeed.User != null ? t.TransportNeed.User.FirstName : string.Empty,
                    AvatarUrl = t.TransportNeed.User != null ? t.TransportNeed.User.AvatarUrl : null,
                    EmailConfirmed = t.TransportNeed.User != null && t.TransportNeed.User.EmailConfirmed,
                    PersonCount = t.TransportNeed.PersonCount
                })
                .ToListAsync(cancellationToken);

            var acceptedSegments = confirmedRows
                .Where(r => r.Status == ETransportStatus.Accepted)
                .Select(r => new BookedSegmentInfo(r.PickupStopId, r.DropoffStopId, r.PersonCount))
                .ToList();

            var stopInfos = (dto.StopLocations ?? [])
                .OrderBy(s => s.OrderIndex)
                .Select(s => new RouteStopInfo(
                    s.Id ?? Guid.Empty,
                    s.OrderIndex,
                    s.City,
                    s.Address,
                    s.Latitude,
                    s.Longitude,
                    s.EstimatedOffsetMinutes,
                    s.PriceFromStart))
                .ToList();

            var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
                dto.AvailableSeatCount,
                stopInfos,
                acceptedSegments);
            dto.LegRemainingSeatCounts = legRemaining.ToList();
            dto.RemainingSeatCount = legRemaining.Length > 0 ? legRemaining.Min() : dto.AvailableSeatCount;

            if (isOwner)
            {
                var activeStopPairs = await ReadOnlyQueryableFor<Transport>()
                    .Where(t => t.TransportOfferId == id
                                && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                                && t.TransportNeed != null
                                && !t.TransportNeed.IsDeleted
                                && (t.PickupStopId != null || t.DropoffStopId != null))
                    .Select(t => new { t.PickupStopId, t.DropoffStopId })
                    .ToListAsync(cancellationToken);

                var bookedStopSet = new HashSet<Guid>();
                foreach (var pair in activeStopPairs)
                {
                    if (pair.PickupStopId.HasValue)
                    {
                        bookedStopSet.Add(pair.PickupStopId.Value);
                    }

                    if (pair.DropoffStopId.HasValue)
                    {
                        bookedStopSet.Add(pair.DropoffStopId.Value);
                    }
                }

                dto.BookedStopIds = stopInfos
                    .Where(s => s.Id != Guid.Empty && bookedStopSet.Contains(s.Id))
                    .Select(s => s.Id)
                    .ToList();
            }
            else
            {
                dto.BookedStopIds = null;
            }

            var activePassengerRows = confirmedRows
                .Where(r => r.HasActiveUser)
                .ToList();

            if (activePassengerRows.Count > 0)
            {
                var distinctPassengerIds = activePassengerRows
                    .Select(r => r.PassengerUserId)
                    .Distinct()
                    .ToList();

                var blockedUserIds = new HashSet<Guid>();
                if (hasViewer)
                {
                    var blockedPairs = await DbContext.UserBlocks
                        .AsNoTracking()
                        .Where(b => !b.IsDeleted
                                    && ((b.BlockerId == viewerId && distinctPassengerIds.Contains(b.BlockedUserId))
                                        || (b.BlockedUserId == viewerId && distinctPassengerIds.Contains(b.BlockerId))))
                        .Select(b => new { b.BlockerId, b.BlockedUserId })
                        .ToListAsync(cancellationToken);

                    foreach (var pair in blockedPairs)
                    {
                        blockedUserIds.Add(pair.BlockerId == viewerId ? pair.BlockedUserId : pair.BlockerId);
                    }
                }

                dto.HasBlockedCoPassenger = blockedUserIds.Count > 0;

                var visibleRows = activePassengerRows
                    .Where(r => !blockedUserIds.Contains(r.PassengerUserId))
                    .ToList();

                if (visibleRows.Count > 0)
                {
                    var visiblePassengerIds = visibleRows
                        .Select(r => r.PassengerUserId)
                        .Distinct()
                        .ToList();

                    var reviewStatsByUserId = await DbContext.Reviews
                        .AsNoTracking()
                        .Where(r => !r.IsDeleted
                                    && r.IsPublished
                                    && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)
                                    && visiblePassengerIds.Contains(r.RevieweeId))
                        .GroupBy(r => r.RevieweeId)
                        .Select(g => new
                        {
                            UserId = g.Key,
                            ReviewCount = g.Count(),
                            AverageRating = g.Average(r => (double?)r.Rating)
                        })
                        .ToDictionaryAsync(x => x.UserId, cancellationToken);

                    var stopCityById = stopInfos.ToDictionary(s => s.Id, s => s.City);
                    var originCity = dto.StartLocation?.City ?? string.Empty;
                    var destCity = dto.DestinationLocation?.City ?? string.Empty;

                    dto.ConfirmedPassengers = visibleRows
                        .Select(r =>
                        {
                            reviewStatsByUserId.TryGetValue(r.PassengerUserId, out var stats);
                            var pickupCity = r.PickupStopId.HasValue
                                ? (stopCityById.TryGetValue(r.PickupStopId.Value, out var pc)
                                    ? pc
                                    : (r.PickupStopCity ?? originCity))
                                : originCity;
                            var dropoffCity = r.DropoffStopId.HasValue
                                ? (stopCityById.TryGetValue(r.DropoffStopId.Value, out var dc)
                                    ? dc
                                    : (r.DropoffStopCity ?? destCity))
                                : destCity;

                            return new ConfirmedPassengerModel
                            {
                                UserId = r.PassengerUserId,
                                FirstName = r.FirstName,
                                AvatarUrl = _fileStorageService != null
                                    ? _fileStorageService.ResolvePublicUrl(r.AvatarUrl)
                                    : r.AvatarUrl,
                                EmailConfirmed = r.EmailConfirmed,
                                AverageRating = stats?.AverageRating,
                                ReviewCount = stats?.ReviewCount ?? 0,
                                PersonCount = r.PersonCount,
                                PickupCity = pickupCity,
                                DropoffCity = dropoffCity
                            };
                        })
                        .ToList();
                }
                else
                {
                    dto.ConfirmedPassengers = new List<ConfirmedPassengerModel>();
                }
            }
            else
            {
                dto.HasBlockedCoPassenger = false;
                dto.ConfirmedPassengers = new List<ConfirmedPassengerModel>();
            }

            if (dto.Poster != null)
            {
                if (_fileStorageService != null)
                {
                    dto.Poster.AvatarUrl = _fileStorageService.ResolvePublicUrl(dto.Poster.AvatarUrl);
                }

                var metricsByUser = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
                    DbContext,
                    [dto.UserId],
                    _timeProvider.GetUtcNow().UtcDateTime,
                    cancellationToken);
                if (metricsByUser.TryGetValue(dto.UserId, out var metrics))
                {
                    UserReliabilityMapper.Apply(dto.Poster, metrics);
                }

                var ratingsByUser = await UserRatingQueryHelper.GetStatsForUsersAsync(
                    DbContext,
                    [dto.UserId],
                    cancellationToken);
                if (ratingsByUser.TryGetValue(dto.UserId, out var ratingStats))
                {
                    UserRatingMapper.Apply(dto.Poster, ratingStats);
                }
            }

            if (hasViewer && dto.UserId != viewerId)
            {
                dto.PriorCompletedRidesWithViewer = await UserReliabilityQueryHelper.GetPriorCompletedRidesCountAsync(
                    DbContext,
                    viewerId,
                    dto.UserId,
                    cancellationToken);
            }

            var activeWaitlistEntries = await ReadOnlyQueryableFor<OfferWaitlistEntry>()
                .Where(w => w.TransportOfferId == id
                            && w.NotifiedAt == null
                            && w.User != null
                            && !w.User.IsDeleted
                            && (!w.User.LockoutEnabled || w.User.LockoutEnd == null || w.User.LockoutEnd <= nowOffset))
                .Select(w => new { w.UserId, w.RequestedSeats })
                .ToListAsync(cancellationToken);

            if (activeWaitlistEntries.Count > 0)
            {
                var activeWaitlistUserIds = activeWaitlistEntries
                    .Select(w => w.UserId)
                    .Distinct()
                    .ToList();

                var waitlistBlockedIds = await DbContext.UserBlocks
                    .AsNoTracking()
                    .Where(b => !b.IsDeleted
                                && ((b.BlockerId == dto.UserId && activeWaitlistUserIds.Contains(b.BlockedUserId))
                                    || (b.BlockedUserId == dto.UserId && activeWaitlistUserIds.Contains(b.BlockerId))))
                    .Select(b => b.BlockerId == dto.UserId ? b.BlockedUserId : b.BlockerId)
                    .ToListAsync(cancellationToken);

                var blockedSet = waitlistBlockedIds.Count > 0 ? waitlistBlockedIds.ToHashSet() : null;
                var visibleWaitlistEntries = blockedSet == null
                    ? activeWaitlistEntries
                    : activeWaitlistEntries.Where(w => !blockedSet.Contains(w.UserId)).ToList();

                dto.WaitlistCount = visibleWaitlistEntries
                    .Select(w => w.UserId)
                    .Distinct()
                    .Count();
                var viewerWaitlistEntry = hasViewer
                    ? visibleWaitlistEntries.FirstOrDefault(w => w.UserId == viewerId)
                    : null;
                dto.IsOnWaitlist = viewerWaitlistEntry != null;
                dto.WaitlistRequestedSeats = viewerWaitlistEntry?.RequestedSeats;
            }
            else
            {
                dto.WaitlistCount = 0;
                dto.IsOnWaitlist = false;
                dto.WaitlistRequestedSeats = null;
            }
        }

        return dto;
    }

    private async Task PopulateListSegmentMetadataAsync(
        List<TransportAdListModel> items,
        AdFilterParams? filter,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        var offerIdsWithStops = items
            .Where(i => i.StopLocations != null && i.StopLocations.Count > 0)
            .Select(i => i.Id)
            .Distinct()
            .ToList();

        var hasSegmentSearch = filter?.HasSegmentSearch() == true;
        if (offerIdsWithStops.Count == 0 && !hasSegmentSearch)
        {
            return;
        }

        var acceptedByOfferId = await LoadAcceptedSegmentsByOfferIdAsync(offerIdsWithStops, cancellationToken);

        foreach (var item in items)
        {
            var stops = (item.StopLocations ?? [])
                .OrderBy(s => s.OrderIndex)
                .Select(s => new RouteStopInfo(
                    s.Id ?? Guid.Empty,
                    s.OrderIndex,
                    s.City,
                    null,
                    s.Latitude,
                    s.Longitude,
                    s.EstimatedOffsetMinutes,
                    s.PriceFromStart))
                .ToList();

            var acceptedSegments = acceptedByOfferId.TryGetValue(item.Id, out var segs)
                ? segs
                : Array.Empty<BookedSegmentInfo>();

            int[] legRemaining;
            if (stops.Count > 0)
            {
                legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
                    item.PersonSeatCount,
                    stops,
                    acceptedSegments);
                item.RemainingSeatCount = legRemaining.Length > 0 ? legRemaining.Min() : item.PersonSeatCount;
            }
            else
            {
                legRemaining = [item.RemainingSeatCount ?? item.PersonSeatCount];
            }

            if (!hasSegmentSearch)
            {
                continue;
            }

            var start = new RouteEndpointInfo(item.StartLocationCity, null, item.StartLatitude, item.StartLongitude);
            var dest = new RouteEndpointInfo(item.DestinationLocationCity, null, item.DestinationLatitude, item.DestinationLongitude);
            var bounds = MultiStopRouteHelper.FindMatchedSegmentIndices(
                start,
                stops,
                dest,
                filter!.OriginCity,
                filter.DestinationCity,
                filter.OriginLat,
                filter.OriginLng,
                filter.DestLat,
                filter.DestLng,
                filter.GetEffectiveMaxDetourKm());

            if (!bounds.HasValue)
            {
                continue;
            }

            var (boardIndex, alightIndex) = bounds.Value;
            item.MatchedPickupStop = MultiStopRouteHelper.BuildMatchedStopModel(start, stops, dest, boardIndex, includeAddress: false);
            item.MatchedDropoffStop = MultiStopRouteHelper.BuildMatchedStopModel(start, stops, dest, alightIndex, includeAddress: false);
            item.EstimatedPickupAt = MultiStopRouteHelper.ComputeEstimatedPickupAt(item.StartAt, stops, boardIndex);
            item.SegmentPrice = MultiStopRouteHelper.ComputeSegmentPrice(item.Price, start, stops, dest, boardIndex, alightIndex);
            item.LegRemainingSeatCount = MultiStopRouteHelper.GetSegmentRemainingSeats(legRemaining, boardIndex, alightIndex);
        }
    }

    private async Task<Dictionary<Guid, IReadOnlyList<BookedSegmentInfo>>> LoadAcceptedSegmentsByOfferIdAsync(
        List<Guid> offerIds,
        CancellationToken cancellationToken)
    {
        if (offerIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<BookedSegmentInfo>>();
        }

        return (await ReadOnlyQueryableFor<Transport>()
                .Where(t => offerIds.Contains(t.TransportOfferId)
                            && t.Status == ETransportStatus.Accepted
                            && t.TransportNeed != null
                            && !t.TransportNeed.IsDeleted)
                .Select(t => new
                {
                    t.TransportOfferId,
                    t.PickupStopId,
                    t.DropoffStopId,
                    t.TransportNeed!.PersonCount
                })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.TransportOfferId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<BookedSegmentInfo>)g
                    .Select(x => new BookedSegmentInfo(x.PickupStopId, x.DropoffStopId, x.PersonCount))
                    .ToList());
    }

    public async Task<OfferRouteData?> GetRouteDataForBookingAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        var data = await ReadOnlyQueryable
            .Where(to => to.Id == offerId)
            .Select(to => new
            {
                StartCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                StartAddress = to.StartLocation != null ? to.StartLocation.Address : null,
                StartLat = to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Latitude : null,
                StartLng = to.StartLocation != null && to.StartLocation.Coordinates != null ? (double?)to.StartLocation.Coordinates.Longitude : null,
                DestCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                DestAddress = to.DestinationLocation != null ? to.DestinationLocation.Address : null,
                DestLat = to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Latitude : null,
                DestLng = to.DestinationLocation != null && to.DestinationLocation.Coordinates != null ? (double?)to.DestinationLocation.Coordinates.Longitude : null,
                Stops = to.StopLocations!
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new RouteStopInfo(
                        s.Id,
                        s.OrderIndex,
                        s.City,
                        s.Address,
                        s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                        s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                        s.EstimatedOffsetMinutes,
                        s.PriceFromStart))
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (data == null)
        {
            return null;
        }

        return new OfferRouteData(
            new RouteEndpointInfo(data.StartCity, data.StartAddress, data.StartLat, data.StartLng),
            new RouteEndpointInfo(data.DestCity, data.DestAddress, data.DestLat, data.DestLng),
            data.Stops);
    }

    public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .FirstOrDefaultAsync(to => to.Id == id, cancellationToken);
    }

    public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(to => to.Id == id, cancellationToken);
    }

    public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.StopLocations!.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .Include(to => to.StopLocations!.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .Include(to => to.StopLocations!.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id, cancellationToken);
    }

    public async Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {offer.Id} FOR UPDATE",
            cancellationToken);

        var entry = DbContext.Entry(offer);
        var reloadStart = entry.Reference(o => o.StartLocation).IsLoaded;
        var reloadDest = entry.Reference(o => o.DestinationLocation).IsLoaded;
        var reloadVehicle = entry.Reference(o => o.Vehicle).IsLoaded;
        var stopLocationsEntry = entry.Collection(o => o.StopLocations!);
        var reloadStops = stopLocationsEntry.IsLoaded;

        if (reloadStops)
        {
            // Detach previously tracked stops so LoadAsync materializes the post-lock database state
            // instead of keeping pre-lock scalar values or soft-deleted rows in ChangeTracker.
            if (offer.StopLocations != null)
            {
                foreach (var stop in offer.StopLocations.ToList())
                {
                    var stopEntry = DbContext.Entry(stop);
                    if (stopEntry.State != EntityState.Detached)
                    {
                        stopEntry.State = EntityState.Detached;
                    }
                }

                offer.StopLocations.Clear();
            }

            foreach (var trackedStopEntry in DbContext.ChangeTracker.Entries<TransportOfferStop>()
                         .Where(e => e.Entity.TransportOfferId == offer.Id)
                         .ToList())
            {
                trackedStopEntry.State = EntityState.Detached;
            }

            stopLocationsEntry.IsLoaded = false;
        }

        await entry.ReloadAsync(cancellationToken);
        if (reloadStart)
        {
            await ReloadReferenceAsync(offer, o => o.StartLocation, o => o.StartLocationId, cancellationToken);
        }

        if (reloadDest)
        {
            await ReloadReferenceAsync(offer, o => o.DestinationLocation, o => o.DestinationLocationId, cancellationToken);
        }

        if (reloadVehicle)
        {
            await ReloadReferenceAsync(offer, o => o.Vehicle, o => o.VehicleId, cancellationToken);
        }

        if (reloadStops)
        {
            await stopLocationsEntry
                .Query()
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .LoadAsync(cancellationToken);
            offer.StopLocations ??= new List<TransportOfferStop>();
        }
    }

    public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.StopLocations!.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public async Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(
        Guid scheduleId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.StopLocations!.Where(s => !s.IsDeleted))
            .Where(to => to.IsAd
                         && to.ScheduleId == scheduleId
                         && to.UserId == userId
                         && to.StartAt > utcNow)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Where(to => to.IsAd && to.UserId == userId && to.StartAt > utcNow)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(to => to.Id == id && to.UserId == userId, cancellationToken);
    }

    public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations)
    {
        var stopSet = DbContext.Set<TransportOfferStop>();
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var stop in stopLocations.ToList())
        {
            var entry = DbContext.Entry(stop);
            if (entry.State == EntityState.Added)
            {
                stopSet.Remove(stop);
                continue;
            }

            if (entry.State == EntityState.Detached)
            {
                stopSet.Attach(stop);
            }

            stop.SoftDelete(utcNow);
        }
    }

    public async Task<int> ClearLiveLocationIfNoAcceptedMatchesAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = offerIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return 0;
        }

        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(o => distinctIds.Contains(o.Id)
                            && !o.IsDeleted
                            && (o.LiveLatitude != null
                                || o.LiveLongitude != null
                                || o.LiveHeading != null
                                || o.LiveLocationUpdatedAtUtc != null
                                || o.LiveLocationExpiresAtUtc != null)
                            && !o.Transports!.Any(t => !t.IsDeleted && t.Status == ETransportStatus.Accepted))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(o => o.LiveLatitude, (double?)null)
                        .SetProperty(o => o.LiveLongitude, (double?)null)
                        .SetProperty(o => o.LiveHeading, (double?)null)
                        .SetProperty(o => o.LiveLocationUpdatedAtUtc, (DateTime?)null)
                        .SetProperty(o => o.LiveLocationExpiresAtUtc, (DateTime?)null)
                        .SetProperty(o => o.ModifiedAt, modifiedAtUtc),
                    cancellationToken);
        }

        var offersToClear = await Queryable
            .Where(o => distinctIds.Contains(o.Id)
                        && (o.LiveLatitude != null
                            || o.LiveLongitude != null
                            || o.LiveHeading != null
                            || o.LiveLocationUpdatedAtUtc != null
                            || o.LiveLocationExpiresAtUtc != null)
                        && !o.Transports!.Any(t => !t.IsDeleted && t.Status == ETransportStatus.Accepted))
            .ToListAsync(cancellationToken);

        foreach (var offer in offersToClear)
        {
            offer.ClearLiveLocation();
        }

        if (offersToClear.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }

        return offersToClear.Count;
    }

    public async Task<int> ClearLiveLocationForUserAsync(
        Guid userId,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return 0;
        }

        var normalizedNow = DateTime.SpecifyKind(modifiedAtUtc, DateTimeKind.Utc);
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(o => o.UserId == userId
                            && (o.LiveLatitude != null
                                || o.LiveLongitude != null
                                || o.LiveHeading != null
                                || o.LiveLocationUpdatedAtUtc != null
                                || o.LiveLocationExpiresAtUtc != null))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(o => o.LiveLatitude, (double?)null)
                        .SetProperty(o => o.LiveLongitude, (double?)null)
                        .SetProperty(o => o.LiveHeading, (double?)null)
                        .SetProperty(o => o.LiveLocationUpdatedAtUtc, (DateTime?)null)
                        .SetProperty(o => o.LiveLocationExpiresAtUtc, (DateTime?)null)
                        .SetProperty(o => o.ModifiedAt, normalizedNow),
                    cancellationToken);
        }

        var offersToClear = await DbSet
            .Where(o => o.UserId == userId
                        && (o.LiveLatitude != null
                            || o.LiveLongitude != null
                            || o.LiveHeading != null
                            || o.LiveLocationUpdatedAtUtc != null
                            || o.LiveLocationExpiresAtUtc != null))
            .ToListAsync(cancellationToken);

        foreach (var offer in offersToClear)
        {
            offer.ClearLiveLocation();
        }

        if (offersToClear.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }

        return offersToClear.Count;
    }

    public async Task<int> ClearExpiredLiveLocationsAsync(
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(o => !o.IsDeleted
                            && o.LiveLocationExpiresAtUtc != null
                            && o.LiveLocationExpiresAtUtc <= normalizedNow)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(o => o.LiveLatitude, (double?)null)
                        .SetProperty(o => o.LiveLongitude, (double?)null)
                        .SetProperty(o => o.LiveHeading, (double?)null)
                        .SetProperty(o => o.LiveLocationUpdatedAtUtc, (DateTime?)null)
                        .SetProperty(o => o.LiveLocationExpiresAtUtc, (DateTime?)null)
                        .SetProperty(o => o.ModifiedAt, normalizedNow),
                    cancellationToken);
        }

        var expiredOffers = await Queryable
            .Where(o => o.LiveLocationExpiresAtUtc != null && o.LiveLocationExpiresAtUtc <= normalizedNow)
            .ToListAsync(cancellationToken);

        foreach (var offer in expiredOffers)
        {
            offer.ClearLiveLocation();
        }

        if (expiredOffers.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }

        return expiredOffers.Count;
    }

    private void ResolveAdListAvatarUrls(IEnumerable<TransportAdListModel> items)
    {
        if (_fileStorageService == null)
        {
            return;
        }

        foreach (var item in items)
        {
            item.PosterAvatarUrl = _fileStorageService.ResolvePublicUrl(item.PosterAvatarUrl);
        }
    }
}