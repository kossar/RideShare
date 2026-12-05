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

    public async Task<PagedResult<CreateUpdateLocationModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(l => l.UserId == userId);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(l => l.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new CreateUpdateLocationModel
            {
                Id = l.Id,
                Country = l.Country,
                Province = l.Province,
                City = l.City,
                Address = l.Address,
                Description = l.Description,
                Latitude = l.Latitude,
                Longitude = l.Longitude
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<CreateUpdateLocationModel>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public Task<CreateUpdateLocationModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(l => l.Id == id && l.UserId == userId)
            .Select(l => new CreateUpdateLocationModel
            {
                Id = l.Id,
                Country = l.Country,
                Province = l.Province,
                City = l.City,
                Address = l.Address,
                Description = l.Description,
                Latitude = l.Latitude,
                Longitude = l.Longitude
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Location?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(l => l.Id == id && l.UserId == userId, cancellationToken);
    }

    public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(l => l.Id == id && l.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(l => l.Id == id && l.UserId == userId, cancellationToken);
    }
}