using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public interface IPostCommitDispatcher
{
    Task NotifyTemplatedSafelyAsync(
        Guid recipientUserId,
        ENotificationType type,
        NotificationTemplate notificationTemplate,
        string? linkUrl,
        Guid? relatedTransportId,
        ILogger? logger = null,
        string? failureContext = null,
        CancellationToken cancellationToken = default);

    Task NotifyManyTemplatedSafelyAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> payloads,
        ILogger? logger = null,
        string? failureContext = null,
        CancellationToken cancellationToken = default);

    Task BroadcastMatchStatusChangedSafelyAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        ILogger? logger = null,
        CancellationToken cancellationToken = default);

    Task BroadcastRideCheckInUpdatedSafelyAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        RideCheckInUpdatedEvent checkInUpdated,
        ILogger? logger = null,
        CancellationToken cancellationToken = default);

    Task BroadcastChatMessageSafelyAsync(
        Guid transportId,
        ChatMessageModel message,
        ILogger? logger = null,
        CancellationToken cancellationToken = default);

    Task<bool> RunUnitOfWorkEffectSafelyAsync(
        Func<CancellationToken, Task> action,
        string failureContext,
        ILogger? logger = null,
        CancellationToken cancellationToken = default);

    Task<T> RunUnitOfWorkQuerySafelyAsync<T>(
        Func<CancellationToken, Task<T>> query,
        T fallback,
        string failureContext,
        ILogger? logger = null,
        CancellationToken cancellationToken = default);
}

public sealed class PostCommitDispatcher : IPostCommitDispatcher
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly ILogger<PostCommitDispatcher> _logger;

    public PostCommitDispatcher(
        IUnitOfWork unitOfWork,
        INotificationService? notificationService = null,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<PostCommitDispatcher>? logger = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _logger = logger ?? NullLogger<PostCommitDispatcher>.Instance;
    }

    public Task NotifyTemplatedSafelyAsync(
        Guid recipientUserId,
        ENotificationType type,
        NotificationTemplate notificationTemplate,
        string? linkUrl,
        Guid? relatedTransportId,
        ILogger? logger = null,
        string? failureContext = null,
        CancellationToken cancellationToken = default)
    {
        if (_notificationService == null)
        {
            return Task.CompletedTask;
        }

        return RunUnitOfWorkEffectSafelyAsync(
            ct => _notificationService.NotifyTemplatedAsync(
                recipientUserId,
                type,
                notificationTemplate,
                linkUrl,
                relatedTransportId,
                ct),
            failureContext ?? $"Failed to dispatch {type} notification for transport {relatedTransportId} to user {recipientUserId}.",
            logger,
            cancellationToken);
    }

    public Task NotifyManyTemplatedSafelyAsync(
        ENotificationType type,
        IReadOnlyList<NotificationRecipientPayload> payloads,
        ILogger? logger = null,
        string? failureContext = null,
        CancellationToken cancellationToken = default)
    {
        if (_notificationService == null || payloads.Count == 0)
        {
            return Task.CompletedTask;
        }

        return RunUnitOfWorkEffectSafelyAsync(
            ct => _notificationService.NotifyManyTemplatedAsync(type, payloads, ct),
            failureContext ?? $"Failed to dispatch {type} notifications for {payloads.Count} recipient(s).",
            logger,
            cancellationToken);
    }

    public Task BroadcastMatchStatusChangedSafelyAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        ILogger? logger = null,
        CancellationToken cancellationToken = default) =>
        RunRealtimeSafelyAsync(
            ct => _realtimeNotifier.NotifyMatchStatusChangedAsync(participantUserIds, matchStatusChanged, ct),
            $"Failed to broadcast realtime status change {matchStatusChanged.Status} for transport {matchStatusChanged.TransportId}.",
            logger,
            cancellationToken);

    public Task BroadcastRideCheckInUpdatedSafelyAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        RideCheckInUpdatedEvent checkInUpdated,
        ILogger? logger = null,
        CancellationToken cancellationToken = default) =>
        RunRealtimeSafelyAsync(
            ct => _realtimeNotifier.NotifyRideCheckInUpdatedAsync(participantUserIds, checkInUpdated, ct),
            $"Failed to broadcast realtime check-in update {checkInUpdated.Status} for transport {checkInUpdated.TransportId}.",
            logger,
            cancellationToken);

    public Task BroadcastChatMessageSafelyAsync(
        Guid transportId,
        ChatMessageModel message,
        ILogger? logger = null,
        CancellationToken cancellationToken = default) =>
        RunRealtimeSafelyAsync(
            ct => _realtimeNotifier.NotifyChatMessageReceivedAsync(transportId, message, ct),
            $"Failed to broadcast realtime chat message {message.Id} for transport {transportId}.",
            logger,
            cancellationToken);

    public async Task<bool> RunUnitOfWorkEffectSafelyAsync(
        Func<CancellationToken, Task> action,
        string failureContext,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await action(cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            (logger ?? _logger).LogWarning(ex, "{FailureContext}", failureContext);
            return false;
        }
    }

    public async Task<T> RunUnitOfWorkQuerySafelyAsync<T>(
        Func<CancellationToken, Task<T>> query,
        T fallback,
        string failureContext,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await query(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            (logger ?? _logger).LogWarning(ex, "{FailureContext}", failureContext);
            return fallback;
        }
    }

    private async Task RunRealtimeSafelyAsync(
        Func<CancellationToken, Task> action,
        string failureContext,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        try
        {
            await action(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            (logger ?? _logger).LogWarning(ex, "{FailureContext}", failureContext);
        }
    }
}