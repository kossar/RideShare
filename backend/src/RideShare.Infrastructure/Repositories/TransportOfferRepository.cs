using Microsoft.EntityFrameworkCore;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportOfferRepository : ITransportOfferRepository
{
    private readonly AppDbContext _dbContext;

    public TransportOfferRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<TransportOffer>> GetActiveAdsAsync(Guid? userId = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.TransportOffer
            .AsNoTracking()
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .Where(to => !to.IsDeleted && to.StartAt > DateTime.UtcNow && to.IsAd);

        if (userId.HasValue && userId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId == userId.Value);
        }

        return await query
            .OrderByDescending(to => to.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransportOffer>> GetLatestActiveAdsAsync(int count, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TransportOffer
            .AsNoTracking()
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .Where(to => !to.IsDeleted && to.StartAt > DateTime.UtcNow && to.IsAd)
            .OrderByDescending(to => to.CreatedAt)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    public async Task<TransportOffer?> GetByIdAsync(Guid id, Guid? userId = null, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.TransportOffer
            .AsNoTracking()
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .Where(to => !to.IsDeleted && to.Id == id);

        if (userId.HasValue && userId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId == userId.Value);
        }

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.TransportOffer
            .AsNoTracking()
            .AnyAsync(to => !to.IsDeleted && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public TransportOffer Add(TransportOffer transportOffer)
    {
        return _dbContext.TransportOffer.Add(transportOffer).Entity;
    }

    public void Update(TransportOffer transportOffer)
    {
        _dbContext.TransportOffer.Update(transportOffer);
    }

    public void Remove(TransportOffer transportOffer)
    {
        _dbContext.TransportOffer.Remove(transportOffer);
    }
}