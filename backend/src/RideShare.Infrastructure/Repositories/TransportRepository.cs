using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportRepository : ITransportRepository
{
    private readonly AppDbContext _dbContext;

    public TransportRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<TransportMatchModel>> GetMatchesForNeedAsync(
        Guid needId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted && t.TransportNeedId == needId);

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
        var query = _dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted && t.TransportOfferId == offerId);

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
        var query = _dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted && t.Id == id);

        return ProjectMatches(query, viewerUserId).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transports
            .Include(t => t.TransportNeed)
            .Include(t => t.TransportOffer)
            .FirstOrDefaultAsync(t => !t.IsDeleted && t.Id == id, cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transports
            .AsNoTracking()
            .AnyAsync(
                t => !t.IsDeleted
                     && t.TransportNeedId == needId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transports
            .AsNoTracking()
            .AnyAsync(
                t => !t.IsDeleted
                     && t.TransportOfferId == offerId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Transports
            .AsNoTracking()
            .AnyAsync(
                t => !t.IsDeleted
                     && t.TransportNeedId == needId
                     && t.Status == ETransportStatus.Accepted,
                cancellationToken);
    }

    public async Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        return await _dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted && t.TransportOfferId == offerId && t.Status == ETransportStatus.Accepted)
            .SumAsync(t => t.TransportNeed != null ? t.TransportNeed.PersonCount : 0, cancellationToken);
    }

    public Transport Add(Transport transport) => _dbContext.Transports.Add(transport).Entity;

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
                    PhoneNumber = t.User.PhoneNumber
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
                )
        });
    }
}