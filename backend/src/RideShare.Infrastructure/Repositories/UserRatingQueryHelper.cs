using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Review;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

internal static class UserRatingQueryHelper
{
    internal sealed record UserRatingStatsRow(
        Guid UserId,
        int TotalCount,
        int TotalSum,
        int DriverCount,
        int DriverSum,
        int PassengerCount,
        int PassengerSum)
    {
        public UserRatingStats ToStats() =>
            new(
                TotalCount > 0 ? Math.Round((double)TotalSum / TotalCount, 1) : null,
                TotalCount,
                DriverCount > 0 ? Math.Round((double)DriverSum / DriverCount, 1) : null,
                DriverCount,
                PassengerCount > 0 ? Math.Round((double)PassengerSum / PassengerCount, 1) : null,
                PassengerCount);
    }

    internal static IQueryable<UserRatingStatsRow> BuildRoleSplitStatsQuery(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds) =>
        dbContext.Reviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted
                        && r.IsPublished
                        && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)
                        && userIds.Contains(r.RevieweeId))
            .Select(r => new
            {
                r.RevieweeId,
                r.Rating,
                IsDriver = r.Transport != null
                           && r.Transport.TransportOffer != null
                           && r.Transport.TransportOffer.UserId == r.RevieweeId,
                IsPassenger = !(r.Transport != null
                                && r.Transport.TransportOffer != null
                                && r.Transport.TransportOffer.UserId == r.RevieweeId)
                              && r.Transport != null
                              && r.Transport.TransportNeed != null
                              && r.Transport.TransportNeed.UserId == r.RevieweeId
            })
            .GroupBy(x => x.RevieweeId)
            .Select(g => new UserRatingStatsRow(
                g.Key,
                g.Count(),
                g.Sum(x => x.Rating),
                g.Sum(x => x.IsDriver ? 1 : 0),
                g.Sum(x => x.IsDriver ? x.Rating : 0),
                g.Sum(x => x.IsPassenger ? 1 : 0),
                g.Sum(x => x.IsPassenger ? x.Rating : 0)));

    public static async Task<IReadOnlyDictionary<Guid, UserRatingStats>> GetStatsForUsersAsync(
        AppDbContext dbContext,
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0)
        {
            return new Dictionary<Guid, UserRatingStats>();
        }

        var rows = await BuildRoleSplitStatsQuery(dbContext, distinctIds)
            .ToListAsync(cancellationToken);

        var result = distinctIds.ToDictionary(id => id, _ => UserRatingStats.Empty);
        foreach (var row in rows)
        {
            result[row.UserId] = row.ToStats();
        }

        return result;
    }
}