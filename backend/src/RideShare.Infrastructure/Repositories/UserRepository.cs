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
}