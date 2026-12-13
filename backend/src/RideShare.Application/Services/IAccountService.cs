using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface IAccountService
{
    Task<ServiceResult<JwtResponse>> LoginAsync(Login dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<JwtResponse>> RegisterAsync(Register dto, string? userAgent = null, string? fallbackLocale = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<JwtResponse>> RefreshAsync(RefreshTokenRequest dto, string? userAgent = null, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<ServiceResult> LogoutAsync(LogoutRequest? dto, Guid? authenticatedUserId, Guid? authenticatedSessionId, CancellationToken cancellationToken = default);
    Task<ServiceResult<PagedResult<SessionModel>>> GetSessionsAsync(Guid userId, Guid? currentSessionId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<ServiceResult> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default);
    Task<ServiceResult> RevokeOtherSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken = default);
    Task<ServiceResult<UserProfile>> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<UserProfile>> UpdateProfileAsync(Guid userId, UpdateProfileRequest dto, string? userAgent = null, Guid? currentSessionId = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<JwtResponse>> ChangePasswordAsync(Guid userId, ChangePasswordRequest dto, string? userAgent = null, Guid? currentSessionId = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<Message>> ForgotPasswordAsync(ForgotPasswordRequest dto, CancellationToken cancellationToken = default);
    Task<ServiceResult<Message>> ResetPasswordAsync(ResetPasswordRequest dto, CancellationToken cancellationToken = default);
    Task<ServiceResult<Message>> ConfirmEmailAsync(ConfirmEmailRequest dto, CancellationToken cancellationToken = default);
    Task<ServiceResult<Message>> ResendConfirmationEmailAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<AccountDataExportModel>> ExportDataAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteProfileAsync(Guid userId, CancellationToken cancellationToken = default);
}