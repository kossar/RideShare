using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly AppDbContext _dbContext;

    public UserRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => new PublicUserBasicInfo(
                u.Id,
                u.FirstName,
                u.CreatedAt,
                u.EmailConfirmed))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> IsActiveAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = DateTimeOffset.UtcNow;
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
        var user = await _dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == userId && !u.IsDeleted, cancellationToken);
        if (user == null)
        {
            return;
        }

        user.NoShowCooldownUntilUtc = cooldownUntilUtc;
        user.ModifiedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}