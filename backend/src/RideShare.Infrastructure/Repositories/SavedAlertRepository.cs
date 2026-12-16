using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class SavedAlertRepository : BaseRepository<SavedAlert>, ISavedAlertRepository
{
    private readonly TimeProvider _timeProvider;

    public SavedAlertRepository(AppDbContext dbContext, TimeProvider? timeProvider = null) : base(dbContext)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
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
        IReadOnlyList<RouteStopInfo>? stopLocations = null,
        CancellationToken cancellationToken = default)
    {
        var orderedStops = stopLocations?
            .OrderBy(s => s.OrderIndex)
            .ToList() ?? [];
        var hasStops = orderedStops.Count > 0;

        var minStopOffsetMinutes = hasStops
            ? orderedStops
                .Where(s => s.EstimatedOffsetMinutes.HasValue)
                .Select(s => Math.Min(0, s.EstimatedOffsetMinutes!.Value))
                .DefaultIfEmpty(0)
                .Min()
            : 0;
        var maxStopOffsetMinutes = hasStops
            ? orderedStops
                .Where(s => s.EstimatedOffsetMinutes.HasValue)
                .Select(s => Math.Max(0, s.EstimatedOffsetMinutes!.Value))
                .DefaultIfEmpty(0)
                .Max()
            : 0;

        var minDateFloor = minStartAtUtc.AddMinutes(minStopOffsetMinutes).Date.AddDays(-2);
        var effectiveMaxStartAtUtc = maxStartAtUtc.AddMinutes(maxStopOffsetMinutes);
        var nowOffset = _timeProvider.GetUtcNow();

        var query = ReadOnlyQueryable
            .Where(a => a.IsActive
                        && a.UserId != posterUserId
                        && a.User != null
                        && !a.User.IsDeleted
                        && (!a.User.LockoutEnabled || a.User.LockoutEnd == null || a.User.LockoutEnd <= nowOffset)
                        && !DbContext.UserBlocks.Any(b =>
                            !b.IsDeleted
                            && ((b.BlockerId == posterUserId && b.BlockedUserId == a.UserId)
                                || (b.BlockerId == a.UserId && b.BlockedUserId == posterUserId)))
                        && (a.AdType == EAlertAdType.Any || a.AdType == targetAdType)
                        && (a.MinSeats == null || a.MinSeats <= seatOrPersonCount)
                        && (a.FromDate == null || a.FromDate <= effectiveMaxStartAtUtc)
                        && (a.ToDate == null || a.ToDate >= minDateFloor));

        if (!hasStops)
        {
            query = query.Where(a => a.MaxPrice == null || a.MaxPrice >= price);
        }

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

        var isNpgsql = DbContext.Database.IsNpgsql();
        if (hasStops)
        {
            var orderedCities = new List<string>(orderedStops.Count + 2) { originCity.Trim() };
            orderedCities.AddRange(orderedStops.Select(s => s.City.Trim()));
            orderedCities.Add(destinationCity.Trim());
            query = query.Where(BuildOrderedRouteCityPredicate(orderedCities, isNpgsql));
        }
        else if (isNpgsql)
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
                a.FlexiblePickup,
                a.MaxPrice))
            .ToListAsync(cancellationToken);
    }

    private static Expression<Func<SavedAlert, bool>> BuildOrderedRouteCityPredicate(
        List<string> orderedCities,
        bool isNpgsql)
    {
        var param = Expression.Parameter(typeof(SavedAlert), "a");
        var lastIndex = orderedCities.Count - 1;

        Expression Rebind(Expression<Func<SavedAlert, bool>> expr) =>
            ParameterReplacer.Replace(expr.Body, expr.Parameters[0], param);

        var originEmpty = Rebind(a => a.OriginCity == null || a.OriginCity == "");
        var destEmpty = Rebind(a => a.DestinationCity == null || a.DestinationCity == "");

        var boardExprs = new Expression[lastIndex];
        for (var b = 0; b < lastIndex; b++)
        {
            boardExprs[b] = Rebind(BuildBoardMatchExpression(orderedCities[b], isNpgsql));
        }

        var alightExprs = new Expression[orderedCities.Count];
        for (var i = 1; i <= lastIndex; i++)
        {
            alightExprs[i] = Rebind(BuildAlightMatchExpression(orderedCities[i], isNpgsql));
        }

        var anyAlightFrom = new Expression[orderedCities.Count];
        anyAlightFrom[lastIndex] = alightExprs[lastIndex];
        for (var i = lastIndex - 1; i >= 1; i--)
        {
            anyAlightFrom[i] = Expression.OrElse(alightExprs[i], anyAlightFrom[i + 1]);
        }

        Expression? bothMatch = null;
        Expression? anyBoard = null;
        for (var b = 0; b < lastIndex; b++)
        {
            var term = Expression.AndAlso(boardExprs[b], anyAlightFrom[b + 1]);
            bothMatch = bothMatch == null ? term : Expression.OrElse(bothMatch, term);
            anyBoard = anyBoard == null ? boardExprs[b] : Expression.OrElse(anyBoard, boardExprs[b]);
        }

        var originOnlyMatch = Expression.AndAlso(destEmpty, anyBoard!);
        var destOnlyMatch = Expression.AndAlso(originEmpty, anyAlightFrom[1]);
        var neitherMatch = Expression.AndAlso(originEmpty, destEmpty);

        var combined = Expression.OrElse(
            Expression.OrElse(bothMatch!, originOnlyMatch),
            Expression.OrElse(destOnlyMatch, neitherMatch));

        return Expression.Lambda<Func<SavedAlert, bool>>(combined, param);
    }

    private static Expression<Func<SavedAlert, bool>> BuildBoardMatchExpression(string city, bool isNpgsql) =>
        isNpgsql
            ? a => a.OriginCity != null && a.OriginCity != "" && EF.Functions.ILike(
                city,
                "%" + a.OriginCity.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%",
                @"\")
            : a => !string.IsNullOrEmpty(a.OriginCity)
                   && city.Contains(a.OriginCity, StringComparison.OrdinalIgnoreCase);

    private static Expression<Func<SavedAlert, bool>> BuildAlightMatchExpression(string city, bool isNpgsql) =>
        isNpgsql
            ? a => a.DestinationCity != null && a.DestinationCity != "" && EF.Functions.ILike(
                city,
                "%" + a.DestinationCity.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%",
                @"\")
            : a => !string.IsNullOrEmpty(a.DestinationCity)
                   && city.Contains(a.DestinationCity, StringComparison.OrdinalIgnoreCase);

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        public static Expression Replace(Expression body, ParameterExpression source, ParameterExpression target) =>
            new ParameterReplacer(source, target).Visit(body);

        protected override Expression VisitParameter(ParameterExpression node) =>
            node == source ? target : base.VisitParameter(node);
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
            alert.SoftDelete(deletedAtUtc);
            alert.IsActive = false;
        }

        return alerts.Count;
    }
}