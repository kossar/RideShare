using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Services;

public sealed class SessionService : ISessionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly ISessionRevocationService _sessionRevocationService;
    private readonly TimeProvider _timeProvider;

    public SessionService(
        IUnitOfWork unitOfWork,
        IJwtTokenService jwtTokenService,
        ISessionRevocationService sessionRevocationService,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _jwtTokenService = jwtTokenService;
        _sessionRevocationService = sessionRevocationService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult> LogoutAsync(
        LogoutRequest? dto,
        Guid? authenticatedUserId,
        Guid? authenticatedSessionId,
        CancellationToken cancellationToken = default)
    {
        var rawToken = dto?.RefreshToken?.Trim();

        if (!string.IsNullOrEmpty(rawToken))
        {
            var tokenHash = _jwtTokenService.HashRefreshToken(rawToken);
            var existing = await _unitOfWork.RefreshTokens.GetByTokenHashAsync(tokenHash, cancellationToken);
            if (existing != null && (!authenticatedUserId.HasValue || existing.UserId == authenticatedUserId.Value))
            {
                await _sessionRevocationService.RevokeSessionFamilyAsync(
                    existing.UserId,
                    existing.FamilyId,
                    cancellationToken);
            }

            return ServiceResult.Ok();
        }

        if (authenticatedUserId.HasValue)
        {
            if (authenticatedSessionId.HasValue)
            {
                await _sessionRevocationService.RevokeSessionFamilyAsync(
                    authenticatedUserId.Value,
                    authenticatedSessionId.Value,
                    cancellationToken);
            }
            else
            {
                await _sessionRevocationService.RevokeAllUserSessionsAsync(
                    authenticatedUserId.Value,
                    cancellationToken);
            }

            return ServiceResult.Ok();
        }

        return ServiceResult.Unauthorized("Authentication or refresh token is required.");
    }

    public async Task<ServiceResult<PagedResult<SessionModel>>> GetSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var sessions = await _unitOfWork.RefreshTokens.GetActiveSessionsAsync(
            userId,
            currentSessionId,
            _timeProvider.GetUtcNow().UtcDateTime,
            page,
            pageSize,
            cancellationToken);

        return ServiceResult.Ok(sessions);
    }

    public async Task<ServiceResult> RevokeSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var session = await _unitOfWork.RefreshTokens.GetActiveSessionByIdOrFamilyAsync(
            sessionId,
            userId,
            now,
            cancellationToken);
        if (session == null)
        {
            return ServiceResult.NotFound("Session not found.");
        }

        await _sessionRevocationService.RevokeSessionFamilyAsync(userId, session.FamilyId, cancellationToken);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken = default)
    {
        if (currentSessionId.HasValue)
        {
            await _sessionRevocationService.RevokeOtherSessionsAsync(
                userId,
                currentSessionId.Value,
                cancellationToken);
        }
        else
        {
            await _sessionRevocationService.RevokeAllUserSessionsAsync(userId, cancellationToken);
        }

        return ServiceResult.Ok();
    }

    public async Task<JwtResponse> CreateSessionAsync(
        Guid userId,
        string deviceName,
        CancellationToken cancellationToken = default)
    {
        var familyId = Guid.NewGuid();
        var rawRefreshToken = _jwtTokenService.GenerateRefreshToken();
        var tokenHash = _jwtTokenService.HashRefreshToken(rawRefreshToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        _unitOfWork.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = tokenHash,
            DeviceName = deviceName,
            ExpiresAt = _jwtTokenService.GetRefreshTokenExpirationUtc(now)
        });

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return await _jwtTokenService.GenerateJwtResponseAsync(userId, familyId, rawRefreshToken, cancellationToken);
    }
}