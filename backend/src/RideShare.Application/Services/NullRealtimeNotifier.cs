using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed class NullRealtimeNotifier : IRealtimeNotifier
{
    public static readonly NullRealtimeNotifier Instance = new();

    public Task NotifyChatMessageReceivedAsync(
        Guid transportId,
        ChatMessageModel message,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NotifyNotificationCreatedAsync(
        Guid recipientUserId,
        NotificationModel notification,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NotifyMatchStatusChangedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NotifyRideCheckInUpdatedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        RideCheckInUpdatedEvent rideCheckInUpdated,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task NotifyRideLocationUpdatedAsync(
        IReadOnlyCollection<Guid> passengerUserIds,
        RideLocationUpdatedEvent rideLocationUpdated,
        CancellationToken cancellationToken = default) => Task.CompletedTask;
}