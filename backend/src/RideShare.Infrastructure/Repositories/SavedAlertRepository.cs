using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class SavedAlertRepository : BaseRepository<SavedAlert>, ISavedAlertRepository
{
    public SavedAlertRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ReadOnlyQueryable
            .Where(a => a.UserId == userId);

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<SavedAlertModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(a => new SavedAlertModel
            {
                Id = a.Id,
                AdType = a.AdType.ToString(),
                OriginCity = a.OriginCity,
                DestinationCity = a.DestinationCity,
                FromDate = a.FromDate,
                ToDate = a.ToDate,
                MaxPrice = a.MaxPrice,
                MinSeats = a.MinSeats,
                IsActive = a.IsActive,
                CreatedAt = a.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<SavedAlertModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<SavedAlertModel?> GetDtoByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(a => a.Id == id && a.UserId == userId)
            .Select(a => new SavedAlertModel
            {
                Id = a.Id,
                AdType = a.AdType.ToString(),
                OriginCity = a.OriginCity,
                DestinationCity = a.DestinationCity,
                FromDate = a.FromDate,
                ToDate = a.ToDate,
                MaxPrice = a.MaxPrice,
                MinSeats = a.MinSeats,
                IsActive = a.IsActive,
                CreatedAt = a.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<SavedAlert?> GetByIdForDeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, cancellationToken);
    }

    public Task<int> CountActiveByUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .CountAsync(a => a.UserId == userId && a.IsActive, cancellationToken);
    }

    public async Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(
        EAlertAdType targetAdType,
        Guid posterUserId,
        string originCity,
        string destinationCity,
        decimal price,
        int seatOrPersonCount,
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        CancellationToken cancellationToken = default)
    {
        var minDateFloor = minStartAtUtc.Date.AddDays(-2);

        var query = ReadOnlyQueryable
            .Where(a => a.IsActive
                        && a.UserId != posterUserId
                        && a.User != null
                        && !a.User.IsDeleted
                        && !DbContext.UserBlocks.Any(b =>
                            !b.IsDeleted
                            && ((b.BlockerId == posterUserId && b.BlockedUserId == a.UserId)
                                || (b.BlockerId == a.UserId && b.BlockedUserId == posterUserId)))
                        && (a.AdType == EAlertAdType.Any || a.AdType == targetAdType)
                        && (a.MaxPrice == null || a.MaxPrice >= price)
                        && (a.MinSeats == null || a.MinSeats <= seatOrPersonCount)
                        && (a.FromDate == null || a.FromDate <= maxStartAtUtc)
                        && (a.ToDate == null || a.ToDate >= minDateFloor));

        if (DbContext.Database.IsNpgsql())
        {
            query = query.Where(a =>
                (a.OriginCity == null || a.OriginCity == "" || EF.Functions.ILike(
                    originCity,
                    "%" + a.OriginCity.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%",
                    @"\"))
                && (a.DestinationCity == null || a.DestinationCity == "" || EF.Functions.ILike(
                    destinationCity,
                    "%" + a.DestinationCity.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%",
                    @"\")));
        }
        else
        {
            query = query.Where(a =>
                (string.IsNullOrEmpty(a.OriginCity) || originCity.Contains(a.OriginCity, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(a.DestinationCity) || destinationCity.Contains(a.DestinationCity, StringComparison.OrdinalIgnoreCase)));
        }

        return await query
            .OrderBy(a => a.CreatedAt)
            .Take(1000)
            .Select(a => new SavedAlertMatchCandidate(
                a.Id,
                a.UserId,
                a.User!.Email,
                (a.User.FirstName + " " + a.User.LastName).Trim(),
                a.OriginCity,
                a.DestinationCity,
                a.FromDate,
                a.ToDate,
                a.IsToDateWholeDay,
                a.User.PreferredLocale))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(a => !a.IsDeleted && a.UserId == userId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(a => a.IsDeleted, true)
                        .SetProperty(a => a.IsActive, false)
                        .SetProperty(a => a.DeletedAt, deletedAtUtc)
                        .SetProperty(a => a.ModifiedAt, deletedAtUtc),
                    cancellationToken);
        }

        var alerts = await Queryable
            .Where(a => a.UserId == userId)
            .ToListAsync(cancellationToken);

        foreach (var alert in alerts)
        {
            alert.IsDeleted = true;
            alert.IsActive = false;
            alert.DeletedAt = deletedAtUtc;
        }

        return alerts.Count;
    }
}