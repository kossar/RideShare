using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;

namespace RideShare.Infrastructure.Services;

public sealed class IdentityAccountGateway : IIdentityAccountGateway
{
    private readonly UserManager<User> _userManager;
    private readonly SignInManager<User> _signInManager;
    private readonly ILogger<IdentityAccountGateway> _logger;

    public IdentityAccountGateway(
        UserManager<User> userManager,
        SignInManager<User> signInManager,
        ILogger<IdentityAccountGateway>? logger = null)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _logger = logger ?? NullLogger<IdentityAccountGateway>.Instance;
    }

    public async Task<AccountUserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByEmailAsync(email);
        return user == null ? null : ToAccountUserInfo(user);
    }

    public async Task<AccountUserInfo?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        return user == null ? null : ToAccountUserInfo(user);
    }

    public async Task<PasswordSignInOutcome> CheckPasswordSignInAsync(
        Guid userId,
        string password,
        bool lockoutOnFailure,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null)
        {
            return PasswordSignInOutcome.Failed;
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure);
        if (result.IsLockedOut)
        {
            return PasswordSignInOutcome.LockedOut;
        }

        return result.Succeeded
            ? PasswordSignInOutcome.Succeeded
            : PasswordSignInOutcome.Failed;
    }

    public async Task<bool> IsLockedOutAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user == null)
        {
            return false;
        }

        return await _userManager.IsLockedOutAsync(user);
    }

    public async Task<ServiceResult<AccountUserInfo>> CreateUserAsync(
        RegisterAccountInput input,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = new User
        {
            Email = input.Email,
            UserName = input.Email,
            FirstName = input.FirstName,
            LastName = input.LastName,
            PhoneNumber = input.PhoneNumber,
            PreferredLocale = input.PreferredLocale,
            CreatedAt = input.CreatedAtUtc
        };

        var result = await _userManager.CreateAsync(user, input.Password);
        return result.Succeeded
            ? ServiceResult.Ok(ToAccountUserInfo(user))
            : ServiceResult.BadRequest<AccountUserInfo>(ExtractIdentityErrors(result, "Registration failed."));
    }

    public async Task<ServiceResult<UpdateIdentityProfileOutcome>> UpdateProfileAsync(
        UpdateIdentityProfileInput input,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(input.UserId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<UpdateIdentityProfileOutcome>("User profile not found.");
        }

        var initialSecurityStamp = appUser.SecurityStamp;
        var emailChanged = !string.Equals(appUser.Email, input.Email, StringComparison.OrdinalIgnoreCase);
        if (emailChanged)
        {
            if (string.IsNullOrWhiteSpace(input.CurrentPassword))
            {
                return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>(
                    "Current password is required to change your email address.",
                    ApiErrorCode.ValidationFailed);
            }

            var passwordValid = await _userManager.CheckPasswordAsync(appUser, input.CurrentPassword);
            if (!passwordValid)
            {
                _logger.LogWarning("Email change rejected due to invalid current password for user {UserId}", appUser.Id);
                return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>(
                    "Incorrect current password.",
                    ApiErrorCode.InvalidCredentials);
            }

            var existingWithEmail = await _userManager.FindByEmailAsync(input.Email);
            if (existingWithEmail != null && existingWithEmail.Id != appUser.Id)
            {
                return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>("Email address is already in use.");
            }

            var setEmailResult = await _userManager.SetEmailAsync(appUser, input.Email);
            if (!setEmailResult.Succeeded)
            {
                return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>(
                    ExtractIdentityErrors(setEmailResult, "Failed to update email address."));
            }

            var setUserNameResult = await _userManager.SetUserNameAsync(appUser, input.Email);
            if (!setUserNameResult.Succeeded)
            {
                return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>(
                    ExtractIdentityErrors(setUserNameResult, "Failed to update username."));
            }
        }

        appUser.FirstName = input.FirstName;
        appUser.LastName = input.LastName;
        appUser.PhoneNumber = input.PhoneNumber;
        if (input.PreferredLocale != null)
        {
            appUser.PreferredLocale = input.PreferredLocale;
        }
        appUser.UpdateTravelerProfile(
            input.Bio,
            input.Chattiness,
            input.MusicPreference,
            input.SpokenLanguages);
        appUser.ModifiedAt = input.ModifiedAtUtc;

        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            return ServiceResult.BadRequest<UpdateIdentityProfileOutcome>(
                ExtractIdentityErrors(updateResult, "Failed to update profile."));
        }

        var securityStampRotated = !string.Equals(initialSecurityStamp, appUser.SecurityStamp, StringComparison.Ordinal);
        return ServiceResult.Ok(new UpdateIdentityProfileOutcome(
            ToAccountUserInfo(appUser),
            emailChanged,
            securityStampRotated));
    }

    public async Task<ServiceResult<AccountUserInfo>> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<AccountUserInfo>("User profile not found.");
        }

        var result = await _userManager.ChangePasswordAsync(appUser, currentPassword, newPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password change failed for user {UserId}", appUser.Id);
            return ServiceResult.BadRequest<AccountUserInfo>(
                ExtractIdentityErrors(result, "Failed to change password."));
        }

        appUser.ModifiedAt = modifiedAtUtc;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after password change for user {UserId}", appUser.Id);
        }

        return ServiceResult.Ok(ToAccountUserInfo(appUser));
    }

    public async Task<string?> GeneratePasswordResetTokenAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return null;
        }

        return await _userManager.GeneratePasswordResetTokenAsync(appUser);
    }

    public async Task<ServiceResult<Guid>> ResetPasswordByEmailAsync(
        string email,
        string token,
        string newPassword,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        const string invalidTokenMessage = "Invalid or expired password reset token.";
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByEmailAsync(email);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("Password reset failed: user not found or deleted");
            return ServiceResult.BadRequest<Guid>(invalidTokenMessage);
        }

        var result = await _userManager.ResetPasswordAsync(appUser, token, newPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password reset failed for user {UserId}", appUser.Id);
            var hasInvalidToken = result.Errors.Any(e =>
                string.Equals(e.Code, "InvalidToken", StringComparison.OrdinalIgnoreCase));
            return hasInvalidToken
                ? ServiceResult.BadRequest<Guid>(invalidTokenMessage)
                : ServiceResult.BadRequest<Guid>(ExtractIdentityErrors(result, invalidTokenMessage));
        }

        appUser.ModifiedAt = modifiedAtUtc;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after password reset for user {UserId}", appUser.Id);
        }

        return ServiceResult.Ok(appUser.Id);
    }

    public async Task<string?> GenerateEmailConfirmationTokenAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return null;
        }

        return await _userManager.GenerateEmailConfirmationTokenAsync(appUser);
    }

    public async Task<ServiceResult> ConfirmEmailByEmailAsync(
        string email,
        string token,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        const string invalidTokenMessage = "Invalid or expired email confirmation token.";
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByEmailAsync(email);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("Email confirmation failed: user not found or deleted");
            return ServiceResult.BadRequest(invalidTokenMessage);
        }

        var result = await _userManager.ConfirmEmailAsync(appUser, token);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Email confirmation failed for user {UserId}", appUser.Id);
            var hasInvalidToken = result.Errors.Any(e =>
                string.Equals(e.Code, "InvalidToken", StringComparison.OrdinalIgnoreCase));
            return hasInvalidToken
                ? ServiceResult.BadRequest(invalidTokenMessage)
                : ServiceResult.BadRequest(ExtractIdentityErrors(result, invalidTokenMessage));
        }

        appUser.ModifiedAt = modifiedAtUtc;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after email confirmation for user {UserId}", appUser.Id);
        }

        _logger.LogInformation("Email confirmed successfully for user {UserId}", appUser.Id);
        return ServiceResult.Ok();
    }

    public async Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null)
        {
            return [];
        }

        var roles = await _userManager.GetRolesAsync(appUser);
        return roles.ToArray();
    }

    public async Task<ServiceResult<UpdateAvatarUrlOutcome>> UpdateAvatarUrlAsync(
        Guid userId,
        string? avatarUrl,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (avatarUrl is { Length: > 512 })
        {
            return ServiceResult.BadRequest<UpdateAvatarUrlOutcome>("Avatar URL exceeds maximum length of 512 characters.");
        }

        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<UpdateAvatarUrlOutcome>("User profile not found.");
        }

        var previousAvatarUrl = appUser.AvatarUrl;
        appUser.AvatarUrl = avatarUrl;
        appUser.ModifiedAt = modifiedAtUtc;

        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            return ServiceResult.BadRequest<UpdateAvatarUrlOutcome>(
                ExtractIdentityErrors(updateResult, "Failed to update avatar."));
        }

        return ServiceResult.Ok(new UpdateAvatarUrlOutcome(previousAvatarUrl));
    }

    public async Task<ServiceResult> SoftDeleteAndAnonymizeAsync(
        Guid userId,
        string anonymizedEmail,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound("User profile not found.");
        }

        appUser.FirstName = "Deleted";
        appUser.LastName = "User";
        appUser.PhoneNumber = null;
        appUser.PreferredLocale = null;
        appUser.AvatarUrl = null;
        appUser.ClearTravelerProfile();
        appUser.PhoneNumberConfirmed = false;
        appUser.EmailConfirmed = false;
        appUser.IsDeleted = true;
        appUser.DeletedAt = deletedAtUtc;
        appUser.ModifiedAt = deletedAtUtc;
        appUser.LockoutEnabled = true;
        appUser.LockoutEnd = DateTimeOffset.MaxValue;

        var emailResult = await _userManager.SetEmailAsync(appUser, anonymizedEmail);
        if (!emailResult.Succeeded)
        {
            return ServiceResult.BadRequest(ExtractIdentityErrors(emailResult, "Failed to delete account."));
        }

        var userNameResult = await _userManager.SetUserNameAsync(appUser, anonymizedEmail);
        if (!userNameResult.Succeeded)
        {
            return ServiceResult.BadRequest(ExtractIdentityErrors(userNameResult, "Failed to delete account."));
        }

        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            return ServiceResult.BadRequest(ExtractIdentityErrors(updateResult, "Failed to delete account."));
        }

        var stampResult = await _userManager.UpdateSecurityStampAsync(appUser);
        if (!stampResult.Succeeded)
        {
            return ServiceResult.BadRequest(ExtractIdentityErrors(stampResult, "Failed to delete account."));
        }

        return ServiceResult.Ok();
    }

    private static AccountUserInfo ToAccountUserInfo(User user) =>
        new(
            user.Id,
            user.Email ?? string.Empty,
            user.FirstName,
            user.LastName,
            user.PhoneNumber,
            user.PreferredLocale,
            user.CreatedAt,
            user.EmailConfirmed,
            user.IsDeleted,
            user.NoShowCooldownUntilUtc,
            user.AvatarUrl,
            user.Bio,
            user.Chattiness,
            user.MusicPreference,
            TravelerProfileRules.ParseSpokenLanguages(user.SpokenLanguages));

    private static string[] ExtractIdentityErrors(IdentityResult result, string fallback)
    {
        var errors = result.Errors
            .Select(e => e.Description)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .ToArray();
        return errors.Length > 0 ? errors : [fallback];
    }
}