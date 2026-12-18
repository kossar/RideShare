using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Application.Services;

public sealed class AccountProfileService : IAccountProfileService
{
    private readonly IIdentityAccountGateway _identityGateway;
    private readonly ISessionService _sessionService;
    private readonly ISessionRevocationService _sessionRevocationService;
    private readonly IReviewService _reviewService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly IFrontendUrlProvider _frontendUrlProvider;
    private readonly IAvatarImageProcessor? _avatarImageProcessor;
    private readonly IFileStorageService? _fileStorageService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountProfileService> _logger;

    public AccountProfileService(
        IIdentityAccountGateway identityGateway,
        ISessionService sessionService,
        ISessionRevocationService sessionRevocationService,
        IReviewService reviewService,
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        IFrontendUrlProvider frontendUrlProvider,
        TimeProvider? timeProvider = null,
        ILogger<AccountProfileService>? logger = null,
        IAvatarImageProcessor? avatarImageProcessor = null,
        IFileStorageService? fileStorageService = null)
    {
        _identityGateway = identityGateway;
        _sessionService = sessionService;
        _sessionRevocationService = sessionRevocationService;
        _reviewService = reviewService;
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _frontendUrlProvider = frontendUrlProvider;
        _avatarImageProcessor = avatarImageProcessor;
        _fileStorageService = fileStorageService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AccountProfileService>.Instance;
    }

    public async Task<ServiceResult<UserProfile>> GetProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<UserProfile>("User profile not found.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(appUser.Id, cancellationToken);
        var upcomingMatchCount = await _unitOfWork.Transports.GetActiveUpcomingMatchCountForUserAsync(
            appUser.Id,
            utcNow,
            cancellationToken);
        var roles = await _identityGateway.GetRolesAsync(appUser.Id, cancellationToken);
        return ServiceResult.Ok(MapToUserProfile(appUser, roles, averageRating, reviewCount, upcomingMatchCount, utcNow));
    }

    public async Task<ServiceResult<UserProfile>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default)
    {
        var sanitizedBio = TravelerProfileRules.SanitizeBio(dto.Bio);
        if (sanitizedBio != null && sanitizedBio.Length > TravelerProfileRules.MaxBioLength)
        {
            return ServiceResult.BadRequest<UserProfile>(
                $"Bio cannot exceed {TravelerProfileRules.MaxBioLength} characters.");
        }

        if (!EnumParsingHelper.TryParseOptionalNamed<EChattiness>(dto.Chattiness, out var chattiness))
        {
            return ServiceResult.BadRequest<UserProfile>(
                "Chattiness must be one of: Quiet, Moderate, Chatty.");
        }

        if (!EnumParsingHelper.TryParseOptionalNamed<EMusicPreference>(dto.MusicPreference, out var musicPreference))
        {
            return ServiceResult.BadRequest<UserProfile>(
                "MusicPreference must be one of: NoMusic, DriversChoice, OpenToRequests.");
        }

        if (!TravelerProfileRules.TryNormalizeSpokenLanguages(dto.SpokenLanguages, out var spokenLanguages, out var langError))
        {
            return ServiceResult.BadRequest<UserProfile>(langError!);
        }

        var trimmedEmail = dto.Email.Trim();
        var currentUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
        if (currentUser == null || currentUser.IsDeleted)
        {
            return ServiceResult.NotFound<UserProfile>("User profile not found.");
        }

        var emailChangeAuthorized = false;
        var emailChanged = !string.Equals(currentUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase);
        if (emailChanged)
        {
            if (string.IsNullOrWhiteSpace(dto.CurrentPassword))
            {
                return ServiceResult.BadRequest<UserProfile>(
                    "Current password is required to change your email address.",
                    ApiErrorCode.ValidationFailed);
            }

            var passwordFailure = await VerifyCurrentPasswordWithLockoutAsync<UserProfile>(
                currentUser.Id,
                dto.CurrentPassword,
                "Profile email change",
                cancellationToken);
            if (passwordFailure != null)
            {
                return passwordFailure;
            }

            emailChangeAuthorized = true;
        }

        var input = new UpdateIdentityProfileInput(
            userId,
            trimmedEmail,
            dto.FirstName.Trim(),
            dto.LastName.Trim(),
            string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
            dto.PreferredLocale != null ? SupportedLocales.NormalizeOrNull(dto.PreferredLocale) : null,
            _timeProvider.GetUtcNow().UtcDateTime,
            sanitizedBio,
            chattiness,
            musicPreference,
            spokenLanguages,
            emailChangeAuthorized);

        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (emailChanged)
            {
                await _unitOfWork.Users.LockUsersForUpdateAsync([userId], ct);

                var lockedUser = await _identityGateway.FindByIdAsync(userId, ct);
                if (lockedUser == null || lockedUser.IsDeleted)
                {
                    return ServiceResult.NotFound<UpdateProfileTxOutcome>("User profile not found.");
                }

                if (await _identityGateway.IsLockedOutAsync(userId, ct))
                {
                    return ServiceResult.LockedOut<UpdateProfileTxOutcome>(
                        "Account is temporarily locked due to multiple failed password attempts.",
                        ApiErrorCode.AccountLocked);
                }

                if (!string.Equals(lockedUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
                {
                    var recheckOutcome = await _identityGateway.CheckPasswordSignInAsync(
                        userId,
                        dto.CurrentPassword!,
                        lockoutOnFailure: false,
                        ct);
                    if (recheckOutcome == PasswordSignInOutcome.LockedOut)
                    {
                        return ServiceResult.LockedOut<UpdateProfileTxOutcome>(
                            "Account is temporarily locked due to multiple failed password attempts.",
                            ApiErrorCode.AccountLocked);
                    }

                    if (recheckOutcome != PasswordSignInOutcome.Succeeded)
                    {
                        return ServiceResult.BadRequest<UpdateProfileTxOutcome>(
                            "Incorrect current password.",
                            ApiErrorCode.InvalidCredentials);
                    }
                }
            }

            var profileResult = await _identityGateway.UpdateProfileAsync(
                input with { PreferredLocale = dto.PreferredLocale != null ? input.PreferredLocale : null },
                ct);
            if (!profileResult.IsSuccess)
            {
                return profileResult.ToFailure<UpdateProfileTxOutcome>();
            }

            var identityOutcome = profileResult.Data;
            JwtResponse? refreshedJwt = null;
            if (identityOutcome.EmailChanged || identityOutcome.SecurityStampRotated)
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var deviceName = await DeviceNameResolver.ResolveReplacementAsync(
                    _unitOfWork.RefreshTokens,
                    identityOutcome.User.Id,
                    dto.DeviceName,
                    userAgent,
                    currentSessionId,
                    now,
                    ct);
                await _sessionRevocationService.RevokeAllUserSessionsPersistenceAsync(identityOutcome.User.Id, now, ct);
                refreshedJwt = await _sessionService.CreateSessionAsync(identityOutcome.User.Id, deviceName, ct);
            }

            return ServiceResult.Ok(new UpdateProfileTxOutcome(
                identityOutcome.User,
                refreshedJwt,
                identityOutcome.EmailChanged));
        }, cancellationToken);

        if (!txResult.IsSuccess)
        {
            return txResult.ToFailure<UserProfile>();
        }

        var outcome = txResult.Data;
        if (outcome.JwtResponse != null)
        {
            await _sessionRevocationService.DisconnectUserAsync(outcome.User.Id, cancellationToken);
        }

        if (outcome.EmailChanged)
        {
            await AccountEmailHelper.SendVerificationEmailAsync(
                _identityGateway,
                _frontendUrlProvider,
                _emailSender,
                _logger,
                outcome.User,
                cancellationToken);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var roles = outcome.JwtResponse?.Roles
            ?? await _identityGateway.GetRolesAsync(outcome.User.Id, cancellationToken);
        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(outcome.User.Id, cancellationToken);
        var upcomingMatchCount = await _unitOfWork.Transports.GetActiveUpcomingMatchCountForUserAsync(
            outcome.User.Id,
            utcNow,
            cancellationToken);
        return ServiceResult.Ok(MapToUserProfile(
            outcome.User,
            roles,
            averageRating,
            reviewCount,
            upcomingMatchCount,
            utcNow,
            outcome.JwtResponse));
    }

    public async Task<ServiceResult<JwtResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var currentUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
        if (currentUser == null || currentUser.IsDeleted)
        {
            return ServiceResult.NotFound<JwtResponse>("User profile not found.");
        }

        var passwordFailure = await VerifyCurrentPasswordWithLockoutAsync<JwtResponse>(
            currentUser.Id,
            dto.CurrentPassword,
            "Password change",
            cancellationToken);
        if (passwordFailure != null)
        {
            return passwordFailure;
        }

        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.Users.LockUsersForUpdateAsync([userId], ct);

            var lockedUser = await _identityGateway.FindByIdAsync(userId, ct);
            if (lockedUser == null || lockedUser.IsDeleted)
            {
                return ServiceResult.NotFound<ChangePasswordTxOutcome>("User profile not found.");
            }

            if (await _identityGateway.IsLockedOutAsync(userId, ct))
            {
                return ServiceResult.LockedOut<ChangePasswordTxOutcome>(
                    "Account is temporarily locked due to multiple failed password attempts.",
                    ApiErrorCode.AccountLocked);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var changeResult = await _identityGateway.ChangePasswordAsync(
                userId,
                dto.CurrentPassword,
                dto.NewPassword,
                now,
                ct);
            if (!changeResult.IsSuccess)
            {
                return changeResult.ToFailure<ChangePasswordTxOutcome>();
            }

            var deviceName = await DeviceNameResolver.ResolveReplacementAsync(
                _unitOfWork.RefreshTokens,
                userId,
                dto.DeviceName,
                userAgent,
                currentSessionId,
                now,
                ct);

            await _sessionRevocationService.RevokeAllUserSessionsPersistenceAsync(userId, now, ct);
            var response = await _sessionService.CreateSessionAsync(userId, deviceName, ct);
            return ServiceResult.Ok(new ChangePasswordTxOutcome(userId, response));
        }, CancellationToken.None);

        if (!txResult.IsSuccess)
        {
            return txResult.ToFailure<JwtResponse>();
        }

        await _sessionRevocationService.DisconnectUserAsync(txResult.Data.UserId, CancellationToken.None);
        _logger.LogInformation("Password changed successfully for user {UserId}", txResult.Data.UserId);
        return ServiceResult.Ok(txResult.Data.Response);
    }

    public async Task<ServiceResult<AvatarResponse>> UploadAvatarAsync(
        Guid userId,
        Stream? content,
        long length,
        string? contentType,
        CancellationToken cancellationToken = default)
    {
        if (_avatarImageProcessor == null || _fileStorageService == null)
        {
            throw new InvalidOperationException("Avatar processing and file storage services must be configured.");
        }

        var appUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<AvatarResponse>("User profile not found.");
        }

        var processedResult = await _avatarImageProcessor.ValidateAndNormalizeAsync(
            content,
            length,
            contentType,
            cancellationToken);
        if (!processedResult.IsSuccess)
        {
            return processedResult.ToFailure<AvatarResponse>();
        }

        var processed = processedResult.Data;
        await using var processedStream = new MemoryStream(processed.Content, writable: false);
        var stored = await _fileStorageService.SaveAsync(
            processedStream,
            processed.ContentType,
            processed.FileExtension,
            category: "avatars",
            cancellationToken);

        var persistedAvatarUrl = stored.PersistedValue;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var updateResult = await _identityGateway.UpdateAvatarUrlAsync(
            userId,
            persistedAvatarUrl,
            now,
            cancellationToken);
        if (!updateResult.IsSuccess)
        {
            await DeleteStoredFileSafelyAsync(persistedAvatarUrl);
            return updateResult.ToFailure<AvatarResponse>();
        }

        var previousAvatarUrl = updateResult.Data.PreviousAvatarUrl;
        if (!string.IsNullOrWhiteSpace(previousAvatarUrl)
            && !string.Equals(previousAvatarUrl, persistedAvatarUrl, StringComparison.Ordinal))
        {
            await DeleteStoredFileSafelyAsync(previousAvatarUrl);
        }

        _logger.LogInformation("Updated avatar for user {UserId}", userId);
        return ServiceResult.Ok(new AvatarResponse { AvatarUrl = stored.PublicUrl });
    }

    public async Task<ServiceResult> DeleteAvatarAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (_fileStorageService == null)
        {
            throw new InvalidOperationException("File storage service must be configured.");
        }

        var appUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound("User profile not found.");
        }

        if (string.IsNullOrWhiteSpace(appUser.AvatarUrl))
        {
            return ServiceResult.Ok();
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var updateResult = await _identityGateway.UpdateAvatarUrlAsync(
            userId,
            avatarUrl: null,
            now,
            cancellationToken);
        if (!updateResult.IsSuccess)
        {
            return updateResult.ToFailure();
        }

        var previousAvatarUrl = updateResult.Data.PreviousAvatarUrl ?? appUser.AvatarUrl;
        if (!string.IsNullOrWhiteSpace(previousAvatarUrl))
        {
            await DeleteStoredFileSafelyAsync(previousAvatarUrl);
        }

        _logger.LogInformation("Deleted avatar for user {UserId}", userId);
        return ServiceResult.Ok();
    }

    private async Task<ServiceResult<T>?> VerifyCurrentPasswordWithLockoutAsync<T>(
        Guid userId,
        string currentPassword,
        string operationName,
        CancellationToken cancellationToken) where T : notnull
    {
        // Verify outside the mutation transaction so AccessFailedCount / LockoutEnd persist on failure.
        var passwordOutcome = await _identityGateway.CheckPasswordSignInAsync(
            userId,
            currentPassword,
            lockoutOnFailure: true,
            cancellationToken);
        if (passwordOutcome == PasswordSignInOutcome.LockedOut)
        {
            await _sessionRevocationService.RevokeAllUserSessionsAsync(userId, CancellationToken.None);
            _logger.LogWarning("{Operation} blocked: user {UserId} is locked out", operationName, userId);
            return ServiceResult.LockedOut<T>(
                "Account is temporarily locked due to multiple failed password attempts.",
                ApiErrorCode.AccountLocked);
        }

        if (passwordOutcome != PasswordSignInOutcome.Succeeded)
        {
            _logger.LogWarning("{Operation} rejected due to invalid current password for user {UserId}", operationName, userId);
            return ServiceResult.BadRequest<T>(
                "Incorrect current password.",
                ApiErrorCode.InvalidCredentials);
        }

        return null;
    }

    private async Task DeleteStoredFileSafelyAsync(string fileUrlOrKey)
    {
        if (_fileStorageService == null || string.IsNullOrWhiteSpace(fileUrlOrKey))
        {
            return;
        }

        try
        {
            await _fileStorageService.DeleteAsync(fileUrlOrKey, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Best-effort deletion of avatar file {AvatarUrl} failed", fileUrlOrKey);
        }
    }

    private UserProfile MapToUserProfile(
        AccountUserInfo user,
        IReadOnlyList<string> roles,
        double? averageRating,
        int reviewCount,
        int upcomingMatchCount,
        DateTime utcNow,
        JwtResponse? jwtResponse = null) =>
        new()
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            PreferredLocale = user.PreferredLocale,
            AvatarUrl = _fileStorageService != null
                ? _fileStorageService.ResolvePublicUrl(user.AvatarUrl)
                : user.AvatarUrl,
            Bio = user.Bio,
            Chattiness = TravelerProfileRules.FormatChattiness(user.Chattiness),
            MusicPreference = TravelerProfileRules.FormatMusicPreference(user.MusicPreference),
            SpokenLanguages = user.SpokenLanguages ?? Array.Empty<string>(),
            CreatedAt = user.CreatedAt,
            EmailConfirmed = user.EmailConfirmed,
            AverageRating = averageRating,
            ReviewCount = reviewCount,
            UpcomingMatchCount = upcomingMatchCount,
            NoShowCooldownUntilUtc = user.NoShowCooldownUntilUtc.HasValue && user.NoShowCooldownUntilUtc.Value > utcNow
                ? user.NoShowCooldownUntilUtc
                : null,
            Roles = roles,
            JwtResponse = jwtResponse
        };

    private sealed record UpdateProfileTxOutcome(AccountUserInfo User, JwtResponse? JwtResponse, bool EmailChanged);
    private sealed record ChangePasswordTxOutcome(Guid UserId, JwtResponse Response);
}