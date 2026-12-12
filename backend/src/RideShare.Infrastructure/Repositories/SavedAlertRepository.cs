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
        var snapshots = await GetPagedSnapshotsByUserAsync(userId, page, pageSize, cancellationToken);
        return new PagedResult<SavedAlertModel>
        {
            Items = snapshots.Items.Select(s => s.Model).ToList(),
            Page = snapshots.Page,
            PageSize = snapshots.PageSize,
            TotalCount = snapshots.TotalCount
        };
    }

    public async Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(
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
            return PaginationParams.EmptyResult<SavedAlertSnapshot>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(a => new SavedAlertSnapshot(
                new SavedAlertModel
                {
                    Id = a.Id,
                    AdType = a.AdType.ToString(),
                    OriginCity = a.OriginCity,
                    DestinationCity = a.DestinationCity,
                    FromDate = a.FromDate,
                    ToDate = a.ToDate,
                    MaxPrice = a.MaxPrice,
                    MinSeats = a.MinSeats,
                    LuggageSize = a.LuggageSize == null
                        ? null
                        : a.LuggageSize == ELuggageSize.None
                            ? nameof(ELuggageSize.None)
                            : a.LuggageSize == ELuggageSize.Small
                                ? nameof(ELuggageSize.Small)
                                : a.LuggageSize == ELuggageSize.Medium
                                    ? nameof(ELuggageSize.Medium)
                                    : nameof(ELuggageSize.Large),
                    PetsAllowed = a.PetsAllowed,
                    SmokingAllowed = a.SmokingAllowed,
                    FlexiblePickup = a.FlexiblePickup,
                    IsActive = a.IsActive,
                    CreatedAt = a.CreatedAt
                },
                a.IsToDateWholeDay))
            .ToListAsync(cancellationToken);

        return new PagedResult<SavedAlertSnapshot>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public async Task<SavedAlertModel?> GetDtoByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await GetSnapshotByIdAsync(id, userId, cancellationToken);
        return snapshot?.Model;
    }

    public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(a => a.Id == id && a.UserId == userId)
            .Select(a => new SavedAlertSnapshot(
                new SavedAlertModel
                {
                    Id = a.Id,
                    AdType = a.AdType.ToString(),
                    OriginCity = a.OriginCity,
                    DestinationCity = a.DestinationCity,
                    FromDate = a.FromDate,
                    ToDate = a.ToDate,
                    MaxPrice = a.MaxPrice,
                    MinSeats = a.MinSeats,
                    LuggageSize = a.LuggageSize == null
                        ? null
                        : a.LuggageSize == ELuggageSize.None
                            ? nameof(ELuggageSize.None)
                            : a.LuggageSize == ELuggageSize.Small
                                ? nameof(ELuggageSize.Small)
                                : a.LuggageSize == ELuggageSize.Medium
                                    ? nameof(ELuggageSize.Medium)
                                    : nameof(ELuggageSize.Large),
                    PetsAllowed = a.PetsAllowed,
                    SmokingAllowed = a.SmokingAllowed,
                    FlexiblePickup = a.FlexiblePickup,
                    IsActive = a.IsActive,
                    CreatedAt = a.CreatedAt
                },
                a.IsToDateWholeDay))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<SavedAlert?> GetByIdForUpdateAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, cancellationToken);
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
        ELuggageSize? luggageSize = null,
        bool? petsAllowed = null,
        bool? smokingAllowed = null,
        bool? flexiblePickup = null,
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

        if (luggageSize.HasValue)
        {
            var adLuggage = luggageSize.Value;
            if (targetAdType == EAlertAdType.Offer)
            {
                query = query.Where(a => a.LuggageSize == null || a.LuggageSize <= adLuggage);
            }
            else
            {
                query = query.Where(a => a.LuggageSize == null || a.LuggageSize == adLuggage);
            }
        }
        else
        {
            query = query.Where(a => a.LuggageSize == null);
        }

        if (petsAllowed.HasValue)
        {
            var adPets = petsAllowed.Value;
            query = query.Where(a => a.PetsAllowed == null || a.PetsAllowed == adPets);
        }
        else
        {
            query = query.Where(a => a.PetsAllowed == null);
        }

        if (smokingAllowed.HasValue)
        {
            var adSmoking = smokingAllowed.Value;
            query = query.Where(a => a.SmokingAllowed == null || a.SmokingAllowed == adSmoking);
        }
        else
        {
            query = query.Where(a => a.SmokingAllowed == null);
        }

        if (flexiblePickup.HasValue)
        {
            var adFlexible = flexiblePickup.Value;
            query = query.Where(a => a.FlexiblePickup == null || a.FlexiblePickup == adFlexible);
        }
        else
        {
            query = query.Where(a => a.FlexiblePickup == null);
        }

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
                a.User.PreferredLocale,
                a.LuggageSize,
                a.PetsAllowed,
                a.SmokingAllowed,
                a.FlexiblePickup))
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