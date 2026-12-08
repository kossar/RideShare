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
    private readonly IRealtimeNotifier _realtimeNotifier;

    public NotificationService(
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        ILogger<NotificationService> logger,
        IRealtimeNotifier? realtimeNotifier = null)
    {
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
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

        return ServiceResult.Ok(ToModel(notification));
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

        await _realtimeNotifier.NotifyNotificationCreatedAsync(
            recipientUserId,
            ToModel(entity),
            cancellationToken);

        await SendEmailSafelyAsync(
            type,
            recipientUserId,
            async ct =>
            {
                var recipient = await _unitOfWork.Notifications.GetRecipientInfoAsync(recipientUserId, ct);
                return recipient == null || string.IsNullOrWhiteSpace(recipient.Email)
                    ? null
                    : new EmailMessage(
                        recipient.Email,
                        recipient.FullName,
                        $"[Tahan Küüti] {safeTitle}",
                        safeBody);
            },
            cancellationToken);
    }

    public async Task NotifyManyAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> recipients,
        CancellationToken cancellationToken = default)
    {
        if (recipients.Count == 0)
        {
            return;
        }

        var createdNotifications = new List<Notification>(recipients.Count);
        var emailPayloads = new List<(Guid UserId, EmailMessage Message)>(recipients.Count);
        foreach (var recipient in recipients)
        {
            var safeTitle = Truncate(recipient.Title.Trim(), 160);
            var safeBody = Truncate(recipient.Body.Trim(), 512);
            var safeLink = string.IsNullOrWhiteSpace(recipient.LinkUrl)
                ? null
                : Truncate(recipient.LinkUrl.Trim(), 256);

            var entity = new Notification
            {
                UserId = recipient.RecipientUserId,
                Type = type,
                Title = safeTitle,
                Body = safeBody,
                LinkUrl = safeLink,
                RelatedTransportId = recipient.RelatedTransportId
            };
            _unitOfWork.Notifications.Add(entity);
            createdNotifications.Add(entity);

            if (!string.IsNullOrWhiteSpace(recipient.RecipientEmail))
            {
                emailPayloads.Add((
                    recipient.RecipientUserId,
                    new EmailMessage(
                        recipient.RecipientEmail,
                        recipient.RecipientFullName,
                        $"[Tahan Küüti] {safeTitle}",
                        safeBody)));
            }
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        foreach (var created in createdNotifications)
        {
            await _realtimeNotifier.NotifyNotificationCreatedAsync(
                created.UserId,
                ToModel(created),
                cancellationToken);
        }

        foreach (var (userId, message) in emailPayloads)
        {
            await SendEmailSafelyAsync(type, userId, _ => Task.FromResult<EmailMessage?>(message), cancellationToken);
        }
    }

    private async Task SendEmailSafelyAsync(
        ENotificationType type,
        Guid recipientUserId,
        Func<CancellationToken, Task<EmailMessage?>> buildMessageAsync,
        CancellationToken cancellationToken)
    {
        try
        {
            var message = await buildMessageAsync(cancellationToken);
            if (message != null)
            {
                await _emailSender.SendAsync(message, cancellationToken);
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

    private static NotificationModel ToModel(Notification notification) => new()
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
    };

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}