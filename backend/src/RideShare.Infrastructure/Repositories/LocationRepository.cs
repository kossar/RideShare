using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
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

    public async Task<PagedResult<CreateUpdateLocationModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Location
            .AsNoTracking()
            .Where(l => !l.IsDeleted && l.UserId == userId);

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
        return _dbContext.Location
            .AsNoTracking()
            .Where(l => !l.IsDeleted && l.Id == id && l.UserId == userId)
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

    public Task<Location?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Location
            .FirstOrDefaultAsync(l => !l.IsDeleted && l.Id == id && l.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Location
            .AsNoTracking()
            .AnyAsync(l => !l.IsDeleted && l.Id == id && l.UserId == userId, cancellationToken);
    }

    public Location Add(Location location) => _dbContext.Location.Add(location).Entity;

    public void Update(Location location) => _dbContext.Location.Update(location);

    public void Remove(Location location) => _dbContext.Location.Remove(location);
}