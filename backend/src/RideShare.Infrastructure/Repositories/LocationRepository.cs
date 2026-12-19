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
            .ThenByDescending(l => l.Id)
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

        await ReloadTrackedEntityAsync(location, cancellationToken);
    }

    public async Task<bool> IsReferencedByAdOrBookingAsync(Guid entityId, CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryableFor<TransportNeed>()
                   .AnyAsync(tn => tn.StartLocationId == entityId || tn.DestinationLocationId == entityId, cancellationToken)
               || await ReadOnlyQueryableFor<TransportOffer>()
                   .AnyAsync(to => to.StartLocationId == entityId || to.DestinationLocationId == entityId, cancellationToken);
    }

    public async Task ReassignReferencesAsync(Guid fromId, Guid toId, CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var modifiedAtUtc = DateTime.UtcNow;

            await DbContext.Set<TransportNeed>()
                .Where(tn => !tn.IsDeleted && tn.StartLocationId == fromId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(tn => tn.StartLocationId, toId)
                        .SetProperty(tn => tn.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportNeed>()
                .Where(tn => !tn.IsDeleted && tn.DestinationLocationId == fromId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(tn => tn.DestinationLocationId, toId)
                        .SetProperty(tn => tn.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportOffer>()
                .Where(to => !to.IsDeleted && to.StartLocationId == fromId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(to => to.StartLocationId, toId)
                        .SetProperty(to => to.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            await DbContext.Set<TransportOffer>()
                .Where(to => !to.IsDeleted && to.DestinationLocationId == fromId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(to => to.DestinationLocationId, toId)
                        .SetProperty(to => to.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            return;
        }

        var needs = await QueryableFor<TransportNeed>()
            .Where(tn => tn.StartLocationId == fromId || tn.DestinationLocationId == fromId)
            .ToListAsync(cancellationToken);
        foreach (var need in needs)
        {
            if (need.StartLocationId == fromId)
            {
                need.StartLocationId = toId;
            }

            if (need.DestinationLocationId == fromId)
            {
                need.DestinationLocationId = toId;
            }
        }

        var offers = await QueryableFor<TransportOffer>()
            .Where(to => to.StartLocationId == fromId || to.DestinationLocationId == fromId)
            .ToListAsync(cancellationToken);
        foreach (var offer in offers)
        {
            if (offer.StartLocationId == fromId)
            {
                offer.StartLocationId = toId;
            }

            if (offer.DestinationLocationId == fromId)
            {
                offer.DestinationLocationId = toId;
            }
        }

        if (needs.Count > 0 || offers.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}