using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed class NullRealtimeSessionRevoker : IRealtimeSessionRevoker
{
    public static readonly NullRealtimeSessionRevoker Instance = new();

    private NullRealtimeSessionRevoker()
    {
    }

    public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}