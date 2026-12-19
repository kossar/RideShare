using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class NotificationPreferenceRepository
    : BaseRepository<UserNotificationPreference>, INotificationPreferenceRepository
{
    public NotificationPreferenceRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await Queryable
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<NotificationChannelPreference> GetEffectivePreferenceAsync(
        Guid userId,
        ENotificationType type,
        CancellationToken cancellationToken = default)
    {
        var pref = await ReadOnlyQueryable
            .Where(p => p.UserId == userId && p.NotificationType == type)
            .Select(p => new NotificationChannelPreference(p.EmailEnabled, p.PushEnabled, p.InAppEnabled))
            .FirstOrDefaultAsync(cancellationToken);

        return pref ?? NotificationChannelPreference.Default;
    }

    public async Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(
        IReadOnlyCollection<Guid> userIds,
        ENotificationType type,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, NotificationChannelPreference>();
        }

        var rows = await ReadOnlyQueryable
            .Where(p => userIds.Contains(p.UserId) && p.NotificationType == type)
            .Select(p => new
            {
                p.UserId,
                Preference = new NotificationChannelPreference(p.EmailEnabled, p.PushEnabled, p.InAppEnabled)
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.UserId, r => r.Preference);
    }

    public async Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(p => !p.IsDeleted && p.UserId == userId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(p => p.IsDeleted, true)
                        .SetProperty(p => p.DeletedAt, deletedAtUtc)
                        .SetProperty(p => p.ModifiedAt, deletedAtUtc),
                    cancellationToken);
        }

        var items = await Queryable
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            item.SoftDelete(deletedAtUtc);
        }

        return items.Count;
    }

    public Task<string?> GetDepartureReminderMinutesRawAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return DbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => u.DepartureReminderMinutes)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task UpdateDepartureReminderMinutesRawAsync(
        Guid userId,
        string serializedMinutes,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            await DbContext.Users
                .Where(u => u.Id == userId && !u.IsDeleted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(u => u.DepartureReminderMinutes, serializedMinutes)
                        .SetProperty(u => u.ModifiedAt, modifiedAtUtc),
                    cancellationToken);
            return;
        }

        var user = await DbContext.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, cancellationToken);
        if (user != null)
        {
            user.DepartureReminderMinutes = serializedMinutes;
            user.ModifiedAt = modifiedAtUtc;
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}