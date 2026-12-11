namespace RideShare.Application.Interfaces;

public interface IRealtimeSessionRevoker
{
    Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default);

    Task DisconnectSessionAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default);

    Task DisconnectOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default);
}