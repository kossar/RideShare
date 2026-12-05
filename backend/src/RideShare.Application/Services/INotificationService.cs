using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public interface INotificationService
{
    Task<NotificationsResponse> GetForUserAsync(
        Guid userId,
        int limit = 30,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<NotificationModel>> MarkAsReadAsync(
        Guid notificationId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<MarkAllReadResponse> MarkAllAsReadAsync(
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task NotifyAsync(
        Guid recipientUserId,
        ENotificationType type,
        string title,
        string body,
        string? linkUrl = null,
        Guid? relatedTransportId = null,
        CancellationToken cancellationToken = default);
}