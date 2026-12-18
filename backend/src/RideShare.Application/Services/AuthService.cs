using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Services;

public sealed class AuthService : IAuthService
{
    private readonly IIdentityAccountGateway _identityGateway;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly ISessionService _sessionService;
    private readonly ISessionRevocationService _sessionRevocationService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRefreshTokenGraceCache _refreshGraceCache;
    private readonly IEmailSender _emailSender;
    private readonly IFrontendUrlProvider _frontendUrlProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IIdentityAccountGateway identityGateway,
        IJwtTokenService jwtTokenService,
        ISessionService sessionService,
        ISessionRevocationService sessionRevocationService,
        IUnitOfWork unitOfWork,
        IRefreshTokenGraceCache refreshGraceCache,
        IEmailSender emailSender,
        IFrontendUrlProvider frontendUrlProvider,
        TimeProvider? timeProvider = null,
        ILogger<AuthService>? logger = null)
    {
        _identityGateway = identityGateway;
        _jwtTokenService = jwtTokenService;
        _sessionService = sessionService;
        _sessionRevocationService = sessionRevocationService;
        _unitOfWork = unitOfWork;
        _refreshGraceCache = refreshGraceCache;
        _emailSender = emailSender;
        _frontendUrlProvider = frontendUrlProvider;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AuthService>.Instance;
    }

    public async Task<ServiceResult<JwtResponse>> LoginAsync(
        Login dto,
        string? userAgent = null,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _identityGateway.FindByEmailAsync(dto.Email, cancellationToken);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("WebApi login failed: user not found or deleted");
            return ServiceResult.Unauthorized<JwtResponse>("Invalid email or password.", ApiErrorCode.InvalidCredentials);
        }

        var outcome = await _identityGateway.CheckPasswordSignInAsync(
            appUser.Id,
            dto.Password,
            lockoutOnFailure: true,
            cancellationToken);
        if (outcome == PasswordSignInOutcome.LockedOut)
        {
            await _sessionRevocationService.RevokeAllUserSessionsAsync(appUser.Id, cancellationToken);
            _logger.LogWarning("WebApi login blocked: user {UserId} is locked out", appUser.Id);
            return ServiceResult.LockedOut<JwtResponse>(
                "Account is temporarily locked due to multiple failed login attempts.",
                ApiErrorCode.AccountLocked);
        }

        if (outcome == PasswordSignInOutcome.Succeeded)
        {
            var deviceName = DeviceNameResolver.Resolve(dto.DeviceName, userAgent);
            var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await _unitOfWork.Users.LockUsersForUpdateAsync([appUser.Id], ct);

                var lockedUser = await _identityGateway.FindByIdAsync(appUser.Id, ct);
                if (lockedUser == null
                    || lockedUser.IsDeleted
                    || !string.Equals(lockedUser.Email, appUser.Email, StringComparison.OrdinalIgnoreCase))
                {
                    return ServiceResult.Unauthorized<JwtResponse>("Invalid email or password.", ApiErrorCode.InvalidCredentials);
                }

                if (await _identityGateway.IsLockedOutAsync(lockedUser.Id, ct))
                {
                    return ServiceResult.LockedOut<JwtResponse>(
                        "Account is temporarily locked due to multiple failed login attempts.",
                        ApiErrorCode.AccountLocked);
                }

                var recheckOutcome = await _identityGateway.CheckPasswordSignInAsync(
                    lockedUser.Id,
                    dto.Password,
                    lockoutOnFailure: false,
                    ct);
                if (recheckOutcome == PasswordSignInOutcome.LockedOut)
                {
                    return ServiceResult.LockedOut<JwtResponse>(
                        "Account is temporarily locked due to multiple failed login attempts.",
                        ApiErrorCode.AccountLocked);
                }

                if (recheckOutcome != PasswordSignInOutcome.Succeeded)
                {
                    return ServiceResult.Unauthorized<JwtResponse>("Invalid email or password.", ApiErrorCode.InvalidCredentials);
                }

                var response = await _sessionService.CreateSessionAsync(lockedUser.Id, deviceName, ct);
                return ServiceResult.Ok(response);
            }, cancellationToken);

            if (!txResult.IsSuccess)
            {
                if (txResult.Outcome == ServiceOutcome.LockedOut)
                {
                    _logger.LogWarning("WebApi login blocked after lock re-check: user {UserId} is locked out", appUser.Id);
                }
                else
                {
                    _logger.LogWarning("WebApi login failed after lock re-check for user {UserId}", appUser.Id);
                }

                return txResult;
            }

            _logger.LogInformation("WebApi login succeeded for user {UserId}", appUser.Id);
            return txResult;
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
        var existingUser = await _identityGateway.FindByEmailAsync(trimmedEmail, cancellationToken);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration attempt for existing user {UserId}", existingUser.Id);
            return ServiceResult.BadRequest<JwtResponse>("Registration failed. Please check your details and try again.");
        }

        var input = new RegisterAccountInput(
            trimmedEmail,
            dto.Password,
            dto.FirstName.Trim(),
            dto.LastName.Trim(),
            string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
            SupportedLocales.NormalizeOrNull(dto.PreferredLocale)
                ?? SupportedLocales.NormalizeOrNull(fallbackLocale),
            _timeProvider.GetUtcNow().UtcDateTime);

        var createResult = await _identityGateway.CreateUserAsync(input, cancellationToken);
        if (!createResult.IsSuccess)
        {
            return createResult.ToFailure<JwtResponse>();
        }

        var createdUser = createResult.Data;
        _logger.LogInformation("User {UserId} created a new account", createdUser.Id);
        await AccountEmailHelper.SendVerificationEmailAsync(
            _identityGateway,
            _frontendUrlProvider,
            _emailSender,
            _logger,
            createdUser,
            cancellationToken);

        var deviceName = DeviceNameResolver.Resolve(dto.DeviceName, userAgent);
        var response = await _sessionService.CreateSessionAsync(createdUser.Id, deviceName, cancellationToken);
        _logger.LogInformation("WebApi login after registration for user {UserId}", createdUser.Id);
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

        var tokenHash = _jwtTokenService.HashRefreshToken(rawToken);
        var graceWindow = _jwtTokenService.GetRefreshGraceWindow();
        var cachedGraceEntryAdded = false;

        RefreshRotationResult rotationResult;
        try
        {
            rotationResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var initial = await _unitOfWork.RefreshTokens.GetByTokenHashReadOnlyAsync(tokenHash, ct);
                if (initial == null)
                {
                    return RefreshRotationResult.Fail(RefreshRotationStatus.Invalid, Guid.Empty);
                }

                await _unitOfWork.Users.LockUsersForUpdateAsync([initial.UserId], ct);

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

                    await _sessionRevocationService.RevokeSessionFamilyPersistenceAsync(
                        existing.UserId,
                        existing.FamilyId,
                        now,
                        ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    _refreshGraceCache.Remove(tokenHash);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.ReuseDetected, existing.FamilyId, existing.UserId);
                }

                if (existing.ExpiresAt <= now)
                {
                    return RefreshRotationResult.Fail(RefreshRotationStatus.Expired, existing.FamilyId, existing.UserId);
                }

                var user = await _identityGateway.FindByIdAsync(existing.UserId, ct);
                if (user == null || user.IsDeleted || await _identityGateway.IsLockedOutAsync(user.Id, ct))
                {
                    await _sessionRevocationService.RevokeSessionFamilyPersistenceAsync(
                        existing.UserId,
                        existing.FamilyId,
                        now,
                        ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.UserInactive, existing.FamilyId, existing.UserId);
                }

                var newRawToken = _jwtTokenService.GenerateRefreshToken();
                var newTokenHash = _jwtTokenService.HashRefreshToken(newRawToken);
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

                    await _sessionRevocationService.RevokeSessionFamilyPersistenceAsync(
                        existing.UserId,
                        existing.FamilyId,
                        retryNow,
                        ct);
                    await _unitOfWork.SaveChangesAsync(ct);
                    _refreshGraceCache.Remove(tokenHash);
                    return RefreshRotationResult.Fail(RefreshRotationStatus.ReuseDetected, existing.FamilyId, existing.UserId);
                }

                var deviceName = !string.IsNullOrWhiteSpace(dto.DeviceName)
                    ? DeviceNameResolver.Resolve(dto.DeviceName, userAgent)
                    : (!string.IsNullOrWhiteSpace(existing.DeviceName) ? existing.DeviceName : DeviceNameResolver.Resolve(null, userAgent));

                _unitOfWork.RefreshTokens.Add(RefreshToken.Create(
                    Guid.NewGuid(),
                    user.Id,
                    existing.FamilyId,
                    newTokenHash,
                    _jwtTokenService.GetRefreshTokenExpirationUtc(now),
                    deviceName));

                await _unitOfWork.SaveChangesAsync(ct);

                var jwtResponse = await _jwtTokenService.GenerateJwtResponseAsync(
                    user.Id,
                    existing.FamilyId,
                    newRawToken,
                    ct);

                if (graceWindow > TimeSpan.Zero)
                {
                    _refreshGraceCache.Store(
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

                return new RefreshRotationResult(RefreshRotationStatus.Succeeded, user.Id, existing.FamilyId, newRawToken, jwtResponse);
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
            || rotationResult.UserId == Guid.Empty
            || rotationResult.Response == null)
        {
            if (rotationResult.Status == RefreshRotationStatus.ReuseDetected)
            {
                if (rotationResult.UserId != Guid.Empty)
                {
                    await _sessionRevocationService.DisconnectSessionFamilyAsync(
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
                await _sessionRevocationService.DisconnectUserAsync(rotationResult.UserId, cancellationToken);
            }

            return ServiceResult.Unauthorized<JwtResponse>(invalidTokenMessage, ApiErrorCode.InvalidRefreshToken);
        }

        if (rotationResult.Status == RefreshRotationStatus.GraceReplay)
        {
            _logger.LogInformation(
                "Returned idempotent grace-window response for refresh token family {FamilyId}",
                rotationResult.FamilyId);
        }

        return ServiceResult.Ok(rotationResult.Response);
    }

    public async Task<ServiceResult<Message>> ForgotPasswordAsync(
        ForgotPasswordRequest dto,
        CancellationToken cancellationToken = default)
    {
        const string uniformMessage = "If an account with that email exists, a password reset link has been sent.";
        var trimmedEmail = dto.Email.Trim();
        var appUser = await _identityGateway.FindByEmailAsync(trimmedEmail, cancellationToken);
        if (appUser == null || appUser.IsDeleted || string.IsNullOrWhiteSpace(appUser.Email))
        {
            _logger.LogInformation("Password reset requested for non-existent or deleted account");
            return ServiceResult.Ok(new Message(uniformMessage));
        }

        await AccountEmailHelper.SendPasswordResetEmailAsync(
            _identityGateway,
            _frontendUrlProvider,
            _emailSender,
            _logger,
            appUser,
            cancellationToken);
        return ServiceResult.Ok(new Message(uniformMessage));
    }

    public async Task<ServiceResult<Message>> ResetPasswordAsync(
        ResetPasswordRequest dto,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        const string invalidTokenMessage = "Invalid or expired password reset token.";
        var trimmedEmail = dto.Email.Trim();
        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var targetUser = await _identityGateway.FindByEmailAsync(trimmedEmail, ct);
            if (targetUser == null || targetUser.IsDeleted)
            {
                _logger.LogWarning("Password reset failed: user not found or deleted");
                return ServiceResult.BadRequest<Guid>(invalidTokenMessage);
            }

            await _unitOfWork.Users.LockUsersForUpdateAsync([targetUser.Id], ct);

            var lockedUser = await _identityGateway.FindByIdAsync(targetUser.Id, ct);
            if (lockedUser == null
                || lockedUser.IsDeleted
                || !string.Equals(lockedUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Password reset failed: user not found, deleted, or email changed");
                return ServiceResult.BadRequest<Guid>(invalidTokenMessage);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var resetResult = await _identityGateway.ResetPasswordByEmailAsync(
                trimmedEmail,
                dto.Token,
                dto.NewPassword,
                now,
                ct);
            if (!resetResult.IsSuccess)
            {
                return resetResult;
            }

            await _sessionRevocationService.RevokeAllUserSessionsPersistenceAsync(resetResult.Data, now, ct);
            await _unitOfWork.SaveChangesAsync(ct);
            return resetResult;
        }, CancellationToken.None);

        if (!txResult.IsSuccess)
        {
            return txResult.ToFailure<Message>();
        }

        await _sessionRevocationService.DisconnectUserAsync(txResult.Data, CancellationToken.None);
        _logger.LogInformation("Password reset succeeded for user {UserId}", txResult.Data);
        return ServiceResult.Ok(new Message("Your password has been reset successfully."));
    }

    public async Task<ServiceResult<Message>> ConfirmEmailAsync(
        ConfirmEmailRequest dto,
        CancellationToken cancellationToken = default)
    {
        var trimmedEmail = dto.Email.Trim();
        var confirmResult = await _identityGateway.ConfirmEmailByEmailAsync(
            trimmedEmail,
            dto.Token,
            _timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);
        if (!confirmResult.IsSuccess)
        {
            return confirmResult.ToFailure<Message>();
        }

        return ServiceResult.Ok(new Message("Your email address has been confirmed."));
    }

    public async Task<ServiceResult<Message>> ResendConfirmationEmailAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _identityGateway.FindByIdAsync(userId, cancellationToken);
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

        await AccountEmailHelper.SendVerificationEmailAsync(
            _identityGateway,
            _frontendUrlProvider,
            _emailSender,
            _logger,
            appUser,
            cancellationToken);
        return ServiceResult.Ok(new Message("Verification email sent. Please check your inbox."));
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

        var user = await _identityGateway.FindByIdAsync(existing.UserId, cancellationToken);
        if (user == null || user.IsDeleted || await _identityGateway.IsLockedOutAsync(user.Id, cancellationToken))
        {
            await _sessionRevocationService.RevokeSessionFamilyPersistenceAsync(
                existing.UserId,
                existing.FamilyId,
                now,
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            _refreshGraceCache.Remove(tokenHash);
            return RefreshRotationResult.Fail(RefreshRotationStatus.UserInactive, existing.FamilyId, existing.UserId);
        }

        var jwtResponse = await _jwtTokenService.GenerateJwtResponseAsync(
            existing.UserId,
            existing.FamilyId,
            cached.NewRawToken,
            cancellationToken);

        return new RefreshRotationResult(
            RefreshRotationStatus.GraceReplay,
            existing.UserId,
            existing.FamilyId,
            cached.NewRawToken,
            jwtResponse);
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
        Guid UserId,
        Guid FamilyId,
        string? NewRawToken,
        JwtResponse? Response = null)
    {
        public static RefreshRotationResult Fail(RefreshRotationStatus status, Guid familyId, Guid userId = default) =>
            new(status, userId, familyId, null, null);
    }
}