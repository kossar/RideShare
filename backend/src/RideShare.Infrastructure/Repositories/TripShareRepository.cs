using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TripShareRepository : BaseRepository<TripShare>, ITripShareRepository
{
    public TripShareRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public Task<TripShare?> GetActiveByTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(s => s.TransportId == transportId
                        && s.CreatedByUserId == userId
                        && s.RevokedAtUtc == null
                        && s.ExpiresAtUtc > utcNow)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<PublicTripShareModel?> GetPublicByTokenAsync(
        string token,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var normalizedUtcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var utcNowOffset = new DateTimeOffset(normalizedUtcNow, TimeSpan.Zero);
        var liveLocLatestStartAt = normalizedUtcNow.Add(LiveDriverLocation.BeforeDepartureWindow);
        var liveLocEarliestStartAt = normalizedUtcNow.Subtract(LiveDriverLocation.AfterDepartureGraceWindow);
        return ReadOnlyQueryable
            .Where(s => s.Token == token
                        && s.RevokedAtUtc == null
                        && s.ExpiresAtUtc > normalizedUtcNow
                        && s.CreatedByUser != null
                        && !s.CreatedByUser.IsDeleted
                        && (!s.CreatedByUser.LockoutEnabled
                            || s.CreatedByUser.LockoutEnd == null
                            || s.CreatedByUser.LockoutEnd <= utcNowOffset)
                        && s.Transport != null
                        && !s.Transport.IsDeleted
                        && s.Transport.TransportNeed != null
                        && !s.Transport.TransportNeed.IsDeleted
                        && s.Transport.TransportOffer != null
                        && !s.Transport.TransportOffer.IsDeleted
                        && s.Transport.TransportOffer.User != null
                        && !s.Transport.TransportOffer.User.IsDeleted
                        && (!s.Transport.TransportOffer.User.LockoutEnabled
                            || s.Transport.TransportOffer.User.LockoutEnd == null
                            || s.Transport.TransportOffer.User.LockoutEnd <= utcNowOffset)
                        && (s.Transport.Status == ETransportStatus.Accepted
                            || s.Transport.Status == ETransportStatus.Completed
                            || s.Transport.Status == ETransportStatus.Cancelled
                            || s.Transport.Status == ETransportStatus.NoShow))
            .Select(s => new PublicTripShareModel
            {
                OriginCity = s.Transport!.TransportNeed!.IsAd
                    ? (s.Transport.TransportNeed.StartLocation != null ? s.Transport.TransportNeed.StartLocation.City : string.Empty)
                    : (s.Transport.TransportOffer!.StartLocation != null ? s.Transport.TransportOffer.StartLocation.City : string.Empty),
                DestinationCity = s.Transport.TransportNeed.IsAd
                    ? (s.Transport.TransportNeed.DestinationLocation != null ? s.Transport.TransportNeed.DestinationLocation.City : string.Empty)
                    : (s.Transport.TransportOffer!.DestinationLocation != null ? s.Transport.TransportOffer.DestinationLocation.City : string.Empty),
                PickupCity = !s.Transport.TransportNeed.IsAd
                             && s.Transport.PickupStop != null
                             && !s.Transport.PickupStop.IsDeleted
                    ? s.Transport.PickupStop.City
                    : (s.Transport.TransportNeed.IsAd
                        ? (s.Transport.TransportNeed.StartLocation != null ? s.Transport.TransportNeed.StartLocation.City : string.Empty)
                        : (s.Transport.TransportOffer!.StartLocation != null ? s.Transport.TransportOffer.StartLocation.City : string.Empty)),
                DropoffCity = !s.Transport.TransportNeed.IsAd
                              && s.Transport.DropoffStop != null
                              && !s.Transport.DropoffStop.IsDeleted
                    ? s.Transport.DropoffStop.City
                    : (s.Transport.TransportNeed.IsAd
                        ? (s.Transport.TransportNeed.DestinationLocation != null ? s.Transport.TransportNeed.DestinationLocation.City : string.Empty)
                        : (s.Transport.TransportOffer!.DestinationLocation != null ? s.Transport.TransportOffer.DestinationLocation.City : string.Empty)),
                StopCities = !s.Transport.TransportNeed.IsAd
                    ? s.Transport.TransportOffer!.StopLocations!
                        .Where(st => !st.IsDeleted)
                        .OrderBy(st => st.OrderIndex)
                        .Select(st => st.City)
                        .ToList()
                    : new List<string>(),
                StartAt = s.Transport.TransportNeed.IsAd
                    ? s.Transport.TransportNeed.StartAt
                    : s.Transport.TransportOffer!.StartAt,
                EstimatedPickupAt = s.Transport.EstimatedPickupAt
                    ?? (s.Transport.PickupStopId == null
                        ? (s.Transport.TransportNeed.IsAd
                            ? s.Transport.TransportNeed.StartAt
                            : s.Transport.TransportOffer!.StartAt)
                        : null),
                Status = s.Transport.Status.ToString(),
                DriverFirstName = s.Transport.TransportOffer!.User!.FirstName,
                VehicleColor = s.Transport.TransportOffer.Vehicle != null
                    ? s.Transport.TransportOffer.Vehicle.Color
                    : null,
                VehicleMake = s.Transport.TransportOffer.Vehicle != null
                    ? s.Transport.TransportOffer.Vehicle.Make
                    : null,
                VehicleModel = s.Transport.TransportOffer.Vehicle != null
                    ? s.Transport.TransportOffer.Vehicle.Model
                    : null,
                VehiclePlate = s.Transport.TransportOffer.Vehicle != null
                    ? s.Transport.TransportOffer.Vehicle.Number
                    : null,
                ExpiresAtUtc = s.ExpiresAtUtc,
                LiveLocation = s.Transport.Status == ETransportStatus.Accepted
                               && (s.Transport.TransportOffer.IsAd ? s.Transport.TransportOffer.StartAt : s.Transport.TransportNeed.StartAt) <= liveLocLatestStartAt
                               && (s.Transport.TransportOffer.IsAd ? s.Transport.TransportOffer.StartAt : s.Transport.TransportNeed.StartAt) >= liveLocEarliestStartAt
                               && s.Transport.TransportOffer.LiveLatitude != null
                               && s.Transport.TransportOffer.LiveLongitude != null
                               && s.Transport.TransportOffer.LiveLocationUpdatedAtUtc != null
                               && s.Transport.TransportOffer.LiveLocationExpiresAtUtc != null
                               && s.Transport.TransportOffer.LiveLocationExpiresAtUtc > normalizedUtcNow
                    ? new LiveLocationModel
                    {
                        Latitude = s.Transport.TransportOffer.LiveLatitude.Value,
                        Longitude = s.Transport.TransportOffer.LiveLongitude.Value,
                        Heading = s.Transport.TransportOffer.LiveHeading,
                        UpdatedAtUtc = s.Transport.TransportOffer.LiveLocationUpdatedAtUtc.Value,
                        ExpiresAtUtc = s.Transport.TransportOffer.LiveLocationExpiresAtUtc.Value
                    }
                    : null
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<int> RevokeActiveForTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        RevokeForTransportAndUserAsync(transportId, userId, utcNow, onlyExpired: false, cancellationToken);

    public Task<int> RevokeExpiredForTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        RevokeForTransportAndUserAsync(transportId, userId, utcNow, onlyExpired: true, cancellationToken);

    private async Task<int> RevokeForTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        bool onlyExpired,
        CancellationToken cancellationToken)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(s => !s.IsDeleted
                            && s.TransportId == transportId
                            && s.CreatedByUserId == userId
                            && s.RevokedAtUtc == null
                            && (!onlyExpired || s.ExpiresAtUtc <= utcNow))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.RevokedAtUtc, utcNow)
                        .SetProperty(s => s.ModifiedAt, utcNow),
                    cancellationToken);
        }

        var items = await Queryable
            .Where(s => s.TransportId == transportId
                        && s.CreatedByUserId == userId
                        && s.RevokedAtUtc == null
                        && (!onlyExpired || s.ExpiresAtUtc <= utcNow))
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            item.RevokedAtUtc = utcNow;
        }

        return items.Count;
    }

    public async Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(s => !s.IsDeleted
                            && s.RevokedAtUtc == null
                            && (s.CreatedByUserId == userId
                                || DbContext.Transports.Any(t =>
                                    t.Id == s.TransportId
                                    && ((t.TransportOffer != null && t.TransportOffer.UserId == userId)
                                        || (t.TransportNeed != null && t.TransportNeed.UserId == userId)))))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.RevokedAtUtc, normalizedNow)
                        .SetProperty(s => s.ModifiedAt, normalizedNow),
                    cancellationToken);
        }

        var items = await Queryable
            .Where(s => s.RevokedAtUtc == null
                        && (s.CreatedByUserId == userId
                            || (s.Transport != null
                                && ((s.Transport.TransportOffer != null && s.Transport.TransportOffer.UserId == userId)
                                    || (s.Transport.TransportNeed != null && s.Transport.TransportNeed.UserId == userId)))))
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            item.RevokedAtUtc = normalizedNow;
        }

        return items.Count;
    }

    public async Task<int> ExpireActiveForTransportsAsync(
        IReadOnlyCollection<Guid> transportIds,
        DateTime maxExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (transportIds.Count == 0)
        {
            return 0;
        }

        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(s => !s.IsDeleted
                            && transportIds.Contains(s.TransportId)
                            && s.RevokedAtUtc == null
                            && s.ExpiresAtUtc > maxExpiresAtUtc)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(s => s.ExpiresAtUtc, maxExpiresAtUtc)
                        .SetProperty(s => s.ModifiedAt, maxExpiresAtUtc),
                    cancellationToken);
        }

        var items = await Queryable
            .Where(s => transportIds.Contains(s.TransportId)
                        && s.RevokedAtUtc == null
                        && s.ExpiresAtUtc > maxExpiresAtUtc)
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            item.ExpiresAtUtc = maxExpiresAtUtc;
        }

        return items.Count;
    }
}