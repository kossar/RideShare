using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface IAuthService
{
    Task<ServiceResult<JwtResponse>> LoginAsync(
        Login dto,
        string? userAgent = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<JwtResponse>> RegisterAsync(
        Register dto,
        string? userAgent = null,
        string? fallbackLocale = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<JwtResponse>> RefreshAsync(
        RefreshTokenRequest dto,
        string? userAgent = null,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<Message>> ForgotPasswordAsync(
        ForgotPasswordRequest dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<Message>> ResetPasswordAsync(
        ResetPasswordRequest dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<Message>> ConfirmEmailAsync(
        ConfirmEmailRequest dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<Message>> ResendConfirmationEmailAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}