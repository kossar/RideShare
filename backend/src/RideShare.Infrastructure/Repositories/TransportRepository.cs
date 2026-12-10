using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportRepository : BaseRepository<Transport>, ITransportRepository
{
    public TransportRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyList<TransportMatchModel>> GetMatchesForNeedAsync(
        Guid needId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.TransportNeedId == needId);

        if (onlySubmitterUserId.HasValue)
        {
            query = query.Where(t => t.UserId == onlySubmitterUserId.Value);
        }

        return await ProjectMatches(query, viewerUserId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransportMatchModel>> GetMatchesForOfferAsync(
        Guid offerId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId);

        if (onlySubmitterUserId.HasValue)
        {
            query = query.Where(t => t.UserId == onlySubmitterUserId.Value);
        }

        return await ProjectMatches(query, viewerUserId)
            .OrderByDescending(t => t.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
    }

    public Task<TransportMatchModel?> GetMatchDtoByIdAsync(
        Guid id,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Id == id);

        return ProjectMatches(query, viewerUserId).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(t => t.TransportNeed)
            .Include(t => t.TransportOffer)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
    }

    public async Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        if (transport.TransportOffer != null && transport.UserId == transport.TransportOffer.UserId)
        {
            await DbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"TransportNeed\" WHERE \"Id\" = {transport.TransportNeedId} FOR UPDATE",
                cancellationToken);
        }
        else
        {
            await DbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {transport.TransportOfferId} FOR UPDATE",
                cancellationToken);
        }

        // Reload tracked entities after acquiring the row lock so status/capacity reflect committed state.
        await DbContext.Entry(transport).ReloadAsync(cancellationToken);
        if (transport.TransportNeed != null)
        {
            await DbContext.Entry(transport.TransportNeed).ReloadAsync(cancellationToken);
        }

        if (transport.TransportOffer != null)
        {
            await DbContext.Entry(transport.TransportOffer).ReloadAsync(cancellationToken);
        }
    }

    public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Id == id
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted)
            .Select(t => new TransportChatAccessInfo(
                t.Id,
                t.Status,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportNeed.IsAd ? t.TransportNeedId : t.TransportOfferId,
                t.TransportNeed.IsAd))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Id == id
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted)
            .Select(t => new TransportReviewAccessInfo(
                t.Id,
                t.Status,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportNeedId == needId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportOfferId == offerId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportNeedId == needId
                     && t.Status == ETransportStatus.Accepted,
                cancellationToken);
    }

    public async Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId && t.Status == ETransportStatus.Accepted)
            .SumAsync(t => t.TransportNeed != null && !t.TransportNeed.IsDeleted ? t.TransportNeed.PersonCount : 0, cancellationToken);
    }

    public async Task<IReadOnlyList<ScheduleItemModel>> GetScheduleAsync(
        Guid userId,
        int limit,
        bool includePast = false,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var upcomingMatched = await ReadOnlyQueryable
            .Where(t => (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt) > now)
            .OrderBy(t => t.TransportNeed!.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt)
            .Take(limit)
            .Select(t => new ScheduleItemModel
            {
                Id = t.Id,
                TargetAdId = t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
                TargetAdType = t.TransportNeed.IsAd ? "Need" : "Offer",
                Role = t.TransportNeed.UserId == userId ? "Passenger" : "Driver",
                Status = t.Status.ToString(),
                OriginCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                OriginAddress = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.Address : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.Address : string.Empty),
                DestinationCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                StartAt = t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt,
                Price = t.TransportNeed.IsAd ? t.TransportOffer!.Price : t.TransportNeed.Price,
                SeatCount = t.TransportNeed.PersonCount,
                CounterpartUserId = t.TransportNeed.UserId == userId
                    ? t.TransportOffer!.UserId
                    : t.TransportNeed.UserId,
                CounterpartName = t.TransportNeed.UserId == userId
                    ? (t.TransportOffer!.User != null ? t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName : null)
                    : (t.TransportNeed.User != null ? t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName : null),
                UnreadMessageCount = t.ChatMessages != null
                    ? t.ChatMessages.Count(m => !m.IsDeleted && m.SenderId != userId && m.ReadAt == null)
                    : 0,
                HasReviewed = false,
                CanReview = false
            })
            .ToListAsync(cancellationToken);

        var openNeeds = await ReadOnlyQueryableFor<TransportNeed>()
            .Where(tn => tn.IsAd
                         && tn.UserId == userId
                         && tn.StartAt > now
                         && (tn.Transports == null || !tn.Transports.Any(t =>
                             !t.IsDeleted && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))))
            .OrderBy(tn => tn.StartAt)
            .Take(limit)
            .Select(tn => new ScheduleItemModel
            {
                Id = tn.Id,
                TargetAdId = tn.Id,
                TargetAdType = "Need",
                Role = "Passenger",
                Status = "Open",
                OriginCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                OriginAddress = tn.StartLocation != null ? tn.StartLocation.Address : string.Empty,
                DestinationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                StartAt = tn.StartAt,
                Price = tn.Price,
                SeatCount = tn.PersonCount,
                CounterpartUserId = null,
                CounterpartName = null
            })
            .ToListAsync(cancellationToken);

        var openOffers = await ReadOnlyQueryableFor<TransportOffer>()
            .Where(to => to.IsAd
                         && to.UserId == userId
                         && to.StartAt > now
                         && (to.Transports == null || !to.Transports.Any(t =>
                             !t.IsDeleted && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted))))
            .OrderBy(to => to.StartAt)
            .Take(limit)
            .Select(to => new ScheduleItemModel
            {
                Id = to.Id,
                TargetAdId = to.Id,
                TargetAdType = "Offer",
                Role = "Driver",
                Status = "Open",
                OriginCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                OriginAddress = to.StartLocation != null ? to.StartLocation.Address : string.Empty,
                DestinationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                StartAt = to.StartAt,
                Price = to.Price,
                SeatCount = to.AvailableSeatCount,
                CounterpartUserId = null,
                CounterpartName = null
            })
            .ToListAsync(cancellationToken);

        var upcoming = upcomingMatched
            .Concat(openNeeds)
            .Concat(openOffers)
            .OrderBy(x => x.StartAt)
            .Take(limit)
            .ToList();

        if (!includePast)
        {
            return upcoming;
        }

        var remainingCapacity = Math.Max(0, limit - upcoming.Count);
        if (remainingCapacity == 0)
        {
            return upcoming;
        }

        var pastMatched = await ReadOnlyQueryable
            .Where(t => (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt) <= now)
            .OrderByDescending(t => t.TransportNeed!.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt)
            .Take(remainingCapacity)
            .Select(t => new ScheduleItemModel
            {
                Id = t.Id,
                TargetAdId = t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
                TargetAdType = t.TransportNeed.IsAd ? "Need" : "Offer",
                Role = t.TransportNeed.UserId == userId ? "Passenger" : "Driver",
                Status = t.Status.ToString(),
                OriginCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                OriginAddress = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.Address : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.Address : string.Empty),
                DestinationCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                StartAt = t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt,
                Price = t.TransportNeed.IsAd ? t.TransportOffer!.Price : t.TransportNeed.Price,
                SeatCount = t.TransportNeed.PersonCount,
                CounterpartUserId = t.TransportNeed.UserId == userId
                    ? t.TransportOffer!.UserId
                    : t.TransportNeed.UserId,
                CounterpartName = t.TransportNeed.UserId == userId
                    ? (t.TransportOffer!.User != null ? t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName : null)
                    : (t.TransportNeed.User != null ? t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName : null),
                UnreadMessageCount = t.ChatMessages != null
                    ? t.ChatMessages.Count(m => !m.IsDeleted && m.SenderId != userId && m.ReadAt == null)
                    : 0,
                HasReviewed = t.Reviews != null && t.Reviews.Any(r => !r.IsDeleted && r.ReviewerId == userId),
                CanReview = t.Reviews == null || !t.Reviews.Any(r => !r.IsDeleted && r.ReviewerId == userId)
            })
            .ToListAsync(cancellationToken);

        upcoming.AddRange(pastMatched);
        return upcoming;
    }

    public async Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(
        DateTime cutoffUtc,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt) <= cutoffUtc)
            .OrderBy(t => t.TransportNeed!.IsAd ? t.TransportNeed.StartAt : t.TransportOffer!.StartAt)
            .ThenBy(t => t.Id)
            .Take(batchSize)
            .Select(t => new DueRideCompletionInfo(
                t.Id,
                t.TransportNeed!.UserId,
                t.TransportNeed.User != null ? t.TransportNeed.User.Email : null,
                t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : string.Empty,
                t.TransportNeed.User == null || t.TransportNeed.User.IsDeleted,
                t.TransportOffer!.UserId,
                t.TransportOffer.User != null ? t.TransportOffer.User.Email : null,
                t.TransportOffer.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : string.Empty,
                t.TransportOffer.User == null || t.TransportOffer.User.IsDeleted,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt,
                t.TransportNeedId,
                t.TransportOfferId))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var updated = await DbSet
                .Where(t => t.Id == transportId && !t.IsDeleted && t.Status == ETransportStatus.Accepted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Completed)
                        .SetProperty(t => t.ModifiedAt, completedAtUtc),
                    cancellationToken);
            return updated == 1;
        }

        var entity = await Queryable
            .FirstOrDefaultAsync(t => t.Id == transportId && t.Status == ETransportStatus.Accepted, cancellationToken);
        if (entity == null)
        {
            return false;
        }

        entity.Status = ETransportStatus.Completed;
        await DbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<int> GetCompletedRidesCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        return ReadOnlyQueryable
            .Where(t => t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.Status == ETransportStatus.Completed
                            || (t.Status == ETransportStatus.Accepted
                                && (t.TransportNeed.IsAd ? t.TransportNeed.StartAt : t.TransportOffer.StartAt) <= now)))
            .CountAsync(cancellationToken);
    }

    private static IQueryable<TransportMatchModel> ProjectMatches(IQueryable<Transport> query, Guid viewerUserId)
    {
        return query.Select(t => new TransportMatchModel
        {
            Id = t.Id,
            TransportNeedId = t.TransportNeedId,
            TransportOfferId = t.TransportOfferId,
            SubmitterUserId = t.UserId,
            Status = t.Status.ToString(),
            CreatedAt = t.CreatedAt,
            PersonCount = t.TransportNeed != null ? t.TransportNeed.PersonCount : 0,
            AvailableSeatCount = t.TransportOffer != null ? t.TransportOffer.AvailableSeatCount : 0,
            Price = t.TransportNeed != null && t.TransportNeed.IsAd
                ? (t.TransportOffer != null ? t.TransportOffer.Price : 0)
                : (t.TransportNeed != null ? t.TransportNeed.Price : 0),
            Description = t.TransportNeed != null && t.TransportNeed.IsAd
                ? (t.TransportOffer != null ? t.TransportOffer.Description : null)
                : (t.TransportNeed != null ? t.TransportNeed.Description : null),
            Vehicle = t.TransportOffer != null && t.TransportOffer.Vehicle != null
                ? new CreateUpdateVehicleModel
                {
                    Id = t.TransportOffer.Vehicle.Id,
                    Make = t.TransportOffer.Vehicle.Make,
                    Model = t.TransportOffer.Vehicle.Model,
                    Number = t.TransportOffer.Vehicle.Number
                }
                : null,
            Submitter = t.User != null
                ? new PosterContactModel
                {
                    FirstName = t.User.FirstName,
                    LastName = t.User.LastName,
                    Email = t.User.Email ?? string.Empty,
                    PhoneNumber = t.User.PhoneNumber,
                    EmailConfirmed = t.User.EmailConfirmed,
                    ReviewCount = t.User.ReviewsReceived != null
                        ? t.User.ReviewsReceived.Count(r => !r.IsDeleted)
                        : 0,
                    AverageRating = t.User.ReviewsReceived != null
                        ? t.User.ReviewsReceived.Where(r => !r.IsDeleted).Average(r => (double?)r.Rating)
                        : null
                }
                : null,
            CanDecide = t.Status == ETransportStatus.Submitted
                && t.UserId != viewerUserId
                && (
                    (t.TransportNeed != null && t.TransportNeed.UserId == viewerUserId)
                    || (t.TransportOffer != null && t.TransportOffer.UserId == viewerUserId)
                ),
            CanCancel = (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                && (
                    t.UserId == viewerUserId
                    || (t.TransportNeed != null && t.TransportNeed.UserId == viewerUserId)
                    || (t.TransportOffer != null && t.TransportOffer.UserId == viewerUserId)
                ),
            UnreadMessageCount = t.ChatMessages != null
                ? t.ChatMessages.Count(m => !m.IsDeleted && m.SenderId != viewerUserId && m.ReadAt == null)
                : 0
        });
    }
}