using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public sealed record NotificationChannelPreference(
    bool EmailEnabled,
    bool PushEnabled,
    bool InAppEnabled)
{
    public static readonly NotificationChannelPreference Default = new(true, true, true);
}

public interface INotificationPreferenceRepository
{
    Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<NotificationChannelPreference> GetEffectivePreferenceAsync(
        Guid userId,
        ENotificationType type,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(
        IReadOnlyCollection<Guid> userIds,
        ENotificationType type,
        CancellationToken cancellationToken = default);

    UserNotificationPreference Add(UserNotificationPreference preference);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<string?> GetDepartureReminderMinutesRawAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task UpdateDepartureReminderMinutesRawAsync(
        Guid userId,
        string serializedMinutes,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default);
}