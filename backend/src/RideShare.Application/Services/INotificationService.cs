using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public sealed record NotificationRecipientPayload(
    Guid RecipientUserId,
    string? RecipientEmail,
    string RecipientFullName,
    string Title,
    string Body,
    string? LinkUrl = null,
    Guid? RelatedTransportId = null);

public interface INotificationService
{
    Task<NotificationsResponse> GetForUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<NotificationModel>> MarkAsReadAsync(
        Guid notificationId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<MarkAllReadResponse> MarkAllAsReadAsync(
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<NotificationPreferencesResponse> GetPreferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<NotificationPreferencesResponse> UpdatePreferencesAsync(
        Guid userId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default);

    Task NotifyAsync(
        Guid recipientUserId,
        ENotificationType type,
        string title,
        string body,
        string? linkUrl = null,
        Guid? relatedTransportId = null,
        CancellationToken cancellationToken = default);

    Task NotifyManyAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> recipients,
        CancellationToken cancellationToken = default);
}