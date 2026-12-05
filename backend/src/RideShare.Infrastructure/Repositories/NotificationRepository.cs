using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class NotificationRepository : INotificationRepository
{
    private readonly AppDbContext _dbContext;

    public NotificationRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<NotificationModel>> GetForUserAsync(
        Guid userId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.Notifications
            .AsNoTracking()
            .Where(n => !n.IsDeleted && n.UserId == userId)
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
        return _dbContext.Notifications
            .AsNoTracking()
            .CountAsync(n => !n.IsDeleted && n.UserId == userId && n.ReadAt == null, cancellationToken);
    }

    public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Notifications
            .FirstOrDefaultAsync(n => !n.IsDeleted && n.Id == id, cancellationToken);
    }

    public async Task<int> MarkAllAsReadAsync(
        Guid userId,
        DateTime readAtUtc,
        CancellationToken cancellationToken = default)
    {
        var unread = await _dbContext.Notifications
            .Where(n => !n.IsDeleted && n.UserId == userId && n.ReadAt == null)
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
        return _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new NotificationRecipientInfo(
                u.Id,
                u.Email,
                (u.FirstName + " " + u.LastName).Trim()))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Notification Add(Notification notification) => _dbContext.Notifications.Add(notification).Entity;
}