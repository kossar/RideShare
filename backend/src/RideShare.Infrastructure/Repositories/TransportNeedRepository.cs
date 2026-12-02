using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportNeedRepository : ITransportNeedRepository
{
    private readonly AppDbContext _dbContext;

    public TransportNeedRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<TransportNeed>> GetActiveAdsAsync(Guid? userId = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.TransportNeed
            .AsNoTracking()
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .Where(tn => !tn.IsDeleted && tn.StartAt > DateTime.UtcNow && tn.IsAd);

        if (userId.HasValue && userId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId == userId.Value);
        }

        return await query
            .OrderByDescending(tn => tn.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransportNeed>> GetLatestActiveAdsAsync(int count, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TransportNeed
            .AsNoTracking()
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .Where(tn => !tn.IsDeleted && tn.StartAt > DateTime.UtcNow && tn.IsAd)
            .OrderByDescending(tn => tn.CreatedAt)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    public async Task<TransportNeed?> GetByIdAsync(Guid id, Guid? userId = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.TransportNeed
            .AsNoTracking()
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .Where(tn => !tn.IsDeleted && tn.Id == id);

        if (userId.HasValue && userId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId == userId.Value);
        }

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TransportNeed
            .AsNoTracking()
            .AnyAsync(tn => !tn.IsDeleted && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public TransportNeed Add(TransportNeed transportNeed)
    {
        return _dbContext.TransportNeed.Add(transportNeed).Entity;
    }

    public void Update(TransportNeed transportNeed)
    {
        _dbContext.TransportNeed.Update(transportNeed);
    }

    public void Remove(TransportNeed transportNeed)
    {
        _dbContext.TransportNeed.Remove(transportNeed);
    }
}