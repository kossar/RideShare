using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportOfferRepository : ITransportOfferRepository
{
    private readonly AppDbContext _dbContext;

    public TransportOfferRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(
        Guid? filterUserId,
        Guid? viewerUserId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var canView = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var now = DateTime.UtcNow;

        var query = _dbContext.TransportOffer
            .AsNoTracking()
            .Where(to => !to.IsDeleted && to.StartAt > now && to.IsAd);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(to => to.UserId == filterUserId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(to => to.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(to => new TransportAdListModel
            {
                Id = to.Id,
                StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                PersonSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsTransportNeed = false,
                StartAt = to.StartAt,
                CreatedAt = to.CreatedAt,
                UserCanView = canView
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

        return await _dbContext.TransportOffer
            .AsNoTracking()
            .Where(to => !to.IsDeleted && to.StartAt > now && to.IsAd)
            .OrderByDescending(to => to.CreatedAt)
            .Take(count)
            .Select(to => new TransportAdListModel
            {
                Id = to.Id,
                StartLocationCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
                DestinationLocationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
                PersonSeatCount = to.AvailableSeatCount,
                Price = to.Price,
                IsTransportNeed = false,
                StartAt = to.StartAt,
                CreatedAt = to.CreatedAt,
                UserCanView = canView
            })
            .ToListAsync(cancellationToken);
    }

    public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;

        return _dbContext.TransportOffer
            .AsNoTracking()
            .Where(to => !to.IsDeleted && to.Id == id)
            .Select(to => new TransportOfferModel
            {
                Id = to.Id,
                UserId = to.UserId,
                CreatedAt = to.CreatedAt,
                IsOwner = hasViewer && to.UserId == viewerId,
                Poster = to.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = to.User.FirstName,
                        LastName = to.User.LastName,
                        Email = to.User.Email ?? string.Empty,
                        PhoneNumber = to.User.PhoneNumber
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
                        Description = to.StartLocation.Description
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
                        Description = to.DestinationLocation.Description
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
        return _dbContext.TransportOffer
            .AsNoTracking()
            .FirstOrDefaultAsync(to => !to.IsDeleted && to.Id == id, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportOffer
            .Include(to => to.StartLocation)
            .Include(to => to.DestinationLocation)
            .Include(to => to.Vehicle)
            .FirstOrDefaultAsync(to => !to.IsDeleted && to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportOffer
            .FirstOrDefaultAsync(to => !to.IsDeleted && to.IsAd && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportOffer
            .AsNoTracking()
            .AnyAsync(to => !to.IsDeleted && to.Id == id && to.UserId == userId, cancellationToken);
    }

    public TransportOffer Add(TransportOffer transportOffer) => _dbContext.TransportOffer.Add(transportOffer).Entity;

    public void Update(TransportOffer transportOffer) => _dbContext.TransportOffer.Update(transportOffer);

    public void Remove(TransportOffer transportOffer) => _dbContext.TransportOffer.Remove(transportOffer);
}