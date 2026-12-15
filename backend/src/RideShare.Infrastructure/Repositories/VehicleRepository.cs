using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class VehicleRepository : BaseRepository<Vehicle>, IVehicleRepository
{
    public VehicleRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<VehicleModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ReadOnlyQueryable
            .Where(v => v.UserId == userId && !v.IsSnapshot);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<VehicleModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(v => v.CreatedAt)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(v => new VehicleModel
            {
                Id = v.Id,
                UserId = v.UserId,
                Make = v.Make,
                Model = v.Model,
                Color = v.Color,
                DefaultSeatCount = v.DefaultSeatCount,
                Number = v.Number
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<VehicleModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(v => v.Id == id && v.UserId == userId && !v.IsSnapshot)
            .Select(v => new VehicleModel
            {
                Id = v.Id,
                UserId = v.UserId,
                Make = v.Make,
                Model = v.Model,
                Color = v.Color,
                DefaultSeatCount = v.DefaultSeatCount,
                Number = v.Number
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(v => v.Id == id && v.UserId == userId && !v.IsSnapshot, cancellationToken);
    }

    public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(v => v.Id == id && v.UserId == userId && !v.IsSnapshot, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(v => v.Id == id && v.UserId == userId && !v.IsSnapshot, cancellationToken);
    }

    public async Task LockForUpdateAsync(Vehicle vehicle, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Vehicle\" WHERE \"Id\" = {vehicle.Id} FOR UPDATE",
            cancellationToken);

        await DbContext.Entry(vehicle).ReloadAsync(cancellationToken);
    }

    public Task<bool> IsReferencedByAdOrBookingAsync(Guid vehicleId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryableFor<TransportOffer>()
            .AnyAsync(to => to.VehicleId == vehicleId, cancellationToken);
    }

    public async Task ReassignReferencesAsync(Guid fromVehicleId, Guid toVehicleId, CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var modifiedAtUtc = DateTime.UtcNow;

            await DbContext.Set<TransportOffer>()
                .Where(to => !to.IsDeleted && to.VehicleId == fromVehicleId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(to => to.VehicleId, toVehicleId)
                        .SetProperty(to => to.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

            return;
        }

        var offers = await QueryableFor<TransportOffer>()
            .Where(to => to.VehicleId == fromVehicleId)
            .ToListAsync(cancellationToken);
        foreach (var offer in offers)
        {
            offer.VehicleId = toVehicleId;
        }

        if (offers.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }
    }
}