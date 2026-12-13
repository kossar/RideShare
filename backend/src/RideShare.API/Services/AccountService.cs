using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Services;

namespace RideShare.API.Services;

internal sealed class AccountService : IAccountService
{
    private readonly SignInManager<User> _signInManager;
    private readonly UserManager<User> _userManager;
    private readonly ILogger<AccountService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IReviewService _reviewService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailSender _emailSender;
    private readonly IAccountDataExportRepository _accountDataExportRepository;
    private readonly RefreshTokenGraceCache _refreshGraceCache;
    private readonly TimeProvider _timeProvider;
    private readonly IMatchLifecycleService? _matchLifecycleService;
    private readonly IRealtimeSessionRevoker _realtimeSessionRevoker;
    private readonly IFrontendUrlProvider _frontendUrlProvider;

    public AccountService(
        SignInManager<User> signInManager,
        UserManager<User> userManager,
        ILogger<AccountService> logger,
        IConfiguration configuration,
        IReviewService reviewService,
        IUnitOfWork unitOfWork,
        IEmailSender emailSender,
        IAccountDataExportRepository accountDataExportRepository,
        RefreshTokenGraceCache? refreshGraceCache = null,
        TimeProvider? timeProvider = null,
        IMatchLifecycleService? matchLifecycleService = null,
        IRealtimeSessionRevoker? realtimeSessionRevoker = null,
        IFrontendUrlProvider? frontendUrlProvider = null)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
        _configuration = configuration;
        _reviewService = reviewService;
        _unitOfWork = unitOfWork;
        _emailSender = emailSender;
        _accountDataExportRepository = accountDataExportRepository;
        _refreshGraceCache = refreshGraceCache ?? new RefreshTokenGraceCache();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _matchLifecycleService = matchLifecycleService;
        _realtimeSessionRevoker = realtimeSessionRevoker ?? NullRealtimeSessionRevoker.Instance;
        _frontendUrlProvider = frontendUrlProvider ?? new FrontendUrlProvider(
            Options.Create(new FrontendOptions
            {
                BaseUrl = configuration["Frontend:BaseUrl"]
                    ?? configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?.FirstOrDefault()
            }));
    }

    public async Task<ServiceResult<JwtResponse>> LoginAsync(
        Login dto,
        string? userAgent = null,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByEmailAsync(dto.Email);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("WebApi login failed: user not found or deleted");
            return ServiceResult.Unauthorized<JwtResponse>("Invalid email or password.", ApiErrorCode.InvalidCredentials);
        }

        var result = await _signInManager.CheckPasswordSignInAsync(appUser, dto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(appUser.Id, now, cancellationToken);
            await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(appUser.Id, now, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _realtimeSessionRevoker.DisconnectUserAsync(appUser.Id, cancellationToken);

            _logger.LogWarning("WebApi login blocked: user {UserId} is locked out", appUser.Id);
            return ServiceResult.LockedOut<JwtResponse>(
                "Account is temporarily locked due to multiple failed login attempts.",
                ApiErrorCode.AccountLocked);
        }

        if (result.Succeeded)
        {
            var deviceName = ResolveDeviceName(dto.DeviceName, userAgent);
            var response = await CreateSessionAndJwtResponseAsync(appUser, deviceName, cancellationToken);
            _logger.LogInformation("WebApi login succeeded for user {UserId}", appUser.Id);
            return ServiceResult.Ok(response);
        }

        _logger.LogWarning("WebApi login failed: bad password for user {UserId}", appUser.Id);
        return ServiceResult.Unauthorized<JwtResponse>("Invalid email or password.", ApiErrorCode.InvalidCredentials);
    }

    public async Task<ServiceResult<JwtResponse>> RegisterAsync(
        Register dto,
        string? userAgent = null,
        string? fallbackLocale = null,
        CancellationToken cancellationToken = default)
    {
        var trimmedEmail = dto.Email.Trim();
        var existingUser = await _userManager.FindByEmailAsync(trimmedEmail);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration attempt for existing user {UserId}", existingUser.Id);
            return ServiceResult.BadRequest<JwtResponse>("Registration failed. Please check your details and try again.");
        }

        var appUser = new User
        {
            Email = trimmedEmail,
            UserName = trimmedEmail,
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
            PreferredLocale = SupportedLocales.NormalizeOrNull(dto.PreferredLocale)
                ?? SupportedLocales.NormalizeOrNull(fallbackLocale),
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(appUser, dto.Password);
        if (!result.Succeeded)
        {
            return ServiceResult.BadRequest<JwtResponse>(ExtractIdentityErrors(result, "Registration failed."));
        }

        _logger.LogInformation("User {UserId} created a new account", appUser.Id);
        await SendVerificationEmailAsync(appUser, cancellationToken);
        var deviceName = ResolveDeviceName(dto.DeviceName, userAgent);
        var response = await CreateSessionAndJwtResponseAsync(appUser, deviceName, cancellationToken);
        _logger.LogInformation("WebApi login after registration for user {UserId}", appUser.Id);
        return ServiceResult.Ok(response);
    }

    public async Task<ServiceResult<JwtResponse>> RefreshAsync(
        RefreshTokenRequest dto,
        string? userAgent = null,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        const string invalidTokenMessage = "Invalid or expired refresh token.";
        var rawToken = dto.RefreshToken.Trim();
        if (string.IsNullOrEmpty(rawToken))
        {
            return ServiceResult.Unauthorized<JwtResponse>(invalidTokenMessage, ApiErrorCode.InvalidRefreshToken);
        }

        var tokenHash = HashRefreshToken(rawToken);
        var graceWindow = GetRefreshGraceWindow();
        var cachedGraceEntryAdded = false;

        RefreshRotationResult rotationResult;
        try
        {
            rotationResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var existing = await _unitOfWork.RefreshTokens.GetByTokenHashAsync(tokenHash, ct);
                if (existing == null)
                {
                    return RefreshRotationResult.Fail(RefreshRotationStatus.Invalid, Guid.Empty);
                }

                if (existing.RevokedAt != null || !string.IsNullOrEmpty(existing.ReplacedByTokenHash))
                {
                    var graceResult = await TryResolveGraceRetryAsync(
                        existing,
                        tokenHash,
                        idempotencyKey,
                        now,
                        graceWindow,
                        ct);
                    if (graceResult != null)
                    {
                        return graceResult;
                    }

                    await _unitOfWork.RefreshTokens.RevokeFamilyAsync(existing.FamilyId, existing.UserId, now, ct);
                    await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(existing.UserId, existing.FamilyId, now, ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    _refreshGraceCache.Remove(tokenHash);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.ReuseDetected, existing.FamilyId, existing.UserId);
                }

                if (existing.ExpiresAt <= now)
                {
                    return RefreshRotationResult.Fail(RefreshRotationStatus.Expired, existing.FamilyId, existing.UserId);
                }

                var user = await _userManager.FindByIdAsync(existing.UserId.ToString());
                if (user == null || user.IsDeleted || await _userManager.IsLockedOutAsync(user))
                {
                    await _unitOfWork.RefreshTokens.RevokeFamilyAsync(existing.FamilyId, existing.UserId, now, ct);
                    await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(existing.UserId, now, ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.UserInactive, existing.FamilyId, existing.UserId);
                }

                var newRawToken = GenerateRefreshToken();
                var newTokenHash = HashRefreshToken(newRawToken);
                var marked = await _unitOfWork.RefreshTokens.TryMarkRotatedAsync(existing.Id, now, newTokenHash, ct);
                if (!marked)
                {
                    var retryNow = _timeProvider.GetUtcNow().UtcDateTime;
                    var reloaded = await _unitOfWork.RefreshTokens.GetByTokenHashReadOnlyAsync(tokenHash, ct);
                    if (reloaded != null && (reloaded.RevokedAt != null || !string.IsNullOrEmpty(reloaded.ReplacedByTokenHash)))
                    {
                        var graceResult = await TryResolveGraceRetryAsync(
                            reloaded,
                            tokenHash,
                            idempotencyKey,
                            retryNow,
                            graceWindow,
                            ct);
                        if (graceResult != null)
                        {
                            return graceResult;
                        }
                    }

                    await _unitOfWork.RefreshTokens.RevokeFamilyAsync(existing.FamilyId, existing.UserId, retryNow, ct);
                    await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(existing.UserId, existing.FamilyId, retryNow, ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    _refreshGraceCache.Remove(tokenHash);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.ReuseDetected, existing.FamilyId, existing.UserId);
                }

                var deviceName = !string.IsNullOrWhiteSpace(dto.DeviceName)
                    ? ResolveDeviceName(dto.DeviceName, userAgent)
                    : (!string.IsNullOrWhiteSpace(existing.DeviceName) ? existing.DeviceName : ResolveDeviceName(null, userAgent));

                _unitOfWork.RefreshTokens.Add(new RefreshToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    FamilyId = existing.FamilyId,
                    TokenHash = newTokenHash,
                    DeviceName = deviceName,
                    ExpiresAt = now.AddDays(GetRefreshTokenExpireDays())
                });

                await _unitOfWork.SaveChangesAsync(ct);

                if (graceWindow > TimeSpan.Zero)
                {
                    _refreshGraceCache.Set(
                        tokenHash,
                        new RefreshTokenGraceEntry(
                            user.Id,
                            existing.FamilyId,
                            newTokenHash,
                            newRawToken,
                            idempotencyKey,
                            now.Add(graceWindow)),
                        graceWindow);
                    cachedGraceEntryAdded = true;
                }

                return new RefreshRotationResult(RefreshRotationStatus.Succeeded, user, existing.UserId, existing.FamilyId, newRawToken);
            }, cancellationToken);
        }
        catch
        {
            if (cachedGraceEntryAdded)
            {
                _refreshGraceCache.Remove(tokenHash);
            }

            throw;
        }

        if (rotationResult.Status is not (RefreshRotationStatus.Succeeded or RefreshRotationStatus.GraceReplay)
            || rotationResult.User == null
            || rotationResult.NewRawToken == null)
        {
            if (rotationResult.Status == RefreshRotationStatus.ReuseDetected)
            {
                if (rotationResult.UserId != Guid.Empty)
                {
                    await _realtimeSessionRevoker.DisconnectSessionAsync(
                        rotationResult.UserId,
                        rotationResult.FamilyId,
                        cancellationToken);
                }

                _logger.LogWarning(
                    "Refresh token reuse detected for token family {FamilyId}; revoked entire session family",
                    rotationResult.FamilyId);
            }
            else if (rotationResult.Status == RefreshRotationStatus.UserInactive && rotationResult.UserId != Guid.Empty)
            {
                await _realtimeSessionRevoker.DisconnectUserAsync(rotationResult.UserId, cancellationToken);
            }

            return ServiceResult.Unauthorized<JwtResponse>(invalidTokenMessage, ApiErrorCode.InvalidRefreshToken);
        }

        if (rotationResult.Status == RefreshRotationStatus.GraceReplay)
        {
            _logger.LogInformation(
                "Returned idempotent grace-window response for refresh token family {FamilyId}",
                rotationResult.FamilyId);
        }

        var response = await BuildJwtResponseAsync(rotationResult.User, rotationResult.FamilyId, rotationResult.NewRawToken);
        return ServiceResult.Ok(response);
    }

    public async Task<ServiceResult> LogoutAsync(
        LogoutRequest? dto,
        Guid? authenticatedUserId,
        Guid? authenticatedSessionId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var rawToken = dto?.RefreshToken?.Trim();

        if (!string.IsNullOrEmpty(rawToken))
        {
            var tokenHash = HashRefreshToken(rawToken);
            var existing = await _unitOfWork.RefreshTokens.GetByTokenHashAsync(tokenHash, cancellationToken);
            if (existing != null && (!authenticatedUserId.HasValue || existing.UserId == authenticatedUserId.Value))
            {
                await _unitOfWork.RefreshTokens.RevokeFamilyAsync(existing.FamilyId, existing.UserId, now, cancellationToken);
                await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(existing.UserId, existing.FamilyId, now, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                await _realtimeSessionRevoker.DisconnectSessionAsync(existing.UserId, existing.FamilyId, cancellationToken);
            }

            return ServiceResult.Ok();
        }

        if (authenticatedUserId.HasValue)
        {
            if (authenticatedSessionId.HasValue)
            {
                await _unitOfWork.RefreshTokens.RevokeFamilyAsync(authenticatedSessionId.Value, authenticatedUserId.Value, now, cancellationToken);
                await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(authenticatedUserId.Value, authenticatedSessionId.Value, now, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                await _realtimeSessionRevoker.DisconnectSessionAsync(authenticatedUserId.Value, authenticatedSessionId.Value, cancellationToken);
            }
            else
            {
                await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(authenticatedUserId.Value, now, cancellationToken);
                await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(authenticatedUserId.Value, now, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                await _realtimeSessionRevoker.DisconnectUserAsync(authenticatedUserId.Value, cancellationToken);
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

        await _unitOfWork.RefreshTokens.RevokeFamilyAsync(session.FamilyId, userId, now, cancellationToken);
        await _unitOfWork.UserDevices.SoftDeleteBySessionFamilyAsync(userId, session.FamilyId, now, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _realtimeSessionRevoker.DisconnectSessionAsync(userId, session.FamilyId, cancellationToken);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (currentSessionId.HasValue)
        {
            await _unitOfWork.RefreshTokens.RevokeOtherFamiliesAsync(userId, currentSessionId.Value, now, cancellationToken);
            await _unitOfWork.UserDevices.SoftDeleteOtherSessionFamiliesAsync(userId, currentSessionId.Value, now, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _realtimeSessionRevoker.DisconnectOtherSessionsAsync(userId, currentSessionId.Value, cancellationToken);
        }
        else
        {
            await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(userId, now, cancellationToken);
            await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(userId, now, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _realtimeSessionRevoker.DisconnectUserAsync(userId, cancellationToken);
        }

        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<UserProfile>> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<UserProfile>("User profile not found.");
        }

        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(appUser.Id, cancellationToken);
        var upcomingMatchCount = _matchLifecycleService != null
            ? await _unitOfWork.Transports.GetActiveUpcomingMatchCountForUserAsync(appUser.Id, DateTime.UtcNow, cancellationToken)
            : 0;
        var roles = (await _userManager.GetRolesAsync(appUser)).ToArray();
        return ServiceResult.Ok(MapToUserProfile(appUser, roles, averageRating, reviewCount, upcomingMatchCount));
    }

    public async Task<ServiceResult<UserProfile>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default)
    {
        var trimmedEmail = dto.Email.Trim();
        IReadOnlyList<string>? identityErrors = null;
        (User? User, JwtResponse? JwtResponse, bool EmailChanged) updateOutcome;

        try
        {
            updateOutcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var appUser = await _userManager.FindByIdAsync(userId.ToString());
                if (appUser == null || appUser.IsDeleted)
                {
                    return ((User?)null, (JwtResponse?)null, false);
                }

                var initialSecurityStamp = appUser.SecurityStamp;
                var emailChanged = !string.Equals(appUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase);
                if (emailChanged)
                {
                    var existingWithEmail = await _userManager.FindByEmailAsync(trimmedEmail);
                    if (existingWithEmail != null && existingWithEmail.Id != appUser.Id)
                    {
                        identityErrors = ["Email address is already in use."];
                        throw new IdentityRollbackException();
                    }

                    var setEmailResult = await _userManager.SetEmailAsync(appUser, trimmedEmail);
                    if (!setEmailResult.Succeeded)
                    {
                        identityErrors = ExtractIdentityErrors(setEmailResult, "Failed to update email address.");
                        throw new IdentityRollbackException();
                    }

                    var setUserNameResult = await _userManager.SetUserNameAsync(appUser, trimmedEmail);
                    if (!setUserNameResult.Succeeded)
                    {
                        identityErrors = ExtractIdentityErrors(setUserNameResult, "Failed to update username.");
                        throw new IdentityRollbackException();
                    }
                }

                appUser.FirstName = dto.FirstName.Trim();
                appUser.LastName = dto.LastName.Trim();
                appUser.PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim();
                if (dto.PreferredLocale != null)
                {
                    appUser.PreferredLocale = SupportedLocales.NormalizeOrNull(dto.PreferredLocale);
                }
                appUser.ModifiedAt = DateTime.UtcNow;

                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    identityErrors = ExtractIdentityErrors(updateResult, "Failed to update profile.");
                    throw new IdentityRollbackException();
                }

                JwtResponse? refreshedJwt = null;
                var securityStampRotated = !string.Equals(initialSecurityStamp, appUser.SecurityStamp, StringComparison.Ordinal);
                if (emailChanged || securityStampRotated)
                {
                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var deviceName = await ResolveReplacementDeviceNameAsync(
                        appUser.Id,
                        dto.DeviceName,
                        userAgent,
                        currentSessionId,
                        now,
                        ct);
                    await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(appUser.Id, now, ct);
                    await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                    refreshedJwt = await CreateSessionAndJwtResponseAsync(
                        appUser,
                        deviceName,
                        ct);
                }

                return (appUser, refreshedJwt, emailChanged);
            }, cancellationToken);
        }
        catch (IdentityRollbackException)
        {
            return ServiceResult.BadRequest<UserProfile>(identityErrors ?? ["Failed to update profile."]);
        }

        if (updateOutcome.User == null)
        {
            return ServiceResult.NotFound<UserProfile>("User profile not found.");
        }

        if (updateOutcome.JwtResponse != null)
        {
            await _realtimeSessionRevoker.DisconnectUserAsync(updateOutcome.User.Id, cancellationToken);
        }

        if (updateOutcome.EmailChanged)
        {
            await SendVerificationEmailAsync(updateOutcome.User, cancellationToken);
        }

        var roles = updateOutcome.JwtResponse?.Roles
            ?? (await _userManager.GetRolesAsync(updateOutcome.User)).ToArray();
        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(updateOutcome.User.Id, cancellationToken);
        var upcomingMatchCount = _matchLifecycleService != null
            ? await _unitOfWork.Transports.GetActiveUpcomingMatchCountForUserAsync(updateOutcome.User.Id, DateTime.UtcNow, cancellationToken)
            : 0;
        return ServiceResult.Ok(MapToUserProfile(
            updateOutcome.User,
            roles,
            averageRating,
            reviewCount,
            upcomingMatchCount,
            updateOutcome.JwtResponse));
    }

    public async Task<ServiceResult<JwtResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<string>? identityErrors = null;
        (Guid UserId, JwtResponse? Response) outcome;

        try
        {
            outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var appUser = await _userManager.FindByIdAsync(userId.ToString());
                if (appUser == null || appUser.IsDeleted)
                {
                    return (Guid.Empty, (JwtResponse?)null);
                }

                var result = await _userManager.ChangePasswordAsync(appUser, dto.CurrentPassword, dto.NewPassword);
                if (!result.Succeeded)
                {
                    _logger.LogWarning("Password change failed for user {UserId}", appUser.Id);
                    identityErrors = ExtractIdentityErrors(result, "Failed to change password.");
                    throw new IdentityRollbackException();
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                appUser.ModifiedAt = now;
                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    _logger.LogWarning("Failed to update ModifiedAt after password change for user {UserId}", appUser.Id);
                }

                var deviceName = await ResolveReplacementDeviceNameAsync(
                    appUser.Id,
                    dto.DeviceName,
                    userAgent,
                    currentSessionId,
                    now,
                    ct);

                await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(appUser.Id, now, ct);
                await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                var response = await CreateSessionAndJwtResponseAsync(
                    appUser,
                    deviceName,
                    ct);

                return (appUser.Id, (JwtResponse?)response);
            }, CancellationToken.None);
        }
        catch (IdentityRollbackException)
        {
            return ServiceResult.BadRequest<JwtResponse>(identityErrors ?? ["Failed to change password."]);
        }

        if (outcome.Response == null)
        {
            return ServiceResult.NotFound<JwtResponse>("User profile not found.");
        }

        await _realtimeSessionRevoker.DisconnectUserAsync(outcome.UserId, CancellationToken.None);
        _logger.LogInformation("Password changed successfully for user {UserId}", outcome.UserId);
        return ServiceResult.Ok(outcome.Response);
    }

    public async Task<ServiceResult<Message>> ForgotPasswordAsync(
        ForgotPasswordRequest dto,
        CancellationToken cancellationToken = default)
    {
        const string uniformMessage = "If an account with that email exists, a password reset link has been sent.";
        var trimmedEmail = dto.Email.Trim();
        var appUser = await _userManager.FindByEmailAsync(trimmedEmail);
        if (appUser == null || appUser.IsDeleted || string.IsNullOrWhiteSpace(appUser.Email))
        {
            _logger.LogInformation("Password reset requested for non-existent or deleted account");
            return ServiceResult.Ok(new Message(uniformMessage));
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(appUser);
        var resetUrl = BuildFrontendTokenUrl("/identity/reset-password", appUser.Email, token);
        var recipientName = GetRecipientName(appUser);

        var emailMessage = new EmailMessage(
            appUser.Email,
            recipientName,
            "Reset your Tahan Küüti password",
            $"Hello {recipientName},\n\nWe received a request to reset your password. Use the link below to choose a new password:\n{resetUrl}\n\nIf you did not request a password reset, you can safely ignore this email.");

        await _emailSender.SendAsync(emailMessage, cancellationToken);
        _logger.LogInformation("Password reset email queued for user {UserId}", appUser.Id);
        return ServiceResult.Ok(new Message(uniformMessage));
    }

    public async Task<ServiceResult<Message>> ConfirmEmailAsync(
        ConfirmEmailRequest dto,
        CancellationToken cancellationToken = default)
    {
        const string invalidTokenMessage = "Invalid or expired email confirmation token.";
        var trimmedEmail = dto.Email.Trim();
        var appUser = await _userManager.FindByEmailAsync(trimmedEmail);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("Email confirmation failed: user not found or deleted");
            return ServiceResult.BadRequest<Message>(invalidTokenMessage);
        }

        var result = await _userManager.ConfirmEmailAsync(appUser, dto.Token);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Email confirmation failed for user {UserId}", appUser.Id);
            var hasInvalidToken = result.Errors.Any(e =>
                string.Equals(e.Code, "InvalidToken", StringComparison.OrdinalIgnoreCase));
            if (hasInvalidToken)
            {
                return ServiceResult.BadRequest<Message>(invalidTokenMessage);
            }

            return ServiceResult.BadRequest<Message>(ExtractIdentityErrors(result, invalidTokenMessage));
        }

        appUser.ModifiedAt = DateTime.UtcNow;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after email confirmation for user {UserId}", appUser.Id);
        }

        _logger.LogInformation("Email confirmed successfully for user {UserId}", appUser.Id);
        return ServiceResult.Ok(new Message("Your email address has been confirmed."));
    }

    public async Task<ServiceResult<Message>> ResendConfirmationEmailAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return ServiceResult.NotFound<Message>("User profile not found.");
        }

        if (string.IsNullOrWhiteSpace(appUser.Email))
        {
            return ServiceResult.BadRequest<Message>("User does not have an email address.");
        }

        if (appUser.EmailConfirmed)
        {
            return ServiceResult.BadRequest<Message>("Your email address is already confirmed.");
        }

        await SendVerificationEmailAsync(appUser, cancellationToken);
        return ServiceResult.Ok(new Message("Verification email sent. Please check your inbox."));
    }

    public async Task<ServiceResult<Message>> ResetPasswordAsync(
        ResetPasswordRequest dto,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        const string invalidTokenMessage = "Invalid or expired password reset token.";
        var trimmedEmail = dto.Email.Trim();
        IReadOnlyList<string>? identityErrors = null;
        Guid resetUserId;

        try
        {
            resetUserId = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var appUser = await _userManager.FindByEmailAsync(trimmedEmail);
                if (appUser == null || appUser.IsDeleted)
                {
                    _logger.LogWarning("Password reset failed: user not found or deleted");
                    identityErrors = [invalidTokenMessage];
                    throw new IdentityRollbackException();
                }

                var result = await _userManager.ResetPasswordAsync(appUser, dto.Token, dto.NewPassword);
                if (!result.Succeeded)
                {
                    _logger.LogWarning("Password reset failed for user {UserId}", appUser.Id);
                    var hasInvalidToken = result.Errors.Any(e =>
                        string.Equals(e.Code, "InvalidToken", StringComparison.OrdinalIgnoreCase));
                    identityErrors = hasInvalidToken
                        ? [invalidTokenMessage]
                        : ExtractIdentityErrors(result, invalidTokenMessage);
                    throw new IdentityRollbackException();
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                appUser.ModifiedAt = now;
                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    _logger.LogWarning("Failed to update ModifiedAt after password reset for user {UserId}", appUser.Id);
                }

                await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(appUser.Id, now, ct);
                await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                await _unitOfWork.SaveChangesAsync(ct);
                return appUser.Id;
            }, CancellationToken.None);
        }
        catch (IdentityRollbackException)
        {
            return ServiceResult.BadRequest<Message>(identityErrors ?? [invalidTokenMessage]);
        }

        await _realtimeSessionRevoker.DisconnectUserAsync(resetUserId, CancellationToken.None);
        _logger.LogInformation("Password reset succeeded for user {UserId}", resetUserId);
        return ServiceResult.Ok(new Message("Your password has been reset successfully."));
    }

    public async Task<ServiceResult<AccountDataExportModel>> ExportDataAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var export = await _accountDataExportRepository.GetUserDataExportAsync(userId, cancellationToken);
        if (export == null)
        {
            return ServiceResult.NotFound<AccountDataExportModel>("User profile not found.");
        }

        _logger.LogInformation("User {UserId} exported their account data", userId);
        return ServiceResult.Ok(export);
    }

    public async Task<ServiceResult> DeleteProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string>? identityErrors = null;
        (bool Deleted, MatchCascadeResult Cascade) outcome;
        try
        {
            outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var appUser = await _userManager.FindByIdAsync(userId.ToString());
                if (appUser == null || appUser.IsDeleted)
                {
                    return (Deleted: false, Cascade: MatchCascadeResult.Empty);
                }

                var anonymizedEmail = $"deleted-{appUser.Id:N}@deleted.invalid";
                var now = _timeProvider.GetUtcNow().UtcDateTime;

                var cascade = _matchLifecycleService != null
                    ? await _matchLifecycleService.CancelActiveMatchesAndFutureAdsForUserAsync(
                        appUser.Id,
                        now,
                        "Participant account was deleted.",
                        "the other participant deleted their account.",
                        ct)
                    : MatchCascadeResult.Empty;

                appUser.FirstName = "Deleted";
                appUser.LastName = "User";
                appUser.PhoneNumber = null;
                appUser.PreferredLocale = null;
                appUser.PhoneNumberConfirmed = false;
                appUser.EmailConfirmed = false;
                appUser.IsDeleted = true;
                appUser.DeletedAt = now;
                appUser.ModifiedAt = now;
                appUser.LockoutEnabled = true;
                appUser.LockoutEnd = DateTimeOffset.MaxValue;

                var emailResult = await _userManager.SetEmailAsync(appUser, anonymizedEmail);
                if (!emailResult.Succeeded)
                {
                    identityErrors = ExtractIdentityErrors(emailResult, "Failed to delete account.");
                    throw new IdentityRollbackException();
                }

                var userNameResult = await _userManager.SetUserNameAsync(appUser, anonymizedEmail);
                if (!userNameResult.Succeeded)
                {
                    identityErrors = ExtractIdentityErrors(userNameResult, "Failed to delete account.");
                    throw new IdentityRollbackException();
                }

                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    identityErrors = ExtractIdentityErrors(updateResult, "Failed to delete account.");
                    throw new IdentityRollbackException();
                }

                var stampResult = await _userManager.UpdateSecurityStampAsync(appUser);
                if (!stampResult.Succeeded)
                {
                    identityErrors = ExtractIdentityErrors(stampResult, "Failed to delete account.");
                    throw new IdentityRollbackException();
                }

                await _unitOfWork.SavedAlerts.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                await _unitOfWork.UserBlocks.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                await _unitOfWork.NotificationPreferences.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
                await _unitOfWork.TripShares.RevokeAllForUserAsync(appUser.Id, now, ct);
                await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(appUser.Id, now, ct);
                await _unitOfWork.SaveChangesAsync(ct);

                return (Deleted: true, Cascade: cascade);
            }, cancellationToken);
        }
        catch (IdentityRollbackException)
        {
            return ServiceResult.BadRequest(identityErrors ?? ["Failed to delete account."]);
        }

        if (!outcome.Deleted)
        {
            return ServiceResult.NotFound("User profile not found.");
        }

        try
        {
            await _realtimeSessionRevoker.DisconnectUserAsync(userId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to disconnect realtime sessions after deleting account for user {UserId}.",
                userId);
        }

        if (_matchLifecycleService != null)
        {
            await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, CancellationToken.None);
        }

        _logger.LogInformation("User {UserId} soft-deleted and anonymized their account", userId);
        return ServiceResult.Ok();
    }

    private async Task<JwtResponse> CreateSessionAndJwtResponseAsync(
        User appUser,
        string deviceName,
        CancellationToken cancellationToken)
    {
        var familyId = Guid.NewGuid();
        var rawRefreshToken = GenerateRefreshToken();
        var tokenHash = HashRefreshToken(rawRefreshToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        _unitOfWork.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = appUser.Id,
            FamilyId = familyId,
            TokenHash = tokenHash,
            DeviceName = deviceName,
            ExpiresAt = now.AddDays(GetRefreshTokenExpireDays())
        });

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return await BuildJwtResponseAsync(appUser, familyId, rawRefreshToken);
    }

    private async Task<JwtResponse> BuildJwtResponseAsync(User appUser, Guid familyId, string rawRefreshToken)
    {
        var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
        var claims = claimsPrincipal.Claims
            .Where(c => c.Type != IdentityExtensions.SessionIdClaimType)
            .Append(new Claim(IdentityExtensions.SessionIdClaimType, familyId.ToString()));

        var roleClaimType = _userManager.Options.ClaimsIdentity.RoleClaimType;
        var roles = claimsPrincipal.Claims
            .Where(c => c.Type == roleClaimType
                || c.Type == ClaimTypes.Role
                || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var expiresAt = DateTime.UtcNow.AddMinutes(GetAccessTokenExpireMinutes());
        var jwt = IdentityExtensions.GenerateJwt(
            claims,
            _configuration["JWT:Key"]!,
            _configuration["JWT:Issuer"]!,
            _configuration["JWT:Issuer"]!,
            expiresAt
        );

        return new JwtResponse
        {
            Token = jwt,
            RefreshToken = rawRefreshToken,
            ExpiresAt = expiresAt,
            UserId = appUser.Id,
            FirstName = appUser.FirstName,
            LastName = appUser.LastName,
            Roles = roles
        };
    }

    private double GetAccessTokenExpireMinutes()
    {
        var minutes = _configuration.GetValue<double?>("JWT:AccessTokenExpireMinutes");
        if (minutes.HasValue && minutes.Value > 0)
        {
            return minutes.Value;
        }

        var legacyDays = _configuration.GetValue<double?>("JWT:ExpireDays");
        if (legacyDays.HasValue && legacyDays.Value > 0)
        {
            return legacyDays.Value * 24 * 60;
        }

        return 15;
    }

    private double GetRefreshTokenExpireDays()
    {
        var days = _configuration.GetValue<double?>("JWT:RefreshTokenExpireDays");
        return days.HasValue && days.Value > 0 ? days.Value : 90;
    }

    private TimeSpan GetRefreshGraceWindow()
    {
        var seconds = _configuration.GetValue<double?>("JWT:RefreshGraceWindowSeconds");
        var resolvedSeconds = seconds.HasValue ? Math.Max(0, seconds.Value) : 30;
        return TimeSpan.FromSeconds(resolvedSeconds);
    }

    private async Task<RefreshRotationResult?> TryResolveGraceRetryAsync(
        RefreshToken existing,
        string tokenHash,
        string? idempotencyKey,
        DateTime now,
        TimeSpan graceWindow,
        CancellationToken cancellationToken)
    {
        if (graceWindow <= TimeSpan.Zero
            || string.IsNullOrEmpty(existing.ReplacedByTokenHash)
            || !existing.RevokedAt.HasValue)
        {
            return null;
        }

        var elapsed = now - existing.RevokedAt.Value;
        if (elapsed < TimeSpan.Zero || elapsed > graceWindow)
        {
            return null;
        }

        if (!_refreshGraceCache.TryGet(tokenHash, out var cached) || cached == null)
        {
            return null;
        }

        if (cached.ExpiresAtUtc <= now
            || cached.UserId != existing.UserId
            || cached.FamilyId != existing.FamilyId
            || !string.Equals(cached.ReplacedByTokenHash, existing.ReplacedByTokenHash, StringComparison.Ordinal)
            || !string.Equals(cached.IdempotencyKey, idempotencyKey, StringComparison.Ordinal))
        {
            return null;
        }

        var successor = await _unitOfWork.RefreshTokens.GetByTokenHashReadOnlyAsync(existing.ReplacedByTokenHash, cancellationToken);
        if (successor == null
            || successor.UserId != existing.UserId
            || successor.FamilyId != existing.FamilyId
            || successor.RevokedAt != null
            || !string.IsNullOrEmpty(successor.ReplacedByTokenHash)
            || successor.ExpiresAt <= now)
        {
            return null;
        }

        var user = await _userManager.FindByIdAsync(existing.UserId.ToString());
        if (user == null || user.IsDeleted || await _userManager.IsLockedOutAsync(user))
        {
            await _unitOfWork.RefreshTokens.RevokeFamilyAsync(existing.FamilyId, existing.UserId, now, cancellationToken);
            await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(existing.UserId, now, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            _refreshGraceCache.Remove(tokenHash);
            return RefreshRotationResult.Fail(RefreshRotationStatus.UserInactive, existing.FamilyId, existing.UserId);
        }

        return new RefreshRotationResult(
            RefreshRotationStatus.GraceReplay,
            user,
            existing.UserId,
            existing.FamilyId,
            cached.NewRawToken);
    }

    private static string GenerateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    private static string HashRefreshToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private async Task<string> ResolveReplacementDeviceNameAsync(
        Guid userId,
        string? explicitDeviceName,
        string? userAgent,
        Guid? currentSessionId,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitDeviceName))
        {
            return ResolveDeviceName(explicitDeviceName, userAgent);
        }

        if (currentSessionId.HasValue)
        {
            var currentSession = await _unitOfWork.RefreshTokens.GetActiveSessionByIdOrFamilyAsync(
                currentSessionId.Value,
                userId,
                utcNow,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(currentSession?.DeviceName))
            {
                return currentSession.DeviceName;
            }
        }

        return ResolveDeviceName(null, userAgent);
    }

    private static string ResolveDeviceName(string? explicitDeviceName, string? userAgent)
    {
        if (!string.IsNullOrWhiteSpace(explicitDeviceName))
        {
            var trimmed = explicitDeviceName.Trim();
            return trimmed.Length <= 256 ? trimmed : trimmed[..256];
        }

        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Unknown device";
        }

        var ua = userAgent.Trim();
        var browser = ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase) ? "Edge"
            : ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chromium", StringComparison.OrdinalIgnoreCase) ? "Chrome"
            : ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase) ? "Firefox"
            : ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase) ? "Safari"
            : null;

        var os = ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ? "iPhone"
            : ua.Contains("iPad", StringComparison.OrdinalIgnoreCase) ? "iPad"
            : ua.Contains("Android", StringComparison.OrdinalIgnoreCase) ? "Android"
            : ua.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows"
            : ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase) || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase) ? "macOS"
            : ua.Contains("Linux", StringComparison.OrdinalIgnoreCase) ? "Linux"
            : null;

        if (browser != null && os != null)
        {
            return $"{browser} on {os}";
        }

        if (browser != null)
        {
            return browser;
        }

        return ua.Length <= 120 ? ua : ua[..120];
    }

    private enum RefreshRotationStatus
    {
        Succeeded,
        GraceReplay,
        Invalid,
        Expired,
        ReuseDetected,
        UserInactive
    }

    private sealed record RefreshRotationResult(
        RefreshRotationStatus Status,
        User? User,
        Guid UserId,
        Guid FamilyId,
        string? NewRawToken)
    {
        public static RefreshRotationResult Fail(RefreshRotationStatus status, Guid familyId, Guid userId = default) =>
            new(status, null, userId, familyId, null);
    }

    private static UserProfile MapToUserProfile(
        User user,
        IReadOnlyList<string> roles,
        double? averageRating,
        int reviewCount,
        int upcomingMatchCount,
        JwtResponse? jwtResponse = null)
    {
        return new()
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            PreferredLocale = user.PreferredLocale,
            CreatedAt = user.CreatedAt,
            EmailConfirmed = user.EmailConfirmed,
            AverageRating = averageRating,
            ReviewCount = reviewCount,
            UpcomingMatchCount = upcomingMatchCount,
            NoShowCooldownUntilUtc = user.NoShowCooldownUntilUtc.HasValue && user.NoShowCooldownUntilUtc.Value > DateTime.UtcNow
                ? user.NoShowCooldownUntilUtc
                : null,
            Roles = roles,
            JwtResponse = jwtResponse
        };
    }

    private async Task SendVerificationEmailAsync(User appUser, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(appUser.Email))
        {
            return;
        }

        var token = await _userManager.GenerateEmailConfirmationTokenAsync(appUser);
        var confirmUrl = BuildFrontendTokenUrl("/identity/confirm-email", appUser.Email, token);
        var recipientName = GetRecipientName(appUser);

        var emailMessage = new EmailMessage(
            appUser.Email,
            recipientName,
            "Confirm your Tahan Küüti email address",
            $"Hello {recipientName},\n\nWelcome to Tahan Küüti! Please confirm your email address by opening the link below:\n{confirmUrl}\n\nIf you did not create this account, you can safely ignore this email.");

        await _emailSender.SendAsync(emailMessage, cancellationToken);
        _logger.LogInformation("Email confirmation link queued for user {UserId}", appUser.Id);
    }

    private static string GetRecipientName(User appUser)
    {
        var recipientName = $"{appUser.FirstName} {appUser.LastName}".Trim();
        return string.IsNullOrWhiteSpace(recipientName) ? (appUser.Email ?? string.Empty) : recipientName;
    }

    private string BuildFrontendTokenUrl(string relativePath, string email, string token) =>
        _frontendUrlProvider.BuildUrl(relativePath, ("email", email), ("token", token));

    private static string[] ExtractIdentityErrors(IdentityResult result, string fallback)
    {
        var errors = result.Errors
            .Select(e => e.Description)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .ToArray();
        return errors.Length > 0 ? errors : [fallback];
    }

    private sealed class IdentityRollbackException : Exception;
}