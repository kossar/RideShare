using Microsoft.AspNetCore.SignalR;
using RideShare.API.Hubs;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;

namespace RideShare.API.Services;

internal sealed class SignalRRealtimeNotifier : IRealtimeNotifier
{
    private readonly IHubContext<RidesHub> _hubContext;
    private readonly ILogger<SignalRRealtimeNotifier> _logger;

    public SignalRRealtimeNotifier(
        IHubContext<RidesHub> hubContext,
        ILogger<SignalRRealtimeNotifier> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public Task NotifyChatMessageReceivedAsync(
        Guid transportId,
        ChatMessageModel message,
        CancellationToken cancellationToken = default)
    {
        return SendSafelyAsync(
            () => _hubContext.Clients
                .Group(RidesHub.GetRideGroupName(transportId))
                .SendAsync(RidesHub.Events.ChatMessageReceived, message, cancellationToken),
            RidesHub.Events.ChatMessageReceived,
            cancellationToken);
    }

    public Task NotifyNotificationCreatedAsync(
        Guid recipientUserId,
        NotificationModel notification,
        CancellationToken cancellationToken = default)
    {
        return SendSafelyAsync(
            () => _hubContext.Clients
                .Group(RidesHub.GetUserGroupName(recipientUserId))
                .SendAsync(RidesHub.Events.NotificationCreated, notification, cancellationToken),
            RidesHub.Events.NotificationCreated,
            cancellationToken);
    }

    public Task NotifyMatchStatusChangedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        CancellationToken cancellationToken = default)
    {
        var groupNames = participantUserIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Select(RidesHub.GetUserGroupName)
            .ToArray();

        if (groupNames.Length == 0)
        {
            return Task.CompletedTask;
        }

        return SendSafelyAsync(
            () => _hubContext.Clients
                .Groups(groupNames)
                .SendAsync(RidesHub.Events.MatchStatusChanged, matchStatusChanged, cancellationToken),
            RidesHub.Events.MatchStatusChanged,
            cancellationToken);
    }

    public Task NotifyRideCheckInUpdatedAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        RideCheckInUpdatedEvent rideCheckInUpdated,
        CancellationToken cancellationToken = default)
    {
        var groupNames = participantUserIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Select(RidesHub.GetUserGroupName)
            .ToArray();

        if (groupNames.Length == 0)
        {
            return Task.CompletedTask;
        }

        return SendSafelyAsync(
            () => _hubContext.Clients
                .Groups(groupNames)
                .SendAsync(RidesHub.Events.RideCheckInUpdated, rideCheckInUpdated, cancellationToken),
            RidesHub.Events.RideCheckInUpdated,
            cancellationToken);
    }

    public Task NotifyRideLocationUpdatedAsync(
        IReadOnlyCollection<Guid> passengerUserIds,
        RideLocationUpdatedEvent rideLocationUpdated,
        CancellationToken cancellationToken = default)
    {
        var groupNames = passengerUserIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Select(RidesHub.GetUserGroupName)
            .ToArray();

        if (groupNames.Length == 0)
        {
            return Task.CompletedTask;
        }

        return SendSafelyAsync(
            () => _hubContext.Clients
                .Groups(groupNames)
                .SendAsync(RidesHub.Events.RideLocationUpdated, rideLocationUpdated, cancellationToken),
            RidesHub.Events.RideLocationUpdated,
            cancellationToken);
    }

    private async Task SendSafelyAsync(
        Func<Task> sendAsync,
        string eventName,
        CancellationToken cancellationToken)
    {
        try
        {
            await sendAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to broadcast SignalR event {EventName}.", eventName);
        }
    }
}