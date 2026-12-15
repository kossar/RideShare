using Microsoft.EntityFrameworkCore;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class NotificationRepository : BaseRepository<Notification>, INotificationRepository
{
    public NotificationRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<PagedResult<NotificationModel>> GetForUserAsync(
        Guid userId,
        int page,
        int pageSize,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ReadOnlyQueryable.Where(n => n.UserId == userId);
        if (unreadOnly)
        {
            query = query.Where(n => n.ReadAt == null);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<NotificationModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var rows = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(n => new
            {
                n.Id,
                Type = n.Type.ToString(),
                n.Title,
                n.Body,
                n.TemplateKey,
                n.TemplateParamsJson,
                n.LinkUrl,
                n.RelatedTransportId,
                IsRead = n.ReadAt != null,
                n.ReadAt,
                n.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(n => new NotificationModel
            {
                Id = n.Id,
                Type = n.Type,
                Title = n.Title,
                Body = n.Body,
                TemplateKey = n.TemplateKey,
                TemplateParams = NotificationTemplate.DeserializeParams(n.TemplateParamsJson),
                LinkUrl = n.LinkUrl,
                RelatedTransportId = n.RelatedTransportId,
                IsRead = n.IsRead,
                ReadAt = n.ReadAt,
                CreatedAt = n.CreatedAt
            })
            .ToList();

        return new PagedResult<NotificationModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .CountAsync(n => n.UserId == userId && n.ReadAt == null, cancellationToken);
    }

    public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(n => n.Id == id, cancellationToken);
    }

    public async Task<int> MarkAllAsReadAsync(
        Guid userId,
        DateTime readAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(n => !n.IsDeleted && n.UserId == userId && n.ReadAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(n => n.ReadAt, readAtUtc)
                        .SetProperty(n => n.ModifiedAt, readAtUtc),
                    cancellationToken);
        }

        var unread = await Queryable
            .Where(n => n.UserId == userId && n.ReadAt == null)
            .ToListAsync(cancellationToken);

        foreach (var notification in unread)
        {
            notification.ReadAt = readAtUtc;
        }

        return unread.Count;
    }

    public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return DbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => new NotificationRecipientInfo(
                u.Id,
                u.Email,
                (u.FirstName + " " + u.LastName).Trim(),
                u.PreferredLocale))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, string?>();
        }

        return await DbContext.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id) && !u.IsDeleted)
            .Select(u => new { u.Id, u.PreferredLocale })
            .ToDictionaryAsync(x => x.Id, x => x.PreferredLocale, cancellationToken);
    }

    public async Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(
        Guid transportId,
        Guid passengerUserId,
        Guid driverUserId,
        ENotificationType type,
        CancellationToken cancellationToken = default)
    {
        var userIds = await ReadOnlyQueryable
            .Where(n => (n.UserId == passengerUserId || n.UserId == driverUserId)
                        && n.RelatedTransportId == transportId
                        && n.Type == type)
            .Select(n => n.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return userIds.ToHashSet();
    }
}