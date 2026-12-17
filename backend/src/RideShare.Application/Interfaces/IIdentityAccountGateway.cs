using RideShare.Application.DTOs.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public enum PasswordSignInOutcome
{
    Succeeded,
    LockedOut,
    Failed
}

public sealed record AccountUserInfo(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string? PhoneNumber,
    string? PreferredLocale,
    DateTime CreatedAt,
    bool EmailConfirmed,
    bool IsDeleted,
    DateTime? NoShowCooldownUntilUtc,
    string? AvatarUrl = null,
    string? Bio = null,
    EChattiness? Chattiness = null,
    EMusicPreference? MusicPreference = null,
    IReadOnlyList<string>? SpokenLanguages = null);

public sealed record RegisterAccountInput(
    string Email,
    string Password,
    string FirstName,
    string LastName,
    string? PhoneNumber,
    string? PreferredLocale,
    DateTime CreatedAtUtc);

public sealed record UpdateIdentityProfileInput(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string? PhoneNumber,
    string? PreferredLocale,
    DateTime ModifiedAtUtc,
    string? Bio = null,
    EChattiness? Chattiness = null,
    EMusicPreference? MusicPreference = null,
    IReadOnlyList<string>? SpokenLanguages = null,
    bool EmailChangeAuthorized = false);

public sealed record UpdateIdentityProfileOutcome(
    AccountUserInfo User,
    bool EmailChanged,
    bool SecurityStampRotated);

public sealed record UpdateAvatarUrlOutcome(
    string? PreviousAvatarUrl);

/// <summary>
/// Abstracts ASP.NET Core Identity user, sign-in, password, and token operations for Application services.
/// </summary>
public interface IIdentityAccountGateway
{
    Task<AccountUserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<AccountUserInfo?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<PasswordSignInOutcome> CheckPasswordSignInAsync(
        Guid userId,
        string password,
        bool lockoutOnFailure,
        CancellationToken cancellationToken = default);
    Task<bool> IsLockedOutAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<AccountUserInfo>> CreateUserAsync(
        RegisterAccountInput input,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<UpdateIdentityProfileOutcome>> UpdateProfileAsync(
        UpdateIdentityProfileInput input,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<AccountUserInfo>> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default);
    Task<string?> GeneratePasswordResetTokenAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<Guid>> ResetPasswordByEmailAsync(
        string email,
        string token,
        string newPassword,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default);
    Task<string?> GenerateEmailConfirmationTokenAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> ConfirmEmailByEmailAsync(
        string email,
        string token,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<UpdateAvatarUrlOutcome>> UpdateAvatarUrlAsync(
        Guid userId,
        string? avatarUrl,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> SoftDeleteAndAnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);
}