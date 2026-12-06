using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportNeedRepository : BaseRepository<TransportNeed>, ITransportNeedRepository
{
    private const int MaxCorridorCandidates = 1000;

    public TransportNeedRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        AdFilterParams? filter = null,
        CancellationToken cancellationToken = default)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var now = DateTime.UtcNow;

        var query = ReadOnlyQueryable
            .Where(tn => tn.StartAt > now && tn.IsAd);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId == filterUserId.Value);
        }

        if (filter != null)
        {
            var isNpgsql = DbContext.Database.IsNpgsql();

            if (!string.IsNullOrWhiteSpace(filter.OriginCity))
            {
                var origin = filter.OriginCity.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{EscapeLike(origin)}%";
                    query = query.Where(tn => tn.StartLocation != null && EF.Functions.ILike(tn.StartLocation.City, pattern));
                }
                else
                {
                    query = query.Where(tn => tn.StartLocation != null && tn.StartLocation.City.Contains(origin, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (!string.IsNullOrWhiteSpace(filter.DestinationCity))
            {
                var dest = filter.DestinationCity.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{EscapeLike(dest)}%";
                    query = query.Where(tn => tn.DestinationLocation != null && EF.Functions.ILike(tn.DestinationLocation.City, pattern));
                }
                else
                {
                    query = query.Where(tn => tn.DestinationLocation != null && tn.DestinationLocation.City.Contains(dest, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (filter.FromDate.HasValue)
            {
                var fromUtc = AdFilterParams.ToUtc(filter.FromDate.Value);
                query = query.Where(tn => tn.StartAt >= fromUtc);
            }

            if (filter.ToDate.HasValue)
            {
                var toUtc = AdFilterParams.ToUtc(filter.ToDate.Value);
                if (filter.ToDate.Value.Kind == DateTimeKind.Unspecified
                    && toUtc.TimeOfDay == TimeSpan.Zero
                    && toUtc.Date < DateTime.MaxValue.Date)
                {
                    var endExclusive = toUtc.AddDays(1);
                    query = query.Where(tn => tn.StartAt < endExclusive);
                }
                else
                {
                    query = query.Where(tn => tn.StartAt <= toUtc);
                }
            }

            if (filter.MaxPrice.HasValue)
            {
                var maxPrice = filter.MaxPrice.Value;
                query = query.Where(tn => tn.Price <= maxPrice);
            }

            if (filter.MinSeats.HasValue)
            {
                var minSeats = filter.MinSeats.Value;
                query = query.Where(tn => tn.PersonCount >= minSeats);
            }
        }

        var ordered = (filter?.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "startatasc" => query.OrderBy(tn => tn.StartAt).ThenByDescending(tn => tn.CreatedAt),
            "priceasc" => query.OrderBy(tn => tn.Price).ThenByDescending(tn => tn.CreatedAt),
            "pricedesc" => query.OrderByDescending(tn => tn.Price).ThenByDescending(tn => tn.CreatedAt),
            _ => query.OrderByDescending(tn => tn.CreatedAt)
        };

        if (filter?.HasCorridorSearch() == true)
        {
            var originLat = filter.OriginLat!.Value;
            var originLng = filter.OriginLng!.Value;
            var destLat = filter.DestLat!.Value;
            var destLng = filter.DestLng!.Value;
            var maxDetourKm = filter.GetEffectiveMaxDetourKm();
            var (minLat, maxLat, minLon, maxLon) = GeoCorridorMath.GetBoundingBox(
                originLat, originLng, destLat, destLng, maxDetourKm);

            var candidates = await ordered
                .Where(tn =>
                    tn.StartLocation != null
                    && tn.DestinationLocation != null
                    && tn.StartLocation.Latitude != null
                    && tn.StartLocation.Longitude != null
                    && tn.DestinationLocation.Latitude != null
                    && tn.DestinationLocation.Longitude != null
                    && tn.StartLocation.Latitude >= minLat
                    && tn.StartLocation.Latitude <= maxLat
                    && tn.StartLocation.Longitude >= minLon
                    && tn.StartLocation.Longitude <= maxLon
                    && tn.DestinationLocation.Latitude >= minLat
                    && tn.DestinationLocation.Latitude <= maxLat
                    && tn.DestinationLocation.Longitude >= minLon
                    && tn.DestinationLocation.Longitude <= maxLon)
                .Take(MaxCorridorCandidates)
                .Select(tn => new
                {
                    tn.Id,
                    StartLat = tn.StartLocation!.Latitude,
                    StartLng = tn.StartLocation.Longitude,
                    DestLat = tn.DestinationLocation!.Latitude,
                    DestLng = tn.DestinationLocation.Longitude
                })
                .ToListAsync(cancellationToken);

            var matchedIds = candidates
                .Where(c => GeoCorridorMath.IsRideInCorridor(
                    c.StartLat,
                    c.StartLng,
                    c.DestLat,
                    c.DestLng,
                    originLat,
                    originLng,
                    destLat,
                    destLng,
                    maxDetourKm))
                .Select(c => c.Id)
                .ToList();

            var pageIds = matchedIds.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            if (pageIds.Count == 0)
            {
                return new PagedResult<TransportAdListModel>
                {
                    Items = Array.Empty<TransportAdListModel>(),
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = matchedIds.Count
                };
            }

            var hydrated = await ReadOnlyQueryable
                .Where(tn => pageIds.Contains(tn.Id))
                .Select(tn => new TransportAdListModel
                {
                    Id = tn.Id,
                    StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                    DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                    StartLatitude = tn.StartLocation != null ? tn.StartLocation.Latitude : null,
                    StartLongitude = tn.StartLocation != null ? tn.StartLocation.Longitude : null,
                    DestinationLatitude = tn.DestinationLocation != null ? tn.DestinationLocation.Latitude : null,
                    DestinationLongitude = tn.DestinationLocation != null ? tn.DestinationLocation.Longitude : null,
                    PersonSeatCount = tn.PersonCount,
                    Price = tn.Price,
                    IsTransportNeed = true,
                    StartAt = tn.StartAt,
                    CreatedAt = tn.CreatedAt,
                    UserCanView = canView,
                    PosterReviewCount = tn.User != null && tn.User.ReviewsReceived != null
                        ? tn.User.ReviewsReceived.Count(r => !r.IsDeleted)
                        : 0,
                    PosterAverageRating = tn.User != null && tn.User.ReviewsReceived != null
                        ? tn.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                        : null
                })
                .ToListAsync(cancellationToken);

            var hydratedById = hydrated.ToDictionary(x => x.Id);
            var orderedPage = pageIds
                .Where(hydratedById.ContainsKey)
                .Select(id => hydratedById[id])
                .ToList();

            return new PagedResult<TransportAdListModel>
            {
                Items = orderedPage,
                Page = page,
                PageSize = pageSize,
                TotalCount = matchedIds.Count
            };
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(tn => new TransportAdListModel
            {
                Id = tn.Id,
                StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                StartLatitude = tn.StartLocation != null ? tn.StartLocation.Latitude : null,
                StartLongitude = tn.StartLocation != null ? tn.StartLocation.Longitude : null,
                DestinationLatitude = tn.DestinationLocation != null ? tn.DestinationLocation.Latitude : null,
                DestinationLongitude = tn.DestinationLocation != null ? tn.DestinationLocation.Longitude : null,
                PersonSeatCount = tn.PersonCount,
                Price = tn.Price,
                IsTransportNeed = true,
                StartAt = tn.StartAt,
                CreatedAt = tn.CreatedAt,
                UserCanView = canView,
                PosterReviewCount = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                    : null
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(
        Guid userId,
        int page,
        int pageSize,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var baseQuery = ReadOnlyQueryable
            .Where(tn => tn.IsAd && tn.UserId == userId);

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        IQueryable<TransportNeed> filtered = normalizedStatus switch
        {
            "past" => baseQuery.Where(tn => tn.StartAt <= now),
            "all" => baseQuery,
            _ => baseQuery.Where(tn => tn.StartAt > now)
        };

        var ordered = normalizedStatus is "past" or "all"
            ? filtered.OrderByDescending(tn => tn.StartAt).ThenByDescending(tn => tn.CreatedAt)
            : filtered.OrderByDescending(tn => tn.CreatedAt);

        var totalCount = await filtered.CountAsync(cancellationToken);

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(tn => new TransportAdListModel
            {
                Id = tn.Id,
                StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                StartLatitude = tn.StartLocation != null ? tn.StartLocation.Latitude : null,
                StartLongitude = tn.StartLocation != null ? tn.StartLocation.Longitude : null,
                DestinationLatitude = tn.DestinationLocation != null ? tn.DestinationLocation.Latitude : null,
                DestinationLongitude = tn.DestinationLocation != null ? tn.DestinationLocation.Longitude : null,
                PersonSeatCount = tn.PersonCount,
                Price = tn.Price,
                IsTransportNeed = true,
                StartAt = tn.StartAt,
                CreatedAt = tn.CreatedAt,
                UserCanView = true,
                PosterReviewCount = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                    : null
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(
        int count,
        Guid? viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var now = DateTime.UtcNow;

        return await ReadOnlyQueryable
            .Where(tn => tn.StartAt > now && tn.IsAd)
            .OrderByDescending(tn => tn.CreatedAt)
            .Take(count)
            .Select(tn => new TransportAdListModel
            {
                Id = tn.Id,
                StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                StartLatitude = tn.StartLocation != null ? tn.StartLocation.Latitude : null,
                StartLongitude = tn.StartLocation != null ? tn.StartLocation.Longitude : null,
                DestinationLatitude = tn.DestinationLocation != null ? tn.DestinationLocation.Latitude : null,
                DestinationLongitude = tn.DestinationLocation != null ? tn.DestinationLocation.Longitude : null,
                PersonSeatCount = tn.PersonCount,
                Price = tn.Price,
                IsTransportNeed = true,
                StartAt = tn.StartAt,
                CreatedAt = tn.CreatedAt,
                UserCanView = canView,
                PosterReviewCount = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = tn.User != null && tn.User.ReviewsReceived != null
                    ? tn.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                    : null
            })
            .ToListAsync(cancellationToken);
    }

    public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;

        return ReadOnlyQueryable
            .Where(tn => tn.Id == id && (tn.IsAd || (hasViewer && tn.UserId == viewerId)))
            .Select(tn => new TransportNeedModel
            {
                Id = tn.Id,
                UserId = tn.UserId,
                ScheduleId = tn.ScheduleId,
                StartLocationId = tn.StartLocationId,
                DestinationLocationId = tn.DestinationLocationId,
                CreatedAt = tn.CreatedAt,
                IsOwner = hasViewer && tn.UserId == viewerId,
                Poster = tn.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = tn.User.FirstName,
                        LastName = tn.User.LastName,
                        Email = tn.User.Email ?? string.Empty,
                        PhoneNumber = tn.User.PhoneNumber,
                        ReviewCount = tn.User.ReviewsReceived != null
                            ? tn.User.ReviewsReceived.Count(r => !r.IsDeleted)
                            : 0,
                        AverageRating = tn.User.ReviewsReceived != null
                            ? tn.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                            : null
                    },
                PersonCount = tn.PersonCount,
                Price = tn.Price,
                IsAd = tn.IsAd,
                Description = tn.Description,
                StartAt = tn.StartAt,
                StartLocation = tn.StartLocation == null
                    ? null!
                    : new CreateUpdateLocationModel
                    {
                        Id = tn.StartLocation.Id,
                        Country = tn.StartLocation.Country,
                        Province = tn.StartLocation.Province,
                        City = tn.StartLocation.City,
                        Address = tn.StartLocation.Address,
                        Description = tn.StartLocation.Description,
                        Latitude = tn.StartLocation.Latitude,
                        Longitude = tn.StartLocation.Longitude
                    },
                DestinationLocation = tn.DestinationLocation == null
                    ? null!
                    : new CreateUpdateLocationModel
                    {
                        Id = tn.DestinationLocation.Id,
                        Country = tn.DestinationLocation.Country,
                        Province = tn.DestinationLocation.Province,
                        City = tn.DestinationLocation.City,
                        Address = tn.DestinationLocation.Address,
                        Description = tn.DestinationLocation.Description,
                        Latitude = tn.DestinationLocation.Latitude,
                        Longitude = tn.DestinationLocation.Longitude
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .FirstOrDefaultAsync(tn => tn.Id == id, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(tn => tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}