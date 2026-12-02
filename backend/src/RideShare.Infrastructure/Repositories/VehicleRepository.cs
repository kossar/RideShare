using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class VehicleRepository : IVehicleRepository
{
    private readonly AppDbContext _dbContext;

    public VehicleRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<PagedResult<VehicleModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Vehicle
            .AsNoTracking()
            .Where(v => !v.IsDeleted && v.UserId == userId);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(v => v.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(v => new VehicleModel
            {
                Id = v.Id,
                UserId = v.UserId,
                Make = v.Make,
                Model = v.Model,
                Number = v.Number
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleModel>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Vehicle
            .AsNoTracking()
            .Where(v => !v.IsDeleted && v.Id == id && v.UserId == userId)
            .Select(v => new VehicleModel
            {
                Id = v.Id,
                UserId = v.UserId,
                Make = v.Make,
                Model = v.Model,
                Number = v.Number
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Vehicle
            .FirstOrDefaultAsync(v => !v.IsDeleted && v.Id == id && v.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Vehicle
            .AsNoTracking()
            .AnyAsync(v => !v.IsDeleted && v.Id == id && v.UserId == userId, cancellationToken);
    }

    public Vehicle Add(Vehicle vehicle) => _dbContext.Vehicle.Add(vehicle).Entity;

    public void Update(Vehicle vehicle) => _dbContext.Vehicle.Update(vehicle);

    public void Remove(Vehicle vehicle) => _dbContext.Vehicle.Remove(vehicle);
}