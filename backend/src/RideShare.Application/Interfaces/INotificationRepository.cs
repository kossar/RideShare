using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public sealed record NotificationRecipientInfo(
    Guid UserId,
    string? Email,
    string FullName,
    string? PreferredLocale = null);

public interface INotificationRepository
{
    Task<PagedResult<NotificationModel>> GetForUserAsync(
        Guid userId,
        int page,
        int pageSize,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<int> MarkAllAsReadAsync(
        Guid userId,
        DateTime readAtUtc,
        CancellationToken cancellationToken = default);

    Task<NotificationRecipientInfo?> GetRecipientInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default);

    Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(
        Guid transportId,
        Guid passengerUserId,
        Guid driverUserId,
        Domain.Enums.ENotificationType type,
        CancellationToken cancellationToken = default);

    Notification Add(Notification notification);
}