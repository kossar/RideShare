using Microsoft.EntityFrameworkCore;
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

    public async Task<IReadOnlyList<NotificationModel>> GetForUserAsync(
        Guid userId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(limit)
            .Select(n => new NotificationModel
            {
                Id = n.Id,
                Type = n.Type.ToString(),
                Title = n.Title,
                Body = n.Body,
                LinkUrl = n.LinkUrl,
                RelatedTransportId = n.RelatedTransportId,
                IsRead = n.ReadAt != null,
                ReadAt = n.ReadAt,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync(cancellationToken);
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
                (u.FirstName + " " + u.LastName).Trim()))
            .FirstOrDefaultAsync(cancellationToken);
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