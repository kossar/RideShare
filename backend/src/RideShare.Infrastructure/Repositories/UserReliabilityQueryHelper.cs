using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

internal static class UserReliabilityQueryHelper
{
    public const int RollingCancellationDays = 90;
    public const int MinimumResolvedMatchesForCompletionRate = 3;
    internal const int MaxResponseLatencySamplesPerUser = 100;

    internal sealed record UserCountRow(Guid UserId, int Count);

    internal sealed record PassengerCompletedCountRow(
        Guid UserId,
        int TotalCount,
        int NonSelfMatchCount);

    internal sealed record CancellationCountRow(
        Guid UserId,
        int AllTimeAccepted,
        int RollingAccepted,
        int RollingLate);

    internal sealed record ResponseLatencyRow(
        Guid DeciderUserId,
        DateTime CreatedAt,
        DateTime RespondedAt,
        Guid TransportId);

    private sealed class UserAccumulator
    {
        public int DriverCompletedCount { get; set; }
        public int PassengerCompletedCount { get; set; }
        public int TotalCompletedCount { get; set; }
        public int AllTimeAcceptedCancellations { get; set; }
        public int RollingAcceptedCancellations { get; set; }
        public int RollingLateCancellations { get; set; }
        public int NoShowsAgainst { get; set; }
        public List<ResponseLatencyRow> ResponseSamples { get; } = new();

        public UserReliabilityMetrics ToMetrics()
        {
            var resolvedAccepted = TotalCompletedCount + AllTimeAcceptedCancellations + NoShowsAgainst;
            double? completionRate = resolvedAccepted >= MinimumResolvedMatchesForCompletionRate
                ? Math.Round(TotalCompletedCount * 100.0 / resolvedAccepted, 1)
                : null;

            return new UserReliabilityMetrics(
                DriverCompletedCount,
                PassengerCompletedCount,
                RollingAcceptedCancellations,
                RollingLateCancellations,
                completionRate,
                ComputeMedianMinutes(ResponseSamples));
        }

        private static int? ComputeMedianMinutes(List<ResponseLatencyRow> samples)
        {
            if (samples.Count == 0)
            {
                return null;
            }

            var values = samples
                .OrderByDescending(s => s.RespondedAt)
                .ThenByDescending(s => s.TransportId)
                .Take(MaxResponseLatencySamplesPerUser)
                .Select(s => Math.Max(0.0, (s.RespondedAt - s.CreatedAt).TotalMinutes))
                .ToList();

            values.Sort();
            var mid = values.Count / 2;
            var median = values.Count % 2 == 1
                ? values[mid]
                : (values[mid - 1] + values[mid]) / 2.0;

            return (int)Math.Round(median, MidpointRounding.AwayFromZero);
        }
    }

    internal static IQueryable<UserCountRow> BuildDriverCompletedCountsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds,
        DateTime utcNow) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && userIds.Contains(t.TransportOffer.UserId)
                        && (t.Status == ETransportStatus.Completed || t.Status == ETransportStatus.Accepted)
                        && (t.Status == ETransportStatus.Completed
                            || (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow))
            .GroupBy(t => t.TransportOffer!.UserId)
            .Select(g => new UserCountRow(g.Key, g.Count()));

    internal static IQueryable<PassengerCompletedCountRow> BuildPassengerCompletedCountsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds,
        DateTime utcNow) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && userIds.Contains(t.TransportNeed.UserId)
                        && (t.Status == ETransportStatus.Completed || t.Status == ETransportStatus.Accepted)
                        && (t.Status == ETransportStatus.Completed
                            || (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow))
            .GroupBy(t => t.TransportNeed!.UserId)
            .Select(g => new PassengerCompletedCountRow(
                g.Key,
                g.Count(),
                g.Sum(t => t.TransportNeed!.UserId != t.TransportOffer!.UserId ? 1 : 0)));

    internal static IQueryable<CancellationCountRow> BuildCancellationCountsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds,
        DateTime rollingCutoff) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && t.Status == ETransportStatus.Cancelled
                        && t.CancelledByUserId != null
                        && userIds.Contains(t.CancelledByUserId.Value)
                        && (t.WasAccepted || t.IsLateCancellation))
            .GroupBy(t => t.CancelledByUserId!.Value)
            .Select(g => new CancellationCountRow(
                g.Key,
                g.Count(),
                g.Sum(t => t.CancelledAt != null && t.CancelledAt >= rollingCutoff ? 1 : 0),
                g.Sum(t => t.CancelledAt != null && t.CancelledAt >= rollingCutoff && t.IsLateCancellation ? 1 : 0)));

    internal static IQueryable<UserCountRow> BuildPassengerNoShowCountsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && t.Status == ETransportStatus.NoShow
                        && t.NoShowReportedByUserId != null
                        && userIds.Contains(t.TransportNeed.UserId)
                        && t.NoShowReportedByUserId.Value != t.TransportNeed.UserId
                        && !dbContext.Reports.Any(r =>
                            r.TransportId == t.Id
                            && !r.IsDeleted
                            && r.Category == EReportCategory.NoShow
                            && r.Status == EReportStatus.Open
                            && r.DisputedAt != null))
            .GroupBy(t => t.TransportNeed!.UserId)
            .Select(g => new UserCountRow(g.Key, g.Count()));

    internal static IQueryable<UserCountRow> BuildDriverNoShowCountsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && t.Status == ETransportStatus.NoShow
                        && t.NoShowReportedByUserId != null
                        && userIds.Contains(t.TransportOffer.UserId)
                        && t.TransportOffer.UserId != t.TransportNeed.UserId
                        && t.NoShowReportedByUserId.Value != t.TransportOffer.UserId
                        && !dbContext.Reports.Any(r =>
                            r.TransportId == t.Id
                            && !r.IsDeleted
                            && r.Category == EReportCategory.NoShow
                            && r.Status == EReportStatus.Open
                            && r.DisputedAt != null))
            .GroupBy(t => t.TransportOffer!.UserId)
            .Select(g => new UserCountRow(g.Key, g.Count()));

    internal static IQueryable<ResponseLatencyRow> BuildOfferOwnerResponseLatenciesForSingleUserQuery(
        AppDbContext dbContext,
        Guid userId) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && t.RespondedAt != null
                        && t.UserId != t.TransportOffer.UserId
                        && t.TransportOffer.UserId == userId)
            .OrderByDescending(t => t.RespondedAt)
            .ThenByDescending(t => t.Id)
            .Take(MaxResponseLatencySamplesPerUser)
            .Select(t => new ResponseLatencyRow(
                userId,
                t.CreatedAt,
                t.RespondedAt!.Value,
                t.Id));

    internal static IQueryable<ResponseLatencyRow> BuildNeedOwnerResponseLatenciesForSingleUserQuery(
        AppDbContext dbContext,
        Guid userId) =>
        dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && t.RespondedAt != null
                        && t.UserId == t.TransportOffer.UserId
                        && t.TransportNeed.UserId != t.UserId
                        && t.TransportNeed.UserId == userId)
            .OrderByDescending(t => t.RespondedAt)
            .ThenByDescending(t => t.Id)
            .Take(MaxResponseLatencySamplesPerUser)
            .Select(t => new ResponseLatencyRow(
                userId,
                t.CreatedAt,
                t.RespondedAt!.Value,
                t.Id));

    internal static IQueryable<List<ResponseLatencyRow>> BuildOfferOwnerResponseLatenciesQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds) =>
        dbContext.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => dbContext.Transports
                .AsNoTracking()
                .Where(t => !t.IsDeleted
                            && t.TransportNeed != null
                            && t.TransportOffer != null
                            && t.RespondedAt != null
                            && t.UserId != t.TransportOffer.UserId
                            && t.TransportOffer.UserId == u.Id)
                .OrderByDescending(t => t.RespondedAt)
                .ThenByDescending(t => t.Id)
                .Take(MaxResponseLatencySamplesPerUser)
                .Select(t => new ResponseLatencyRow(
                    u.Id,
                    t.CreatedAt,
                    t.RespondedAt!.Value,
                    t.Id))
                .ToList());

    internal static IQueryable<List<ResponseLatencyRow>> BuildNeedOwnerResponseLatenciesQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds) =>
        dbContext.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => dbContext.Transports
                .AsNoTracking()
                .Where(t => !t.IsDeleted
                            && t.TransportNeed != null
                            && t.TransportOffer != null
                            && t.RespondedAt != null
                            && t.UserId == t.TransportOffer.UserId
                            && t.TransportNeed.UserId != t.UserId
                            && t.TransportNeed.UserId == u.Id)
                .OrderByDescending(t => t.RespondedAt)
                .ThenByDescending(t => t.Id)
                .Take(MaxResponseLatencySamplesPerUser)
                .Select(t => new ResponseLatencyRow(
                    u.Id,
                    t.CreatedAt,
                    t.RespondedAt!.Value,
                    t.Id))
                .ToList());

    public static async Task<IReadOnlyDictionary<Guid, UserReliabilityMetrics>> GetMetricsForUsersAsync(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0)
        {
            return new Dictionary<Guid, UserReliabilityMetrics>();
        }

        var rollingCutoff = utcNow.AddDays(-RollingCancellationDays);
        var accumulators = distinctIds.ToDictionary(id => id, _ => new UserAccumulator());

        var driverCompleted = await BuildDriverCompletedCountsQuery(dbContext, distinctIds, utcNow)
            .ToListAsync(cancellationToken);
        foreach (var row in driverCompleted)
        {
            if (accumulators.TryGetValue(row.UserId, out var acc))
            {
                acc.DriverCompletedCount += row.Count;
                acc.TotalCompletedCount += row.Count;
            }
        }

        var passengerCompleted = await BuildPassengerCompletedCountsQuery(dbContext, distinctIds, utcNow)
            .ToListAsync(cancellationToken);
        foreach (var row in passengerCompleted)
        {
            if (accumulators.TryGetValue(row.UserId, out var acc))
            {
                acc.PassengerCompletedCount += row.TotalCount;
                acc.TotalCompletedCount += row.NonSelfMatchCount;
            }
        }

        var cancellations = await BuildCancellationCountsQuery(dbContext, distinctIds, rollingCutoff)
            .ToListAsync(cancellationToken);
        foreach (var row in cancellations)
        {
            if (accumulators.TryGetValue(row.UserId, out var acc))
            {
                acc.AllTimeAcceptedCancellations += row.AllTimeAccepted;
                acc.RollingAcceptedCancellations += row.RollingAccepted;
                acc.RollingLateCancellations += row.RollingLate;
            }
        }

        var passengerNoShows = await BuildPassengerNoShowCountsQuery(dbContext, distinctIds)
            .ToListAsync(cancellationToken);
        foreach (var row in passengerNoShows)
        {
            if (accumulators.TryGetValue(row.UserId, out var acc))
            {
                acc.NoShowsAgainst += row.Count;
            }
        }

        var driverNoShows = await BuildDriverNoShowCountsQuery(dbContext, distinctIds)
            .ToListAsync(cancellationToken);
        foreach (var row in driverNoShows)
        {
            if (accumulators.TryGetValue(row.UserId, out var acc))
            {
                acc.NoShowsAgainst += row.Count;
            }
        }

        if (distinctIds.Count == 1)
        {
            var singleUserId = distinctIds[0];
            var offerOwnerResponses = await BuildOfferOwnerResponseLatenciesForSingleUserQuery(dbContext, singleUserId)
                .ToListAsync(cancellationToken);
            AddResponseSamples(accumulators, offerOwnerResponses);

            var needOwnerResponses = await BuildNeedOwnerResponseLatenciesForSingleUserQuery(dbContext, singleUserId)
                .ToListAsync(cancellationToken);
            AddResponseSamples(accumulators, needOwnerResponses);
        }
        else
        {
            var offerOwnerBatches = await BuildOfferOwnerResponseLatenciesQuery(dbContext, distinctIds)
                .ToListAsync(cancellationToken);
            foreach (var batch in offerOwnerBatches)
            {
                AddResponseSamples(accumulators, batch);
            }

            var needOwnerBatches = await BuildNeedOwnerResponseLatenciesQuery(dbContext, distinctIds)
                .ToListAsync(cancellationToken);
            foreach (var batch in needOwnerBatches)
            {
                AddResponseSamples(accumulators, batch);
            }
        }

        return accumulators.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToMetrics());
    }

    private static void AddResponseSamples(
        Dictionary<Guid, UserAccumulator> accumulators,
        IReadOnlyCollection<ResponseLatencyRow> rows)
    {
        foreach (var row in rows)
        {
            if (accumulators.TryGetValue(row.DeciderUserId, out var acc))
            {
                acc.ResponseSamples.Add(row);
            }
        }
    }

    public static async Task PopulateAdListReliabilityAsync<TAd>(
        AppDbContext dbContext,
        IQueryable<TAd> adQuery,
        IReadOnlyList<TransportAdListModel> items,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
        where TAd : DomainEntity, IUserOwned
    {
        if (items.Count == 0)
        {
            return;
        }

        var adIds = items.Select(i => i.Id).Distinct().ToList();
        var adOwners = await adQuery
            .Where(a => adIds.Contains(a.Id))
            .Select(a => new { a.Id, a.UserId })
            .ToDictionaryAsync(a => a.Id, a => a.UserId, cancellationToken);

        await PopulateAdListReliabilityAsync(dbContext, items, adOwners, utcNow, cancellationToken);
    }

    public static async Task PopulateAdListReliabilityAsync(
        AppDbContext dbContext,
        IReadOnlyList<TransportAdListModel> items,
        IReadOnlyDictionary<Guid, Guid> adIdToPosterUserId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0 || adIdToPosterUserId.Count == 0)
        {
            return;
        }

        var distinctPosterIds = adIdToPosterUserId.Values.Distinct().ToList();
        var metricsByUser = await GetMetricsForUsersAsync(
            dbContext,
            distinctPosterIds,
            utcNow,
            cancellationToken);
        var ratingsByUser = await UserRatingQueryHelper.GetStatsForUsersAsync(
            dbContext,
            distinctPosterIds,
            cancellationToken);

        foreach (var item in items)
        {
            if (adIdToPosterUserId.TryGetValue(item.Id, out var posterUserId))
            {
                if (metricsByUser.TryGetValue(posterUserId, out var metrics))
                {
                    UserReliabilityMapper.Apply(item, metrics);
                }

                if (ratingsByUser.TryGetValue(posterUserId, out var ratingStats))
                {
                    UserRatingMapper.Apply(item, ratingStats);
                }
            }
        }
    }

    public static async Task PopulateMatchSubmitterReliabilityAsync(
        AppDbContext dbContext,
        IReadOnlyList<TransportMatchModel> items,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var userIds = items
            .Where(m => m.Submitter != null && m.SubmitterUserId != Guid.Empty)
            .Select(m => m.SubmitterUserId)
            .Distinct()
            .ToList();

        if (userIds.Count == 0)
        {
            return;
        }

        var metricsByUser = await GetMetricsForUsersAsync(dbContext, userIds, utcNow, cancellationToken);
        var ratingsByUser = await UserRatingQueryHelper.GetStatsForUsersAsync(dbContext, userIds, cancellationToken);

        foreach (var item in items)
        {
            if (item.Submitter != null)
            {
                if (metricsByUser.TryGetValue(item.SubmitterUserId, out var metrics))
                {
                    UserReliabilityMapper.Apply(item.Submitter, metrics);
                }

                if (ratingsByUser.TryGetValue(item.SubmitterUserId, out var ratingStats))
                {
                    UserRatingMapper.Apply(item.Submitter, ratingStats);
                }
            }
        }
    }

    public static async Task<int> GetPriorCompletedRidesCountAsync(
        AppDbContext dbContext,
        Guid viewerUserId,
        Guid counterpartUserId,
        CancellationToken cancellationToken = default)
    {
        if (viewerUserId == Guid.Empty
            || counterpartUserId == Guid.Empty
            || viewerUserId == counterpartUserId)
        {
            return 0;
        }

        return await dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.Status == ETransportStatus.Completed
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && ((t.TransportNeed.UserId == viewerUserId && t.TransportOffer.UserId == counterpartUserId)
                            || (t.TransportNeed.UserId == counterpartUserId && t.TransportOffer.UserId == viewerUserId)))
            .CountAsync(cancellationToken);
    }

    public static async Task<IReadOnlyDictionary<Guid, int>> GetPriorCompletedRidesCountsAsync(
        AppDbContext dbContext,
        Guid viewerUserId,
        IReadOnlyCollection<Guid> counterpartUserIds,
        CancellationToken cancellationToken = default)
    {
        var distinctCounterparts = counterpartUserIds
            .Where(id => id != Guid.Empty && id != viewerUserId)
            .Distinct()
            .ToArray();

        if (viewerUserId == Guid.Empty || distinctCounterparts.Length == 0)
        {
            return new Dictionary<Guid, int>();
        }

        return await dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.Status == ETransportStatus.Completed
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && ((t.TransportNeed.UserId == viewerUserId && distinctCounterparts.Contains(t.TransportOffer.UserId))
                            || (t.TransportOffer.UserId == viewerUserId && distinctCounterparts.Contains(t.TransportNeed.UserId))))
            .GroupBy(t => t.TransportNeed!.UserId == viewerUserId
                ? t.TransportOffer!.UserId
                : t.TransportNeed.UserId)
            .Select(g => new { CounterpartUserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CounterpartUserId, x => x.Count, cancellationToken);
    }

    public static async Task PopulateMatchCoTravelerHistoryAsync(
        AppDbContext dbContext,
        IReadOnlyList<TransportMatchModel> items,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0 || viewerUserId == Guid.Empty)
        {
            return;
        }

        var matchIds = items.Select(m => m.Id).Distinct().ToArray();
        var participants = await dbContext.Transports
            .AsNoTracking()
            .Where(t => matchIds.Contains(t.Id)
                        && t.TransportNeed != null
                        && t.TransportOffer != null)
            .Select(t => new
            {
                t.Id,
                NeedUserId = t.TransportNeed!.UserId,
                OfferUserId = t.TransportOffer!.UserId
            })
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var counterpartByMatchId = new Dictionary<Guid, Guid>(items.Count);
        foreach (var item in items)
        {
            if (!participants.TryGetValue(item.Id, out var p))
            {
                continue;
            }

            var counterpartId = p.NeedUserId == viewerUserId
                ? p.OfferUserId
                : p.OfferUserId == viewerUserId
                    ? p.NeedUserId
                    : Guid.Empty;
            if (counterpartId != Guid.Empty && counterpartId != viewerUserId)
            {
                counterpartByMatchId[item.Id] = counterpartId;
            }
        }

        if (counterpartByMatchId.Count == 0)
        {
            return;
        }

        var countsByCounterpart = await GetPriorCompletedRidesCountsAsync(
            dbContext,
            viewerUserId,
            counterpartByMatchId.Values.ToArray(),
            cancellationToken);

        foreach (var item in items)
        {
            if (counterpartByMatchId.TryGetValue(item.Id, out var counterpartId)
                && countsByCounterpart.TryGetValue(counterpartId, out var count))
            {
                item.PriorCompletedRidesWithViewer = count;
            }
        }
    }
}