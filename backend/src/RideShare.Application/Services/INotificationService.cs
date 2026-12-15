using RideShare.Application.Common;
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
    Guid? RelatedTransportId = null,
    NotificationTemplate? Template = null,
    string? PreferredLocale = null);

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

    Task NotifyTemplatedAsync(
        Guid recipientUserId,
        ENotificationType type,
        NotificationTemplate notificationTemplate,
        string? linkUrl = null,
        Guid? relatedTransportId = null,
        CancellationToken cancellationToken = default)
    {
        var rendered = NotificationLocalizer.Render(notificationTemplate, SupportedLocales.DefaultLocale);
        return NotifyAsync(
            recipientUserId,
            type,
            rendered.Title,
            rendered.Body,
            linkUrl,
            relatedTransportId,
            cancellationToken);
    }

    Task NotifyManyTemplatedAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> recipients,
        CancellationToken cancellationToken = default) =>
        NotifyManyAsync(type, recipients, cancellationToken);
}