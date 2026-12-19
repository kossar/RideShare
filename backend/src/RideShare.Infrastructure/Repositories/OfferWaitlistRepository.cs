using Microsoft.EntityFrameworkCore;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class OfferWaitlistRepository : BaseRepository<OfferWaitlistEntry>, IOfferWaitlistRepository
{
    private readonly TimeProvider _timeProvider;

    public OfferWaitlistRepository(AppDbContext dbContext, TimeProvider? timeProvider = null) : base(dbContext)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<OfferWaitlistEntry?> GetActiveEntryForUpdateAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(
                w => w.TransportOfferId == transportOfferId
                     && w.UserId == userId
                     && w.NotifiedAt == null,
                cancellationToken);
    }

    public Task<bool> HasActiveEntryAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                w => w.TransportOfferId == transportOfferId
                     && w.UserId == userId
                     && w.NotifiedAt == null,
                cancellationToken);
    }

    public async Task<IReadOnlyList<WaitlistNotificationRecipient>> ClaimEligibleEntriesForNotificationAsync(
        Guid transportOfferId,
        Guid offerOwnerUserId,
        IReadOnlyList<RouteStopInfo> orderedStops,
        int[] legRemainingSeats,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (legRemainingSeats.Length == 0)
        {
            return Array.Empty<WaitlistNotificationRecipient>();
        }

        var maxLegRemaining = legRemainingSeats.Max();
        if (maxLegRemaining <= 0)
        {
            return Array.Empty<WaitlistNotificationRecipient>();
        }

        var nowOffset = _timeProvider.GetUtcNow();
        var entries = await Queryable
            .Include(w => w.User)
            .Where(w => w.TransportOfferId == transportOfferId
                        && w.NotifiedAt == null
                        && w.RequestedSeats <= maxLegRemaining
                        && w.User != null
                        && !w.User.IsDeleted
                        && (!w.User.LockoutEnabled || w.User.LockoutEnd == null || w.User.LockoutEnd <= nowOffset)
                        && !DbContext.UserBlocks.Any(b =>
                            !b.IsDeleted
                            && ((b.BlockerId == offerOwnerUserId && b.BlockedUserId == w.UserId)
                                || (b.BlockerId == w.UserId && b.BlockedUserId == offerOwnerUserId))))
            .OrderBy(w => w.CreatedAt)
            .ThenBy(w => w.Id)
            .ToListAsync(cancellationToken);

        if (entries.Count == 0)
        {
            return Array.Empty<WaitlistNotificationRecipient>();
        }

        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var recipients = new List<WaitlistNotificationRecipient>(entries.Count);
        foreach (var entry in entries)
        {
            var (boardIndex, alightIndex) = MultiStopRouteHelper.ResolvePersistedSegmentBounds(
                orderedStops,
                entry.PickupStopId,
                entry.DropoffStopId);
            var segmentRemainingSeats = MultiStopRouteHelper.GetSegmentRemainingSeats(
                legRemainingSeats,
                boardIndex,
                alightIndex);
            if (entry.RequestedSeats > segmentRemainingSeats)
            {
                continue;
            }

            entry.MarkNotified(normalizedNow);
            var user = entry.User!;
            recipients.Add(new WaitlistNotificationRecipient(
                entry.UserId,
                user.Email,
                $"{user.FirstName} {user.LastName}".Trim(),
                user.PreferredLocale,
                entry.RequestedSeats,
                segmentRemainingSeats));
        }

        if (recipients.Count == 0)
        {
            return Array.Empty<WaitlistNotificationRecipient>();
        }

        await DbContext.SaveChangesAsync(cancellationToken);
        return recipients;
    }

    public async Task<int> SoftDeleteByOfferIdsAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var distinctIds = offerIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return 0;
        }

        var normalizedNow = DateTime.SpecifyKind(deletedAtUtc, DateTimeKind.Utc);
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(w => !w.IsDeleted && w.NotifiedAt == null && distinctIds.Contains(w.TransportOfferId))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(w => w.IsDeleted, true)
                        .SetProperty(w => w.DeletedAt, normalizedNow)
                        .SetProperty(w => w.ModifiedAt, normalizedNow),
                    cancellationToken);
        }

        var entries = await Queryable
            .Where(w => w.NotifiedAt == null && distinctIds.Contains(w.TransportOfferId))
            .ToListAsync(cancellationToken);

        foreach (var entry in entries)
        {
            entry.SoftDelete(normalizedNow);
        }

        return entries.Count;
    }

    public async Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return 0;
        }

        var normalizedNow = DateTime.SpecifyKind(deletedAtUtc, DateTimeKind.Utc);
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(w => !w.IsDeleted && w.NotifiedAt == null && w.UserId == userId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(w => w.IsDeleted, true)
                        .SetProperty(w => w.DeletedAt, normalizedNow)
                        .SetProperty(w => w.ModifiedAt, normalizedNow),
                    cancellationToken);
        }

        var entries = await Queryable
            .Where(w => w.NotifiedAt == null && w.UserId == userId)
            .ToListAsync(cancellationToken);

        foreach (var entry in entries)
        {
            entry.SoftDelete(normalizedNow);
        }

        return entries.Count;
    }

    public async Task<int> SoftDeleteBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (userAId == Guid.Empty || userBId == Guid.Empty)
        {
            return 0;
        }

        var normalizedNow = DateTime.SpecifyKind(deletedAtUtc, DateTimeKind.Utc);
        var entries = await Queryable
            .Where(w => w.NotifiedAt == null
                        && ((w.UserId == userAId && w.TransportOffer != null && w.TransportOffer.UserId == userBId)
                            || (w.UserId == userBId && w.TransportOffer != null && w.TransportOffer.UserId == userAId)))
            .OrderBy(w => w.Id)
            .ToListAsync(cancellationToken);

        foreach (var entry in entries)
        {
            entry.SoftDelete(normalizedNow);
        }

        return entries.Count;
    }
}