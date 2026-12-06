using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class NotificationService : INotificationService
{
    private const int DefaultLimit = 30;
    private const int MaxLimit = 100;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        ILogger<NotificationService> logger)
    {
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _logger = logger;
    }

    public async Task<NotificationsResponse> GetForUserAsync(
        Guid userId,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        var items = await _unitOfWork.Notifications.GetForUserAsync(userId, clampedLimit, cancellationToken);
        var unreadCount = await _unitOfWork.Notifications.GetUnreadCountAsync(userId, cancellationToken);

        return new NotificationsResponse
        {
            Items = items,
            UnreadCount = unreadCount
        };
    }

    public async Task<ServiceResult<NotificationModel>> MarkAsReadAsync(
        Guid notificationId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var notification = await _unitOfWork.Notifications.GetByIdAsync(notificationId, cancellationToken);
        if (notification == null)
        {
            return ServiceResult.NotFound<NotificationModel>("Notification not found.");
        }

        if (notification.UserId != actingUserId)
        {
            return ServiceResult.Forbidden<NotificationModel>("You are not authorized to access this notification.");
        }

        if (notification.ReadAt == null)
        {
            notification.ReadAt = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult.Ok(new NotificationModel
        {
            Id = notification.Id,
            Type = notification.Type.ToString(),
            Title = notification.Title,
            Body = notification.Body,
            LinkUrl = notification.LinkUrl,
            RelatedTransportId = notification.RelatedTransportId,
            IsRead = notification.ReadAt != null,
            ReadAt = notification.ReadAt,
            CreatedAt = notification.CreatedAt
        });
    }

    public async Task<MarkAllReadResponse> MarkAllAsReadAsync(
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var markedCount = await _unitOfWork.Notifications.MarkAllAsReadAsync(
            actingUserId,
            DateTime.UtcNow,
            cancellationToken);

        if (markedCount > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new MarkAllReadResponse { MarkedCount = markedCount };
    }

    public async Task NotifyAsync(
        Guid recipientUserId,
        ENotificationType type,
        string title,
        string body,
        string? linkUrl = null,
        Guid? relatedTransportId = null,
        CancellationToken cancellationToken = default)
    {
        var safeTitle = Truncate(title.Trim(), 160);
        var safeBody = Truncate(body.Trim(), 512);
        var safeLink = string.IsNullOrWhiteSpace(linkUrl) ? null : Truncate(linkUrl.Trim(), 256);

        var entity = new Notification
        {
            UserId = recipientUserId,
            Type = type,
            Title = safeTitle,
            Body = safeBody,
            LinkUrl = safeLink,
            RelatedTransportId = relatedTransportId
        };

        _unitOfWork.Notifications.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        try
        {
            var recipient = await _unitOfWork.Notifications.GetRecipientInfoAsync(recipientUserId, cancellationToken);
            if (recipient != null && !string.IsNullOrWhiteSpace(recipient.Email))
            {
                await _emailSender.SendAsync(
                    new EmailMessage(
                        recipient.Email,
                        recipient.FullName,
                        $"[Tahan KĆ¼Ć¼ti] {safeTitle}",
                        safeBody),
                    cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to deliver email notification of type {NotificationType} for user {UserId}.",
                type,
                recipientUserId);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}