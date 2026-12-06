using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportOfferRepository : BaseRepository<TransportOffer>, ITransportOfferRepository
{
    private const int MaxCorridorCandidates = 1000;

    public TransportOfferRepository(AppDbContext dbContext) : base(dbContext)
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
            .Where(to => to.StartAt > now && to.IsAd);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId == filterUserId.Value);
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
                    query = query.Where(to => to.StartLocation != null && EF.Functions.ILike(to.StartLocation.City, pattern));
                }
                else
                {
                    query = query.Where(to => to.StartLocation != null && to.StartLocation.City.Contains(origin, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (!string.IsNullOrWhiteSpace(filter.DestinationCity))
            {
                var dest = filter.DestinationCity.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{EscapeLike(dest)}%";
                    query = query.Where(to => to.DestinationLocation != null && EF.Functions.ILike(to.DestinationLocation.City, pattern));
                }
                else
                {
                    query = query.Where(to => to.DestinationLocation != null && to.DestinationLocation.City.Contains(dest, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (filter.FromDate.HasValue)
            {
                var fromUtc = AdFilterParams.ToUtc(filter.FromDate.Value);
                query = query.Where(to => to.StartAt >= fromUtc);
            }

            if (filter.ToDate.HasValue)
            {
                var toUtc = AdFilterParams.ToUtc(filter.ToDate.Value);
                if (filter.ToDate.Value.Kind == DateTimeKind.Unspecified
                    && toUtc.TimeOfDay == TimeSpan.Zero
                    && toUtc.Date < DateTime.MaxValue.Date)
                {
                    var endExclusive = toUtc.AddDays(1);
                    query = query.Where(to => to.StartAt < endExclusive);
                }
                else
                {
                    query = query.Where(to => to.StartAt <= toUtc);
                }
            }

            if (filter.MaxPrice.HasValue)
            {
                var maxPrice = filter.MaxPrice.Value;
                query = query.Where(to => to.Price <= maxPrice);
            }

            if (filter.MinSeats.HasValue)
            {
                var minSeats = filter.MinSeats.Value;
                query = query.Where(to => to.AvailableSeatCount >= minSeats);
            }
        }

        var ordered = (filter?.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "startatasc" => query.OrderBy(to => to.StartAt).ThenByDescending(to => to.CreatedAt),
            "priceasc" => query.OrderBy(to => to.Price).ThenByDescending(to => to.CreatedAt),
            "pricedesc" => query.OrderByDescending(to => to.Price).ThenByDescending(to => to.CreatedAt),
            _ => query.OrderByDescending(to => to.CreatedAt)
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
                .Where(to =>
                    to.StartLocation != null
                    && to.DestinationLocation != null
                    && to.StartLocation.Latitude != null
                    && to.StartLocation.Longitude != null
                    && to.DestinationLocation.Latitude != null
                    && to.DestinationLocation.Longitude != null
                    && to.StartLocation.Latitude >= minLat
                    && to.StartLocation.Latitude <= maxLat
                    && to.StartLocation.Longitude >= minLon
                    && to.StartLocation.Longitude <= maxLon
                    && to.DestinationLocation.Latitude >= minLat
                    && to.DestinationLocation.Latitude <= maxLat
                    && to.DestinationLocation.Longitude >= minLon
                    && to.DestinationLocation.Longitude <= maxLon)
                .Take(MaxCorridorCandidates)
                .Select(to => new
                {
                    to.Id,
                    StartLat = to.StartLocation!.Latitude,
                    StartLng = to.StartLocation.Longitude,
                    DestLat = to.DestinationLocation!.Latitude,
                    DestLng = to.DestinationLocation.Longitude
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
                .Where(to => pageIds.Contains(to.Id))
                .Select(to => new TransportAdListModel
                {
                    Id = to.Id,
                    StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                    DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                    StartLatitude = to.StartLocation != null ? to.StartLocation.Latitude : null,
                    StartLongitude = to.StartLocation != null ? to.StartLocation.Longitude : null,
                    DestinationLatitude = to.DestinationLocation != null ? to.DestinationLocation.Latitude : null,
                    DestinationLongitude = to.DestinationLocation != null ? to.DestinationLocation.Longitude : null,
                    PersonSeatCount = to.AvailableSeatCount,
                    Price = to.Price,
                    IsTransportNeed = false,
                    StartAt = to.StartAt,
                    CreatedAt = to.CreatedAt,
                    UserCanView = canView,
                    PosterReviewCount = to.User != null && to.User.ReviewsReceived != null
                        ? to.User.ReviewsReceived.Count(r => !r.IsDeleted)
                        : 0,
                    PosterAverageRating = to.User != null && to.User.ReviewsReceived != null
                        ? to.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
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
            .Select(to => new TransportAdListModel
            {
                Id = to.Id,
                StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                StartLatitude = to.StartLocation != null ? to.StartLocation.Latitude : null,
                StartLongitude = to.StartLocation != null ? to.StartLocation.Longitude : null,
                DestinationLatitude = to.DestinationLocation != null ? to.DestinationLocation.Latitude : null,
                DestinationLongitude = to.DestinationLocation != null ? to.DestinationLocation.Longitude : null,
                PersonSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsTransportNeed = false,
                StartAt = to.StartAt,
                CreatedAt = to.CreatedAt,
                UserCanView = canView,
                PosterReviewCount = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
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
            .Where(to => to.IsAd && to.UserId == userId);

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        IQueryable<TransportOffer> filtered = normalizedStatus switch
        {
            "past" => baseQuery.Where(to => to.StartAt <= now),
            "all" => baseQuery,
            _ => baseQuery.Where(to => to.StartAt > now)
        };

        var ordered = normalizedStatus is "past" or "all"
            ? filtered.OrderByDescending(to => to.StartAt).ThenByDescending(to => to.CreatedAt)
            : filtered.OrderByDescending(to => to.CreatedAt);

        var totalCount = await filtered.CountAsync(cancellationToken);

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(to => new TransportAdListModel
            {
                Id = to.Id,
                StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                StartLatitude = to.StartLocation != null ? to.StartLocation.Latitude : null,
                StartLongitude = to.StartLocation != null ? to.StartLocation.Longitude : null,
                DestinationLatitude = to.DestinationLocation != null ? to.DestinationLocation.Latitude : null,
                DestinationLongitude = to.DestinationLocation != null ? to.DestinationLocation.Longitude : null,
                PersonSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsTransportNeed = false,
                StartAt = to.StartAt,
                CreatedAt = to.CreatedAt,
                UserCanView = true,
                PosterReviewCount = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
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
            .Where(to => to.StartAt > now && to.IsAd)
            .OrderByDescending(to => to.CreatedAt)
            .Take(count)
            .Select(to => new TransportAdListModel
            {
                Id = to.Id,
                StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                StartLatitude = to.StartLocation != null ? to.StartLocation.Latitude : null,
                StartLongitude = to.StartLocation != null ? to.StartLocation.Longitude : null,
                DestinationLatitude = to.DestinationLocation != null ? to.DestinationLocation.Latitude : null,
                DestinationLongitude = to.DestinationLocation != null ? to.DestinationLocation.Longitude : null,
                PersonSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsTransportNeed = false,
                StartAt = to.StartAt,
                CreatedAt = to.CreatedAt,
                UserCanView = canView,
                PosterReviewCount = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Count(r => !r.IsDeleted)
                    : 0,
                PosterAverageRating = to.User != null && to.User.ReviewsReceived != null
                    ? to.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                    : null
            })
            .ToListAsync(cancellationToken);
    }

    public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;

        return ReadOnlyQueryable
            .Where(to => to.Id == id && (to.IsAd || (hasViewer && to.UserId == viewerId)))
            .Select(to => new TransportOfferModel
            {
                Id = to.Id,
                UserId = to.UserId,
                ScheduleId = to.ScheduleId,
                StartLocationId = to.StartLocationId,
                DestinationLocationId = to.DestinationLocationId,
                VehicleId = to.VehicleId,
                CreatedAt = to.CreatedAt,
                IsOwner = hasViewer && to.UserId == viewerId,
                Poster = to.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = to.User.FirstName,
                        LastName = to.User.LastName,
                        Email = to.User.Email ?? string.Empty,
                        PhoneNumber = to.User.PhoneNumber,
                        ReviewCount = to.User.ReviewsReceived != null
                            ? to.User.ReviewsReceived.Count(r => !r.IsDeleted)
                            : 0,
                        AverageRating = to.User.ReviewsReceived != null
                            ? to.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                            : null
                    },
                AvailableSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsAd = to.IsAd,
                Description = to.Description,
                StartAt = to.StartAt,
                StartLocation = to.StartLocation == null
                    ? null!
                    : new CreateUpdateLocationModel
                    {
                        Id = to.StartLocation.Id,
                        Country = to.StartLocation.Country,
                        Province = to.StartLocation.Province,
                        City = to.StartLocation.City,
                        Address = to.StartLocation.Address,
                        Description = to.StartLocation.Description,
                        Latitude = to.StartLocation.Latitude,
                        Longitude = to.StartLocation.Longitude
                    },
                DestinationLocation = to.DestinationLocation == null
                    ? null!
                    : new CreateUpdateLocationModel
                    {
                        Id = to.DestinationLocation.Id,
                        Country = to.DestinationLocation.Country,
                        Province = to.DestinationLocation.Province,
                        City = to.DestinationLocation.City,
                        Address = to.DestinationLocation.Address,
                        Description = to.DestinationLocation.Description,
                        Latitude = to.DestinationLocation.Latitude,
                        Longitude = to.DestinationLocation.Longitude
                    },
                Vehicle = to.Vehicle == null
                    ? null!
                    : new CreateUpdateVehicleModel
                    {
                        Id = to.Vehicle.Id,
                        Make = to.Vehicle.Make,
                        Model = to.Vehicle.Model,
                        Number = to.Vehicle.Number
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .FirstOrDefaultAsync(to => to.Id == id, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(to => to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(to => to.Id == id && to.UserId == userId, cancellationToken);
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}