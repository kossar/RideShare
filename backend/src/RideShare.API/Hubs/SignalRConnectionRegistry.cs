using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using RideShare.Application.Interfaces;

namespace RideShare.API.Hubs;

/// <summary>
/// Tracks active SignalR connections by user and session family to support immediate server-side disconnection.
/// </summary>
public sealed class SignalRConnectionRegistry : IRealtimeSessionRevoker
{
    private sealed record ConnectionEntry(
        string ConnectionId,
        Guid UserId,
        Guid? SessionFamilyId,
        HubCallerContext Context);

    private readonly ConcurrentDictionary<string, ConnectionEntry> _connections = new(StringComparer.Ordinal);
    private readonly ILogger<SignalRConnectionRegistry> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="SignalRConnectionRegistry"/>.
    /// </summary>
    public SignalRConnectionRegistry(ILogger<SignalRConnectionRegistry> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Registers an active SignalR connection for the specified user and session family.
    /// </summary>
    public void Register(string connectionId, Guid userId, Guid? sessionFamilyId, HubCallerContext context)
    {
        _connections[connectionId] = new ConnectionEntry(connectionId, userId, sessionFamilyId, context);
    }

    /// <summary>
    /// Removes a SignalR connection from the active connection registry.
    /// </summary>
    public void Unregister(string connectionId)
    {
        _connections.TryRemove(connectionId, out _);
    }

    /// <inheritdoc />
    public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        AbortMatching(entry => entry.UserId == userId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default)
    {
        AbortMatching(entry => entry.UserId == userId && entry.SessionFamilyId == sessionFamilyId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default)
    {
        AbortMatching(entry => entry.UserId == userId && entry.SessionFamilyId != currentSessionFamilyId);
        return Task.CompletedTask;
    }

    private void AbortMatching(Func<ConnectionEntry, bool> predicate)
    {
        foreach (var entry in _connections.Values)
        {
            if (!predicate(entry))
            {
                continue;
            }

            if (!_connections.TryRemove(entry.ConnectionId, out _))
            {
                continue;
            }

            try
            {
                entry.Context.Abort();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                _logger.LogDebug(
                    ex,
                    "SignalR connection {ConnectionId} for user {UserId} was already closed during abort.",
                    entry.ConnectionId,
                    entry.UserId);
            }
        }
    }
}