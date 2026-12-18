using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed class SessionRevocationService : ISessionRevocationService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRealtimeSessionRevoker _realtimeSessionRevoker;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public SessionRevocationService(
        IUnitOfWork unitOfWork,
        IRealtimeSessionRevoker? realtimeSessionRevoker = null,
        TimeProvider? timeProvider = null,
        ILogger<SessionRevocationService>? logger = null)
        : this(unitOfWork, realtimeSessionRevoker, timeProvider, (ILogger?)logger)
    {
    }

    internal SessionRevocationService(
        IUnitOfWork unitOfWork,
        IRealtimeSessionRevoker? realtimeSessionRevoker,
        TimeProvider? timeProvider,
        ILogger? logger)
    {
        _unitOfWork = unitOfWork;
        _realtimeSessionRevoker = realtimeSessionRevoker ?? NullRealtimeSessionRevoker.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<SessionRevocationService>.Instance;
    }

    public async Task RevokeAllUserSessionsPersistenceAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(userId, utcNow, cancellationToken);
        await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(userId, utcNow, cancellationToken);
    }

    public async Task RevokeSessionFamilyPersistenceAsync(
        Guid userId,
        Guid sessionFamilyId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        await _unitOfWork.RefreshTokens.RevokeFamilyAsync(sessionFamilyId, userId, utcNow, cancellationToken);
        await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(userId, sessionFamilyId, utcNow, cancellationToken);
    }

    public async Task RevokeAllUserSessionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await RevokeAllUserSessionsPersistenceAsync(userId, now, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
        await DisconnectUserAsync(userId, cancellationToken);
    }

    public async Task RevokeSessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await RevokeSessionFamilyPersistenceAsync(userId, sessionFamilyId, now, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
        await DisconnectSessionFamilyAsync(userId, sessionFamilyId, cancellationToken);
    }

    public async Task RevokeOtherSessionsAsync(
        Guid userId,
        Guid currentSessionFamilyId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.RefreshTokens.RevokeOtherFamiliesAsync(userId, currentSessionFamilyId, now, ct);
            await _unitOfWork.UserDevices.SoftDeleteOtherSessionFamiliesAsync(userId, currentSessionFamilyId, now, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
        await _realtimeSessionRevoker.DisconnectOtherSessionsAsync(userId, currentSessionFamilyId, cancellationToken);
    }

    public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _realtimeSessionRevoker.DisconnectUserAsync(userId, cancellationToken);

    public async Task DisconnectUserSafelyAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            await _realtimeSessionRevoker.DisconnectUserAsync(userId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to disconnect realtime sessions for user {UserId}.",
                userId);
        }
    }

    public Task DisconnectSessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        CancellationToken cancellationToken = default) =>
        _realtimeSessionRevoker.DisconnectSessionAsync(userId, sessionFamilyId, cancellationToken);
}