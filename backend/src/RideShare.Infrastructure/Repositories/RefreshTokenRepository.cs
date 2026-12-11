using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class RefreshTokenRepository : BaseRepository<RefreshToken>, IRefreshTokenRepository
{
    public RefreshTokenRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
    }

    public Task<RefreshToken?> GetByTokenHashReadOnlyAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);
    }

    public async Task<bool> TryMarkRotatedAsync(
        Guid id,
        DateTime revokedAtUtc,
        string replacedByTokenHash,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var updated = await DbSet
                .Where(t => t.Id == id && !t.IsDeleted && t.RevokedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.RevokedAt, revokedAtUtc)
                        .SetProperty(t => t.ReplacedByTokenHash, replacedByTokenHash)
                        .SetProperty(t => t.ModifiedAt, revokedAtUtc),
                    cancellationToken);
            return updated == 1;
        }

        var token = await Queryable.FirstOrDefaultAsync(t => t.Id == id && t.RevokedAt == null, cancellationToken);
        if (token == null)
        {
            return false;
        }

        token.RevokedAt = revokedAtUtc;
        token.ReplacedByTokenHash = replacedByTokenHash;
        return true;
    }

    public Task<RefreshToken?> GetActiveSessionByIdOrFamilyAsync(
        Guid id,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable.FirstOrDefaultAsync(
            t => t.UserId == userId
                 && (t.FamilyId == id || t.Id == id)
                 && t.RevokedAt == null
                 && t.ExpiresAt > utcNow,
            cancellationToken);
    }

    public Task<bool> IsSessionActiveAsync(
        Guid userId,
        Guid familyId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable.AnyAsync(
            t => t.UserId == userId
                 && t.FamilyId == familyId
                 && t.RevokedAt == null
                 && t.ExpiresAt > utcNow,
            cancellationToken);
    }

    public async Task<PagedResult<SessionModel>> GetActiveSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        DateTime utcNow,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var normalized = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalized.Page, normalized.PageSize);
        var query = ReadOnlyQueryable
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > utcNow);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<SessionModel>(normalized.Page, normalized.PageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip(skip)
            .Take(normalized.PageSize)
            .Select(t => new SessionModel
            {
                Id = t.FamilyId,
                DeviceName = t.DeviceName ?? "Unknown device",
                CreatedAt = t.CreatedAt,
                ExpiresAt = t.ExpiresAt,
                IsCurrent = currentSessionId.HasValue && t.FamilyId == currentSessionId.Value
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<SessionModel>
        {
            Items = items,
            Page = normalized.Page,
            PageSize = normalized.PageSize,
            TotalCount = totalCount
        };
    }

    public Task<int> RevokeFamilyAsync(
        Guid familyId,
        Guid userId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return RevokeWhereAsync(
            t => !t.IsDeleted && t.UserId == userId && t.FamilyId == familyId && t.RevokedAt == null,
            revokedAtUtc,
            cancellationToken);
    }

    public Task<int> RevokeOtherFamiliesAsync(
        Guid userId,
        Guid currentFamilyId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return RevokeWhereAsync(
            t => !t.IsDeleted && t.UserId == userId && t.FamilyId != currentFamilyId && t.RevokedAt == null,
            revokedAtUtc,
            cancellationToken);
    }

    public Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        return RevokeWhereAsync(
            t => !t.IsDeleted && t.UserId == userId && t.RevokedAt == null,
            revokedAtUtc,
            cancellationToken);
    }

    private async Task<int> RevokeWhereAsync(
        System.Linq.Expressions.Expression<Func<RefreshToken, bool>> predicate,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(predicate)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.RevokedAt, revokedAtUtc)
                        .SetProperty(t => t.ModifiedAt, revokedAtUtc),
                    cancellationToken);
        }

        var tokens = await DbSet.Where(predicate).ToListAsync(cancellationToken);
        foreach (var token in tokens)
        {
            token.RevokedAt = revokedAtUtc;
        }

        return tokens.Count;
    }
}