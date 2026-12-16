using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class LocationRepository : BaseRepository<Location>, ILocationRepository
{
    public LocationRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<LocationModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ReadOnlyQueryable
            .Where(l => l.UserId == userId && !l.IsSnapshot);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<LocationModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(l => new LocationModel
            {
                Id = l.Id,
                Country = l.Country,
                Province = l.Province,
                City = l.City,
                Address = l.Address,
                Description = l.Description,
                Latitude = l.Coordinates != null ? (double?)l.Coordinates.Latitude : null,
                Longitude = l.Coordinates != null ? (double?)l.Coordinates.Longitude : null
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<LocationModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<LocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(l => l.Id == id && l.UserId == userId && !l.IsSnapshot)
            .Select(l => new LocationModel
            {
                Id = l.Id,
                Country = l.Country,
                Province = l.Province,
                City = l.City,
                Address = l.Address,
                Description = l.Description,
                Latitude = l.Coordinates != null ? (double?)l.Coordinates.Latitude : null,
                Longitude = l.Coordinates != null ? (double?)l.Coordinates.Longitude : null
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(l => l.Id == id && l.UserId == userId && !l.IsSnapshot, cancellationToken);
    }

    public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(l => l.Id == id && l.UserId == userId && !l.IsSnapshot, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(l => l.Id == id && l.UserId == userId && !l.IsSnapshot, cancellationToken);
    }

    public async Task LockForUpdateAsync(Location location, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Location\" WHERE \"Id\" = {location.Id} FOR UPDATE",
            cancellationToken);

        await DbContext.Entry(location).ReloadAsync(cancellationToken);
    }

    public async Task<bool> IsReferencedByAdOrBookingAsync(Guid locationId, CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryableFor<TransportNeed>()
                   .AnyAsync(tn => tn.StartLocationId == locationId || tn.DestinationLocationId == locationId, cancellationToken)
               || await ReadOnlyQueryableFor<TransportOffer>()
                   .AnyAsync(to => to.StartLocationId == locationId || to.DestinationLocationId == locationId, cancellationToken);
    }

    public async Task ReassignReferencesAsync(Guid fromLocationId, Guid toLocationId, CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var modifiedAtUtc = DateTime.UtcNow;

            await DbContext.Set<TransportNeed>()
                .Where(tn => !tn.IsDeleted && tn.StartLocationId == fromLocationId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(tn => tn.StartLocationId, toLocationId)
                        .SetProperty(tn => tn.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportNeed>()
                .Where(tn => !tn.IsDeleted && tn.DestinationLocationId == fromLocationId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(tn => tn.DestinationLocationId, toLocationId)
                        .SetProperty(tn => tn.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportOffer>()
                .Where(to => !to.IsDeleted && to.StartLocationId == fromLocationId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(to => to.StartLocationId, toLocationId)
                        .SetProperty(to => to.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportOffer>()
                .Where(to => !to.IsDeleted && to.DestinationLocationId == fromLocationId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(to => to.DestinationLocationId, toLocationId)
                        .SetProperty(to => to.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            return;
        }

        var needs = await QueryableFor<TransportNeed>()
            .Where(tn => tn.StartLocationId == fromLocationId || tn.DestinationLocationId == fromLocationId)
            .ToListAsync(cancellationToken);
        foreach (var need in needs)
        {
            if (need.StartLocationId == fromLocationId)
            {
                need.StartLocationId = toLocationId;
            }

            if (need.DestinationLocationId == fromLocationId)
            {
                need.DestinationLocationId = toLocationId;
            }
        }

        var offers = await QueryableFor<TransportOffer>()
            .Where(to => to.StartLocationId == fromLocationId || to.DestinationLocationId == fromLocationId)
            .ToListAsync(cancellationToken);
        foreach (var offer in offers)
        {
            if (offer.StartLocationId == fromLocationId)
            {
                offer.StartLocationId = toLocationId;
            }

            if (offer.DestinationLocationId == fromLocationId)
            {
                offer.DestinationLocationId = toLocationId;
            }
        }

        if (needs.Count > 0 || offers.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}