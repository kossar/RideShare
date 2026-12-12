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

    private sealed record ReliabilityTransportRow(
        Guid SubmitterUserId,
        Guid NeedUserId,
        Guid OfferUserId,
        ETransportStatus Status,
        DateTime StartAt,
        DateTime CreatedAt,
        DateTime? RespondedAt,
        bool WasAccepted,
        Guid? CancelledByUserId,
        DateTime? CancelledAt,
        bool IsLateCancellation,
        Guid? NoShowReportedByUserId,
        bool IsDisputedNoShow);

    private sealed class UserAccumulator
    {
        public int DriverCompletedCount { get; set; }
        public int PassengerCompletedCount { get; set; }
        public int TotalCompletedCount { get; set; }
        public int AllTimeAcceptedCancellations { get; set; }
        public int RollingAcceptedCancellations { get; set; }
        public int RollingLateCancellations { get; set; }
        public int NoShowsAgainst { get; set; }
        public List<double> ResponseMinutes { get; } = new();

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
                ComputeMedianMinutes(ResponseMinutes));
        }

        private static int? ComputeMedianMinutes(List<double> values)
        {
            if (values.Count == 0)
            {
                return null;
            }

            values.Sort();
            var mid = values.Count / 2;
            var median = values.Count % 2 == 1
                ? values[mid]
                : (values[mid - 1] + values[mid]) / 2.0;

            return (int)Math.Round(median, MidpointRounding.AwayFromZero);
        }
    }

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

        var targetSet = distinctIds.ToHashSet();
        var rollingCutoff = utcNow.AddDays(-RollingCancellationDays);

        var rows = await dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (distinctIds.Contains(t.TransportNeed.UserId)
                            || distinctIds.Contains(t.TransportOffer.UserId)
                            || (t.CancelledByUserId != null && distinctIds.Contains(t.CancelledByUserId.Value)))
                        && (t.Status == ETransportStatus.Completed
                            || t.Status == ETransportStatus.Accepted
                            || t.Status == ETransportStatus.NoShow
                            || (t.Status == ETransportStatus.Cancelled
                                && t.CancelledByUserId != null
                                && (t.WasAccepted || t.IsLateCancellation))
                            || t.RespondedAt != null))
            .Select(t => new ReliabilityTransportRow(
                t.UserId,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.Status,
                t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt,
                t.CreatedAt,
                t.RespondedAt,
                t.WasAccepted,
                t.CancelledByUserId,
                t.CancelledAt,
                t.IsLateCancellation,
                t.NoShowReportedByUserId,
                t.Status == ETransportStatus.NoShow
                    && t.Reports != null
                    && t.Reports.Any(r =>
                        !r.IsDeleted
                        && r.Category == EReportCategory.NoShow
                        && r.Status == EReportStatus.Open
                        && r.DisputedAt != null)))
            .ToListAsync(cancellationToken);

        var accumulators = distinctIds.ToDictionary(id => id, _ => new UserAccumulator());

        foreach (var row in rows)
        {
            var isCompleted = row.Status == ETransportStatus.Completed
                || (row.Status == ETransportStatus.Accepted && row.StartAt <= utcNow);

            if (isCompleted)
            {
                if (targetSet.Contains(row.OfferUserId))
                {
                    var driverAcc = accumulators[row.OfferUserId];
                    driverAcc.DriverCompletedCount++;
                    driverAcc.TotalCompletedCount++;
                }

                if (targetSet.Contains(row.NeedUserId))
                {
                    var passengerAcc = accumulators[row.NeedUserId];
                    passengerAcc.PassengerCompletedCount++;
                    if (row.NeedUserId != row.OfferUserId)
                    {
                        passengerAcc.TotalCompletedCount++;
                    }
                }
            }

            if (row.Status == ETransportStatus.Cancelled
                && row.CancelledByUserId.HasValue
                && targetSet.Contains(row.CancelledByUserId.Value)
                && (row.WasAccepted || row.IsLateCancellation))
            {
                var cancelAcc = accumulators[row.CancelledByUserId.Value];
                cancelAcc.AllTimeAcceptedCancellations++;

                if (row.CancelledAt.HasValue && row.CancelledAt.Value >= rollingCutoff)
                {
                    cancelAcc.RollingAcceptedCancellations++;
                    if (row.IsLateCancellation)
                    {
                        cancelAcc.RollingLateCancellations++;
                    }
                }
            }

            if (row.Status == ETransportStatus.NoShow && row.NoShowReportedByUserId.HasValue && !row.IsDisputedNoShow)
            {
                if (targetSet.Contains(row.NeedUserId) && row.NoShowReportedByUserId.Value != row.NeedUserId)
                {
                    accumulators[row.NeedUserId].NoShowsAgainst++;
                }

                if (row.OfferUserId != row.NeedUserId
                    && targetSet.Contains(row.OfferUserId)
                    && row.NoShowReportedByUserId.Value != row.OfferUserId)
                {
                    accumulators[row.OfferUserId].NoShowsAgainst++;
                }
            }

            if (row.RespondedAt.HasValue)
            {
                var deciderUserId = row.SubmitterUserId == row.OfferUserId
                    ? row.NeedUserId
                    : row.OfferUserId;

                if (deciderUserId != row.SubmitterUserId && targetSet.Contains(deciderUserId))
                {
                    var latencyMinutes = Math.Max(0.0, (row.RespondedAt.Value - row.CreatedAt).TotalMinutes);
                    accumulators[deciderUserId].ResponseMinutes.Add(latencyMinutes);
                }
            }
        }

        return accumulators.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToMetrics());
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

        var metricsByUser = await GetMetricsForUsersAsync(
            dbContext,
            adIdToPosterUserId.Values.Distinct().ToList(),
            utcNow,
            cancellationToken);

        foreach (var item in items)
        {
            if (adIdToPosterUserId.TryGetValue(item.Id, out var posterUserId)
                && metricsByUser.TryGetValue(posterUserId, out var metrics))
            {
                UserReliabilityMapper.Apply(item, metrics);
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

        foreach (var item in items)
        {
            if (item.Submitter != null && metricsByUser.TryGetValue(item.SubmitterUserId, out var metrics))
            {
                UserReliabilityMapper.Apply(item.Submitter, metrics);
            }
        }
    }
}