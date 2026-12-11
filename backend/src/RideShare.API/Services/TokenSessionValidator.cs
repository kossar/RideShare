using Microsoft.AspNetCore.Identity;
using RideShare.API.Configuration;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;

namespace RideShare.API.Services;

/// <summary>
/// Result of validating an authenticated user's JWT claims against current account and session state.
/// </summary>
public sealed record SessionValidationResult(
    bool IsValid,
    string? FailureReason,
    Guid? UserId = null,
    Guid? SessionId = null)
{
    /// <summary>
    /// Creates a successful validation result for an active user and session.
    /// </summary>
    public static SessionValidationResult Valid(Guid userId, Guid sessionId) =>
        new(true, null, userId, sessionId);

    /// <summary>
    /// Creates a failed validation result with the specified reason.
    /// </summary>
    public static SessionValidationResult Invalid(string reason) =>
        new(false, reason);
}

/// <summary>
/// Validates that a JWT principal corresponds to an active, unlocked user and a non-revoked session family.
/// </summary>
public sealed class TokenSessionValidator
{
    private readonly UserManager<User> _userManager;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="TokenSessionValidator"/>.
    /// </summary>
    public TokenSessionValidator(
        UserManager<User> userManager,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _userManager = userManager;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Validates the principal's user identity, deletion/lockout state, security stamp, and session family status.
    /// </summary>
    public async Task<SessionValidationResult> ValidateAsync(
        System.Security.Claims.ClaimsPrincipal? principal,
        CancellationToken cancellationToken = default)
    {
        var userId = principal?.GetUserId();
        if (!userId.HasValue)
        {
            return SessionValidationResult.Invalid("Invalid user token.");
        }

        var sessionId = principal?.GetSessionId();
        if (!sessionId.HasValue)
        {
            return SessionValidationResult.Invalid("Invalid session token.");
        }

        var user = await _userManager.FindByIdAsync(userId.Value.ToString());
        if (user == null || user.IsDeleted)
        {
            return SessionValidationResult.Invalid("User account is no longer active.");
        }

        var tokenSecurityStamp = principal?.FindFirst("AspNet.Identity.SecurityStamp")?.Value;
        if (!string.IsNullOrEmpty(user.SecurityStamp)
            && !string.Equals(tokenSecurityStamp, user.SecurityStamp, StringComparison.Ordinal))
        {
            return SessionValidationResult.Invalid("Token security stamp is no longer valid.");
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            return SessionValidationResult.Invalid("User account is suspended.");
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var sessionActive = await _unitOfWork.RefreshTokens.IsSessionActiveAsync(
            userId.Value,
            sessionId.Value,
            nowUtc,
            cancellationToken);
        if (!sessionActive)
        {
            return SessionValidationResult.Invalid("Session has been revoked or expired.");
        }

        return SessionValidationResult.Valid(userId.Value, sessionId.Value);
    }
}