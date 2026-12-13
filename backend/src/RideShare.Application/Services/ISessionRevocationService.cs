namespace RideShare.Application.Services;

/// <summary>
/// Coordinates revocation of refresh tokens, registered user push devices, and realtime SignalR sessions.
/// </summary>
public interface ISessionRevocationService
{
    /// <summary>
    /// Revokes all refresh tokens and push devices for <paramref name="userId"/> within an active unit-of-work scope.
    /// </summary>
    Task RevokeAllUserSessionsPersistenceAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a specific session family's refresh tokens and push devices within an active unit-of-work scope.
    /// </summary>
    Task RevokeSessionFamilyPersistenceAsync(
        Guid userId,
        Guid sessionFamilyId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes all sessions, devices, and realtime connections for <paramref name="userId"/>.
    /// </summary>
    Task RevokeAllUserSessionsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a specific session family, its push devices, and its realtime connections.
    /// </summary>
    Task RevokeSessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes all sessions, push devices, and realtime connections for <paramref name="userId"/>
    /// except <paramref name="currentSessionFamilyId"/>.
    /// </summary>
    Task RevokeOtherSessionsAsync(
        Guid userId,
        Guid currentSessionFamilyId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects all active realtime sessions for <paramref name="userId"/>.
    /// </summary>
    Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects all active realtime sessions for <paramref name="userId"/>, logging failures as warnings
    /// without failing post-commit operations.
    /// </summary>
    Task DisconnectUserSafelyAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects active realtime connections for a specific session family.
    /// </summary>
    Task DisconnectSessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        CancellationToken cancellationToken = default);
}