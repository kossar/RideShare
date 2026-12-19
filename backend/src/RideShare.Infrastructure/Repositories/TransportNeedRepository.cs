using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportNeedRepository : BaseRepository<TransportNeed>, ITransportNeedRepository
{
    private readonly TimeProvider _timeProvider;
    private readonly IFileStorageService? _fileStorageService;

    public TransportNeedRepository(
        AppDbContext dbContext,
        TimeProvider? timeProvider = null,
        IFileStorageService? fileStorageService = null) : base(dbContext)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fileStorageService = fileStorageService;
    }

    public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        AdFilterParams? filter = null,
        CancellationToken cancellationToken = default) =>
        GetPagedActiveAdsAsync(filterUserId, viewerUserId, page, pageSize, filter, excludeUserId: null, maxPersonCount: null, cancellationToken);

    public async Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        AdFilterParams? filter,
        Guid? excludeUserId,
        int? maxPersonCount = null,
        CancellationToken cancellationToken = default)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;

        var ordered = BuildActiveAdsOrderedQuery(filterUserId, filter, now, nowOffset, viewerUserId, excludeUserId, maxPersonCount);

        if (filter?.HasCorridorSearch() == true)
        {
            var (minLat, maxLat, minLon, maxLon) = TransportAdQueryHelper.GetSearchBoundingBox(filter);

            var candidates = await ordered
                .Where(tn =>
                    tn.StartLocation != null
                    && tn.DestinationLocation != null
                    && tn.StartLocation.Coordinates != null
                    && tn.DestinationLocation.Coordinates != null
                    && (tn.StartLocation.Coordinates.Latitude >= minLat || tn.DestinationLocation.Coordinates.Latitude >= minLat)
                    && (tn.StartLocation.Coordinates.Latitude <= maxLat || tn.DestinationLocation.Coordinates.Latitude <= maxLat)
                    && (tn.StartLocation.Coordinates.Longitude >= minLon || tn.DestinationLocation.Coordinates.Longitude >= minLon)
                    && (tn.StartLocation.Coordinates.Longitude <= maxLon || tn.DestinationLocation.Coordinates.Longitude <= maxLon))
                .Take(TransportAdQueryHelper.MaxCorridorCandidates)
                .Select(tn => new CorridorCandidate
                {
                    Id = tn.Id,
                    StartLat = tn.StartLocation!.Coordinates!.Latitude,
                    StartLng = tn.StartLocation.Coordinates.Longitude,
                    DestLat = tn.DestinationLocation!.Coordinates!.Latitude,
                    DestLng = tn.DestinationLocation.Coordinates.Longitude,
                    StartAt = tn.StartAt
                })
                .ToListAsync(cancellationToken);

            var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
            var (pageIds, matchedTotalCount) = TransportAdQueryHelper.FilterAndPageCorridorCandidates(
                candidates, filter, normalizedPage, normalizedPageSize, isOfferCorridor: false);
            if (pageIds.Count == 0)
            {
                return PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, matchedTotalCount);
            }

            var hydrated = await ReadOnlyQueryable
                .Where(tn => pageIds.Contains(tn.Id))
                .Select(ToListModel(canView))
                .ToListAsync(cancellationToken);

            await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
                DbContext,
                ReadOnlyQueryable,
                hydrated,
                now,
                cancellationToken);
            ResolveAdListAvatarUrls(hydrated);

            return TransportAdQueryHelper.BuildOrderedCorridorPage(hydrated, pageIds, normalizedPage, normalizedPageSize, matchedTotalCount);
        }

        var (normPage, normPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normPage, normPageSize);
        var totalCount = await ordered.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<TransportAdListModel>(normPage, normPageSize, totalCount);
        }

        var items = await ordered
            .Skip(skip)
            .Take(normPageSize)
            .Select(ToListModel(canView))
            .ToListAsync(cancellationToken);

        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = normPage,
            PageSize = normPageSize,
            TotalCount = totalCount
        };
    }

    public Task<int> CountActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        AdFilterParams? filter = null,
        Guid? excludeUserId = null,
        int? maxPersonCount = null,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        return BuildActiveAdsOrderedQuery(filterUserId, filter, now, nowOffset, viewerUserId, excludeUserId, maxPersonCount)
            .CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(
        Guid viewerUserId,
        IReadOnlyCollection<Guid> alertIds,
        CancellationToken cancellationToken = default)
    {
        if (viewerUserId == Guid.Empty || alertIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var distinctAlertIds = alertIds.Distinct().ToArray();
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var isNpgsql = DbContext.Database.IsNpgsql();

        var activeNeeds = BuildBaseActiveAdsQuery(now, nowOffset, viewerUserId, excludeUserId: viewerUserId);
        var preparedAlerts = TransportAdQueryHelper.BuildPreparedAlertsQuery(
            DbContext,
            viewerUserId,
            distinctAlertIds,
            isNpgsql);

        var pairs =
            from a in preparedAlerts
            from tn in activeNeeds
            where (a.FromDate == null || tn.StartAt >= a.FromDate.Value)
                  && (a.ToDateBound == null
                      || (a.IsToDateExclusive
                          ? tn.StartAt < a.ToDateBound.Value
                          : tn.StartAt <= a.ToDateBound.Value))
                  && (a.MaxPrice == null || tn.Price <= a.MaxPrice.Value)
                  && (a.MinSeats == null || tn.PersonCount >= a.MinSeats.Value)
                  && (a.LuggageSize == null || (tn.LuggageSize != null && tn.LuggageSize == a.LuggageSize.Value))
                  && (a.PetsAllowed == null || (tn.PetsAllowed != null && tn.PetsAllowed == a.PetsAllowed.Value))
                  && (a.SmokingAllowed == null || (tn.SmokingAllowed != null && tn.SmokingAllowed == a.SmokingAllowed.Value))
                  && (a.FlexiblePickup == null || (tn.FlexiblePickup != null && tn.FlexiblePickup == a.FlexiblePickup.Value))
            select new { Alert = a, Need = tn };

        pairs = isNpgsql
            ? pairs.Where(x =>
                (x.Alert.OriginPattern == null
                    || (x.Need.StartLocation != null && EF.Functions.ILike(x.Need.StartLocation.City, x.Alert.OriginPattern, @"\")))
                && (x.Alert.DestPattern == null
                    || (x.Need.DestinationLocation != null && EF.Functions.ILike(x.Need.DestinationLocation.City, x.Alert.DestPattern, @"\"))))
            : pairs.Where(x =>
                (x.Alert.OriginPattern == null
                    || (x.Need.StartLocation != null && x.Need.StartLocation.City.Contains(x.Alert.OriginPattern, StringComparison.OrdinalIgnoreCase)))
                && (x.Alert.DestPattern == null
                    || (x.Need.DestinationLocation != null && x.Need.DestinationLocation.City.Contains(x.Alert.DestPattern, StringComparison.OrdinalIgnoreCase))));

        return await pairs
            .GroupBy(x => x.Alert.Id)
            .Select(g => new { AlertId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AlertId, x => x.Count, cancellationToken);
    }

    private IQueryable<TransportNeed> BuildBaseActiveAdsQuery(
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId,
        Guid? excludeUserId)
    {
        var query = ReadOnlyQueryable
            .Where(tn => tn.StartAt > now
                         && tn.IsAd
                         && tn.User != null
                         && !tn.User.IsDeleted
                         && (!tn.User.LockoutEnabled || tn.User.LockoutEnd == null || tn.User.LockoutEnd <= nowOffset));

        if (viewerUserId.HasValue && viewerUserId.Value != Guid.Empty)
        {
            var viewerId = viewerUserId.Value;
            query = query.Where(tn => !DbContext.UserBlocks.Any(b =>
                !b.IsDeleted
                && ((b.BlockerId == viewerId && b.BlockedUserId == tn.UserId)
                    || (b.BlockerId == tn.UserId && b.BlockedUserId == viewerId))));
        }

        if (excludeUserId.HasValue && excludeUserId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId != excludeUserId.Value);
        }

        return query;
    }

    internal IQueryable<TransportNeed> BuildActiveAdsOrderedQuery(
        Guid? filterUserId,
        AdFilterParams? filter,
        DateTime now,
        DateTimeOffset nowOffset,
        Guid? viewerUserId = null,
        Guid? excludeUserId = null,
        int? maxPersonCount = null)
    {
        var query = BuildBaseActiveAdsQuery(now, nowOffset, viewerUserId, excludeUserId);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId == filterUserId.Value);
        }

        if (maxPersonCount.HasValue)
        {
            query = query.Where(tn => tn.PersonCount <= maxPersonCount.Value);
        }

        if (filter != null)
        {
            var isNpgsql = DbContext.Database.IsNpgsql();

            // Skip strict city ILike filters when corridor coordinates cover that endpoint
            // so along-the-way rides are included in corridor results.
            if (!filter.HasOriginCorridor() && !string.IsNullOrWhiteSpace(filter.OriginCity))
            {
                var origin = filter.OriginCity.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{LikePatternHelper.Escape(origin)}%";
                    query = query.Where(tn => tn.StartLocation != null && EF.Functions.ILike(tn.StartLocation.City, pattern));
                }
                else
                {
                    query = query.Where(tn => tn.StartLocation != null && tn.StartLocation.City.Contains(origin, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (!filter.HasDestCorridor() && !string.IsNullOrWhiteSpace(filter.DestinationCity))
            {
                var dest = filter.DestinationCity.Trim();
                if (isNpgsql)
                {
                    var pattern = $"%{LikePatternHelper.Escape(dest)}%";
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
                var (endBound, isExclusive) = TransportAdQueryHelper.GetToDateBound(filter.ToDate.Value);
                query = isExclusive
                    ? query.Where(tn => tn.StartAt < endBound)
                    : query.Where(tn => tn.StartAt <= endBound);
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

            query = TransportAdQueryHelper.ApplyDepartureWindowFilters(query, filter);
            query = TransportAdQueryHelper.ApplyPreferenceFilters(query, filter);
            query = TransportAdQueryHelper.ApplyTrustFilters(query, filter);
        }

        return (filter?.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "startatasc" => query.OrderBy(tn => tn.StartAt).ThenByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id),
            "priceasc" => query.OrderBy(tn => tn.Price).ThenByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id),
            "pricedesc" => query.OrderByDescending(tn => tn.Price).ThenByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id),
            _ => query.OrderByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id)
        };
    }

    public async Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(
        Guid userId,
        int page,
        int pageSize,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var ordered = BuildUserAdsOrderedQuery(userId, status, now);

        var totalCount = await ordered.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await ordered
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(ToListModel(canView: true))
            .ToListAsync(cancellationToken);

        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);

        await TransportAdQueryHelper.PopulateOwnerAdActionCountsAsync(
            DbContext,
            items,
            userId,
            isNeed: true,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return new PagedResult<TransportAdListModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    internal IQueryable<TransportNeed> BuildUserAdsOrderedQuery(Guid userId, string? status, DateTime now)
    {
        var baseQuery = ReadOnlyQueryable
            .Where(tn => tn.IsAd && tn.UserId == userId);

        var normalizedStatus = status?.Trim().ToLowerInvariant();
        IQueryable<TransportNeed> filtered = normalizedStatus switch
        {
            "past" => baseQuery.Where(tn => tn.StartAt <= now),
            "all" => baseQuery,
            _ => baseQuery.Where(tn => tn.StartAt > now)
        };

        return normalizedStatus is "past" or "all"
            ? filtered.OrderByDescending(tn => tn.StartAt).ThenByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id)
            : filtered.OrderByDescending(tn => tn.CreatedAt).ThenByDescending(tn => tn.Id);
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(
        int count,
        Guid? viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var nowOffset = _timeProvider.GetUtcNow();
        var now = nowOffset.UtcDateTime;
        var items = await BuildLatestActiveAdsQuery(count, viewerUserId, now, nowOffset)
            .ToListAsync(cancellationToken);

        await UserReliabilityQueryHelper.PopulateAdListReliabilityAsync(
            DbContext,
            ReadOnlyQueryable,
            items,
            now,
            cancellationToken);
        ResolveAdListAvatarUrls(items);

        return items;
    }

    internal IQueryable<TransportAdListModel> BuildLatestActiveAdsQuery(
        int count,
        Guid? viewerUserId,
        DateTime now,
        DateTimeOffset nowOffset)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;

        var query = ReadOnlyQueryable
            .Where(tn => tn.StartAt > now
                         && tn.IsAd
                         && tn.User != null
                         && !tn.User.IsDeleted
                         && (!tn.User.LockoutEnabled || tn.User.LockoutEnd == null || tn.User.LockoutEnd <= nowOffset));

        if (canView)
        {
            var viewerId = viewerUserId!.Value;
            query = query.Where(tn => !DbContext.UserBlocks.Any(b =>
                !b.IsDeleted
                && ((b.BlockerId == viewerId && b.BlockedUserId == tn.UserId)
                    || (b.BlockerId == tn.UserId && b.BlockedUserId == viewerId))));
        }

        return query
            .OrderByDescending(tn => tn.CreatedAt)
            .ThenByDescending(tn => tn.Id)
            .Take(count)
            .Select(ToListModel(canView));
    }

    internal static Expression<Func<TransportNeed, TransportAdListModel>> ToListModel(bool canView) =>
        tn => new TransportAdListModel
        {
            Id = tn.Id,
            StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
            DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
            StartLatitude = tn.StartLocation != null && tn.StartLocation.Coordinates != null ? (double?)tn.StartLocation.Coordinates.Latitude : null,
            StartLongitude = tn.StartLocation != null && tn.StartLocation.Coordinates != null ? (double?)tn.StartLocation.Coordinates.Longitude : null,
            DestinationLatitude = tn.DestinationLocation != null && tn.DestinationLocation.Coordinates != null ? (double?)tn.DestinationLocation.Coordinates.Latitude : null,
            DestinationLongitude = tn.DestinationLocation != null && tn.DestinationLocation.Coordinates != null ? (double?)tn.DestinationLocation.Coordinates.Longitude : null,
            PersonSeatCount = tn.PersonCount,
            Price = tn.Price,
            IsTransportNeed = true,
            StartAt = tn.StartAt,
            CreatedAt = tn.CreatedAt,
            ScheduleId = tn.ScheduleId,
            ScheduleName = tn.Schedule != null && !tn.Schedule.IsDeleted ? tn.Schedule.Name : null,
            UserCanView = canView,
            PosterFirstName = tn.User != null ? tn.User.FirstName : null,
            PosterAvatarUrl = tn.User != null ? tn.User.AvatarUrl : null,
            PosterEmailConfirmed = tn.User != null && tn.User.EmailConfirmed,
            PosterReviewCount = tn.User != null
                ? tn.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow))
                : 0,
            PosterAverageRating = tn.User != null
                ? tn.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                : null,
            LuggageSize = tn.LuggageSize == null
                ? null
                : tn.LuggageSize == ELuggageSize.None
                    ? nameof(ELuggageSize.None)
                    : tn.LuggageSize == ELuggageSize.Small
                        ? nameof(ELuggageSize.Small)
                        : tn.LuggageSize == ELuggageSize.Medium
                            ? nameof(ELuggageSize.Medium)
                            : nameof(ELuggageSize.Large),
            PetsAllowed = tn.PetsAllowed,
            SmokingAllowed = tn.SmokingAllowed,
            FlexiblePickup = tn.FlexiblePickup
        };

    public async Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;
        var nowOffset = _timeProvider.GetUtcNow();

        var access = await ReadOnlyQueryable
            .Where(tn => tn.Id == id
                         && (tn.IsAd || (hasViewer && tn.UserId == viewerId))
                         && tn.User != null
                         && !tn.User.IsDeleted
                         && (!tn.User.LockoutEnabled || tn.User.LockoutEnd == null || tn.User.LockoutEnd <= nowOffset))
            .Select(tn => new
            {
                tn.UserId,
                IsOwner = hasViewer && tn.UserId == viewerId,
                ContactUnlocked = hasViewer && (
                    (tn.IsAd && tn.UserId == viewerId)
                    || tn.Transports!.Any(t =>
                        !t.IsDeleted
                        && t.UserId == viewerId
                        && (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)))
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (access == null)
        {
            return null;
        }

        if (hasViewer
            && !access.IsOwner
            && !access.ContactUnlocked
            && await TransportAdQueryHelper.HasBilateralBlockAsync(DbContext, viewerId, access.UserId, cancellationToken))
        {
            return null;
        }

        var isOwner = access.IsOwner;
        var contactUnlocked = access.ContactUnlocked;

        var dto = await ReadOnlyQueryable
            .Where(tn => tn.Id == id
                         && (tn.IsAd || (hasViewer && tn.UserId == viewerId))
                         && tn.User != null
                         && !tn.User.IsDeleted
                         && (!tn.User.LockoutEnabled || tn.User.LockoutEnd == null || tn.User.LockoutEnd <= nowOffset))
            .Select(tn => new TransportNeedModel
            {
                Id = tn.Id,
                UserId = tn.UserId,
                ScheduleId = tn.ScheduleId,
                StartLocationId = tn.StartLocationId,
                DestinationLocationId = tn.DestinationLocationId,
                CreatedAt = tn.CreatedAt,
                IsOwner = isOwner,
                ContactUnlocked = contactUnlocked,
                ActiveMatchCount = hasViewer && tn.UserId == viewerId
                    ? tn.Transports!.Count(t => !t.IsDeleted
                                               && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                                               && t.TransportOffer != null
                                               && !t.TransportOffer.IsDeleted)
                    : 0,
                Poster = tn.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = tn.User.FirstName,
                        LastName = hasViewer ? tn.User.LastName : null,
                        AvatarUrl = tn.User.AvatarUrl,
                        Bio = tn.User.Bio,
                        Chattiness = TravelerProfileRules.FormatChattiness(tn.User.Chattiness),
                        MusicPreference = TravelerProfileRules.FormatMusicPreference(tn.User.MusicPreference),
                        SpokenLanguages = TravelerProfileRules.ParseSpokenLanguages(tn.User.SpokenLanguages),
                        Email = contactUnlocked ? tn.User.Email : null,
                        PhoneNumber = contactUnlocked ? tn.User.PhoneNumber : null,
                        ContactUnlocked = contactUnlocked,
                        EmailConfirmed = tn.User.EmailConfirmed,
                        ReviewCount = tn.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)),
                        AverageRating = tn.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                    },
                PersonCount = tn.PersonCount,
                Price = tn.Price,
                IsAd = tn.IsAd,
                Description = tn.Description,
                StartAt = tn.StartAt,
                LuggageSize = tn.LuggageSize == null
                    ? null
                    : tn.LuggageSize == ELuggageSize.None
                        ? nameof(ELuggageSize.None)
                        : tn.LuggageSize == ELuggageSize.Small
                            ? nameof(ELuggageSize.Small)
                            : tn.LuggageSize == ELuggageSize.Medium
                                ? nameof(ELuggageSize.Medium)
                                : nameof(ELuggageSize.Large),
                PetsAllowed = tn.PetsAllowed,
                SmokingAllowed = tn.SmokingAllowed,
                FlexiblePickup = tn.FlexiblePickup,
                StartLocation = tn.StartLocation == null
                    ? null!
                    : new MaskedLocationModel
                    {
                        Id = tn.StartLocation.Id,
                        Country = tn.StartLocation.Country,
                        Province = tn.StartLocation.Province,
                        City = tn.StartLocation.City,
                        Address = contactUnlocked ? tn.StartLocation.Address : null,
                        Description = tn.StartLocation.Description,
                        Latitude = tn.StartLocation.Coordinates != null ? (double?)tn.StartLocation.Coordinates.Latitude : null,
                        Longitude = tn.StartLocation.Coordinates != null ? (double?)tn.StartLocation.Coordinates.Longitude : null
                    },
                DestinationLocation = tn.DestinationLocation == null
                    ? null!
                    : new MaskedLocationModel
                    {
                        Id = tn.DestinationLocation.Id,
                        Country = tn.DestinationLocation.Country,
                        Province = tn.DestinationLocation.Province,
                        City = tn.DestinationLocation.City,
                        Address = contactUnlocked ? tn.DestinationLocation.Address : null,
                        Description = tn.DestinationLocation.Description,
                        Latitude = tn.DestinationLocation.Coordinates != null ? (double?)tn.DestinationLocation.Coordinates.Latitude : null,
                        Longitude = tn.DestinationLocation.Coordinates != null ? (double?)tn.DestinationLocation.Coordinates.Longitude : null
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (dto?.Poster != null)
        {
            if (_fileStorageService != null)
            {
                dto.Poster.AvatarUrl = _fileStorageService.ResolvePublicUrl(dto.Poster.AvatarUrl);
            }

            var metricsByUser = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
                DbContext,
                [dto.UserId],
                _timeProvider.GetUtcNow().UtcDateTime,
                cancellationToken);
            if (metricsByUser.TryGetValue(dto.UserId, out var metrics))
            {
                UserReliabilityMapper.Apply(dto.Poster, metrics);
            }

            var ratingsByUser = await UserRatingQueryHelper.GetStatsForUsersAsync(
                DbContext,
                [dto.UserId],
                cancellationToken);
            if (ratingsByUser.TryGetValue(dto.UserId, out var ratingStats))
            {
                UserRatingMapper.Apply(dto.Poster, ratingStats);
            }
        }

        if (dto != null && hasViewer && dto.UserId != viewerId)
        {
            dto.PriorCompletedRidesWithViewer = await UserReliabilityQueryHelper.GetPriorCompletedRidesCountAsync(
                DbContext,
                viewerId,
                dto.UserId,
                cancellationToken);
        }

        return dto;
    }

    public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .FirstOrDefaultAsync(tn => tn.Id == id, cancellationToken);
    }

    public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(tn => tn.Id == id, cancellationToken);
    }

    public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForCloneAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id, cancellationToken);
    }

    public async Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"TransportNeed\" WHERE \"Id\" = {need.Id} FOR UPDATE",
            cancellationToken);

        var entry = DbContext.Entry(need);
        var reloadStart = entry.Reference(n => n.StartLocation).IsLoaded;
        var reloadDest = entry.Reference(n => n.DestinationLocation).IsLoaded;

        await entry.ReloadAsync(cancellationToken);
        if (reloadStart)
        {
            await ReloadReferenceAsync(need, n => n.StartLocation, n => n.StartLocationId, cancellationToken);
        }

        if (reloadDest)
        {
            await ReloadReferenceAsync(need, n => n.DestinationLocation, n => n.DestinationLocationId, cancellationToken);
        }
    }

    public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public async Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(
        Guid scheduleId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .Where(tn => tn.IsAd
                         && tn.ScheduleId == scheduleId
                         && tn.UserId == userId
                         && tn.StartAt > utcNow)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await Queryable
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .Where(tn => tn.IsAd && tn.UserId == userId && tn.StartAt > utcNow)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(tn => tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    private void ResolveAdListAvatarUrls(IEnumerable<TransportAdListModel> items)
    {
        if (_fileStorageService == null)
        {
            return;
        }

        foreach (var item in items)
        {
            item.PosterAvatarUrl = _fileStorageService.ResolvePublicUrl(item.PosterAvatarUrl);
        }
    }
}