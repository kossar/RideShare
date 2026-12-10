using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public enum AccountOutcome
{
    Success,
    Unauthorized,
    LockedOut,
    BadRequest,
    NotFound
}

public class AccountResult<T>
{
    public AccountOutcome Outcome { get; init; }
    public List<string> Errors { get; init; } = new();
    public T? Data { get; init; }
}

public static class AccountResult
{
    public static AccountResult<T> Ok<T>(T data) => new() { Outcome = AccountOutcome.Success, Data = data };
    public static AccountResult<T> Unauthorized<T>(string message) => new() { Outcome = AccountOutcome.Unauthorized, Errors = [message] };
    public static AccountResult<T> LockedOut<T>(string message) => new() { Outcome = AccountOutcome.LockedOut, Errors = [message] };
    public static AccountResult<T> NotFound<T>(string message) => new() { Outcome = AccountOutcome.NotFound, Errors = [message] };
    public static AccountResult<T> BadRequest<T>(string message) => new() { Outcome = AccountOutcome.BadRequest, Errors = [message] };
    public static AccountResult<T> BadRequest<T>(IEnumerable<string> messages) => new() { Outcome = AccountOutcome.BadRequest, Errors = messages.ToList() };
}

public interface IAccountService
{
    Task<AccountResult<JwtResponse>> LoginAsync(Login dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<AccountResult<JwtResponse>> RegisterAsync(Register dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<AccountResult<JwtResponse>> RefreshAsync(RefreshTokenRequest dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<AccountResult<bool>> LogoutAsync(LogoutRequest? dto, Guid? authenticatedUserId, Guid? authenticatedSessionId, CancellationToken cancellationToken = default);
    Task<AccountResult<PagedResult<SessionModel>>> GetSessionsAsync(Guid userId, Guid? currentSessionId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default);
    Task<AccountResult<bool>> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default);
    Task<AccountResult<bool>> RevokeOtherSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken = default);
    Task<AccountResult<UserProfile>> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AccountResult<UserProfile>> UpdateProfileAsync(Guid userId, UpdateProfileRequest dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<AccountResult<JwtResponse>> ChangePasswordAsync(Guid userId, ChangePasswordRequest dto, string? userAgent = null, CancellationToken cancellationToken = default);
    Task<AccountResult<Message>> ForgotPasswordAsync(ForgotPasswordRequest dto, CancellationToken cancellationToken = default);
    Task<AccountResult<Message>> ResetPasswordAsync(ResetPasswordRequest dto, CancellationToken cancellationToken = default);
    Task<AccountResult<Message>> ConfirmEmailAsync(ConfirmEmailRequest dto, CancellationToken cancellationToken = default);
    Task<AccountResult<Message>> ResendConfirmationEmailAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AccountResult<AccountDataExportModel>> ExportDataAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<AccountResult<bool>> DeleteProfileAsync(Guid userId, CancellationToken cancellationToken = default);
}