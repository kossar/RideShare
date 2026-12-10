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
            .Where(v => v.UserId == userId);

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
            .Where(v => v.Id == id && v.UserId == userId)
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

    public Task<Vehicle?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(v => v.Id == id && v.UserId == userId, cancellationToken);
    }

    public Task<Vehicle?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(v => v.Id == id && v.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(v => v.Id == id && v.UserId == userId, cancellationToken);
    }
}