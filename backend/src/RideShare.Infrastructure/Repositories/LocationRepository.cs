using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class LocationRepository : ILocationRepository
{
    private readonly AppDbContext _dbContext;

    public LocationRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<Location>> GetAllByUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Location
            .AsNoTracking()
            .Where(l => !l.IsDeleted && l.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<Location?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Location
            .AsNoTracking()
            .FirstOrDefaultAsync(l => !l.IsDeleted && l.Id == id && l.UserId == userId, cancellationToken);
    }

    public async Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Location
            .AsNoTracking()
            .AnyAsync(l => !l.IsDeleted && l.Id == id && l.UserId == userId, cancellationToken);
    }

    public Location Add(Location location)
    {
        return _dbContext.Location.Add(location).Entity;
    }

    public void Update(Location location)
    {
        _dbContext.Location.Update(location);
    }

    public void Remove(Location location)
    {
        _dbContext.Location.Remove(location);
    }
}