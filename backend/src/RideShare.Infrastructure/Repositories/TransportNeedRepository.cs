using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class TransportNeedRepository : ITransportNeedRepository
{
    private readonly AppDbContext _dbContext;

    public TransportNeedRepository(AppDbContext dbContext)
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

        var query = _dbContext.TransportNeed
            .AsNoTracking()
            .Where(tn => !tn.IsDeleted && tn.StartAt > now && tn.IsAd);

        if (filterUserId.HasValue && filterUserId.Value != Guid.Empty)
        {
            query = query.Where(tn => tn.UserId == filterUserId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(tn => tn.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(tn => new TransportAdListModel
            {
                Id = tn.Id,
                StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                PersonSeatCount = tn.PersonCount,
                Price = tn.Price,
                IsTransportNeed = true,
                StartAt = tn.StartAt,
                CreatedAt = tn.CreatedAt,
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

        return await _dbContext.TransportNeed
            .AsNoTracking()
            .Where(tn => !tn.IsDeleted && tn.StartAt > now && tn.IsAd)
            .OrderByDescending(tn => tn.CreatedAt)
            .Take(count)
            .Select(tn => new TransportAdListModel
            {
                Id = tn.Id,
                StartLocationCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
                DestinationLocationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
                PersonSeatCount = tn.PersonCount,
                Price = tn.Price,
                IsTransportNeed = true,
                StartAt = tn.StartAt,
                CreatedAt = tn.CreatedAt,
                UserCanView = canView
            })
            .ToListAsync(cancellationToken);
    }

    public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default)
    {
        var hasViewer = viewerUserId.HasValue && viewerUserId.Value != Guid.Empty;
        var viewerId = viewerUserId ?? Guid.Empty;

        return _dbContext.TransportNeed
            .AsNoTracking()
            .Where(tn => !tn.IsDeleted && tn.Id == id)
            .Select(tn => new TransportNeedModel
            {
                Id = tn.Id,
                UserId = tn.UserId,
                CreatedAt = tn.CreatedAt,
                IsOwner = hasViewer && tn.UserId == viewerId,
                Poster = tn.User == null
                    ? null
                    : new PosterContactModel
                    {
                        FirstName = tn.User.FirstName,
                        LastName = tn.User.LastName,
                        Email = tn.User.Email ?? string.Empty,
                        PhoneNumber = tn.User.PhoneNumber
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
                        Description = tn.StartLocation.Description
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
                        Description = tn.DestinationLocation.Description
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportNeed
            .AsNoTracking()
            .FirstOrDefaultAsync(tn => !tn.IsDeleted && tn.Id == id, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportNeed
            .Include(tn => tn.StartLocation)
            .Include(tn => tn.DestinationLocation)
            .FirstOrDefaultAsync(tn => !tn.IsDeleted && tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportNeed
            .FirstOrDefaultAsync(tn => !tn.IsDeleted && tn.IsAd && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.TransportNeed
            .AsNoTracking()
            .AnyAsync(tn => !tn.IsDeleted && tn.Id == id && tn.UserId == userId, cancellationToken);
    }

    public TransportNeed Add(TransportNeed transportNeed) => _dbContext.TransportNeed.Add(transportNeed).Entity;

    public void Update(TransportNeed transportNeed) => _dbContext.TransportNeed.Update(transportNeed);

    public void Remove(TransportNeed transportNeed) => _dbContext.TransportNeed.Remove(transportNeed);
}