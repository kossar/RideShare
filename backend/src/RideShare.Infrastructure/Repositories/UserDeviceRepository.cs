using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class UserDeviceRepository : BaseRepository<UserDevice>, IUserDeviceRepository
{
    public UserDeviceRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public void Detach(UserDevice device) => DbContext.Entry(device).State = EntityState.Detached;

    public async Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var normalized = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalized.Page, normalized.PageSize);
        var query = ReadOnlyQueryable.Where(d => d.UserId == userId);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<UserDeviceModel>(normalized.Page, normalized.PageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(d => d.LastSeenAt)
            .ThenByDescending(d => d.Id)
            .Skip(skip)
            .Take(normalized.PageSize)
            .Select(d => new UserDeviceModel
            {
                Id = d.Id,
                Platform = d.Platform.ToString(),
                DeviceName = d.DeviceName,
                Locale = d.Locale,
                LastSeenAt = d.LastSeenAt,
                CreatedAt = d.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<UserDeviceModel>
        {
            Items = items,
            Page = normalized.Page,
            PageSize = normalized.PageSize,
            TotalCount = totalCount
        };
    }

    public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
    }

    public Task<UserDevice?> GetActiveByPushTokenAsync(
        string pushToken,
        CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(d => d.PushToken == pushToken, cancellationToken);
    }

    public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(
        Guid userId,
        string pushToken,
        CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(
            d => d.UserId == userId && d.PushToken == pushToken,
            cancellationToken);
    }

    public async Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = DateTimeOffset.UtcNow;
        return await ReadOnlyQueryable
            .Where(d => d.UserId == userId
                && d.User != null
                && !d.User.IsDeleted
                && (!d.User.LockoutEnabled || d.User.LockoutEnd == null || d.User.LockoutEnd <= nowOffset))
            .OrderByDescending(d => d.LastSeenAt)
            .Select(d => new UserPushTarget(d.UserId, d.Platform.ToString(), d.PushToken, d.Locale))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return Array.Empty<UserPushTarget>();
        }

        var nowOffset = DateTimeOffset.UtcNow;
        return await ReadOnlyQueryable
            .Where(d => userIds.Contains(d.UserId)
                && d.User != null
                && !d.User.IsDeleted
                && (!d.User.LockoutEnabled || d.User.LockoutEnd == null || d.User.LockoutEnd <= nowOffset))
            .OrderByDescending(d => d.LastSeenAt)
            .Select(d => new UserPushTarget(d.UserId, d.Platform.ToString(), d.PushToken, d.Locale))
            .ToListAsync(cancellationToken);
    }

    public Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return SoftDeleteWhereAsync(
            d => !d.IsDeleted && d.UserId == userId,
            deletedAtUtc,
            cancellationToken);
    }

    public Task<int> SoftDeleteBySessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return SoftDeleteWhereAsync(
            d => !d.IsDeleted && d.UserId == userId && d.SessionFamilyId == sessionFamilyId,
            deletedAtUtc,
            cancellationToken);
    }

    public Task<int> SoftDeleteOtherSessionFamiliesAsync(
        Guid userId,
        Guid currentSessionFamilyId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return SoftDeleteWhereAsync(
            d => !d.IsDeleted
                 && d.UserId == userId
                 && (d.SessionFamilyId == null || d.SessionFamilyId != currentSessionFamilyId),
            deletedAtUtc,
            cancellationToken);
    }

    public Task<int> SoftDeleteByPushTokenAsync(
        string pushToken,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pushToken))
        {
            return Task.FromResult(0);
        }

        var normalizedToken = pushToken.Trim();
        return SoftDeleteWhereAsync(
            d => !d.IsDeleted && d.PushToken == normalizedToken,
            deletedAtUtc,
            cancellationToken);
    }

    private async Task<int> SoftDeleteWhereAsync(
        System.Linq.Expressions.Expression<Func<UserDevice, bool>> predicate,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(predicate)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(d => d.IsDeleted, true)
                        .SetProperty(d => d.DeletedAt, deletedAtUtc)
                        .SetProperty(d => d.ModifiedAt, deletedAtUtc),
                    cancellationToken);
        }

        var devices = await DbSet
            .Where(predicate)
            .ToListAsync(cancellationToken);

        foreach (var device in devices)
        {
            device.SoftDelete(deletedAtUtc);
        }

        return devices.Count;
    }
}