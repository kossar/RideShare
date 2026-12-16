using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly AppDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public UserRepository(AppDbContext dbContext, TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        var row = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId
                        && !u.IsDeleted
                        && (!u.LockoutEnabled || u.LockoutEnd == null || u.LockoutEnd <= nowOffset))
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.CreatedAt,
                u.EmailConfirmed,
                u.AvatarUrl,
                u.Bio,
                u.Chattiness,
                u.MusicPreference,
                u.SpokenLanguages
            })
            .FirstOrDefaultAsync(cancellationToken);

        return row == null
            ? null
            : new PublicUserBasicInfo(
                row.Id,
                row.FirstName,
                row.CreatedAt,
                row.EmailConfirmed,
                row.AvatarUrl,
                row.Bio,
                row.Chattiness,
                row.MusicPreference,
                TravelerProfileRules.ParseSpokenLanguages(row.SpokenLanguages));
    }

    public Task<bool> IsActiveAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        return _dbContext.Users
            .AsNoTracking()
            .AnyAsync(
                u => u.Id == userId
                     && !u.IsDeleted
                     && (!u.LockoutEnabled || u.LockoutEnd == null || u.LockoutEnd <= nowOffset),
                cancellationToken);
    }

    public Task<bool> IsEmailConfirmedAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => u.EmailConfirmed)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<DateTime?> GetNoShowCooldownUntilAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => u.NoShowCooldownUntilUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task SetNoShowCooldownUntilAsync(
        Guid userId,
        DateTime? cooldownUntilUtc,
        CancellationToken cancellationToken = default)
    {
        await LockUsersForUpdateAsync([userId], cancellationToken);

        var user = await _dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, cancellationToken);
        if (user == null)
        {
            return;
        }

        user.NoShowCooldownUntilUtc = cooldownUntilUtc;
        user.ModifiedAt = _timeProvider.GetUtcNow().UtcDateTime;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task LockUsersForUpdateAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (!_dbContext.Database.IsNpgsql() || userIds.Count == 0)
        {
            return;
        }

        var orderedIds = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        foreach (var userId in orderedIds)
        {
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"User\" WHERE \"Id\" = {userId} FOR UPDATE",
                cancellationToken);

            var trackedEntry = _dbContext.ChangeTracker.Entries<User>()
                .FirstOrDefault(e => e.Entity.Id == userId && e.State != EntityState.Added);
            if (trackedEntry != null)
            {
                await trackedEntry.ReloadAsync(cancellationToken);
            }
        }
    }
}