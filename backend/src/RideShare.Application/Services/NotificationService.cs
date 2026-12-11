using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class NotificationService : INotificationService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly ILogger<NotificationService> _logger;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly IPushNotificationSender _pushNotificationSender;

    public NotificationService(
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        ILogger<NotificationService> logger,
        IRealtimeNotifier? realtimeNotifier = null,
        IPushNotificationSender? pushNotificationSender = null)
    {
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _pushNotificationSender = pushNotificationSender ?? NullPushNotificationSender.Instance;
    }

    public async Task<NotificationsResponse> GetForUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var paged = await _unitOfWork.Notifications.GetForUserAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            unreadOnly,
            cancellationToken);
        var unreadCount = unreadOnly
            ? paged.TotalCount
            : await _unitOfWork.Notifications.GetUnreadCountAsync(userId, cancellationToken);

        return new NotificationsResponse
        {
            Items = paged.Items,
            UnreadCount = unreadCount,
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalCount = paged.TotalCount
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

    public async Task<NotificationPreferencesResponse> GetPreferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var stored = await _unitOfWork.NotificationPreferences.GetAllForUserReadOnlyAsync(userId, cancellationToken);
        return BuildPreferencesResponse(stored.ToDictionary(p => p.NotificationType));
    }

    public async Task<NotificationPreferencesResponse> UpdatePreferencesAsync(
        Guid userId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.NotificationPreferences.GetAllForUserForUpdateAsync(userId, cancellationToken);
        var byType = existing.ToDictionary(p => p.NotificationType);

        foreach (var item in request.Preferences)
        {
            var type = Enum.Parse<ENotificationType>(item.Type.Trim(), ignoreCase: true);
            if (byType.TryGetValue(type, out var pref))
            {
                pref.EmailEnabled = item.EmailEnabled;
                pref.PushEnabled = item.PushEnabled;
                pref.InAppEnabled = item.InAppEnabled;
            }
            else
            {
                pref = new UserNotificationPreference
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    NotificationType = type,
                    EmailEnabled = item.EmailEnabled,
                    PushEnabled = item.PushEnabled,
                    InAppEnabled = item.InAppEnabled
                };
                _unitOfWork.NotificationPreferences.Add(pref);
                byType[type] = pref;
            }
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return BuildPreferencesResponse(byType);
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

        var pref = await _unitOfWork.NotificationPreferences.GetEffectivePreferenceAsync(
            recipientUserId,
            type,
            cancellationToken);

        if (pref.InAppEnabled)
        {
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
            try
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                _unitOfWork.Detach(entity);
                throw;
            }

            await SendRealtimeNotificationSafelyAsync(
                recipientUserId,
                ToModel(entity),
                cancellationToken);
        }

        if (pref.EmailEnabled)
        {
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

        if (pref.PushEnabled)
        {
            var targets = await _unitOfWork.UserDevices.GetPushTargetsForUserAsync(recipientUserId, cancellationToken);
            foreach (var target in targets)
            {
                await SendPushSafelyAsync(
                    type,
                    new PushNotificationMessage(
                        target.UserId,
                        target.Platform,
                        target.PushToken,
                        safeTitle,
                        safeBody,
                        safeLink,
                        relatedTransportId,
                        type.ToString()),
                    cancellationToken);
            }
        }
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

        var distinctUserIds = recipients.Select(r => r.RecipientUserId).Distinct().ToArray();
        var prefsByUser = await _unitOfWork.NotificationPreferences.GetEffectivePreferencesAsync(
            distinctUserIds,
            type,
            cancellationToken);

        var pushUserIds = distinctUserIds
            .Where(uid => (prefsByUser.GetValueOrDefault(uid) ?? NotificationChannelPreference.Default).PushEnabled)
            .ToArray();

        Dictionary<Guid, List<UserPushTarget>> pushTargetsByUser = new();
        if (pushUserIds.Length > 0)
        {
            var targets = await _unitOfWork.UserDevices.GetPushTargetsForUsersAsync(pushUserIds, cancellationToken);
            foreach (var target in targets)
            {
                if (!pushTargetsByUser.TryGetValue(target.UserId, out var list))
                {
                    list = new List<UserPushTarget>();
                    pushTargetsByUser[target.UserId] = list;
                }

                list.Add(target);
            }
        }

        var createdNotifications = new List<Notification>(recipients.Count);
        var emailPayloads = new List<(Guid UserId, EmailMessage Message)>(recipients.Count);
        var pushPayloads = new List<PushNotificationMessage>();

        foreach (var recipient in recipients)
        {
            var safeTitle = Truncate(recipient.Title.Trim(), 160);
            var safeBody = Truncate(recipient.Body.Trim(), 512);
            var safeLink = string.IsNullOrWhiteSpace(recipient.LinkUrl)
                ? null
                : Truncate(recipient.LinkUrl.Trim(), 256);

            var pref = prefsByUser.GetValueOrDefault(recipient.RecipientUserId)
                       ?? NotificationChannelPreference.Default;

            if (pref.InAppEnabled)
            {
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
            }

            if (pref.EmailEnabled && !string.IsNullOrWhiteSpace(recipient.RecipientEmail))
            {
                emailPayloads.Add((
                    recipient.RecipientUserId,
                    new EmailMessage(
                        recipient.RecipientEmail,
                        recipient.RecipientFullName,
                        $"[Tahan Küüti] {safeTitle}",
                        safeBody)));
            }

            if (pref.PushEnabled
                && pushTargetsByUser.TryGetValue(recipient.RecipientUserId, out var userTargets))
            {
                foreach (var target in userTargets)
                {
                    pushPayloads.Add(new PushNotificationMessage(
                        target.UserId,
                        target.Platform,
                        target.PushToken,
                        safeTitle,
                        safeBody,
                        safeLink,
                        recipient.RelatedTransportId,
                        type.ToString()));
                }
            }
        }

        if (createdNotifications.Count > 0)
        {
            try
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch
            {
                foreach (var created in createdNotifications)
                {
                    _unitOfWork.Detach(created);
                }

                throw;
            }

            foreach (var created in createdNotifications)
            {
                await SendRealtimeNotificationSafelyAsync(
                    created.UserId,
                    ToModel(created),
                    cancellationToken);
            }
        }

        foreach (var (userId, message) in emailPayloads)
        {
            await SendEmailSafelyAsync(type, userId, _ => Task.FromResult<EmailMessage?>(message), cancellationToken);
        }

        foreach (var push in pushPayloads)
        {
            await SendPushSafelyAsync(type, push, cancellationToken);
        }
    }

    private async Task SendRealtimeNotificationSafelyAsync(
        Guid recipientUserId,
        NotificationModel model,
        CancellationToken cancellationToken)
    {
        try
        {
            await _realtimeNotifier.NotifyNotificationCreatedAsync(
                recipientUserId,
                model,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to push realtime notification {NotificationId} for user {UserId}.",
                model.Id,
                recipientUserId);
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

    private async Task SendPushSafelyAsync(
        ENotificationType type,
        PushNotificationMessage message,
        CancellationToken cancellationToken)
    {
        try
        {
            await _pushNotificationSender.SendAsync(message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to deliver push notification of type {NotificationType} for user {UserId} on platform {Platform}.",
                type,
                message.UserId,
                message.Platform);
        }
    }

    private static NotificationPreferencesResponse BuildPreferencesResponse(
        Dictionary<ENotificationType, UserNotificationPreference> byType)
    {
        var items = Enum.GetValues<ENotificationType>()
            .OrderBy(t => (int)t)
            .Select(t => byType.TryGetValue(t, out var pref)
                ? new NotificationPreferenceModel
                {
                    Type = t.ToString(),
                    EmailEnabled = pref.EmailEnabled,
                    PushEnabled = pref.PushEnabled,
                    InAppEnabled = pref.InAppEnabled
                }
                : new NotificationPreferenceModel
                {
                    Type = t.ToString(),
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                })
            .ToArray();

        return new NotificationPreferencesResponse { Preferences = items };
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