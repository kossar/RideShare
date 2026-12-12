using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Domain.Common;

namespace RideShare.Infrastructure.Repositories;

internal sealed class CorridorStopPoint
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

internal sealed class CorridorCandidate
{
    public Guid Id { get; set; }
    public double? StartLat { get; set; }
    public double? StartLng { get; set; }
    public double? DestLat { get; set; }
    public double? DestLng { get; set; }
    public List<CorridorStopPoint>? StopPoints { get; set; }
}

internal static class TransportAdQueryHelper
{
    public const int MaxCorridorCandidates = 1000;

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(ApiDateInput toDate) =>
        ApiDateInput.GetToDateBound(toDate.Value, toDate.IsDateOnly);

    public static (DateTime EndBoundary, bool IsExclusive) GetToDateBound(DateTimeOffset toDate, bool isDateOnly = false) =>
        ApiDateInput.GetToDateBound(toDate, isDateOnly);

    public static (List<Guid> PageIds, int TotalCount) FilterAndPageCorridorCandidates(
        IEnumerable<CorridorCandidate> candidates,
        AdFilterParams filter,
        int page,
        int pageSize,
        bool isOfferCorridor)
    {
        var originLat = filter.OriginLat!.Value;
        var originLng = filter.OriginLng!.Value;
        var destLat = filter.DestLat!.Value;
        var destLng = filter.DestLng!.Value;
        var maxDetourKm = filter.GetEffectiveMaxDetourKm();

        var matchedIds = candidates
            .Where(c => isOfferCorridor
                ? GeoCorridorMath.IsOfferInCorridor(
                    c.StartLat,
                    c.StartLng,
                    c.DestLat,
                    c.DestLng,
                    c.StopPoints?.Select(s => (s.Latitude, s.Longitude)).ToList(),
                    originLat,
                    originLng,
                    destLat,
                    destLng,
                    maxDetourKm)
                : GeoCorridorMath.IsRideInCorridor(
                    c.StartLat,
                    c.StartLng,
                    c.DestLat,
                    c.DestLng,
                    originLat,
                    originLng,
                    destLat,
                    destLng,
                    maxDetourKm))
            .Select(c => c.Id)
            .ToList();

        var (_, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(page, pageSize);
        var pageIds = skip >= matchedIds.Count
            ? new List<Guid>()
            : matchedIds.Skip(skip).Take(normalizedPageSize).ToList();
        return (pageIds, matchedIds.Count);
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
        if (filter.VerifiedEmailOnly == true)
        {
            query = query.Where(x => x.User != null && x.User.EmailConfirmed);
        }

        if (filter.MinRating.HasValue)
        {
            var minRating = filter.MinRating.Value;
            query = query.Where(x =>
                x.User != null
                && x.User.ReviewsReceived != null
                && x.User.ReviewsReceived.Any(r => !r.IsDeleted)
                && x.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating) >= minRating);
        }

        return query;
    }
}