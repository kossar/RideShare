using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Interfaces;

public interface IRealtimeNotifier
{
    Task NotifyChatMessageReceivedAsync(
        Guid transportId,
        ChatMessageModel message,
        CancellationToken cancellationToken = default);

    Task NotifyNotificationCreatedAsync(
        Guid recipientUserId,
        NotificationModel notification,
        CancellationToken cancellationToken = default);

    Task NotifyMatchStatusChangedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        CancellationToken cancellationToken = default);

    Task NotifyRideCheckInUpdatedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        RideCheckInUpdatedEvent rideCheckInUpdated,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    Task NotifyRideLocationUpdatedAsync(
        IReadOnlyCollection<Guid> passengerUserIds,
        RideLocationUpdatedEvent rideLocationUpdated,
        CancellationToken cancellationToken = default) => Task.CompletedTask;
}