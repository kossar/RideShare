using Microsoft.EntityFrameworkCore;
using Npgsql;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class DepartureReminderLogRepository
    : BaseRepository<DepartureReminderLog>, IDepartureReminderLogRepository
{
    public DepartureReminderLogRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)>> GetSentKeysAsync(
        IReadOnlyCollection<Guid> transportIds,
        CancellationToken cancellationToken = default)
    {
        if (transportIds.Count == 0)
        {
            return [];
        }

        var rows = await ReadOnlyQueryable
            .Where(l => transportIds.Contains(l.TransportId))
            .Select(l => new
            {
                l.TransportId,
                l.UserId,
                l.LeadMinutes,
                l.ScheduledDepartureAtUtc
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => (
                r.TransportId,
                r.UserId,
                r.LeadMinutes,
                DateTime.SpecifyKind(r.ScheduledDepartureAtUtc, DateTimeKind.Utc)))
            .ToHashSet();
    }

    public async Task<HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>> GetSentTriageListingKeysAsync(
        IReadOnlyCollection<Guid> needIds,
        IReadOnlyCollection<Guid> offerIds,
        int triageLeadMinutes,
        CancellationToken cancellationToken = default)
    {
        if (needIds.Count == 0 && offerIds.Count == 0)
        {
            return [];
        }

        var rows = await ReadOnlyQueryable
            .Where(l => l.LeadMinutes == triageLeadMinutes
                        && l.Transport != null
                        && l.Transport.TransportNeed != null
                        && (
                            (needIds.Count > 0 && l.Transport.TransportNeed.IsAd && needIds.Contains(l.Transport.TransportNeedId))
                            || (offerIds.Count > 0 && !l.Transport.TransportNeed.IsAd && offerIds.Contains(l.Transport.TransportOfferId))
                        ))
            .Select(l => new
            {
                TargetAdId = l.Transport!.TransportNeed!.IsAd
                    ? l.Transport.TransportNeedId
                    : l.Transport.TransportOfferId,
                l.Transport.TransportNeed.IsAd,
                l.UserId,
                l.ScheduledDepartureAtUtc
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => (
                r.TargetAdId,
                r.IsAd,
                r.UserId,
                DateTime.SpecifyKind(r.ScheduledDepartureAtUtc, DateTimeKind.Utc)))
            .ToHashSet();
    }

    public async Task<bool> TryRecordSentAsync(
        DepartureReminderLog log,
        CancellationToken cancellationToken = default)
    {
        var scheduledUtc = DateTime.SpecifyKind(log.ScheduledDepartureAtUtc, DateTimeKind.Utc);
        log.ScheduledDepartureAtUtc = scheduledUtc;

        if (!DbContext.Database.IsRelational())
        {
            var exists = await ReadOnlyQueryable.AnyAsync(
                l => l.TransportId == log.TransportId
                     && l.UserId == log.UserId
                     && l.LeadMinutes == log.LeadMinutes
                     && l.ScheduledDepartureAtUtc == scheduledUtc,
                cancellationToken);
            if (exists)
            {
                return false;
            }
        }

        DbSet.Add(log);
        try
        {
            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            DbContext.Entry(log).State = EntityState.Detached;
            return false;
        }
    }

    public async Task DeleteByIdAsync(
        Guid logId,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            await DbSet
                .Where(l => l.Id == logId)
                .ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var entity = await DbSet.FirstOrDefaultAsync(l => l.Id == logId, cancellationToken);
        if (entity != null)
        {
            DbSet.Remove(entity);
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}