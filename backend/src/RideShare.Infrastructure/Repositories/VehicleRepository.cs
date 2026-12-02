using Microsoft.EntityFrameworkCore;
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

    public async Task<IReadOnlyList<Vehicle>> GetAllByUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Vehicle
            .AsNoTracking()
            .Where(v => !v.IsDeleted && v.UserId == userId)
            .ToListAsync(cancellationToken);
    }

    public async Task<Vehicle?> GetByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Vehicle
            .AsNoTracking()
            .FirstOrDefaultAsync(v => !v.IsDeleted && v.Id == id && v.UserId == userId, cancellationToken);
    }

    public async Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Vehicle
            .AsNoTracking()
            .AnyAsync(v => !v.IsDeleted && v.Id == id && v.UserId == userId, cancellationToken);
    }

    public Vehicle Add(Vehicle vehicle)
    {
        return _dbContext.Vehicle.Add(vehicle).Entity;
    }

    public void Update(Vehicle vehicle)
    {
        _dbContext.Vehicle.Update(vehicle);
    }

    public void Remove(Vehicle vehicle)
    {
        _dbContext.Vehicle.Remove(vehicle);
    }
}