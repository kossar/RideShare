using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface ISessionService
{
    Task<ServiceResult> LogoutAsync(
        LogoutRequest? dto,
        Guid? authenticatedUserId,
        Guid? authenticatedSessionId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<PagedResult<SessionModel>>> GetSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> RevokeSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken = default);

    Task<JwtResponse> CreateSessionAsync(
        Guid userId,
        string deviceName,
        CancellationToken cancellationToken = default);
}