using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class UserBlockRepository : BaseRepository<UserBlock>, IUserBlockRepository
{
    public UserBlockRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<BlockedUserModel>> GetPagedByBlockerAsync(
        Guid blockerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ReadOnlyQueryable
            .Where(b => b.BlockerId == blockerId
                        && b.BlockedUser != null
                        && !b.BlockedUser.IsDeleted);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<BlockedUserModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(b => new BlockedUserModel
            {
                Id = b.Id,
                BlockedUserId = b.BlockedUserId,
                FirstName = b.BlockedUser!.FirstName,
                LastName = b.BlockedUser.LastName,
                CreatedAt = b.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<BlockedUserModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<BlockedUserModel?> GetDtoByIdAsync(
        Guid id,
        Guid blockerId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(b => b.Id == id && b.BlockerId == blockerId && b.BlockedUser != null)
            .Select(b => new BlockedUserModel
            {
                Id = b.Id,
                BlockedUserId = b.BlockedUserId,
                FirstName = b.BlockedUser!.FirstName,
                LastName = b.BlockedUser.LastName,
                CreatedAt = b.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<UserBlock?> GetActiveBlockAsync(
        Guid blockerId,
        Guid targetId,
        CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(
                b => b.BlockerId == blockerId && (b.BlockedUserId == targetId || b.Id == targetId),
                cancellationToken);
    }

    public Task<bool> IsBlockedAsync(
        Guid blockerId,
        Guid blockedUserId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                b => b.BlockerId == blockerId && b.BlockedUserId == blockedUserId,
                cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(
        Guid actingUserId,
        IReadOnlyCollection<Guid> candidateUserIds,
        CancellationToken cancellationToken = default)
    {
        if (actingUserId == Guid.Empty || candidateUserIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var distinctCandidates = candidateUserIds
            .Where(id => id != Guid.Empty && id != actingUserId)
            .Distinct()
            .ToArray();
        if (distinctCandidates.Length == 0)
        {
            return new HashSet<Guid>();
        }

        var blockedPairs = await ReadOnlyQueryable
            .Where(b =>
                (b.BlockerId == actingUserId && distinctCandidates.Contains(b.BlockedUserId))
                || (b.BlockedUserId == actingUserId && distinctCandidates.Contains(b.BlockerId)))
            .Select(b => new { b.BlockerId, b.BlockedUserId })
            .ToListAsync(cancellationToken);

        var result = new HashSet<Guid>(blockedPairs.Count);
        foreach (var pair in blockedPairs)
        {
            result.Add(pair.BlockerId == actingUserId ? pair.BlockedUserId : pair.BlockerId);
        }

        return result;
    }

    public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return DbContext.Users
            .AsNoTracking()
            .AnyAsync(u => !u.IsDeleted && u.Id == userId, cancellationToken);
    }

    public async Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(b => !b.IsDeleted && (b.BlockerId == userId || b.BlockedUserId == userId))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(b => b.IsDeleted, true)
                        .SetProperty(b => b.DeletedAt, deletedAtUtc)
                        .SetProperty(b => b.ModifiedAt, deletedAtUtc),
                    cancellationToken);
        }

        var blocks = await Queryable
            .Where(b => b.BlockerId == userId || b.BlockedUserId == userId)
            .ToListAsync(cancellationToken);

        foreach (var block in blocks)
        {
            block.SoftDelete(deletedAtUtc);
        }

        return blocks.Count;
    }
}